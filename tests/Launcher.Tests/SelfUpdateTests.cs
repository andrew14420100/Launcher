using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.SelfUpdate;
using Xunit;

namespace Launcher.Tests
{
    // A GitHub stand-in: answers by URL, follows the same redirect as github.com, can cut a download half-way.
    public sealed class FakeGitHub : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
        public readonly Dictionary<string, string> Redirects = new Dictionary<string, string>();
        public readonly List<HttpRequestMessage> Requests = new List<HttpRequestMessage>();
        public int CutOnceAfter = -1;          // the next file download stops after this many bytes
        public bool IgnoreRange;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Requests.Add(req);
            var url = req.RequestUri.ToString();
            string to;
            if (Redirects.TryGetValue(url, out to))
            {
                var r = new HttpResponseMessage(HttpStatusCode.Found); r.Headers.Location = new Uri(to); return Task.FromResult(r);
            }
            byte[] data;
            if (!Files.TryGetValue(url, out data)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            long from = req.Headers.Range != null && !IgnoreRange ? req.Headers.Range.Ranges.First().From ?? 0 : 0;
            var body = data.Skip((int)from).ToArray();
            Stream s = new MemoryStream(body);
            if (CutOnceAfter >= 0 && body.Length > CutOnceAfter) { s = new CutStream(body, CutOnceAfter); CutOnceAfter = -1; }
            var res = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(s) };
            res.Content.Headers.ContentLength = body.Length;
            return Task.FromResult(res);
        }

        sealed class CutStream : Stream
        {
            readonly byte[] d; readonly int cut; int pos;
            public CutStream(byte[] data, int at) { d = data; cut = at; }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (pos >= cut) throw new IOException("connection reset by peer");
                int n = Math.Min(count, cut - pos); Buffer.BlockCopy(d, pos, buffer, offset, n); pos += n; return n;
            }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => d.Length; public override long Position { get => pos; set => throw new NotSupportedException(); }
            public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
    }

    public sealed class Release : IDisposable
    {
        public const string Base = "https://github.com/andrew14420100/Launcher/releases/";
        public readonly RSA Key = RSA.Create(2048);
        public readonly FakeGitHub Server = new FakeGitHub();
        public readonly Fixture Fx = new Fixture("Launcher installato");
        public UpdateSource Source;

        public Release()
        {
            var gh = UpdateSource.GitHub();
            Source = new UpdateSource { ManifestUrl = gh.ManifestUrl, SignatureUrl = gh.SignatureUrl, AssetPrefix = gh.AssetPrefix, Hosts = gh.Hosts, Keys = new[] { Key.ExportParameters(false) } };
        }

        public static byte[] Exe(string version)
        {
            var b = new byte[50000]; new Random(version.GetHashCode()).NextBytes(b);   // incompressible, like a real program
            b[0] = (byte)'M'; b[1] = (byte)'Z';
            var tag = Encoding.ASCII.GetBytes("version " + version); Array.Clear(b, 200, 30); tag.CopyTo(b, 200);
            return b;
        }

        public byte[] Zip(string version, params (string name, byte[] data)[] extra)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    var files = new List<(string, byte[])> { (LauncherFiles.Launcher, Exe(version)), (LauncherFiles.Updater, Exe(version)), (LauncherFiles.Fix, Exe(version)), ("LEGGIMI-LAUNCHER.txt", Encoding.UTF8.GetBytes("note")) };
                    files.AddRange(extra);
                    foreach (var (n, d) in files) using (var s = z.CreateEntry(n).Open()) s.Write(d, 0, d.Length);
                }
                return ms.ToArray();
            }
        }

        // Publishes a release the way the workflow does: asset, manifest, signature, and github.com's redirect to storage.
        public LauncherManifest Publish(string version, byte[] zip = null, Action<LauncherManifest> tamper = null, RSA signWith = null)
        {
            zip = zip ?? Zip(version);
            var name = "GIMZZY-Launcher-" + version + "-win-x64.zip";
            var url = Base + "download/v" + version + "/" + name;
            var storage = "https://release-assets.githubusercontent.com/github-production-release-asset/" + Guid.NewGuid().ToString("N");
            Server.Redirects[url] = storage; Server.Files[storage] = zip;
            var m = new LauncherManifest
            {
                Schema = 1, Product = "gimzzy-launcher", Channel = "stable", Version = version, Published = "2026-12-07T12:00:00Z", Notes = "- Novità della " + version,
                Asset = new LauncherAsset { Name = name, Url = url, Sha256 = Sha256Text.ToHex(SHA256.Create().ComputeHash(zip)), Size = zip.Length },
            };
            tamper?.Invoke(m);
            var json = m.ToJson();
            var sig = (signWith ?? Key).SignData(json, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            Server.Files[Source.ManifestUrl] = json;
            Server.Files[Source.SignatureUrl] = Encoding.ASCII.GetBytes(Convert.ToBase64String(sig) + "\n");
            return m;
        }

        public SelfUpdater Updater(string current = "1.3.0")
        {
            return new SelfUpdater(Fx.Root, current, Source, () => Server) { Backoff = i => TimeSpan.FromMilliseconds(10), ReadVersion = p => Encoding.ASCII.GetString(File.ReadAllBytes(p), 200, 30).Split('\0')[0].Replace("version ", "") };
        }

        public void Dispose() { Fx.Dispose(); Key.Dispose(); }
    }

    public class ManifestTests
    {
        [Fact]
        public void During_a_key_change_both_keys_are_accepted_and_no_other()
        {
            using (var r = new Release())
            using (var next = RSA.Create(2048))
            using (var stranger = RSA.Create(2048))
            {
                var json = Encoding.UTF8.GetBytes("{\"schema\":1,\"product\":\"gimzzy-launcher\",\"channel\":\"stable\",\"version\":\"9.0.0\",\"published\":\"x\",\"notes\":\"\",\"asset\":{\"name\":\"a.zip\",\"url\":\"" + r.Source.AssetPrefix + "9.0.0/a.zip\",\"sha256\":\"" + new string('a', 64) + "\",\"size\":5000}}");
                Func<RSA, byte[]> sign = k => Encoding.ASCII.GetBytes(Convert.ToBase64String(k.SignData(json, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
                r.Source.Keys = new[] { r.Key.ExportParameters(false), next.ExportParameters(false) };
                Assert.Equal("9.0.0", ManifestCheck.Verify(json, sign(r.Key), r.Source).Version);
                Assert.Equal("9.0.0", ManifestCheck.Verify(json, sign(next), r.Source).Version);
                Assert.Equal(UpdateProblem.Signature, Assert.Throws<UpdateException>(() => ManifestCheck.Verify(json, sign(stranger), r.Source)).Kind);
            }
        }

#if NET
        [Fact]
        public void PublicKeyInRepositoryMatchesTheOneBuiltIntoTheLauncher()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
            Assert.NotNull(dir);
            using (var rsa = RSA.Create())
            {
                rsa.ImportFromPem(File.ReadAllText(Path.Combine(dir.FullName, "tools", "launcher-signing-public.pem")));
                var pem = rsa.ExportParameters(false);
                var keys = UpdateSource.GitHub().Keys;
                Assert.Single(keys);
                var built = keys[0];
                Assert.Equal(pem.Modulus, built.Modulus);
                Assert.Equal(pem.Exponent, built.Exponent);
                Assert.Equal(3072, pem.Modulus.Length * 8);
            }
        }
#endif

        [Fact]
        public async Task Finds_a_newer_signed_release()
        {
            using (var r = new Release())
            {
                r.Publish("1.3.1");
                var m = await r.Updater("1.3.0").Check(CancellationToken.None);
                Assert.Equal("1.3.1", m.Version);
                Assert.Contains("Novità", m.Notes);
                Assert.All(r.Server.Requests, q => Assert.Equal("https", q.RequestUri.Scheme));
            }
        }

        [Theory]
        [InlineData("1.3.0")]
        [InlineData("1.2.9")]
        public async Task Never_offers_the_same_or_an_older_version(string published)
        {
            using (var r = new Release()) { r.Publish(published); Assert.Null(await r.Updater("1.3.0").Check(CancellationToken.None)); }
        }

        [Fact]
        public async Task Rejects_a_manifest_signed_with_another_key()
        {
            using (var r = new Release()) using (var other = RSA.Create(2048))
            {
                r.Publish("1.3.1", signWith: other);
                Assert.Equal(UpdateProblem.Signature, (await Assert.ThrowsAsync<UpdateException>(() => r.Updater().Check(CancellationToken.None))).Kind);
            }
        }

        [Fact]
        public async Task Rejects_a_manifest_changed_after_signing()
        {
            using (var r = new Release())
            {
                r.Publish("1.3.1");
                var json = Encoding.UTF8.GetString(r.Server.Files[r.Source.ManifestUrl]).Replace("1.3.1", "9.9.9");
                r.Server.Files[r.Source.ManifestUrl] = Encoding.UTF8.GetBytes(json);
                Assert.Equal(UpdateProblem.Signature, (await Assert.ThrowsAsync<UpdateException>(() => r.Updater().Check(CancellationToken.None))).Kind);
            }
        }

        public static IEnumerable<object[]> Tampered()
        {
            yield return new object[] { "pre-release", (Action<LauncherManifest>)(m => m.Channel = "beta") };
            yield return new object[] { "other product", (Action<LauncherManifest>)(m => m.Product = "something-else") };
            yield return new object[] { "other repository", (Action<LauncherManifest>)(m => m.Asset.Url = "https://github.com/someone/Launcher/releases/download/v1.3.1/x.zip") };
            yield return new object[] { "plain http", (Action<LauncherManifest>)(m => m.Asset.Url = m.Asset.Url.Replace("https://", "http://")) };
            yield return new object[] { "asset of another version", (Action<LauncherManifest>)(m => m.Asset.Url = m.Asset.Url.Replace("v1.3.1", "v1.2.0")) };
            yield return new object[] { "no hash", (Action<LauncherManifest>)(m => m.Asset.Sha256 = "") };
            yield return new object[] { "semver with suffix", (Action<LauncherManifest>)(m => m.Version = "1.3.1-rc.1") };
        }

        [Theory]
        [MemberData(nameof(Tampered))]
        public async Task Rejects_signed_manifests_that_point_elsewhere_or_are_not_stable(string what, Action<LauncherManifest> tamper)
        {
            using (var r = new Release())
            {
                r.Publish("1.3.1", tamper: tamper);
                var e = await Assert.ThrowsAsync<UpdateException>(() => r.Updater().Check(CancellationToken.None));
                Assert.True(e.Kind == UpdateProblem.Signature, what);
            }
        }

        [Fact]
        public async Task Follows_redirects_only_to_github_hosts()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1");
                r.Server.Redirects[m.Asset.Url] = "https://evil.example.com/launcher.zip";
                r.Server.Files["https://evil.example.com/launcher.zip"] = r.Zip("1.3.1");
                var e = await Assert.ThrowsAsync<UpdateException>(() => r.Updater().Download(m, null, CancellationToken.None));
                Assert.Contains("non autorizzato", e.Message);
                Assert.DoesNotContain(r.Server.Requests, q => q.RequestUri.Host == "evil.example.com");
            }
        }

        [Fact]
        public async Task Missing_release_is_reported_plainly()
        {
            using (var r = new Release())
            {
                var e = await Assert.ThrowsAsync<UpdateException>(() => r.Updater().Check(CancellationToken.None));
                Assert.Equal(UpdateProblem.Network, e.Kind);
            }
        }
    }

    public class DownloadTests
    {
        [Fact]
        public async Task Downloads_and_verifies_with_progress()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1");
                var seen = new List<DownloadProgress>();
                var file = await r.Updater().Download(m, new SyncProgress<DownloadProgress>(seen.Add), CancellationToken.None);
                Assert.Equal(m.Asset.Sha256, Sha256Text.OfFile(file));
                Assert.Equal(100, seen.Last().Percent);
                Assert.True(seen.Last().BytesPerSecond > 0);
            }
        }

        // the asset's size over the limit is the shortest time the download may take; the file must still be exact
        [Fact]
        public async Task The_speed_limit_holds_and_the_file_is_the_same()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1");
                var u = r.Updater(); long limit = Math.Max(1, m.Asset.Size / 2);   // two seconds' worth
                u.MaxBytesPerSecond = () => limit;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var file = await u.Download(m, null, CancellationToken.None);
                Assert.Equal(m.Asset.Sha256, Sha256Text.OfFile(file));
                Assert.True(sw.Elapsed.TotalSeconds >= 1.7, "download finished in " + sw.Elapsed.TotalSeconds + " s, faster than the limit allows");
            }
        }

        [Fact]
        public async Task A_paused_download_waits_then_completes()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1");
                var u = r.Updater(); var pausedUntil = DateTime.UtcNow.AddSeconds(1.5);
                u.Paused = () => DateTime.UtcNow < pausedUntil;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var file = await u.Download(m, null, CancellationToken.None);
                Assert.Equal(m.Asset.Sha256, Sha256Text.OfFile(file));
                Assert.True(sw.Elapsed.TotalSeconds >= 1.4);
            }
        }

        [Fact]
        public async Task Resumes_an_interrupted_download()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1");
                r.Server.CutOnceAfter = 30000;
                var u = r.Updater();
                var file = await u.Download(m, null, CancellationToken.None);
                Assert.Equal(m.Asset.Sha256, Sha256Text.OfFile(file));
                Assert.Contains(r.Server.Requests, q => q.Headers.Range != null && q.Headers.Range.Ranges.First().From > 0);
            }
        }

        [Fact]
        public async Task Starts_again_when_the_server_cannot_resume()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1");
                r.Server.CutOnceAfter = 30000; r.Server.IgnoreRange = true;
                var file = await r.Updater().Download(m, null, CancellationToken.None);
                Assert.Equal(m.Asset.Sha256, Sha256Text.OfFile(file));
            }
        }

        [Fact]
        public async Task Gives_up_cleanly_when_the_connection_keeps_failing()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1");
                var handler = new FailingHandler();
                var u2 = new SelfUpdater(r.Fx.Root, "1.3.0", r.Source, () => handler) { Backoff = i => TimeSpan.FromMilliseconds(10) };
                var e = await Assert.ThrowsAsync<UpdateException>(() => u2.Download(m, null, CancellationToken.None));
                Assert.Equal(UpdateProblem.Network, e.Kind);
                Assert.Contains("riprenderà", e.Message);
            }
        }

        sealed class FailingHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { throw new HttpRequestException("No such host is known."); }
        }

        [Fact]
        public async Task Discards_a_download_whose_hash_differs()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1", tamper: x => x.Asset.Sha256 = new string('0', 64));
                var e = await Assert.ThrowsAsync<UpdateException>(() => r.Updater().Download(m, null, CancellationToken.None));
                Assert.Equal(UpdateProblem.Integrity, e.Kind);
                Assert.Empty(Directory.GetFiles(Path.Combine(r.Fx.Root, "UserData", "launcher-update"), "*.zip*"));
            }
        }

        [Fact]
        public async Task Refuses_to_go_back_to_an_older_version()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.2.0");
                Assert.Equal(UpdateProblem.Signature, (await Assert.ThrowsAsync<UpdateException>(() => r.Updater("1.3.0").Download(m, null, CancellationToken.None))).Kind);
            }
        }
    }

    sealed class SyncProgress<T> : IProgress<T> { readonly Action<T> a; public SyncProgress(Action<T> act) { a = act; } public void Report(T v) { a(v); } }

    public class StageAndSwapTests
    {
        [Fact]
        public async Task Stages_only_the_launchers_own_files()
        {
            using (var r = new Release())
            {
                var m = r.Publish("1.3.1", r.Zip("1.3.1", ("payload.dll", new byte[] { 1 })));
                var u = r.Updater();
                var zip = await u.Download(m, null, CancellationToken.None);
                Assert.Equal(UpdateProblem.Signature, Assert.Throws<UpdateException>(() => u.Stage(zip, m)).Kind);
            }
        }

        [Fact]
        public async Task Rejects_a_package_whose_launcher_is_another_version()
        {
            using (var r = new Release())
            {
                var zip = r.Zip("1.3.0");
                var m = r.Publish("1.3.1", zip);
                var u = r.Updater();
                var file = await u.Download(m, null, CancellationToken.None);
                Assert.Contains("1.3.0", Assert.Throws<UpdateException>(() => u.Stage(file, m)).Message);
            }
        }

        sealed class Host : ISwapHost
        {
            public bool Exits = true, Healthy = true; public readonly List<string> Started = new List<string>();
            public string SeenLauncher;
            public bool WaitForExit(int pid, TimeSpan t) => Exits;
            public bool StartAndConfirm(string exe, string health, string v, TimeSpan t, out string why)
            {
                SeenLauncher = Encoding.ASCII.GetString(File.ReadAllBytes(exe), 200, 20);
                why = Healthy ? null : "si è chiuso subito (codice 1)";
                if (Healthy) Swap.ReportHealthy(health, v);
                return Healthy;
            }
            public void Start(string exe, string args) => Started.Add(Path.GetFileName(exe) + " " + args);
        }

        async Task<(Release r, SwapArgs a)> Ready(string launcherName = LauncherFiles.Launcher)
        {
            var r = new Release();
            r.Fx.Write(launcherName, Release.Exe("1.3.0"));
            r.Fx.Write(LauncherFiles.Fix, Release.Exe("1.3.0"));
            r.Fx.Write("UserData/launcher.ini", "update_auto = on\n");
            var m = r.Publish("1.3.1");
            var u = r.Updater();
            var staging = u.Stage(await u.Download(m, null, CancellationToken.None), m);
            var psi = u.HandOff(staging, m, 4242, launcherName);
            var args = SwapArgs.Parse(SplitArgs(psi.Arguments));
            Assert.Equal(4242, args.Pid);
            Assert.True(File.Exists(psi.FileName) && psi.FileName.Contains(Path.Combine("launcher-update", "run")), "the updater runs from its own copy");
            return (r, args);
        }

        static string[] SplitArgs(string s) => System.Text.RegularExpressions.Regex.Matches(s, "\"([^\"]*)\"").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).ToArray();

        [Fact]
        public async Task Replaces_the_programs_starts_the_new_launcher_and_keeps_settings()
        {
            var (r, a) = await Ready();
            using (r)
            {
                var host = new Host();
                Assert.Equal(0, Swap.Run(a, host, s => { }));
                Assert.StartsWith("version 1.3.1", host.SeenLauncher);
                Assert.True(File.Exists(r.Fx.P(LauncherFiles.Updater)), "the updater is installed beside the launcher");
                Assert.Equal("update_auto = on\n", r.Fx.Read("UserData/launcher.ini"));
                Assert.Contains("result = ok", SelfUpdater.LastResult(r.Fx.Root));
                var backup = Directory.GetDirectories(r.Fx.P("UserData/launcher-backups")).Single();
                Assert.StartsWith("version 1.3.0", Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(backup, LauncherFiles.Launcher)), 200, 20));
            }
        }

        [Fact]
        public async Task Puts_the_previous_launcher_back_when_the_new_one_fails()
        {
            var (r, a) = await Ready();
            using (r)
            {
                var host = new Host { Healthy = false };
                Assert.Equal(1, Swap.Run(a, host, s => { }));
                Assert.StartsWith("version 1.3.0", Encoding.ASCII.GetString(File.ReadAllBytes(r.Fx.P(LauncherFiles.Launcher)), 200, 20));
                Assert.StartsWith("version 1.3.0", Encoding.ASCII.GetString(File.ReadAllBytes(r.Fx.P(LauncherFiles.Fix)), 200, 20));
                Assert.False(File.Exists(r.Fx.P(LauncherFiles.Updater)), "a file the update added is removed again");
                Assert.Single(host.Started);
                Assert.StartsWith(LauncherFiles.Launcher + " " + Swap.FailedArg, host.Started[0]);
                Assert.Contains("result = failed", SelfUpdater.LastResult(r.Fx.Root));
            }
        }

        // The new launcher, at its start, confirms and also tidies UserData\launcher-update: the tidying must not take
        // away the confirmation the updater is still waiting for (it did, and every update was undone after two minutes).
        sealed class StartingLauncher : ISwapHost
        {
            public bool WaitForExit(int pid, TimeSpan t) => true;
            public bool StartAndConfirm(string exe, string health, string v, TimeSpan t, out string why)
            {
                Swap.ReportHealthy(health, v);
                new SelfUpdater(Path.GetDirectoryName(exe), v).Cleanup();
                why = File.Exists(health) && File.ReadAllText(health) == "ok " + v ? null : "nessuna conferma";
                return why == null;
            }
            public void Start(string exe, string args) { }
        }

        [Fact]
        public async Task The_new_launchers_start_up_cleanup_keeps_the_confirmation_the_updater_waits_for()
        {
            var (r, a) = await Ready();
            using (r)
            {
                Assert.Equal(0, Swap.Run(a, new StartingLauncher(), s => { }));
                Assert.Contains("result = ok", SelfUpdater.LastResult(r.Fx.Root));
            }
        }

        [Fact]
        public void Cleanup_removes_only_leftovers_of_earlier_updates()
        {
            using (var fx = new Fixture())
            {
                var u = new SelfUpdater(fx.Root, "1.3.1");
                fx.Write("UserData/launcher-update/health-old.txt", "ok 1.3.0");
                fx.Write("UserData/launcher-update/staging-1.3.0/GIMZZY Launcher.exe", "x");
                fx.Write("UserData/launcher-update/health-now.txt", "ok 1.3.1");
                fx.Write("UserData/launcher-update/staging-1.3.1/GIMZZY Launcher.exe", "x");
                var past = DateTime.UtcNow.AddHours(-2);
                File.SetLastWriteTimeUtc(fx.P("UserData/launcher-update/health-old.txt"), past);
                File.SetLastWriteTimeUtc(fx.P("UserData/launcher-update/staging-1.3.0/GIMZZY Launcher.exe"), past);
                Directory.SetLastWriteTimeUtc(fx.P("UserData/launcher-update/staging-1.3.0"), past);
                u.Cleanup();
                Assert.False(File.Exists(fx.P("UserData/launcher-update/health-old.txt")));
                Assert.False(Directory.Exists(fx.P("UserData/launcher-update/staging-1.3.0")));
                Assert.True(File.Exists(fx.P("UserData/launcher-update/health-now.txt")));
                Assert.True(Directory.Exists(fx.P("UserData/launcher-update/staging-1.3.1")));
            }
        }

        [Fact]
        public async Task Changes_nothing_if_the_launcher_does_not_close()
        {
            var (r, a) = await Ready();
            using (r)
            {
                var before = r.Fx.Snapshot().Where(k => !k.Key.Contains("launcher-update")).ToList();
                Assert.Equal(3, Swap.Run(a, new Host { Exits = false }, s => { }));
                Assert.Equal(before, r.Fx.Snapshot().Where(k => !k.Key.Contains("launcher-update")).ToList());
            }
        }

        [Fact]
        public async Task Keeps_a_launcher_the_user_renamed()
        {
            var (r, a) = await Ready("Il mio launcher.exe");
            using (r)
            {
                Assert.Equal(0, Swap.Run(a, new Host(), s => { }));
                Assert.StartsWith("version 1.3.1", Encoding.ASCII.GetString(File.ReadAllBytes(r.Fx.P("Il mio launcher.exe")), 200, 20));
                Assert.False(File.Exists(r.Fx.P(LauncherFiles.Launcher)));
            }
        }

        [Fact]
        public void Waits_for_a_running_install_instead_of_racing_it()
        {
            using (var fx = new Fixture())
            {
                var held = new ManualResetEventSlim(); var release = new ManualResetEventSlim();
                var t = new Thread(() => { using (InstallLock.Take(fx.Root)) { held.Set(); release.Wait(); } });
                t.Start(); held.Wait();
                try { Assert.Throws<PackageException>(() => InstallLock.Take(fx.Root, 50)); }
                finally { release.Set(); t.Join(); }
                using (InstallLock.Take(fx.Root, 1000)) { }
            }
        }
    }
}

// GIMZZY Launcher (unofficial) - updates of the launcher itself, from the GitHub Releases of one repository.
// GPL-3.0-or-later. Self-contained (no WPF) so the tests build it on any OS, and shared with GIMZZY Updater.exe.
//
// Trust: the release workflow signs launcher-update.json with a private key kept only in the repository's secrets;
// the public key is built in below. A manifest is used only if its signature verifies, it names this product and the
// stable channel, it is newer than what runs, and its download points into this repository's releases. The download
// must then have the size and SHA-256 the signed manifest states. Nothing else (no GitHub token, no other host) is used.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher.SelfUpdate
{
    public sealed class UpdateSource
    {
        public string ManifestUrl, SignatureUrl, AssetPrefix;
        public string[] Hosts;
        // Trusted signing keys. Normally one; during a key change the new one is added next to the old
        // (see SECURITY.md), so launchers already installed move to it without a manual reinstall.
        public RSAParameters[] Keys;

        // The one authorised source: https://github.com/andrew14420100/Launcher, stable releases only
        // ("latest" never points at a pre-release or a draft).
        public static UpdateSource GitHub()
        {
            const string releases = "https://github.com/andrew14420100/Launcher/releases/";
            return new UpdateSource
            {
                ManifestUrl = releases + "latest/download/launcher-update.json",
                SignatureUrl = releases + "latest/download/launcher-update.json.sig",
                AssetPrefix = releases + "download/v",
                Hosts = new[] { "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "github-releases.githubusercontent.com" },
                Keys = new[]
                {
                    // tools/launcher-signing-public.pem (RSA 3072). The private half is the LAUNCHER_SIGNING_KEY secret.
                    new RSAParameters
                    {
                    Modulus = Convert.FromBase64String("3hWiD0793KK1TIM0UIjtdUOIN0ggmcV/xUfs5XaiSnTsq1o9zczdARmS++VU00oHDCgZzWjxJmIi1HpFiujcgsoFJ5+K9EuCFB3cjHwrtkcdQ3Hk2ICCud32mgSq+rMQITeh/FVywB8w5nFeH8VpCOsKqA3gbKQtWprOQM4p9PGtDg93LcYlmR3hnYHzhbpU/Leg9dDRo21vBi6VEuKrAqdaDoDB5GUk32R+8S9Qugm8FSGrYgzndjENA/8eG1ss3Bh6Uh9zndv4Ygncgby/tFqgdhR7R5MC6LgQNijlevE+OzuPal44G4NT8heowXRo8kO08FGivJ7H5erfJO0HRRY/4m9dO8xnHtej8k1kdOqpUH1LPx3iMXmcx7sxZIXykr2iAPJtq8eBxdCQ20BXxfzd5+1AZfv4GyFbGPany6s85mWUyuc8BuMuixEdX6xCL0OKFypkHgrmIWG4YOU+FSEEKnuY0gveSX7n6lDRt3V4Ij0Hc/XA4JLfrvZ9VKtt"),
                    Exponent = Convert.FromBase64String("AQAB"),
                    },
                },
            };
        }
    }

    public static class LauncherFiles
    {
        public const string Launcher = "GIMZZY Launcher.exe", Updater = "GIMZZY Updater.exe", Fix = "APPLICA-FIX.exe";
        public static readonly string[] Programs = { Launcher, Updater, Fix };
        // What a launcher release may contain: its three programs and plain-text notes beside them. Nothing else.
        public static bool Allowed(string path) { return !path.Contains("/") && (Programs.Contains(path, StringComparer.OrdinalIgnoreCase) || Regex.IsMatch(path, @"^[A-Za-z0-9 ._-]+\.txt$")); }
    }

    [DataContract]
    public sealed class LauncherAsset
    {
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "url")] public string Url;
        [DataMember(Name = "sha256")] public string Sha256;
        [DataMember(Name = "size")] public long Size;
    }

    [DataContract]
    public sealed class LauncherManifest
    {
        [DataMember(Name = "schema")] public int Schema;
        [DataMember(Name = "product")] public string Product;
        [DataMember(Name = "channel")] public string Channel;
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "published")] public string Published;
        [DataMember(Name = "notes")] public string Notes;
        [DataMember(Name = "min_version", IsRequired = false)] public string MinVersion;
        [DataMember(Name = "asset")] public LauncherAsset Asset;

        public static LauncherManifest Parse(byte[] json)
        {
            using (var ms = new MemoryStream(json)) return (LauncherManifest)new DataContractJsonSerializer(typeof(LauncherManifest)).ReadObject(ms);
        }
        public byte[] ToJson()
        {
            using (var ms = new MemoryStream()) { new DataContractJsonSerializer(typeof(LauncherManifest)).WriteObject(ms, this); return ms.ToArray(); }
        }
    }

    public enum UpdateProblem { Network, Signature, Integrity, Space, Busy, Permission, Install }

    public class UpdateException : Exception
    {
        public readonly UpdateProblem Kind;
        public DateTime? Until;   // Busy: when GitHub lifts its limit
        public UpdateException(UpdateProblem kind, string message, Exception inner = null) : base(message, inner) { Kind = kind; }
    }

    public sealed class DownloadProgress
    {
        public long Done, Total; public double BytesPerSecond;
        public int Percent => Total > 0 ? (int)Math.Min(100, Done * 100 / Total) : 0;
    }

    public static class ManifestCheck
    {
        static readonly Regex Stable = new Regex(@"^\d{1,4}\.\d{1,4}\.\d{1,6}$");

        // Signature first (over the exact bytes), then every field the update depends on.
        public static LauncherManifest Verify(byte[] json, byte[] signatureFile, UpdateSource src)
        {
            byte[] sig;
            try { sig = Convert.FromBase64String(Encoding.ASCII.GetString(signatureFile).Trim()); }
            catch (FormatException) { throw new UpdateException(UpdateProblem.Signature, "La firma dell'aggiornamento non è leggibile: aggiornamento ignorato."); }
            bool ok;
            ok = false;
            foreach (var key in src.Keys ?? new RSAParameters[0])
                using (var rsa = RSA.Create()) { rsa.ImportParameters(key); if (rsa.VerifyData(json, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) { ok = true; break; } }
            if (!ok) throw new UpdateException(UpdateProblem.Signature, "La firma dell'aggiornamento non è valida: non proviene dal repository autorizzato o è stato alterato. Aggiornamento ignorato.");
            LauncherManifest m;
            try { m = LauncherManifest.Parse(json); }
            catch (Exception e) { throw new UpdateException(UpdateProblem.Signature, "Il manifesto dell'aggiornamento non è valido.", e); }
            string bad = null;
            if (m == null || m.Schema != 1) bad = "formato del manifesto non supportato";
            else if (m.Product != "gimzzy-launcher") bad = "il manifesto non riguarda questo launcher";
            else if (m.Channel != "stable") bad = "non è una versione stabile";
            else if (m.Version == null || !Stable.IsMatch(m.Version)) bad = "numero di versione non valido";
            else if (m.Asset == null || m.Asset.Url == null || !m.Asset.Url.StartsWith(src.AssetPrefix + m.Version + "/", StringComparison.Ordinal)) bad = "il download non è nel repository autorizzato";
            else if (m.Asset.Sha256 == null || !Regex.IsMatch(m.Asset.Sha256, "^[0-9a-f]{64}$")) bad = "manca l'hash SHA-256 del download";
            else if (m.Asset.Size < 1024 || m.Asset.Size > (300L << 20)) bad = "dimensione del download non valida";
            if (bad != null) throw new UpdateException(UpdateProblem.Signature, "Aggiornamento ignorato: " + bad + ".");
            return m;
        }
    }

    // HTTPS only, to the listed hosts only (redirects checked one by one), with resume, retries and an idle timeout.
    public sealed class Http : IDisposable
    {
        readonly HttpClient client; readonly UpdateSource src;
        public TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);
        public int Attempts = 4;
        public Func<int, TimeSpan> Backoff = i => TimeSpan.FromSeconds(2 << i);
        public Func<long> MaxBytesPerSecond = () => 0;   // 0: no limit; read again at every chunk, so a change applies at once
        public Func<bool> Paused = () => false;          // while true the download waits (the game is running, for example)
        public string NotFoundMessage = "Nessuna versione del launcher è ancora pubblicata.";

        // Interface tests only (--uitest): requests for the authorised hosts are served by a local copy of GitHub on this
        // computer. Set at start from the command line, loopback addresses only; every check on the address the launcher
        // asked for, on sizes, SHA-256 and signatures stays as it is.
        public static Uri Mirror;
        public static bool SetMirror(string origin) { Mirror = MirrorOf(origin); return Mirror != null; }
        public static Uri MirrorOf(string origin)
            => Uri.TryCreate(origin, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttp && u.IsLoopback && u.AbsolutePath == "/" && string.IsNullOrEmpty(u.Query) ? u : null;

        public Http(UpdateSource source, HttpMessageHandler handler = null)
        {
            src = source;
            if (handler == null)
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                handler = new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None, UseProxy = true };
            }
            client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GIMZZY-Launcher-Updater/1");
        }

        void Allowed(Uri u)
        {
            if (u.Scheme != Uri.UriSchemeHttps || !src.Hosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase) || !u.IsDefaultPort)
                throw new UpdateException(UpdateProblem.Signature, "Indirizzo di aggiornamento non autorizzato (" + u.Scheme + "://" + u.Host + "): download interrotto.");
        }

        async Task<HttpResponseMessage> Send(string url, long from, CancellationToken ct)
        {
            var u = new Uri(url);
            for (int hop = 0; hop < 6; hop++)
            {
                Allowed(u);
                var req = new HttpRequestMessage(HttpMethod.Get, Mirror == null ? u : new Uri(Mirror, u.Host + u.PathAndQuery));
                if (from > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, null);
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(IdleTimeout);
                    HttpResponseMessage res;
                    try { res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Il server non risponde."); }
                    int code = (int)res.StatusCode;
                    if (code >= 300 && code < 400 && res.Headers.Location != null)
                    {
                        u = res.Headers.Location.IsAbsoluteUri ? res.Headers.Location : new Uri(u, res.Headers.Location);
                        res.Dispose(); continue;
                    }
                    return res;
                }
            }
            throw new IOException("Troppi reindirizzamenti.");
        }

        public async Task<byte[]> GetSmall(string url, int max, CancellationToken ct)
        {
            return await Retry(async () =>
            {
                using (var res = await Send(url, 0, ct).ConfigureAwait(false))
                {
                    if (res.StatusCode == HttpStatusCode.NotFound) throw new UpdateException(UpdateProblem.Network, NotFoundMessage);
                    Limited(res);
                    if (!res.IsSuccessStatusCode) throw new IOException("Risposta " + (int)res.StatusCode + " dal server degli aggiornamenti.");
                    using (var s = await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var ms = new MemoryStream())
                    {
                        var buf = new byte[16384]; int n;
                        while ((n = await ReadIdle(s, buf, ct).ConfigureAwait(false)) > 0) { ms.Write(buf, 0, n); if (ms.Length > max) throw new UpdateException(UpdateProblem.Signature, "Risposta troppo grande."); }
                        return ms.ToArray();
                    }
                }
            }, ct).ConfigureAwait(false);
        }

        // Into file (resuming a .part already there), exactly `size` bytes.
        public async Task Download(string url, string file, long size, IProgress<DownloadProgress> progress, CancellationToken ct)
        {
            var part = file + ".part";
            await Retry(async () =>
            {
                await WhilePaused(ct).ConfigureAwait(false);
                long have = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (have > size) { File.Delete(part); have = 0; }
                if (have == size) return 0;
                using (var res = await Send(url, have, ct).ConfigureAwait(false))
                {
                    Limited(res);
                    // the part on disk does not fit the file on the server any more: start again from zero on the next attempt
                    if ((int)res.StatusCode == 416) { File.Delete(part); throw new IOException("La parte già scaricata non corrisponde più al file pubblicato."); }
                    // an error is retried as it is, never taken for the file (nor for a restart from zero)
                    if (!res.IsSuccessStatusCode) throw new IOException("Risposta " + (int)res.StatusCode + " dal server degli aggiornamenti.");
                    if (have > 0 && res.StatusCode != HttpStatusCode.PartialContent) have = 0;   // no resume offered: from the start
                    long total = have + (res.Content.Headers.ContentLength ?? (size - have));
                    if (total != size) throw new UpdateException(UpdateProblem.Integrity, "La dimensione del download non è quella dichiarata dall'aggiornamento firmato.");
                    using (var s = await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var f = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                    {
                        var buf = new byte[1 << 16]; int n; long done = have;
                        var sw = Stopwatch.StartNew(); long mark = done; double speed = 0; TimeSpan last = TimeSpan.Zero;
                        var pace = Stopwatch.StartNew(); long paced = 0;
                        while ((n = await ReadIdle(s, buf, ct).ConfigureAwait(false)) > 0)
                        {
                            done += n;
                            // the speed limit: the bytes so far may not arrive sooner than the limit allows; reading waits for them
                            long limit = MaxBytesPerSecond();
                            if (limit > 0)
                            {
                                paced += n;
                                var due = TimeSpan.FromSeconds((double)paced / limit) - pace.Elapsed;
                                if (due > TimeSpan.Zero) await Task.Delay(due < TimeSpan.FromSeconds(2) ? due : TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                                if (pace.Elapsed > TimeSpan.FromSeconds(4)) { pace.Restart(); paced = 0; }   // a fresh window, so a limit raised later applies quickly
                            }
                            else { pace.Restart(); paced = 0; }
                            if (Paused()) { await f.FlushAsync(ct).ConfigureAwait(false); await WhilePaused(ct).ConfigureAwait(false); pace.Restart(); paced = 0; }
                            if (done > size) throw new UpdateException(UpdateProblem.Integrity, "Il download supera la dimensione dichiarata.");
                            await f.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            var now = sw.Elapsed;
                            if (now - last >= TimeSpan.FromMilliseconds(400) || done == size)
                            {
                                double inst = (done - mark) / Math.Max(0.001, (now - last).TotalSeconds);
                                speed = speed <= 0 ? inst : speed * 0.7 + inst * 0.3;
                                mark = done; last = now;
                                progress?.Report(new DownloadProgress { Done = done, Total = size, BytesPerSecond = speed });
                            }
                        }
                        if (done != size) throw new IOException("Connessione interrotta durante il download.");
                    }
                }
                return 0;
            }, ct).ConfigureAwait(false);
        }

        // GitHub's limit on requests without an account (60 an hour per address): retrying only spends the next ones, so
        // the user is told when it lifts instead
        public static void Limited(HttpResponseMessage res)
        {
            int code = (int)res.StatusCode;
            if (code != 403 && code != 429) return;
            string Header(string n) => res.Headers.TryGetValues(n, out var v) ? v.FirstOrDefault() : null;
            DateTime? until = null;
            if (long.TryParse(Header("X-RateLimit-Reset"), out var epoch) && epoch > 0) until = DateTimeOffset.FromUnixTimeSeconds(epoch).LocalDateTime;
            else if (res.Headers.RetryAfter?.Delta is TimeSpan d) until = DateTime.Now + d;
            if (code == 403 && Header("X-RateLimit-Remaining") != "0" && res.Headers.RetryAfter == null) return;
            throw new UpdateException(UpdateProblem.Busy, "GitHub ha raggiunto il limite di richieste per questa connessione" +
                (until != null ? ": riprova dopo le " + until.Value.ToString("HH:mm") + "." : ": riprova tra un'ora.") + " Non è stato scaricato nulla.")
                { Until = until ?? DateTime.Now.AddHours(1) };
        }

        async Task WhilePaused(CancellationToken ct) { while (Paused()) await Task.Delay(1000, ct).ConfigureAwait(false); }

        async Task<int> ReadIdle(Stream s, byte[] buf, CancellationToken ct)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(IdleTimeout);
                var read = s.ReadAsync(buf, 0, buf.Length, cts.Token);
                var done = await Task.WhenAny(read, Task.Delay(Timeout.Infinite, cts.Token)).ConfigureAwait(false);
                if (done != read)
                {
                    ct.ThrowIfCancellationRequested();
                    throw new IOException("La connessione si è fermata.");
                }
                return await read.ConfigureAwait(false);
            }
        }

        async Task<T> Retry<T>(Func<Task<T>> work, CancellationToken ct)
        {
            for (int i = 0; ; i++)
            {
                try { return await work().ConfigureAwait(false); }
                catch (Exception e) when ((e is IOException || e is HttpRequestException) && !ct.IsCancellationRequested && i + 1 < Attempts)
                {
                    await Task.Delay(Backoff(i), ct).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException || e is HttpRequestException)
                {
                    throw new UpdateException(UpdateProblem.Network, "Connessione non riuscita: " + e.Message + " Riprova più tardi; il download riprenderà da dove si è fermato.", e);
                }
            }
        }

        public void Dispose() { client.Dispose(); }
    }

    // The launcher's side: check, download, verify, stage, hand over to the updater.
    public sealed class SelfUpdater
    {
        public readonly string Root, Current;
        readonly UpdateSource src; readonly Func<HttpMessageHandler> handler;
        public Func<string, string> ReadVersion = path => FileVersionInfo.GetVersionInfo(path).ProductVersion;
        public Func<int, TimeSpan> Backoff = i => TimeSpan.FromSeconds(2 << i);
        public Func<long> MaxBytesPerSecond = () => 0;
        public Func<bool> Paused = () => false;

        public SelfUpdater(string root, string currentVersion, UpdateSource source = null, Func<HttpMessageHandler> handlerFactory = null)
        {
            Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar); Current = currentVersion; src = source ?? UpdateSource.GitHub(); handler = handlerFactory;
        }
        public string Work => Path.Combine(Root, "UserData", "launcher-update");

        Http NewHttp() { return new Http(src, handler?.Invoke()) { Backoff = Backoff, MaxBytesPerSecond = MaxBytesPerSecond, Paused = Paused }; }

        // The newest stable release when it is newer than this launcher; null when this one is up to date.
        public async Task<LauncherManifest> Check(CancellationToken ct)
        {
            using (var http = NewHttp())
            {
                var json = await http.GetSmall(src.ManifestUrl, 256 * 1024, ct).ConfigureAwait(false);
                var sig = await http.GetSmall(src.SignatureUrl, 8 * 1024, ct).ConfigureAwait(false);
                var m = ManifestCheck.Verify(json, sig, src);
                if (Semver.Compare(m.Version, Current) <= 0) return null;
                if (!string.IsNullOrEmpty(m.MinVersion) && Semver.Compare(Current, m.MinVersion) < 0)
                    throw new UpdateException(UpdateProblem.Install, "La versione " + m.Version + " richiede di installare prima a mano il launcher " + m.MinVersion + " dal sito del progetto.");
                return m;
            }
        }

        public async Task<string> Download(LauncherManifest m, IProgress<DownloadProgress> progress, CancellationToken ct)
        {
            if (Semver.Compare(m.Version, Current) <= 0) throw new UpdateException(UpdateProblem.Signature, "Aggiornamento verso una versione non successiva rifiutato.");
            Directory.CreateDirectory(Work);
            var file = Path.Combine(Work, "launcher-" + m.Version + ".zip");
            if (File.Exists(file) && new FileInfo(file).Length == m.Asset.Size && Sha256Text.Same(Sha256Text.OfFile(file), m.Asset.Sha256)) return file;
            long free = PackageInstaller.FreeBytes(Root);
            long need = m.Asset.Size * 4 + (64L << 20);
            if (free >= 0 && free < need) throw new UpdateException(UpdateProblem.Space, "Spazio insufficiente sul disco del launcher: servono " + PackageInstaller.Size(need) + ", liberi " + PackageInstaller.Size(free) + ".");
            foreach (var old in Directory.GetFiles(Work, "launcher-*.zip*").Where(f => !Path.GetFileName(f).StartsWith("launcher-" + m.Version + ".zip", StringComparison.Ordinal))) try { File.Delete(old); } catch { }
            using (var http = NewHttp()) await http.Download(m.Asset.Url, file, m.Asset.Size, progress, ct).ConfigureAwait(false);
            var part = file + ".part";
            var hash = Sha256Text.OfFile(part);
            if (!Sha256Text.Same(hash, m.Asset.Sha256)) { File.Delete(part); throw new UpdateException(UpdateProblem.Integrity, "Il file scaricato non ha l'hash SHA-256 dichiarato dall'aggiornamento firmato: scartato."); }
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
            return file;
        }

        // The archive extracted and checked: only the launcher's own files, each a Windows program of the stated version.
        public string Stage(string zip, LauncherManifest m)
        {
            if (!Sha256Text.Same(Sha256Text.OfFile(zip), m.Asset.Sha256)) throw new UpdateException(UpdateProblem.Integrity, "Il pacchetto dell'aggiornamento è cambiato dopo la verifica: scartato.");
            var dir = Path.Combine(Work, "staging-" + m.Version);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            try
            {
                using (var z = PackageInstaller.OpenZip(zip))
                {
                    var scan = SafeZip.Scan(z);
                    var stray = scan.Files.FirstOrDefault(f => !LauncherFiles.Allowed(f.Path));
                    if (stray != null) throw new UpdateException(UpdateProblem.Signature, "Il pacchetto del launcher contiene un file non previsto (" + stray.Path + "): rifiutato.");
                    foreach (var f in scan.Files) SafeZip.Extract(f, dir, f.Path, null, CancellationToken.None);
                }
                foreach (var need in new[] { LauncherFiles.Launcher, LauncherFiles.Updater })
                    if (!File.Exists(Path.Combine(dir, need))) throw new UpdateException(UpdateProblem.Integrity, "Nel pacchetto del launcher manca " + need + ".");
                foreach (var exe in LauncherFiles.Programs.Select(p => Path.Combine(dir, p)).Where(File.Exists))
                {
                    var head = new byte[2]; using (var s = File.OpenRead(exe)) s.Read(head, 0, 2);
                    if (head[0] != 'M' || head[1] != 'Z') throw new UpdateException(UpdateProblem.Integrity, Path.GetFileName(exe) + " non è un programma Windows valido.");
                }
                var v = ReadVersion(Path.Combine(dir, LauncherFiles.Launcher));
                if (v == null || Semver.Compare(v, m.Version) != 0) throw new UpdateException(UpdateProblem.Integrity, "Il launcher scaricato dichiara la versione " + (v ?? "?") + " invece di " + m.Version + ": rifiutato.");
                return dir;
            }
            catch (PackageException e) { try { Directory.Delete(dir, true); } catch { } throw new UpdateException(e.Kind == ProblemKind.Security ? UpdateProblem.Signature : UpdateProblem.Integrity, e.Message, e); }
            catch { try { Directory.Delete(dir, true); } catch { } throw; }
        }

        // The updater runs from its own copy (never from the files it replaces) and waits for this process to end.
        public ProcessStartInfo HandOff(string staging, LauncherManifest m, int pid, string launcherExeName)
        {
            var run = Path.Combine(Work, "run");
            if (Directory.Exists(run)) try { Directory.Delete(run, true); } catch { }
            Directory.CreateDirectory(run);
            var exe = Path.Combine(run, LauncherFiles.Updater);
            File.Copy(Path.Combine(staging, LauncherFiles.Updater), exe, true);
            var args = new SwapArgs { Root = Root, Staging = staging, Pid = pid, From = Current, To = m.Version, LauncherName = launcherExeName };
            return new ProcessStartInfo(exe, args.ToCommandLine()) { UseShellExecute = false, WorkingDirectory = run, CreateNoWindow = true };
        }

        // Leftovers of earlier updates: staging folders, the updater's copy and its confirmation files. Anything touched
        // in the last hour may belong to an update still being handed over (the new launcher runs this at its start
        // while GIMZZY Updater.exe still waits for its confirmation), so it stays for a later start.
        public void Cleanup() { Cleanup(DateTime.UtcNow - TimeSpan.FromHours(1)); }
        public void Cleanup(DateTime olderThanUtc)
        {
            try
            {
                if (!Directory.Exists(Work)) return;
                Func<string, bool> old = path => Directory.GetLastWriteTimeUtc(path) < olderThanUtc && (!File.Exists(path) || File.GetLastWriteTimeUtc(path) < olderThanUtc);
                foreach (var d in Directory.GetDirectories(Work, "staging-*").Where(old)) try { Directory.Delete(d, true); } catch { }
                var run = Path.Combine(Work, "run"); if (Directory.Exists(run) && old(run)) try { Directory.Delete(run, true); } catch { }
                foreach (var f in Directory.GetFiles(Work, "health-*").Where(old)) try { File.Delete(f); } catch { }
                foreach (var f in Directory.GetFiles(Work, "launcher-*.zip")) { var v = Regex.Match(Path.GetFileName(f), @"launcher-(.+)\.zip$").Groups[1].Value; if (Semver.Compare(v, Current) <= 0) try { File.Delete(f); } catch { } }
            }
            catch { }
        }

        public static string LastResult(string root)
        {
            var f = Path.Combine(root, "UserData", "launcher-update", "last-update.ini");
            return File.Exists(f) ? File.ReadAllText(f) : null;
        }
    }

    // One argument on a Windows command line, read back exactly by CommandLineToArgvW (the runtime of every program
    // the launcher starts): quotes escaped, and the backslashes before a quote or before the closing quote doubled, so a
    // path that ends with \ (D:\) or an argument with " cannot run into the next one.
    public static class CommandLine
    {
        public static string Quote(string s)
        {
            s = s ?? "";
            if (s.Length > 0 && s.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return s;
            var b = new StringBuilder("\"");
            int slashes = 0;
            foreach (var c in s)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') b.Append('\\', slashes * 2 + 1).Append('"');
                else b.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            return b.Append('\\', slashes * 2).Append('"').ToString();
        }
        public static string Join(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));
    }

    public sealed class SwapArgs
    {
        public string Root, Staging, From, To, LauncherName; public int Pid;
        public string ToCommandLine()
        {
            return string.Join(" ", new[] { "--root", Root, "--staging", Staging, "--pid", Pid.ToString(CultureInfo.InvariantCulture), "--from", From, "--to", To, "--launcher", LauncherName }.Select(Quote));
        }
        static string Quote(string s) => CommandLine.Quote(s.Replace("\"", ""));
        public static SwapArgs Parse(string[] a)
        {
            Func<string, string> get = k => { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; };
            int pid; int.TryParse(get("--pid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);
            var r = new SwapArgs { Root = get("--root"), Staging = get("--staging"), Pid = pid, From = get("--from"), To = get("--to"), LauncherName = get("--launcher") ?? LauncherFiles.Launcher };
            if (r.Root == null || r.Staging == null || r.To == null) throw new ArgumentException("argomenti mancanti");
            if (r.LauncherName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !r.LauncherName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("nome del launcher non valido");
            return r;
        }
    }

    // What the updater needs from the system, replaceable in tests.
    public interface ISwapHost
    {
        bool WaitForExit(int pid, TimeSpan timeout);
        // Starts the launcher and waits for it to report that it works (health file) or to fail.
        bool StartAndConfirm(string exe, string healthFile, string expectVersion, TimeSpan timeout, out string why);
        void Start(string exe, string args);
    }

    // The updater's side: runs while the launcher is closed. Every file it replaces is copied first; the new launcher
    // must start and confirm it works, otherwise the previous files go back and the previous launcher is started again.
    public static class Swap
    {
        public const string PostUpdateArg = "--post-update", FailedArg = "--update-failed";

        public static int Run(SwapArgs a, ISwapHost host, Action<string> log, TimeSpan? confirm = null)
        {
            var work = Path.Combine(a.Root, "UserData", "launcher-update");
            Directory.CreateDirectory(work);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var clock = Stopwatch.StartNew();
            Action<string> step = m => log("[" + (clock.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s] " + m);
            step("update " + a.From + " -> " + a.To + " in " + a.Root + " (launcher \"" + a.LauncherName + "\", staging " + a.Staging + ")");
            if (a.Pid > 0)
            {
                step("waiting for the launcher (pid " + a.Pid + ") to close");
                if (!host.WaitForExit(a.Pid, TimeSpan.FromSeconds(90)))
                {
                    step("the launcher did not close within 90 s; nothing changed");
                    Result(work, "failed", a, "il launcher non si è chiuso entro 90 secondi: nessun file è stato cambiato");
                    return 3;
                }
                step("launcher closed");
            }
            InstallLock guard;
            try { guard = InstallLock.Take(a.Root, 120000); }
            catch (PackageException e) { step("install lock not taken: " + e.Message); Result(work, "failed", a, e.Message); host.Start(Path.Combine(a.Root, a.LauncherName), FailedArg + " \"" + e.Message + "\""); return 4; }
            using (guard)
            {
                step("install lock taken");
                var backup = Path.Combine(a.Root, "UserData", "launcher-backups", Regex.Replace(a.From ?? "?", "[^0-9A-Za-z.-]", "_") + "_" + stamp);
                var created = new List<string>(); var replaced = new List<string>();
                var files = Directory.GetFiles(a.Staging).Select(Path.GetFileName).Where(LauncherFiles.Allowed).ToList();
                try
                {
                    Directory.CreateDirectory(backup);
                    foreach (var name in files)
                    {
                        var target = Path.Combine(a.Root, Target(name, a));
                        if (File.Exists(target)) { Retry(() => File.Copy(target, Path.Combine(backup, Path.GetFileName(target)), true), "copiare " + target + " nel backup", step); replaced.Add(target); }
                        else created.Add(target);
                    }
                    step("backup of " + replaced.Count + " files in " + backup);
                    foreach (var name in files)
                    {
                        var target = Path.Combine(a.Root, Target(name, a));
                        var tmp = target + ".nuovo";
                        File.Copy(Path.Combine(a.Staging, name), tmp, true);
                        Retry(() => { if (File.Exists(target)) File.Delete(target); File.Move(tmp, target); }, "sostituire " + target, step);
                    }
                    step("files replaced: " + string.Join(", ", files));
                    var health = Path.Combine(work, "health-" + stamp + ".txt");
                    var wait = confirm ?? TimeSpan.FromSeconds(120);
                    step("starting the new launcher, waiting up to " + (int)wait.TotalSeconds + " s for its confirmation in " + health);
                    string why;
                    if (!host.StartAndConfirm(Path.Combine(a.Root, a.LauncherName), health, a.To, wait, out why))
                        throw new UpdateException(UpdateProblem.Install, "il nuovo launcher non ha confermato l'avvio (" + why + ")");
                    step("new launcher " + a.To + " confirmed");
                    Result(work, "ok", a, null);
                    Prune(Path.GetDirectoryName(backup), 2);
                    try { Directory.Delete(a.Staging, true); } catch { }
                    return 0;
                }
                catch (Exception e)
                {
                    step("update failed, putting the previous launcher back: " + e);
                    try
                    {
                        foreach (var t in replaced) Retry(() => File.Copy(Path.Combine(backup, Path.GetFileName(t)), t, true), "ripristinare " + t, step);
                        foreach (var t in created) if (File.Exists(t)) Retry(() => File.Delete(t), "togliere " + t, step);
                        step("previous launcher " + a.From + " restored");
                    }
                    catch (Exception r) { step("restore failed: " + r); }
                    var reason = e.Message;
                    Result(work, "failed", a, reason);
                    host.Start(Path.Combine(a.Root, a.LauncherName), FailedArg + " \"" + reason.Replace("\"", "'") + "\"");
                    return 1;
                }
            }
        }

        // The launcher may have been renamed by the user: its new program keeps that name.
        static string Target(string name, SwapArgs a) { return name.Equals(LauncherFiles.Launcher, StringComparison.OrdinalIgnoreCase) ? a.LauncherName : name; }

        static void Result(string work, string result, SwapArgs a, string reason)
        {
            try
            {
                File.WriteAllLines(Path.Combine(work, "last-update.ini"), new[]
                {
                    "result = " + result, "from = " + a.From, "to = " + a.To, "date = " + DateTime.Now.ToString("s", CultureInfo.InvariantCulture),
                    "reason = " + (reason ?? "").Replace("\r", " ").Replace("\n", " "),
                });
            }
            catch { }
        }

        static void Prune(string dir, int keep)
        {
            try { foreach (var d in Directory.GetDirectories(dir).OrderByDescending(x => x, StringComparer.Ordinal).Skip(keep)) Directory.Delete(d, true); } catch { }
        }

        // A file held by another program (an antivirus scan, Explorer's preview) is tried again for about 25 seconds;
        // the last error names the file and what held it up.
        static void Retry(Action a, string what, Action<string> step)
        {
            for (int i = 0; ; i++)
            {
                try { a(); if (i > 0) step(what + ": riuscito al tentativo " + (i + 1)); return; }
                catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && i < 20)
                {
                    if (i == 0 || i == 10) step(what + ": " + e.GetType().Name + " " + e.Message + ", nuovo tentativo");
                    Thread.Sleep(250 + i * 100);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { throw new IOException("Impossibile " + what + ": " + e.Message, e); }
            }
        }

        // The new launcher writes "ok <version>" here once its window is up and its checks pass.
        // Written whole under another name and then renamed, so the updater never reads half of it. Returns the error, if any.
        public static string ReportHealthy(string healthFile, string version)
        {
            try
            {
                var tmp = healthFile + ".tmp";
                File.WriteAllText(tmp, "ok " + version);
                if (File.Exists(healthFile)) File.Delete(healthFile);
                File.Move(tmp, healthFile);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }

    // ISwapHost on Windows: real processes.
    public sealed class ProcessSwapHost : ISwapHost
    {
        public bool WaitForExit(int pid, TimeSpan timeout)
        {
            try { using (var p = Process.GetProcessById(pid)) return p.WaitForExit((int)timeout.TotalMilliseconds); }
            catch (ArgumentException) { return true; }   // already gone
        }

        readonly Action<string> log;
        public ProcessSwapHost(Action<string> log = null) { this.log = log ?? (m => { }); }

        public bool StartAndConfirm(string exe, string healthFile, string expectVersion, TimeSpan timeout, out string why)
        {
            why = null;
            if (File.Exists(healthFile)) File.Delete(healthFile);
            var launcherLog = Path.Combine(Path.GetDirectoryName(exe), "UserData", "logs", "launcher.log");
            long logFrom = File.Exists(launcherLog) ? new FileInfo(launcherLog).Length : 0;
            var started = Stopwatch.StartNew();
            Process p;
            try { p = Process.Start(new ProcessStartInfo(exe, Swap.PostUpdateArg + " \"" + healthFile + "\"") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); }
            catch (Exception e) { why = "avvio non riuscito: " + e.Message; return false; }
            log("new launcher started (pid " + p.Id + ")");
            bool windowSeen = false;
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                if (File.Exists(healthFile))
                {
                    string t = null; try { t = File.ReadAllText(healthFile).Trim(); } catch { }
                    if (t == "ok " + expectVersion) { log("confirmation read after " + Seconds(started) + ": " + t); return true; }
                    if (t != null && t.Length > 0) { why = "risposta inattesa \"" + t + "\" invece di \"ok " + expectVersion + "\""; break; }
                }
                if (p.HasExited) { why = "si è chiuso dopo " + Seconds(started) + " con codice " + p.ExitCode + ", senza confermare"; break; }
                if (!windowSeen) try { p.Refresh(); if (p.MainWindowHandle != IntPtr.Zero) { windowSeen = true; log("new launcher window open after " + Seconds(started)); } } catch { }
                Thread.Sleep(300);
            }
            if (why == null)
                why = "nessuna conferma entro " + (int)timeout.TotalSeconds + " secondi" + (windowSeen ? " (la finestra era aperta)" : " (la finestra non si è aperta)")
                    + (File.Exists(healthFile) ? "" : "; file di conferma assente");
            log("not confirmed: " + why);
            foreach (var l in NewLines(launcherLog, logFrom)) log("  launcher.log: " + l);
            try { if (!p.HasExited) { p.Kill(); p.WaitForExit(10000); log("new launcher closed"); } } catch { }
            return false;
        }

        static string Seconds(Stopwatch w) { return (w.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s"; }

        // What the new launcher wrote to its own log while it was being waited for (the last 40 lines).
        static IEnumerable<string> NewLines(string file, long from)
        {
            try
            {
                if (!File.Exists(file)) return new[] { "(nessun registro)" };
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (from > s.Length) from = 0;
                    s.Seek(from, SeekOrigin.Begin);
                    var lines = new StreamReader(s, Encoding.UTF8).ReadToEnd().Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();
                    return lines.Count == 0 ? new[] { "(nessuna riga nuova)" } : lines.Skip(Math.Max(0, lines.Count - 40));
                }
            }
            catch (Exception e) { return new[] { "(non leggibile: " + e.Message + ")" }; }
        }

        public void Start(string exe, string args)
        {
            try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); } catch { }
        }
    }
}

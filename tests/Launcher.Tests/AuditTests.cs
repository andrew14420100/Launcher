using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GimzzyFix;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // Problems found by reading the code rather than by a failure: large engines, threads, and operations on the engine at once.
    public class AuditTests
    {
        static byte[] BigEngine(int size, params (int at, string text)[] strings)
        {
            var b = new byte[size]; new Random(7).NextBytes(b); b[0] = (byte)'M'; b[1] = (byte)'Z';
            foreach (var (at, text) in strings) { var t = Encoding.ASCII.GetBytes(text); b[at - 1] = 0; Buffer.BlockCopy(t, 0, b, at, t.Length); b[at + t.Length] = 0; }
            return b;
        }

        [Fact]
        public void The_engine_is_read_in_one_pass_with_text_cut_by_reads_put_back_together()
        {
            var f = new Fixture();
            const int MB = 1 << 20;
            // strings across the 1 MB read boundary and at the very end, the rest noise as in a real program
            var bytes = BigEngine(3 * MB + 77,
                (MB - 9, "GIMZZY build abc LARP_WINDOW_TITLELARP_FRAME_RATE"),
                (2 * MB - 3, "GIMZZY v4.1.2 consolestream-budget frame_generation"),
                (3 * MB + 20, "GIMZZY-FIXES/1;src=x;ver=4.1.2;window-title@1:A;END"));
            f.Write("motore.exe", bytes);
            var exe = f.P("motore.exe");
            var p = EngineScanner.Scan(exe, new[] { "frame_generation", "ray_reconstruction" }, new[] { "LARP_WINDOW_TITLE", "LARP_FRAME_RATE", "LARP_HDR", "--console", "--stream-budget", "--card-budget" });
            Assert.Equal(Sha256Text.OfFile(exe), p.Sha256);   // the hash computed while reading is the file's
            Assert.True(p.Gimzzy);
            Assert.Equal(new[] { "LARP_FRAME_RATE", "LARP_WINDOW_TITLE" }, p.Env);
            Assert.Equal(new[] { "--console", "--stream-budget" }, p.Flags);   // only options the launcher knows: no noise from the bytes
            Assert.Equal(new[] { "frame_generation" }, p.Keys);
            Assert.Equal("4.1.2", p.EmbeddedVersion);

            var info = EngineInfo.Read(exe);   // the fix system reads the same file the same way, without loading it whole
            Assert.Equal(p.Sha256, info.Sha256);
            Assert.True(info.Gimzzy); Assert.Equal("4.1.2", info.Version); Assert.Equal("x", info.SourceFp);
            Assert.Equal(FixState.Applied, info.Fixes["window-title"].state);
        }

        [Fact]
        public void Printable_runs_are_never_cut_and_short_noise_is_left_out()
        {
            var data = new byte[(1 << 20) + 64];
            var word = Encoding.ASCII.GetBytes("ATTRAVERSO-IL-CONFINE");
            Buffer.BlockCopy(word, 0, data, (1 << 20) - 5, word.Length);
            data[100] = (byte)'a'; data[101] = (byte)'b';   // two letters alone: noise
            var chunks = ExeText.Chunks(new MemoryStream(data)).ToList();
            var all = string.Concat(chunks);
            Assert.Contains("\0ATTRAVERSO-IL-CONFINE\0", "\0" + all);
            Assert.DoesNotContain("ab\0", all);
            Assert.All(chunks, c => Assert.EndsWith("\0", c));
        }

        [Fact]
        public void The_list_of_ports_stays_whole_while_threads_change_it()
        {
            var f = new Fixture();
            f.Write("bin/larp.exe", Fixture.Larp("a")); f.Write("bin/version.ini", "version = 1.0.0\n");
            f.Write("ports/larp/bin/larp.exe", Fixture.Larp("b", false)); f.Write("ports/larp/bin/version.ini", "version = 0.5.0\n");
            var r = new PortRegistry(f.Root).Load();
            Assert.Equal(2, r.State.Ports.Count);
            var errors = new List<Exception>();
            var stop = DateTime.UtcNow.AddSeconds(2);
            var work = new[]
            {
                (Action)(() => { r.Activate(r.State.Ports[DateTime.UtcNow.Millisecond % 2].Id); }),
                () => r.MarkRun(true, "sessione"),
                () => r.MarkVerified(r.State.Ports[0], true, "sonda"),
                () => { foreach (var p in r.State.Ports) { var _ = p.Signature + r.Active?.Id + r.SettingsStale; } },
                () => r.Refresh(r.State.Ports[1]),
            };
            var threads = work.Select(w => new Thread(() =>
            {
                while (DateTime.UtcNow < stop) try { w(); } catch (Exception e) { lock (errors) errors.Add(e); }
            })).ToList();
            threads.ForEach(t => t.Start()); threads.ForEach(t => t.Join());
            Assert.Empty(errors);
            var again = new PortRegistry(f.Root).Load();   // what was saved last is a whole, readable list
            Assert.Equal(2, again.State.Ports.Count);
            Assert.False(File.Exists(Path.Combine(f.Root, "UserData", "ports.json.new")));
        }

        [Fact]
        public void A_probe_that_answers_after_the_port_was_removed_changes_nothing()
        {
            var f = new Fixture();
            f.Write("bin/larp.exe", Fixture.Larp("a"));
            f.Write("ports/larp/bin/larp.exe", Fixture.Larp("b", false));
            var r = new PortRegistry(f.Root).Load();
            var larp = r.Find("larp");
            r.Remove("larp");
            r.MarkVerified(larp, true, "risposta tardiva");
            Assert.Null(new PortRegistry(f.Root).Load().Find("larp"));
            Assert.False(Directory.Exists(f.P("ports/larp")));
            Assert.Empty(Directory.GetDirectories(f.P("ports")));   // the folder taken aside for the removal is gone too
        }

        [Fact]
        public void A_removal_left_half_way_is_not_taken_for_a_port()
        {
            var f = new Fixture();
            f.Write("bin/larp.exe", Fixture.Larp("a"));
            f.Write("ports/.larp-rimozione-20260101000000/bin/larp.exe", Fixture.Larp("b", false));
            Assert.Single(new PortRegistry(f.Root).Load().State.Ports);
        }

        // An engine with fixes is installed while another install holds the folder: it waits for it, or gives up and keeps the
        // operation for later; it never writes larp.exe at the same time.
        [Fact]
        public void A_fix_waits_for_an_install_of_the_same_folder()
        {
            var f = new Fixture();
            var engine = Encoding.ASCII.GetBytes("MZ GIMZZY build x GIMZZY v4.0.0 ");
            f.Write("bin/larp.exe", engine.Concat(new byte[4000]).ToArray());
            f.Write("bin/version.ini", "version = 4.0.0\n");
            var built = Path.Combine(f.Dir, "larp-con-fix.exe");
            File.WriteAllBytes(built, engine.Concat(Encoding.ASCII.GetBytes("\0GIMZZY-FIXES/1;src=t;ver=4.0.0;window-title@1:A;END\0")).Concat(new byte[4000]).ToArray());
            var home = new FixHome(f.Root);
            var keep = FixSystem.LockWaitMs;
            try
            {
                // held for longer than the fix waits: refused as busy, larp.exe untouched
                FixSystem.LockWaitMs = 300;
                using (var held = new ManualResetEventSlim()) using (var release = new ManualResetEventSlim())
                {
                    var t = new Thread(() => { using (InstallLock.Take(f.Root)) { held.Set(); release.Wait(); } }); t.Start(); held.Wait();
                    var before = Sha256Text.OfFile(home.Larp);
                    var e = Assert.Throws<PackageException>(() => FixSystem.Install(home, built, "4.0.0", "prova"));
                    Assert.Equal(ProblemKind.Busy, e.Kind);
                    Assert.Equal(before, Sha256Text.OfFile(home.Larp));
                    release.Set(); t.Join();
                }
                // held for a moment: the fix waits, then installs
                FixSystem.LockWaitMs = 10000;
                using (var held = new ManualResetEventSlim())
                {
                    var t = new Thread(() => { using (InstallLock.Take(f.Root)) { held.Set(); Thread.Sleep(500); } }); t.Start(); held.Wait();
                    Assert.NotNull(FixSystem.Install(home, built, "4.0.0", "prova"));
                    t.Join();
                }
                Assert.Equal(Sha256Text.OfFile(built), Sha256Text.OfFile(home.Larp));
            }
            finally { FixSystem.LockWaitMs = keep; }
        }

        [Fact]
        public void The_install_lock_says_when_the_folder_is_busy()
        {
            var f = new Fixture(); Directory.CreateDirectory(f.Root);
            Assert.False(InstallLock.Busy(f.Root));
            using (var held = new ManualResetEventSlim()) using (var release = new ManualResetEventSlim())
            {
                var t = new Thread(() => { using (InstallLock.Take(f.Root)) { held.Set(); release.Wait(); } }); t.Start(); held.Wait();
                Assert.True(InstallLock.Busy(f.Root));
                release.Set(); t.Join();
            }
            Assert.False(InstallLock.Busy(f.Root));
        }
    }
}

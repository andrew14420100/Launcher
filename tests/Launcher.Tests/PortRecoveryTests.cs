using System;
using System.IO;
using System.Linq;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // A new port's first install cut by a crash: at the next start the launcher knows what the folder is and offers to
    // install it again or to take it away; nothing goes without the user's choice.
    public class PortRecoveryTests
    {
        static string AltroPort(Fixture fx) => fx.Zip("AltroPort-3.0.0.zip", new (string, object)[]
        {
            ("AltroPort-3.0.0/bin/larp.exe", Fixture.Larp("3.0.0", false)),
            ("AltroPort-3.0.0/bin/version.ini", "version = 3.0.0\n"),
            ("AltroPort-3.0.0/bin/SDL3.dll", "sdl"),
            ("AltroPort-3.0.0/LEGGIMI.txt", "leggimi"),
        });
        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(to + d.Substring(from.Length));
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, to + f.Substring(from.Length), true);
        }

        // The whole installation (launcher, ports, UserData) as it was on disk at the given step of a first install.
        static string CrashDuringFirstInstall(Fixture fx, string zip, string step)
        {
            var crashed = Path.Combine(fx.Dir, "crash-" + step);
            var reg = new PortRegistry(fx.Root).Load();
            var sha = Sha256Text.OfFile(zip);
            PackagePlan plan;
            using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha, null);
            var prop = reg.Propose(plan);
            Assert.Null(prop.Existing);
            reg.Install(zip, sha, prop, null, null, () => false, p => { if (p.Step == step && !Directory.Exists(crashed)) Copy(fx.Root, crashed); }, default, "autore/port", "v3.0.0");
            Assert.True(Directory.Exists(crashed), "step " + step + " not reached");
            Assert.Empty(reg.Interrupted());     // a finished install leaves no note behind
            return crashed;
        }

        [Fact]
        public void A_first_install_cut_halfway_is_found_and_can_be_taken_away()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = AltroPort(fx);
                var crashed = CrashDuringFirstInstall(fx, zip, "Installazione");
                var reg = new PortRegistry(crashed).Load();
                var left = Assert.Single(reg.Interrupted());
                Assert.False(left.Orphan);
                Assert.Equal("autore/port", left.Release);
                Assert.Equal("v3.0.0", left.Tag);
                Assert.Equal(Sha256Text.OfFile(zip), left.Sha256);
                Assert.True(left.CanResume, "the ZIP it came from is still there: it can be installed again");
                Assert.True(Directory.Exists(Path.Combine(crashed, left.Rel)));
                Assert.DoesNotContain(reg.State.Ports, p => p.Id == left.Id);

                reg.Discard(left);
                Assert.False(Directory.Exists(Path.Combine(crashed, left.Rel)));
                Assert.Empty(reg.Interrupted());
                Assert.Empty(Directory.GetDirectories(Path.Combine(crashed, "ports")));

                // and the same package now installs as if nothing had happened
                var sha = Sha256Text.OfFile(zip);
                PackagePlan plan;
                using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha, null);
                var (port, _) = reg.Install(zip, sha, reg.Propose(plan), null, null, () => false, null);
                Assert.Equal(left.Rel, port.Root);
                Assert.Empty(reg.Interrupted());
            }
        }

        [Fact]
        public void A_folder_nobody_noted_is_reported_but_never_removed_on_its_own()
        {
            using (var fx = new Fixture().Installed())
            {
                var stray = fx.P("ports/vecchio-tentativo");
                // no engine in it, so it is not taken as a port: what an interrupted copy leaves
                Directory.CreateDirectory(Path.Combine(stray, "UserData", "updates")); File.WriteAllText(Path.Combine(stray, "UserData", "updates", "bin.part"), "x");
                var reg = new PortRegistry(fx.Root).Load();
                var left = Assert.Single(reg.Interrupted());
                Assert.True(left.Orphan);
                Assert.False(left.CanResume);
                Assert.True(Directory.Exists(stray), "listing it removes nothing");
                reg.Discard(left);
                Assert.False(Directory.Exists(stray));
            }
        }

        [Fact]
        public void Discard_refuses_a_registered_port_or_a_folder_outside_ports()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = AltroPort(fx);
                var reg = new PortRegistry(fx.Root).Load();
                var sha = Sha256Text.OfFile(zip);
                PackagePlan plan;
                using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha, null);
                var (port, _) = reg.Install(zip, sha, reg.Propose(plan), null, null, () => false, null);
                Assert.Throws<InvalidOperationException>(() => reg.Discard(new PendingInstall { Id = port.Id, Rel = port.Root }));
                Assert.Throws<InvalidOperationException>(() => reg.Discard(new PendingInstall { Id = "x", Rel = "UserData" }));
                Assert.Throws<InvalidOperationException>(() => reg.Discard(new PendingInstall { Id = "x", Rel = "ports" + Path.DirectorySeparatorChar + ".." + Path.DirectorySeparatorChar + "bin" }));
                Assert.True(Directory.Exists(reg.RootOf(port)));
                Assert.True(Directory.Exists(fx.P("bin")));
            }
        }

        [Fact]
        public void A_removal_cut_after_the_move_is_finished_at_the_next_start()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = AltroPort(fx);
                var reg = new PortRegistry(fx.Root).Load();
                var sha = Sha256Text.OfFile(zip);
                PackagePlan plan;
                using (var z = PackageInstaller.OpenZip(zip)) plan = PackageInstaller.Prepare(zip, z, sha, null);
                var (port, _) = reg.Install(zip, sha, reg.Propose(plan), null, null, () => false, null);
                var root = reg.RootOf(port);
                Directory.Move(root, Path.Combine(fx.P("ports"), "." + Path.GetFileName(root) + "-rimozione-20261213120000"));   // the instant of the cut
                var again = new PortRegistry(fx.Root).Load();
                again.FinishRemovals();
                Assert.Null(again.Find(port.Id));
                Assert.Empty(Directory.GetDirectories(fx.P("ports")));
                Assert.Null(new PortRegistry(fx.Root).Load().Find(port.Id));
            }
        }
    }
}

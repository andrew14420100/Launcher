using System;
using System.IO;
using System.Linq;
using System.Text;
using GimzzyLauncher.Packaging;
using Xunit;

namespace Launcher.Tests
{
    // An install cut short by a crash, a forced close or a power cut: the disk as it was at that instant, then the next start.
    public class RecoveryTests
    {
        static void Copy(string from, string to)
        {
            foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(to + d.Substring(from.Length));
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, to + f.Substring(from.Length), true);
        }

        static void AssertAsBefore(string root)
        {
            Func<string, string> read = rel => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            Assert.Contains("GIMZZY build old", Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(root, "bin", "larp.exe"))));
            Assert.Equal("old sdl", read("bin/SDL3.dll"));
            Assert.Equal("user add-on", read("bin/mfg/MFGUnlocker.dll"));
            Assert.Equal("; frame rate\nframe_rate = 40\naudio_gain = 1\n", read("options.ini"));
            Assert.Equal("leggimi vecchio", read("LEGGIMI.txt"));
            Assert.Equal("progressi", read("UserData/Salvataggi/Principale/slot1.sav"));
            Assert.Equal("shader compilato", read("cache/pipelines/blob.bin"));
            Assert.Equal("0.1.0", PackageInstaller.InstalledVersion(new InstallLayout(root)));
            Assert.False(File.Exists(PackageInstaller.JournalOf(new InstallLayout(root))));
        }

        [Fact]
        public void A_crash_right_after_the_engine_swap_is_undone_at_the_next_start()
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("GIMZZY LARP 3.0.0.zip", ImportTests.Package300());
                var crashed = Path.Combine(fx.Dir, "disco al momento del crash");
                PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false, p =>
                {
                    if (p.Step == "Installazione" && !Directory.Exists(crashed))
                    {
                        Assert.True(File.Exists(PackageInstaller.JournalOf(fx.Layout)), "the journal is on disk while the swap is under way");
                        Copy(fx.Root, crashed);
                    }
                });
                Assert.False(File.Exists(PackageInstaller.JournalOf(fx.Layout)), "a finished install leaves no journal");
                Assert.True(Directory.Exists(crashed));
                Assert.Contains("GIMZZY build 3.0.0", Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(crashed, "bin", "larp.exe"))));

                var said = PackageInstaller.Recover(new InstallLayout(crashed));
                Assert.Contains("rimessa al suo posto", said);
                AssertAsBefore(crashed);
                Assert.Null(PackageInstaller.Recover(new InstallLayout(crashed)));
            }
        }

        [Fact]
        public void A_crash_with_bin_moved_out_and_files_half_written_puts_everything_back()
        {
            using (var fx = new Fixture().Installed())
            {
                var L = fx.Layout;
                var backup = Path.Combine(L.Backups, "0.1.0_20261213-120000");
                // the moment of the cut: old bin in the backup, no bin in place, LEGGIMI replaced, a new file and folder created
                Directory.CreateDirectory(backup);
                Directory.Move(L.Bin, Path.Combine(backup, "bin"));
                Directory.CreateDirectory(Path.Combine(backup, "root"));
                File.Copy(fx.P("LEGGIMI.txt"), Path.Combine(backup, "root", "LEGGIMI.txt"));
                fx.Write("LEGGIMI.txt", "leggimi nuovo");
                fx.Write("change-cache.cmd", "@echo nuovo");
                Directory.CreateDirectory(fx.P("tools"));
                Directory.CreateDirectory(L.Updates);
                File.WriteAllText(PackageInstaller.JournalOf(L), "backup\tUserData" + Path.DirectorySeparatorChar + "backups" + Path.DirectorySeparatorChar + "0.1.0_20261213-120000\nbin\t1\ndir\ttools\nput\tLEGGIMI.txt\t1\nput\tchange-cache.cmd\t0\n");

                Assert.NotNull(PackageInstaller.Recover(L));
                AssertAsBefore(fx.Root);
                Assert.False(File.Exists(fx.P("change-cache.cmd")));
                Assert.False(Directory.Exists(fx.P("tools")));
                Assert.False(Directory.Exists(backup), "the backup of an undone install is not left among the versions");
            }
        }

        [Fact]
        public void A_journal_that_points_outside_the_port_is_ignored_and_touches_nothing()
        {
            using (var fx = new Fixture().Installed())
            {
                var L = fx.Layout;
                Directory.CreateDirectory(L.Updates);
                File.WriteAllText(PackageInstaller.JournalOf(L), "backup\t..\\..\\altrove\nput\t..\\..\\Windows\\win.ini\t0\nbin\t0\n");
                Assert.Null(PackageInstaller.Recover(L));
                AssertAsBefore(fx.Root);
            }
        }
    }
}

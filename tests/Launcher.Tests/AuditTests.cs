using System.IO;
using GimzzyLauncher.Packaging;
using Xunit;

namespace Launcher.Tests
{
    public class SafeWriteTests
    {
        [Fact]
        public void Replaces_an_existing_file_and_leaves_no_temporary()
        {
            using (var fx = new Fixture())
            {
                var path = Path.Combine(fx.Dir, "launcher.ini");
                File.WriteAllText(path, "vecchio");
                File.WriteAllText(path + ".tmp", "nuovo");
                SafeWrite.Commit(path + ".tmp", path);
                Assert.Equal("nuovo", File.ReadAllText(path));
                Assert.False(File.Exists(path + ".tmp"));
            }
        }

        [Fact]
        public void Creates_the_file_when_it_is_missing()
        {
            using (var fx = new Fixture())
            {
                var path = Path.Combine(fx.Dir, "ports.json");
                File.WriteAllText(path + ".tmp", "{}");
                SafeWrite.Commit(path + ".tmp", path);
                Assert.Equal("{}", File.ReadAllText(path));
            }
        }
    }

    public class ReservedNameTests
    {
        [Theory]
        [InlineData("p/bin/COM¹")]
        [InlineData("p/bin/lpt³.txt")]
        [InlineData("p/bin/nul.dll")]
        public void Windows_device_names_reject_the_package(string name)
        {
            using (var fx = new Fixture().Installed())
            {
                var zip = fx.Zip("nomi.zip", new (string, object)[] { ("p/bin/larp.exe", Fixture.Larp("x")), (name, "x") });
                Assert.Equal(ProblemKind.Security, Assert.Throws<PackageException>(() => PackageInstaller.Install(zip, Fixture.Hash(zip), fx.Layout, () => false)).Kind);
            }
        }
    }
}

namespace Launcher.Tests
{
    public class TestMirrorTests
    {
        [Theory]
        [InlineData("http://127.0.0.1:8123/", true)]
        [InlineData("http://localhost:8123/", true)]
        [InlineData("http://[::1]:8123/", true)]
        [InlineData("https://127.0.0.1:8123/", false)]
        [InlineData("http://192.168.1.10:8123/", false)]
        [InlineData("http://example.com/", false)]
        [InlineData("http://127.0.0.1.example.com/", false)]
        [InlineData("http://127.0.0.1:8123/altro/", false)]
        [InlineData("file:///C:/", false)]
        [InlineData("", false)]
        public void Only_a_loopback_origin_is_accepted_for_the_interface_tests(string origin, bool ok)
            => Assert.Equal(ok, GimzzyLauncher.SelfUpdate.Http.MirrorOf(origin) != null);
    }

    // The command line of the engine, of a port's program and of the updater: what the program reads back is exactly what
    // the launcher meant, whatever the argument holds.
    public class CommandLineTests
    {
        // The rules of CommandLineToArgvW and of the Microsoft C runtime, as documented.
        internal static System.Collections.Generic.List<string> Parse(string line)
        {
            var args = new System.Collections.Generic.List<string>(); var cur = new System.Text.StringBuilder(); bool quoted = false, any = false; int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (c == '\\')
                {
                    int n = 0; while (i < line.Length && line[i] == '\\') { n++; i++; }
                    if (i < line.Length && line[i] == '"') { cur.Append('\\', n / 2); if (n % 2 == 1) { cur.Append('"'); i++; } }
                    else cur.Append('\\', n);
                    any = true; continue;
                }
                if (c == '"') { if (quoted && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i += 2; continue; } quoted = !quoted; any = true; i++; continue; }
                if ((c == ' ' || c == '\t') && !quoted) { if (any) { args.Add(cur.ToString()); cur.Clear(); any = false; } i++; continue; }
                cur.Append(c); any = true; i++;
            }
            if (any) args.Add(cur.ToString());
            return args;
        }

        [Fact]
        public void Every_argument_is_read_back_as_it_was()
        {
            var cases = new[] { "plain", "", "con spazi", @"D:\", @"C:\Giochi\Mio Port\", @"C:\a b\\", "\"virgolette\"", @"a\""b", @"\\server\share\x y", "--data=C:\\Users\\Io\\Salvataggi gioco\\", "tab\tqui", "ultimo" };
            var line = GimzzyLauncher.SelfUpdate.CommandLine.Join(cases);
            Assert.Equal(cases, Parse(line));
        }

        [Fact]
        public void The_updater_arguments_survive_a_root_folder_and_spaces()
        {
            var a = new GimzzyLauncher.SelfUpdate.SwapArgs { Root = @"D:\", Staging = @"D:\GIMZZY Launcher\UserData\launcher-update\nuova", Pid = 42, From = "2.0.0", To = "2.0.1", LauncherName = "GIMZZY Launcher.exe" };
            var back = GimzzyLauncher.SelfUpdate.SwapArgs.Parse(Parse(a.ToCommandLine()).ToArray());
            Assert.Equal(a.Root, back.Root); Assert.Equal(a.Staging, back.Staging); Assert.Equal(42, back.Pid); Assert.Equal("2.0.1", back.To); Assert.Equal(a.LauncherName, back.LauncherName);
        }
    }
}

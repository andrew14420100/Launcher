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

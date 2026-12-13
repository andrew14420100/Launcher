using System;
using System.IO;
using System.Linq;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // Space: unchanged engine files are on disk once across versions, settings never; an install that does not fit stops
    // before anything changes; leftovers are listed and only they are removed.
    public class PortSpaceTests
    {
        const string Full = @"{ ""id"": ""v"", ""name"": ""V"", ""version"": ""1.0"", ""engine"": ""v.exe"", ""contract"": ""custom"" }";
        const string Update = @"{ ""id"": ""v"", ""type"": ""update"", ""base"": ""1.0"", ""version"": ""1.1"" }";

        // Same data behind two names: by identity where the system tells it, otherwise by writing through one name.
        static bool Shared(string a, string b)
        {
            var ia = HardLinks.Identity(a); var ib = HardLinks.Identity(b);
            if (ia != null && ib != null) return ia == ib;
            var before = File.ReadAllText(b);
            File.AppendAllText(a, "!");
            bool same = File.ReadAllText(b) != before;
            return same;
        }

        [Fact]
        public void An_incremental_update_shares_unchanged_libraries_and_copies_settings()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var big = new string('x', 200_000);
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v1.zip", new (string, object)[] { ("V/port.json", Full), ("V/bin/v.exe", PortCatalogTests.Engine("v1")), ("V/bin/data.pak", big), ("V/bin/v.ini", "a=1") }));
            PortCatalogTests.Import(r, f.Zip("v11.zip", new (string, object)[] { ("port.json", Update), ("bin/v.exe", PortCatalogTests.Engine("v1.1")) }), p.Id);
            p = r.Find("v");
            Assert.Equal("1.1", p.Version);
            var kept = Path.Combine(r.Versions(p).Single(v => !v.Current).Dir, "bin");
            var bin = Path.Combine(r.RootOf(p), "bin");
            Assert.Equal(big, File.ReadAllText(Path.Combine(kept, "data.pak")));
            Assert.Equal("a=1", File.ReadAllText(Path.Combine(kept, "v.ini")));

            File.WriteAllText(Path.Combine(bin, "v.ini"), "a=2");
            Assert.Equal("a=1", File.ReadAllText(Path.Combine(kept, "v.ini")));   // settings are never shared with a kept version
            Assert.NotEqual(File.ReadAllText(Path.Combine(bin, "v.exe")), File.ReadAllText(Path.Combine(kept, "v.exe")));
            if (HardLinks.Supported(bin))
            {
                if (HardLinks.Identity(bin + "/data.pak") != null) Assert.True(r.DiskBytes(p) < 2 * big.Length);
                Assert.True(Shared(Path.Combine(bin, "data.pak"), Path.Combine(kept, "data.pak")));
            }
        }

        [Fact]
        public void An_install_that_does_not_fit_stops_before_changing_anything()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            r.FreeSpace = _ => 10_000;
            var ex = Assert.Throws<PackageException>(() => PortCatalogTests.Import(r, f.Zip("v1.zip", new (string, object)[] { ("V/port.json", Full), ("V/bin/v.exe", PortCatalogTests.Engine("v1")), ("V/bin/data.pak", new string('x', 50_000)) })));
            Assert.Equal(ProblemKind.Space, ex.Kind);
            Assert.Null(r.Find("v"));
            Assert.False(Directory.Exists(Path.Combine(r.PortsDir, "v")));

            // the same package fits once there is room, and an update is refused when its copy would not fit
            r.FreeSpace = null;
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v1b.zip", new (string, object)[] { ("V/port.json", Full), ("V/bin/v.exe", PortCatalogTests.Engine("v1")), ("V/bin/data.pak", new string('x', 50_000)) }));
            r.FreeSpace = _ => 10_000;
            Assert.Throws<PackageException>(() => PortCatalogTests.Import(r, f.Zip("v11.zip", new (string, object)[] { ("port.json", Update), ("bin/v.exe", PortCatalogTests.Engine("v1.1")) }), p.Id));
            Assert.Equal("1.0", r.Find("v").Version);
            Assert.Equal(new string('x', 50_000), File.ReadAllText(Path.Combine(r.RootOf(p), "bin", "data.pak")));
        }

        [Fact]
        public void Leftovers_are_listed_and_only_they_are_removed()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v1.zip", new (string, object)[] { ("V/port.json", Full), ("V/bin/v.exe", PortCatalogTests.Engine("v1")) }));
            var staging = Path.Combine(r.RootOf(p), "UserData", "updates", "staging-20260101-000000");
            Directory.CreateDirectory(staging); File.WriteAllText(Path.Combine(staging, "x.dll"), "abc");
            var dl = Path.Combine(f.Root, "UserData", "downloads", "a_b");
            Directory.CreateDirectory(dl);
            var old = Path.Combine(dl, "old.zip.part"); File.WriteAllText(old, "12345"); File.SetLastWriteTime(old, DateTime.Now.AddDays(-10));
            var paused = Path.Combine(dl, "paused.zip.part"); File.WriteAllText(paused, "12"); File.SetLastWriteTime(paused, DateTime.Now.AddDays(-10));
            var recent = Path.Combine(dl, "recent.zip.part"); File.WriteAllText(recent, "1");
            var save = Path.Combine(r.DataDirFor(p), "slot.sav"); Directory.CreateDirectory(Path.GetDirectoryName(save)); File.WriteAllText(save, "partita");
            var temp = Path.Combine(f.Root, "temp"); Directory.CreateDirectory(temp);

            var busy = new[] { Path.Combine(dl, "paused.zip") };
            var found = r.Residues(busy, temp);
            Assert.True(found.Count == 2, string.Join(" | ", found.Select(x => x.Path + " " + x.What)));
            Assert.Contains(found, x => x.Path == staging && x.Bytes == 3);
            Assert.Contains(found, x => x.Path == old);
            Assert.Equal(8, r.CleanResidues(found.Concat(new[] { new Residue { Path = save } }), busy, temp));
            Assert.False(Directory.Exists(staging)); Assert.False(File.Exists(old));
            Assert.True(File.Exists(paused)); Assert.True(File.Exists(recent)); Assert.Equal("partita", File.ReadAllText(save));
            Assert.True(File.Exists(r.ExeOf(p)));
        }
    }
}

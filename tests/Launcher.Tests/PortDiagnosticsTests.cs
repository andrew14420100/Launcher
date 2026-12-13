using System.IO;
using System.Linq;
using GimzzyLauncher.Porting;
using Xunit;

namespace Launcher.Tests
{
    // The port checkup: a healthy port reads as healthy, and each problem is named with a safe fix.
    public class PortDiagnosticsTests
    {
        static DiagEnv Env(Fixture f, long free = 500L << 30) => new DiagEnv { CacheBase = Path.Combine(f.Root, "cache"), Free = _ => free, Os64 = true };

        [Fact]
        public void A_healthy_port_has_no_problems()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v.zip", new (string, object)[] { ("V/port.json", @"{ ""name"": ""V"", ""version"": ""1.0"", ""engine"": ""v.exe"", ""contract"": ""custom"" }"), ("V/bin/v.exe", PortCatalogTests.Engine("v")), ("V/bin/v.dll", "x") }));
            var d = r.Diagnose(p, Env(f));
            Assert.DoesNotContain(d, x => x.Level == DiagLevel.Error || x.Level == DiagLevel.Warn);
            Assert.Contains(d, x => x.Area == "File" && x.Level == DiagLevel.Ok);
        }

        [Fact]
        public void Damage_space_and_pending_consent_are_reported_with_a_fix()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v.zip", new (string, object)[] {
                ("V/port.json", @"{ ""name"": ""V"", ""version"": ""1.0"", ""engine"": ""v.exe"", ""runtime"": { ""exe"": ""bin/v.exe"", ""config"": [""bin/v.ini""], ""verify"": [ { ""op"": ""run"", ""args"": [""--version""] } ] } }"),
                ("V/bin/v.exe", PortCatalogTests.Engine("v")), ("V/bin/v.dll", "x"), ("V/bin/v.ini", "a=1") }));
            File.WriteAllText(Path.Combine(r.RootOf(p), "bin", "v.dll"), "cambiato");
            File.WriteAllText(Path.Combine(r.RootOf(p), "bin", "v.ini"), "a\0b");
            var d = r.Diagnose(p, Env(f, 1L << 30));
            var files = d.Single(x => x.Area == "File" && x.Level == DiagLevel.Error);
            Assert.Contains("v.dll", files.Detail);
            Assert.Equal("reinstall", files.Fix);
            Assert.Contains(d, x => x.Area == "Configurazione" && x.Level == DiagLevel.Error && x.Title.Contains("v.ini"));
            Assert.Contains(d, x => x.Area == "Spazio" && x.Level == DiagLevel.Error && x.Fix == "space");
            Assert.Contains(d, x => x.Fix == "authorize");
            Assert.Contains(r.Diagnose(p, new DiagEnv { CacheBase = Path.Combine(f.Root, "cache"), Free = _ => 5L << 30, EngineRunning = true }), x => x.Area == "Spazio" && x.Level == DiagLevel.Warn);
            Assert.Contains(r.Diagnose(p, new DiagEnv { CacheBase = Path.Combine(f.Root, "cache"), Free = _ => -1, EngineRunning = true }), x => x.Fix == "close");
        }

        [Fact]
        public void A_missing_engine_points_to_a_kept_version_when_there_is_one()
        {
            var f = new Fixture();
            var r = PortCatalogTests.Registry(f);
            var json = @"{ ""id"": ""v"", ""name"": ""V"", ""version"": ""VER"", ""engine"": ""v.exe"", ""contract"": ""custom"" }";
            var (p, _) = PortCatalogTests.Import(r, f.Zip("v1.zip", new (string, object)[] { ("V/port.json", json.Replace("VER", "1.0")), ("V/bin/v.exe", PortCatalogTests.Engine("v1")), ("V/bin/v.dll", "x") }));
            PortCatalogTests.Import(r, f.Zip("v2.zip", new (string, object)[] { ("V/port.json", json.Replace("VER", "2.0")), ("V/bin/v.exe", PortCatalogTests.Engine("v2")), ("V/bin/v.dll", "x") }));
            File.Delete(r.ExeOf(p) ?? Path.Combine(r.RootOf(p), "bin", "v.exe"));
            var d = r.Diagnose(p, Env(f));
            Assert.Contains(d, x => x.Level == DiagLevel.Error && x.Fix == "restore");
        }
    }
}

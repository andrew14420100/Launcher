using System;
using System.Collections.Generic;
using System.Linq;
using GimzzyLauncher;
using Xunit;

public class ProfileTests
{
    static readonly Dictionary<string, string[]> Engine = new Dictionary<string, string[]>
    {
        ["upscaler"] = new[] { "default", "off", "dlss", "fsr" },
        ["upscaler_mode"] = new[] { "default", "quality", "balanced", "performance", "ultra performance" },
        ["frame_generation"] = new[] { "default", "off", "2x", "3x" },
        ["reflex"] = new[] { "default", "off", "on", "boost" },
    };
    static ICollection<string> Declared(string k) { return Engine.TryGetValue(k, out var v) ? v : null; }

    [Fact]
    public void An_RTX_40_gets_four_profiles_with_DLSS_generation_and_Reflex()
    {
        var p = GraphicsProfiles.For("NVIDIA", "NVIDIA GeForce RTX 4070", Declared);
        Assert.Equal(new[] { "Prestazioni", "Bilanciato", "Qualità", "Latenza minima" }, p.Select(x => x.Name));
        Assert.Contains(("upscaler", "dlss", (string)null), p[0].Settings);
        Assert.Contains(p[0].Settings, s => s.key == "frame_generation" && s.value == "2x");
        Assert.Contains(p[3].Settings, s => s.key == "frame_generation" && s.value == "off");
        Assert.Contains(p[3].Settings, s => s.key == "reflex" && s.value == "boost");
    }

    [Fact]
    public void An_RTX_30_gets_no_frame_generation()
    {
        var p = GraphicsProfiles.For("NVIDIA", "NVIDIA GeForce RTX 3080", Declared);
        Assert.All(p, x => Assert.Contains(x.Settings, s => s.key == "frame_generation" && s.value == "off"));
    }

    [Fact]
    public void Without_Reflex_or_generation_a_duplicate_profile_is_not_offered()
    {
        var p = GraphicsProfiles.For("AMD", "AMD Radeon RX 7800 XT", Declared);
        Assert.Equal(new[] { "Prestazioni", "Bilanciato", "Qualità" }, p.Select(x => x.Name));
        Assert.All(p, x => Assert.Contains(("upscaler", "fsr", (string)null), x.Settings));
        Assert.All(p, x => Assert.DoesNotContain(x.Settings, s => s.key == "reflex"));
    }

    [Fact]
    public void Only_values_the_engine_declares_are_set()
    {
        Func<string, ICollection<string>> old = k => k == "upscaler_mode" ? new[] { "default", "quality", "balanced" } : k == "upscaler" ? new[] { "default", "dlss" } : null;
        var p = GraphicsProfiles.For("NVIDIA", "NVIDIA GeForce RTX 4090", old);
        Assert.DoesNotContain(p, x => x.Name == "Prestazioni");   // no performance mode in this engine
        Assert.All(p, x => Assert.All(x.Settings, s => Assert.Contains(s.value, old(s.key))));
        Assert.Empty(GraphicsProfiles.For("NVIDIA", "RTX 4090", k => null));
    }

    [Fact]
    public void A_profile_is_in_force_only_when_every_value_is_and_benchmarks_are_found_by_its_tag()
    {
        var q = GraphicsProfiles.For("NVIDIA", "NVIDIA GeForce RTX 5080", Declared).Single(x => x.Name == "Qualità");
        var cur = q.Settings.ToDictionary(s => s.key, s => s.value);
        Assert.True(q.Matches(k => cur.TryGetValue(k, out var v) ? v : null));
        cur["reflex"] = "boost";
        Assert.False(q.Matches(k => cur.TryGetValue(k, out var v) ? v : null));
        var h = new List<BenchResult>
        {
            new BenchResult { Avg = 50, Settings = "1920x1080 · limite 60 · profilo Qualità" },
            new BenchResult { Avg = 70, Settings = "1920x1080 · limite 60 · profilo Prestazioni" },
            new BenchResult { Avg = 55, Settings = "2560x1440 · limite 60 · profilo Qualità" },
        };
        Assert.Equal(55, GraphicsProfiles.LastMeasured(q, h).Avg);
        Assert.Null(GraphicsProfiles.LastMeasured(GraphicsProfiles.For("NVIDIA", "RTX 5080", Declared).Single(x => x.Name == "Latenza minima"), h));
    }
}

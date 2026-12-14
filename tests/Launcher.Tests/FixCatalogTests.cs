using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GimzzyFix;
using Xunit;

// The fix catalogue across engine generations: the hook of each build is found, never two at once.
public class FixCatalogTests
{
    const string Catalog = @"@package PROVA
version: 1.0

@fix title
version: 2
minimum: 1
name: Titolo
@op host.rs variant=classica
@find
let text = (?<e>""Old[^""]*""\.to_string\(\));
@replace
let text = caption(${e});
@done
let text = caption\(
@op host.rs variant=v4
@find
let mut text: Vec<u16> = make\(\);
@replace
let mut text: Vec<u16> = caption16(make());
@done
let mut text: Vec<u16> = caption16\(
";

    static SourceTree Tree(string hostRs)
    {
        var dir = Path.Combine(Path.GetTempPath(), "gfix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "host.rs"), hostRs);
        return new SourceTree(dir);
    }
    static FixCatalog Cat() { return FixCatalog.Parse(Catalog, "prova", _ => null); }

    [Theory]
    [InlineData("fn a() { let text = \"Old title\".to_string(); }", "let text = caption(")]
    [InlineData("fn a() { let mut text: Vec<u16> = make(); }", "let mut text: Vec<u16> = caption16(")]
    public void EachGenerationUsesItsOwnHookAndIsIdempotent(string source, string expected)
    {
        var t = Tree(source);
        Assert.Equal(FixState.NotApplied, FixAnalyzer.Analyze(Cat(), t)[0].State);
        var first = FixAnalyzer.Apply(Cat(), t, new[] { "title" }, "fp", "1.0.0", false);
        Assert.Contains("title", first.Applied);
        Assert.Contains(expected, t.Text("host.rs"));
        var after = t.Text("host.rs");
        var second = FixAnalyzer.Apply(Cat(), t, new[] { "title" }, "fp", "1.0.0", false);
        Assert.Empty(second.Applied);
        Assert.Equal(after, t.Text("host.rs"));
        Assert.Equal(FixState.Applied, FixAnalyzer.Analyze(Cat(), t)[0].State);
    }

    [Fact]
    public void MissingHookBlocksTheFix()
    {
        var t = Tree("fn a() { let title = other(); }");
        var rep = FixAnalyzer.Analyze(Cat(), t)[0];
        Assert.Equal(FixState.Incompatible, rep.State);
        Assert.Contains("nessuna delle varianti", rep.Detail);
        Assert.Empty(FixAnalyzer.Apply(Cat(), t, new[] { "title" }, "fp", "1.0.0", false).Applied);
    }

    [Fact]
    public void AmbiguousHookBlocksTheFix()
    {
        var t = Tree("let text = \"Old\".to_string();\nlet mut text: Vec<u16> = make();");
        var rep = FixAnalyzer.Analyze(Cat(), t)[0];
        Assert.Equal(FixState.Incompatible, rep.State);
        Assert.Contains("ambiguo", rep.Detail);
        Assert.Empty(FixAnalyzer.Apply(Cat(), t, new[] { "title" }, "fp", "1.0.0", false).Applied);
    }

    [Fact]
    public void OfficialCatalogueParsesAndKeepsBothTitleHooks()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixes", "gimzzy-fixes.gfix"), Encoding.UTF8);
        var cat = FixCatalog.Parse(text, "integrato", _ => null);
        var title = cat["window-title"];
        Assert.Equal(new[] { "classica", "v4" }, title.Ops.Where(o => o.Variant != null).Select(o => o.Variant).Distinct().OrderBy(v => v).ToArray());
        Assert.True(title.Ops.Any(o => o.Variant == null), "the initial-title hook stays common to every build");
        Assert.Contains(cat["mouse-capture"].Integrated, i => i.regex.Contains("LARP_MOUSE_CAPTURE"));
        Assert.Contains(cat["ps5-prompts"].Integrated, i => i.regex.Contains("playstation_wanted"));
        foreach (var f in cat.Fixes) Assert.True(f.Minimum <= f.Version, f.Id);
    }

    // A dependent fix listed before its prerequisite, hooking into the text the prerequisite creates,
    // with an on/off switch of its own.
    const string ChainCatalog = @"@package PROVA
version: 1.0

@fix child
version: 1
name: Figlio
requires: base
@op host.rs
@find
let value = newer\(\);
@replace
let value = newest();
@done
let value = newest\(\);

@fix base
version: 2
minimum: 1
name: Base
runtime: env LARP_BASE_SWITCH
@op host.rs
@find
let value = old\(\);
@replace
let value = newer();
@done
let value = (?:newer|newest)\(\);
@op gate.rs optional
@find
if gate\(\) \{
@replace
if gate() && switch_on() {
@done
switch_on\(\)
";
    static FixCatalog Chain() { return FixCatalog.Parse(ChainCatalog, "prova", _ => null); }
    static SourceTree ChainTree(string gateRs)
    {
        var dir = Path.Combine(Path.GetTempPath(), "gfix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "host.rs"), "let value = old();");
        File.WriteAllText(Path.Combine(dir, "gate.rs"), gateRs);
        return new SourceTree(dir);
    }
    static EngineInfo EngineWith(params (string id, int version, FixState state, bool sw)[] fixes)
    {
        var e = new EngineInfo { Manifest = "src=abc;ver=1.0.0" };
        foreach (var f in fixes) e.Fixes[f.id] = (f.version, f.state, f.sw);
        return e;
    }

    [Fact]
    public void DependenciesApplyInTopologicalOrderWhateverTheCatalogueOrder()
    {
        var t = ChainTree("if gate() { run(); }");
        var r = FixAnalyzer.Apply(Chain(), t, new[] { "child", "base" }, "fp", "1.0.0", false);
        Assert.Equal(new[] { "base", "child" }, r.Applied.ToArray());
        Assert.Empty(r.Skipped);
        Assert.Contains("newest()", t.Text("host.rs"));
        Assert.Contains("switch_on()", t.Text("gate.rs"));
        Assert.True(r.After.First(x => x.Def.Id == "base").SwitchReady);
    }

    [Fact]
    public void OptionalSwitchInConflictIsReportedAsSkipped()
    {
        var t = ChainTree("if other() { run(); }");
        var r = FixAnalyzer.Apply(Chain(), t, new[] { "base", "child" }, "fp", "1.0.0", false);
        Assert.Contains(r.Skipped, x => x.Contains("Base") && x.Contains("interruttore"));
        Assert.False(r.After.First(x => x.Def.Id == "base").SwitchReady);
        // and the engine is not declared already up to date over the missing switch
        var engine = EngineWith(("base", 2, FixState.Applied, false), ("child", 1, FixState.Applied, false));
        Assert.False(FixSystem.AlreadyUpToDate(Chain(), new[] { "base", "child" }, r, engine));
    }

    [Fact]
    public void AlreadyUpToDateNeedsEveryFixSwitchAndMinimumVersion()
    {
        var t = ChainTree("if gate() { run(); }");
        var r = FixAnalyzer.Apply(Chain(), t, new[] { "base", "child" }, "fp", "1.0.0", false);
        Assert.True(FixSystem.AlreadyUpToDate(Chain(), new[] { "base", "child" }, r,
            EngineWith(("base", 1, FixState.Applied, true), ("child", 1, FixState.Integrated, false))));
        // a fix the engine does not declare, an older-than-minimum fix, a missing switch: none is "updated"
        Assert.False(FixSystem.AlreadyUpToDate(Chain(), new[] { "base", "child" }, r,
            EngineWith(("base", 2, FixState.Applied, true))));
        Assert.False(FixSystem.AlreadyUpToDate(Chain(), new[] { "base", "child" }, r,
            EngineWith(("base", 0, FixState.Applied, true), ("child", 1, FixState.Applied, false))));
        Assert.False(FixSystem.AlreadyUpToDate(Chain(), new[] { "base", "child" }, r,
            EngineWith(("base", 2, FixState.Applied, false), ("child", 1, FixState.Applied, false))));
        Assert.False(FixSystem.AlreadyUpToDate(Chain(), new[] { "base", "child" }, r, new EngineInfo()));
        var skipped = FixAnalyzer.Apply(Chain(), ChainTree("if gate() { run(); }"), new[] { "base", "child" }, "fp", "1.0.0", false);
        skipped.Skipped.Add("Base: incompatibile");
        Assert.False(FixSystem.AlreadyUpToDate(Chain(), new[] { "base", "child" }, skipped,
            EngineWith(("base", 2, FixState.Applied, true), ("child", 1, FixState.Applied, false))));
    }

    [Theory]
    [InlineData("LARP_PROMPTS", true, false)]
    [InlineData("LARP_KEY_ICONS", false, true)]
    public void EngineInfoFindsPromptMarkersInTheSamePass(string marker, bool prompts, bool icons)
    {
        var dir = Path.Combine(Path.GetTempPath(), "gfix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "larp.exe");
        var bytes = new List<byte> { 0x4D, 0x5A, 0, 1, 2 };
        bytes.AddRange(Encoding.ASCII.GetBytes("GIMZZY build\0" + marker + "\0GIMZZY v1.2.3\0"));
        bytes.AddRange(new byte[4096]);
        File.WriteAllBytes(exe, bytes.ToArray());
        var info = EngineInfo.Read(exe);
        Assert.True(info.Gimzzy);
        Assert.Equal("1.2.3", info.Version);
        Assert.Equal(prompts, info.HasLarpPrompts);
        Assert.Equal(icons, info.HasLarpKeyIcons);
        Assert.True(info.HasPromptMarkers);
        Assert.Equal(64, info.Sha256.Length);
    }
}

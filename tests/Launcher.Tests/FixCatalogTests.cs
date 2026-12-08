using System;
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
}

// GIMZZY fix system - shared by the launcher (Gestione Fix) and APPLICA-FIX.exe.
// Reads .gfix definitions, tells which fixes a source tree or an engine carries, applies the
// compatible ones to a separate copy of the source (block by block, never whole files),
// builds it, and installs the result with a backup. GPL-3.0-or-later.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace GimzzyFix
{
    public enum FixState { Applied, NotApplied, Integrated, Incompatible, UpdateNeeded, Unknown }

    public static class FixText
    {
        public static string It(FixState s)
        {
            switch (s)
            {
                case FixState.Applied: return "Applicata";
                case FixState.NotApplied: return "Non applicata";
                case FixState.Integrated: return "Già integrata nella build";
                case FixState.Incompatible: return "Incompatibile";
                case FixState.UpdateNeeded: return "Aggiornamento necessario";
                default: return "Da verificare";
            }
        }
    }

    public class FixOp
    {
        public string[] Files; public string Find, Replace, Done; public bool Block, Optional; public string Needs;
        public string Variant;   // "variant=<name>": ops of one engine generation; a build uses the one variant that fits
        public int Line;
    }
    public class FixNewFile { public string Path, From; public bool Managed; }
    public class FixDef
    {
        public string Id, Name, Group = "", Desc = "", Runtime = "", Kind = "source", Package = "integrato";
        public int Version = 1;
        public int Minimum;   // the oldest version of this fix that a built engine may keep (0: the current one)
        public List<string> Requires = new List<string>();
        public List<(string[] files, string regex)> Integrated = new List<(string[], string)>();
        public List<FixOp> Ops = new List<FixOp>();
        public List<FixNewFile> NewFiles = new List<FixNewFile>();
        public Func<string, byte[]> Files;   // "from=" files of the package the definition came from
        public bool HasSwitch => Runtime.StartsWith("env ") && Ops.Any(o => o.Optional);
    }

    // The .gfix format: directives at column 0 starting with @, sections until the next directive.
    public class FixCatalog
    {
        public List<FixDef> Fixes = new List<FixDef>();
        public string Title = "", PackageVersion = "";
        public FixDef this[string id] => Fixes.FirstOrDefault(f => f.Id == id);

        public static FixCatalog Parse(string text, string packageName, Func<string, byte[]> files)
        {
            var cat = new FixCatalog();
            var lines = text.Replace("\r\n", "\n").Split('\n');
            FixDef fix = null; FixOp op = null; string section = null; var buf = new List<string>(); int ln = 0;
            Action flush = () =>
            {
                if (section == null) return;
                while (buf.Count > 0 && buf[buf.Count - 1].Trim().Length == 0 && section != "replace") buf.RemoveAt(buf.Count - 1);
                if (section == "replace") while (buf.Count > 0 && buf[buf.Count - 1].Length == 0 && buf.Count > 1) buf.RemoveAt(buf.Count - 1);
                var body = string.Join("\n", buf);
                if (op == null) throw new FormatException("riga " + ln + ": sezione @" + section + " fuori da un @op");
                switch (section)
                {
                    case "find": op.Find = body; op.Block = false; break;
                    case "findblock": op.Find = body; op.Block = true; break;
                    case "replace": op.Replace = body; break;
                    case "done": op.Done = body; break;
                }
                section = null; buf.Clear();
            };
            foreach (var raw in lines)
            {
                ln++;
                // "# text" and "#---" at column 0 are comments everywhere ("#[" and "#!" stay: Rust).
                if (Regex.IsMatch(raw, @"^#( |-|$)")) continue;
                if (raw.StartsWith("@"))
                {
                    flush();
                    var parts = raw.Substring(1).Split(new[] { ' ' }, 2);
                    var dir = parts[0].Trim(); var arg = parts.Length > 1 ? parts[1].Trim() : "";
                    switch (dir)
                    {
                        case "package": cat.Title = arg; fix = null; op = null; break;
                        case "fix":
                            fix = new FixDef { Id = arg, Name = arg, Package = packageName, Files = files }; op = null;
                            if (!Regex.IsMatch(arg, "^[a-z0-9][a-z0-9-]{1,40}$")) throw new FormatException("riga " + ln + ": nome di fix non valido");
                            cat.Fixes.Add(fix); break;
                        case "op":
                            if (fix == null) throw new FormatException("riga " + ln + ": @op fuori da un @fix");
                            op = new FixOp { Line = ln };
                            var words = arg.Split(' ').Where(w => w.Length > 0).ToList();
                            op.Files = words[0].Split('|').Select(Norm).ToArray();
                            op.Optional = words.Contains("optional");
                            op.Needs = words.Where(w => w.StartsWith("needs=")).Select(w => w.Substring(6)).FirstOrDefault();
                            op.Variant = words.Where(w => w.StartsWith("variant=")).Select(w => w.Substring(8)).FirstOrDefault();
                            fix.Ops.Add(op); break;
                        case "newfile":
                            if (fix == null) throw new FormatException("riga " + ln + ": @newfile fuori da un @fix");
                            var w2 = arg.Split(' ').Where(w => w.Length > 0).ToList();
                            fix.NewFiles.Add(new FixNewFile { Path = Norm(w2[0]), Managed = w2.Contains("managed"), From = w2.Where(w => w.StartsWith("from=")).Select(w => w.Substring(5)).FirstOrDefault() });
                            op = null; break;
                        case "find": case "findblock": case "replace": case "done": section = dir; break;
                        default: throw new FormatException("riga " + ln + ": direttiva sconosciuta @" + dir);
                    }
                    continue;
                }
                if (section != null) { buf.Add(raw); continue; }
                if (raw.TrimStart().StartsWith("#") || raw.Trim().Length == 0) continue;
                var kv = Regex.Match(raw, @"^([a-z]+):\s*(.*)$");
                if (!kv.Success) throw new FormatException("riga " + ln + ": testo inatteso");
                var key = kv.Groups[1].Value; var val = kv.Groups[2].Value.Trim();
                if (fix == null) { if (key == "version") cat.PackageVersion = val; else if (key == "title") cat.Title = val; continue; }
                switch (key)
                {
                    case "version": fix.Version = int.Parse(val); break;
                    case "minimum": fix.Minimum = int.Parse(val); break;
                    case "name": fix.Name = val; break;
                    case "group": fix.Group = val; break;
                    case "desc": fix.Desc = val; break;
                    case "runtime": fix.Runtime = val; break;
                    case "kind": fix.Kind = val; break;
                    case "requires": fix.Requires = val.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList(); break;
                    case "integrated":
                        var bar = val.IndexOf(" | ", StringComparison.Ordinal);
                        if (bar < 0) throw new FormatException("riga " + ln + ": integrated richiede 'file | regex'");
                        fix.Integrated.Add((val.Substring(0, bar).Split('|').Select(s => Norm(s.Trim())).ToArray(), val.Substring(bar + 3).Trim())); break;
                    default: throw new FormatException("riga " + ln + ": chiave sconosciuta " + key);
                }
            }
            flush();
            cat.Validate();
            return cat;
        }
        static string Norm(string p) { return p.Replace('/', '\\').Trim(); }

        // Every op must be complete and every expression must compile: a broken package is refused whole.
        public void Validate()
        {
            foreach (var f in Fixes)
            {
                foreach (var o in f.Ops)
                {
                    if (o.Find == null || o.Replace == null) throw new FormatException(f.Id + " (riga " + o.Line + "): @op senza @find/@findblock o @replace");
                    if (o.Files.Any(p => p.StartsWith("\\") || p.Contains("..") || p.Contains(":"))) throw new FormatException(f.Id + ": percorso non sicuro");
                    if (!o.Block) new Regex(o.Find);
                    new Regex(DoneOf(o));
                }
                foreach (var n in f.NewFiles) if (n.Path.Contains("..") || n.Path.Contains(":") || n.From == null) throw new FormatException(f.Id + ": @newfile non valido");
                foreach (var i in f.Integrated) new Regex(i.regex);
                foreach (var r in f.Requires) if (this[r] == null) throw new FormatException(f.Id + ": richiede il fix sconosciuto " + r);
            }
        }

        public static string BlockPattern(string block)
        {
            var parts = block.Trim('\n').Split('\n').Select(l => Regex.Escape(l.Trim())).Where(l => l.Length > 0);
            return @"(?m)^[ \t]*" + string.Join(@"[ \t]*\r?\n[ \t]*", parts) + @"[ \t]*(?=\r?$)";
        }
        public static string FindOf(FixOp o) { return o.Block ? BlockPattern(o.Find) : o.Find; }
        public static string DoneOf(FixOp o) { return o.Done ?? (o.Block ? BlockPattern(o.Replace) : Regex.Escape(o.Replace)); }

        // Imported packages override built-in fixes only with a higher version.
        public void Merge(FixCatalog other)
        {
            foreach (var f in other.Fixes)
            {
                int i = Fixes.FindIndex(x => x.Id == f.Id);
                if (i < 0) Fixes.Add(f);
                else if (f.Version > Fixes[i].Version) Fixes[i] = f;
            }
            Validate();
        }
    }

    public class OpResult { public FixOp Op; public string File, State, Detail; }   // State: applied, applicable, outdated, conflict
    public class FixReport
    {
        public FixDef Def; public FixState State; public string Detail = ""; public List<OpResult> Ops = new List<OpResult>();
        public bool SwitchReady;   // the build reads its on/off switch
    }

    // A source tree read through memory, so that analysis can run on staged edits too.
    public class SourceTree
    {
        public readonly string Root;
        readonly Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, bool> bom = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, byte[]> NewBinary = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public SourceTree(string root) { Root = root; }
        public bool Exists(string rel) { return texts.ContainsKey(rel) || NewBinary.ContainsKey(rel) || File.Exists(Path.Combine(Root, rel)); }
        public string Text(string rel)
        {
            string t;
            if (texts.TryGetValue(rel, out t)) return t;
            var p = Path.Combine(Root, rel);
            if (!File.Exists(p)) return null;
            var bytes = File.ReadAllBytes(p);
            bool b = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            t = new UTF8Encoding(false).GetString(bytes, b ? 3 : 0, bytes.Length - (b ? 3 : 0));
            texts[rel] = t; bom[rel] = b;
            return t;
        }
        public void Set(string rel, string text) { if (Text(rel) == text) return; texts[rel] = text; if (!bom.ContainsKey(rel)) bom[rel] = false; Changed.Add(rel); }
        public Dictionary<string, string> Snapshot() { return new Dictionary<string, string>(texts, StringComparer.OrdinalIgnoreCase); }
        public void Restore(Dictionary<string, string> snap, HashSet<string> changedBefore)
        {
            texts.Clear(); foreach (var kv in snap) texts[kv.Key] = kv.Value;
            Changed.Clear(); foreach (var c in changedBefore) Changed.Add(c);
        }
        public List<string> Write()
        {
            var written = new List<string>();
            foreach (var rel in Changed.OrderBy(x => x))
            {
                var p = Path.Combine(Root, rel); Directory.CreateDirectory(Path.GetDirectoryName(p));
                var enc = new UTF8Encoding(bom.ContainsKey(rel) && bom[rel]);
                File.WriteAllText(p, texts[rel], enc); written.Add(rel);
            }
            foreach (var kv in NewBinary) { var p = Path.Combine(Root, kv.Key); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, kv.Value); written.Add(kv.Key); }
            return written;
        }
    }

    public static class FixAnalyzer
    {
        static int Count(string text, string pattern) { return text == null ? 0 : Regex.Matches(text, pattern).Count; }

        public static OpResult Check(SourceTree t, FixOp op)
        {
            string find = FixCatalog.FindOf(op), done = FixCatalog.DoneOf(op);
            string file = op.Files.FirstOrDefault(f => t.Exists(f) && (Count(t.Text(f), done) == 1 || Count(t.Text(f), find) == 1))
                          ?? op.Files.FirstOrDefault(t.Exists) ?? op.Files[0];
            var r = new OpResult { Op = op, File = file };
            var text = t.Text(file);
            if (text == null) { r.State = "conflict"; r.Detail = "file assente: " + file; return r; }
            int d = Count(text, done), f = Count(text, find);
            if (d == 1) r.State = "applied";
            else if (d > 1) { r.State = "conflict"; r.Detail = file + ": modifica presente " + d + " volte"; }
            else if (f == 1) r.State = "applicable";
            else { r.State = "conflict"; r.Detail = file + (f == 0 ? ": blocco atteso non trovato (riga " + op.Line + " della definizione)" : ": blocco ambiguo, trovato " + f + " volte"); }
            return r;
        }

        static string ManagedBody(string s) { return Regex.Replace(s ?? "", @"(?m)^static FIX_MANIFEST.*$", "").Replace("\r\n", "\n").Trim(); }

        public static OpResult CheckNewFile(SourceTree t, FixDef fix, FixNewFile n)
        {
            var r = new OpResult { File = n.Path };
            if (!t.Exists(n.Path)) { r.State = "applicable"; return r; }
            if (!n.Managed) { r.State = "applied"; return r; }
            var want = Encoding.UTF8.GetString(fix.Files(n.From) ?? new byte[0]);
            var have = t.Text(n.Path);
            if (ManagedBody(have) == ManagedBody(want)) r.State = "applied";
            else if (have != null && have.Contains("GIMZZY-FIX:" + fix.Id)) { r.State = "outdated"; r.Detail = n.Path + ": versione precedente del fix"; }
            else { r.State = "conflict"; r.Detail = n.Path + ": esiste già un file diverso, non creato dal sistema GIMZZY"; }
            return r;
        }

        // The ops a fix needs on this tree: those without a variant, plus the one variant whose blocks are all
        // there (already changed or ready to change). None or more than one: the hook is missing or ambiguous.
        public static List<FixOp> OpsFor(FixDef fix, SourceTree t, out string problem)
        {
            problem = null;
            var common = fix.Ops.Where(o => o.Variant == null).ToList();
            var variants = fix.Ops.Where(o => o.Variant != null).GroupBy(o => o.Variant).ToList();
            if (variants.Count == 0) return common;
            var states = variants.Select(v => (v, checks: v.Where(o => !o.Optional).Select(o => Check(t, o)).ToList())).ToList();
            var done = states.Where(x => x.checks.All(c => c.State == "applied")).ToList();
            var fit = done.Count > 0 ? done : states.Where(x => x.checks.All(c => c.State == "applied" || c.State == "applicable")).ToList();
            if (fit.Count == 1) return common.Concat(fit[0].v).ToList();
            problem = fit.Count == 0
                ? "nessuna delle varianti (" + string.Join(", ", variants.Select(v => v.Key)) + ") corrisponde a questa build: " + states[0].checks.First(c => c.State != "applied" && c.State != "applicable").Detail
                : "aggancio ambiguo: corrispondono le varianti " + string.Join(", ", fit.Select(x => x.v.Key));
            return common.Concat(variants[0]).ToList();
        }

        // The build already reads the switch itself (its own env variable, or the prompt selection the
        // launcher drives for ps5-prompts): the optional op has nothing to add and is not a conflict.
        public static bool SwitchNative(FixDef fix, SourceTree t)
        {
            if (!fix.HasSwitch) return false;
            var env = fix.Runtime.Substring(4).Trim();
            var files = fix.Integrated.SelectMany(i => i.files).Concat(fix.Ops.SelectMany(o => o.Files)).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files)
            {
                var text = t.Text(f); if (text == null) continue;
                if (text.Contains(env)) return true;
                if (fix.Id == "ps5-prompts" && (text.Contains("LARP_PROMPTS") || text.Contains("LARP_KEY_ICONS"))) return true;
            }
            return false;
        }

        public static List<FixReport> Analyze(FixCatalog cat, SourceTree t)
        {
            var list = new List<FixReport>();
            foreach (var fix in cat.Fixes)
            {
                var rep = new FixReport { Def = fix };
                list.Add(rep);
                bool integrated = fix.Integrated.Any(i => i.files.Any(f => t.Exists(f) && Count(t.Text(f), i.regex) > 0));
                if (fix.Kind == "launcher") { rep.State = FixState.Applied; rep.Detail = "Gestita dal launcher a ogni avvio."; continue; }
                if (fix.Kind == "setting")
                {
                    rep.State = integrated ? FixState.Integrated : FixState.Incompatible;
                    rep.Detail = integrated ? "Impostazione del motore, attivabile senza ricompilare." : "Questa build non ha l'impostazione.";
                    continue;
                }
                foreach (var n in fix.NewFiles) rep.Ops.Add(CheckNewFile(t, fix, n));
                string variantProblem;
                foreach (var op in OpsFor(fix, t, out variantProblem)) rep.Ops.Add(Check(t, op));
                if (variantProblem != null) rep.Ops.Insert(0, new OpResult { State = "conflict", File = fix.Ops.First(o => o.Variant != null).Files[0], Detail = variantProblem });
                var core = rep.Ops.Where(o => o.Op == null || !o.Op.Optional).ToList();
                var conflicts = core.Where(o => o.State == "conflict").ToList();
                if (core.All(o => o.State == "applied")) { rep.State = FixState.Applied; rep.Detail = core.Count + " blocchi verificati."; }
                else if (integrated) { rep.State = FixState.Integrated; rep.Detail = "Gli sviluppatori hanno incluso la funzione: non viene riapplicata."; }
                else if (conflicts.Count == 0 && core.Any(o => o.State == "outdated")) { rep.State = FixState.UpdateNeeded; rep.Detail = string.Join("; ", core.Where(o => o.State == "outdated").Select(o => o.Detail)); }
                else if (conflicts.Count == 0) { rep.State = FixState.NotApplied; rep.Detail = core.Count(o => o.State != "applied") + " blocchi da applicare su " + core.Count + "."; }
                else { rep.State = FixState.Incompatible; rep.Detail = "Codice di questa build diverso da quello previsto: " + conflicts[0].Detail + (conflicts.Count > 1 ? " (e altri " + (conflicts.Count - 1) + ")" : ""); }
                rep.SwitchReady = SwitchNative(fix, t) || rep.Ops.Any(o => o.Op != null && o.Op.Optional) && rep.Ops.Where(o => o.Op != null && o.Op.Optional).All(o => o.State == "applied");
            }
            // A fix whose prerequisite cannot be had is not compatible either.
            for (int pass = 0; pass < 3; pass++)
                foreach (var r in list.Where(r => r.State == FixState.NotApplied || r.State == FixState.UpdateNeeded))
                {
                    var bad = r.Def.Requires.Select(id => list.First(x => x.Def.Id == id)).FirstOrDefault(x => x.State == FixState.Incompatible);
                    if (bad != null) { r.State = FixState.Incompatible; r.Detail = "Richiede «" + bad.Def.Name + "», non compatibile con questa build."; }
                }
            return list;
        }

        public class ApplyResult
        {
            public List<string> Applied = new List<string>(), Skipped = new List<string>(), Switches = new List<string>();
            public List<string> Written = new List<string>();
            public List<FixReport> After;
            public string Manifest;
        }

        // The wanted fixes in dependency order, whatever order the catalogue lists them in: a fix is
        // only attempted after the fixes it requires. A cycle is reported, never looped on.
        public static List<FixDef> Ordered(FixCatalog cat, IEnumerable<string> wanted, List<string> problems = null)
        {
            var want = new HashSet<string>(wanted ?? Enumerable.Empty<string>());
            var ordered = new List<FixDef>(); var done = new HashSet<string>(); var visiting = new List<string>();
            Action<FixDef> visit = null;
            visit = fix =>
            {
                if (fix == null || done.Contains(fix.Id)) return;
                if (visiting.Contains(fix.Id))
                {
                    problems?.Add(fix.Name + ": dipendenze circolari (" + string.Join(" → ", visiting.Concat(new[] { fix.Id })) + ")");
                    done.Add(fix.Id); return;
                }
                visiting.Add(fix.Id);
                foreach (var req in fix.Requires) if (want.Contains(req)) visit(cat[req]);
                visiting.Remove(fix.Id);
                if (done.Add(fix.Id)) ordered.Add(fix);
            };
            foreach (var fix in cat.Fixes) if (want.Contains(fix.Id)) visit(fix);
            return ordered;
        }

        // Applies the chosen fixes (only compatible ones) to the tree in memory, then writes the changed files.
        public static ApplyResult Apply(FixCatalog cat, SourceTree t, IEnumerable<string> wanted, string sourceFingerprint, string version, bool write = true)
        {
            var res = new ApplyResult();
            var before = Analyze(cat, t);
            var want = new HashSet<string>(wanted);
            var ok = new HashSet<string>(before.Where(r => r.State == FixState.Applied || r.State == FixState.Integrated).Select(r => r.Def.Id));
            foreach (var fix in Ordered(cat, want, res.Skipped))
            {
                if (fix.Kind != "source") continue;
                // Re-read this fix on the tree as it is now: a prerequisite applied a moment ago may have
                // created the very block this fix hooks into, which the first analysis called incompatible.
                var rep = Analyze(cat, t).First(r => r.Def.Id == fix.Id);
                if (rep.State == FixState.Applied || rep.State == FixState.Integrated) { ok.Add(fix.Id); continue; }
                if (rep.State == FixState.Incompatible || rep.State == FixState.Unknown) { res.Skipped.Add(fix.Name + ": " + rep.Detail); continue; }
                var missing = fix.Requires.Where(r => !ok.Contains(r)).ToList();
                if (missing.Count > 0) { res.Skipped.Add(fix.Name + ": richiede " + string.Join(", ", missing.Select(m => cat[m].Name))); continue; }
                var snap = t.Snapshot(); var changed = new HashSet<string>(t.Changed, StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (var n in fix.NewFiles)
                    {
                        var c = CheckNewFile(t, fix, n);
                        if (c.State == "applied") continue;
                        if (c.State == "conflict") throw new InvalidOperationException(c.Detail);
                        var bytes = fix.Files(n.From) ?? throw new InvalidOperationException("file " + n.From + " mancante nel pacchetto");
                        if (n.Path.EndsWith(".rs") || n.Path.EndsWith(".rc") || n.Path.EndsWith(".toml")) t.Set(n.Path, Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n"));
                        else t.NewBinary[n.Path] = bytes;
                    }
                    string variantProblem; var ops = OpsFor(fix, t, out variantProblem);
                    if (variantProblem != null) throw new InvalidOperationException(variantProblem);
                    foreach (var op in ops.Where(o => !o.Optional))
                    {
                        var c = Check(t, op);
                        if (c.State == "applied") continue;
                        if (c.State != "applicable") throw new InvalidOperationException(c.Detail);
                        ApplyOp(t, op, c.File);
                        if (Check(t, op).State != "applied") throw new InvalidOperationException(c.File + ": verifica dopo la modifica non riuscita");
                    }
                    ok.Add(fix.Id); res.Applied.Add(fix.Id);
                }
                catch (Exception e) { t.Restore(snap, changed); foreach (var k in t.NewBinary.Keys.Where(k => fix.NewFiles.Any(n => n.Path.Equals(k, StringComparison.OrdinalIgnoreCase))).ToList()) t.NewBinary.Remove(k); res.Skipped.Add(fix.Name + ": " + e.Message); }
            }
            // On/off switches of the wanted fixes: wherever the fix is there (ours or the developers') and the
            // runtime module is in. A switch that cannot be put in is reported as skipped, never passed over
            // in silence: the user asked for it and the toggle in the launcher would otherwise do nothing.
            foreach (var fix in Ordered(cat, want).Where(f => ok.Contains(f.Id)))
            {
                string variantProblem; var ops = OpsFor(fix, t, out variantProblem).Where(o => o.Optional).ToList();
                if (ops.Count == 0 || SwitchNative(fix, t)) continue;
                if (variantProblem != null) { res.Skipped.Add(fix.Name + " (interruttore): " + variantProblem); continue; }
                foreach (var op in ops)
                {
                    if (op.Needs != null && !ok.Contains(op.Needs))
                    {
                        res.Skipped.Add(fix.Name + " (interruttore): richiede «" + (cat[op.Needs]?.Name ?? op.Needs) + "», che non è applicato in questa build");
                        continue;
                    }
                    var c = Check(t, op);
                    if (c.State == "applied") continue;
                    if (c.State != "applicable") { res.Skipped.Add(fix.Name + " (interruttore): " + (c.Detail ?? ("non applicabile in " + c.File))); continue; }
                    ApplyOp(t, op, c.File);
                    if (Check(t, op).State == "applied") { if (!res.Switches.Contains(fix.Id)) res.Switches.Add(fix.Id); }
                    else res.Skipped.Add(fix.Name + " (interruttore): verifica dopo la modifica non riuscita in " + c.File);
                }
            }
            // The manifest the launcher reads back from the built executable.
            res.After = Analyze(cat, t);
            res.Manifest = "src=" + (sourceFingerprint ?? "?").Substring(0, Math.Min(16, (sourceFingerprint ?? "?").Length)) + ";ver=" + (version ?? "?") + ";" +
                string.Join(";", res.After.Where(r => r.Def.Kind == "source").Select(r => r.Def.Id + "@" + r.Def.Version + ":" + Code(r.State) + (r.SwitchReady ? "s" : "")));
            var module = cat.Fixes.SelectMany(f => f.NewFiles.Where(n => n.Managed).Select(n => (f, n))).FirstOrDefault();
            if (module.f != null && ok.Contains(module.f.Id))
            {
                var tpl = Encoding.UTF8.GetString(module.f.Files(module.n.From)).Replace("\r\n", "\n");
                t.Set(module.n.Path, tpl.Replace("{{MANIFEST}}", res.Manifest.Replace("\"", "").Replace("\\", "")));
            }
            if (write) res.Written = t.Write();
            return res;
        }
        public static string Code(FixState s) { return s == FixState.Applied ? "A" : s == FixState.Integrated ? "I" : s == FixState.NotApplied ? "N" : s == FixState.UpdateNeeded ? "U" : "X"; }
        public static FixState FromCode(char c) { return c == 'A' ? FixState.Applied : c == 'I' ? FixState.Integrated : c == 'N' ? FixState.NotApplied : c == 'U' ? FixState.UpdateNeeded : FixState.Incompatible; }

        static void ApplyOp(SourceTree t, FixOp op, string file)
        {
            var text = t.Text(file);
            string eol = text.Contains("\r\n") ? "\r\n" : "\n";
            var repl = op.Replace.Replace("\r\n", "\n").Replace("\n", eol);
            if (op.Block) repl = repl.Replace("$", "$$");
            t.Set(file, new Regex(FixCatalog.FindOf(op)).Replace(text, repl, 1));
        }
    }

    // What an installed larp.exe says about itself.
    public class EngineInfo
    {
        public string Path, Sha256, Version, Manifest, SourceFp, ManifestVersion;
        public bool Gimzzy; public DateTime Modified; public long Size;
        public bool HasLarpPrompts, HasLarpKeyIcons;   // the prompt selection the engine reads, seen in the same pass
        public bool HasPromptMarkers => HasLarpPrompts || HasLarpKeyIcons;
        public Dictionary<string, (int version, FixState state, bool sw)> Fixes = new Dictionary<string, (int, FixState, bool)>();
        static readonly Regex ManifestRx = new Regex(@"GIMZZY-FIXES/1;([ -~]{0,4000}?);END", RegexOptions.CultureInvariant);
        static readonly Regex VersionRx = new Regex(@"GIMZZY v(\d+\.\d+(?:\.\d+)?)", RegexOptions.CultureInvariant);
        static readonly Regex BuildPathRx = new Regex(@"GimzzyLarpSrcV([0-9]+\.[0-9]+(?:\.[0-9]+)?)(?:[\\/])crates[\\/]larp(?:-core)?(?=[\\/]|[^ -~])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // One streaming pass: the SHA-256 of the bytes and the markers in the program's printable text (never the whole
        // file in memory: an engine is over a hundred megabytes).
        public static EngineInfo Read(string exe)
        {
            var e = new EngineInfo { Path = exe };
            if (!File.Exists(exe)) return e;
            var fi = new FileInfo(exe);
            e.Size = fi.Length; e.Modified = fi.LastWriteTime;
            Match m = null, vm = null, buildPath = null;
            using (var sha = SHA256.Create())
            {
                using (var s = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
                    foreach (var text in GimzzyLauncher.Packaging.ExeText.Chunks(s, (b, n) => sha.TransformBlock(b, 0, n, null, 0)))
                    {
                        if (!e.Gimzzy && (text.Contains("GIMZZY build") || text.Contains("GIMZZY v"))) e.Gimzzy = true;
                        if (!e.HasLarpPrompts && text.Contains("LARP_PROMPTS")) e.HasLarpPrompts = true;
                        if (!e.HasLarpKeyIcons && text.Contains("LARP_KEY_ICONS")) e.HasLarpKeyIcons = true;
                        if (m == null) { var x = ManifestRx.Match(text); if (x.Success) m = x; }
                        if (vm == null) { var x = VersionRx.Match(text); if (x.Success) vm = x; }
                        if (buildPath == null) { var x = BuildPathRx.Match(text); if (x.Success) buildPath = x; }
                    }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                e.Sha256 = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
            if (m != null)
            {
                e.Manifest = m.Groups[1].Value;
                foreach (var part in e.Manifest.Split(';'))
                {
                    if (part.StartsWith("src=")) e.SourceFp = part.Substring(4);
                    else if (part.StartsWith("ver=")) e.ManifestVersion = part.Substring(4);
                    else
                    {
                        var pm = Regex.Match(part, @"^([a-z0-9-]+)@(\d+):([AINUX])(s?)$");
                        if (pm.Success) e.Fixes[pm.Groups[1].Value] = (int.Parse(pm.Groups[2].Value), FixAnalyzer.FromCode(pm.Groups[3].Value[0]), pm.Groups[4].Value == "s");
                    }
                }
            }
            e.Version = e.ManifestVersion != null && e.ManifestVersion != "?" ? e.ManifestVersion : vm != null ? vm.Groups[1].Value : buildPath != null ? buildPath.Groups[1].Value : (e.Gimzzy ? "0.1.0" : "?");
            return e;
        }
        // Fix states as the executable itself declares them; without a manifest, unknown.
        public List<FixReport> Report(FixCatalog cat)
        {
            var list = new List<FixReport>();
            foreach (var f in cat.Fixes)
            {
                var r = new FixReport { Def = f };
                if (f.Kind == "launcher") { r.State = FixState.Applied; r.Detail = "Gestita dal launcher a ogni avvio."; }
                else if (Manifest == null) { r.State = FixState.Unknown; r.Detail = "Il motore installato non dichiara i propri fix: verifica con il sorgente della build."; }
                else if (f.Kind == "setting") { r.State = FixState.Integrated; r.Detail = "Impostazione del motore."; }
                else if (!Fixes.ContainsKey(f.Id)) { r.State = FixState.NotApplied; r.Detail = "Fix non presente nel motore installato."; }
                else
                {
                    var x = Fixes[f.Id];
                    r.State = (x.state == FixState.Applied || x.state == FixState.Integrated) && x.version < (f.Minimum > 0 ? Math.Min(f.Minimum, f.Version) : f.Version) ? FixState.UpdateNeeded : x.state;
                    r.SwitchReady = x.sw;
                    r.Detail = r.State == FixState.UpdateNeeded ? "Nel motore c'è la versione " + x.version + " del fix, disponibile la " + f.Version + "." : x.sw ? "Attivabile e disattivabile senza ricompilare." : "";
                }
                list.Add(r);
            }
            return list;
        }
    }

    // Paths of one package (the folder of GIMZZY Launcher.exe / APPLICA-FIX.exe).
    public class FixHome
    {
        public readonly string Root;
        public readonly string EngineExe;   // the target port's program, when it is not bin\larp.exe
        public FixHome(string packageRoot, string engineExe = null) { Root = packageRoot; EngineExe = engineExe; }
        public string Bin => Path.Combine(Root, "bin");
        public string Larp => EngineExe ?? Path.Combine(Bin, "larp.exe");
        public string Dir => Path.Combine(Root, "UserData", "fix");
        public string Work => Path.Combine(Dir, "work");
        public string Target => Path.Combine(Dir, "target");
        public string Backups => Path.Combine(Dir, "backups");
        public string Originals => Path.Combine(Dir, "originals");
        public string Packages => Path.Combine(Dir, "packages");
        public string Sources => Path.Combine(Dir, "sources");
        public string StateFile => Path.Combine(Dir, "fix.ini");
        public string PendingFile => Path.Combine(Dir, "pending.ini");
        public string LogFile => Path.Combine(Root, "UserData", "logs", "fix.log");

        public string Get(string key, string def = "")
        {
            if (!File.Exists(StateFile)) return def;
            foreach (var l in File.ReadAllLines(StateFile)) { var i = l.IndexOf('='); if (i > 0 && l.Substring(0, i).Trim() == key) return l.Substring(i + 1).Trim(); }
            return def;
        }
        public void Set(string key, string value)
        {
            Directory.CreateDirectory(Dir);
            var lines = File.Exists(StateFile) ? File.ReadAllLines(StateFile).ToList() : new List<string> { "; Sistema fix GIMZZY - stato (scritto automaticamente)" };
            int at = lines.FindIndex(l => { var i = l.IndexOf('='); return i > 0 && l.Substring(0, i).Trim() == key; });
            if (at >= 0) lines[at] = key + " = " + value; else lines.Add(key + " = " + value);
            File.WriteAllLines(StateFile, lines, new UTF8Encoding(false));
        }
        public void Log(string msg)
        {
            try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(LogFile)); File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8); } catch { }
        }
    }

    public static class FixSystem
    {
        // ---------- catalogue: the built-in package plus the imported ones ----------
        public static Func<string, byte[]> Embedded = name =>
        {
            using (var s = typeof(FixSystem).Assembly.GetManifestResourceStream("fix/" + name))
            {
                if (s == null) return null;
                using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
            }
        };
        public static FixCatalog Catalog(FixHome home, List<string> problems = null)
        {
            var cat = FixCatalog.Parse(Encoding.UTF8.GetString(Embedded("gimzzy-fixes.gfix")), "integrato", Embedded);
            if (Directory.Exists(home.Packages))
                foreach (var dir in Directory.GetDirectories(home.Packages).OrderBy(d => d))
                    foreach (var g in Directory.GetFiles(dir, "*.gfix"))
                    {
                        try
                        {
                            var d = dir; var files = (Func<string, byte[]>)(n => { var p = Path.Combine(d, "files", n); return File.Exists(p) ? File.ReadAllBytes(p) : null; });
                            cat.Merge(FixCatalog.Parse(File.ReadAllText(g), Path.GetFileName(dir), files));
                        }
                        catch (Exception e) { problems?.Add(Path.GetFileName(dir) + ": " + e.Message); }
                    }
            return cat;
        }

        // ---------- sources ----------
        static readonly string[] SkipDirs = { "target", ".git", ".vs", "node_modules", ".larp-patches" };
        public static bool IsSource(string dir) { return dir != null && File.Exists(Path.Combine(dir, "Cargo.toml")) && File.Exists(Path.Combine(dir, "apps", "larp", "src", "run.rs")); }
        public static string FindSource(string dir)
        {
            if (dir == null || !Directory.Exists(dir)) return null;
            if (IsSource(dir)) return dir;
            foreach (var d in Directory.GetDirectories(dir)) { if (IsSource(d)) return d; foreach (var d2 in Directory.GetDirectories(d)) if (IsSource(d2)) return d2; }
            return null;
        }
        public static IEnumerable<string> SourceFiles(string root)
        {
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                foreach (var sub in Directory.GetDirectories(d)) if (!SkipDirs.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase)) stack.Push(sub);
                foreach (var f in Directory.GetFiles(d))
                {
                    var n = Path.GetFileName(f);
                    if (n.Contains(".bak") || n.EndsWith(".orig") || n.EndsWith(".rej")) continue;
                    yield return f.Substring(root.Length).TrimStart('\\');
                }
            }
        }
        public static Dictionary<string, string> Index(string root)
        {
            var idx = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var sha = SHA256.Create())
                foreach (var rel in SourceFiles(root))
                    using (var s = File.OpenRead(Path.Combine(root, rel))) idx[rel] = BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
            return idx;
        }
        public static string Fingerprint(Dictionary<string, string> idx)
        {
            var sb = new StringBuilder();
            foreach (var kv in idx.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)) sb.Append(kv.Key.ToLowerInvariant()).Append('=').Append(kv.Value).Append('\n');
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").ToLowerInvariant();
        }
        public static string SourceVersion(string root)
        {
            foreach (var rel in new[] { @"crates\larp-hle\src\settings\menu.rs", @"crates\larp-gpu\src\overlay\perf.rs" })
            {
                var p = Path.Combine(root, rel);
                if (!File.Exists(p)) continue;
                var m = Regex.Match(File.ReadAllText(p), @"GIMZZY v(\d+\.\d+(?:\.\d+)?)|""GIMZZY"",\s*""v(\d+\.\d+(?:\.\d+)?)""");
                if (m.Success) return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            }
            // The GIMZZY release and the Rust workspace package can have different versions.
            var readme = Path.Combine(root, "README.md");
            if (File.Exists(readme))
            {
                var heading = Regex.Match(File.ReadAllText(readme),
                    @"(?im)^#[ \t]+GIMZZY[ \t]+larp[ \t]+v(?<major>[0-9]+)(?:\.(?<minor>[0-9]+))?(?:\.(?<patch>[0-9]+))?[ \t]*\r?$");
                if (heading.Success)
                    return string.Join(".", new[] { "major", "minor", "patch" }.Select(part => heading.Groups[part].Success ? heading.Groups[part].Value : "0"));
            }
            var c = Path.Combine(root, "Cargo.toml");
            var vm = File.Exists(c) ? Regex.Match(File.ReadAllText(c), @"(?m)^version\s*=\s*""([^""]+)""") : Match.Empty;
            return vm.Success ? vm.Groups[1].Value : "?";
        }

        // Changes since the previously analysed source, when there was one.
        public static string CompareWithPrevious(FixHome home, string fp, Dictionary<string, string> idx, FixCatalog cat)
        {
            Directory.CreateDirectory(home.Sources);
            var mine = Path.Combine(home.Sources, fp.Substring(0, 16) + ".idx");
            if (!File.Exists(mine)) File.WriteAllLines(mine, idx.Select(kv => kv.Value + " " + kv.Key));
            var prevFp = home.Get("last_source_fp");
            string result = null;
            if (prevFp.Length >= 16 && prevFp != fp)
            {
                var prevFile = Path.Combine(home.Sources, prevFp.Substring(0, 16) + ".idx");
                if (File.Exists(prevFile))
                {
                    var prev = File.ReadAllLines(prevFile).Where(l => l.Length > 66).ToDictionary(l => l.Substring(65), l => l.Substring(0, 64), StringComparer.OrdinalIgnoreCase);
                    var added = idx.Keys.Count(k => !prev.ContainsKey(k)); var removed = prev.Keys.Count(k => !idx.ContainsKey(k));
                    var changed = idx.Keys.Where(k => prev.ContainsKey(k) && prev[k] != idx[k]).ToList();
                    var touched = cat.Fixes.SelectMany(f => f.Ops.SelectMany(o => o.Files)).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(f => changed.Contains(f, StringComparer.OrdinalIgnoreCase) || (prev.ContainsKey(f) != idx.ContainsKey(f))).ToList();
                    result = "Rispetto al sorgente analizzato in precedenza: " + changed.Count + " file modificati, " + added + " aggiunti, " + removed + " rimossi." +
                        (touched.Count > 0 ? " File interessati dai fix cambiati: " + string.Join(", ", touched.Select(Path.GetFileName)) + "." : " Nessun file interessato dai fix è cambiato.");
                }
            }
            home.Set("last_source_fp", fp);
            return result;
        }

        // ---------- work copy, build ----------
        // A mirror of the user's source in UserData\fix\work: their folder is never written.
        public static string Mirror(FixHome home, string source, string key, Action<string> say)
        {
            var dst = Path.Combine(home.Work, key, "src");
            Directory.CreateDirectory(dst);
            var want = new HashSet<string>(SourceFiles(source), StringComparer.OrdinalIgnoreCase);
            int copied = 0;
            foreach (var rel in want)
            {
                var a = Path.Combine(source, rel); var b = Path.Combine(dst, rel);
                if (File.Exists(b) && new FileInfo(a).Length == new FileInfo(b).Length && File.GetLastWriteTimeUtc(a) == File.GetLastWriteTimeUtc(b)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(b)); File.Copy(a, b, true); copied++;
            }
            foreach (var rel in SourceFiles(dst).ToList()) if (!want.Contains(rel)) File.Delete(Path.Combine(dst, rel));
            try { var lp = Path.Combine(dst, ".larp-patches"); if (Directory.Exists(lp)) Directory.Delete(lp, true); } catch { }
            say?.Invoke("Copia di lavoro aggiornata (" + copied + " file copiati, " + want.Count + " in totale).");
            return dst;
        }
        public static string Cargo()
        {
            var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin", "cargo.exe");
            if (File.Exists(home)) return home;
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                try { var p = Path.Combine(d.Trim(), "cargo.exe"); if (File.Exists(p)) return p; } catch { }
            return null;
        }
        public const string BuildTarget = "x86_64-pc-windows-msvc";
        public static string BuiltExe(FixHome home) { return Path.Combine(home.Target, BuildTarget, "release", "larp.exe"); }
        static string FileSha(string path)
        {
            if (!File.Exists(path)) return null;
            using (var f = File.OpenRead(path)) using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }
        public static (bool ok, string exe, string tail) Build(FixHome home, string workSrc, Action<string> say, CancellationToken ct)
        {
            var cargo = Cargo() ?? throw new InvalidOperationException("Rust (cargo) non trovato: installa Rust da https://rustup.rs (con il target " + BuildTarget + ": rustup target add " + BuildTarget + ") e gli strumenti di compilazione C++ di Visual Studio (Build Tools, carico di lavoro «Sviluppo di applicazioni desktop con C++») per compilare i fix.");
            Directory.CreateDirectory(home.Target); Directory.CreateDirectory(home.Dir);
            var exe = BuiltExe(home);
            Directory.CreateDirectory(Path.GetDirectoryName(exe));
            // The previous product is set aside, so cargo has to link a fresh executable in this build and a
            // stale binary from an older tree can never be installed by mistake. It comes back if the build fails.
            var aside = exe + ".precedente";
            string asideSha = null;
            try { if (File.Exists(aside)) File.Delete(aside); if (File.Exists(exe)) { asideSha = FileSha(exe); File.Move(exe, aside); } } catch { }
            var started = DateTime.UtcNow;
            var log = Path.Combine(home.Dir, "build.log");
            var psi = new ProcessStartInfo(cargo, "build --release --locked -p larp --target " + BuildTarget + " --color never")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workSrc, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8 };
            psi.EnvironmentVariables["CARGO_TARGET_DIR"] = home.Target;
            psi.EnvironmentVariables["CARGO_TERM_COLOR"] = "never";
            var tail = new Queue<string>(); var sync = new object(); bool freshProduct = false;
            try
            {
                using (var w = new StreamWriter(log, false, new UTF8Encoding(false)) { AutoFlush = true })
                using (var p = new Process { StartInfo = psi })
                {
                    DataReceivedEventHandler h = (s, e) =>
                    {
                        if (e.Data == null) return;
                        lock (sync) { w.WriteLine(e.Data); tail.Enqueue(e.Data); while (tail.Count > 40) tail.Dequeue(); }
                        var l = e.Data.Trim();
                        if (l.StartsWith("Compiling ") || l.StartsWith("Finished") || l.StartsWith("error")) say?.Invoke(l);
                    };
                    p.OutputDataReceived += h; p.ErrorDataReceived += h;
                    p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    while (!p.WaitForExit(500)) if (ct.IsCancellationRequested) { try { p.Kill(); } catch { } throw new OperationCanceledException(); }
                    p.WaitForExit();
                    bool fresh = File.Exists(exe) && (File.GetLastWriteTimeUtc(exe) >= started.AddSeconds(-2) || (asideSha != null && FileSha(exe) != asideSha));
                    freshProduct = p.ExitCode == 0 && fresh;
                    string note = null;
                    if (p.ExitCode == 0 && File.Exists(exe) && !fresh)
                        note = "L'eseguibile prodotto non è stato rigenerato in questa compilazione (data precedente all'inizio della build): non viene installato un binario stantio.";
                    if (p.ExitCode == 0 && !File.Exists(exe))
                        note = "Compilazione riuscita ma l'eseguibile atteso non c'è: " + exe + " (target " + BuildTarget + " installato? rustup target add " + BuildTarget + ").";
                    lock (sync) return (p.ExitCode == 0 && fresh, exe, string.Join("\n", tail) + (note != null ? "\n" + note : ""));
                }
            }
            finally
            {
                // success: the set-aside copy goes; failure/cancel: it is the last good product, put it back
                try
                {
                    if (File.Exists(aside))
                    {
                        if (freshProduct) File.Delete(aside);
                        else { if (File.Exists(exe)) File.Delete(exe); File.Move(aside, exe); }
                    }
                }
                catch { }
            }
        }

        // ---------- install, backups, restore ----------
        public static bool EngineRunning(FixHome home)
        {
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(home.Larp)))
                try { if (string.Equals(Path.GetFullPath(p.MainModule.FileName), Path.GetFullPath(home.Larp), StringComparison.OrdinalIgnoreCase)) return true; } catch { }
            return false;
        }
        // The engine without the user's icons: the launcher keeps the unchanged copy when it puts the chosen icons into larp.exe.
        public static string Unbranded(FixHome home)
        {
            var patched = home.Get("icon_patched"); var b = Path.Combine(home.Dir, "icon", "base.exe");
            if (patched.Length == 64 && File.Exists(b) && File.Exists(home.Larp))
                using (var f = File.OpenRead(home.Larp)) using (var h = SHA256.Create())
                    if (BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant() == patched) return b;
            return home.Larp;
        }
        public static string Backup(FixHome home, string reason)
        {
            var src = Unbranded(home); // backups and originals keep the engine as built, never a copy with the user's icons
            var info = EngineInfo.Read(src);
            var dir = Path.Combine(home.Backups, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(dir);
            File.Copy(src, Path.Combine(dir, "larp.exe"));
            File.WriteAllLines(Path.Combine(dir, "backup.ini"), new[] { "date = " + DateTime.Now.ToString("s"), "reason = " + reason, "version = " + info.Version, "sha256 = " + info.Sha256, "fixes = " + (info.Manifest ?? "nessun manifest") });
            // The executable as it was before any fix of ours: kept once per build, for "Ripristina versione originale".
            // A build that already carries fixes counts as original when the fix system did not install it (a package or an update shipped it).
            var ours = home.Get("fix_installed").Split(',').Contains(info.Sha256.Substring(0, 16));
            if (info.Manifest == null || !ours)
            {
                var o = Path.Combine(home.Originals, info.Sha256.Substring(0, 16));
                if (!Directory.Exists(o)) { Directory.CreateDirectory(o); File.Copy(src, Path.Combine(o, "larp.exe")); File.WriteAllLines(Path.Combine(o, "original.ini"), new[] { "date = " + DateTime.Now.ToString("s"), "version = " + info.Version, "sha256 = " + info.Sha256 }); }
                home.Set("original", info.Sha256.Substring(0, 16));
            }
            home.Log("backup " + dir + " (" + reason + ")");
            return dir;
        }
        public static List<(string dir, string date, string reason, string version)> Backups(FixHome home)
        {
            var l = new List<(string, string, string, string)>();
            if (!Directory.Exists(home.Backups)) return l;
            foreach (var d in Directory.GetDirectories(home.Backups).OrderByDescending(x => x))
            {
                if (!File.Exists(Path.Combine(d, "larp.exe"))) continue;
                var ini = File.Exists(Path.Combine(d, "backup.ini")) ? File.ReadAllLines(Path.Combine(d, "backup.ini")) : new string[0];
                Func<string, string> g = k => ini.Where(x => x.StartsWith(k + " = ")).Select(x => x.Substring(k.Length + 3)).FirstOrDefault() ?? "";
                l.Add((d, g("date"), g("reason"), g("version")));
            }
            return l;
        }

        // The package keeps its integrity list and declared features in step with the installed engine.
        public static void UpdatePackageRecords(FixHome home, EngineInfo now)
        {
            var ver = Path.Combine(home.Bin, "version.ini");
            if (File.Exists(ver) && now.Manifest != null)
            {
                var map = new Dictionary<string, string> { { "ps5-prompts", "ps5-prompts" }, { "dualsense-touchpad", "dualsense-touchpad" }, { "mouse-capture", "mouse-capture" }, { "f2-mouse-release", "f2-mouse-release" }, { "window-title", "custom-title" }, { "window-icons", "custom-icons" } };
                var text = File.ReadAllText(ver);
                text = Regex.Replace(text, @"(?m)^\s*source_fp\s*=.*(\r?\n)?", ""); // describes the engine that was replaced
                var fm = Regex.Match(text, @"(?m)^\s*features\s*=\s*(.*?)\r?$");
                var feats = fm.Success ? fm.Groups[1].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList() : new List<string>();
                foreach (var kv in now.Fixes) if ((kv.Value.state == FixState.Applied || kv.Value.state == FixState.Integrated) && map.ContainsKey(kv.Key) && !feats.Contains(map[kv.Key])) feats.Add(map[kv.Key]);
                var line = "features = " + string.Join(", ", feats);
                text = fm.Success ? text.Substring(0, fm.Index) + line + text.Substring(fm.Groups[1].Index + fm.Groups[1].Length) : text.TrimEnd() + Environment.NewLine + line + Environment.NewLine;
                File.WriteAllText(ver, text, new UTF8Encoding(false));
            }
            // the integrity list last, so it matches both larp.exe and version.ini
            var man = Path.Combine(home.Bin, "manifest.sha256");
            if (File.Exists(man))
            {
                var lines = File.ReadAllLines(man).ToList();
                foreach (var name in new[] { Path.GetFileName(home.Larp), "version.ini" })
                {
                    var file = Path.Combine(home.Bin, name); if (!File.Exists(file)) continue;
                    string hash; using (var f = File.OpenRead(file)) using (var h = SHA256.Create()) hash = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                    var line = hash + "  " + name;
                    int i = lines.FindIndex(l => l.Length > 66 && l.Substring(64).Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (i >= 0) lines[i] = line; else lines.Add(line);
                }
                File.WriteAllLines(man, lines, new UTF8Encoding(false));
            }
        }

        static void RequireCompatibleVersion(FixHome home, EngineInfo current, string candidate)
        {
            var ini = Path.Combine(home.Bin, "version.ini");
            var declared = File.Exists(ini) ? Regex.Match(File.ReadAllText(ini), @"(?m)^\s*version\s*=\s*([0-9]+(?:\.[0-9]+)+)").Groups[1].Value : "";
            var required = Compare(declared, current.Version) > 0 ? declared : current.Version;
            if (string.IsNullOrEmpty(candidate) || candidate == "?" || !Regex.IsMatch(candidate, @"\d"))
                throw new InvalidOperationException("Non è stato possibile leggere la versione del sorgente dei fix: senza una versione verificabile non viene compilato né installato nulla, perché potrebbe essere più vecchia del motore installato (" + required + "). Indica il sorgente della build installata (con la versione GIMZZY in crates\\larp-hle\\src\\settings\\menu.rs, nel README o in Cargo.toml).");
            if (Compare(candidate, required) < 0)
                throw new InvalidOperationException("La versione " + candidate + " dei fix è precedente al motore installato (" + required + "). Serve il sorgente della build installata.");
        }

        // Installs a built engine. Refuses an older build than the one installed and anything not GIMZZY.
        // The engine is changed under the same lock as installs, restores and launcher updates of this folder: never two at once.
        public static int LockWaitMs = 30000;
        static T Locked<T>(FixHome home, Func<T> work)
        {
            using (GimzzyLauncher.Packaging.InstallLock.Take(home.Root, LockWaitMs)) return work();
        }
        public static string Install(FixHome home, string builtExe, string sourceVersion, string reason) { return Locked(home, () => InstallLocked(home, builtExe, sourceVersion, reason)); }
        static string InstallLocked(FixHome home, string builtExe, string sourceVersion, string reason)
        {
            if (EngineRunning(home)) throw new InvalidOperationException("Il gioco è in esecuzione: l'installazione è rimandata alla sua chiusura.");
            var cur = EngineInfo.Read(home.Larp);
            var neu = EngineInfo.Read(builtExe);
            if (!neu.Gimzzy) throw new InvalidDataException("L'eseguibile compilato non contiene l'attribuzione GIMZZY: non installato.");
            if (neu.Manifest == null) throw new InvalidDataException("L'eseguibile compilato non dichiara i fix: non installato.");
            RequireCompatibleVersion(home, cur, sourceVersion);
            RequireCompatibleVersion(home, cur, neu.Version);
            if (neu.Sha256 == cur.Sha256) return null;
            var backup = Backup(home, reason);
            try
            {
                File.Copy(builtExe, home.Larp, true);
                if (EngineInfo.Read(home.Larp).Sha256 != neu.Sha256) throw new IOException("verifica dell'eseguibile installato non riuscita");
            }
            catch (Exception e) { File.Copy(Path.Combine(backup, "larp.exe"), home.Larp, true); throw new IOException("Installazione non riuscita, ripristinato il motore precedente: " + e.Message); }
            UpdatePackageRecords(home, EngineInfo.Read(home.Larp));
            home.Set("engine_sha", neu.Sha256);
            var mine = home.Get("fix_installed").Split(',').Where(x => x.Length > 0).ToList(); mine.Add(neu.Sha256.Substring(0, 16));
            home.Set("fix_installed", string.Join(",", mine.Distinct().Skip(Math.Max(0, mine.Distinct().Count() - 50))));
            home.Log("installed " + builtExe + " sha " + neu.Sha256);
            return backup;
        }
        public static void RestoreExe(FixHome home, string exe, string reason) { Locked(home, () => { RestoreExeLocked(home, exe, reason); return 0; }); }
        static void RestoreExeLocked(FixHome home, string exe, string reason)
        {
            if (EngineRunning(home)) throw new InvalidOperationException("Chiudi il gioco prima del ripristino.");
            if (!File.Exists(exe)) throw new FileNotFoundException("Copia di ripristino non trovata.");
            Backup(home, reason);
            File.Copy(exe, home.Larp, true);
            var now = EngineInfo.Read(home.Larp);
            UpdatePackageRecords(home, now);
            home.Set("engine_sha", now.Sha256);
            home.Log("restored " + exe);
        }
        // The engine as it was before the last change made by the fix system (an undo of a restore is not one).
        public static string LastChange(FixHome home)
        {
            var cur = EngineInfo.Read(home.Larp).Sha256;
            foreach (var b in Backups(home))
            {
                if (b.reason.StartsWith("annullamento") || b.reason.StartsWith("ritorno")) continue;
                var exe = Path.Combine(b.dir, "larp.exe");
                if (EngineInfo.Read(exe).Sha256 != cur) return exe;
            }
            return null;
        }
        public static string OriginalFor(FixHome home)
        {
            var key = home.Get("original");
            var p = key.Length > 0 ? Path.Combine(home.Originals, key, "larp.exe") : null;
            return p != null && File.Exists(p) ? p : null;
        }
        public static int Compare(string a, string b)
        {
            Func<string, int[]> parse = s => Regex.Matches(s ?? "", @"\d+").Cast<Match>().Select(m => int.Parse(m.Value)).ToArray();
            var x = parse(a); var y = parse(b);
            if (x.Length == 0 || y.Length == 0) return 0;
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++) { int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0; if (p != q) return p.CompareTo(q); }
            return 0;
        }

        // ---------- deferred work while the game runs ----------
        public static void Defer(FixHome home, string builtExe, string version, string reason)
        {
            var staged = Path.Combine(home.Dir, "pending-larp.exe");
            File.Copy(builtExe, staged, true);
            File.WriteAllLines(home.PendingFile, new[] { "exe = " + staged, "version = " + version, "reason = " + reason, "date = " + DateTime.Now.ToString("s") });
            home.Log("install deferred until the game closes");
        }
        // "Ripristina modifiche" / "Ripristina versione originale": now, or when the game closes.
        public static string Restore(FixHome home, bool original)
        {
            string exe, reason;
            if (original) { exe = OriginalFor(home) ?? throw new InvalidOperationException("Nessuna copia originale registrata per questa build: il motore non è mai stato modificato dal sistema fix."); reason = "ritorno alla versione originale"; }
            else { exe = LastChange(home) ?? throw new InvalidOperationException("Nessuna modifica da annullare."); reason = "annullamento delle modifiche"; }
            if (EngineRunning(home)) { DeferRestore(home, exe, reason); return "Il gioco è in esecuzione: il ripristino avverrà alla sua chiusura, senza interromperlo."; }
            RestoreExe(home, exe, reason);
            return original ? "Versione originale del motore ripristinata." : "Ripristinato il motore precedente all'ultima modifica.";
        }
        // A restore asked for while the game runs: done when it closes.
        public static void DeferRestore(FixHome home, string exe, string reason)
        {
            var staged = Path.Combine(home.Dir, "pending-larp.exe");
            File.Copy(exe, staged, true);
            File.WriteAllLines(home.PendingFile, new[] { "mode = restore", "exe = " + staged, "reason = " + reason, "date = " + DateTime.Now.ToString("s") });
            home.Log("restore deferred until the game closes");
        }
        public static bool HasPending(FixHome home) { return File.Exists(home.PendingFile); }
        public static string PendingText(FixHome home)
        {
            if (!File.Exists(home.PendingFile)) return null;
            var ini = File.ReadAllLines(home.PendingFile);
            Func<string, string> g = k => ini.Where(x => x.StartsWith(k + " = ")).Select(x => x.Substring(k.Length + 3)).FirstOrDefault();
            return (g("mode") == "restore" ? "Ripristino del motore" : "Installazione del motore con i fix") + " in attesa della chiusura del gioco (" + (g("reason") ?? "") + ").";
        }
        public static string RunPending(FixHome home)
        {
            if (!File.Exists(home.PendingFile) || EngineRunning(home)) return null;
            var ini = File.ReadAllLines(home.PendingFile);
            Func<string, string> g = k => ini.Where(x => x.StartsWith(k + " = ")).Select(x => x.Substring(k.Length + 3)).FirstOrDefault();
            bool done = true;
            try
            {
                if (g("mode") == "restore") { RestoreExe(home, g("exe"), g("reason") ?? "ripristino rimandato"); return "ripristinato"; }
                return Install(home, g("exe"), g("version"), g("reason") ?? "fix rimandati");
            }
            // another install or update holds the engine: the operation stays pending for the next occasion
            catch (GimzzyLauncher.Packaging.PackageException e) when (e.Kind == GimzzyLauncher.Packaging.ProblemKind.Busy) { done = false; throw; }
            finally { if (done) { File.Delete(home.PendingFile); try { File.Delete(g("exe")); } catch { } } }
        }

        // The source to use: the one chosen before, else the package's own (its ZIP is unpacked once into UserDataix).
        public static string DefaultSource(FixHome home)
        {
            var s = home.Get("source_dir");
            if (IsSource(s)) return s;
            var inPkg = FindSource(Path.Combine(home.Root, "source")); if (inPkg != null) return inPkg;
            var zip = Directory.Exists(Path.Combine(home.Root, "source")) ? Directory.GetFiles(Path.Combine(home.Root, "source"), "*src*.zip").FirstOrDefault() : null;
            if (zip == null) return null;
            string sha; using (var f = File.OpenRead(zip)) using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").Substring(0, 12).ToLowerInvariant();
            var dest = Path.Combine(home.Dir, "pkgsrc", sha);
            var found = FindSource(dest); if (found != null) return found;
            var tmp = dest + ".tmp"; if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            GimzzyLauncher.Packaging.SafeZip.ExtractAll(zip, tmp);
            Directory.Move(tmp, dest);
            home.Log("package source unpacked to " + dest);
            return FindSource(dest);
        }

        // ---------- the whole job: analyse, copy, apply, build, install ----------
        public class JobResult
        {
            public List<FixReport> Before, After; public FixAnalyzer.ApplyResult Applied; public string Version, Fingerprint, Comparison, Installed, Backup, BuildTail;
            public bool Built, Deferred, NothingToDo;
        }
        // "Already up to date" is only true when nothing was skipped, every wanted source fix is in the
        // resulting tree and declared by the installed engine at (at least) the minimum version the
        // catalogue accepts, and every expected on/off switch is ready. Anything else must build (or at
        // least report the skipped fixes), never declare success over a fix that is not there.
        public static bool AlreadyUpToDate(FixCatalog cat, IEnumerable<string> wanted, FixAnalyzer.ApplyResult applied, EngineInfo engine)
        {
            if (cat == null || applied == null || applied.After == null || applied.Skipped.Count > 0) return false;
            if (engine == null || engine.Manifest == null) return false;
            var ids = (wanted ?? Enumerable.Empty<string>()).Distinct().ToList();
            bool any = false;
            foreach (var id in ids)
            {
                var def = cat[id]; if (def == null) return false;
                if (def.Kind != "source") continue;
                any = true;
                var after = applied.After.FirstOrDefault(r => r.Def.Id == id);
                if (after == null || (after.State != FixState.Applied && after.State != FixState.Integrated)) return false;
                (int version, FixState state, bool sw) entry;
                if (!engine.Fixes.TryGetValue(id, out entry)) return false;
                if (entry.state != FixState.Applied && entry.state != FixState.Integrated) return false;
                int required = def.Minimum > 0 ? Math.Min(def.Minimum, def.Version) : def.Version;
                if (entry.version < required) return false;
                if (def.HasSwitch && !after.SwitchReady && !(id == "ps5-prompts" && engine.HasPromptMarkers)) return false;
                if (def.HasSwitch && !entry.sw && !(id == "ps5-prompts" && engine.HasPromptMarkers)) return false;
            }
            return any;
        }

        public static JobResult ApplyAll(FixHome home, FixCatalog cat, string source, IEnumerable<string> wanted, bool build, bool install, Action<string> say, CancellationToken ct)
        {
            var r = new JobResult();
            var want = (wanted ?? Enumerable.Empty<string>()).Select(w => (w ?? "").Trim()).Where(w => w.Length > 0).Distinct().ToList();
            if (!IsSource(source)) throw new InvalidOperationException("Cartella del sorgente non valida: serve la cartella con Cargo.toml e apps\\larp\\src\\run.rs.");
            var unknown = want.Where(id => cat[id] == null).ToList();
            if (unknown.Count > 0) throw new InvalidOperationException("Fix sconosciuti: " + string.Join(", ", unknown) + ". Fix disponibili: " + string.Join(", ", cat.Fixes.Select(f => f.Id)) + ".");
            // Preflight, before hashing/mirroring/analysing the whole tree or reading the whole engine:
            // a build needs a readable source version, the target engine to replace, and cargo.
            r.Version = SourceVersion(source);
            EngineInfo cur = null;
            if (build)
            {
                if (string.IsNullOrEmpty(r.Version) || r.Version == "?" || !Regex.IsMatch(r.Version, @"\d"))
                    throw new InvalidOperationException("Non è stato possibile leggere la versione del sorgente dei fix (" + source + "): senza una versione verificabile non compilo né installo nulla, perché il sorgente potrebbe essere più vecchio del motore installato. Indica il sorgente della build installata (versione GIMZZY in crates\\larp-hle\\src\\settings\\menu.rs, nel README o in Cargo.toml).");
                if (install && !File.Exists(home.Larp))
                    throw new InvalidOperationException("Motore da correggere non trovato: " + home.Larp + ". Controlla che il port GIMZZY/larp sia installato in " + home.Root + " (cartella bin con il programma del motore) prima di applicare i fix.");
                if (Cargo() == null)
                    throw new InvalidOperationException("Rust (cargo) non trovato: per compilare i fix installa Rust da https://rustup.rs (target " + BuildTarget + ": rustup target add " + BuildTarget + ") e gli strumenti di compilazione C++ di Visual Studio (Build Tools, carico di lavoro «Sviluppo di applicazioni desktop con C++»), poi riprova. Nessun file è stato modificato.");
                if (install) { cur = EngineInfo.Read(home.Larp); RequireCompatibleVersion(home, cur, r.Version); }
            }
            say?.Invoke("Analisi del sorgente…");
            var idx = Index(source); r.Fingerprint = Fingerprint(idx);
            r.Comparison = CompareWithPrevious(home, r.Fingerprint, idx, cat);
            r.Before = FixAnalyzer.Analyze(cat, new SourceTree(source));
            var key = Regex.Replace(r.Version, "[^0-9A-Za-z.]", "") + "-" + r.Fingerprint.Substring(0, 8);
            var work = Mirror(home, source, key, say);
            var tree = new SourceTree(work);
            r.Applied = FixAnalyzer.Apply(cat, tree, want, r.Fingerprint, r.Version);
            r.After = r.Applied.After;
            say?.Invoke("Fix applicati alla copia: " + (r.Applied.Applied.Count == 0 ? "nessuno da applicare" : string.Join(", ", r.Applied.Applied)) + ".");
            foreach (var skipped in r.Applied.Skipped) say?.Invoke("Fix non applicato: " + skipped);
            home.Log("apply " + key + ": applied=" + string.Join(",", r.Applied.Applied) + " skipped=" + string.Join(" | ", r.Applied.Skipped));
            if (!build) return r;
            if (cur == null) cur = EngineInfo.Read(home.Larp);
            var treeHash = Fingerprint(Index(work));
            var lastBuilt = BuiltExe(home);
            bool upToDate = AlreadyUpToDate(cat, want, r.Applied, cur);
            // The package says which source its engine was built from (version.ini source_fp): that source with nothing left to apply needs no build.
            var verIni = Path.Combine(home.Bin, "version.ini");
            var shipped = File.Exists(verIni) ? Regex.Match(File.ReadAllText(verIni), @"(?m)^\s*source_fp\s*=\s*([0-9a-f]{16,})").Groups[1].Value : "";
            if (shipped.Length > 0 && r.Fingerprint.StartsWith(shipped) && r.Applied.Applied.Count == 0 && r.Applied.Switches.Count == 0 && cur.Manifest != null)
            {
                if (upToDate) { r.NothingToDo = true; say?.Invoke("Il motore del pacchetto è già compilato da questo sorgente, con tutti i fix compatibili."); return r; }
                say?.Invoke("Il motore viene dal sorgente indicato, ma non è già aggiornato: " + (r.Applied.Skipped.Count > 0 ? string.Join("; ", r.Applied.Skipped) : "qualche fix richiesto non risulta applicato nel motore o il suo interruttore non è pronto") + ". Compilo la copia corretta.");
            }
            if (home.Get("built_tree") == treeHash && File.Exists(lastBuilt) && cur.SourceFp != null && r.Fingerprint.StartsWith(cur.SourceFp) && cur.Manifest == EngineInfo.Read(lastBuilt).Manifest)
            {
                if (upToDate) { r.NothingToDo = true; say?.Invoke("Il motore installato è già compilato da questo sorgente con questi fix."); return r; }
                say?.Invoke("La copia era già stata compilata, ma il motore non risulta aggiornato (" + (r.Applied.Skipped.Count > 0 ? string.Join("; ", r.Applied.Skipped) : "fix o interruttori mancanti nel motore") + "): ricompilo e reinstallo.");
            }
            say?.Invoke("Compilazione della copia di lavoro (può richiedere diversi minuti)…");
            var b = Build(home, work, say, ct);
            r.BuildTail = b.tail;
            if (!b.ok) throw new InvalidOperationException("Compilazione non riuscita: il motore installato non è stato toccato.\n\n" + b.tail);
            r.Built = true; home.Set("built_tree", treeHash);
            if (!install) return r;
            if (EngineRunning(home)) { Defer(home, b.exe, r.Version, "fix " + string.Join(",", r.Applied.Applied)); r.Deferred = true; say?.Invoke("Il gioco è in esecuzione: installazione rimandata alla chiusura."); return r; }
            r.Backup = Install(home, b.exe, r.Version, "prima dei fix " + string.Join(",", r.Applied.Applied));
            r.Installed = home.Larp;
            say?.Invoke(r.Backup == null ? "Il motore installato è già identico." : "Motore installato; backup del precedente creato.");
            return r;
        }

        // ---------- importing a fix package (folder or ZIP) ----------
        public static string Import(FixHome home, string path)
        {
            string dir = path; string temp = null;
            try
            {
                if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    temp = Path.Combine(home.Dir, "import-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    GimzzyLauncher.Packaging.SafeZip.ExtractAll(path, temp);
                    dir = temp;
                }
                if (!Directory.Exists(dir)) throw new FileNotFoundException("Pacchetto non trovato.");
                var gfix = Directory.GetFiles(dir, "*.gfix", SearchOption.AllDirectories);
                if (gfix.Length > 0)
                {
                    var root = Path.GetDirectoryName(gfix[0]);
                    var files = (Func<string, byte[]>)(n => { var p = Path.Combine(root, "files", n); return File.Exists(p) ? File.ReadAllBytes(p) : null; });
                    var cat = FixCatalog.Parse(File.ReadAllText(gfix[0]), "importato", files);
                    foreach (var f in cat.Fixes) foreach (var n in f.NewFiles) if (files(n.From) == null) throw new InvalidDataException(f.Id + ": manca il file " + n.From);
                    var name = Regex.Replace(string.IsNullOrEmpty(cat.Title) ? Path.GetFileNameWithoutExtension(gfix[0]) : cat.Title, @"[^\w.-]+", "-");
                    var dest = Path.Combine(home.Packages, name);
                    if (Directory.Exists(dest)) Directory.Delete(dest, true);
                    Directory.CreateDirectory(dest);
                    File.Copy(gfix[0], Path.Combine(dest, Path.GetFileName(gfix[0])));
                    if (Directory.Exists(Path.Combine(root, "files"))) foreach (var f in Directory.GetFiles(Path.Combine(root, "files"))) { Directory.CreateDirectory(Path.Combine(dest, "files")); File.Copy(f, Path.Combine(dest, "files", Path.GetFileName(f))); }
                    home.Log("imported package " + name);
                    return "Pacchetto «" + name + "» importato: " + cat.Fixes.Count + " fix (" + string.Join(", ", cat.Fixes.Select(f => f.Name + " v" + f.Version)) + "). Sostituisce quelli integrati solo se di versione più alta.";
                }
                // The earlier GIMZZY-FIX packages (PowerShell scripts): recognised, never run; their logic is built in.
                var ps1 = Directory.GetFiles(dir, "APPLICA-FIX.ps1", SearchOption.AllDirectories).FirstOrDefault();
                if (ps1 != null)
                {
                    var t = File.ReadAllText(ps1);
                    var known = new List<string>();
                    if (t.Contains("Style::PlayStation")) known.Add("Icone PlayStation");
                    if (t.Contains("(20, VIEW)")) known.Add("Touchpad PS5");
                    if (t.Contains("start_capture_only")) known.Add("Cattura del mouse");
                    if (t.Contains("cursor_is_free")) known.Add("F2: rilascio e cattura del mouse");
                    if (t.Contains("branding")) known.Add("Icona e dati dell'eseguibile (con titolo fisso)");
                    if (t.Contains("-Intro")) known.Add("Introduzione");
                    var dest = Path.Combine(home.Packages, "legacy-" + Path.GetFileName(Path.GetDirectoryName(ps1)));
                    Directory.CreateDirectory(dest);
                    foreach (var f in Directory.GetFiles(Path.GetDirectoryName(ps1)).Where(f => Regex.IsMatch(Path.GetExtension(f), @"^\.(ps1|cmd|txt|ico)$", RegexOptions.IgnoreCase)))
                        File.Copy(f, Path.Combine(dest, Path.GetFileName(f) + (f.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? "" : ".legacy")), true);
                    home.Log("recognised legacy package " + dest);
                    return "Pacchetto GIMZZY-FIX precedente riconosciuto (script PowerShell, non eseguiti). Contiene: " + string.Join(", ", known) +
                        ". Queste correzioni sono già nel sistema unificato con controlli di compatibilità per le nuove build; il titolo fisso è sostituito dal titolo personalizzabile." +
                        (Directory.GetFiles(dest, "*.ico").Length > 0 ? " L'icona del pacchetto è disponibile in UserData\\fix\\packages per la Personalizzazione." : "");
                }
                throw new InvalidDataException("Nessuna definizione di fix (.gfix) né pacchetto GIMZZY-FIX riconosciuto nella cartella o nell'archivio.");
            }
            finally { if (temp != null) try { Directory.Delete(temp, true); } catch { } }
        }
    }
}

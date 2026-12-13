// Where each port keeps its saves, and the user's consent for what a runtime description asks. Ports with the same save
// format may share a folder; any other port has its own. Nothing here moves, converts or deletes a save: changing the mode
// only changes the folder the next start uses, and a backup of the current one is taken first by the caller.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GimzzyLauncher.Porting
{
    public sealed partial class PortRegistry
    {
        // The shared folder of the larp format is the one every version before 2.0 used, so nothing moves on update.
        public string SharedDataDir(string format) => string.IsNullOrEmpty(format) || format == "larp" ? Path.Combine(UserData, "data") : Path.Combine(UserData, "data-" + SafeFormat(format));
        public string IsolatedDataDir(PortEntry p) => Path.Combine(StateDir(p.Id), "data");

        public bool Isolated(PortEntry p) => p != null && p.SavesMode == "isolated";

        public string DataDirFor(PortEntry p)
        {
            if (p == null) return SharedDataDir(null);
            return Isolated(p) ? IsolatedDataDir(p) : SharedDataDir(p.SaveFormat);
        }

        // Ports whose saves another port can read: same declared format. No format, no sharing.
        public IEnumerable<PortEntry> SaveCompatible(PortEntry p)
            => p?.SaveFormat == null ? Enumerable.Empty<PortEntry>() : State.Ports.Where(o => o != p && string.Equals(o.SaveFormat, p.SaveFormat, StringComparison.OrdinalIgnoreCase));

        // shared is allowed only with a declared format; returns why not, or null once set
        public string SetSavesMode(PortEntry p, string mode)
        {
            if (mode != "shared" && mode != "isolated") return "Modalità non valida.";
            if (mode == "shared" && string.IsNullOrEmpty(p.SaveFormat))
                return "Questo port non dichiara il formato dei suoi salvataggi: per non rischiare di rovinarli, i salvataggi restano separati.";
            lock (sync) { p.SavesMode = mode; SaveLocked(); }
            return null;
        }

        public RuntimeContext ContextFor(PortEntry p, string gameExe, string cacheBase)
        {
            var root = RootOf(p);
            var c = new RuntimeContext
            {
                PortDir = root, BinDir = Path.Combine(root, "bin"),
                GameExe = gameExe, GameDir = string.IsNullOrEmpty(gameExe) ? null : Path.GetDirectoryName(gameExe),
                DataDir = DataDirFor(p), CacheDir = CacheDirFor(p, cacheBase),
            };
            c.SavesDir = p.Runtime?.Saves != null ? SafeResolve(p.Runtime.Saves, c) : c.DataDir;
            if (p.RuntimeConsent != null && p.RuntimeConsent == RuntimePolicy.Fingerprint(p.Runtime))
                c.Authorized.AddRange((p.Runtime?.Allowed ?? new List<string>()).Select(a => RuntimePolicy.Expand(a, c)));
            return c;
        }

        static string SafeResolve(string template, RuntimeContext c)
        {
            try { return RuntimePolicy.Resolve(template, c); } catch { return c.DataDir; }
        }

        public bool NeedsConsent(PortEntry p) => p?.Runtime != null && RuntimePolicy.ConsentItems(p.Runtime).Count > 0 && p.RuntimeConsent != RuntimePolicy.Fingerprint(p.Runtime);
        public bool RunAllowed(PortEntry p) => p?.Runtime != null && p.RuntimeConsent == RuntimePolicy.Fingerprint(p.Runtime);

        public void GrantConsent(PortEntry p)
        {
            lock (sync) { p.RuntimeConsent = RuntimePolicy.Fingerprint(p.Runtime); SaveLocked(); }
            Log("port " + p.Id + ": runtime description allowed by the user");
        }

        // The description's checks; starting the program only once the user allowed this description.
        public List<StepResult> VerifyRuntime(PortEntry p, string gameExe, string cacheBase)
        {
            var c = ContextFor(p, gameExe, cacheBase);
            var exe = p.Runtime?.Exe != null ? RuntimePolicy.Resolve(p.Runtime.Exe, c) : ExeOf(p);
            var res = RuntimePolicy.RunVerify(p.Runtime, c, exe, RunAllowed(p), (x, a, w, t) => RunProgram(x, a, w, t));
            if (res.Count > 0 && res.Any(r => r.What.StartsWith("avvia")))
                MarkVerified(p, res.All(r => r.Ok), res.All(r => r.Ok) ? "verifiche del profilo superate" : res.First(r => !r.Ok).ToString());
            return res;
        }

        public void RevokeConsent(PortEntry p) { lock (sync) { p.RuntimeConsent = null; SaveLocked(); } }

        static string SafeFormat(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? char.ToLowerInvariant(ch) : '-').ToArray());
    }
}

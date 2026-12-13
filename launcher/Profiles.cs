using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GimzzyLauncher
{
    // The four starting points of the Grafica page. Each one sets only engine options whose effect the engine documents
    // (upscaler, its mode, frame generation, Reflex) and only values the installed engine declares; the rules for the card
    // are the same as the hardware configuration's: DLSS on NVIDIA, FSR elsewhere, frame generation on RTX 40/50 only.
    public sealed class GraphicsProfile
    {
        public string Name, About;
        public List<(string key, string value, string chip)> Settings = new List<(string, string, string)>();
        public bool Matches(Func<string, string> current) { return Settings.Count > 0 && Settings.All(s => current(s.key) == s.value); }
    }

    // Which card does the work: a laptop has the processor's graphics beside its own card, a desktop may have an Intel Arc
    // with an AMD processor. Names decide only between known families; memory decides the rest.
    public static class GpuKinds
    {
        public static bool Discrete(string vendor, string name, long vram)
        {
            var n = name ?? "";
            switch (vendor)
            {
                case "NVIDIA": return true;
                // "Intel(R) Arc(TM) A770 Graphics", "Arc B580" are cards; "Intel(R) Arc(TM) Graphics" is a Core Ultra's own
                case "Intel": return Regex.IsMatch(n, @"\bArc(\(TM\))?\s+[AB]\d{3}", RegexOptions.IgnoreCase);
                // "Radeon RX 7800 XT", "Radeon Pro W7600", "Radeon VII" are cards; "Radeon(TM) Graphics", "780M", "Vega 8" are not
                case "AMD":
                    if (Regex.IsMatch(n, @"\bRX\s*\d|Radeon\s*(\(TM\)\s*)?(Pro|VII)\b", RegexOptions.IgnoreCase)) return true;
                    if (Regex.IsMatch(n, @"Radeon\s*(\(TM\)\s*)?(Graphics|\d{3}M\b)|Vega\s*\d", RegexOptions.IgnoreCase)) return false;
                    return vram >= (3L << 30);
                default: return false;
            }
        }

        // order: the card that does the work first
        public static int Rank(string vendor, string name, long vram) => (Discrete(vendor, name, vram) ? 2 : 0) + (vendor == "NVIDIA" || vendor == "AMD" || vendor == "Intel" ? 1 : 0);
    }

    public static class GraphicsProfiles
    {
        // declared(key) gives the values the engine accepts for that option, or null when it has no such option
        public static List<GraphicsProfile> For(string vendor, string gpuName, Func<string, ICollection<string>> declared)
        {
            bool nvidia = vendor == "NVIDIA";
            bool fg = nvidia && gpuName != null && Regex.IsMatch(gpuName, @"RTX\s*(40|50)\d\d");
            string up = nvidia ? "dlss" : "fsr", upName = nvidia ? "DLSS" : "FSR";
            var list = new List<GraphicsProfile>();
            Func<string, string, string, string, string, GraphicsProfile> make = (name, about, mode, modeName, gen) =>
            {
                var p = new GraphicsProfile { Name = name, About = about };
                Action<string, string, string> add = (k, v, chip) => { var d = declared(k); if (d != null && d.Contains(v)) p.Settings.Add((k, v, chip)); };
                add("upscaler", up, null);
                add("upscaler_mode", mode, upName + " " + modeName);
                add("frame_generation", gen, gen == "off" ? "Nessuna generazione" : "Generazione " + gen);
                if (nvidia) add("reflex", name == "Latenza minima" ? "boost" : "on", name == "Latenza minima" ? "Reflex Boost" : "Reflex");
                return p;
            };
            list.Add(make("Prestazioni", "Più fotogrammi, dettagli lontani più morbidi", "performance", "Prestazioni", fg ? "2x" : "off"));
            list.Add(make("Bilanciato", "Margine nelle zone affollate", "balanced", "Bilanciata", fg ? "2x" : "off"));
            list.Add(make("Qualità", "Immagine più definita", "quality", "Qualità", fg ? "2x" : "off"));
            list.Add(make("Latenza minima", "Solo fotogrammi reali, risposta più rapida", "quality", "Qualità", "off"));
            // a profile the engine cannot express (no upscaler option) is not offered, nor one identical to an earlier one
            // (without Reflex and frame generation, Latenza minima would be Qualità under another name)
            var seen = new HashSet<string>();
            return list.Where(p => p.Settings.Any(s => s.key == "upscaler_mode") && seen.Add(string.Join(";", p.Settings.Select(s => s.key + "=" + s.value)))).ToList();
        }

        // the benchmark records the profile in force as "profilo <name>" in its settings line
        public static string Tag(GraphicsProfile p) { return "profilo " + p.Name; }
        public static BenchResult LastMeasured(GraphicsProfile p, IEnumerable<BenchResult> history)
        {
            var tag = " · " + Tag(p);
            return history.LastOrDefault(r => r.Settings != null && (r.Settings.EndsWith(tag, StringComparison.Ordinal) || r.Settings.Contains(tag + " ·")));
        }
    }
}

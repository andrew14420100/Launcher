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

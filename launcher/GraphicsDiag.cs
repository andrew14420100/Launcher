// GIMZZY Launcher (unofficial) - what the graphics page works with, written out for the collaudo and for support:
// where the engine's options come from, the file the engine reads, the hardware, and a change read back.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GimzzyLauncher
{
    public static partial class SelfTest
    {
        // args: "auto" applies the configuration for this hardware; key=value sets an engine option as the page does.
        // A line starting with "ERRORE" marks a check that failed.
        public static string GraphicsDump(string[] args)
        {
            var sb = new StringBuilder();
            Action<string> line = s => sb.AppendLine(s);
            Action<string> error = s => sb.AppendLine("ERRORE " + s);
            var cfg = new Config();
            var game = GameInfo.Detect(cfg.GameDir, cfg.GameExe);
            var file = EngineSettings.FileFor(game);

            line("launcher " + typeof(SelfTest).Assembly.GetName().Version);
            line("motore: " + (File.Exists(P.Larp) ? "bin\\larp.exe presente" : "bin\\larp.exe assente")
                 + ", versione " + (new IniFile(P.VersionIni).Get("version") ?? "non indicata (bin\\version.ini assente)"));
            line("bin\\settings-template.ini: " + (File.Exists(P.SettingsTemplate) ? "presente" : "assente"));
            line("settings.ini: " + file + (File.Exists(file) ? "" : " (non ancora scritto)"));
            var env = Runner.BuildEnv(cfg, Options.Load(), cfg["resolution", "default"]);
            string dataDir; env.TryGetValue("LARP_DATA_DIR", out dataDir);
            line("LARP_DATA_DIR: " + dataDir);
            if (!string.Equals(Path.GetFullPath(Path.GetDirectoryName(Path.GetDirectoryName(file))), Path.GetFullPath(dataDir ?? ""), StringComparison.OrdinalIgnoreCase))
                error("il launcher scrive settings.ini fuori dalla cartella dati con cui avvia il motore");

            string from;
            var opts = EngineSettings.Options(EngineSettings.Open(file), out from);
            line("opzioni del motore: " + opts.Count + ", da " + from);
            if (opts.Count == 0) error("nessuna opzione grafica disponibile");
            foreach (var s in opts) line("  [" + s.Section + "] " + s.Key + " = " + s.Value + "  (" + string.Join(", ", s.Values) + ")");
            var opt = Options.Load();
            line("options.ini: " + P.OptionsIni + (File.Exists(P.OptionsIni) ? "" : " (assente)"));
            foreach (var k in Options.Defaults.Keys) line("  " + k + " = " + opt.Get(k, Options.Defaults[k]));

            var hw = Hw.Read();
            line("CPU: " + hw.Cpu + ", " + hw.Cores + " core / " + hw.Threads + " thread");
            line("RAM: " + Util.Size(hw.Ram));
            foreach (var g in hw.Gpus) line("GPU: " + g.Name + " (" + g.Vendor + "), memoria video " + (g.Vram > 0 ? Util.Size(g.Vram) : "non rilevata") + ", driver " + g.Driver);
            if (hw.Gpus.Count == 0) line("GPU: nessuna rilevata");
            line("schermo: " + hw.ScreenW + "x" + hw.ScreenH);

            foreach (var a in args)
            {
                if (a == "auto")
                {
                    var done = AutoConfig.Apply(hw, cfg, EngineSettings.Open(file));
                    line("configurazione automatica:"); foreach (var d in done) line("  " + d);
                    continue;
                }
                int eq = a.IndexOf('=');
                if (eq <= 0) { error("argomento non valido: " + a); continue; }
                string key = a.Substring(0, eq), value = a.Substring(eq + 1);
                var def = EngineSettings.Options(EngineSettings.Open(file)).FirstOrDefault(s => s.Key == key);
                if (def == null) { error(key + ": opzione non presente"); continue; }
                if (!def.Values.Contains(value)) { error(key + ": valore " + value + " non ammesso"); continue; }
                // the same steps as a choice on the page
                var f = EngineSettings.Open(file); f.Set(key, value, def.Section); f.Save();
                var back = new IniFile(file).Get(key);
                if (back == value) line("impostato " + key + " = " + value + ", riletto dal file");
                else error(key + ": scritto " + value + ", riletto " + (back ?? "nulla"));
            }
            return sb.ToString();
        }
    }
}

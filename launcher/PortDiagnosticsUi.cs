// Gestione port · Diagnostica: the checkup of the selected port, run on request, with what only Windows can tell
// (graphics driver, the last start's errors, the engine's settings) and a safe fix beside each problem.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GimzzyLauncher.Porting;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        Dictionary<string, (DateTime when, List<DiagFinding> found)> portChecks = new Dictionary<string, (DateTime, List<DiagFinding>)>();

        Border PortDiagnosticsCard(PortEntry p)
        {
            var list = new StackPanel();
            var run = Btn("Controlla ora", () => RunPortCheck(p), true);
            if (portChecks.TryGetValue(p.Id, out var last))
            {
                var problems = last.found.Where(x => x.Level == DiagLevel.Error || x.Level == DiagLevel.Warn).ToList();
                list.Children.Add(T(problems.Count == 0 ? "Nessun problema trovato." : problems.Count + (problems.Count == 1 ? " cosa da sistemare." : " cose da sistemare."), "Body"));
                foreach (var d in last.found.OrderByDescending(x => x.Level).ThenBy(x => x.Area))
                {
                    var dd = d;
                    var fix = FixButton(p, dd);
                    var check = Check(d.Level == DiagLevel.Ok || d.Level == DiagLevel.Info, d.Area + " · " + d.Title, d.Detail ?? "", d.Level == DiagLevel.Warn || d.Level == DiagLevel.Info);
                    if (fix == null) list.Children.Add(check);
                    else
                    {
                        var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        g.Children.Add(check); fix.VerticalAlignment = VerticalAlignment.Center; fix.Margin = new Thickness(12, 0, 0, 0); Grid.SetColumn(fix, 1); g.Children.Add(fix);
                        list.Children.Add(g);
                    }
                }
                list.Children.Add(T("Controllo del " + last.when.ToString("d MMMM, HH:mm", CultureInfo.GetCultureInfo("it-IT")) + ".", "Muted"));
            }
            else list.Children.Add(T("File, librerie, impostazioni, permessi, spazio, architettura, requisiti, driver della scheda video, cache degli shader, errori dell'ultimo avvio e conflitti. Il controllo legge soltanto: ogni correzione te la propone prima.", "Muted"));
            return Card("Diagnostica di " + p.Name, null, list, Buttons(run));
        }

        void RunPortCheck(PortEntry p)
        {
            Toast("Controllo di " + p.Display + "…", "info");
            var env = new DiagEnv
            {
                GameExe = Game?.Exe, CacheBase = Cfg.CacheDir, EngineRunning = Run.Running || Runner.EngineAlreadyRunning(), Facts = Facts(),
                SystemDirs = new List<string> { Environment.SystemDirectory },
            };
            bool active = P.Ports.Active == p;
            Bg(() =>
            {
                var found = P.Ports.Diagnose(p, env);
                found.AddRange(WindowsChecks(p, active));
                return found;
            }, found =>
            {
                portChecks[p.Id] = (DateTime.Now, found);
                Log.W("port check " + p.Id + ": " + string.Join(" | ", found.Where(x => x.Level >= DiagLevel.Warn)));
                Show("ports");
            }, e => Error("Controllo non riuscito", e.Message));
        }

        List<DiagFinding> WindowsChecks(PortEntry p, bool active)
        {
            var f = new List<DiagFinding>();
            var gpu = Hw?.Main;
            if (gpu != null)
            {
                DateTime when;
                bool old = DateTime.TryParseExact(gpu.DriverDate ?? "", "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out when) && when < DateTime.Today.AddMonths(-12);
                f.Add(new DiagFinding
                {
                    Area = "Driver", Level = old ? DiagLevel.Warn : DiagLevel.Ok, Title = gpu.Name + (gpu.Driver != null ? " · driver " + gpu.Driver : ""),
                    Detail = old ? "Driver del " + gpu.DriverDate + ": più vecchio di un anno. Aggiornalo dal sito di " + gpu.Vendor + " o da Windows Update." : (gpu.DriverDate != null ? "Driver del " + gpu.DriverDate + "." : null),
                    Fix = old ? "driver" : null,
                });
            }
            if (!active) return f;
            // the engine's settings and the last start belong to the port in use
            if (p.Contract == Contract.Larp)
            {
                string bad = null; try { bad = Options.Validate(Options.Load()); } catch (Exception e) { bad = e.Message; }
                f.Add(new DiagFinding { Area = "Configurazione", Level = bad == null ? DiagLevel.Ok : DiagLevel.Error, Title = bad == null ? "Impostazioni del motore valide" : "Impostazioni del motore non valide", Detail = bad, Fix = bad == null ? null : "settings" });
            }
            if (File.Exists(P.PlayLog) && P.Ports.State.LastRun == p.Signature)
            {
                string log = null; try { using (var fs = new FileStream(P.PlayLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs)) log = r.ReadToEnd(); } catch { }
                var tips = log == null ? new List<string>() : Runner.Diagnose(log);
                if (tips.Count > 0) f.Add(new DiagFinding { Area = "Ultimo avvio", Level = DiagLevel.Warn, Title = "Problemi nell'ultima partita", Detail = string.Join("\n", tips), Fix = "log" });
                else if (log != null) f.Add(new DiagFinding { Area = "Ultimo avvio", Level = DiagLevel.Ok, Title = "Nessun errore nell'ultima partita", Detail = null });
            }
            return f;
        }

        Button FixButton(PortEntry p, DiagFinding d)
        {
            switch (d.Fix)
            {
                case "reinstall": return Btn("Reinstalla…", () => InstallFromFile(p.Id));
                case "restore": return Btn("Versioni", () => { portsSel = p.Id; Show("ports"); Toast("Scegli una versione conservata e premi Ripristina", "info"); });
                case "authorize":
                    return Btn("Autorizza…", () => Ask("Autorizzare " + p.Display + "?", "Il launcher potrà:\n" + string.Join("\n", RuntimePolicy.ConsentItems(p.Runtime)),
                        ("Autorizza", true, () => { P.Ports.GrantConsent(p); portChecks.Remove(p.Id); Show("ports"); }), ("Annulla", false, null)));
                case "folder": return Btn("Apri cartella", () => Open(P.Ports.RootOf(p)));
                case "space": return Btn("Shader e cache", () => Show("cache"));
                case "settings": return Btn("Impostazioni", () => Show("graphics"));
                case "log": return Btn("Diagnostica", () => Show("diag"));
                case "close": return Btn("Perché?", () => Info("Motore in esecuzione", "Il launcher non chiude programmi al posto tuo. Esci dal gioco; se il motore resta aperto, chiudilo da Gestione attività (Ctrl+Maiusc+Esc)."));
                case "vcredist": return Btn("Come installarle", () => Open("https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist"));
                case "driver": return Btn("Hardware", () => Show("perf"));
                default: return null;
            }
        }
    }
}

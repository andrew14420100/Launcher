// What a port's runtime description asks for, shown before anything happens: the operations it performs, the folders and the
// program it wants to use (allowed only by an explicit choice), what the PC lacks against its requirements, and where its saves go.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using GimzzyLauncher.Porting;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        [DllImport("kernel32.dll")] static extern bool IsProcessorFeaturePresent(int feature);

        // What the launcher could read about this PC; anything it could not read stays unknown and is never reported as missing.
        HardwareFacts Facts()
        {
            var f = new HardwareFacts();
            var hw = Hw;
            if (hw != null)
            {
                var m = Regex.Match(hw.Os ?? "", @"build (\d+)");
                if (m.Success) int.TryParse(m.Groups[1].Value, out f.WindowsBuild);
                f.RamGb = hw.Ram / (double)(1L << 30);
                f.VramGb = (hw.Main?.Vram ?? 0) / (double)(1L << 30);
                f.GpuVendors.AddRange(hw.Gpus.Select(g => g.Vendor).Where(v => !string.IsNullOrEmpty(v)).Distinct());
            }
            try
            {
                f.CpuFeatures = new List<string>();
                if (IsProcessorFeaturePresent(37)) f.CpuFeatures.Add("sse4.1");
                if (IsProcessorFeaturePresent(38)) f.CpuFeatures.Add("sse4.2");
                if (IsProcessorFeaturePresent(39)) f.CpuFeatures.Add("avx");
                if (IsProcessorFeaturePresent(40)) f.CpuFeatures.Add("avx2");
                if (IsProcessorFeaturePresent(41)) f.CpuFeatures.Add("avx512f");
            }
            catch { f.CpuFeatures = null; }
            return f;
        }

        // The graphics features the port declares, with what this PC's card can use of them.
        string GraphicsText(RuntimeGraphics g)
        {
            if (g == null) return null;
            var vendors = Hw?.Gpus.Select(x => x.Vendor).ToList() ?? new List<string>();
            var parts = new List<string>();
            foreach (var u in g.Upscalers ?? new List<string>())
            {
                var needsNvidia = u.Equals("dlss", StringComparison.OrdinalIgnoreCase);
                parts.Add(u.ToUpperInvariant() + (needsNvidia && vendors.Count > 0 && !vendors.Contains("NVIDIA") ? " (serve una scheda NVIDIA)" : ""));
            }
            if (g.FrameGeneration) parts.Add("generazione dei fotogrammi");
            if (g.RayReconstruction) parts.Add("ray reconstruction");
            if (g.Hdr) parts.Add("HDR");
            if (g.FpsCap) parts.Add("limite degli FPS");
            if (g.DisplayModes?.Count > 0) parts.Add("modalità " + string.Join(", ", g.DisplayModes));
            if (g.Controllers?.Count > 0) parts.Add("controller " + string.Join(", ", g.Controllers));
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }

        // The preview of a description inside the installation dialog; the box is the explicit permission, off by default.
        void AddRuntimePreview(StackPanel sp, RuntimeSpec spec, out CheckBox allow)
        {
            allow = null;
            if (spec == null) return;
            var h = T("Come si avvia: descritto dal pacchetto", "Body"); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 12, 0, 4); sp.Children.Add(h);
            sp.Children.Add(T("Il launcher esegue solo queste operazioni, nell'ordine indicato. Non esegue script: le operazioni possibili sono un elenco chiuso e ognuna resta nelle cartelle del port, del gioco e dei suoi dati.", "Muted"));
            var lines = RuntimePolicy.Preview(spec);
            sp.Children.Add(new ScrollViewer { MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0), Content = T(string.Join("\n", lines.Select(l => "· " + l)), "Muted") });

            var missing = Facts().Missing(spec.Requirements);
            if (spec.Requirements != null)
                sp.Children.Add(missing.Count == 0
                    ? Check(true, "Requisiti hardware", "Questo PC ha quello che il port dichiara di richiedere, per quanto il launcher riesce a leggere.")
                    : Check(false, "Requisiti non soddisfatti", "Il port dichiara di richiedere: " + string.Join("; ", missing) + ". Puoi installarlo, ma potrebbe non avviarsi o andare a scatti.", true));
            var gfx = GraphicsText(spec.Graphics);
            if (gfx != null) sp.Children.Add(Check(true, "Funzioni grafiche dichiarate", gfx + ". Sono dichiarate da chi distribuisce il port: il launcher non le ha provate."));

            var consent = RuntimePolicy.ConsentItems(spec);
            if (consent.Count > 0)
            {
                sp.Children.Add(Check(false, "Chiede la tua autorizzazione", string.Join("\n", consent), true));
                allow = new CheckBox
                {
                    Content = "Autorizzo queste operazioni per questa descrizione del port",
                    IsChecked = false, Margin = new Thickness(0, 8, 0, 0), Foreground = (System.Windows.Media.Brush)W.FindResource("TextBrush"),
                };
                sp.Children.Add(allow);
                sp.Children.Add(T("Senza autorizzazione il port si installa ma non si avvia: potrai darla, o toglierla, in Gestione port. Se un aggiornamento cambia la descrizione, il launcher la chiede di nuovo.", "Muted"));
            }
        }

        // Gestione port: what the selected port's description does, its permission, its checks and where its saves are.
        Border PortRuntimeCard(PortEntry p)
        {
            var reg = P.Ports;
            var rows = new List<UIElement>();
            if (p.Runtime != null)
            {
                rows.Add(Row("Descrizione dell'avvio", string.Join("\n", RuntimePolicy.Preview(p.Runtime)), new Border()));
                var consent = RuntimePolicy.ConsentItems(p.Runtime);
                if (consent.Count > 0)
                {
                    bool ok = reg.RunAllowed(p);
                    rows.Add(Row(ok ? "Autorizzato" : "Non autorizzato", string.Join("\n", consent) + (ok ? "" : "\nFinché non autorizzi, il port non si avvia."),
                        ok ? Btn("Revoca", () => { reg.RevokeConsent(p); Toast("Autorizzazione tolta a " + p.Display, "info"); Show("ports"); })
                           : Btn("Autorizza…", () => Ask("Autorizzare " + p.Display + "?", "Il launcher potrà:\n" + string.Join("\n", consent) + "\n\nVale solo per questa descrizione: se cambia, te lo richiede.",
                                 ("Autorizza", true, () => { reg.GrantConsent(p); Show("ports"); }), ("Annulla", false, null)), true)));
                }
                var missing = Facts().Missing(p.Runtime.Requirements);
                if (missing.Count > 0) rows.Add(Row("Requisiti non soddisfatti", string.Join("\n", missing), new Border()));
                var gfx = GraphicsText(p.Runtime.Graphics);
                if (gfx != null) rows.Add(Row("Funzioni grafiche dichiarate", gfx, new Border()));
                if (p.Runtime.Verify?.Count > 0)
                    rows.Add(Row("Verifiche del profilo", p.Runtime.Verify.Count + " controlli dichiarati dal port.", Btn("Verifica ora", () => VerifyPortRuntime(p))));
            }

            var dir = reg.DataDirFor(p);
            var compatible = reg.SaveCompatible(p).Select(o => o.Display).ToList();
            string where = reg.Isolated(p) ? "Separati: solo questo port li usa." : "In comune con gli altri port dello stesso formato.";
            string help = where + "\n" + dir + (p.SaveFormat != null ? "\nFormato dichiarato: " + p.SaveFormat + (compatible.Count > 0 ? " · compatibili: " + string.Join(", ", compatible) : "") : "\nFormato non dichiarato: la condivisione non è disponibile.");
            UIElement action;
            if (reg.Isolated(p))
                action = p.SaveFormat == null ? (UIElement)new Border() : Btn("Condividi", () => ChangeSavesMode(p, "shared"));
            else action = Btn("Separa", () => ChangeSavesMode(p, "isolated"));
            rows.Add(Row("Salvataggi", help, action));
            return Card("Avvio e salvataggi di " + p.Name, p.Runtime == null ? "Il port si avvia come indica il suo profilo." : "Dal profilo o dal manifest del port: nessuna operazione oltre a queste.", rows.ToArray());
        }

        void ChangeSavesMode(PortEntry p, string mode)
        {
            var text = mode == "shared"
                ? "I salvataggi di " + p.Display + " diventano quelli in comune per il formato «" + p.SaveFormat + "». Quelli già in " + P.Ports.IsolatedDataDir(p) + " restano dove sono: il launcher non li sposta e non li converte. Prima del cambio fa una copia di sicurezza."
                : "Da ora " + p.Display + " usa una cartella tutta sua. I salvataggi in comune restano dove sono, per gli altri port. Prima del cambio il launcher fa una copia di sicurezza.";
            Ask(mode == "shared" ? "Condividere i salvataggi?" : "Separare i salvataggi?", text, (mode == "shared" ? "Condividi" : "Separa", true, () =>
            {
                if (Run.Running) { Error("Gioco in esecuzione", "Chiudi il gioco prima di cambiare dove sono i salvataggi."); return; }
                BackupSavesBefore("cambio della cartella dei salvataggi di " + p.Display);
                var why = P.Ports.SetSavesMode(p, mode);
                if (why != null) Error("Salvataggi non cambiati", why);
                Show("ports");
            }), ("Annulla", false, null));
        }

        void VerifyPortRuntime(PortEntry p)
        {
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di verificare il port."); return; }
            Toast("Verifica di " + p.Display + "…", "info");
            Bg(() => P.Ports.VerifyRuntime(p, Game?.Exe, Cfg.CacheDir), res =>
            {
                var text = string.Join("\n", res.Select(r => (r.Ok ? "✓ " : "✗ ") + r.What + (string.IsNullOrEmpty(r.Detail) ? "" : ": " + r.Detail)));
                if (res.All(r => r.Ok)) Info("Verifiche superate", text);
                else Error("Verifiche non superate", text);
                Show("ports");
            }, e => Error("Verifica non riuscita", e.Message));
        }
    }
}

// Gestione port · Spazio: what the ports take on disk and the leftovers that can go, removed only after the user confirms.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using GimzzyLauncher.Porting;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        IEnumerable<string> BusyPaths() => portDl != null ? new[] { portDl.File } : Enumerable.Empty<string>();

        Border PortSpaceCard()
        {
            var reg = P.Ports;
            var sizes = new StackPanel(); sizes.Children.Add(Loading("Calcolo dello spazio…"));
            var leftovers = new StackPanel();
            Bg(() =>
            {
                var per = reg.State.Ports.Select(p => (p, bytes: reg.DiskBytes(p))).ToList();
                var res = pkgBusy ? new List<Residue>() : reg.Residues(BusyPaths());
                return (per, res);
            }, r =>
            {
                sizes.Children.Clear();
                foreach (var (p, bytes) in r.per.OrderByDescending(x => x.bytes))
                    sizes.Children.Add(Row(p.Display, "Motore e versioni conservate. I file uguali fra le versioni occupano spazio una volta sola.", T(Util.Size(bytes), "Body")));
                long total = r.res.Sum(x => x.Bytes);
                if (r.res.Count == 0) leftovers.Children.Add(T(pkgBusy ? "Un'installazione è in corso: i residui si controllano quando finisce." : "Nessun file temporaneo da eliminare.", "Muted"));
                else
                {
                    leftovers.Children.Add(Row(r.res.Count + (r.res.Count == 1 ? " file temporaneo" : " file temporanei") + " · " + Util.Size(total),
                        string.Join("\n", r.res.GroupBy(x => x.What).Select(g => g.Count() + " · " + g.Key)),
                        Btn("Elimina…", () => CleanLeftovers(r.res), true)));
                }
            }, e => { sizes.Children.Clear(); sizes.Children.Add(T("Spazio non calcolato: " + e.Message, "Muted")); });
            return Card("Spazio", "Gli aggiornamenti condividono i file che non cambiano con le versioni conservate. Salvataggi, impostazioni, contenuti del gioco e download in corso non sono mai tra i file da eliminare.", sizes, leftovers);
        }

        void CleanLeftovers(List<Residue> list)
        {
            var text = string.Join("\n", list.Take(12).Select(x => "· " + x.Path + " (" + Util.Size(x.Bytes) + ")")) + (list.Count > 12 ? "\n…" : "");
            Ask("Eliminare i file temporanei?", "Restano da installazioni, ripristini, rimozioni e download interrotti:\n\n" + text,
                ("Elimina", true, () =>
                {
                    if (pkgBusy) { Error("Installazione in corso", "Attendi che finisca, poi riprova."); return; }
                    Bg(() => P.Ports.CleanResidues(list, BusyPaths()), freed => { Toast("Liberati " + Util.Size(freed), "ok"); Show("ports"); }, e => Error("Pulizia non completata", e.Message));
                }), ("Annulla", false, null));
        }
    }
}

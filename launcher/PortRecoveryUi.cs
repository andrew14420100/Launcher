// Gestione port: a first install that a crash cut short. The launcher says what the folder is and offers to install the
// port again from the same ZIP or to take the half-written folder away; it never does either on its own.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using GimzzyLauncher.Porting;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        List<PendingInstall> interrupted = new List<PendingInstall>();

        // At start, after the journals: removals cut short are finished, interrupted first installs are listed.
        void FindInterruptedFirstInstalls()
        {
            Bg(() =>
            {
                var done = P.Ports.FinishRemovals();
                return (done, list: P.Ports.Interrupted());
            }, r =>
            {
                foreach (var d in r.done) Note("ok", "Rimozione completata", "La rimozione di " + d + " era stata interrotta: è stata completata. I suoi salvataggi sono conservati come in ogni rimozione.", "ports");
                interrupted = r.list;
                foreach (var p in interrupted.Where(x => !x.Orphan))
                    Note("warn", "Installazione di " + p.Name + " interrotta", "L'installazione non è arrivata alla fine: il port non è stato aggiunto. In Gestione port puoi installarlo di nuovo o annullarla.", "ports");
                if (interrupted.Count > 0 && current == "ports") Show("ports");
            }, e => Log.W("interrupted installs: " + e.Message));
        }

        Border InterruptedInstallsCard()
        {
            if (interrupted.Count == 0) return null;
            var rows = new List<System.Windows.UIElement>();
            foreach (var p in interrupted)
            {
                var pi = p;
                string help;
                if (pi.Orphan) help = "La cartella ports\\" + Path.GetFileName(pi.Rel) + " non contiene un motore e non appartiene a nessun port: probabilmente è rimasta da un'installazione interrotta di una versione precedente del launcher.";
                else help = "Iniziata " + When(pi.Started) + (pi.Release != null ? " dalla release " + (pi.Tag ?? "") + " di " + pi.Release : " da " + Path.GetFileName(pi.Zip ?? "")) + ". " +
                    (pi.CanResume ? "Lo ZIP è ancora disponibile: puoi installarlo di nuovo, con la stessa anteprima e gli stessi controlli." : "Lo ZIP non è più disponibile: annulla l'installazione e importa il port di nuovo.");
                var acts = Buttons(
                    pi.CanResume ? Btn("Installa di nuovo", () => ResumeInstall(pi), true) : null,
                    Btn(pi.Orphan ? "Rimuovi la cartella" : "Annulla l'installazione", () => DiscardInstall(pi)),
                    pi.Orphan ? Btn("Apri la cartella", () => OpenExplorer(Path.Combine(P.Root, pi.Rel))) : null);
                rows.Add(Row(pi.Name, help, acts));
            }
            return Wide(Card(interrupted.Any(x => !x.Orphan) ? "Installazione interrotta" : "Cartella da controllare",
                "Il port incompleto non è stato aggiunto né avviato. Gli altri port, i salvataggi e le impostazioni non sono stati toccati.", rows.ToArray()));
        }

        static string When(string iso)
            => DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? "il " + d.ToString("dd/MM/yyyy 'alle' HH:mm") : "in un avvio precedente";

        void ResumeInstall(PendingInstall p)
        {
            if (pkgBusy || luBusy) { Toast("Attendi la fine dell'operazione in corso", "info"); return; }
            if (Run.Running || Runner.EngineAlreadyRunning()) { Error("Gioco in esecuzione", "Chiudi il gioco prima di installare un port."); return; }
            // the half-written folder goes first: the install starts again from a clean place, from the same file
            Bg(() => { P.Ports.Discard(p); return true; }, _ =>
            {
                interrupted.Remove(p);
                if (p.Tag != null) releaseOf[p.Zip] = p.Tag;
                Preview(p.Zip, null, p.Engine, release: p.Release);
            }, e => Error("Installazione non ripresa", e.Message));
        }

        void DiscardInstall(PendingInstall p)
        {
            AskStyled(p.Orphan ? "Rimuovere la cartella?" : "Annullare l'installazione di " + p.Name + "?",
                "Viene eliminata la cartella " + p.Rel + (p.Orphan ? ", che non appartiene a nessun port." : " con i file copiati fin qui.") + " Gli altri port, i salvataggi e le impostazioni restano come sono." +
                (p.Zip != null && File.Exists(p.Zip) ? " Lo ZIP non viene toccato." : ""),
                (p.Orphan ? "Rimuovi" : "Annulla l'installazione", "DangerButton", () =>
                    Bg(() => { P.Ports.Discard(p); return true; }, _ => { interrupted.Remove(p); Toast("Cartella rimossa", "info"); Show("ports"); }, e => Error("Cartella non rimossa", e.Message))),
                ("Indietro", "GhostButton", null));
        }

        void OpenExplorer(string dir)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); } catch (Exception e) { Error("Cartella non aperta", e.Message); }
        }
    }
}

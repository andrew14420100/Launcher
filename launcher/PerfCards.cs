using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace GimzzyLauncher
{
    // Benchmark, Game Booster and Performance Engine, the three lower sections of Prestazioni e hardware.
    public partial class Shell
    {
        // ---------- Benchmark: 90 seconds of play, measured with the frame rates the engine reports ----------
        enum BenchStep { Off, Waiting, Measuring }
        BenchStep bench = BenchStep.Off;
        readonly List<double> benchFps = new List<double>();
        DateTime benchFrom; Action<double> benchListener;
        BenchResult benchLast;

        void StartBench()
        {
            if (bench != BenchStep.Off) return;
            if (!Run.Running && Cfg["after_launch", "minimize"] == "close") { Toast("Il benchmark ha bisogno del launcher aperto: in Avvio e audio scegli di ridurlo a icona o di lasciarlo aperto", "warn"); return; }
            if (!Run.Running) { Launch(); if (!Run.Running) return; }   // Launch said why when it did not start
            benchFps.Clear(); bench = BenchStep.Waiting;
            benchListener = f => W.Dispatcher.BeginInvoke(new Action(() => BenchSample(f)));
            Run.FpsReported += benchListener;
            Log.W("benchmark: armed");
            RefreshRun();
        }
        void BenchSample(double fps)
        {
            if (bench == BenchStep.Off) return;
            // the measure starts once every queued shader is made: compiling frames would only measure the compiler
            if (bench == BenchStep.Waiting) { if (Run.State != RunState.Running) return; bench = BenchStep.Measuring; benchFrom = DateTime.Now; RefreshRun(); return; }
            benchFps.Add(fps);
            if ((DateTime.Now - benchFrom).TotalSeconds >= Bench.Seconds) FinishBench();
        }
        void StopBench(string why)
        {
            if (benchListener != null) Run.FpsReported -= benchListener;
            benchListener = null; bench = BenchStep.Off;
            if (why != null) { Log.W("benchmark: " + why); Toast(why, "info"); }
            RefreshRun();
        }
        void FinishBench()
        {
            var samples = benchFps.ToList(); int secs = (int)Math.Round((DateTime.Now - benchFrom).TotalSeconds);
            StopBench(null);
            if (samples.Count < 5) { Toast("Benchmark non valido: il motore ha scritto troppo poche letture degli FPS", "warn"); return; }
            var r = BenchResult.Of(samples, secs);
            r.Limit = Options.Get("frame_rate"); r.Engine = (P.Port?.Name ?? "GIMZZY") + " " + Updater.Installed().version;
            var profile = CurrentProfileName();
            r.Settings = (Resolution == "default" ? "risoluzione del gioco" : Resolution) + " · limite " + r.Limit + (profile != null ? " · profilo " + profile : "");
            try { Bench.Add(r); } catch (Exception e) { Log.W("benchmark save: " + e.Message); }
            benchLast = r;
            Log.W("benchmark: " + r.Line());
            Note("ok", "Benchmark completato", BenchText(r), "perf");
            Toast("Benchmark completato · media " + Math.Round(r.Avg) + " FPS");
        }
        static string BenchText(BenchResult r) { return "Media " + Math.Round(r.Avg) + " FPS · 5% più bassi " + Math.Round(r.Low) + " FPS · minimo " + Math.Round(r.Min) + " FPS"; }

        Border BenchCard()
        {
            var status = new TextBlock { FontSize = 12.5, Foreground = Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var go = Btn("Avvia benchmark", StartBench, true);
            var stop = Btn("Annulla", () => StopBench("Benchmark annullato: nessun risultato salvato"), false);
            var ctl = new StackPanel { Orientation = Orientation.Horizontal }; ctl.Children.Add(status); ctl.Children.Add(go); ctl.Children.Add(stop);
            var history = new StackPanel();
            Action fillHistory = () =>
            {
                history.Children.Clear();
                var h = Bench.History(); h.Reverse();
                foreach (var r in h.Take(5))
                    history.Children.Add(Row(r.At.ToString("d MMMM, HH:mm", new CultureInfo("it-IT")), r.Settings + " · " + r.Engine, new TextBlock { Text = BenchText(r), FontSize = 13, Foreground = Ink }));
                if (h.Count == 0) history.Children.Add(Row("Nessun benchmark ancora", "Il risultato di ogni prova resta qui, con le impostazioni usate.", new Border()));
            };
            fillHistory();
            BenchResult shownLast = benchLast;
            RegisterRunView(ctl, () =>
            {
                go.Visibility = bench == BenchStep.Off ? Visibility.Visible : Visibility.Collapsed;
                stop.Visibility = bench == BenchStep.Off ? Visibility.Collapsed : Visibility.Visible;
                go.IsEnabled = !Run.Stopping;
                status.Text = bench == BenchStep.Waiting ? (Run.State == RunState.Compiling ? "In attesa della fine della compilazione shader…" : "In attesa del gioco…")
                    : bench == BenchStep.Measuring ? "Misura in corso · " + Math.Max(0, Bench.Seconds - (int)(DateTime.Now - benchFrom).TotalSeconds) + " s · " + benchFps.Count + " letture"
                    : Run.Running ? "Misura i prossimi 90 secondi di gioco" : "";
                // the game closed before the end: nothing half-measured is kept
                if (bench != BenchStep.Off && !Run.Running) StopBench("Il gioco si è chiuso prima della fine del benchmark: nessun risultato salvato");
                if (!ReferenceEquals(shownLast, benchLast)) { shownLast = benchLast; fillHistory(); }
            });
            return Card("Benchmark", "Misure ripetibili delle impostazioni attuali",
                Row("Prova le impostazioni attuali", "Gioca per " + Bench.Seconds + " secondi: il launcher registra gli FPS che il motore scrive nel suo log, a shader pronti. Per confrontare due prove, ripeti lo stesso tratto di gioco.", ctl),
                history);
        }

        // ---------- Game Booster: temporary, undone when the game closes ----------
        Border BoosterCard()
        {
            var plan = Booster.TargetName();
            var power = Toggle(Cfg.Flag("boost_power", true), v => Cfg.SetFlag("boost_power", v));
            power.IsEnabled = plan != null;
            var prio = Toggle(Cfg.Flag("boost_prio", false), v => Cfg.SetFlag("boost_prio", v));
            return Card("Game Booster", "Cambi temporanei, annullati quando chiudi il gioco.",
                Row("Piano energetico «" + (plan ?? "Prestazioni elevate") + "»", plan != null
                    ? "Il piano precedente torna attivo all'uscita. Non si applica se il launcher si chiude all'avvio del gioco."
                    : "Questo PC offre solo il piano bilanciato (comune sui portatili con standby moderno): non c'è un piano da attivare.", power),
                Row("Priorità alta al gioco", "Sopra il normale, solo per la durata della sessione.", prio),
                Row("Effetti del launcher", "Sospesi da soli mentre giochi: niente parallasse, sfondo attenuato, nessuna animazione; ridotto a icona il launcher non disegna nulla.",
                    new TextBlock { Text = "Automatico", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ok }));
        }

        // ---------- Performance Engine: one change at a time, from what the benchmark measured ----------
        Border EngineCard()
        {
            var on = Toggle(Cfg.Flag("perf_engine", true), v => { Cfg.SetFlag("perf_engine", v); });
            var advice = new StackPanel();
            var last = Bench.History().LastOrDefault();
            if (Cfg.Flag("perf_engine", true) && last != null)
            {
                var (text, cap) = Advise(last);
                advice.Children.Add(Row("Dopo il benchmark del " + last.At.ToString("d MMMM, HH:mm", new CultureInfo("it-IT")), text,
                    cap != null ? (UIElement)Btn("Imposta " + cap + " FPS", () => { Options.Set("frame_rate", cap); Toast("Limite FPS: " + cap); Show("perf"); }, true) : new Border()));
            }
            return Card("Performance Engine", "Proposte basate sulle misure, una modifica alla volta",
                Row("Suggerimenti dopo il benchmark", "Confronta il risultato con il limite FPS impostato e propone una modifica alla volta, solo quando la misura la giustifica.", on),
                advice);
        }
        // a cap the game held through the whole test is left alone; one it missed is lowered to a value it sustained
        static (string text, string cap) Advise(BenchResult r)
        {
            if (!double.TryParse(r.Limit, NumberStyles.Float, CultureInfo.InvariantCulture, out var limit))
                return ("Il limite FPS è lasciato al gioco: nessuna proposta da confrontare.", null);
            var current = Options.Get("frame_rate");
            if (current != r.Limit) return ("Il limite è cambiato dopo questa prova (" + r.Limit + " → " + current + "): ripeti il benchmark per una nuova proposta.", null);
            if (r.Avg >= limit * .95) return ("Il gioco ha tenuto il limite di " + r.Limit + " FPS (media " + Math.Round(r.Avg) + "): nessuna modifica da proporre.", null);
            var steps = Options.SupportsExtendedFrameRates(Updater.Installed().version) ? new[] { 30, 40, 45, 50, 60, 72, 90, 120, 144 } : new[] { 30, 40, 60 };
            var fit = steps.Where(s => s < limit && s <= r.Avg * .97).DefaultIfEmpty(0).Max();
            if (fit == 0) return ("Media " + Math.Round(r.Avg) + " FPS, sotto ogni limite disponibile: conviene ridurre la qualità grafica.", null);
            return ("Media " + Math.Round(r.Avg) + " FPS contro un limite di " + r.Limit + ": un limite a " + fit + " FPS che il gioco ha tenuto rende il ritmo dei fotogrammi più regolare.", fit.ToString(CultureInfo.InvariantCulture));
        }
    }
}

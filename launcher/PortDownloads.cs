// A port downloaded from a GitHub release: resumable, with pause, cancel, the speed limit of Opzioni di download and the
// pause while playing. When it is complete its SHA-256 is compared with the one GitHub published, then it goes through the
// same preview and transactional install as a ZIP chosen by hand.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.Porting;
using GimzzyLauncher.SelfUpdate;

namespace GimzzyLauncher
{
    public partial class Shell
    {
        sealed class PortDownload
        {
            public string Repo, Tag, Asset, File, ForPort, Published, Phase = "In attesa";
            public long Size; public DownloadProgress Progress; public double HashPct = -1;
            public volatile bool Paused;
            public readonly CancellationTokenSource Cts = new CancellationTokenSource();
            public string Title => Asset + " · " + Tag;
        }

        sealed class Sink<T> : IProgress<T> { readonly Action<T> a; public Sink(Action<T> a) { this.a = a; } public void Report(T v) => a(v); }

        PortDownload portDl;
        DownloadHistory history;
        int historyRev;
        DownloadHistory History => history ?? (history = new DownloadHistory(P.Root));

        void RecordDownload(string name, string file, string outcome, string note, string source = null, long size = 0, string sha = null)
        {
            var r = new DownloadRecord { When = DateTime.Now, Name = name, File = file, Outcome = outcome, Note = note, Source = source, Size = size, Sha256 = sha };
            Task.Run(() =>
            {
                try { History.Add(r); Interlocked.Increment(ref historyRev); }
                catch (Exception e) { Log.W("download history not written: " + e.Message); }
            });
        }

        // ready: what to do with the verified file instead of the preview (the one-click update of a port); failed: told
        // when the download does not end with a file, so a queue of updates can go on
        void DownloadRelease(string repo, GhRelease rel, GhAsset asset, string forPort, Action<string, string> ready = null, Action<string> failed = null)
        {
            if (portDl != null) { Toast("Un download è già in corso: attendi che finisca o annullalo", "info"); if (ready == null) Show("download"); failed?.Invoke("download già in corso"); return; }
            string path;
            try { path = PortSources.DownloadPath(P.Root, repo, asset.Name); }
            catch (ArgumentException e) { if (failed != null) { Note("err", "Download non avviato", e.Message, "ports"); failed(e.Message); } else Error("Download non avviato", e.Message); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            long have = File.Exists(path + ".part") ? new FileInfo(path + ".part").Length : 0;
            long free = PackageInstaller.FreeBytes(path);
            // the download, then the install that unpacks it next to it
            long need = Math.Max(0, asset.Size - have) + asset.Size * 2;
            if (free >= 0 && free < need)
            {
                var msg = "Per scaricare e installare " + asset.Name + " servono circa " + Util.Size(need) + " liberi; ce ne sono " + Util.Size(free) + ". Non è stato scaricato nulla.";
                if (failed != null) { Note("err", "Spazio insufficiente", msg, "ports"); failed("spazio insufficiente"); } else Error("Spazio insufficiente", msg);
                return;
            }
            var dl = new PortDownload { Repo = repo, Tag = rel.Tag, Asset = asset.Name, File = path, ForPort = forPort, Size = asset.Size, Published = asset.Sha256 };
            portDl = dl;
            Log.W("port download: " + repo + " " + rel.Tag + " " + asset.Name + " (" + asset.Size + " bytes" + (have > 0 ? ", resuming at " + have : "") + ")");
            if (ready == null) Show("download");
            Task.Run(async () =>
            {
                dl.Phase = have > 0 ? "Ripresa del download" : "Download";
                using (var http = new Http(PortSources.Hosts()) { MaxBytesPerSecond = () => Interlocked.Read(ref dlLimit), Paused = () => dl.Paused || (dlPauseInGame && Run.Running) })
                    await http.Download(asset.Url, path, asset.Size, new Sink<DownloadProgress>(p => dl.Progress = p), dl.Cts.Token).ConfigureAwait(false);
                dl.Phase = "Verifica dell'integrità";
                var sha = Sha256Text.OfFile(path + ".part", (d, t) => dl.HashPct = t > 0 ? d * 100.0 / t : -1);
                if (dl.Published != null && !Sha256Text.Same(sha, dl.Published))
                {
                    File.Delete(path + ".part");
                    throw new UpdateException(UpdateProblem.Integrity, "Il file scaricato non ha lo SHA-256 pubblicato da GitHub per " + asset.Name + ": è stato scartato e non è stato installato nulla.");
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(path + ".part", path);
                return sha;
            }, dl.Cts.Token).ContinueWith(t => W.Dispatcher.BeginInvoke(new Action(() =>
            {
                portDl = null;
                string from = "GitHub " + repo + " " + rel.Tag;
                if (t.IsCanceled || t.Exception?.GetBaseException() is OperationCanceledException)
                {
                    try { File.Delete(path + ".part"); } catch { }
                    RecordDownload(asset.Name, asset.Name, "annullato", null, from, asset.Size);
                    Toast("Download annullato", "info");
                    failed?.Invoke("annullato");
                    return;
                }
                if (t.IsFaulted)
                {
                    var e = t.Exception.GetBaseException();
                    Log.W("port download failed: " + e.Message);
                    bool kept = File.Exists(path + ".part");
                    RecordDownload(asset.Name, asset.Name, "non riuscito", e.Message, from, asset.Size);
                    if (failed != null) { Note("err", "Download non riuscito: " + asset.Name, e.Message + (kept ? " La parte già scaricata resta: riprovando riprende da lì." : ""), "ports"); failed(e.Message); }
                    else Error("Download non riuscito", e.Message + (kept ? "\n\nLa parte già scaricata resta: riavviando il download riprende da lì." : ""));
                    return;
                }
                var sha = t.Result;
                releaseOf[path] = rel.Tag;
                RecordDownload(asset.Name, asset.Name, "scaricato", dl.Published != null ? "SHA-256 uguale a quello pubblicato da GitHub" : "GitHub non pubblica lo SHA-256 di questo file: controllalo nell'anteprima", from, asset.Size, sha);
                if (Run.Running || Runner.EngineAlreadyRunning())
                {
                    if (failed != null) { Note("info", "Aggiornamento scaricato", asset.Name + " è pronto: si installa da Gestione port quando chiudi il gioco.", "ports"); failed("gioco in esecuzione"); }
                    else Info("Download completato", asset.Name + " è scaricato. Chiudi il gioco, poi installalo da Gestione port › Importa: il file è in " + path + ".");
                    return;
                }
                if (ready != null) { ready(path, sha); return; }
                Preview(path, dl.ForPort, null, dl.Published, from, repo, sha);
            })));
        }

        // the release each downloaded file came from, so the port installed from it remembers its tag
        readonly Dictionary<string, string> releaseOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void PauseDownload(bool pause)
        {
            var dl = portDl; if (dl == null) return;
            dl.Paused = pause;
            Log.W("port download " + (pause ? "paused" : "resumed"));
        }

        void CancelDownload()
        {
            var dl = portDl; if (dl == null) return;
            Ask("Annullare il download?", dl.Asset + ": la parte già scaricata viene eliminata.",
                ("Annulla il download", true, () => { dl.Paused = false; dl.Cts.Cancel(); }), ("Continua", false, null));
        }

        // a ZIP the launcher downloaded is no longer needed once installed: its version is kept among the port's versions
        void DropDownloaded(string file)
        {
            try
            {
                var dir = Path.GetFullPath(Path.Combine(P.Root, "UserData", "downloads")) + Path.DirectorySeparatorChar;
                if (Path.GetFullPath(file).StartsWith(dir, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
            }
            catch (Exception e) { Log.W("downloaded zip not removed: " + e.Message); }
        }

        static string Eta(DownloadProgress p)
        {
            if (p == null || p.BytesPerSecond < 1 || p.Total <= 0) return null;
            var s = TimeSpan.FromSeconds((p.Total - p.Done) / p.BytesPerSecond);
            if (s.TotalHours >= 1) return (int)s.TotalHours + " h " + s.Minutes + " min";
            if (s.TotalMinutes >= 1) return (int)s.TotalMinutes + " min " + s.Seconds + " s";
            return Math.Max(1, s.Seconds) + " s";
        }
    }
}

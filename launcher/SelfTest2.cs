// GIMZZY Launcher (unofficial) - self-tests of personalization, saves and the fix system (run on a copy of the package).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GimzzyFix;

namespace GimzzyLauncher
{
    public static partial class SelfTest
    {
        // A test picture of our own: a wide orange bar with a pink dot on transparency (never a third-party image).
        static string MakePicture(string file, int w, int h, bool jpg)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                if (jpg) dc.DrawRectangle(new LinearGradientBrush(Colors.Purple, Colors.Orange, 0), null, new Rect(0, 0, w, h));
                else { dc.DrawRoundedRectangle(Brushes.Orange, null, new Rect(0, 0, w, h), h * 0.2, h * 0.2); dc.DrawEllipse(Brushes.DeepPink, null, new Point(w / 2.0, h / 2.0), h * 0.3, h * 0.3); }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(dv);
            BitmapEncoder enc = jpg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 90 } : new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var f = File.Create(file)) enc.Save(f);
            return file;
        }
        static byte[] Pixels(BitmapSource b) { var c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); var px = new byte[c.PixelWidth * c.PixelHeight * 4]; c.CopyPixels(px, c.PixelWidth * 4, 0); return px; }

        public static string CustomDump()
        {
            var sb = new StringBuilder();
            foreach (var k in Custom.Texts.Keys.Concat(new[] { "color_primary", "color_secondary" })) sb.AppendLine(k + "=" + Custom.Get(k));
            foreach (var s in Custom.Slots) sb.AppendLine("img_" + s.Key + "=" + (Custom.ImagePath(s.Key) != null ? Path.GetFileName(Custom.ImagePath(s.Key)) : ""));
            var env = new Dictionary<string, string>(); Custom.GameEnv(env);
            foreach (var kv in env) sb.AppendLine("env " + kv.Key + "=" + kv.Value);
            return sb.ToString();
        }

        static void CustomTests(string testRoot)
        {
            Custom.ResetAll();
            // names and titles, with characters an ini would otherwise eat
            Custom.Set("game_title", "Vice Sunset; #1 | test");
            Custom.Set("launcher_name", "Mio Launcher");
            Custom.Set("sidebar_name", "SUNSET");
            Custom.Set("launcher_title", "Mio Launcher - prova");
            Custom.Set("game_name", "Il mio gioco");
            Ok(Custom.Get("game_title") == "Vice Sunset; #1 | test", "titolo con ; e # salvato e riletto", Custom.Get("game_title"));
            bool refused = false; try { Custom.Set("sidebar_name", new string('x', 200)); } catch (ArgumentException) { refused = true; }
            Ok(refused, "testo troppo lungo rifiutato");
            refused = false; try { Custom.Set("color_primary", "rosso"); } catch (ArgumentException) { refused = true; }
            Ok(refused, "colore non valido rifiutato");
            Custom.Set("color_primary", "00d1c1"); Custom.Set("color_secondary", "#3d2bff");
            var x = Custom.ApplyColors("<a C=\"#FF3D8B\" D=\"#22FF3D8B\" E=\"#7B2FF7\"/>");
            Ok(x == "<a C=\"#00D1C1\" D=\"#2200D1C1\" E=\"#3D2BFF\"/>", "colori applicati all'interfaccia (anche con trasparenza)", x);

            // pictures: icon from a wide PNG (proportions kept), big JPG reduced to 4K, logo as PNG
            var png = MakePicture(Path.Combine(testRoot, "icona larga.png"), 300, 120, false);
            foreach (var slot in new[] { "game_icon_small", "game_icon_big", "game_icon_taskbar", "launcher_icon_taskbar", "launcher_icon_alttab", "launcher_icon_exe" }) Custom.Import(slot, png);
            var ico = File.ReadAllBytes(Custom.ImagePath("game_icon_small"));
            var frames = Custom.ReadIco(ico);
            Ok(frames.Select(f => f.size).SequenceEqual(Custom.IconSizes), "PNG convertito in ICO multi-risoluzione", string.Join(",", frames.Select(f => f.size)));
            var dec = new IconBitmapDecoder(new MemoryStream(ico), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Ok(dec.Frames.Count == 10, "ICO leggibile da Windows (tutti i formati)", dec.Frames.Count + " immagini");
            var big = dec.Frames.First(f => f.PixelWidth == 256); var px = Pixels(big);
            Func<int, int, byte> alpha = (cx, cy) => px[(cy * 256 + cx) * 4 + 3];
            // 300x120 into 256x256: content 256x102 centred, rows 0-76 and 179-255 transparent.
            Ok(alpha(128, 10) == 0 && alpha(128, 245) == 0 && alpha(128, 128) > 200 && alpha(5, 128) > 0, "proporzioni mantenute senza deformazione (bordi trasparenti)", "alfa alto/centro/basso " + alpha(128, 10) + "/" + alpha(128, 128) + "/" + alpha(128, 245));
            var small = dec.Frames.First(f => f.PixelWidth == 16);
            Ok(small.PixelHeight == 16 && Pixels(small).Where((b, i) => i % 4 == 3).Any(a => a > 0), "formato 16 px presente e non vuoto");

            var jpg = MakePicture(Path.Combine(testRoot, "sfondo.jpg"), 5000, 2000, true);
            Custom.Import("home_bg", jpg);
            var bg = Custom.Load(Custom.ImagePath("home_bg"));
            Ok(bg != null && bg.PixelWidth == 3840 && bg.PixelHeight == 1536, "immagine oltre 4K ridotta a 3840 px mantenendo le proporzioni", bg == null ? "non letta" : bg.PixelWidth + "x" + bg.PixelHeight);
            Custom.Import("logo", png); Custom.Import("splash_bg", png); Custom.Import("cover", jpg);
            Ok(Custom.ImagePath("logo").EndsWith(".png") && Custom.ImagePath("splash_bg").EndsWith(".jpg"), "logo in PNG (trasparenza), sfondo in JPG");
            var bad = Path.Combine(testRoot, "falsa.png"); File.WriteAllText(bad, "non è un'immagine");
            string msg = null; try { Custom.Import("logo", bad); } catch (InvalidDataException e) { msg = e.Message; }
            Ok(msg != null && Custom.ImagePath("logo") != null, "file non valido rifiutato senza perdere l'immagine attuale", msg);
            // WEBP: read through the Windows codec when present, otherwise a clear message.
            var webp = Path.Combine(testRoot, "prova.webp");
            File.WriteAllBytes(webp, Convert.FromBase64String("UklGRiQAAABXRUJQVlA4IBgAAAAwAQCdASoBAAEAAwA0JaQAA3AA/vuUAAA="));
            string webpResult; try { var w = Custom.Decode(webp); webpResult = "letto " + w.PixelWidth + "x" + w.PixelHeight; } catch (InvalidDataException e) { webpResult = e.Message; }
            // the sample is 1x1: decoded fine, then refused as too small for any use
            Ok(webpResult.StartsWith("letto") || webpResult.Contains("troppo piccola") || webpResult.Contains("WebP"), "WEBP letto o spiegato", webpResult);

            // the Immagini folder: imported at start, once per change, a bad file reported without stopping
            var userFiles = Directory.Exists(Custom.DropDir) ? Directory.GetFiles(Custom.DropDir).Where(f => !Path.GetFileName(f).Equals("LEGGIMI.txt", StringComparison.OrdinalIgnoreCase)).ToList() : new List<string>();
            if (userFiles.Count > 0) sb.AppendLine("INFO  cartella Immagini non provata: contiene già file dell'utente");
            else
            {
                Custom.ResetImage("logo"); Custom.ResetImage("home_bg"); var prevName = Custom.Get("game_name");
                Directory.CreateDirectory(Custom.DropDir);
                var dLogo = Path.Combine(Custom.DropDir, "Logo.png"); var dBg = Path.Combine(Custom.DropDir, "sfondo.jpg"); var dBad = Path.Combine(Custom.DropDir, "avvio.png"); var dTxt = Path.Combine(Custom.DropDir, Custom.DropTexts);
                File.Copy(png, dLogo); File.Copy(jpg, dBg); File.WriteAllText(dBad, "non è un'immagine"); File.WriteAllText(dTxt, "game_name = Nome dalla cartella\r\n");
                try
                {
                    var r1 = Custom.ImportDropFolder();
                    Ok(Custom.ImagePath("logo") != null && Custom.ImagePath("home_bg") != null && r1.applied.Contains("logo") && r1.applied.Contains("sfondo") && Custom.Get("game_name") == "Nome dalla cartella",
                        "cartella Immagini: logo, sfondo e testi importati all'avvio", string.Join(",", r1.applied));
                    Ok(r1.problems.Count == 1 && r1.problems[0].StartsWith("avvio.png"), "cartella Immagini: file non valido segnalato senza fermare il resto", string.Join(" | ", r1.problems));
                    Ok(File.Exists(Path.Combine(Custom.DropDir, "LEGGIMI.txt")), "cartella Immagini: istruzioni presenti");
                    var r2 = Custom.ImportDropFolder();
                    Ok(r2.applied.Count == 0, "cartella Immagini: nessuna nuova importazione se i file non cambiano", string.Join(",", r2.applied));
                }
                finally { foreach (var f in new[] { dLogo, dBg, dBad, dTxt }) File.Delete(f); if (prevName.Length > 0) Custom.Set("game_name", prevName); else Custom.Reset("game_name"); }
            }

            // the game: title and icons only through the environment
            var env = Runner.BuildEnv(new Config(), Options.Load(), null);
            Ok(env.ContainsKey("LARP_WINDOW_TITLE") && env["LARP_WINDOW_TITLE"] == "Vice Sunset; #1 | test" && File.Exists(env["LARP_ICON_SMALL"]) && File.Exists(env["LARP_ICON_BIG"]) && File.Exists(env["LARP_ICON_TASKBAR"]) && env["LARP_APP_ID"].StartsWith("GIMZZY.Game."),
                "titolo e icone passati al motore senza ricompilare", string.Join(" ", env.Where(k => k.Key.StartsWith("LARP_WINDOW") || k.Key.StartsWith("LARP_ICON") || k.Key == "LARP_APP_ID").Select(k => k.Key)));

            // the launcher's exe icon: first on a copy, then the running launcher itself (rename and swap)
            var copy = Path.Combine(testRoot, "copia launcher.exe"); File.Copy(Custom.LauncherExe, copy, true);
            Custom.WriteExeIcon(copy, File.ReadAllBytes(Custom.ImagePath("launcher_icon_exe")));
            var groups = Custom.IconGroups(copy);
            Ok(groups.Count == 1 && groups[0].icons.Count == 10, "icona dell'eseguibile riscritta (copia)", groups.Count + " gruppi, " + (groups.Count > 0 ? groups[0].icons.Count : 0) + " immagini");
            using (var ic = System.Drawing.Icon.ExtractAssociatedIcon(copy)) using (var bm = ic.ToBitmap())
            {
                var c = bm.GetPixel(bm.Width / 2, bm.Height / 2);
                Ok(c.R > 200 && c.G < 120 && c.B > 80, "Windows mostra la nuova icona dell'eseguibile", "pixel centrale " + c.R + "," + c.G + "," + c.B);
            }
            var p = Process.Start(new ProcessStartInfo(copy, "--custom-dump \"" + Path.Combine(testRoot, "dump-copia.txt") + "\"") { UseShellExecute = false, WorkingDirectory = P.Root });
            Ok(p.WaitForExit(60000) && p.ExitCode == 0, "eseguibile con la nuova icona funzionante");
            var before = Util.Sha256(Custom.LauncherExe);
            Custom.ApplyExeIcon();
            var after = Util.Sha256(Custom.LauncherExe);
            // read the new file through a copy: loading the running exe's own path returns the image already in memory
            var check = Path.Combine(testRoot, "launcher aggiornato.exe"); File.Copy(Custom.LauncherExe, check, true);
            var ng = Custom.IconGroups(check);
            Ok(before != after && ng.Count == 1 && ng[0].icons.Count == 10, "icona del launcher in uso cambiata senza ricompilare", "sha " + before.Substring(0, 8) + " -> " + after.Substring(0, 8) + ", " + ng.Count + " gruppi");
        }

        // A fresh launcher process reads everything back: the change survives closing and starting again.
        static void RestartTests(string testRoot)
        {
            var dump = Path.Combine(testRoot, "dump.txt");
            var p = Process.Start(new ProcessStartInfo(Custom.LauncherExe, "--custom-dump \"" + dump + "\"") { UseShellExecute = false, WorkingDirectory = P.Root });
            Ok(p.WaitForExit(60000) && p.ExitCode == 0 && File.Exists(dump), "nuovo processo del launcher avviato");
            var text = File.Exists(dump) ? File.ReadAllText(dump) : "";
            Ok(text == CustomDump(), "personalizzazioni identiche dopo il riavvio", text.Split('\n').Length + " voci");
            Ok(text.Contains("launcher_name=Mio Launcher") && text.Contains("env LARP_WINDOW_TITLE=Vice Sunset; #1 | test"), "nomi, titoli e variabili del gioco riletti dopo il riavvio");
        }

        static string WriteSave(string savesRoot, string user, string container, int ver, string payload, DateTime when)
        {
            var d = Path.Combine(savesRoot, user, "00000000-0000-0000-0000-00007952987a", container + "~0123456789abcdef", "v" + ver);
            Directory.CreateDirectory(d);
            var name = container; var m = new MemoryStream(); var w = new BinaryWriter(m);
            foreach (var s in new[] { name, name, "Save Game Data", "Save Game Header" }) { var b = Encoding.UTF8.GetBytes(s); w.Write(b.Length); w.Write(b); }
            File.WriteAllBytes(Path.Combine(d, "manifest"), m.ToArray());
            File.WriteAllText(Path.Combine(d, "0"), payload); File.WriteAllText(Path.Combine(d, "1"), "header " + payload);
            foreach (var f in Directory.GetFiles(d)) File.SetLastWriteTime(f, when);
            return d;
        }

        static void SavesTests(string testRoot)
        {
            const string T = "7952987A";
            var cur = Saves.SavesDir(T);
            Ok(cur.StartsWith(P.UserData), "salvataggi dentro UserData", cur.Replace(P.Root, "."));
            // An old package's saves, of another user id (to be adapted), plus a broken set and another game's.
            var old = Path.Combine(testRoot, "vecchio pacchetto", "UserData", "data", T, "saves");
            WriteSave(old, "0009000000000002", "Player", 4, "partita vecchia", new DateTime(2026, 11, 30, 21, 15, 0));
            WriteSave(old, "0009000000000002", "SARC0015", 1, "progressi", new DateTime(2026, 11, 30, 21, 16, 0));
            var found = Saves.Find(Path.Combine(testRoot, "vecchio pacchetto"));
            Ok(found.Ok && found.Slots.Count == 2 && found.TitleId == T && found.Users[0] == "0009000000000002", "salvataggi trovati partendo da una cartella qualsiasi del vecchio pacchetto", found.Slots.Count + " slot, titolo " + found.TitleId);
            Ok(Saves.Incompatible(found, T) == null, "compatibilità verificata");
            var broken = Path.Combine(testRoot, "rotti", T, "saves"); var bd = WriteSave(broken, "0009000000000001", "Player", 1, "x", DateTime.Now); File.Delete(Path.Combine(bd, "1"));
            Ok(Saves.Incompatible(Saves.Find(Path.Combine(testRoot, "rotti")), T) != null, "salvataggio incompleto rifiutato", Saves.Incompatible(Saves.Find(Path.Combine(testRoot, "rotti")), T));
            var other = Path.Combine(testRoot, "altro", "00ABCDEF", "saves"); WriteSave(other, "0009000000000001", "Player", 1, "x", DateTime.Now);
            Ok(Saves.Incompatible(Saves.Find(Path.Combine(testRoot, "altro")), T) != null, "salvataggi di un altro gioco rifiutati", Saves.Incompatible(Saves.Find(Path.Combine(testRoot, "altro")), T));

            // Import replacing the current saves (none yet), then again: the second time a backup is made first.
            int backups0 = Saves.List().Count;
            Saves.Import(found, T, Saves.ImportMode.Replace);
            var now = Saves.Current(T);
            Ok(now.Slots.Count == 2 && now.Users.SequenceEqual(new[] { Saves.EngineUser }), "importati e adattati all'utente del motore", string.Join(",", now.Users));
            Ok(Saves.LastSave(T) == new DateTime(2026, 11, 30, 21, 16, 0), "data dell'ultimo salvataggio", Saves.LastSave(T)?.ToString("s"));
            Saves.Import(found, T, Saves.ImportMode.Replace);
            Ok(Saves.List().Count == backups0 + 1 && Saves.List()[0].Reason == "prima dell'importazione", "backup automatico prima della sostituzione", Saves.List().Count + " backup");

            // Backup, a change, restore.
            var b = Saves.Backup(T, "manuale", false);
            var player = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
            File.WriteAllText(player, "partita cambiata");
            using (var z = ZipFile.OpenRead(b.File)) Ok(z.Entries.Any(e => e.FullName == "gimzzy-backup.ini") && z.Entries.Count(e => e.FullName.StartsWith("saves/")) == 6, "backup ZIP completo e descritto", z.Entries.Count + " voci");
            Saves.Restore(b.File, T);
            player = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
            Ok(File.ReadAllText(player) == "partita vecchia", "ripristino di un backup");
            Ok(Saves.List().Any(x => x.Reason == "prima del ripristino"), "backup automatico prima del ripristino");
            // The ZIP exported by launcher 1.0 (the whole data folder) restores too.
            var legacy = Path.Combine(testRoot, "salvataggi-esportati-1.0.zip"); ZipFile.CreateFromDirectory(P.Data, legacy);
            File.WriteAllText(player, "ancora cambiata");
            Saves.Restore(legacy, T);
            player = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
            Ok(File.ReadAllText(player) == "partita vecchia", "ripristino dell'esportazione del launcher 1.0");
            var evil = Path.Combine(testRoot, "male.zip");
            using (var z = ZipFile.Open(evil, ZipArchiveMode.Create)) using (var w = new StreamWriter(z.CreateEntry("../../fuori.txt").Open())) w.Write("x");
            bool blocked = false; try { Saves.Restore(evil, T); } catch (InvalidDataException) { blocked = true; }
            Ok(blocked && !File.Exists(Path.Combine(Saves.Home, "fuori.txt")), "archivio con percorsi esterni rifiutato");

            // Each backup says which runtime wrote it; one from a runtime with another save format is never restored over these.
            var listed = Saves.List().First(x => x.File == b.File);
            Ok(listed.FormatOrLarp == Saves.FormatKey(P.Port) && listed.Port == P.Port?.Id, "il backup registra il runtime di origine", listed.Port + " · " + listed.Format);
            var foreign = Path.Combine(testRoot, "altro-runtime.zip"); File.Copy(b.File, foreign, true);
            using (var z = ZipFile.Open(foreign, ZipArchiveMode.Update))
            {
                z.GetEntry("gimzzy-backup.ini").Delete();
                using (var w = new StreamWriter(z.CreateEntry("gimzzy-backup.ini").Open())) w.Write("title = " + T + "\nport = altro\nport_name = Altro runtime\nformat = altro-formato\nlayout = larp\n");
            }
            var before = File.ReadAllText(player); string refusal = null;
            try { Saves.Restore(foreign, T); } catch (InvalidDataException e) { refusal = e.Message; }
            player = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
            Ok(refusal != null && File.ReadAllText(player) == before, "backup di un runtime diverso rifiutato, salvataggi intatti", refusal);
            var exported = Path.Combine(testRoot, "esportato.zip");
            Saves.Export(listed, exported);
            bool kept = false; try { Saves.Export(listed, exported); } catch (IOException) { kept = true; }
            Ok(File.Exists(exported) && new FileInfo(exported).Length == new FileInfo(b.File).Length && kept, "esportazione del backup, senza sovrascrivere un file esistente");

            // Profiles.
            Saves.NewProfile("Seconda partita", T);
            Saves.SwitchProfile("Seconda partita", T);
            Ok(Saves.ActiveProfile == "Seconda partita" && Saves.Current(T).Slots.Count == 0, "profilo nuovo in uso, senza salvataggi");
            WriteSave(cur, Saves.EngineUser, "Player", 1, "seconda", DateTime.Now);
            Saves.SwitchProfile("Principale", T);
            player = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
            Ok(Saves.ActiveProfile == "Principale" && File.ReadAllText(player) == "partita vecchia" && Saves.ProfileNames().Contains("Seconda partita"), "ritorno al profilo principale con i suoi salvataggi", string.Join(", ", Saves.ProfileNames()));
            Saves.Import(found, T, Saves.ImportMode.NewProfile, "Vecchi salvataggi");
            Ok(Saves.ProfileNames().Contains("Vecchi salvataggi") && File.ReadAllText(player) == "partita vecchia", "importazione come nuovo profilo senza toccare quello in uso");

            // Automatic backup before a session: only when something changed; the oldest automatic ones go.
            Saves.Set("backup_auto", "on"); Saves.Set("backup_auto_keep", "2");
            File.SetLastWriteTime(player, DateTime.Now.AddMinutes(1));
            var a1 = Saves.AutoBackup(T); var a2 = Saves.AutoBackup(T);
            Ok(a1 != null && a2 == null, "backup automatico solo se i salvataggi sono cambiati");
            for (int i = 0; i < 3; i++) { File.SetLastWriteTime(player, DateTime.Now.AddMinutes(2 + i)); System.Threading.Thread.Sleep(20); Saves.AutoBackup(T); }
            Ok(Saves.List().Count(x => x.Auto) == 2, "conservati solo gli ultimi backup automatici", Saves.List().Count(x => x.Auto) + " automatici, " + Saves.List().Count(x => !x.Auto) + " manuali");
            Saves.Set("backup_auto_keep", "10");
            Ok(!Saves.Busy(null), "nessun gioco in esecuzione rilevato");

            // Operations cut by a crash: the journal stays and the next start finishes or undoes them, every save with its profile.
            try
            {
                SaveJournal.CrashAt = "move-in";
                Saves.SwitchProfile("Seconda partita", T);
                Ok(!Directory.Exists(Saves.Root(T)), "cambio profilo interrotto a metà: cartella dei salvataggi vuota prima del recupero");
                SaveJournal.CrashAt = null;
                var told = Saves.Recover(true);
                player = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
                Ok(told != null && Saves.ActiveProfile == "Principale" && File.ReadAllText(player) == "partita vecchia" && Saves.Recover(true) == null,
                    "cambio profilo interrotto: annullato all'avvio, salvataggi del profilo giusto", told);
                SaveJournal.CrashAt = "name";
                Saves.SwitchProfile("Seconda partita", T);
                SaveJournal.CrashAt = null;
                told = Saves.Recover(true);
                var second = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
                Ok(told != null && Saves.ActiveProfile == "Seconda partita" && File.ReadAllText(second) == "seconda", "cambio profilo interrotto all'ultimo passo: completato all'avvio", told);
                Saves.SwitchProfile("Principale", T);
                var named = Directory.GetDirectories(Saves.Profiles).Select(d => Path.Combine(d, SaveJournal.NameFile)).Where(File.Exists).Select(File.ReadAllText).ToList();
                Ok(named.Count(n => n == "Seconda partita") == 1 && !named.Contains("Principale"), "nessuna cartella di profilo doppia o rimasta a metà dopo i recuperi", string.Join(", ", named));
                SaveJournal.CrashAt = "move-out";
                Saves.Import(found, T, Saves.ImportMode.Replace);
                SaveJournal.CrashAt = null;
                told = Saves.Recover(true);
                player = Directory.GetFiles(cur, "0", SearchOption.AllDirectories).First(f => f.Contains("Player~"));
                Ok(told != null && File.ReadAllText(player) == "partita vecchia" && !Directory.GetDirectories(Path.GetDirectoryName(Saves.Root(T))).Any(d => d.Contains(".prima-")),
                    "importazione interrotta: annullata all'avvio, nessuna cartella lasciata", told);
            }
            finally { SaveJournal.CrashAt = null; }
        }

        static void FixTests(string testRoot)
        {
            var home = new FixHome(P.Root);
            var cat = FixSystem.Catalog(home);
            Ok(cat.Fixes.Count >= 10 && cat.Fixes.Any(f => f.Id == "window-title"), "catalogo dei fix integrato", string.Join(",", cat.Fixes.Select(f => f.Id)));
            var eng = EngineInfo.Read(P.Larp);
            Ok(eng.Gimzzy && eng.Version != "?", "motore installato riconosciuto", eng.Version + (eng.Manifest != null ? " con manifest" : " senza manifest"));
            // The package's own source: unpacked once, analysed, fixes applied twice in memory.
            var src = FixSystem.DefaultSource(home);
            Ok(FixSystem.IsSource(src), "sorgente del pacchetto estratto in UserData\\fix", src?.Replace(P.Root, "."));
            Func<Dictionary<string, long>> stamp = () => Directory.GetFiles(src, "*.rs", SearchOption.AllDirectories).ToDictionary(f => f, f => File.GetLastWriteTimeUtc(f).Ticks ^ new FileInfo(f).Length);
            var onDisk = stamp();
            var tree = new SourceTree(src);
            var rep = FixAnalyzer.Analyze(cat, tree);
            Ok(rep.Where(r => r.Def.Kind == "source").All(r => r.State == FixState.Applied || r.State == FixState.NotApplied), "stati del sorgente determinati", string.Join(" ", rep.Select(r => r.Def.Id + ":" + FixAnalyzer.Code(r.State))));
            var ids = cat.Fixes.Where(f => f.Kind == "source").Select(f => f.Id).ToList();
            var r1 = FixAnalyzer.Apply(cat, tree, ids, "selftest", FixSystem.SourceVersion(src), false);
            var snap = tree.Changed.ToDictionary(f => f, f => tree.Text(f));
            var r2 = FixAnalyzer.Apply(cat, tree, ids, "selftest", FixSystem.SourceVersion(src), false);
            Ok(r1.After.Where(r => r.Def.Kind == "source").All(r => r.State == FixState.Applied), "tutti i fix applicati alla copia in memoria", "applicati " + string.Join(",", r1.Applied));
            Ok(r2.Applied.Count == 0 && r2.Switches.Count == 0 && snap.All(kv => tree.Text(kv.Key) == kv.Value), "seconda applicazione: nessun duplicato, nessuna modifica");
            var after = stamp();
            Ok(after.Count == onDisk.Count && after.All(kv => onDisk.ContainsKey(kv.Key) && onDisk[kv.Key] == kv.Value), "sorgente originale non modificato (applicazione solo in memoria)", onDisk.Count + " file .rs");

            // Install, refusals, deferral and both restores, on a separate copy of the engine.
            var pkg = Path.Combine(testRoot, "pacchetto fix"); Directory.CreateDirectory(Path.Combine(pkg, "bin"));
            File.Copy(P.Larp, Path.Combine(pkg, "bin", "larp.exe")); File.Copy(P.BinManifest, Path.Combine(pkg, "bin", "manifest.sha256")); File.Copy(P.VersionIni, Path.Combine(pkg, "bin", "version.ini"));
            var h2 = new FixHome(pkg); var orig = EngineInfo.Read(h2.Larp);
            var built = Path.Combine(testRoot, "larp-con-fix.exe"); File.Copy(P.Larp, built);
            File.AppendAllText(built, "GIMZZY-FIXES/1;src=selftest;ver=" + orig.Version + ";runtime-module@1:A;window-title@1:A;window-icons@1:A;ps5-prompts@2:As;END\0", Encoding.ASCII);
            bool older = false; try { FixSystem.Install(h2, built, "0.0.1", "prova"); } catch (InvalidOperationException) { older = true; }
            Ok(older && EngineInfo.Read(h2.Larp).Sha256 == orig.Sha256, "motore nuovo mai sostituito con uno più vecchio");
            var notGimzzy = Path.Combine(testRoot, "estraneo.exe"); File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), notGimzzy);
            bool foreign = false; try { FixSystem.Install(h2, notGimzzy, orig.Version, "prova"); } catch (InvalidDataException) { foreign = true; }
            Ok(foreign, "eseguibile non GIMZZY rifiutato");
            var bk = FixSystem.Install(h2, built, orig.Version, "prova");
            var now = EngineInfo.Read(h2.Larp);
            Ok(bk != null && now.Manifest != null && File.ReadAllText(Path.Combine(pkg, "bin", "manifest.sha256")).Contains(now.Sha256) && File.ReadAllText(Path.Combine(pkg, "bin", "version.ini")).Contains("custom-title"),
                "installazione con backup, manifest SHA-256 e versione aggiornati");
            var states = now.Report(cat);
            Ok(states.First(r => r.Def.Id == "window-title").State == FixState.Applied && states.First(r => r.Def.Id == "ps5-prompts").SwitchReady, "stati letti dal motore installato");
            Ok(FixSystem.Install(h2, built, orig.Version, "prova") == null && FixSystem.Backups(h2).Count == 1, "seconda installazione identica: nessuna modifica");
            FixSystem.DeferRestore(h2, FixSystem.LastChange(h2), "annullamento delle modifiche");
            Ok(FixSystem.HasPending(h2) && EngineInfo.Read(h2.Larp).Sha256 == now.Sha256, "con il gioco aperto il ripristino attende la chiusura");
            FixSystem.RunPending(h2);
            Ok(!FixSystem.HasPending(h2) && EngineInfo.Read(h2.Larp).Sha256 == orig.Sha256, "ripristino eseguito dopo la chiusura del gioco");
            FixSystem.Install(h2, built, orig.Version, "prova");
            var m = FixSystem.Restore(h2, true);
            Ok(EngineInfo.Read(h2.Larp).Sha256 == orig.Sha256, "ripristino della versione originale", m);
            // An imported package (ZIP): a newer version of a fix replaces the built-in one; the old PowerShell package is recognised, never run.
            var gpk = Path.Combine(testRoot, "pacchetto-prova"); Directory.CreateDirectory(gpk);
            File.WriteAllText(Path.Combine(gpk, "prova.gfix"), "@package Prova\n@fix intro\nversion: 2\nname: Introduzione (pacchetto di prova)\ngroup: Avvio\ndesc: prova\nkind: launcher\nruntime: launcher intro\n");
            var zip = Path.Combine(testRoot, "pacchetto-prova.zip"); ZipFile.CreateFromDirectory(gpk, zip);
            FixSystem.Import(h2, zip);
            Ok(FixSystem.Catalog(h2).Fixes.First(f => f.Id == "intro").Version == 2, "pacchetto Fix importato da ZIP");
            var legacy = Path.Combine(testRoot, "GIMZZY-FIX-DA-CONDIVIDERE"); Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(legacy, "APPLICA-FIX.ps1"), "# Style::PlayStation (20, VIEW) start_capture_only cursor_is_free\nthrow 'non deve essere eseguito'");
            var lm = FixSystem.Import(h2, legacy);
            Ok(lm.Contains("non eseguiti") && lm.Contains("Touchpad PS5"), "vecchio pacchetto riconosciuto, script non eseguiti");
        }
    }
}

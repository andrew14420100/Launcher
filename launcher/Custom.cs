// GIMZZY Launcher (unofficial) - personalization: names, titles, colours, images and icons chosen by the user.
// Everything lives in UserData\Personalizzazione (never touched by engine updates); no rebuild is ever needed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GimzzyFix;

namespace GimzzyLauncher
{
    public class ImageSlot
    {
        public string Key, Label, Help, Kind; // Kind: icon (multi-size .ico), logo (.png with transparency), picture (.jpg)
        public int MaxW, MaxH;
        public ImageSlot(string key, string kind, string label, string help, int maxW = 0, int maxH = 0) { Key = key; Kind = kind; Label = label; Help = help; MaxW = maxW; MaxH = maxH; }
    }

    public static class Custom
    {
        public static string Dir => Path.Combine(P.UserData, "Personalizzazione");
        public static string IniPath => Path.Combine(Dir, "personalizzazione.ini");
        public const string DefPrimary = "#FF3D8B", DefSecondary = "#7B2FF7";

        public static readonly Dictionary<string, (string label, string def, int max)> Texts = new Dictionary<string, (string, string, int)>
        {
            { "game_name", ("Nome del gioco", "", 80) },
            { "game_title", ("Titolo della finestra del gioco", "", 120) },
            { "launcher_name", ("Nome del launcher", "GIMZZY Launcher", 60) },
            { "sidebar_name", ("Nome nella barra laterale", "GIMZZY", 24) },
            { "launcher_title", ("Titolo della finestra del launcher", "GIMZZY Launcher", 120) },
        };

        public static readonly ImageSlot[] Slots =
        {
            new ImageSlot("logo", "logo", "Logo principale", "Barra laterale, Home e schermata iniziale. PNG con trasparenza consigliato.", 1024, 1024),
            new ImageSlot("game_icon_small", "icon", "Icona della finestra del gioco", "Barra del titolo della finestra del gioco."),
            new ImageSlot("game_icon_taskbar", "icon", "Icona del gioco nella barra delle applicazioni", "Pulsante del gioco sulla barra delle applicazioni."),
            new ImageSlot("game_icon_big", "icon", "Icona del gioco in Alt+Tab", "Selettore delle finestre Alt+Tab."),
            new ImageSlot("launcher_icon_exe", "icon", "Icona dell'eseguibile del launcher", "Icona di «GIMZZY Launcher.exe» in Esplora file e nei collegamenti."),
            new ImageSlot("launcher_icon_taskbar", "icon", "Icona del launcher nella barra delle applicazioni", "Pulsante del launcher sulla barra delle applicazioni."),
            new ImageSlot("launcher_icon_alttab", "icon", "Icona del launcher in Alt+Tab", "Selettore delle finestre Alt+Tab."),
            new ImageSlot("home_bg", "picture", "Sfondo della Home", "Sfondo a tutta finestra; sfocato nelle altre sezioni e dietro i pannelli.", 3840, 2160),
            new ImageSlot("cover", "picture", "Immagine di copertina", "Usata come sfondo della Home quando lo sfondo non è impostato.", 3840, 2160),
            new ImageSlot("splash_bg", "picture", "Sfondo della schermata iniziale", "Mostrato per un istante all'apertura del launcher.", 3840, 2160),
        };
        public static ImageSlot Slot(string key) { return Slots.First(s => s.Key == key); }
        public static readonly string[] Accepted = { ".ico", ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
        public static readonly int[] IconSizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };

        static IniFile Ini() { return new IniFile(IniPath, "; GIMZZY Launcher - personalizzazione (nomi, titoli, colori e immagini scelti dall'utente)\n; Conservata negli aggiornamenti: si trova in UserData\\Personalizzazione.\n"); }

        // ---------- texts and colours ----------
        public static string Get(string key)
        {
            var v = Ini().Get(key, null);
            if (string.IsNullOrWhiteSpace(v)) return Texts.ContainsKey(key) ? Texts[key].def : key == "color_primary" ? DefPrimary : key == "color_secondary" ? DefSecondary : "";
            return Unescape(v);
        }
        public static bool IsSet(string key) { return !string.IsNullOrWhiteSpace(Ini().Get(key, null)); }
        public static string CleanText(string key, string value)
        {
            value = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
            int max = Texts.ContainsKey(key) ? Texts[key].max : 200;
            if (value.Length > max) throw new ArgumentException("Testo troppo lungo: al massimo " + max + " caratteri.");
            return value;
        }
        public static void Set(string key, string value)
        {
            if (key.StartsWith("color_")) { value = NormColor(value) ?? throw new ArgumentException("Colore non valido: usa il formato #RRGGBB."); }
            else value = CleanText(key, value);
            Directory.CreateDirectory(Dir);
            var i = Ini(); i.Set(key, Escape(value)); i.Save();
            if (key == "launcher_name") SyncShortcut();
        }
        public static void Reset(string key) { if (!File.Exists(IniPath)) return; var i = Ini(); i.Set(key, ""); i.Save(); }
        // ';' and '#' start comments in the ini: kept with escapes.
        static string Escape(string v) { return v.Replace("\\", "\\\\").Replace(";", "\\s").Replace("#", "\\h"); }
        static string Unescape(string v) { var sb = new StringBuilder(); for (int i = 0; i < v.Length; i++) { if (v[i] == '\\' && i + 1 < v.Length) { char n = v[++i]; sb.Append(n == 's' ? ';' : n == 'h' ? '#' : n); } else sb.Append(v[i]); } return sb.ToString(); }
        public static string NormColor(string v)
        {
            v = (v ?? "").Trim(); if (!v.StartsWith("#")) v = "#" + v;
            return Regex.IsMatch(v, "^#[0-9A-Fa-f]{6}$") ? v.ToUpperInvariant() : null;
        }
        public static Color ColorOf(string key) { return (Color)ColorConverter.ConvertFromString(Get(key)); }
        public static string LauncherName => Get("launcher_name");
        public static string SidebarName => Get("sidebar_name");
        public static string LauncherTitle => Get("launcher_title");

        // The window's XAML with the chosen colours in place of the default pink and purple (also inside #AARRGGBB values).
        public static string ApplyColors(string xaml)
        {
            var p = Get("color_primary").Substring(1); var s = Get("color_secondary").Substring(1);
            return Regex.Replace(Regex.Replace(xaml, "FF3D8B", p, RegexOptions.IgnoreCase), "7B2FF7", s, RegexOptions.IgnoreCase);
        }

        // ---------- images ----------
        public static string ImagePath(string key)
        {
            var f = Ini().Get("img_" + key, null);
            if (string.IsNullOrWhiteSpace(f)) return null;
            var full = Path.Combine(Dir, Path.GetFileName(f));
            return File.Exists(full) ? full : null;
        }
        public static string IconOrDefault(string key)
        {
            var p = ImagePath(key); if (p != null) return p;
            var def = Path.Combine(Dir, "predefinita.ico");
            if (!File.Exists(def)) { Directory.CreateDirectory(Dir); File.WriteAllBytes(def, DefaultIcon()); }
            return def;
        }
        public static byte[] DefaultIcon()
        {
            using (var s = typeof(Custom).Assembly.GetManifestResourceStream("app.ico")) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        // Reads any accepted picture: the largest frame of an .ico, WEBP through the Windows codec.
        public static BitmapSource Decode(string file)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (!Accepted.Contains(ext)) throw new InvalidDataException("Formato non supportato: usa ICO, PNG, JPG o WEBP.");
            var fi = new FileInfo(file);
            if (fi.Length == 0 || fi.Length > 80L << 20) throw new InvalidDataException("Il file è vuoto o supera 80 MB.");
            var bytes = File.ReadAllBytes(file);
            try
            {
                var dec = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                BitmapSource best = dec.Frames.OrderByDescending(f => f.PixelWidth * f.PixelHeight).ThenByDescending(f => f.Format.BitsPerPixel).First();
                if (best.PixelWidth < 8 || best.PixelHeight < 8) throw new InvalidDataException("Immagine troppo piccola.");
                if ((long)best.PixelWidth * best.PixelHeight > 120_000_000) throw new InvalidDataException("Immagine troppo grande (oltre 120 megapixel).");
                var conv = new FormatConvertedBitmap(best, PixelFormats.Bgra32, null, 0); conv.Freeze();
                return conv;
            }
            catch (Exception e) when (e is NotSupportedException || e is FileFormatException || e is COMException || e is ArgumentException)
            {
                if (ext == ".webp") throw new InvalidDataException("Questo Windows non sa leggere i file WEBP: installa «Estensioni per immagini WebP» dal Microsoft Store oppure usa PNG o JPG.");
                throw new InvalidDataException("Il file non è un'immagine valida (" + e.Message + ").");
            }
        }

        // The picture scaled to fit w×h, centred on a transparent canvas: proportions kept, never stretched.
        public static BitmapSource Fit(BitmapSource src, int w, int h, bool pad)
        {
            double s = Math.Min((double)w / src.PixelWidth, (double)h / src.PixelHeight);
            if (!pad) s = Math.Min(1, s);
            int dw = Math.Max(1, (int)Math.Round(src.PixelWidth * s)), dh = Math.Max(1, (int)Math.Round(src.PixelHeight * s));
            int cw = pad ? w : dw, ch = pad ? h : dh;
            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.Fant);
            using (var dc = dv.RenderOpen()) dc.DrawImage(src, new Rect((cw - dw) / 2.0, (ch - dh) / 2.0, dw, dh));
            var rtb = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32); rtb.Render(dv);
            var conv = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0); conv.Freeze();
            return conv;
        }

        static byte[] Png(BitmapSource b) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); } }
        static byte[] Jpg(BitmapSource b) { var e = new JpegBitmapEncoder { QualityLevel = 92 }; e.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(b, PixelFormats.Bgr24, null, 0))); using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); } }

        // One icon image: PNG for 256 px, a 32-bit DIB with its mask below (read by every part of Windows).
        public static byte[] IconFrame(string file, int size) { return IconImage(Fit(Decode(file), size, size, true)); }
        static byte[] IconImage(BitmapSource b)
        {
            int s = b.PixelWidth;
            if (s >= 256) return Png(b);
            var px = new byte[s * s * 4]; b.CopyPixels(px, s * 4, 0);
            int maskRow = ((s + 31) / 32) * 4;
            using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
            {
                w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(s * s * 4 + maskRow * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = s - 1; y >= 0; y--) w.Write(px, y * s * 4, s * 4);
                for (int y = s - 1; y >= 0; y--)
                {
                    var row = new byte[maskRow];
                    for (int x = 0; x < s; x++) if (px[(y * s + x) * 4 + 3] == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                    w.Write(row);
                }
                return m.ToArray();
            }
        }
        public static List<(int size, byte[] data)> IconImages(BitmapSource src) { return IconSizes.Select(s => (s, IconImage(Fit(src, s, s, true)))).ToList(); }
        public static byte[] BuildIco(List<(int size, byte[] data)> imgs)
        {
            using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)imgs.Count);
                int off = 6 + 16 * imgs.Count;
                foreach (var i in imgs) { w.Write((byte)(i.size >= 256 ? 0 : i.size)); w.Write((byte)(i.size >= 256 ? 0 : i.size)); w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32); w.Write(i.data.Length); w.Write(off); off += i.data.Length; }
                foreach (var i in imgs) w.Write(i.data);
                return m.ToArray();
            }
        }
        // Frames of an .ico file: (width, data).
        public static List<(int size, byte[] data)> ReadIco(byte[] ico)
        {
            var list = new List<(int, byte[])>();
            if (ico.Length < 6 || BitConverter.ToInt16(ico, 2) != 1) throw new InvalidDataException("File ICO non valido.");
            int n = BitConverter.ToInt16(ico, 4);
            for (int i = 0; i < n; i++)
            {
                int e = 6 + 16 * i; int w = ico[e] == 0 ? 256 : ico[e]; int len = BitConverter.ToInt32(ico, e + 8), off = BitConverter.ToInt32(ico, e + 12);
                if (off < 0 || len <= 0 || off + len > ico.Length) throw new InvalidDataException("File ICO danneggiato.");
                list.Add((w, ico.Skip(off).Take(len).ToArray()));
            }
            return list;
        }

        // Imports a picture into a slot, converted for its use; the previous one is replaced only once the new one is ready.
        public static string Import(string key, string file)
        {
            var slot = Slot(key);
            var src = Decode(file);
            Directory.CreateDirectory(Dir);
            string name; byte[] data;
            switch (slot.Kind)
            {
                case "icon":
                    if (src.PixelWidth < 16 || src.PixelHeight < 16) throw new InvalidDataException("Per un'icona serve un'immagine di almeno 16×16 pixel (consigliati 256×256).");
                    data = BuildIco(IconImages(src)); name = key + ".ico"; break;
                case "logo":
                    data = Png(Fit(src, slot.MaxW, slot.MaxH, false)); name = key + ".png"; break;
                default:
                    data = Jpg(Fit(src, slot.MaxW, slot.MaxH, false)); name = key + ".jpg"; break;
            }
            // A new name each time: a preview still open on the old file never blocks the change.
            name = Path.GetFileNameWithoutExtension(name) + "-" + DateTime.Now.ToString("yyyyMMddHHmmssfff") + Path.GetExtension(name);
            var target = Path.Combine(Dir, name);
            File.WriteAllBytes(target + ".new", data); File.Move(target + ".new", target);
            var old = ImagePath(key);
            var i = Ini(); i.Set("img_" + key, name); i.Set("src_" + key, Escape(Path.GetFileName(file))); i.Save();
            if (old != null) try { File.Delete(old); } catch { }
            Log.W("custom: " + key + " <- " + Path.GetFileName(file) + " (" + src.PixelWidth + "x" + src.PixelHeight + ")");
            return target;
        }
        // ---------- the drop-in folder: Immagini, next to the launcher ----------
        // Pictures put there with a known name are imported at every start (only when they change), so a package can
        // be handed out without them and the pictures sent separately. Nothing in it is ever deleted or rewritten.
        public static string DropDir => Path.Combine(P.Root, "Immagini");
        public static readonly (string name, string[] keys)[] DropNames =
        {
            ("logo", new[] { "logo" }),
            ("sfondo", new[] { "home_bg" }),
            ("copertina", new[] { "cover" }),
            ("avvio", new[] { "splash_bg" }),
            ("icona", new[] { "game_icon_small", "game_icon_big", "game_icon_taskbar", "launcher_icon_taskbar", "launcher_icon_alttab" }),
        };
        public static (List<string> applied, List<string> problems) LastDrop;
        public const string DropTexts = "testi.ini";
        public static readonly string DropReadme =
            "Cartella delle immagini del launcher\r\n" +
            "====================================\r\n\r\n" +
            "Metti qui le immagini con questi nomi (PNG, JPG, WEBP o ICO); all'avvio il launcher le usa da solo.\r\n" +
            "Se cambi un file, al prossimo avvio viene ripreso. Se lo togli, resta l'ultima immagine importata\r\n" +
            "(si toglie da Impostazioni del launcher > Personalizzazione).\r\n\r\n" +
            "  logo        logo del gioco: barra laterale, Home, schermata iniziale (PNG trasparente)\r\n" +
            "  sfondo      sfondo della Home e, sfocato, delle altre pagine (almeno 1920x1080)\r\n" +
            "  copertina   usata come sfondo quando manca \"sfondo\"\r\n" +
            "  avvio       sfondo della schermata iniziale\r\n" +
            "  icona       icona della finestra del gioco e del launcher (quadrata, almeno 256x256)\r\n\r\n" +
            "Facoltativo: testi.ini con i nomi da mostrare, ad esempio\r\n" +
            "  game_name = Nome del gioco\r\n  sidebar_name = Nome breve\r\n  launcher_name = Nome del launcher\r\n" +
            "  game_title = Titolo della finestra del gioco\r\n  color_primary = #FF3D8B\r\n  color_secondary = #7B2FF7\r\n";

        // Returns what changed; problems are logged and listed, never thrown: a bad file must not stop the launcher.
        public static (List<string> applied, List<string> problems) ImportDropFolder()
        {
            var applied = new List<string>(); var problems = new List<string>();
            try
            {
                Directory.CreateDirectory(DropDir);
                var readme = Path.Combine(DropDir, "LEGGIMI.txt");
                if (!File.Exists(readme)) File.WriteAllText(readme, DropReadme, new UTF8Encoding(true));
                var files = Directory.GetFiles(DropDir);
                foreach (var d in DropNames)
                {
                    var file = files.Where(f => Path.GetFileNameWithoutExtension(f).Equals(d.name, StringComparison.OrdinalIgnoreCase) && Accepted.Contains(Path.GetExtension(f).ToLowerInvariant()))
                                    .OrderBy(f => f).FirstOrDefault();
                    if (file == null) continue;
                    var fi = new FileInfo(file);
                    var sig = fi.Name + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                    if (Ini().Get("drop_" + d.name, "") == sig && d.keys.All(k => ImagePath(k) != null)) continue;
                    try
                    {
                        foreach (var k in d.keys) Import(k, file);
                        var i = Ini(); i.Set("drop_" + d.name, sig); i.Save();
                        applied.Add(d.name);
                    }
                    catch (Exception e) { problems.Add(fi.Name + ": " + e.Message); Log.W("drop: " + fi.Name + ": " + e.Message); }
                }
                var texts = Path.Combine(DropDir, DropTexts);
                if (File.Exists(texts))
                {
                    var fi = new FileInfo(texts); var sig = fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                    if (Ini().Get("drop_texts", "") != sig)
                    {
                        var src = new IniFile(texts);
                        foreach (var key in Texts.Keys.Concat(new[] { "color_primary", "color_secondary" }))
                        {
                            var v = src.Get(key, null);
                            if (string.IsNullOrWhiteSpace(v)) continue;
                            try { Set(key, v); } catch (Exception e) { problems.Add(DropTexts + ", " + key + ": " + e.Message); }
                        }
                        var i = Ini(); i.Set("drop_texts", sig); i.Save();
                        applied.Add("testi");
                    }
                }
            }
            catch (Exception e) { problems.Add(e.Message); Log.W("drop: " + e.Message); }
            if (applied.Count > 0) Log.W("drop: imported " + string.Join(", ", applied));
            return (applied, problems);
        }

        public static void ResetImage(string key)
        {
            var old = ImagePath(key);
            var i = Ini(); i.Set("img_" + key, ""); i.Set("src_" + key, ""); i.Save();
            if (old != null) try { File.Delete(old); } catch { }
        }
        // ---------- layout choices of the Home (Design.cs) ----------
        public static string Lay(string key) { var v = Ini().Get("lay_" + key, null); return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
        public static void SetLay(string key, string v) { Directory.CreateDirectory(Dir); var i = Ini(); i.Set("lay_" + key, Regex.Replace(v ?? "", "[^a-z]", "")); i.Save(); }

        // ---------- one logo for everything, or each icon on its own ----------
        // With "unico" every icon (game window, taskbar, Alt+Tab, launcher, executables) is made from the main logo.
        public static bool OneIcon => Ini().Get("icon_mode", "") == "unico" && ImagePath("logo") != null;
        public static bool OneIconChosen => Ini().Get("icon_mode", "") == "unico";
        public static void SetOneIcon(bool on) { Directory.CreateDirectory(Dir); var i = Ini(); i.Set("icon_mode", on ? "unico" : ""); i.Save(); if (on) LogoIcon(); }
        // The icon in effect for a slot: its own picture, or the logo's icon in one-logo mode; null for the default.
        public static string IconPath(string key)
        {
            if (Slot(key).Kind == "icon" && OneIcon) { var l = LogoIcon(); if (l != null) return l; }
            return ImagePath(key);
        }
        // The logo as a multi-size icon, made once per logo (needs the UI thread or another STA thread the first time).
        public static string LogoIcon()
        {
            var logo = ImagePath("logo"); if (logo == null) return null;
            var f = Path.Combine(Dir, "icona-dal-logo-" + Path.GetFileNameWithoutExtension(logo) + ".ico");
            if (File.Exists(f)) return f;
            try
            {
                File.WriteAllBytes(f + ".new", BuildIco(IconImages(Decode(logo)))); File.Move(f + ".new", f);
                foreach (var old in Directory.GetFiles(Dir, "icona-dal-logo-*.ico")) if (!old.Equals(f, StringComparison.OrdinalIgnoreCase)) try { File.Delete(old); } catch { }
                return f;
            }
            catch (Exception e) { Log.W("logo icon: " + e.Message); try { File.Delete(f + ".new"); } catch { } return null; }
        }

        public static string SourceName(string key) { var v = Ini().Get("src_" + key, null); return string.IsNullOrWhiteSpace(v) ? null : Unescape(v); }

        // A picture for display that never keeps the file open.
        public static BitmapImage Load(string path, int decodeWidth = 0)
        {
            if (path == null || !File.Exists(path)) return null;
            try
            {
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodeWidth > 0) b.DecodePixelWidth = decodeWidth;
                b.StreamSource = new MemoryStream(File.ReadAllBytes(path)); b.EndInit(); b.Freeze(); return b;
            }
            catch (Exception e) { Log.W("custom image " + path + ": " + e.Message); return null; }
        }

        // ---------- the game: everything goes through the environment (the engine's runtime module reads it) ----------
        public static readonly string[] EnvNames = { "LARP_WINDOW_TITLE", "LARP_ICON_SMALL", "LARP_ICON_BIG", "LARP_ICON_TASKBAR", "LARP_APP_ID", "LARP_RELAUNCH" };
        public static void GameEnv(Dictionary<string, string> env)
        {
            var title = Get("game_title"); if (!string.IsNullOrWhiteSpace(title)) env["LARP_WINDOW_TITLE"] = title;
            var small = IconPath("game_icon_small"); var big = IconPath("game_icon_big"); var bar = IconPath("game_icon_taskbar");
            if (small != null) env["LARP_ICON_SMALL"] = small;
            if (big != null) env["LARP_ICON_BIG"] = big;
            if (bar != null)
            {
                env["LARP_ICON_TASKBAR"] = bar;
                env["LARP_APP_ID"] = "GIMZZY.Game." + ((uint)P.Root.ToLowerInvariant().GetHashCode()).ToString("x8");
                env["LARP_RELAUNCH"] = "\"" + LauncherExe + "\"";
            }
        }
        public static string LauncherExe => Assembly.GetEntryAssembly()?.Location ?? Path.Combine(P.Root, "GIMZZY Launcher.exe");

        // ---------- the launcher's own window icons ----------
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr inst, string name, uint type, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int e, uint flags, IntPtr a, IntPtr b);
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore { void GetCount(out uint c); void GetAt(uint i, out PropKey k); void GetValue(ref PropKey k, out PropVariant v); void SetValue(ref PropKey k, ref PropVariant v); void Commit(); }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropKey { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort vt, r1, r2, r3; public IntPtr p; public IntPtr p2; }

        public static void ApplyWindowIcons(Window w)
        {
            var h = new WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return;
            uint dpi = Math.Max(96, GetDpiForWindow(h));
            var bar = IconPath("launcher_icon_taskbar"); var alt = IconPath("launcher_icon_alttab");
            if (bar == null && alt == null) return; // the default icon set by WPF stays
            var small = LoadImage(IntPtr.Zero, bar ?? IconOrDefault("launcher_icon_taskbar"), 1, GetSystemMetricsForDpi(49, dpi), GetSystemMetricsForDpi(49, dpi), 0x10);
            var big = LoadImage(IntPtr.Zero, alt ?? IconOrDefault("launcher_icon_alttab"), 1, GetSystemMetricsForDpi(11, dpi), GetSystemMetricsForDpi(11, dpi), 0x10);
            if (small != IntPtr.Zero) SendMessage(h, 0x80, IntPtr.Zero, small);
            if (big != IntPtr.Zero) SendMessage(h, 0x80, (IntPtr)1, big);
            if (bar != null)
                try
                {
                    var iid = typeof(IPropertyStore).GUID;
                    if (SHGetPropertyStoreForWindow(h, ref iid, out var store) == 0)
                    {
                        var fmt = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
                        Action<uint, string> set = (pid, text) =>
                        {
                            var k = new PropKey { fmtid = fmt, pid = pid }; var v = new PropVariant { vt = 31, p = Marshal.StringToCoTaskMemUni(text) };
                            try { store.SetValue(ref k, ref v); } finally { Marshal.FreeCoTaskMem(v.p); }
                        };
                        set(5, "GIMZZY.Launcher." + ((uint)P.Root.ToLowerInvariant().GetHashCode()).ToString("x8"));
                        set(2, "\"" + LauncherExe + "\""); set(4, LauncherName); set(3, bar + ",0");
                        store.Commit(); Marshal.ReleaseComObject(store);
                    }
                }
                catch (Exception e) { Log.W("taskbar identity: " + e.Message); }
        }

        // ---------- the launcher's executable icon, rewritten in place without a rebuild ----------
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateResource(IntPtr h, IntPtr type, IntPtr name, ushort lang, byte[] data, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool EndUpdateResource(IntPtr h, bool discard);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr h);
        delegate bool EnumNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr param);
        delegate bool EnumLangProc(IntPtr module, IntPtr type, IntPtr name, ushort lang, IntPtr param);
        [DllImport("kernel32.dll")] static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumNameProc proc, IntPtr param);
        [DllImport("kernel32.dll")] static extern bool EnumResourceLanguages(IntPtr module, IntPtr type, IntPtr name, EnumLangProc proc, IntPtr param);
        [DllImport("kernel32.dll")] static extern IntPtr FindResourceEx(IntPtr module, IntPtr type, IntPtr name, ushort lang);
        [DllImport("kernel32.dll")] static extern IntPtr LoadResource(IntPtr module, IntPtr res);
        [DllImport("kernel32.dll")] static extern IntPtr LockResource(IntPtr data);
        [DllImport("kernel32.dll")] static extern uint SizeofResource(IntPtr module, IntPtr res);

        // Icon groups of an executable: (group id, language, icon ids).
        public static List<(int group, ushort lang, List<int> icons)> IconGroups(string exe)
        {
            var list = new List<(int, ushort, List<int>)>();
            var mod = LoadLibraryEx(exe, IntPtr.Zero, 0x2 | 0x20);
            if (mod == IntPtr.Zero) throw new IOException("Eseguibile non leggibile: " + exe);
            try
            {
                var names = new List<IntPtr>();
                EnumResourceNames(mod, (IntPtr)14, (m, t, n, p) => { if ((long)n >> 16 == 0) names.Add(n); return true; }, IntPtr.Zero);
                foreach (var n in names)
                {
                    var langs = new List<ushort>();
                    EnumResourceLanguages(mod, (IntPtr)14, n, (m, t, nn, l, p) => { langs.Add(l); return true; }, IntPtr.Zero);
                    foreach (var l in langs)
                    {
                        var r = FindResourceEx(mod, (IntPtr)14, n, l); var size = (int)SizeofResource(mod, r);
                        var data = new byte[size]; Marshal.Copy(LockResource(LoadResource(mod, r)), data, 0, size);
                        int count = BitConverter.ToInt16(data, 4); var ids = new List<int>();
                        for (int i = 0; i < count; i++) ids.Add(BitConverter.ToUInt16(data, 6 + 14 * i + 12));
                        list.Add(((int)n, l, ids));
                    }
                }
            }
            finally { FreeLibrary(mod); }
            return list;
        }
        // Replaces every icon of exe with the frames of ico (a copy is changed, never a running file).
        public static void WriteExeIcon(string exe, byte[] ico)
        {
            var frames = ReadIco(ico);
            var old = IconGroups(exe);
            int group = old.Count > 0 ? old[0].group : 32512; ushort lang = old.Count > 0 ? old[0].lang : (ushort)0;
            var h = BeginUpdateResource(exe, false);
            if (h == IntPtr.Zero) throw new IOException("Impossibile modificare l'icona (" + Marshal.GetLastWin32Error() + ").");
            bool ok = false;
            try
            {
                foreach (var g in old)
                {
                    UpdateResource(h, (IntPtr)14, (IntPtr)g.group, g.lang, null, 0);
                    foreach (var id in g.icons) UpdateResource(h, (IntPtr)3, (IntPtr)id, g.lang, null, 0);
                }
                using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
                {
                    w.Write((short)0); w.Write((short)1); w.Write((short)frames.Count);
                    for (int i = 0; i < frames.Count; i++)
                    {
                        var f = frames[i];
                        if (!UpdateResource(h, (IntPtr)3, (IntPtr)(i + 1), lang, f.data, (uint)f.data.Length)) throw new IOException("Scrittura dell'icona non riuscita (" + Marshal.GetLastWin32Error() + ").");
                        w.Write((byte)(f.size >= 256 ? 0 : f.size)); w.Write((byte)(f.size >= 256 ? 0 : f.size)); w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32); w.Write(f.data.Length); w.Write((short)(i + 1));
                    }
                    var grp = m.ToArray();
                    if (!UpdateResource(h, (IntPtr)14, (IntPtr)group, lang, grp, (uint)grp.Length)) throw new IOException("Scrittura del gruppo di icone non riuscita (" + Marshal.GetLastWin32Error() + ").");
                }
                ok = true;
            }
            finally { if (!EndUpdateResource(h, !ok) && ok) throw new IOException("Salvataggio dell'icona non riuscito (" + Marshal.GetLastWin32Error() + ")."); }
        }

        // The running launcher's exe gets the chosen (or the default) icon: a changed copy takes its place,
        // the old file is set aside (a running exe can be renamed, not overwritten) and removed at the next start.
        public static void ApplyExeIcon(string exe = null)
        {
            exe = exe ?? LauncherExe;
            var chosen = IconPath("launcher_icon_exe");
            var ico = chosen != null ? File.ReadAllBytes(chosen) : DefaultIcon();
            var tmp = exe + ".new"; File.Copy(exe, tmp, true);
            try { WriteExeIcon(tmp, ico); }
            catch { try { File.Delete(tmp); } catch { } throw; }
            var aside = exe + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".old";
            File.Move(exe, aside);
            try { File.Move(tmp, exe); }
            catch { File.Move(aside, exe); throw; }
            try { File.Delete(aside); } catch { } // works when the exe is not the running one
            var i = Ini(); i.Set("exe_icon_sha", chosen == null ? "" : Util.Sha256(exe)); i.Save();
            var pathPtr = Marshal.StringToHGlobalUni(exe);
            try { SHChangeNotify(0x00002000, 0x0005, pathPtr, IntPtr.Zero); SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } finally { Marshal.FreeHGlobal(pathPtr); }
            Log.W("custom: launcher exe icon " + (chosen == null ? "restored" : "changed"));
            SyncShortcut();
        }

        // Explorer, the taskbar and the shortcuts read a changed executable's icon again.
        public static void NotifyIconChange(string exe)
        {
            var pathPtr = Marshal.StringToHGlobalUni(exe);
            try { SHChangeNotify(0x00002000, 0x0005, pathPtr, IntPtr.Zero); SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } finally { Marshal.FreeHGlobal(pathPtr); }
        }

        // ---------- the desktop shortcut: named after the launcher, with the launcher's icon ----------
        public static string ShortcutFile { get { var f = Ini().Get("shortcut", ""); return f.Length > 0 && File.Exists(f) ? f : null; } }
        static string WantedShortcut()
        {
            var name = new string(LauncherName.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim().TrimEnd('.');
            if (name.Length == 0) name = "GIMZZY Launcher";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk");
        }
        // Creates the shortcut, or brings the one made earlier in step with the name and the icon.
        public static string MakeShortcut()
        {
            var want = WantedShortcut(); var had = ShortcutFile;
            var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t);
            try
            {
                var lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { want });
                var lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { LauncherExe });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { P.Root });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { LauncherExe + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { LauncherName });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                Marshal.ReleaseComObject(lnk);
            }
            finally { Marshal.ReleaseComObject(sh); }
            if (had != null && !had.Equals(want, StringComparison.OrdinalIgnoreCase)) try { File.Delete(had); } catch { }
            Directory.CreateDirectory(Dir); var i = Ini(); i.Set("shortcut", want); i.Save();
            NotifyIconChange(want);
            Log.W("custom: desktop shortcut " + want);
            return want;
        }
        public static void RemoveShortcut()
        {
            var had = ShortcutFile; if (had != null) try { File.Delete(had); } catch { }
            if (File.Exists(IniPath)) { var i = Ini(); i.Set("shortcut", ""); i.Save(); }
        }
        // A shortcut made by the launcher follows a new name, a new icon or a moved package.
        public static void SyncShortcut()
        {
            var f = Ini().Get("shortcut", ""); if (f.Length == 0) return;
            try
            {
                if (!File.Exists(f)) { var i = Ini(); i.Set("shortcut", ""); i.Save(); return; } // removed by the user: not made again
                var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t);
                string target;
                try { var lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { f }); target = (string)lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null); Marshal.ReleaseComObject(lnk); }
                finally { Marshal.ReleaseComObject(sh); }
                if (!f.Equals(WantedShortcut(), StringComparison.OrdinalIgnoreCase) || !string.Equals(target, LauncherExe, StringComparison.OrdinalIgnoreCase)) MakeShortcut();
                else NotifyIconChange(f);
            }
            catch (Exception e) { Log.W("shortcut: " + e.Message); }
        }

        // At start: leftovers of an icon change go, and a launcher replaced by a new version gets the chosen icon back.
        public static void StartupCheck()
        {
            try
            {
                var exe = LauncherExe; var dir = Path.GetDirectoryName(exe);
                foreach (var f in Directory.GetFiles(dir, Path.GetFileName(exe) + ".*.old")) try { File.Delete(f); } catch { }
                try { if (File.Exists(exe + ".new")) File.Delete(exe + ".new"); } catch { }
                SyncShortcut();
                if (IconPath("launcher_icon_exe") == null) return;
                var want = Ini().Get("exe_icon_sha", "");
                if (!string.IsNullOrEmpty(want) && Util.Sha256(exe) == want) return;
                ApplyExeIcon(exe);
                Log.W("custom: chosen exe icon applied again after the launcher changed");
            }
            catch (Exception e) { Log.W("custom startup: " + e.Message); }
        }

        // Everything back to the defaults (the folder itself and the chosen pictures are removed).
        public static void ResetAll()
        {
            bool exe = IconPath("launcher_icon_exe") != null;
            foreach (var s in Slots) ResetImage(s.Key);
            SetOneIcon(false);
            foreach (var k in Texts.Keys.Concat(new[] { "color_primary", "color_secondary" })) Reset(k);
            if (exe) ApplyExeIcon();
        }
    }

    // The game's executable (bin\larp.exe) carries the chosen game icons, so the window, the taskbar button, Alt+Tab and the
    // process show them with any engine, even one that sets no icons of its own. The engine as built stays unchanged in
    // UserData\fix\icon\base.exe (backups and restores use that one); an engine replaced by a fix, an update or a restore
    // gets the icons again before the next start. No build is ever needed.
    public static class EngineIcon
    {
        static readonly object gate = new object();
        static string BaseExe(FixHome h) { return Path.Combine(h.Dir, "icon", "base.exe"); }
        // The engine is hashed before every start: an unchanged file (same size and time) is not read again.
        static readonly Dictionary<string, (long len, long time, string sha)> shaCache = new Dictionary<string, (long, long, string)>(StringComparer.OrdinalIgnoreCase);
        static string Sha(string f)
        {
            var fi = new FileInfo(f); (long len, long time, string sha) c;
            lock (shaCache) if (shaCache.TryGetValue(f, out c) && c.len == fi.Length && c.time == fi.LastWriteTimeUtc.Ticks) return c.sha;
            string sha;
            using (var s = File.OpenRead(f)) using (var h = System.Security.Cryptography.SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
            lock (shaCache) shaCache[f] = (fi.Length, fi.LastWriteTimeUtc.Ticks, sha);
            return sha;
        }
        static string Sha(byte[] b) { using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

        // The icon for larp.exe: small sizes from the window icon, 32-48 px from the taskbar one, larger from the Alt+Tab one
        // (each standing in for a missing one); null when no game icon is chosen.
        public static byte[] Wanted()
        {
            string small = Custom.IconPath("game_icon_small"), bar = Custom.IconPath("game_icon_taskbar"), big = Custom.IconPath("game_icon_big");
            if (small == null && bar == null && big == null) return null;
            var read = new Dictionary<string, List<(int size, byte[] data)>>();
            var frames = new List<(int size, byte[] data)>();
            foreach (var size in Custom.IconSizes)
            {
                var file = size < 32 ? (small ?? bar ?? big) : size <= 48 ? (bar ?? big ?? small) : (big ?? bar ?? small);
                if (!read.ContainsKey(file)) try { read[file] = Custom.ReadIco(File.ReadAllBytes(file)); } catch { read[file] = new List<(int, byte[])>(); }
                var f = read[file].FirstOrDefault(x => x.size == size);
                frames.Add((size, f.data ?? Custom.IconFrame(file, size)));
            }
            return Custom.BuildIco(frames);
        }

        // What the game's executable shows now, for the Personalizzazione page.
        public static string State()
        {
            try
            {
                var h = new FixHome(P.FixRoot);
                if (!File.Exists(h.Larp)) return "Motore non trovato.";
                var patched = h.Get("icon_patched");
                bool on = patched.Length == 64 && Sha(h.Larp) == patched;
                if (FixSystem.HasPending(h) || h.Get("icon_pending") == "1") return on ? "Icone del gioco applicate; una modifica sarà applicata alla chiusura del gioco." : "Le icone saranno applicate alla chiusura del gioco.";
                return on ? "Icone del gioco applicate al motore (finestra, barra delle applicazioni, Alt+Tab, processo)." : "Il motore usa l'icona predefinita.";
            }
            catch (Exception e) { return "Stato non leggibile: " + e.Message; }
        }

        // Puts the wanted icon into larp.exe, or the engine back as built when none is wanted.
        // Returns null when nothing had to change, "pending" when the game is open (done at its end), otherwise what was done.
        public static string Sync()
        {
            lock (gate)
            {
                var h = new FixHome(P.FixRoot); var larp = h.Larp;
                if (!File.Exists(larp)) return null;
                // an install, a fix or an update is working on the engine: the icons are applied on the next occasion
                GimzzyLauncher.Packaging.InstallLock guard;
                try { guard = GimzzyLauncher.Packaging.InstallLock.Take(h.Root); } catch (GimzzyLauncher.Packaging.PackageException) { return null; }
                using (guard)
                {
                var want = Wanted(); var key = want == null ? "" : Sha(want).Substring(0, 32);
                var cur = Sha(larp); var baseExe = BaseExe(h);
                string patched = h.Get("icon_patched"), baseSha = h.Get("icon_base");
                bool isPatched = patched.Length == 64 && cur == patched && File.Exists(baseExe) && Sha(baseExe) == baseSha;
                if (isPatched ? h.Get("icon_key") == key : want == null) { if (h.Get("icon_pending") == "1") h.Set("icon_pending", ""); return null; }
                if (FixSystem.EngineRunning(h)) { h.Set("icon_pending", "1"); return "pending"; }
                if (!isPatched)
                {
                    // this larp.exe is an engine as built (first time, or a new one from a fix, an update or a restore): kept as it is
                    var info = EngineInfo.Read(larp);
                    if (!info.Gimzzy) throw new InvalidDataException("bin\\larp.exe non è una build GIMZZY: icone non applicate.");
                    Directory.CreateDirectory(Path.GetDirectoryName(baseExe));
                    File.Copy(larp, baseExe + ".new", true);
                    if (File.Exists(baseExe)) File.Delete(baseExe);
                    File.Move(baseExe + ".new", baseExe);
                    baseSha = cur;
                }
                var tmp = larp + ".icona.new";
                File.Copy(baseExe, tmp, true);
                try
                {
                    if (want != null)
                    {
                        Custom.WriteExeIcon(tmp, want);
                        var a = EngineInfo.Read(baseExe); var b = EngineInfo.Read(tmp);
                        if (!b.Gimzzy || a.Manifest != b.Manifest || a.Version != b.Version) throw new InvalidDataException("verifica del motore con le icone non riuscita");
                        var g = Custom.IconGroups(tmp);
                        if (g.Count != 1 || g[0].icons.Count != Custom.IconSizes.Length) throw new InvalidDataException("le icone scritte nel motore non sono quelle attese");
                    }
                }
                catch { try { File.Delete(tmp); } catch { } throw; }
                var neu = Sha(tmp);
                File.Copy(tmp, larp, true); File.Delete(tmp);
                if (Sha(larp) != neu) { File.Copy(baseExe, larp, true); throw new IOException("Scrittura del motore non riuscita: ripristinato il motore originale."); }
                // the package's integrity list and the fix system's records follow the engine
                var man = Path.Combine(h.Bin, "manifest.sha256");
                if (File.Exists(man))
                {
                    var lines = File.ReadAllLines(man).ToList();
                    int i = lines.FindIndex(l => l.Length > 66 && l.Substring(64).Trim().Equals("larp.exe", StringComparison.OrdinalIgnoreCase));
                    if (i >= 0) { lines[i] = neu + "  larp.exe"; File.WriteAllLines(man, lines, new UTF8Encoding(false)); }
                }
                if (h.Get("engine_sha") == cur || h.Get("engine_sha") == baseSha) h.Set("engine_sha", neu);
                var mine = h.Get("fix_installed").Split(',').Where(x => x.Length > 0).ToList();
                if (mine.Contains(cur.Substring(0, 16)) || mine.Contains(baseSha.Substring(0, 16))) { mine.Add(neu.Substring(0, 16)); mine = mine.Distinct().ToList(); h.Set("fix_installed", string.Join(",", mine.Skip(Math.Max(0, mine.Count - 50)))); }
                if (want == null) { h.Set("icon_patched", ""); h.Set("icon_base", ""); try { File.Delete(baseExe); } catch { } }
                else { h.Set("icon_patched", neu); h.Set("icon_base", baseSha); }
                h.Set("icon_key", key); h.Set("icon_pending", "");
                try { Custom.NotifyIconChange(larp); } catch { }
                var what = want == null ? "engine icon restored (engine as built)" : "engine icon applied";
                h.Log(what + " sha " + neu); Log.W(what);
                return want == null ? "restored" : "applied";
                }
            }
        }

        // Sync on an STA thread (the first icon made from the logo needs one); safe from any thread.
        public static string SyncNow()
        {
            var prof = P.Port?.Profile;
            if (prof != null && !prof.Gimzzy) return null;
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return Sync();
            string r = null; Exception err = null;
            var t = new Thread(() => { try { r = Sync(); } catch (Exception e) { err = e; } }); t.SetApartmentState(ApartmentState.STA); t.IsBackground = true;
            t.Start(); t.Join();
            if (err != null) throw err;
            return r;
        }
    }
}

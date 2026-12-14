// GIMZZY Launcher (unofficial) - engine packages: the original ZIP, checked and installed as it was downloaded.
// GPL-3.0-or-later. Self-contained (no WPF, no launcher state) so the tests build it on any OS.
//
// A package is accepted in the shapes it is really published in:
//   bin\...                              (the launcher's own update format)
//   <any folder>\bin\... + files beside  (a full package, with or without a container folder)
//   <any folder>\larp.exe ...            (the contents of bin\ zipped on their own)
// Its SHA-256 is checked on the ZIP itself, before anything is read from it. Every entry is checked
// before a byte is written (paths, links, duplicates, sizes), and the install is one transaction:
// staging, backup, swap, verification, rollback on any failure.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace GimzzyLauncher.Packaging
{
    public enum ProblemKind { Integrity, Structure, Security, Space, Busy, Install, Locked }

    // Errors the user can act on: what kind of problem, a title and a sentence that says what to do.
    public class PackageException : Exception
    {
        public readonly ProblemKind Kind;
        public PackageException(ProblemKind kind, string message, Exception inner = null) : base(message, inner) { Kind = kind; }
        // Set when the archive holds more than one program that could be the engine: the user picks it, then the archive is read again.
        public List<string> EngineCandidates;
        public string Title
        {
            get
            {
                switch (Kind)
                {
                    case ProblemKind.Integrity: return "Verifica di integrità non superata";
                    case ProblemKind.Structure: return "Pacchetto non riconosciuto";
                    case ProblemKind.Security: return "Pacchetto rifiutato per sicurezza";
                    case ProblemKind.Space: return "Spazio su disco insufficiente";
                    case ProblemKind.Busy: return "Operazione non possibile adesso";
                    case ProblemKind.Locked: return "Un file del port è in uso";
                    default: return "Aggiornamento non riuscito";
                }
            }
        }
    }

    public static class Sha256Text
    {
        static readonly Regex Hex64 = new Regex("(?<![0-9A-Fa-f])[0-9A-Fa-f]{64}(?![0-9A-Fa-f])");
        static readonly Regex HexRun = new Regex("[0-9A-Fa-f]{32,}");

        // The hash as people paste it: with spaces, line breaks, upper case, a "SHA256:" label,
        // a "hash  file.zip" line or PowerShell's Get-FileHash table. Exactly one SHA-256 must be in it.
        public static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new PackageException(ProblemKind.Integrity, "Inserisci l'hash SHA-256 pubblicato da chi distribuisce il pacchetto.");
            var found = Distinct(Hex64.Matches(text));
            if (found.Count == 0)
            {
                // A hash broken over lines or grouped with spaces: join hex characters separated only by blanks.
                var joined = Regex.Replace(text, @"(?<=[0-9A-Fa-f])[ \t\r\n]+(?=[0-9A-Fa-f])", "");
                found = Distinct(Hex64.Matches(joined));
                if (found.Count == 0)
                {
                    var run = HexRun.Match(joined);
                    if (run.Success && run.Length == 32) throw new PackageException(ProblemKind.Integrity, "Il codice inserito è un hash MD5 (32 caratteri): serve l'hash SHA-256, di 64 caratteri.");
                    if (run.Success && run.Length == 40) throw new PackageException(ProblemKind.Integrity, "Il codice inserito è un hash SHA-1 (40 caratteri): serve l'hash SHA-256, di 64 caratteri.");
                    if (run.Success && run.Length > 64) throw new PackageException(ProblemKind.Integrity, "Il codice inserito è più lungo di un hash SHA-256 (" + run.Length + " caratteri invece di 64): controlla di averlo copiato una volta sola.");
                    throw new PackageException(ProblemKind.Integrity, "Nel testo inserito non c'è un hash SHA-256: sono 64 caratteri tra 0-9 e a-f.");
                }
            }
            if (found.Count > 1) throw new PackageException(ProblemKind.Integrity, "Il testo contiene " + found.Count + " hash SHA-256 diversi: incolla solo quello del file ZIP che stai installando.");
            return found[0];
        }

        static List<string> Distinct(MatchCollection m) { return m.Cast<Match>().Select(x => x.Value.ToLowerInvariant()).Distinct().ToList(); }

        public static string OfFile(string path, Action<long, long> progress = null, CancellationToken ct = default(CancellationToken))
        {
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan))
            using (var h = SHA256.Create())
            {
                var buf = new byte[1 << 20]; long done = 0, total = s.Length; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    h.TransformBlock(buf, 0, n, null, 0); done += n;
                    progress?.Invoke(done, total);
                }
                h.TransformFinalBlock(buf, 0, 0);
                return ToHex(h.Hash);
            }
        }

        public static string ToHex(byte[] b) { var sb = new StringBuilder(b.Length * 2); foreach (var x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }

        public static bool Same(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= char.ToLowerInvariant(a[i]) ^ char.ToLowerInvariant(b[i]);
            return d == 0;
        }
    }

    // One entry of the archive, under its checked, normalised name ("folder/sub/file", never a leading or trailing slash).
    public sealed class ZipItem
    {
        public string Path; public bool IsDir; public long Length, Compressed; public ZipArchiveEntry Entry;
        public string Name => Path.Substring(Path.LastIndexOf('/') + 1);
        public string Parent => Path.Contains("/") ? Path.Substring(0, Path.LastIndexOf('/')) : "";
    }

    public sealed class ZipScan
    {
        public readonly List<ZipItem> Files = new List<ZipItem>();
        public readonly HashSet<string> Dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // every folder, explicit or implied
        public long TotalBytes;
        public bool HasFilesUnder(string dir) { var p = dir + "/"; return Files.Any(f => f.Path.StartsWith(p, StringComparison.OrdinalIgnoreCase)); }
    }

    // Files of an engine that never change in place may be shared between the installed version and the copies kept for
    // rollback (NTFS hard links): the data is on disk once. Programs (the launcher writes icons into them), settings and text
    // files are always real copies, so changing one never changes a kept version. Without link support everything is copied.
    public static class HardLinks
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string newFile, string existing, IntPtr security);
        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "link", SetLastError = true)]
        static extern int Link(string oldPath, string newPath);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct FileInfoByHandle { public uint Attributes; public long Created, Accessed, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out FileInfoByHandle info);

        static bool Windows => Environment.OSVersion.Platform == PlatformID.Win32NT;
        static readonly string[] Never = { ".exe", ".ini", ".cfg", ".conf", ".toml", ".json", ".xml", ".yaml", ".yml", ".txt", ".log", ".md", ".sha256", ".bat", ".cmd", ".ps1" };

        public static bool Linkable(string rel)
        {
            var name = Path.GetFileName(rel);
            return !Never.Any(x => name.EndsWith(x, StringComparison.OrdinalIgnoreCase)) && !InstallLayout.BinPreferences.Contains(name, StringComparer.OrdinalIgnoreCase);
        }

        public static bool TryLink(string existing, string newFile)
        {
            try { return Windows ? CreateHardLink(newFile, existing, IntPtr.Zero) : Link(existing, newFile) == 0; }
            catch { return false; }
        }

        // Whether a folder's volume takes hard links: tried once with a scratch file.
        public static bool Supported(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var a = Path.Combine(dir, ".link-" + Guid.NewGuid().ToString("N").Substring(0, 8)); var b = a + "-b";
                File.WriteAllText(a, "");
                try { return TryLink(a, b) && File.Exists(b); }
                finally { try { File.Delete(b); } catch { } try { File.Delete(a); } catch { } }
            }
            catch { return false; }
        }

        // The bytes a linked copy of a folder takes in another folder on the same volume.
        public static long CopyBytes(string from, string workDir)
        {
            if (!Directory.Exists(from)) return 0;
            bool links = Supported(workDir) && string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(workDir)), StringComparison.OrdinalIgnoreCase);
            return Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Where(f => !links || !Linkable(f.Substring(from.Length + 1))).Sum(f => new FileInfo(f).Length);
        }

        // The same data on disk has the same identity, whatever name it has; null where it cannot be read.
        public static string Identity(string path)
        {
            if (!Windows) return null;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    return GetFileInformationByHandle(fs.SafeFileHandle, out var i) ? i.Volume + ":" + i.IndexHigh + ":" + i.IndexLow : null;
            }
            catch { return null; }
        }
    }

    // A file written whole under another name, then put in place of the old one. ReplaceFile is refused by some drives
    // (exFAT or FAT32 sticks, some network shares) and by a file an antivirus holds for a moment: then a plain copy over it.
    public static class SafeWrite
    {
        public static void Commit(string tmp, string path)
        {
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            for (int i = 0; ; i++)
            {
                try { File.Replace(tmp, path, null); return; }
                catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException || e is PlatformNotSupportedException) && i < 3)
                {
                    try { File.Copy(tmp, path, true); File.Delete(tmp); return; }
                    catch (Exception) when (i < 2) { System.Threading.Thread.Sleep(150 * (i + 1)); }
                }
            }
        }
    }

    public static class SafeZip
    {
        public const int MaxEntries = 250000;
        public const long MaxTotalBytes = 64L << 30;      // nothing the engine ships comes close
        public const int MaxPathLength = 200;             // relative; leaves room for the install folder under MAX_PATH
        static readonly Regex Reserved = new Regex(@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]|conin\$|conout\$)(\..*)?$", RegexOptions.IgnoreCase);
        static readonly char[] Bad = { '<', '>', ':', '"', '|', '?', '*' };

        // Every entry checked before anything is extracted; the first unsafe one rejects the whole archive.
        public static ZipScan Scan(ZipArchive z)
        {
            var scan = new ZipScan();
            var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);   // path -> is a folder
            IReadOnlyCollection<ZipArchiveEntry> entries;
            try { entries = z.Entries; }
            catch (InvalidDataException e) { throw new PackageException(ProblemKind.Integrity, "L'archivio ZIP è danneggiato o incompleto (" + e.Message + "). Scaricalo di nuovo.", e); }
            // .NET Framework already refuses some illegal names (control characters, < > |) while reading the index.
            catch (ArgumentException e) { throw new PackageException(ProblemKind.Security, "L'archivio contiene nomi di file non validi per Windows: rifiutato.", e); }
            if (entries.Count > MaxEntries) throw new PackageException(ProblemKind.Security, "L'archivio contiene troppi elementi (" + entries.Count.ToString("N0") + "): non è un pacchetto del motore.");
            foreach (var e in entries)
            {
                string raw = e.FullName;
                bool dir = raw.EndsWith("/") || raw.EndsWith("\\");
                string path = Normalize(raw);
                if (path.Length == 0) continue;   // "./" or "/" alone: nothing to place
                if (IsLink(e)) throw Unsafe(raw, "è un collegamento simbolico o un punto di reparse");
                if (!dir)
                {
                    if (e.Length < 0 || e.CompressedLength < 0) throw Unsafe(raw, "dimensione non valida");
                    if (e.Length > (64L << 20) && e.Length / Math.Max(1, e.CompressedLength) > 1000) throw Unsafe(raw, "rapporto di compressione anomalo (possibile archivio malevolo)");
                    scan.TotalBytes += e.Length;
                    if (scan.TotalBytes > MaxTotalBytes) throw new PackageException(ProblemKind.Security, "L'archivio si espande oltre " + (MaxTotalBytes >> 30) + " GB: rifiutato.");
                }
                // Folders implied by the path: a file must never share its name with a folder.
                var parts = path.Split('/');
                for (int i = 1; i < parts.Length; i++)
                {
                    var d = string.Join("/", parts, 0, i);
                    bool isDir;
                    if (seen.TryGetValue(d, out isDir) && !isDir) throw Unsafe(raw, "\"" + d + "\" è sia un file sia una cartella");
                    seen[d] = true; scan.Dirs.Add(d);
                }
                bool prev;
                if (seen.TryGetValue(path, out prev))
                {
                    if (dir && prev) continue;   // a folder listed twice, or listed after its files: harmless
                    throw Unsafe(raw, prev || dir ? "un file e una cartella con lo stesso nome" : "file duplicato (anche solo per maiuscole e minuscole)");
                }
                seen[path] = dir;
                if (dir) scan.Dirs.Add(path);
                else scan.Files.Add(new ZipItem { Path = path, Length = e.Length, Compressed = e.CompressedLength, Entry = e });
            }
            return scan;
        }

        public static string Normalize(string raw)
        {
            if (raw.Any(c => c < 32 || c == 127)) throw Unsafe(raw, "contiene caratteri di controllo");
            var p = raw.Replace('\\', '/');
            if (p.StartsWith("/") || Regex.IsMatch(p, @"^[A-Za-z]:")) throw Unsafe(raw, "è un percorso assoluto");
            p = p.TrimEnd('/');
            if (p.StartsWith("./")) p = p.Substring(2);
            if (p.Length == 0 || p == ".") return "";
            var parts = p.Split('/');
            foreach (var s in parts)
            {
                if (s.Length == 0) throw Unsafe(raw, "contiene una cartella senza nome");
                if (s == "." || s == "..") throw Unsafe(raw, "esce dalla cartella di destinazione (path traversal)");
                if (s.IndexOfAny(Bad) >= 0) throw Unsafe(raw, "contiene caratteri non ammessi da Windows");
                if (s.EndsWith(".") || s.EndsWith(" ")) throw Unsafe(raw, "termina con un punto o uno spazio");
                if (Reserved.IsMatch(s)) throw Unsafe(raw, "usa un nome riservato di Windows");
            }
            if (p.Length > MaxPathLength) throw Unsafe(raw, "percorso troppo lungo");
            return p;
        }

        // Unix symlink (mode 0xA000 in the high word) or Windows reparse point (attribute 0x400 in the low word).
        static bool IsLink(ZipArchiveEntry e)
        {
            int a = e.ExternalAttributes;
            return ((a >> 16) & 0xF000) == 0xA000 || (a & 0x400) != 0;
        }

        static PackageException Unsafe(string name, string why) { return new PackageException(ProblemKind.Security, "Elemento non sicuro nell'archivio: \"" + name + "\" " + why + ". Il pacchetto non viene installato."); }

        // Writes one entry under root: the destination is checked again, the size may not exceed what the entry declares,
        // and the CRC-32 stored in the archive must match what was read.
        [ThreadStatic] static byte[] copyBuffer;
        public static void Extract(ZipItem item, string root, string relative, Action<long> wrote, CancellationToken ct)
        {
            string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(rootFull, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw Unsafe(item.Path, "verrebbe scritto fuori dalla cartella di destinazione");
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            uint crc = 0xFFFFFFFFu; long total = 0;
            try
            {
                // one buffer per thread for the whole archive, and no second one inside the FileStream: the writes are already
                // large, and a package of thousands of small files would otherwise allocate two megabytes for each of them
                var buf = copyBuffer ?? (copyBuffer = new byte[1 << 20]); int n;
                using (var src = item.Entry.Open())
                using (var dst = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, item.Length > (4 << 20) ? FileOptions.SequentialScan : FileOptions.None))
                {
                    if (item.Length > (4 << 20)) dst.SetLength(item.Length);   // the whole file reserved at once: less fragmentation for large files
                    long written = 0;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        total += n;
                        if (total > item.Length) throw new PackageException(ProblemKind.Security, "\"" + item.Path + "\" contiene più dati di quanti ne dichiara: archivio manomesso.");
                        crc = Crc32.Update(crc, buf, n);
                        dst.Write(buf, 0, n); written += n;
                        wrote?.Invoke(n);
                    }
                    if (dst.Length != written) dst.SetLength(written);
                }
            }
            catch (InvalidDataException e) { throw new PackageException(ProblemKind.Integrity, "\"" + item.Path + "\" è danneggiato nell'archivio (" + e.Message + "). Scarica di nuovo il pacchetto.", e); }
            if (total != item.Length) throw new PackageException(ProblemKind.Integrity, "\"" + item.Path + "\" è incompleto nell'archivio. Scarica di nuovo il pacchetto.");
            uint stored = Crc32.Of(item.Entry);
            if (stored != 0 && (crc ^ 0xFFFFFFFFu) != stored)
                throw new PackageException(ProblemKind.Integrity, "\"" + item.Path + "\" non supera il controllo CRC: l'archivio è danneggiato. Scarica di nuovo il pacchetto.");
        }

        // Whole archive into an empty folder, with every check of Scan and Extract (fix packages, source archives).
        public static void ExtractAll(string zip, string dest, CancellationToken ct = default(CancellationToken))
        {
            using (var z = PackageInstaller.OpenZip(zip))
            {
                var scan = Scan(z);
                Directory.CreateDirectory(dest);
                foreach (var d in scan.Dirs) Directory.CreateDirectory(Path.Combine(dest, d.Replace('/', Path.DirectorySeparatorChar)));
                foreach (var f in scan.Files) Extract(f, dest, f.Path, null, ct);
            }
        }

        public static bool IsUnder(string path, string dir)
        {
            var sep = Path.DirectorySeparatorChar.ToString();
            path = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + sep;
            dir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + sep;
            return path.StartsWith(dir, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static class Crc32
    {
        static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
        {
            uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; return c;
        }).ToArray();
        public static uint Update(uint crc, byte[] b, int n) { for (int i = 0; i < n; i++) crc = Table[(crc ^ b[i]) & 0xFF] ^ (crc >> 8); return crc; }

        // ZipArchiveEntry keeps the stored CRC in a private field on .NET Framework and in a public property on .NET.
        static readonly System.Reflection.PropertyInfo Prop = typeof(ZipArchiveEntry).GetProperty("Crc32");
        static readonly System.Reflection.FieldInfo Field = typeof(ZipArchiveEntry).GetField("_crc32", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        public static uint Of(ZipArchiveEntry e)
        {
            try
            {
                if (Prop != null) return Convert.ToUInt32(Prop.GetValue(e, null));
                if (Field != null) return Convert.ToUInt32(Field.GetValue(e));
            }
            catch { }
            return 0;
        }
    }

    // Where a package goes and what in that folder belongs to the user.
    public sealed class InstallLayout
    {
        public readonly string Root;
        public InstallLayout(string root) { Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar); }
        public Func<string, long> Free;   // free bytes on a path's disk; null: the real disk (tests give a smaller one)
        public string Bin => Path.Combine(Root, "bin");
        public string UserData => Path.Combine(Root, "UserData");
        public string Backups => Path.Combine(UserData, "backups");
        public string Updates => Path.Combine(UserData, "updates");
        public string OptionsIni => Path.Combine(Root, "options.ini");

        // Folders of bin\ that hold third-party add-ons the user put there: carried over to the new engine.
        public static readonly string[] KeepInBin = { "mfg", "ultrawide" };
        // Editable engine files live alongside its binaries.
        internal static readonly string[] BinPreferences = {
            "bindings.ini", "uw-options.ini", "extra-env.txt", "RTX40MFG-UI.ini", "RTX40MFG-UI-layout.ini"
        };
        // Top-level names a package never writes: the user's data and the launcher itself (updated from GitHub).
        public static readonly string[] Protected = { "UserData", "cache", "Game", "data", "saves", "Salvataggi", "Immagini", "GIMZZY Launcher.exe", "GIMZZY Updater.exe", "APPLICA-FIX.exe" };
        // Settings files at the top: kept as the user left them (options.ini gets only the keys it lacks).
        public static bool IsUserConfig(string rel)
        {
            if (rel.Contains("/")) return false;
            var ext = Path.GetExtension(rel).ToLowerInvariant();
            return ext == ".ini" || ext == ".cfg" || ext == ".json" || ext == ".toml" || rel.Equals("game-dir.txt", StringComparison.OrdinalIgnoreCase) || rel.Equals("cache-dir.txt", StringComparison.OrdinalIgnoreCase);
        }
    }

    // What the archive is and what installing it would do: shown to the user before anything changes.
    public sealed class PackagePlan
    {
        public string Zip, Sha256;
        public string RootPrefix;          // folder of the archive that maps to the install folder ("" = the archive's top)
        public string BinPrefix;           // folder whose contents become bin\
        public bool BinOnly;               // only the engine's files, no package files beside them
        public string Version, VersionSource, Build;
        public bool HasVersionIni;
        public List<string> Features = new List<string>();
        public List<string> Notes = new List<string>();
        public string NotesSource;
        public List<(ZipItem item, string rel)> BinFiles = new List<(ZipItem, string)>();
        public List<(ZipItem item, string rel)> RootFiles = new List<(ZipItem, string)>();
        public List<string> EmptyDirs = new List<string>();
        public List<(string path, string why)> Ignored = new List<(string, string)>();
        public List<string> Warnings = new List<string>();
        public long BinBytes, RootBytes;
        public bool HasAttribution;
        public string EngineName = "larp.exe";   // the engine's program, relative to bin\ (larp.exe for the GIMZZY family)
        public string DeclaredName;              // name/product/port in version.ini, when the package says what it is
        public bool IsUpdate;                    // incremental: applied over a copy of the installed version
        public List<string> Delete = new List<string>();   // files an incremental package removes, relative to bin\
        public string Container => string.IsNullOrEmpty(RootPrefix) ? null : RootPrefix.TrimEnd('/');
    }

    internal static class ReleaseNotes
    {
        internal const string V4ArchiveSha256 = "557515531dfead1b4f31aa9c9c2bbf890ce010276a8481dc8a60815eca576978";
        internal const string V4 = @"GIMZZY larp V4.0.0 - changelog (since 3.0.0)

NEW
- New F10 look with Settings, Misc, Controls and Extras pages
- Menu colour + your own background picture
- FPS cap up to 144 (above 60 not tested), texture cache cap
- Change every key in F10; right stick on I J K L
- Restart button
- F9 full / small / off
- First person (F6), native ultrawide
- Ray Reconstruction, HDR10, DLSS model choice
- DualSense haptics and triggers, optional intro video
- Settings export/import, send-logs, safe mode, save backups

FIXES
- Blocky shadows, reflections and lighting on NVIDIA
- Black/flickering objects, cloud and fade flicker
- Night outlines, water shaders, foam ring
- Less DLSS frame gen ghosting; retries when stuck
- Speckle filter is back
- Shift only sprints while moving; new default keys
- One bad line in bindings.ini no longer breaks the keyboard

SPEED AND MEMORY
- All shaders made first time; later starts only the ones you used
- Fewer hitches, faster texture loading, less memory kept

OTHER
- Weather fix on by default. It can move your save's season FORWARD: back up saves!
- Launcher explains crash codes and offers to zip the log
- AMD/Intel detection with FSR (not tried on that hardware)

KNOWN ISSUES
- First start takes many minutes (shader compile)
- Shop interiors can flicker (FIXED IN V5)
- Frame gen can stop mid-session; no start at 3440x1440";
    }

    public static class PackageInspector
    {
        static readonly string[] Junk = { "__MACOSX", ".DS_Store", "Thumbs.db", "desktop.ini" };
        static readonly string[] GameExt = { ".rpf", ".xvd", ".xvc", ".ttpf", ".msixvc" };
        static readonly string[] GameNames = { "game_scarlett_master.exe", "MicrosoftGame.Config" };
        static readonly string[] NoteFiles = { "CHANGES.txt", "CHANGELOG.md", "CHANGELOG.txt", "NOVITA.txt", "NOVITÀ.txt", "NEWS.txt", "RELEASE-NOTES.txt", "PACKAGE-README.txt" };

        static bool IsJunk(string path) { return path.Split('/').Any(s => Junk.Contains(s, StringComparer.OrdinalIgnoreCase)); }

        // Programs that are never a port's engine: installers, runtimes, crash reporters, tools, this launcher.
        static readonly Regex NotEngine = new Regex(@"^(unins.*|.*setup.*|.*install.*|vc_?redist.*|dxsetup|dxwebsetup|crashpad.*|.*crash.?handler.*|.*crash.?report.*|7za?|.*updater.*|.*uninstall.*|applica-fix|gimzzy launcher|dotnet.*|ndp.*|python.*|pythonw|cmd|powershell|notepad.*)\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        public static bool IsTool(string fileName) { return NotEngine.IsMatch(fileName); }
        static List<ZipItem> EngineCandidates(ZipScan scan)
        {
            var list = new List<ZipItem>();
            foreach (var f in scan.Files)
            {
                if (IsJunk(f.Path) || !f.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || NotEngine.IsMatch(f.Name)) continue;
                if (f.Length < 1024 || f.Length > (512L << 20)) continue;
                var head = new byte[2];
                using (var st = f.Entry.Open()) if (st.Read(head, 0, 2) != 2 || head[0] != 'M' || head[1] != 'Z') continue;
                list.Add(f);
            }
            // a program in a folder named bin is the engine of a full package: others beside the package's top are its tools
            var inBin = list.Where(f => Last(f.Parent).Equals("bin", StringComparison.OrdinalIgnoreCase)).ToList();
            if (inBin.Count > 0) list = inBin;
            if (list.Count > 1) { int d = list.Min(f => Depth(f.Path)); list = list.Where(f => Depth(f.Path) == d).ToList(); }
            return list;
        }

        // Program names the port profiles look for (larp.exe and any a profile adds): preferred to an unknown executable.
        public static readonly List<string> KnownEngines = new List<string> { "larp.exe" };

        // updateOf: the engine of the installed port an incremental package is meant for. Such a package may carry only the
        // files that changed, without the engine's program; its files go over a copy of the installed version.
        public static PackagePlan Inspect(string zipPath, ZipScan scan, string preferredEngine = null, string updateOf = null)
        {
            var plan = new PackagePlan { Zip = zipPath };
            foreach (var f in scan.Files)
            {
                var ext = Path.GetExtension(f.Name).ToLowerInvariant();
                if (GameExt.Contains(ext) || GameNames.Contains(f.Name, StringComparer.OrdinalIgnoreCase))
                    throw new PackageException(ProblemKind.Security, "Il pacchetto contiene file di gioco (" + f.Path + "): il launcher installa solo il motore, mai contenuti di gioco.");
            }

            // The engine: larp.exe, or for other ports the one program that is not an installer, a runtime or a tool. In a folder
            // named bin it marks a full package; anywhere else, the contents of bin\. More than one candidate: the user chooses.
            // updateOf comes only with a package that declares itself an update, or has no engine: it goes over the installed
            // version even when it brings a new engine program, so the files it does not carry stay
            if (updateOf != null && string.IsNullOrEmpty(preferredEngine))
                return InspectUpdate(plan, scan, updateOf);
            var engines = scan.Files.Where(f => !IsJunk(f.Path) && KnownEngines.Contains(f.Name, StringComparer.OrdinalIgnoreCase)).ToList();
            if (!string.IsNullOrEmpty(preferredEngine))
            {
                engines = scan.Files.Where(f => !IsJunk(f.Path) && f.Path.Equals(preferredEngine, StringComparison.OrdinalIgnoreCase)).ToList();
                if (engines.Count == 0) throw new PackageException(ProblemKind.Structure, "Nell'archivio non c'è più " + preferredEngine + ": selezionalo di nuovo.");
            }
            if (engines.Count == 0)
            {
                var programs = EngineCandidates(scan);
                if (programs.Count == 0)
                    throw new PackageException(ProblemKind.Structure, "Nell'archivio non c'è un programma che possa essere il motore di un port (né larp.exe né un altro eseguibile). Controlla di aver scelto il file giusto: lo ZIP originale del port, non estratto né ricompresso.");
                if (programs.Count > 1)
                    throw new PackageException(ProblemKind.Structure, "L'archivio contiene più programmi (" + string.Join(", ", programs.Select(f => f.Path)) + "): indica quale avvia il gioco.") { EngineCandidates = programs.Select(f => f.Path).ToList() };
                engines = programs;
            }
            var inBin = engines.Where(f => Last(f.Parent).Equals("bin", StringComparison.OrdinalIgnoreCase)).ToList();
            var pool = inBin.Count > 0 ? inBin : engines;
            int depth = pool.Min(f => Depth(f.Path));
            var top = pool.Where(f => Depth(f.Path) == depth).ToList();
            if (top.Count > 1)
                throw new PackageException(ProblemKind.Structure, "L'archivio contiene più copie del motore allo stesso livello (" + string.Join(", ", top.Select(f => f.Path)) + "): indica quale installare.") { EngineCandidates = top.Select(f => f.Path).ToList() };
            var engine = top[0];
            plan.EngineName = engine.Name;
            plan.BinPrefix = engine.Parent.Length == 0 ? "" : engine.Parent + "/";
            if (inBin.Count > 0)
            {
                plan.RootPrefix = engine.Parent.Contains("/") ? engine.Parent.Substring(0, engine.Parent.LastIndexOf('/') + 1) : "";
            }
            else { plan.BinOnly = true; plan.RootPrefix = null; }
            if (engines.Count > 1) plan.Warnings.Add("L'archivio contiene altre copie di " + engine.Name + ", che non vengono installate: " + string.Join(", ", engines.Where(e => e != engine).Select(e => e.Path)) + ".");

            Classify(plan, scan);
            CheckEngine(plan, engine);
            using (var stream = engine.Entry.Open()) ReadVersion(plan, scan, EmbeddedVersion(stream));
            ReadNotes(plan, scan);
            if (plan.Notes.Count > 0 && plan.Version != null && plan.Notes[0].StartsWith("GIMZZY", StringComparison.OrdinalIgnoreCase))
            {
                var noteVersion = NameVersionIn(plan.Notes[0]);
                if (noteVersion != null && Semver.Compare(noteVersion, plan.Version) != 0)
                    plan.Warnings.Add("Le note incluse nel pacchetto sono intestate alla versione " + noteVersion + ".");
            }
            return plan;
        }

        // An incremental package: its bin folder (or, without one, everything in it) goes over the installed engine.
        static PackagePlan InspectUpdate(PackagePlan plan, ZipScan scan, string engineName)
        {
            plan.IsUpdate = true;
            plan.EngineName = engineName;
            var files = scan.Files.Where(f => !IsJunk(f.Path)).ToList();
            if (files.Count == 0) throw new PackageException(ProblemKind.Structure, "L'archivio è vuoto.");
            var binDirs = scan.Dirs.Where(d => Last(d).Equals("bin", StringComparison.OrdinalIgnoreCase)).OrderBy(Depth).ToList();
            if (binDirs.Count > 0)
            {
                var bin = binDirs[0];
                plan.BinPrefix = bin + "/";
                plan.RootPrefix = bin.Contains("/") ? bin.Substring(0, bin.LastIndexOf('/') + 1) : "";
            }
            else
            {
                // one folder around everything is a container, not part of the engine's layout
                var tops = files.Select(f => f.Path.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                plan.BinPrefix = tops.Count == 1 && files.All(f => f.Path.Contains("/")) ? tops[0] + "/" : "";
                plan.BinOnly = true; plan.RootPrefix = null;
            }
            Classify(plan, scan);
            plan.BinFiles.RemoveAll(f => f.rel.Equals("port.json", StringComparison.OrdinalIgnoreCase));
            if (plan.BinFiles.Count == 0 && plan.RootFiles.Count == 0) throw new PackageException(ProblemKind.Structure, "L'aggiornamento non contiene file del motore.");
            ReadVersion(plan, scan, null);
            ReadNotes(plan, scan);
            return plan;
        }

        static void Classify(PackagePlan plan, ZipScan scan)
        {
            foreach (var f in scan.Files)
            {
                if (IsJunk(f.Path)) { plan.Ignored.Add((f.Path, "file di sistema di un altro computer")); continue; }
                if (f.Path.StartsWith(plan.BinPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = f.Path.Substring(plan.BinPrefix.Length);
                    plan.BinFiles.Add((f, rel)); plan.BinBytes += f.Length; continue;
                }
                if (plan.RootPrefix == null) { plan.Ignored.Add((f.Path, "fuori dalla cartella del motore")); continue; }
                if (!f.Path.StartsWith(plan.RootPrefix, StringComparison.OrdinalIgnoreCase)) { plan.Ignored.Add((f.Path, "fuori dalla cartella del pacchetto")); continue; }
                var r = f.Path.Substring(plan.RootPrefix.Length);
                var first = r.Split('/')[0];
                if (LayoutProtected(first)) { plan.Ignored.Add((f.Path, ProtectedWhy(first))); continue; }
                plan.RootFiles.Add((f, r)); plan.RootBytes += f.Length;
            }
            // Empty folders are part of the package's shape: created, never a reason to refuse it.
            foreach (var d in scan.Dirs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (scan.HasFilesUnder(d) || IsJunk(d)) continue;
                if (d.StartsWith(plan.BinPrefix, StringComparison.OrdinalIgnoreCase))
                    plan.EmptyDirs.Add("bin/" + d.Substring(plan.BinPrefix.Length));
                else if (plan.RootPrefix != null && d.StartsWith(plan.RootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var rel = d.Substring(plan.RootPrefix.Length);
                    if (!LayoutProtected(rel.Split('/')[0])) plan.EmptyDirs.Add(rel);
                }
                else plan.Ignored.Add((d, "cartella vuota fuori dalla cartella del pacchetto"));
            }
        }

        static bool LayoutProtected(string first) { return InstallLayout.Protected.Contains(first, StringComparer.OrdinalIgnoreCase); }
        static string ProtectedWhy(string first)
        {
            if (first.Equals("UserData", StringComparison.OrdinalIgnoreCase)) return "dati dell'utente: mai sovrascritti da un pacchetto";
            if (first.Equals("cache", StringComparison.OrdinalIgnoreCase)) return "cache degli shader dell'utente: conservata";
            if (first.Equals("Game", StringComparison.OrdinalIgnoreCase)) return "cartella dei contenuti dell'utente: non toccata";
            return "il launcher si aggiorna da solo da GitHub, non dai pacchetti del motore";
        }
        static string Last(string dir) { return dir.Contains("/") ? dir.Substring(dir.LastIndexOf('/') + 1) : dir; }
        static int Depth(string p) { return p.Count(c => c == '/'); }

        static string ReadText(ZipItem f, int max = 64 * 1024)
        {
            using (var s = f.Entry.Open()) using (var r = new StreamReader(s, Encoding.UTF8, true))
            {
                var buf = new char[max]; int n = r.ReadBlock(buf, 0, max); return new string(buf, 0, n);
            }
        }
        static ZipItem Find(PackagePlan plan, ZipScan scan, string relToRoot, bool inBin)
        {
            string prefix = inBin ? plan.BinPrefix : plan.RootPrefix;
            if (prefix == null) return null;
            return scan.Files.FirstOrDefault(f => f.Path.Equals(prefix + relToRoot, StringComparison.OrdinalIgnoreCase));
        }

        // The version from what the package says about itself first, its folder and file name last.
        static readonly string ReleaseNumber = @"[0-9]{1,8}(?:\.[0-9]{1,8}){1,3}(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?(?:\+[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?";

        static readonly Regex[] EngineMarkers = {
            new Regex(@"GIMZZY-FIXES/1;[ -~]{0,4000};END", RegexOptions.CultureInvariant),
            new Regex(@"GIMZZY ?v(" + ReleaseNumber + @")(?![0-9.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new Regex(@"GimzzyLarpSrcV(" + ReleaseNumber + @")[\\/]crates[\\/]larp(?:-core)?(?=[\\/]|[^ -~])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
        };

        // Read build markers as text. No executable is loaded or run.
        public static string EmbeddedVersion(Stream stream)
        {
            var v = new VersionMarkers();
            foreach (var chunk in ExeText.Chunks(stream)) v.Read(chunk);
            return v.Result;
        }

        // The markers are text: they are looked for in the program's printable runs only (see ExeText), a fraction of its bytes.
        public sealed class VersionMarkers
        {
            readonly HashSet<string>[] versions = EngineMarkers.Select(_ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)).ToArray();
            public void Read(string chunk)
            {
                for (int i = 0; i < EngineMarkers.Length; i++)
                    foreach (Match match in EngineMarkers[i].Matches(chunk))
                    {
                        var value = i == 0 ? Regex.Match(match.Value, @";ver=([^;]+);").Groups[1].Value : match.Groups[1].Value;
                        var declared = Semver.Normalize(value);
                        if (declared != null) versions[i].Add(declared);
                    }
            }
            public string Result => versions.Where(set => set.Count == 1).Select(set => set.Single()).FirstOrDefault();
        }

        // The version in the engine program's own Windows resources (ProductVersion, then FileVersion): the
        // last source tried, when manifest, version.ini and the file name declare nothing. Read from the file
        // on disk, never by running it; on a system without those resources (the Linux tests) it degrades to
        // null instead of failing. Empty and all-zero values declare nothing and are never invented into one.
        public static string PeVersion(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            try
            {
                var info = FileVersionInfo.GetVersionInfo(file);
                return NormalizePeVersion(info.ProductVersion) ?? NormalizePeVersion(info.FileVersion);
            }
            catch { return null; }
        }

        public static string NormalizePeVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var first = raw.Trim().Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            var v = Semver.Normalize(first);
            if (v == null) return null;
            var core = v.Split('-', '+')[0];
            return core.Split('.').All(x => x.TrimStart('0').Length == 0) ? null : v;
        }

        // "4.0.4-UPDATE", "1.2.0-win64-full", "2.0-nvidia-hotfix": the kind of package, the platform and the card
        // written after a version in a name are not part of it. A word that is none of those ("-DLSS-3.5") is not
        // swallowed into the version either: the version ends before it.
        static readonly string[] NameSuffixWords = { "full", "update", "upd", "light", "lite", "win", "windows", "win64", "win32", "windows64", "windows32",
            "x64", "x86", "amd64", "portable", "release", "setup", "pkg", "package", "port", "build", "nvidia", "amd", "intel", "radeon", "arc",
            "hotfix", "final", "finale", "stable", "gpu", "edition", "dlss", "fsr", "xess" };
        static bool IsNameSuffix(string seg) =>
            seg.Split('.').All(x => NameSuffixWords.Contains(x, StringComparer.OrdinalIgnoreCase) || Regex.IsMatch(x, @"\A[0-9a-fA-F]{8}\z"));
        static bool IsPrerelease(string seg) =>
            Regex.IsMatch(seg.Split('.')[0], @"\A(alpha|beta|rc|pre|preview|dev|nightly|snapshot|ea)[0-9]*\z", RegexOptions.IgnoreCase);
        // Words whose number is a feature or a system, never the port's version: "DLSS 3.5", "Windows 11", "RTX 4070".
        static readonly string[] NotVersionWords = { "dlss", "fsr", "xess", "windows", "win", "rtx", "gtx", "rx", "directx", "dx", "vulkan", "opengl", "hdr" };
        static string WordBefore(string text, int at)
        {
            var head = text.Substring(0, at).TrimEnd('-', '_', ' ', '.', '+');
            var m = Regex.Match(head, @"([0-9A-Za-z]+)\z");
            return m.Success ? m.Groups[1].Value : "";
        }

        // The version a folder or file name carries: "GIMZZY V5", "v5", "Port-5", "1.2.3.4" (never truncated),
        // "4.0.4-UPDATE" and "1.2.0-win64-full" without their suffixes, a trailing 8-hex-digit tag dropped.
        // A bare number needs its "v" or a clear separator and nothing after it but known suffixes, so a number
        // that is part of a name ("LarpCity 2 port" is a version, "DLSS 3" is not) is not mistaken for one.
        internal static string NameVersionIn(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            foreach (Match m in Regex.Matches(text, @"(?i)(?<![0-9a-z.])v?(\d{1,4}(?:\.\d{1,6}){1,3})(?![0-9]|\.[0-9])"))
            {
                if (NotVersionWords.Contains(WordBefore(text, m.Index), StringComparer.OrdinalIgnoreCase)) continue;
                return WithNameSuffix(text, m.Index + m.Length, m.Groups[1].Value);
            }
            foreach (Match m in Regex.Matches(text, @"(?i)(?<![0-9a-z])v(\d{1,3})(?![0-9a-z]|\.[0-9])"))
            {
                if (NotVersionWords.Contains(WordBefore(text, m.Index), StringComparer.OrdinalIgnoreCase)) continue;
                return WithNameSuffix(text, m.Index + m.Length, m.Groups[1].Value);
            }
            foreach (Match m in Regex.Matches(text, @"[-_ ]+(\d{1,3})(?![0-9A-Za-z]|\.[0-9])"))
            {
                var before = WordBefore(text, m.Index);
                if (before.Length == 0 || !before.Any(char.IsLetter) || NotVersionWords.Contains(before, StringComparer.OrdinalIgnoreCase)) continue;
                var rest = text.Substring(m.Index + m.Length);
                if (rest.Length > 0 && !Regex.IsMatch(rest, @"\A[-_ ]+([0-9A-Za-z]+(?:[-_ .][0-9A-Za-z]+)*)\z")) continue;
                if (rest.Length > 0 && !rest.Split(new[] { '-', '_', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries)
                        .All(x => IsNameSuffix(x) || IsPrerelease(x) || Regex.IsMatch(x, @"\A[0-9]+\z"))) continue;
                return WithNameSuffix(text, m.Index + m.Length, m.Groups[1].Value);
            }
            return null;
        }

        // Keeps a pre-release label ("1.2.0-beta.1"), drops the known suffixes after the version, and stops at
        // any other word instead of ingesting it (and the number after it) into the version.
        static string WithNameSuffix(string text, int at, string core)
        {
            var result = core;
            int i = at;
            while (i < text.Length && (text[i] == '-' || text[i] == '+'))
            {
                var m = Regex.Match(text.Substring(i + 1), @"\A[0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*");
                if (!m.Success) break;
                if (IsNameSuffix(m.Value)) { i += 1 + m.Length; continue; }
                if (IsPrerelease(m.Value)) { result += text[i] + m.Value; i += 1 + m.Length; continue; }
                break;
            }
            return result;
        }

        // version.ini as packages write it: the key in any case ("Version=", "VERSION="), the value optionally
        // quoted. A value that is not a version ("sconosciuta", "?") reads as no version at all.
        public static string IniVersion(string text)
        {
            var raw = IniRawVersion(text);
            return raw == null ? null : Semver.Normalize(raw);
        }
        public static string IniRawVersion(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var m = Regex.Match(text, @"(?im)^\s*version\s*=\s*[""']?([^""'\s;#]+)[""']?");
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        static void ReadVersion(PackagePlan plan, ZipScan scan, string engineVersion)
        {
            var found = new List<(string v, string from)>();
            // bin\version.ini first, then the version.ini beside bin\ at the package's top: both declare the version
            var inis = new List<(ZipItem f, string from)>();
            var binIni = Find(plan, scan, "version.ini", true);
            if (binIni != null) inis.Add((binIni, "bin\\version.ini"));
            var rootIni = Find(plan, scan, "version.ini", false);
            if (rootIni != null && rootIni != binIni) inis.Add((rootIni, "version.ini"));
            foreach (var (vi, from) in inis)
            {
                plan.HasVersionIni = true;
                var t = ReadText(vi);
                var v = IniVersion(t);
                if (v != null) found.Add((v, from));
                var b = Regex.Match(t, @"(?im)^\s*build\s*=\s*(.+?)\s*$"); if (b.Success && plan.Build == null) plan.Build = b.Groups[1].Value;
                var nm = Regex.Match(t, @"(?im)^\s*(?:name|product|port)\s*=\s*([^;#\r\n]+?)\s*$");
                if (nm.Success && plan.DeclaredName == null) plan.DeclaredName = nm.Groups[1].Value;
                var fm = Regex.Match(t, @"(?im)^\s*features\s*=\s*(.+?)\s*$");
                if (fm.Success && plan.Features.Count == 0) plan.Features = fm.Groups[1].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            }
            foreach (var name in new[] { "VERSION", "VERSION.txt", "version.txt" })
            {
                var f = Find(plan, scan, name, false) ?? Find(plan, scan, name, true);
                if (f == null) continue;
                var text = ReadText(f, 256);
                var v = Semver.Normalize(text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0)) ?? NameVersionIn(text);
                if (v != null) { found.Add((v, name)); break; }
            }
            if (engineVersion != null) found.Add((engineVersion, "metadati di bin\\" + plan.EngineName));
            if (!string.IsNullOrEmpty(plan.Container))
            {
                var v = NameVersionIn(Last(plan.Container)); if (v != null) found.Add((v, "cartella \"" + Last(plan.Container) + "\""));
            }
            var zipVersion = NameVersionIn(Path.GetFileNameWithoutExtension(plan.Zip ?? ""));
            if (zipVersion != null) found.Add((zipVersion, "nome del file"));
            if (found.Count == 0) { plan.Warnings.Add("Il pacchetto non dichiara la sua versione (né port.json, né version.ini, né il nome del file): viene installato senza versione dichiarata."); return; }
            plan.Version = found[0].v; plan.VersionSource = found[0].from;
            var other = found.Skip(1).Where(f => Semver.Compare(f.v, plan.Version) != 0).ToList();
            if (other.Count > 0) plan.Warnings.Add("La versione " + plan.Version + " (" + plan.VersionSource + ") non coincide con " + string.Join(", ", other.Select(o => o.v + " (" + o.from + ")")) + ": vale quella dichiarata dal pacchetto.");
        }

        static void ReadNotes(PackagePlan plan, ZipScan scan)
        {
            foreach (var n in NoteFiles)
            {
                var f = Find(plan, scan, n, false) ?? Find(plan, scan, n, true);
                if (f == null) continue;
                var lines = ReadText(f, 16 * 1024).Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).ToList();
                while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
                plan.Notes = lines.Take(60).ToList(); plan.NotesSource = n;
                if (lines.Count > 60) plan.Notes.Add("…");
                return;
            }
        }

        static void CheckEngine(PackagePlan plan, ZipItem engine)
        {
            if (engine.Length < 1024 || engine.Length > (512L << 20)) throw new PackageException(ProblemKind.Structure, engine.Name + " nel pacchetto ha una dimensione non valida (" + engine.Length + " byte).");
            var head = new byte[2];
            using (var s = engine.Entry.Open()) if (s.Read(head, 0, 2) != 2 || head[0] != 'M' || head[1] != 'Z')
                throw new PackageException(ProblemKind.Structure, engine.Name + " nel pacchetto non è un eseguibile Windows valido.");
            plan.HasAttribution = Contains(engine, Encoding.ASCII.GetBytes("GIMZZY build"));
            if (!plan.HasAttribution && plan.EngineName.Equals("larp.exe", StringComparison.OrdinalIgnoreCase)) plan.Warnings.Add("larp.exe non contiene l'attribuzione \"GIMZZY build\": potrebbe essere un'altra build del motore.");
        }

        static bool Contains(ZipItem f, byte[] needle)
        {
            using (var s = f.Entry.Open())
            {
                var buf = new byte[(1 << 20) + needle.Length]; int keep = 0, n;
                while ((n = s.Read(buf, keep, buf.Length - keep)) > 0)
                {
                    int len = keep + n;
                    for (int i = 0; i + needle.Length <= len; i++)
                    {
                        int j = 0; while (j < needle.Length && buf[i + j] == needle[j]) j++;
                        if (j == needle.Length) return true;
                    }
                    keep = Math.Min(needle.Length - 1, len);
                    Buffer.BlockCopy(buf, len - keep, buf, 0, keep);
                }
            }
            return false;
        }
    }

    // Versions as packages write them: 3, 3.0, 3.0.0, 3.0.0-beta; numbers compared as numbers, a pre-release before its release.
    public static class Semver
    {
        // A version as declared by a package (port.json, version.ini): trimmed, optional quotes and "v" prefix,
        // one to four numeric parts ("5", "v5", "2.1.0", "1.2.3.4"), an optional pre-release/build label.
        // Anything else ("2.1abc", "sconosciuta", "?") is not a version: null, never a dirty value downstream.
        static readonly Regex Declared = new Regex(@"\Av?([0-9]{1,8}(?:\.[0-9]{1,8}){0,3}(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?(?:\+[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?)\z", RegexOptions.IgnoreCase);
        public static string Normalize(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            var t = v.Trim().Trim('"', '\'').Trim();
            var m = Declared.Match(t);
            return m.Success ? m.Groups[1].Value : null;
        }

        public static int Compare(string a, string b)
        {
            Func<string, (long[] n, string pre)> parse = s =>
            {
                s = (s ?? "0").Trim().TrimStart('v', 'V');
                int plus = s.IndexOf('+'); if (plus >= 0) s = s.Substring(0, plus);
                int dash = s.IndexOf('-'); string pre = dash >= 0 ? s.Substring(dash + 1) : null; if (dash >= 0) s = s.Substring(0, dash);
                var n = s.Split('.').Select(x => { long v; long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out v); return v; }).ToArray();
                return (n, pre);
            };
            var pa = parse(a); var pb = parse(b);
            for (int i = 0; i < Math.Max(pa.n.Length, pb.n.Length); i++)
            {
                long x = i < pa.n.Length ? pa.n[i] : 0, y = i < pb.n.Length ? pb.n[i] : 0;
                if (x != y) return x.CompareTo(y);
            }
            if (pa.pre == pb.pre) return 0;
            if (pa.pre == null) return 1;
            if (pb.pre == null) return -1;
            return Pre(pa.pre, pb.pre);
        }

        // pre-release labels part by part, numbers as numbers: beta.2 comes before beta.10, and a shorter label first
        static int Pre(string a, string b)
        {
            var x = a.Split('.'); var y = b.Split('.');
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                bool nx = long.TryParse(x[i], NumberStyles.None, CultureInfo.InvariantCulture, out var vx), ny = long.TryParse(y[i], NumberStyles.None, CultureInfo.InvariantCulture, out var vy);
                int c = nx && ny ? vx.CompareTo(vy) : nx ? -1 : ny ? 1 : string.CompareOrdinal(x[i].ToLowerInvariant(), y[i].ToLowerInvariant());
                if (c != 0) return c < 0 ? -1 : 1;
            }
            return x.Length.CompareTo(y.Length);
        }
    }

    public sealed class InstallProgress
    {
        public string Step; public long Done, Total;
        public InstallProgress(string step, long done = 0, long total = 0) { Step = step; Done = done; Total = total; }
    }

    public sealed class InstallResult
    {
        public string BackupDir, Version, PreviousVersion;
        public int BinFiles, RootFiles, EmptyDirs;
        public List<string> KeptUserFiles = new List<string>();
        public List<string> AddedOptions = new List<string>();
    }

    // The install itself: one transaction. Nothing in the install folder changes until the whole archive has been
    // extracted and checked in a staging folder on the same drive; then bin\ is swapped by renaming, the package's other
    // files are written with a copy of what they replace, and any failure puts everything back as it was.
    public static class PackageInstaller
    {
        public static PackagePlan Prepare(string zip, ZipArchive z, string verifiedSha256 = null, string preferredEngine = null, string updateOf = null)
        {
            var plan = PackageInspector.Inspect(zip, SafeZip.Scan(z), preferredEngine, updateOf);
            plan.Sha256 = verifiedSha256;
            if (Sha256Text.Same(verifiedSha256, ReleaseNotes.V4ArchiveSha256))
            {
                plan.Notes = ReleaseNotes.V4.Split('\n').ToList();
                plan.NotesSource = "changelog pubblicato con lo ZIP verificato";
                plan.Warnings.RemoveAll(warning => warning.StartsWith("Le note incluse nel pacchetto", StringComparison.Ordinal));
            }
            return plan;
        }

        public static InstallResult Install(string zip, string expectedSha256, InstallLayout L, Func<bool> engineRunning,
            Action<InstallProgress> progress = null, Func<PackagePlan, string> veto = null, Action<string> log = null, CancellationToken ct = default(CancellationToken),
            string preferredEngine = null, string updateOf = null)
        {
            log = log ?? (s => { });
            progress = progress ?? (p => { });
            using (var guard = InstallLock.Take(L.Root))
            {
                Recover(L, log);
                if (!File.Exists(zip)) throw new PackageException(ProblemKind.Structure, "Il file " + Path.GetFileName(zip) + " non esiste più.");
                // 1. Integrity of the archive exactly as downloaded, before reading anything from it.
                var expected = Sha256Text.Normalize(expectedSha256);
                progress(new InstallProgress("Verifica integrità"));
                var actual = Sha256Text.OfFile(zip, (d, t) => progress(new InstallProgress("Verifica integrità", d, t)), ct);
                if (!Sha256Text.Same(actual, expected))
                    throw new PackageException(ProblemKind.Integrity, "L'hash SHA-256 del file non è quello pubblicato: il file è diverso dall'originale (scaricato male, modificato o ricompresso). Non è stato installato nulla.\n\nAtteso:    " + expected + "\nCalcolato: " + actual);
                log("package hash ok " + actual + " " + Path.GetFileName(zip));

                using (var z = OpenZip(zip))
                {
                    var plan = Prepare(zip, z, actual, preferredEngine, updateOf);
                    var no = veto?.Invoke(plan);
                    if (no != null) throw new PackageException(ProblemKind.Structure, no);
                    if (engineRunning != null && engineRunning()) throw new PackageException(ProblemKind.Busy, "Il gioco è in esecuzione: chiudilo, poi installa il pacchetto.");
                    return Apply(plan, L, progress, log, ct);
                }
            }
        }

        public static ZipArchive OpenZip(string zip)
        {
            try { return ZipFile.OpenRead(zip); }
            catch (InvalidDataException e) { throw new PackageException(ProblemKind.Integrity, "Il file non è un archivio ZIP valido o è incompleto (" + e.Message + ").", e); }
            catch (ArgumentException e) { throw new PackageException(ProblemKind.Security, "L'archivio contiene nomi di file non validi per Windows: rifiutato.", e); }
        }

        static InstallResult Apply(PackagePlan plan, InstallLayout L, Action<InstallProgress> progress, Action<string> log, CancellationToken ct)
        {
            // 1b. Every file the update replaces must be free: one held by the game, an antivirus or Explorer is waited for, then
            // the update stops here, before anything changes.
            var replaced = plan.RootFiles.Select(f => Path.Combine(L.Root, f.rel.Replace('/', Path.DirectorySeparatorChar))).Where(File.Exists).ToList();
            progress(new InstallProgress("Controllo dei file in uso"));
            try { FileLocks.WaitFree(new[] { L.Bin }.Concat(replaced), ct); }
            catch (FileHeldException h)
            {
                log("held before install: " + h.Message);
                throw new PackageException(ProblemKind.Locked, "Aggiornamento non avviato: " + h.Describe(L.Root) + ". Il launcher ha riprovato per " + (int)FileLocks.Patience.TotalSeconds +
                    " secondi.\n\nNon è stato modificato nulla. Chiudi il gioco o il programma indicato, oppure attendi che l'antivirus finisca la scansione, poi riprova.", h);
            }
            var result = new InstallResult { Version = plan.Version ?? "sconosciuta", PreviousVersion = InstalledVersion(L) };
            Directory.CreateDirectory(L.Updates); Directory.CreateDirectory(L.Backups);
            CheckWritable(L.Root);
            // an incremental update copies the installed version first: only what cannot be linked takes new space
            long baseBytes = plan.IsUpdate ? HardLinks.CopyBytes(L.Bin, L.Updates) : 0;
            if (plan.IsUpdate && !File.Exists(Path.Combine(L.Bin, plan.EngineName)))
                throw new PackageException(ProblemKind.Structure, "L'aggiornamento incrementale va applicato a un port installato: in questa cartella non c'è bin\\" + plan.EngineName + ".");
            long need = baseBytes + plan.BinBytes + plan.RootBytes + (256L << 20);
            long free = L.Free != null ? L.Free(L.Root) : FreeBytes(L.Root);
            if (free >= 0 && free < need) throw new PackageException(ProblemKind.Space, "Servono " + Size(need) + " liberi sul disco del launcher, ce ne sono " + Size(free) + ". Libera spazio e riprova: non è stato modificato nulla.");

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var staging = Path.Combine(L.Updates, "staging-" + stamp);
            var backup = Path.Combine(L.Backups, Safe(result.PreviousVersion) + "_" + stamp);
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            try
            {
                // 2. Everything extracted and checked away from the install.
                long total = plan.BinBytes + plan.RootBytes, done = 0;
                Action<long> wrote = n => { done += n; progress(new InstallProgress("Estrazione", done, total)); };
                if (plan.IsUpdate)
                {
                    // an incremental package goes over a copy of the installed version, never over the version itself
                    progress(new InstallProgress("Copia della versione installata"));
                    CopyDir(L.Bin, Path.Combine(staging, "bin"), link: true);
                    ct.ThrowIfCancellationRequested();
                }
                foreach (var f in plan.BinFiles)
                {
                    // over the copy of an installed version: the file the update replaces leaves first (extraction never overwrites)
                    if (plan.IsUpdate) { var old = Path.Combine(staging, "bin", f.rel.Replace('/', Path.DirectorySeparatorChar)); if (File.Exists(old)) File.Delete(old); }
                    SafeZip.Extract(f.item, Path.Combine(staging, "bin"), f.rel, wrote, ct);
                }
                foreach (var d in plan.Delete)
                {
                    var rel = SafeZip.Normalize(d);
                    if (string.IsNullOrEmpty(rel) || rel.Equals(plan.EngineName, StringComparison.OrdinalIgnoreCase)) throw new PackageException(ProblemKind.Security, "Il pacchetto chiede di eliminare " + d + ": rifiutato.");
                    var target = Path.Combine(staging, "bin", rel.Replace('/', Path.DirectorySeparatorChar));
                    if (!SafeZip.IsUnder(target, Path.Combine(staging, "bin"))) throw new PackageException(ProblemKind.Security, "Percorso da eliminare fuori dal motore: " + d);
                    if (File.Exists(target)) File.Delete(target); else if (Directory.Exists(target)) Directory.Delete(target, true);
                }
                if (plan.IsUpdate)
                {
                    // the copied manifest describes the old version: the new one is written from what is now staged
                    var mf = Path.Combine(staging, "bin", "manifest.sha256");
                    if (File.Exists(mf) && !plan.BinFiles.Any(f => f.rel.Equals("manifest.sha256", StringComparison.OrdinalIgnoreCase))) File.Delete(mf);
                }
                foreach (var f in plan.RootFiles) SafeZip.Extract(f.item, Path.Combine(staging, "root"), f.rel, wrote, ct);
                foreach (var d in plan.EmptyDirs) Directory.CreateDirectory(Path.Combine(staging, d.StartsWith("bin/") ? "bin" : "root", (d.StartsWith("bin/") ? d.Substring(4) : d).Replace('/', Path.DirectorySeparatorChar)));
                var stagedBin = Path.Combine(staging, "bin");
                var larpHash = Sha256Text.OfFile(Path.Combine(stagedBin, plan.EngineName));
                // Nothing declared a version anywhere: the staged engine's own resources are the last word,
                // read from the file about to be installed (never run), before anything is written down.
                if (plan.Version == null)
                {
                    var pe = PackageInspector.PeVersion(Path.Combine(stagedBin, plan.EngineName));
                    if (pe != null) { plan.Version = pe; plan.VersionSource = "risorse del programma " + plan.EngineName; result.Version = pe; }
                }
                // The version.ini that stays must say the version being installed: an incremental package that does
                // not carry one keeps the old file, and a manifest-only version would otherwise be lost at restart.
                // The key is rewritten in any case, and added when the file has none.
                var stagedIni = Path.Combine(stagedBin, "version.ini");
                if (plan.Version != null && File.Exists(stagedIni)) StampVersion(stagedIni, plan.Version);
                if (!File.Exists(Path.Combine(stagedBin, "version.ini")))
                    // no version declared anywhere: the key stays empty rather than inventing one
                    File.WriteAllText(Path.Combine(stagedBin, "version.ini"), "; Scritto dal launcher all'installazione: il pacchetto non ne conteneva uno.\r\nversion = " + (plan.Version ?? "") +
                        "\r\nbuild = " + Path.GetFileName(plan.Zip) + " (SHA-256 " + plan.Sha256.Substring(0, 16) + "…)\r\nfeatures = \r\n" +
                        (plan.EngineName.Equals("larp.exe", StringComparison.OrdinalIgnoreCase) ? "" : "engine = " + plan.EngineName + "\r\n"), new UTF8Encoding(false));
                foreach (var name in InstallLayout.BinPreferences)
                {
                    var existing = Path.Combine(L.Bin, name);
                    if (!File.Exists(existing)) continue;
                    File.Copy(existing, Path.Combine(stagedBin, name), true);
                    result.KeptUserFiles.Add("bin/" + name);
                }
                if (!File.Exists(Path.Combine(stagedBin, "manifest.sha256"))) WriteManifest(stagedBin);
                if (Sha256Text.Same(plan.Sha256, ReleaseNotes.V4ArchiveSha256))
                {
                    var docs = Path.Combine(staging, "root");
                    Directory.CreateDirectory(docs);
                    File.WriteAllText(Path.Combine(docs, "CHANGES.txt"), ReleaseNotes.V4, new UTF8Encoding(true));
                }
                ct.ThrowIfCancellationRequested();

                // 3. Swap, with a backup of everything that changes and a print of every file of the port to check a rollback against.
                progress(new InstallProgress("Backup della versione installata"));
                var before = PortPrint.Of(L, plan.RootFiles.Select(f => f.rel), ct);
                Directory.CreateDirectory(backup);
                var tx = new Transaction(L, backup, log);
                try
                {
                    tx.SwapBin(stagedBin);
                    progress(new InstallProgress("Installazione"));
                    foreach (var d in plan.EmptyDirs.Where(x => !x.StartsWith("bin/"))) tx.EnsureDir(d);
                    foreach (var f in plan.RootFiles)
                    {
                        var src = Path.Combine(staging, "root", f.rel.Replace('/', Path.DirectorySeparatorChar));
                        if (f.rel.Equals("options.ini", StringComparison.OrdinalIgnoreCase)) { result.AddedOptions.AddRange(tx.MergeOptions(src)); continue; }
                        if (InstallLayout.IsUserConfig(f.rel) && File.Exists(Path.Combine(L.Root, f.rel))) { result.KeptUserFiles.Add(f.rel); continue; }
                        tx.PutFile(src, f.rel);
                    }
                    // 4. The installed engine must be the one that was checked.
                    var installed = Path.Combine(L.Bin, plan.EngineName);
                    if (!File.Exists(installed) || Sha256Text.OfFile(installed) != larpHash) throw new IOException("bin\\" + plan.EngineName + " dopo l'installazione non corrisponde al pacchetto verificato.");
                    tx.Commit(result.Version, plan, stamp);
                }
                catch (Exception e)
                {
                    log("install failed, rolling back: " + e);
                    var rb = UndoAndVerify(tx, before, backup, log);
                    var held = e as FileHeldException ?? e.InnerException as FileHeldException;
                    if (held != null)
                        throw new PackageException(ProblemKind.Locked, "Aggiornamento interrotto: " + held.Describe(L.Root) + " e il launcher ha riprovato per " + (int)FileLocks.Patience.TotalSeconds + " secondi.\n\n" + rb +
                            "\n\nChiudi il gioco o il programma indicato, oppure attendi che l'antivirus finisca la scansione, poi riprova.", e);
                    var why = e is PackageException pe ? pe.Message : e.Message;
                    throw new PackageException(ProblemKind.Install, "Aggiornamento non riuscito. " + rb + "\n\nCausa: " + why, e);
                }
                result.BackupDir = backup;
                result.BinFiles = plan.BinFiles.Count; result.RootFiles = plan.RootFiles.Count; result.EmptyDirs = plan.EmptyDirs.Count;
                log("installed " + result.Version + " from " + Path.GetFileName(plan.Zip) + " (" + plan.BinFiles.Count + " file in bin, " + plan.RootFiles.Count + " accanto), backup " + Path.GetFileName(backup));
                return result;
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch (Exception e) { log("staging cleanup: " + e.Message); }
                try { if (Directory.Exists(backup) && !Directory.EnumerateFileSystemEntries(backup).Any()) Directory.Delete(backup); } catch { }
            }
        }

        // Writes the installed version into a version.ini that is already there: the key in any case is
        // rewritten, a file without the key gains it. Nothing else in the file changes.
        static void StampVersion(string ini, string version)
        {
            var text = File.ReadAllText(ini);
            if (PackageInspector.IniVersion(text) == version) return;
            var rx = new Regex(@"(?im)^(\s*version\s*=\s*)[^\r\n;#]*");
            var stamped = rx.IsMatch(text)
                ? rx.Replace(text, "${1}" + version, 1)
                : text + (text.Length == 0 || text.EndsWith("\n") ? "" : "\r\n") + "version = " + version + "\r\n";
            File.WriteAllText(ini, stamped, new UTF8Encoding(false));
        }

        public static string InstalledVersion(InstallLayout L)
        {
            // bin\version.ini, then the one beside bin\: the key in any case, the value optionally quoted.
            // "sconosciuta" or "?" declare nothing, so they never win over a version found elsewhere.
            string raw = null;
            foreach (var f in new[] { Path.Combine(L.Bin, "version.ini"), Path.Combine(L.Root, "version.ini") })
            {
                var text = ReadIfFree(f);
                var v = PackageInspector.IniVersion(text);
                if (v != null && v != "0.0.0") return v;
                raw = raw ?? PackageInspector.IniRawVersion(text);
            }
            var exe = EngineIn(L.Bin);
            try
            {
                if (exe != null && File.Exists(exe))
                    using (var stream = File.OpenRead(exe))
                    {
                        var embedded = PackageInspector.EmbeddedVersion(stream);
                        if (embedded != null) return embedded;
                    }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // last, the version in the engine program's own resources, before declaring nothing
            var pe = exe != null ? PackageInspector.PeVersion(exe) : null;
            if (pe != null) return pe;
            return raw ?? "0.0.0";
        }

        // The engine program of an installed bin\: larp.exe, the one named in version.ini (engine = …), or null.
        public static string EngineIn(string bin, string hint = null)
        {
            if (!Directory.Exists(bin)) return null;
            var larp = Path.Combine(bin, "larp.exe");
            if (File.Exists(larp)) return larp;
            Func<string, string> named = name =>
            {
                name = (name ?? "").Trim();
                if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
                var f = Path.Combine(bin, name);
                return File.Exists(f) ? f : null;
            };
            var byHint = named(hint); if (byHint != null) return byHint;
            var vi = Path.Combine(bin, "version.ini");
            if (File.Exists(vi))
            {
                var m = Regex.Match(ReadIfFree(vi), @"(?im)^\s*engine\s*=\s*([^;#\r\n]+?)\s*$");
                if (m.Success && named(m.Groups[1].Value.Trim('"', '\'')) is string byIni) return byIni;
            }
            var programs = Directory.EnumerateFiles(bin, "*.exe").Where(f => !PackageInspector.IsTool(Path.GetFileName(f))).ToList();
            return programs.Count == 1 ? programs[0] : null;
        }

        // The text of a small file, or "" when it is missing or another program holds it exclusively.
        static string ReadIfFree(string file)
        {
            try { return File.Exists(file) ? FileLocks.ReadText(file) : ""; }
            catch (Exception e) when (FileLocks.IsHeld(e)) { return ""; }
        }

        public static void WriteManifest(string bin)
        {
            var lines = Directory.EnumerateFiles(bin, "*", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).Equals("manifest.sha256", StringComparison.OrdinalIgnoreCase))
                .Select(f => Sha256Text.OfFile(f) + "  " + f.Substring(bin.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace('/', '\\'))
                .OrderBy(l => l.Substring(66), StringComparer.OrdinalIgnoreCase);
            File.WriteAllLines(Path.Combine(bin, "manifest.sha256"), lines);
        }

        static void CheckWritable(string root)
        {
            var probe = Path.Combine(root, ".write-test-" + Guid.NewGuid().ToString("N"));
            try { File.WriteAllText(probe, ""); File.Delete(probe); }
            catch (Exception e) { throw new PackageException(ProblemKind.Busy, "La cartella del launcher non è scrivibile (" + e.Message + "). Spostala fuori da Programmi o da cartelle protette: il launcher non chiede privilegi di amministratore.", e); }
        }

        public static long FreeBytes(string path) { try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; } catch { return -1; } }
        public static string Size(long b)
        {
            if (b < 1024) return b + " B";
            double v = b; string[] u = { "KB", "MB", "GB", "TB" }; int i = -1;
            do { v /= 1024; i++; } while (v >= 1024 && i < u.Length - 1);
            return v.ToString(v >= 100 ? "0" : "0.0", CultureInfo.GetCultureInfo("it-IT")) + " " + u[i];
        }
        static string Safe(string v) { return Regex.Replace(v ?? "0", "[^0-9A-Za-z.-]", "_"); }

        // A backup made by this installer (or by an earlier launcher: bin\ only) put back in place.
        public static void Restore(string backupDir, InstallLayout L, Action<string> log = null)
        {
            log = log ?? (s => { });
            if (!SafeZip.IsUnder(backupDir, L.Backups) || EngineIn(Path.Combine(backupDir, "bin")) == null) throw new PackageException(ProblemKind.Structure, "Backup non valido.");
            using (InstallLock.Take(L.Root))
            {
                Recover(L, log);
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                var safety = Path.Combine(L.Backups, Safe(InstalledVersion(L)) + "_" + stamp + "_prima-del-ripristino");
                Directory.CreateDirectory(safety);
                var savedRoot = Path.Combine(backupDir, "root");
                var touched = (Directory.Exists(savedRoot) ? Directory.EnumerateFiles(savedRoot, "*", SearchOption.AllDirectories).Select(f => f.Substring(savedRoot.Length + 1).Replace(Path.DirectorySeparatorChar, '/')) : Enumerable.Empty<string>())
                    .Concat(File.Exists(Path.Combine(backupDir, "created.txt")) ? File.ReadAllLines(Path.Combine(backupDir, "created.txt")).Where(l => l.Length > 0) : Enumerable.Empty<string>()).ToList();
                try { FileLocks.WaitFree(new[] { L.Bin }.Concat(touched.Select(r => Path.Combine(L.Root, r.Replace('/', Path.DirectorySeparatorChar)))).Where(x => Directory.Exists(x) || File.Exists(x))); }
                catch (FileHeldException h) { throw new PackageException(ProblemKind.Locked, "Ripristino non avviato: " + h.Describe(L.Root) + ".\n\nNon è stato modificato nulla: chiudi il programma indicato o attendi la fine della scansione antivirus, poi riprova.", h); }
                var before = PortPrint.Of(L, touched);
                var tx = new Transaction(L, safety, log);
                try
                {
                    var copy = Path.Combine(L.Updates, "restore-" + stamp);
                    CopyDir(Path.Combine(backupDir, "bin"), copy, link: true);
                    tx.SwapBin(copy);
                    var created = Path.Combine(backupDir, "created.txt");
                    if (File.Exists(created))
                        foreach (var rel in File.ReadAllLines(created).Where(l => l.Length > 0)) tx.RemoveFile(rel);
                    var saved = Path.Combine(backupDir, "root");
                    if (Directory.Exists(saved))
                        foreach (var f in Directory.EnumerateFiles(saved, "*", SearchOption.AllDirectories))
                            tx.PutFile(f, f.Substring(saved.Length + 1).Replace(Path.DirectorySeparatorChar, '/'));
                    tx.Commit(InstalledVersion(L), null, stamp);
                    log("restored " + backupDir);
                }
                catch (Exception e)
                {
                    var rb = UndoAndVerify(tx, before, safety, log);
                    var held = e as FileHeldException ?? e.InnerException as FileHeldException;
                    throw new PackageException(held != null ? ProblemKind.Locked : ProblemKind.Install, "Ripristino non riuscito" + (held != null ? ": " + held.Describe(L.Root) : "") + ". " + rb + (held != null ? "" : "\n\nCausa: " + e.Message), e);
                }
            }
        }

        public static string JournalOf(InstallLayout L) => Path.Combine(L.Updates, "transazione-in-corso.txt");

        // An install or restore cut short by a crash, a forced close or a power cut: every step its journal records is undone,
        // last first, so the port is the one that was there before. Call with the install lock held. Returns what was done,
        // null when there was nothing to undo.
        public static string Recover(InstallLayout L, Action<string> log = null)
        {
            log = log ?? (x => { });
            var journal = JournalOf(L);
            if (!File.Exists(journal)) return null;
            var lines = File.ReadAllLines(journal).Select(l => l.Split('\t')).Where(f => f.Length > 0 && f[0].Length > 0).ToList();
            var rel = lines.FirstOrDefault(f => f[0] == "backup" && f.Length > 1)?[1];
            var backup = rel != null && !Path.IsPathRooted(rel) ? Path.GetFullPath(Path.Combine(L.Root, rel)) : null;
            if (backup == null || !SafeZip.IsUnder(backup, L.UserData)) { log("journal without a valid backup, removed: " + journal); File.Delete(journal); return null; }
            log("interrupted install found, undoing " + (lines.Count - 1) + " steps from " + backup);
            var failed = new List<string>();
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                var f = lines[i];
                try
                {
                    switch (f[0])
                    {
                        case "bin":
                            var oldBin = Path.Combine(backup, "bin");
                            if (f.Length > 1 && f[1] == "1")
                            {
                                if (!Directory.Exists(oldBin)) break;   // the old engine never left, or was already put back
                                if (Directory.Exists(L.Bin)) SetAsideDir(L.Bin, backup);
                                FileLocks.Retry(() => Directory.Move(oldBin, L.Bin), oldBin);
                            }
                            else if (Directory.Exists(L.Bin)) SetAsideDir(L.Bin, backup);
                            break;
                        case "put":
                            var dst = Path.GetFullPath(Path.Combine(L.Root, f[1].Replace('/', Path.DirectorySeparatorChar)));
                            if (!SafeZip.IsUnder(dst, L.Root)) throw new PackageException(ProblemKind.Security, "percorso fuori dal port: " + f[1]);
                            var keep = Path.Combine(backup, "root", f[1].Replace('/', Path.DirectorySeparatorChar));
                            if (f.Length > 2 && f[2] == "1") { if (File.Exists(keep)) FileLocks.Retry(() => File.Copy(keep, dst, true), dst); }
                            else if (File.Exists(dst)) FileLocks.Retry(() => File.Delete(dst), dst);
                            if (File.Exists(dst + ".nuovo")) File.Delete(dst + ".nuovo");
                            break;
                        case "dir":
                            var d = Path.GetFullPath(Path.Combine(L.Root, f[1].Replace('/', Path.DirectorySeparatorChar)));
                            if (SafeZip.IsUnder(d, L.Root) && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
                            break;
                    }
                }
                catch (Exception e) { failed.Add(string.Join(" ", f) + ": " + e.Message); log("recovery step " + string.Join(" ", f) + ": " + e.Message); }
            }
            if (failed.Count > 0) return "Un'installazione interrotta non è stata annullata del tutto (" + failed[0] + "): il launcher riprova al prossimo avvio. La copia di prima è in " + backup + ".";
            File.Delete(journal);
            try { Directory.Delete(backup, true); } catch (Exception e) { log("backup of the interrupted install not removed: " + e.Message); }
            log("interrupted install undone");
            return "Un'installazione era stata interrotta (chiusura improvvisa o mancanza di corrente): la versione di prima è stata rimessa al suo posto.";
        }

        static void SetAsideDir(string dir, string backup)
        {
            var aside = Path.Combine(backup, "bin-non-installato");
            if (Directory.Exists(aside)) Directory.Delete(aside, true);
            FileLocks.Retry(() => Directory.Move(dir, aside), dir);
            try { Directory.Delete(aside, true); } catch { }
        }

        // Puts the previous version back, then checks every file of the port against the print taken before: the backup is
        // removed only when they all match. Returns the sentence for the user.
        static string UndoAndVerify(Transaction tx, PortPrint before, string backup, Action<string> log)
        {
            try { tx.Rollback(); }
            catch (Exception r)
            {
                log("rollback failed: " + r);
                var h = r as FileHeldException;
                return "Il ripristino automatico non è riuscito" + (h != null ? " (" + h.Describe(before.Root) + ")" : "") + ": la versione precedente è intatta nella copia " + backup +
                    ", da rimettere con Aggiornamenti > Backup e ripristino quando il file sarà libero.";
            }
            List<string> diff;
            try { diff = before.Differences(); } catch (Exception v) { diff = new List<string> { "verifica non eseguita: " + v.Message }; }
            if (diff.Count > 0)
            {
                log("rollback incomplete: " + string.Join("; ", diff));
                return "La versione precedente è stata rimessa, ma " + diff.Count + (diff.Count == 1 ? " file non coincide" : " file non coincidono") + " con quelli di prima (" + string.Join(", ", diff.Take(3)) +
                    (diff.Count > 3 ? ", …" : "") + "): la copia completa resta in " + backup + " per Aggiornamenti > Backup e ripristino.";
            }
            try { Directory.Delete(backup, true); } catch (Exception e) { log("backup after verified rollback not removed: " + e.Message); }
            log("rollback verified: " + before.Count + " files");
            return "La versione precedente è stata ripristinata e verificata: tutti i " + before.Count + " file del port coincidono, uno per uno, con quelli di prima.";
        }

        static long DirBytes(string dir) { try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; } catch { return 0; } }

        // link: files that may share their data with the copy (HardLinks.Linkable); every other file is a real copy.
        public static void CopyDir(string from, string to, bool overwrite = true, bool link = false)
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, d.Substring(from.Length + 1)));
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(from.Length + 1);
                var target = Path.Combine(to, rel);
                if (!overwrite && File.Exists(target)) continue;
                if (link && HardLinks.Linkable(rel))
                {
                    if (File.Exists(target)) File.Delete(target);
                    if (HardLinks.TryLink(f, target)) continue;
                }
                File.Copy(f, target, overwrite);
            }
        }

        // Every change recorded so it can be undone: bin\ moved aside whole, other files copied before they are replaced.
        sealed class Transaction
        {
            readonly InstallLayout L; readonly string backup; readonly Action<string> log;
            readonly List<Action> undo = new List<Action>();
            readonly List<string> created = new List<string>();
            readonly string journal;
            public Transaction(InstallLayout l, string backupDir, Action<string> lg)
            {
                L = l; backup = backupDir; log = lg;
                journal = JournalOf(L);
                Directory.CreateDirectory(Path.GetDirectoryName(journal));
                File.WriteAllText(journal, "");
                // relative to the port, so the journal still holds if the folder is moved or copied as it is
                Note("backup", Path.GetFullPath(backup).Substring(L.Root.Length).TrimStart(Path.DirectorySeparatorChar));
            }

            // Written through to the disk before the step it describes, so the step can be undone after a power cut.
            void Note(params string[] fields)
            {
                var line = Encoding.UTF8.GetBytes(string.Join("\t", fields) + "\n");
                using (var f = new FileStream(journal, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough)) f.Write(line, 0, line.Length);
            }

            void Done() { try { File.Delete(journal); } catch (Exception e) { log("journal not removed: " + e.Message); } }

            public void SwapBin(string newBin, bool keepAddOns = true)
            {
                var oldBin = Path.Combine(backup, "bin");
                bool had = Directory.Exists(L.Bin);
                Note("bin", had ? "1" : "0");
                if (had)
                {
                    FileLocks.Retry(() => Directory.Move(L.Bin, oldBin), L.Bin);
                    undo.Add(() => { SetAside(L.Bin); FileLocks.Retry(() => Directory.Move(oldBin, L.Bin), oldBin); });
                }
                else undo.Add(() => SetAside(L.Bin));
                FileLocks.Retry(() => Directory.Move(newBin, L.Bin), newBin);
                if (had && keepAddOns)
                    foreach (var keep in InstallLayout.KeepInBin)
                    {
                        var from = Path.Combine(oldBin, keep);
                        if (Directory.Exists(from)) CopyDir(from, Path.Combine(L.Bin, keep), overwrite: false);
                    }
            }

            public void EnsureDir(string rel)
            {
                var full = Full(rel);
                if (Directory.Exists(full)) return;
                Note("dir", rel);
                Directory.CreateDirectory(full);
                undo.Add(() => { try { if (Directory.Exists(full) && !Directory.EnumerateFileSystemEntries(full).Any()) Directory.Delete(full); } catch { } });
            }

            public void PutFile(string src, string rel)
            {
                var dst = Full(rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                if (File.Exists(dst))
                {
                    var keep = Path.Combine(backup, "root", rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(keep));
                    FileLocks.Retry(() => File.Copy(dst, keep, true), dst);
                    Note("put", rel, "1");
                    undo.Add(() => FileLocks.Retry(() => File.Copy(keep, dst, true), dst));
                }
                else { Note("put", rel, "0"); created.Add(rel); undo.Add(() => FileLocks.Retry(() => { if (File.Exists(dst)) File.Delete(dst); }, dst)); }
                var tmp = dst + ".nuovo";
                try
                {
                    File.Copy(src, tmp, true);
                    FileLocks.Retry(() => { if (File.Exists(dst)) File.Delete(dst); File.Move(tmp, dst); }, dst);
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }

            public void RemoveFile(string rel)
            {
                var dst = Full(rel);
                if (!File.Exists(dst)) return;
                var keep = Path.Combine(backup, "root", rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(keep));
                FileLocks.Retry(() => File.Copy(dst, keep, true), dst);
                Note("put", rel, "1");
                FileLocks.Retry(() => File.Delete(dst), dst);
                undo.Add(() => FileLocks.Retry(() => File.Copy(keep, dst, true), dst));
            }

            // options.ini stays the user's: only keys the new package adds are appended, with their comments.
            public List<string> MergeOptions(string src)
            {
                if (!File.Exists(L.OptionsIni)) { PutFile(src, "options.ini"); return new List<string>(); }
                var mine = File.ReadAllLines(L.OptionsIni).ToList();
                var keys = new HashSet<string>(mine.Select(KeyOf).Where(k => k != null), StringComparer.OrdinalIgnoreCase);
                var add = new List<string>(); var added = new List<string>(); var comments = new List<string>();
                foreach (var l in File.ReadAllLines(src))
                {
                    var t = l.TrimStart();
                    if (t.StartsWith(";") || t.StartsWith("#")) { comments.Add(l); continue; }
                    var k = KeyOf(l);
                    if (k != null && !keys.Contains(k)) { add.AddRange(comments); add.Add(l); added.Add(k); keys.Add(k); }
                    comments.Clear();
                }
                if (add.Count == 0) return added;
                // the user's file stays byte for byte as it is, line endings included: the new keys are appended after it
                var tmp = Path.Combine(backup, "options.new.ini");
                var text = File.ReadAllText(L.OptionsIni);
                var nl = text.Contains("\r\n") ? "\r\n" : "\n";
                if (text.Length > 0 && !text.EndsWith("\n")) text += nl;
                File.WriteAllText(tmp, text + string.Join(nl, new[] { "", "; Opzioni aggiunte dal pacchetto " + DateTime.Now.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) }.Concat(add)) + nl,
                    new UTF8Encoding(File.ReadAllBytes(L.OptionsIni).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF })));
                PutFile(tmp, "options.ini");
                File.Delete(tmp);
                return added;
            }
            static string KeyOf(string line)
            {
                var m = Regex.Match(line, @"^\s*([A-Za-z0-9_]+)\s*="); return m.Success ? m.Groups[1].Value : null;
            }

            public void Commit(string version, PackagePlan plan, string stamp)
            {
                File.WriteAllLines(Path.Combine(backup, "created.txt"), created);
                File.WriteAllLines(Path.Combine(backup, "backup.ini"), new[]
                {
                    "version = " + ReadVersion(Path.Combine(backup, "bin", "version.ini")),
                    "date = " + DateTime.Now.ToString("s", CultureInfo.InvariantCulture),
                    "reason = " + (plan != null ? "prima dell'installazione di " + version + " (" + Path.GetFileName(plan.Zip) + ")" : "prima del ripristino"),
                });
                Done();
            }
            static string ReadVersion(string ini)
            {
                if (!File.Exists(ini)) return "?";
                return PackageInspector.IniVersion(File.ReadAllText(ini)) ?? "?";
            }

            public void Rollback()
            {
                Exception first = null;
                for (int i = undo.Count - 1; i >= 0; i--)
                {
                    try { undo[i](); } catch (Exception e) { first = first ?? e; log("undo: " + e.Message); }
                }
                // a rollback that could not finish keeps its journal: the next start tries again
                if (first != null) throw first;
                Done();
            }

            // A half-installed bin\ is moved out of the way (never deleted while something may still hold one of its files),
            // then removed if it can be.
            void SetAside(string dir)
            {
                if (!Directory.Exists(dir)) return;
                var aside = Path.Combine(backup, "bin-non-installato");
                if (Directory.Exists(aside)) Directory.Delete(aside, true);
                FileLocks.Retry(() => Directory.Move(dir, aside), dir);
                try { Directory.Delete(aside, true); } catch (Exception e) { log("set aside, not removed: " + e.Message); }
            }

            string Full(string rel)
            {
                var full = Path.GetFullPath(Path.Combine(L.Root, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!SafeZip.IsUnder(full, L.Root)) throw new PackageException(ProblemKind.Security, "Percorso fuori dalla cartella del launcher: " + rel);
                return full;
            }
        }
    }

    // The files an update can touch: all of bin\ and the package's files beside it, with their SHA-256 (absent ones too).
    public sealed class PortPrint
    {
        public readonly string Root;
        readonly FolderPrint bin;
        readonly Dictionary<string, string> beside = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        PortPrint(string root, FolderPrint b) { Root = root; bin = b; }
        public int Count => bin.Files.Count + beside.Count(kv => kv.Value != null);

        public static PortPrint Of(InstallLayout L, IEnumerable<string> rels, CancellationToken ct = default(CancellationToken))
        {
            var p = new PortPrint(L.Root, FolderPrint.Of(L.Bin, ct));
            foreach (var rel in rels.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var f = Path.Combine(L.Root, rel.Replace('/', Path.DirectorySeparatorChar));
                p.beside[rel] = File.Exists(f) ? FileLocks.Retry(() => FolderPrint.Hash(f), f, ct) : null;
            }
            return p;
        }

        public List<string> Differences()
        {
            var d = bin.Differences("bin" + Path.DirectorySeparatorChar);
            foreach (var kv in beside)
            {
                var f = Path.Combine(Root, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                if (kv.Value == null) { if (File.Exists(f)) d.Add("in più " + kv.Key); }
                else if (!File.Exists(f)) d.Add("manca " + kv.Key);
                else if (FolderPrint.Hash(f) != kv.Value) d.Add("diverso " + kv.Key);
            }
            return d;
        }
    }

    // One install, restore or launcher update at a time for an install folder, across processes.
    public sealed class InstallLock : IDisposable
    {
        readonly Mutex m;
        InstallLock(Mutex mutex) { m = mutex; }
        public static string NameFor(string root)
        {
            using (var h = SHA256.Create())
                return "GimzzyLauncher-install-" + Sha256Text.ToHex(h.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar).ToLowerInvariant()))).Substring(0, 24);
        }
        public static InstallLock Take(string root, int waitMs = 0)
        {
            var mutex = new Mutex(false, NameFor(root));
            bool got;
            try { got = mutex.WaitOne(waitMs); } catch (AbandonedMutexException) { got = true; }
            if (!got) { mutex.Dispose(); throw new PackageException(ProblemKind.Busy, "È già in corso un'installazione o un aggiornamento: attendi che finisca."); }
            return new InstallLock(mutex);
        }
        public void Dispose() { try { m.ReleaseMutex(); } catch { } m.Dispose(); }
        // True while an install, restore, fix or launcher update holds this folder (in this process or another one).
        public static bool Busy(string root)
        {
            try { using (Take(root)) return false; } catch (PackageException) { return true; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using GimzzyLauncher.Packaging;

namespace GimzzyLauncher
{
    internal sealed class PortSource
    {
        public string Id { get; set; }
        public string ManifestUrl { get; set; }
        public string RsaModulus { get; set; }
        public string RsaExponent { get; set; }
    }

    internal sealed class PortRelease
    {
        public int Schema { get; set; }
        public string Id { get; set; }
        public string Version { get; set; }
        public string Sha256 { get; set; }
        public string EntryPoint { get; set; }
        public string Architecture { get; set; }
        public int MinimumRamMiB { get; set; }
        public string GpuPciVendor { get; set; }
        public int MinimumWindowsBuild { get; set; }
        public string DataContract { get; set; }
    }

    internal sealed class PortActivation
    {
        public PortRelease Release { get; set; }
        public string TreeSha256 { get; set; }
    }

    internal sealed class PortState
    {
        public PortActivation Current { get; set; }
        public PortActivation Previous { get; set; }
    }

    internal sealed class PortCandidate
    {
        public PortRelease Release;
        public string Source;
        public bool Signed;
        public string Compatibility;
    }

    internal sealed class LocalPortPackage
    {
        public string Name;
        public string Version;
        public string Sha256;
        public Dictionary<string, string> Executables = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    internal sealed partial class PortManager
    {
        const long GiB = 1024L * 1024 * 1024;
        const int ManifestLimit = 64 * 1024;
        static readonly Regex IdPattern = new Regex(@"\A[a-z0-9][a-z0-9-]{0,62}\z");
        static readonly Regex Digest = new Regex(@"\A[0-9a-f]{64}\z", RegexOptions.IgnoreCase);
        static readonly Regex Version = new Regex(@"\A(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})(?:-[a-zA-Z0-9.-]{1,60})?\z");
        readonly string root;
        readonly Func<Uri, byte[]> fetch;

        public PortManager(string rootPath, Func<Uri, byte[]> transport = null) { root = Path.GetFullPath(rootPath); fetch = transport ?? Fetch; }
        public string SourcesFile => Path.Combine(root, "providers.json");

        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = ManifestLimit, RecursionLimit = 12 };
        static T Read<T>(string path)
        {
            using (var stream = File.OpenRead(path))
                return Json().Deserialize<T>(Encoding.UTF8.GetString(ReadBounded(stream)));
        }

        static byte[] ReadBounded(Stream stream)
        {
            using (var buffer = new MemoryStream())
            {
                CopyBounded(stream, buffer, ManifestLimit);
                return buffer.ToArray();
            }
        }

        static long CopyBounded(Stream input, Stream output, long limit)
        {
            var buffer = new byte[64 * 1024];
            long total = 0;
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                total += count;
                if (total > limit) throw new InvalidDataException("Limite di dimensione superato.");
                output.Write(buffer, 0, count);
            }
            return total;
        }

        static Uri Https(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || !uri.IsDefaultPort)
                throw new InvalidDataException("La fonte deve essere un URL HTTPS sulla porta standard.");
            return uri;
        }

        static byte[] Fetch(Uri uri)
        {
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect = false;
            request.Timeout = 5000;
            request.ReadWriteTimeout = 5000;
            request.UserAgent = "GIMZZY-PortManager";
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Risposta della fonte non valida.");
                using (var stream = response.GetResponseStream()) return ReadBounded(stream);
            }
        }

        public void CreateSourcesFile()
        {
            EnsureDirectory(root);
            try
            {
                using (var file = new FileStream(SourcesFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(new byte[] { 91, 93 }, 0, 2);

            }
            catch (IOException) when (File.Exists(SourcesFile)) { }
        }

        PortSource[] Sources()
        {
            if (!File.Exists(SourcesFile)) return new PortSource[0];
            CheckPath(SourcesFile);
            var sources = Read<PortSource[]>(SourcesFile);
            if (sources == null || sources.Length > 16 ||
                sources.Any(s => s == null || (!IdPattern.IsMatch(s.Id ?? "") || s.Id.StartsWith("local-", StringComparison.Ordinal))) ||
                sources.Select(s => s.Id).Distinct().Count() != sources.Length)
                throw new InvalidDataException("Configurazione provider non valida.");
            return sources;
        }

        PortCandidate FetchRelease(PortSource source)
        {
            var uri = Https(source.ManifestUrl);
            var json = fetch(uri);
            bool signed = source.RsaModulus != null || source.RsaExponent != null;
            if (signed)
            {
                if (uri.Query.Length != 0) throw new InvalidDataException("URL firmato con query non supportato.");
                var signature = Convert.FromBase64String(Encoding.ASCII.GetString(fetch(new Uri(uri.AbsoluteUri + ".sig"))));
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.ImportParameters(new RSAParameters {
                        Modulus = Convert.FromBase64String(source.RsaModulus),
                        Exponent = Convert.FromBase64String(source.RsaExponent)
                    });
                    if (rsa.KeySize < 2048 || !rsa.VerifyData(json, CryptoConfig.MapNameToOID("SHA256"), signature))
                        throw new CryptographicException("Firma del manifest non valida.");
                }
            }
            var release = Json().Deserialize<PortRelease>(Encoding.UTF8.GetString(json));
            ValidateRelease(release);
            if (!string.Equals(release.Id, source.Id, StringComparison.Ordinal))
                throw new InvalidDataException("L'identità dichiarata non corrisponde al provider configurato.");
            return new PortCandidate { Release = release, Source = uri.GetLeftPart(UriPartial.Path), Signed = signed };
        }

        static void ValidateRelease(PortRelease release)
        {
            if (release == null || release.Schema != 1 || !IdPattern.IsMatch(release.Id ?? "") ||
                (!Version.IsMatch(release.Version ?? "") && !(release.DataContract == "local-import" && release.Version == "non-rilevata")) || !Digest.IsMatch(release.Sha256 ?? "") ||
                (release.Architecture != "x64" && release.Architecture != "arm64" && release.Architecture != "x86") ||
                release.MinimumRamMiB < 0 || release.MinimumWindowsBuild < 0 ||
                (release.GpuPciVendor != null && !Regex.IsMatch(release.GpuPciVendor, @"\A[0-9a-fA-F]{4}\z")) ||
                (release.DataContract != "portable-env-v1" && !(release.DataContract == "local-import" && release.Id.StartsWith("local-", StringComparison.Ordinal))) ||
                !Relative(release.EntryPoint).EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Metadati della release non validi o contratto dati non supportato.");
        }

        public PortCandidate Identify(string file)
        {
            var sources = Sources();
            if (sources.Length == 0) throw new InvalidDataException("Port non riconosciuto. Configura una fonte ufficiale in providers.json.");
            using (var stream = OpenPackage(file))
            {
                var hash = Hash(stream);
                var matches = sources.Select(FetchRelease).Where(c => Sha256Text.Same(c.Release.Sha256, hash)).ToList();
                if (matches.Count != 1)
                    throw new InvalidDataException(matches.Count == 0 ? "Port non riconosciuto. Nessuna fonte configurata pubblica questo SHA-256." : "Più provider pubblicano lo stesso pacchetto.");
                var candidate = matches[0];
                stream.Position = 0;
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                    ValidateArchive(zip, candidate.Release.EntryPoint);
                candidate.Compatibility = Compatibility(candidate.Release);
                return candidate;
            }
        }

        public LocalPortPackage InspectLocal(string file)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var match = Regex.Match(name, @"\A(.+?)[._ -]v?(\d{1,9}\.\d{1,9}\.\d{1,9}(?:-(?:rc|beta|alpha)(?:[.\-]?\d+)?)?)(?:[._ -]|\z)", RegexOptions.IgnoreCase);
            var package = new LocalPortPackage {
                Name = match.Success ? match.Groups[1].Value : name,
                Version = match.Success ? match.Groups[2].Value : ""
            };
            using (var stream = OpenPackage(file))
            {
                package.Sha256 = Hash(stream);
                stream.Position = 0;
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                {
                    ValidateArchive(zip, null);
                    var candidates = zip.Entries.Where(e => e.FullName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Take(65).ToList();
                    if (candidates.Count > 64) throw new InvalidDataException("Lo ZIP contiene troppi eseguibili.");
                    foreach (var candidate in candidates)
                        using (var content = candidate.Open())
                        {
                            var machine = ReadMachine(content);
                            if (machine != null) package.Executables.Add(candidate.FullName, machine);
                        }
                }
            }
            if (package.Executables.Count == 0) throw new InvalidDataException("Nessun eseguibile Windows x64, x86 o ARM64 riconosciuto nello ZIP.");
            return package;
        }

        public string InstallLocal(string file, LocalPortPackage package, string name, string version, string executable)
        {
            var slug = Regex.Replace((name ?? "").Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
            if (slug.Length == 0 || slug.Length > 57)
                throw new InvalidDataException("Indica un nome port con lettere o cifre, fino a 57 caratteri.");
            version = (version ?? "").Trim();
            if (version.Length == 0) version = "non-rilevata";
            else if (!Version.IsMatch(version))
                throw new InvalidDataException("Indica una versione come 1.2.3 oppure 1.2.3-rc.1.");
            if (executable == null || !package.Executables.TryGetValue(executable, out var machine))
                throw new InvalidDataException("Scegli l’eseguibile da avviare.");
            var id = "local-" + slug;
            var release = new PortRelease {
                Id = id, Schema = 1, Version = version, Sha256 = package.Sha256, EntryPoint = executable,
                Architecture = machine, DataContract = "local-import"
            };
            ValidateRelease(release);
            Install(file, new PortCandidate { Release = release });
            return id;
        }

        public string CheckUpdate(string id)
        {
            var source = Sources().SingleOrDefault(s => s.Id == id);
            if (source == null) throw new InvalidDataException("Fonte del provider assente.");
            var candidate = FetchRelease(source);
            var current = State(id).Current.Release;
            int order = Semver.Compare(candidate.Release.Version, current.Version);
            return order > 0 ? "Disponibile " + candidate.Release.Version :
                order == 0 && !Sha256Text.Same(candidate.Release.Sha256, current.Sha256)
                    ? "La fonte pubblica un pacchetto diverso per la stessa versione."
                    : order == 0 ? "Versione corrente confermata dalla fonte." : "La fonte pubblica una versione precedente.";
        }

        static FileStream OpenPackage(string file)
        {
            var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= 4 * GiB) return stream;
            stream.Dispose();
            throw new InvalidDataException("Archivio oltre 4 GiB.");
        }

        static string Hash(Stream stream)
        {
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        static string Relative(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 220) throw new InvalidDataException("Percorso ZIP non valido.");
            foreach (var part in name.Split('/'))
            {
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    part.Contains("\\") || Regex.IsMatch(part.Split('.')[0].TrimEnd(), @"\A(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|CONIN\$|CONOUT\$)\z", RegexOptions.IgnoreCase))
                    throw new InvalidDataException("Percorso ZIP non valido.");
            }
            return name;
        }

        internal static void ValidateArchive(ZipArchive zip, string executable)
        {
            if (zip.Entries.Count > 20000) throw new InvalidDataException("Troppi elementi nello ZIP.");
            var paths = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                bool directory = entry.FullName.EndsWith("/");
                var key = Relative(directory ? entry.FullName.Substring(0, entry.FullName.Length - 1) : entry.FullName);
                int type = (entry.ExternalAttributes >> 16) & 0xf000;
                if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                    (type != 0 && type != (directory ? 0x4000 : 0x8000)))
                    throw new InvalidDataException("Collegamento o tipo speciale nello ZIP.");
                if (paths.ContainsKey(key)) throw new InvalidDataException("Percorso duplicato nello ZIP.");
                paths.Add(key, directory);
                if (entry.Length < 0 || entry.Length > 2 * GiB || entry.CompressedLength < 0 ||
                    (directory && entry.Length != 0) ||
                    (entry.Length > 1024 * 1024 && entry.CompressedLength < entry.Length / 200))
                    throw new InvalidDataException("Dimensione o rapporto di compressione fuori limite.");
                total += entry.Length;
                if (total > 8 * GiB) throw new InvalidDataException("Archivio decompresso oltre 8 GiB.");
            }
            foreach (var key in paths.Keys)
                for (int i = key.IndexOf('/'); i >= 0; i = key.IndexOf('/', i + 1))
                    if (paths.TryGetValue(key.Substring(0, i), out var directory) && !directory)
                        throw new InvalidDataException("Un file ZIP è anche una cartella padre.");
            if (executable != null && !zip.Entries.Any(e => e.FullName == executable))
                throw new InvalidDataException("Eseguibile dichiarato assente.");
        }

        public void Install(string file, PortCandidate candidate)
        {
            var release = candidate.Release;
            var compatibility = Compatibility(release);
            if (compatibility != null) throw new InvalidOperationException(compatibility);
            var home = Home(release.Id);
            EnsureDirectory(home);
            using (Lock(home))
            using (var stream = OpenPackage(file))
            {
                if (!Sha256Text.Same(Hash(stream), release.Sha256))
                    throw new InvalidDataException("Lo ZIP è cambiato dopo la verifica.");
                stream.Position = 0;
                var state = State(release.Id);
                var destination = ReleasePath(release);
                EnsureDirectory(Path.GetDirectoryName(destination));
                string stage = Path.Combine(home, "staging-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(stage);
                    using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                    {
                        ValidateArchive(zip, release.EntryPoint);
                        foreach (var entry in zip.Entries)
                        {
                            var output = Path.Combine(stage, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                            if (entry.FullName.EndsWith("/")) Directory.CreateDirectory(output);
                            else
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(output));
                                using (var input = entry.Open())
                                using (var target = new FileStream(output, FileMode.CreateNew))
                                    if (CopyBounded(input, target, entry.Length) != entry.Length)
                                        throw new InvalidDataException("Dimensione effettiva non corrispondente.");
                            }
                        }
                    }
                    var stagedExe = Path.Combine(stage, release.EntryPoint);
                    VerifyMachine(stagedExe, release.Architecture);
                    var treeHash = TreeHash(stage);
                    if (!Directory.Exists(destination)) Directory.Move(stage, destination);
                    var activation = new PortActivation { Release = release, TreeSha256 = treeHash };
                    VerifyExecutable(activation);
                    if (state.Current == null || (!Sha256Text.Same(state.Current.Release.Sha256, release.Sha256) || state.Current.Release.EntryPoint != release.EntryPoint || state.Current.Release.Version != release.Version))
                    {
                        state.Previous = state.Current;
                        state.Current = activation;
                        WriteState(home, state);
                    }
                }
                finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
            }
        }

        static string TreeHash(string directory)
        {
            using (var hash = SHA256.Create())
            using (var crypto = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write))
            {
                using (var writer = new BinaryWriter(crypto, Encoding.UTF8, true))
                    WriteTree(directory, writer);
                crypto.FlushFinalBlock();
                return BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        static void WriteTree(string directory, BinaryWriter writer)
        {
            CheckPath(directory);
            var entries = Directory.GetFileSystemEntries(directory);
            Array.Sort(entries, StringComparer.Ordinal);
            writer.Write(entries.Length);
            foreach (var entry in entries)
            {
                CheckPath(entry);
                writer.Write(Path.GetFileName(entry));
                bool isDirectory = Directory.Exists(entry);
                writer.Write(isDirectory);
                if (isDirectory) WriteTree(entry, writer);
                else using (var stream = File.OpenRead(entry)) writer.Write(Hash(stream));
            }
        }

        static string ReadMachine(Stream stream)
        {
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                var dos = reader.ReadBytes(64);
                if (dos.Length != 64 || dos[0] != 0x4d || dos[1] != 0x5a) return null;
                int offset = BitConverter.ToInt32(dos, 60);
                if (offset < 64 || offset > 64 * 1024) return null;
                if (reader.ReadBytes(offset - 64).Length != offset - 64) return null;
                var pe = reader.ReadBytes(6);
                if (pe.Length != 6 || BitConverter.ToUInt32(pe, 0) != 0x4550) return null;
                switch (BitConverter.ToUInt16(pe, 4))
                {
                    case 0x8664: return "x64";
                    case 0xaa64: return "arm64";
                    case 0x14c: return "x86";
                    default: return null;
                }
            }
        }

        static void VerifyMachine(string path, string architecture)
        {
            using (var stream = File.OpenRead(path))
                if (ReadMachine(stream) != architecture)
                    throw new InvalidDataException("Architettura PE non valida o diversa da quella rilevata.");
        }

        static string Compatibility(PortRelease release)
        {
            var native = RuntimeInformation.OSArchitecture;
            if ((release.Architecture == "arm64" && native != Architecture.Arm64) ||
                (release.Architecture == "x64" && native != Architecture.X64) ||
                (release.Architecture == "x86" && native != Architecture.X86 && native != Architecture.X64))
                return "Architettura Windows incompatibile.";
            if (Environment.OSVersion.Version.Build < release.MinimumWindowsBuild) return "Build di Windows insufficiente.";
            try
            {
                if (release.MinimumRamMiB > 0)
                    using (var query = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                    using (var results = query.Get())
                    {
                        var system = results.Cast<ManagementBaseObject>().FirstOrDefault();
                        if (system == null || system["TotalPhysicalMemory"] == null) return "RAM non rilevabile.";
                        if (Convert.ToUInt64(system["TotalPhysicalMemory"]) / (1024UL * 1024) < (uint)release.MinimumRamMiB)
                            return "RAM insufficiente.";
                    }
                if (release.GpuPciVendor != null)
                    using (var query = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_VideoController"))
                    using (var results = query.Get())
                        if (!results.Cast<ManagementBaseObject>().Any(gpu => Regex.IsMatch(Convert.ToString(gpu["PNPDeviceID"]),
                            @"\APCI\\VEN_" + release.GpuPciVendor + @"(?:&|\z)", RegexOptions.IgnoreCase)))
                            return "GPU compatibile non rilevata.";
            }
            catch (ManagementException) { return "Controllo hardware non disponibile."; }
            return null;
        }

        string Home(string id)
        {
            if (!IdPattern.IsMatch(id ?? "")) throw new InvalidDataException("ID provider non valido.");
            return Path.Combine(root, id);
        }

        static void CheckPath(string path)
        {
            for (var item = path; item != null; item = Path.GetDirectoryName(item))
                if ((Directory.Exists(item) || File.Exists(item)) && (File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Collegamento o junction in un percorso gestito.");
        }

        static void EnsureDirectory(string path)
        {
            CheckPath(path);
            Directory.CreateDirectory(path);
        }

        string ReleasePath(PortRelease release) => Path.Combine(Home(release.Id), "releases", release.Sha256.ToLowerInvariant());
        static FileStream Lock(string home)
        {
            var path = Path.Combine(home, "operation.lock");
            CheckPath(path);
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        PortState State(string id)
        {
            var path = Path.Combine(Home(id), "active.json");
            CheckPath(path);
            if (!File.Exists(path)) return new PortState();
            var state = Read<PortState>(path);
            if (state == null || state.Current == null) throw new InvalidDataException("Stato del provider non valido.");
            foreach (var activation in new[] { state.Current, state.Previous }.Where(a => a != null))
            {
                ValidateRelease(activation.Release);
                if (activation.Release.Id != id || !Digest.IsMatch(activation.TreeSha256 ?? ""))
                    throw new InvalidDataException("Stato del provider non valido.");
            }
            return state;
        }

        static void WriteState(string home, PortState state)
        {
            string path = Path.Combine(home, "active.json");
            string temp = Path.Combine(home, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew))
                {
                    var bytes = Encoding.UTF8.GetBytes(Json().Serialize(state));
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public string[] Installed()
        {
            CheckPath(root);
            return Directory.Exists(root) ? Directory.GetDirectories(root).Select(Path.GetFileName)
                .Where(id => IdPattern.IsMatch(id) && File.Exists(Path.Combine(Home(id), "active.json"))).OrderBy(id => id).ToArray() : new string[0];
        }

        public string ActiveVersion(string id) => State(id).Current.Release.Version;
        public string CheckInstalledCompatibility(string id)
        {
            var active = State(id).Current ?? throw new InvalidDataException("Port non installato.");
            var problem = Compatibility(active.Release);
            if (problem != null) return problem;
            VerifyExecutable(active);
            return "Eseguibile " + active.Release.Architecture + " compatibile con Windows e file installati integri.";
        }


        public void Rollback(string id)
        {
            var home = Home(id);
            CheckPath(home);
            using (Lock(home))
            {
                var state = State(id);
                if (state.Previous == null) throw new InvalidOperationException("Nessuna versione precedente.");
                VerifyExecutable(state.Previous);
                var current = state.Current;
                state.Current = state.Previous;
                state.Previous = current;
                WriteState(home, state);
            }
        }

        string VerifyExecutable(PortActivation activation)
        {
            var path = Path.Combine(ReleasePath(activation.Release), activation.Release.EntryPoint);
            if (!Sha256Text.Same(TreeHash(ReleasePath(activation.Release)), activation.TreeSha256))
                throw new InvalidDataException("File della release installata modificati.");
            CheckPath(path);
            VerifyMachine(path, activation.Release.Architecture);
            return path;
        }

        static void CopyRelease(string source, string destination)
        {
            EnsureDirectory(destination);
            foreach (var entry in Directory.GetFileSystemEntries(source))
            {
                CheckPath(entry);
                var target = Path.Combine(destination, Path.GetFileName(entry));
                if (Directory.Exists(entry)) CopyRelease(entry, target);
                else File.Copy(entry, target);
            }
        }

        string PrepareLocalRun(string home, PortActivation current)
        {
            var runtime = Path.Combine(home, "runtime");
            EnsureDirectory(runtime);
            var target = Path.Combine(runtime, current.Release.Sha256.ToLowerInvariant());
            CheckPath(target);
            if (!Directory.Exists(target))
            {
                var temp = Path.Combine(runtime, Guid.NewGuid().ToString("N"));
                try { CopyRelease(ReleasePath(current.Release), temp); Directory.Move(temp, target); }
                finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
            }
            var executable = Path.Combine(target, current.Release.EntryPoint);
            CheckPath(executable);
            VerifyMachine(executable, current.Release.Architecture);
            if (!Sha256Text.Same(TreeHash(target), current.TreeSha256))
                throw new InvalidDataException("La copia di avvio è cambiata. Il port deve salvare i propri dati fuori dalla cartella degli eseguibili.");
            return executable;
        }

        internal static readonly string[] LarpArguments = { "run", "{game_exe}", "--execute" };

        bool UsesLarpProfile(PortRelease release)
        {
            if (!("/" + release.EntryPoint).EndsWith("/bin/larp.exe", StringComparison.OrdinalIgnoreCase)) return false;
            var executable = Path.Combine(ReleasePath(release), release.EntryPoint);
            var script = Path.Combine(Path.GetDirectoryName(executable), "launch.ps1");
            CheckPath(script);
            if (!File.Exists(script)) return false;
            using (var stream = File.OpenRead(script))
            {
                if (stream.Length > ManifestLimit) return false;
                string text = Encoding.UTF8.GetString(ReadBounded(stream));
                return text.IndexOf("@('run',", StringComparison.Ordinal) >= 0 &&
                    text.IndexOf("'--execute'", StringComparison.Ordinal) >= 0 &&
                    text.IndexOf("LARP_DATA_DIR", StringComparison.Ordinal) >= 0 &&
                    text.IndexOf("LARP_CACHE_DIR", StringComparison.Ordinal) >= 0;
            }
        }

        public string[] SuggestedArguments(string id)
        {
            var state = State(id).Current ?? throw new InvalidDataException("Port non installato.");
            return UsesLarpProfile(state.Release) ? LarpArguments.ToArray() : Array.Empty<string>();
        }

        internal static string BuildPortArguments(string[] arguments, GameInfo game, string saveDirectory = null)
        {
            if (arguments.Length > 40 || arguments.Any(arg => arg == null || arg.Length > 2048 || arg.Any(char.IsControl)))
                throw new InvalidDataException("Il profilo contiene troppi argomenti o caratteri non validi.");
            var rendered = new List<string>();
            foreach (var arg in arguments)
            {
                var value = arg;
                if (arg == "{save_dir}")
                    value = saveDirectory ?? throw new InvalidOperationException("Nessuna cartella salvataggi configurata per il port.");
                else if (arg == "{game_exe}" || arg == "{game_dir}")
                {
                    if (game == null || !game.Ok || string.IsNullOrEmpty(game.Exe) || !File.Exists(game.Exe))
                        throw new InvalidOperationException("Indica il file della tua copia autorizzata nella sezione File di gioco.");
                    value = arg == "{game_exe}" ? game.Exe : game.Dir;
                }
                rendered.Add(QuotePortArgument(value));
            }
            return string.Join(" ", rendered);
        }

        static string QuotePortArgument(string value)
        {
            var quoted = new StringBuilder().Append('"');
            int slashes = 0;
            foreach (char ch in value)
            {
                if (ch == '\\') { slashes++; continue; }
                quoted.Append('\\', ch == '"' ? slashes * 2 + 1 : slashes).Append(ch);
                slashes = 0;
            }
            return quoted.Append('\\', slashes * 2).Append('"').ToString();
        }

        Process launchedPort;
        readonly object launchLock = new object();

        public bool IsRunning
        {
            get { lock (launchLock) return launchedPort != null && !launchedPort.HasExited; }
        }

        public void Launch(string id, string modPath = null, GameInfo game = null, string[] arguments = null, bool fromPackageRoot = false)
        {
            var home = Home(id);
            CheckPath(home);
            using (Lock(home))
            {
                var current = State(id).Current;
                var compatibility = Compatibility(current.Release);
                if (compatibility != null) throw new InvalidOperationException(compatibility);
                var executable = VerifyExecutable(current);
                bool documentedLarp = UsesLarpProfile(current.Release);
                string sharedSave = Saves.SharedSaveTarget(Saves.TitleOf(game));
                if (modPath != null) executable = PrepareModRun(home, current, modPath);
                else if (current.Release.DataContract == "local-import") executable = PrepareLocalRun(home, current);
                var working = modPath == null ? Path.Combine(home, "data") : Path.Combine(home, "mod-data", Path.GetFileNameWithoutExtension(modPath));
                EnsureDirectory(working);
                string args = BuildPortArguments(arguments ?? (documentedLarp ? LarpArguments : Array.Empty<string>()), game,
                    sharedSave ?? Path.Combine(working, "saves"));
                string workingDirectory = (modPath != null || current.Release.DataContract == "local-import") ? Path.GetDirectoryName(executable) : working;
                if (fromPackageRoot)
                {
                    workingDirectory = executable;
                    foreach (var segment in current.Release.EntryPoint.Split('/'))
                        workingDirectory = Path.GetDirectoryName(workingDirectory);
                }
                else if (documentedLarp) workingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(executable));
                var start = new ProcessStartInfo(executable, args) { WorkingDirectory = workingDirectory, UseShellExecute = false };
                foreach (var name in new[] { "config", "cache", "saves", "temp" })
                {
                    var directory = name == "saves" && sharedSave != null ? sharedSave : Path.Combine(working, name);
                    EnsureDirectory(directory);
                    start.EnvironmentVariables["PORT_" + name.ToUpperInvariant() + "_DIR"] = directory;
                    if (name == "temp")
                    {
                        start.EnvironmentVariables["TEMP"] = directory;
                        start.EnvironmentVariables["TMP"] = directory;
                    }
                }
                if (documentedLarp)
                {
                    start.EnvironmentVariables["LARP_CACHE_DIR"] = Path.Combine(working, "cache");
                    start.EnvironmentVariables["LARP_DATA_DIR"] = sharedSave == null ? Path.Combine(working, "saves") : P.Data;
                }
                if (game != null && game.Ok)
                {
                    start.EnvironmentVariables["PORT_GAME_DIR"] = game.Dir;
                    start.EnvironmentVariables["PORT_GAME_EXE"] = game.Exe;
                }
                launchedPort?.Dispose();
                launchedPort = null;
                launchedPort = Process.Start(start) ?? throw new InvalidOperationException("Il port non si è avviato.");
                if (launchedPort.WaitForExit(600))
                    throw new InvalidOperationException("Il port si è chiuso subito (codice " +
                        launchedPort.ExitCode + "). Controlla che l’eseguibile scelto sia quello di avvio del pacchetto.");
            }
        }
    }
}

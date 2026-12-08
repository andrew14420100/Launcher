using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace GimzzyLauncher
{
    internal sealed class ModPreview
    {
        public string Name;
        public string Sha256;
        public string Layout;
        public string BlockReason;
        public bool GimzzyShaders;
        public bool HasNativeProgram;
        public string[] Files;
        public Dictionary<string, string> Instructions;
    }

    internal sealed partial class PortManager
    {
        static readonly HashSet<string> ModAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".ini", ".cfg", ".json", ".xml", ".yaml", ".yml", ".toml", ".txt",
            ".png", ".jpg", ".jpeg", ".dds", ".tga", ".bmp", ".webp", ".wav", ".ogg",
            ".obj", ".mtl", ".gltf", ".glb", ".bin", ".dat", ".pak"
        };
        static readonly HashSet<string> InstructionTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".txt", ".md", ".markdown", ".rst"
        };

        string ModsDirectory => Path.Combine(root, "_mods");

        static bool IsInstruction(ZipArchiveEntry entry)
        {
            return InstructionTypes.Contains(Path.GetExtension(entry.Name)) &&
                Regex.IsMatch(Path.GetFileNameWithoutExtension(entry.Name),
                    @"\A(read[ _.-]?me|install(?:ation)?|instructions?|istruzioni|leggimi|guide|guida|how[-_ ]?to)(?:\z|[ _.-])",
                    RegexOptions.IgnoreCase);
        }

        public ModPreview InspectMod(string path)
        {
            using (var stream = OpenPackage(path))
            {
                var hash = Hash(stream);
                stream.Position = 0;
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                {
                    ValidateArchive(zip, null);
                    var preview = InspectModArchive(zip);
                    preview.Name = Path.GetFileNameWithoutExtension(path);
                    preview.Sha256 = hash;
                    return preview;
                }
            }
        }

        static ModPreview InspectModArchive(ZipArchive zip)
        {
            var entries = zip.Entries.Where(e => !e.FullName.EndsWith("/")).ToArray();
            var docs = entries.Where(IsInstruction).OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).Take(12);
            var instructions = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var doc in docs)
            {
                using (var input = doc.Open())
                using (var reader = new StreamReader(input, Encoding.UTF8, true))
                {
                    var buffer = new char[16385];
                    var length = reader.ReadBlock(buffer, 0, buffer.Length);
                    instructions.Add(doc.FullName, new string(buffer, 0, Math.Min(length, 16384)) +
                        (length > 16384 ? "\n\n[Anteprima limitata ai primi 16.384 caratteri]" : ""));
                }
            }
            var files = entries.Where(e => !IsInstruction(e)).ToArray();
            string prefix = "";
            if (files.Length != 0 && !files.All(e => e.FullName.StartsWith("mods/", StringComparison.OrdinalIgnoreCase)))
            {
                var first = files[0].FullName.Split('/')[0] + "/";
                if (files.All(e => e.FullName.StartsWith(first + "mods/", StringComparison.OrdinalIgnoreCase))) prefix = first;
            }
            var validLayout = files.Length != 0 && files.All(e => e.FullName.StartsWith(prefix + "mods/", StringComparison.OrdinalIgnoreCase));
            string reason = !validLayout ? "Per l’avvio automatico il pacchetto deve contenere i dati sotto mods/." :
                files.Any(e => !ModAssets.Contains(Path.GetExtension(e.Name))) ? "Il pacchetto include tipi di file che questa modalità non applica." : null;
            return new ModPreview { Layout = prefix, BlockReason = reason, GimzzyShaders = IsShaderPack(files),
                HasNativeProgram = files.Any(e => new[] { ".exe", ".dll", ".asi", ".sys" }.Contains(Path.GetExtension(e.Name), StringComparer.OrdinalIgnoreCase)),
                Instructions = instructions,
                Files = files.Select(e => e.FullName).ToArray() };
        }

        static readonly Regex ShaderFile = new Regex(@"\A[0-9a-f]{16}\.(vertex|pixel|compute|mesh)\.(dxil|views|interface)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static bool IsShaderPack(ZipArchiveEntry[] files)
        {
            if (files.Length == 0 || !files.All(e => ShaderFile.IsMatch(e.Name))) return false;
            var folder = files[0].FullName.Substring(0, files[0].FullName.Length - files[0].Name.Length);
            if (folder.Length > 0 && !folder.TrimEnd('/').Split('/').Last().Equals("shader-replace", StringComparison.OrdinalIgnoreCase)) return false;
            if (files.Any(e => e.FullName != folder + e.Name)) return false;
            var shaders = new HashSet<string>(files.Where(e => e.Name.EndsWith(".dxil", StringComparison.OrdinalIgnoreCase))
                .Select(e => Path.GetFileNameWithoutExtension(e.Name)), StringComparer.OrdinalIgnoreCase);
            return shaders.Count > 0 && files.All(e => shaders.Contains(Path.GetFileNameWithoutExtension(e.Name)));
        }

        public string PrepareGimzzyShaders(string modPath, string baseline)
        {
            using (var stream = OpenMod(modPath))
            {
                if (!Path.GetFileNameWithoutExtension(modPath).EndsWith("-" + Hash(stream).Substring(0, 12), StringComparison.Ordinal))
                    throw new InvalidDataException("Lo ZIP della mod è cambiato dopo l'importazione.");
                stream.Position = 0;
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                {
                    ValidateArchive(zip, null);
                    var preview = InspectModArchive(zip);
                    if (!preview.GimzzyShaders)
                        throw new InvalidDataException("Per GIMZZY incluso serve uno ZIP di shader sostitutivi. Consulta le istruzioni della mod.");
                    var stage = Path.Combine(root, "_gimzzy-shaders", Guid.NewGuid().ToString("N"));
                    try
                    {
                        if (!Directory.Exists(baseline)) throw new DirectoryNotFoundException("Manca la cartella shader-replace di GIMZZY.");
                        CopyRelease(baseline, stage);
                        foreach (var file in preview.Files)
                        {
                            var entry = zip.GetEntry(file);
                            if (entry.Length > 32L * 1024 * 1024) throw new InvalidDataException("File shader oltre 32 MiB.");
                            using (var input = entry.Open())
                            using (var output = new FileStream(Path.Combine(stage, entry.Name.ToLowerInvariant()), FileMode.Create))
                            {
                                int header = 0;
                                if (entry.Name.EndsWith(".dxil", StringComparison.OrdinalIgnoreCase))
                                {
                                    byte[] magic;
                                    using (var reader = new BinaryReader(input, Encoding.UTF8, true)) magic = reader.ReadBytes(4);
                                    if (Encoding.ASCII.GetString(magic) != "DXBC")
                                        throw new InvalidDataException("Contenitore shader DXIL non riconosciuto: " + entry.Name);
                                    output.Write(magic, 0, magic.Length);
                                    header = magic.Length;
                                }
                                if (CopyBounded(input, output, entry.Length - header) != entry.Length - header)
                                    throw new InvalidDataException("Dimensione shader non corrispondente.");
                            }
                        }
                        return stage;
                    }
                    catch
                    {
                        if (Directory.Exists(stage)) Directory.Delete(stage, true);
                        throw;
                    }
                }
            }
        }

        public string ImportMod(string path, ModPreview preview)
        {
            EnsureDirectory(ModsDirectory);
            string slug = Regex.Replace((preview.Name ?? "").ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
            if (slug.Length > 40) slug = slug.Substring(0, 40);
            if (slug.Length == 0) slug = "mod";
            var target = Path.Combine(ModsDirectory, slug + "-" + preview.Sha256.Substring(0, 12) + ".zip");
            var stage = Path.Combine(ModsDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var input = OpenPackage(path))
                {
                    if (!Packaging.Sha256Text.Same(Hash(input), preview.Sha256))
                        throw new InvalidDataException("Lo ZIP è cambiato dopo l’anteprima.");
                    input.Position = 0;
                    if (File.Exists(target))
                    {
                        using (var existing = OpenMod(target))
                            if (!Packaging.Sha256Text.Same(Hash(existing), preview.Sha256))
                                throw new IOException("Esiste già una mod diversa con questo nome.");
                    }
                    else
                    {
                        using (var output = new FileStream(stage, FileMode.CreateNew))
                        {
                            input.CopyTo(output);
                            output.Flush(true);
                        }
                        File.Move(stage, target);
                    }
                }
                return target;
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
        }

        FileStream OpenMod(string path)
        {
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), ModsDirectory, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Mod esterna alla libreria.");
            CheckPath(path);
            return OpenPackage(path);
        }

        public string[] ImportedMods()
        {
            CheckPath(ModsDirectory);
            return Directory.Exists(ModsDirectory) ? Directory.GetFiles(ModsDirectory, "*.zip").OrderBy(p => p).ToArray() : new string[0];
        }

        internal static void ApplyMod(string runtime, ZipArchive zip)
        {
            ValidateArchive(zip, null);
            var preview = InspectModArchive(zip);
            if (preview.BlockReason != null) throw new InvalidDataException(preview.BlockReason);
            foreach (var key in preview.Files)
            {
                var inputEntry = zip.GetEntry(key);
                var relative = "mods/" + key.Substring(preview.Layout.Length + "mods/".Length);
                var destination = Path.Combine(runtime, relative.Replace('/', Path.DirectorySeparatorChar));
                EnsureDirectory(Path.GetDirectoryName(destination));
                using (var input = inputEntry.Open())
                using (var output = new FileStream(destination, FileMode.CreateNew))
                    if (CopyBounded(input, output, inputEntry.Length) != inputEntry.Length)
                        throw new InvalidDataException("Dimensione della mod non corrispondente.");
            }
        }

        string PrepareModRun(string home, PortActivation current, string modPath)
        {
            var runs = Path.Combine(home, "mod-runs");
            EnsureDirectory(runs);
            var stage = Path.Combine(runs, Guid.NewGuid().ToString("N"));
            try
            {
                CopyRelease(ReleasePath(current.Release), stage);
                using (var stream = OpenMod(modPath))
                {
                    var storedName = Path.GetFileNameWithoutExtension(modPath);
                    if (!storedName.EndsWith("-" + Hash(stream).Substring(0, 12), StringComparison.Ordinal))
                        throw new InvalidDataException("Lo ZIP della mod è cambiato dopo l’importazione.");
                    stream.Position = 0;
                    using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                        ApplyMod(Path.GetDirectoryName(Path.Combine(stage, current.Release.EntryPoint)), zip);
                }
                return Path.Combine(stage, current.Release.EntryPoint);
            }
            catch
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
                throw;
            }
        }
    }
}

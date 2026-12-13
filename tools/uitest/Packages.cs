// The test ports: packages built from the engine of the launcher under test, each with a port.json that gives it its own
// name and version, so the launcher sees separate ports. Nothing third-party: only the files of this build.
using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace UiTest
{
    static class TestPackages
    {
        // A full package: the engine, its version and a file that changes from one version to the next.
        public static string Full(string dir, string engine, string id, string name, string version, string fileName = null)
        {
            var file = Path.Combine(dir, fileName ?? name.Replace(' ', '-') + "-" + version + "-full.zip");
            var top = name.Replace(' ', '-') + "-" + version;
            using (var z = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(engine, top + "/bin/larp.exe", CompressionLevel.Optimal);
                Libraries(z, engine, top);
                Add(z, top + "/bin/version.ini", "version = " + version + "\n");
                Add(z, top + "/bin/collaudo.txt", name + " " + version + "\n");
                Add(z, top + "/port.json", "{ \"schema\": 1, \"id\": \"" + id + "\", \"name\": \"" + name + "\", \"version\": \"" + version + "\", \"type\": \"full\", \"contract\": \"larp\" }\n");
            }
            return file;
        }

        // An incremental package: only the changed file, for one base version.
        public static string Update(string dir, string id, string name, string from, string to)
        {
            var file = Path.Combine(dir, name.Replace(' ', '-') + "-" + to + "-update-from-" + from + ".zip");
            using (var z = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                Add(z, "bin/version.ini", "version = " + to + "\n");
                Add(z, "bin/collaudo.txt", name + " " + to + "\n");
                Add(z, "port.json", "{ \"schema\": 1, \"id\": \"" + id + "\", \"name\": \"" + name + "\", \"version\": \"" + to + "\", \"type\": \"update\", \"base\": \"" + from + "\" }\n");
            }
            return file;
        }

        // A large full package (incompressible data beside the engine): its hashing and install last long enough to
        // close the window in the middle of them.
        public static string Large(string dir, string engine, string id, string name, string version, int megabytes)
        {
            var file = Path.Combine(dir, name.Replace(' ', '-') + "-" + version + "-full.zip");
            var top = name.Replace(' ', '-') + "-" + version;
            var rnd = new Random(20261213); var buf = new byte[1 << 20];
            using (var z = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(engine, top + "/bin/larp.exe", CompressionLevel.Optimal);
                Libraries(z, engine, top);
                Add(z, top + "/bin/version.ini", "version = " + version + "\n");
                Add(z, top + "/port.json", "{ \"schema\": 1, \"id\": \"" + id + "\", \"name\": \"" + name + "\", \"version\": \"" + version + "\", \"type\": \"full\", \"contract\": \"larp\" }\n");
                for (int f = 0; f < megabytes / 32; f++)
                    using (var s = z.CreateEntry(top + "/bin/dati/blocco" + f + ".bin", CompressionLevel.NoCompression).Open())
                        for (int i = 0; i < 32; i++) { rnd.NextBytes(buf); s.Write(buf, 0, buf.Length); }
            }
            return file;
        }

        // the libraries beside the engine (SDL3 and the others it loads): without them the launcher rightly asks before installing
        static void Libraries(ZipArchive z, string engine, string top)
        {
            foreach (var dll in Directory.GetFiles(Path.GetDirectoryName(engine), "*.dll"))
                z.CreateEntryFromFile(dll, top + "/bin/" + Path.GetFileName(dll), CompressionLevel.Optimal);
        }

        static void Add(ZipArchive z, string name, string text)
        {
            using (var w = new StreamWriter(z.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(text);
        }
    }
}

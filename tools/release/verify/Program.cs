using System;
using System.IO;
using GimzzyLauncher.Packaging;
using GimzzyLauncher.SelfUpdate;

// Uso: ReleaseVerify <launcher-update.json> <launcher-update.json.sig> <zip>
// Esce con 0 solo se un launcher installato accetterebbe questa release.
static class Program
{
    static int Main(string[] args)
    {
        if (args.Length != 3) { Console.Error.WriteLine("uso: ReleaseVerify <manifest.json> <manifest.json.sig> <zip>"); return 2; }
        var tmp = Path.Combine(Path.GetTempPath(), "gimzzy-release-verify-" + Guid.NewGuid().ToString("N"));
        try
        {
            var m = ManifestCheck.Verify(File.ReadAllBytes(args[0]), File.ReadAllBytes(args[1]), UpdateSource.GitHub());
            var zip = new FileInfo(args[2]);
            if (zip.Name != m.Asset.Name || !m.Asset.Url.EndsWith("/" + zip.Name, StringComparison.Ordinal)) throw new Exception("il nome dello ZIP non corrisponde al manifesto");
            if (zip.Length != m.Asset.Size) throw new Exception("dimensione dello ZIP diversa dal manifesto");
            if (!Sha256Text.Same(Sha256Text.OfFile(zip.FullName), m.Asset.Sha256)) throw new Exception("SHA-256 dello ZIP diverso dal manifesto");
            Directory.CreateDirectory(tmp);
            var staged = new SelfUpdater(tmp, "0.0.0").Stage(zip.FullName, m);
            Console.WriteLine("Release " + m.Version + " valida: firma, hash, dimensione e contenuto (" + string.Join(", ", Array.ConvertAll(Directory.GetFiles(staged), Path.GetFileName)) + ").");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Release NON valida: " + e.Message);
            return 1;
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
}

using System;
using System.IO;
using BimTd.Loader;

class PackageLocationTests
{
    static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "bimtd-package-location-" + Guid.NewGuid().ToString("N"));
        string assembly = Path.Combine(root, "bin", "2023", "net48", "loader", "hash", "BimTd.Loader.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(assembly));
        try
        {
            try { PackageLocation.FindRoot(assembly); throw new Exception("Missing marker accepted."); }
            catch (DirectoryNotFoundException) { }
            File.WriteAllText(Path.Combine(root, "BIMTD.package.json"), "{\"product\":\"BIM TD\"}");
            if (PackageLocation.FindRoot(assembly) != root) throw new Exception("Standalone root not found without server.");
            File.Delete(Path.Combine(root, "BIMTD.package.json"));
            File.WriteAllText(Path.Combine(root, "package.json"), "{}");
            try { PackageLocation.FindRoot(assembly); throw new Exception("Legacy root without server accepted."); }
            catch (DirectoryNotFoundException) { }
            Directory.CreateDirectory(Path.Combine(root, "server"));
            File.WriteAllText(Path.Combine(root, "server", "main.mjs"), "");
            if (PackageLocation.FindRoot(assembly) != root) throw new Exception("Legacy root not found.");
            Console.WriteLine("PASS standalone root, missing marker rejection, legacy fallback");
        }
        finally { Directory.Delete(root, true); }
    }
}

using System;
using System.IO;

namespace BimTd.Loader
{
    internal static class PackageLocation
    {
        internal static string FindRoot(string assemblyPath)
        {
            var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(assemblyPath)));
            while (directory != null)
            {
                bool standalone = File.Exists(Path.Combine(directory.FullName, "BIMTD.package.json"))
                    && Directory.Exists(Path.Combine(directory.FullName, "bin"));
                bool legacy = File.Exists(Path.Combine(directory.FullName, "package.json"))
                    && File.Exists(Path.Combine(directory.FullName, "server", "main.mjs"));
                if (standalone || legacy) return directory.FullName;
                directory = directory.Parent;
            }
            throw new DirectoryNotFoundException("BIM TD package folder not found. Reinstall the add-in.");
        }
    }
}

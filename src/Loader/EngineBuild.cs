using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BimTd.Loader
{
    [DataContract]
    public sealed class EngineBuild
    {
        [DataMember] public string product;
        [DataMember] public string version;
        [DataMember] public int year;
        [DataMember] public string runtime;
        [DataMember] public string assemblyFile;
        [DataMember] public string sha256;
        public string AssemblyPath { get; private set; }
        public static EngineBuild Read(string directory, int expectedYear, string expectedRuntime)
        {
            var text = File.ReadAllText(Path.Combine(directory, "build-info.json"), Encoding.UTF8).TrimStart('\uFEFF');
            EngineBuild build;
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text)))
                build = (EngineBuild)new DataContractJsonSerializer(typeof(EngineBuild)).ReadObject(stream);
            if (build == null || build.product != "BIM TD" || build.year != expectedYear || build.runtime != expectedRuntime || !Regex.IsMatch(build.sha256 ?? "", "\\A[A-Fa-f0-9]{64}\\z"))
                throw new InvalidDataException("The engine build does not match this Revit version and runtime.");
            var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(directory, build.assemblyFile ?? ""));
            if (!path.StartsWith(root + "revisions" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidDataException("The engine assembly path is invalid or missing.");
            string hash;
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
            if (!String.Equals(hash, build.sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The engine checksum does not match the build metadata.");
            var name = AssemblyName.GetAssemblyName(path);
            if (!Regex.IsMatch(name.Name, "\\ABimTd\\.Revit\\.R[a-f0-9]{32}\\z")) throw new InvalidDataException("The engine does not support live reload. Install a reload-compatible build.");
            build.AssemblyPath = path;
            return build;
        }
    }
}

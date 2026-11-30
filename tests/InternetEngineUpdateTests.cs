using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using BimTd.Core;
using BimTd.Revit;

// This test binary uses a fresh signing key for each run.
namespace BimTd.Revit
{
    internal static class UpdateTrust { internal static string PublicKey; }
}

class InternetEngineUpdateTests
{
    const string Feed = "https://example.invalid/releases/latest/download";
    const string OldDate = "2026-01-01T01:02:03.4567890Z";
    const string NewDate = "2026-02-01T01:02:03.4567890Z";
    static RSA key;
    static string root, metadata, oldName, oldHash, newName, newHash;
    static byte[] oldBytes, newBytes;

    static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    static Dictionary<string, object> Build(string name, string hash, string time)
    {
        return new Dictionary<string, object> {
            { "year", 2023 }, { "runtime", "net48" }, { "version", "0.3.0.0" }, { "builtUtc", time },
            { "apiFileVersion", "23.1.0.123" }, { "sha256", hash }, { "assemblyName", name }
        };
    }

    static byte[] Index(params Dictionary<string, object>[] entries)
    {
        var payload = Encoding.UTF8.GetBytes(RuntimeJson.Stringify(new { format = 1, product = "BIM TD", builds = entries }));
        var signature = key.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return Encoding.UTF8.GetBytes(RuntimeJson.Stringify(new { payload = Convert.ToBase64String(payload), signature = Convert.ToBase64String(signature) }));
    }

    static Func<Uri,int,byte[]> Source(byte[] index, byte[] asset)
    {
        return delegate(Uri uri, int limit)
        {
            if (uri.AbsoluteUri == Feed + "/latest.json") return index;
            if (asset != null && uri.AbsoluteUri == Feed + "/" + Hash(asset) + ".dll") return asset;
            throw new Exception("Unexpected asset request: " + uri.AbsolutePath);
        };
    }

    static void Assert(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    static void Reject(Action action, string label)
    {
        byte[] before = File.ReadAllBytes(metadata);
        try { action(); }
        catch (InvalidDataException)
        {
            Assert(Hash(before) == Hash(File.ReadAllBytes(metadata)), label + " preserves metadata");
            return;
        }
        throw new Exception("Expected rejection: " + label);
    }

    static void Main(string[] args)
    {
        root = Path.Combine(Path.GetTempPath(), "bimtd-engine-feed-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            oldName = Assembly.GetExecutingAssembly().GetName().Name;
            oldBytes = File.ReadAllBytes(Assembly.GetExecutingAssembly().Location);
            oldHash = Hash(oldBytes);
            newName = AssemblyName.GetAssemblyName(args[0]).Name;
            newBytes = File.ReadAllBytes(args[0]);
            newHash = Hash(newBytes);
            var old = Build(oldName, oldHash, OldDate);
            old["apiFileVersion"] = "23.0.0.10";
            old.Remove("assemblyName");
            old["product"] = "BIM TD";
            old["loaderFile"] = "loader\\existing\\BimTd.Loader.dll";
            old["loaderSha256"] = new string('F', 64);
            old["packageFormatVersion"] = 1;
            old["futureField"] = new Dictionary<string, object> { {"message", "retained"} };
            string oldFile = Path.Combine("revisions", oldHash, oldName + ".dll");
            old["assemblyFile"] = oldFile;
            old["runtimeTested"] = true;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, oldFile)));
            File.WriteAllBytes(Path.Combine(root, oldFile), oldBytes);
            metadata = Path.Combine(root, "build-info.json");
            File.WriteAllText(metadata, RuntimeJson.Stringify(old), Encoding.UTF8);

            using (key = RSA.Create())
            {
                UpdateTrust.PublicKey = key.ToXmlString(false);
                var entry = Build(newName, newHash, NewDate);
                var index = Index(entry);
                Reject(delegate { InternetEngineUpdate.Run("http://example.invalid", root, Source(index, null)); }, "HTTP");
                Reject(delegate { InternetEngineUpdate.Run("https://secret@example.invalid", root, Source(index, null)); }, "credentials");
                var envelope = (Dictionary<string, object>)RuntimeJson.Parse(Encoding.UTF8.GetString(index));
                byte[] badSignature = Convert.FromBase64String((string)envelope["signature"]);
                badSignature[0] ^= 1;
                envelope["signature"] = Convert.ToBase64String(badSignature);
                var tampered = Encoding.UTF8.GetBytes(RuntimeJson.Stringify(envelope));
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, Source(tampered, null)); }, "modified signature");
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, Source(Index(entry, entry), null)); }, "duplicate target");
                var other = Build(newName, newHash, NewDate);
                other["year"] = 2024;
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, Source(Index(other), null)); }, "other Revit target");
                other["year"] = 2023;
                other["apiFileVersion"] = "24.0.0.0";
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, Source(Index(other), null)); }, "mismatched API");
                other = Build("..\\bad", newHash, NewDate);
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, Source(Index(other), null)); }, "unsafe assembly name");
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, delegate(Uri u, int n) { return u.AbsolutePath.EndsWith(".json") ? index : oldBytes; }); }, "corrupt asset");
                other = Build("BimTd.Revit.Raaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", newHash, NewDate);
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, Source(Index(other), newBytes)); }, "signed name mismatches binary");
                other = Build(newName, newHash, OldDate);
                Reject(delegate { InternetEngineUpdate.Run(Feed, root, Source(Index(other), null)); }, "ambiguous release timestamp");
                other = Build(newName, newHash, NewDate);
                other["version"] = "0.2.0.0";
                Assert(InternetEngineUpdate.Run(Feed, root, Source(Index(other), null)).Contains("newer"), "version downgrade skipped before download");
                Assert(InternetEngineUpdate.Run(Feed, root, Source(Index(Build(oldName, oldHash, OldDate)), null)).Contains("up to date"), "running build is latest");
                var source = Source(index, newBytes);
                var results = new string[4];
                Parallel.For(0, results.Length, i => results[i] = InternetEngineUpdate.Run(Feed, root, source));
                foreach (var result in results) Assert(result.Contains("Click Reload"), "staged state visible to concurrent checks");
                var now = (Dictionary<string,object>)RuntimeJson.Parse(File.ReadAllText(metadata));
                Assert((string)now["sha256"] == newHash && Hash(File.ReadAllBytes(Path.Combine(root, (string)now["assemblyFile"]))) == newHash, "atomic target is verified revision");
                Assert((string)now["loaderSha256"] == (string)old["loaderSha256"] && (string)now["loaderFile"] == (string)old["loaderFile"], "loader metadata preserved");
                Assert((string)((Dictionary<string,object>)now["futureField"])["message"] == "retained" && !(bool)now["runtimeTested"], "unknown field preserved and test status reset");
                Assert(File.Exists(Path.Combine(root, oldFile)), "previous revision retained");
                Assert(InternetEngineUpdate.Run(Feed, root, Source(Index(Build(oldName, oldHash, OldDate)), null)).Contains("newer"), "older timestamp skipped");
                Assert(InternetEngineUpdate.Run(Feed, root, Source(index, null)).Contains("Click Reload"), "already staged build skips asset download");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}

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
        return Sign(new { format = 1, product = "BIM TD", builds = entries });
    }

    static byte[] Sign(object manifest)
    {
        var payload = Encoding.UTF8.GetBytes(RuntimeJson.Stringify(manifest));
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
                var commit = new string('a', 40);
                var advertised = Encoding.ASCII.GetBytes("0000abcd" + new string('b',40) + " HEAD\0capabilities\n0044" + commit + " refs/heads/commit-builds\n0000");
                Assert(InternetEngineUpdate.ChannelCommit(advertised) == commit, "pin downloads to the advertised commit-builds SHA");
                Reject(delegate { InternetEngineUpdate.ChannelCommit(Encoding.ASCII.GetBytes("0044" + commit + " refs/heads/commit-builds-old\n")); }, "reject a similarly named channel");
                UpdateTrust.PublicKey = key.ToXmlString(false);
                var updater = new InternetEngineUpdate(root, "2023", "net48");
                Assert(!updater.InspectInstalled().CanApply, "active engine cannot be applied again");
                var entry = Build(newName, newHash, NewDate);
                var index = Index(entry);
                var commitBuild = new { format = 1, product = "BIM TD", builds = new[] {entry},
                    sourceCommit = "invalid", setupSha256 = oldHash, supportSha256 = newHash };
                Reject(delegate { updater.Check(Feed, Source(Sign(commitBuild), null)); }, "invalid signed commit identity");
                var newerForInfo = Build(newName, newHash, NewDate);
                newerForInfo["version"] = "0.3.1.0";
                string metadataBeforeNotice = File.ReadAllText(metadata);
                var infoVersion = updater.NewerPublishedVersion(Feed, Source(Index(newerForInfo), null), System.Threading.CancellationToken.None);
                Assert(infoVersion == new Version("0.3.1.0"), "Information reads only the signed index for a newer version");
                Assert(File.ReadAllText(metadata) == metadataBeforeNotice && !Directory.Exists(Path.Combine(root, "revisions", newHash)),
                    "Information leaves the installed metadata and engine revisions untouched");
                Assert(updater.NewerPublishedVersion(Feed, Source(index, null), System.Threading.CancellationToken.None) == null,
                    "Information ignores same-version rebuilds");
                var earlier = Build(newName, newHash, NewDate);
                earlier["version"] = "0.2.9.0";
                Assert(updater.NewerPublishedVersion(Feed, Source(Index(earlier), null), System.Threading.CancellationToken.None) == null,
                    "Information ignores numerically older versions even when built later");
                Reject(delegate { updater.Check("http://example.invalid", Source(index, null)); }, "HTTP");
                Reject(delegate { updater.Check("https://secret@example.invalid", Source(index, null)); }, "credentials");
                var envelope = (Dictionary<string, object>)RuntimeJson.Parse(Encoding.UTF8.GetString(index));
                byte[] badSignature = Convert.FromBase64String((string)envelope["signature"]);
                badSignature[0] ^= 1;
                envelope["signature"] = Convert.ToBase64String(badSignature);
                var tampered = Encoding.UTF8.GetBytes(RuntimeJson.Stringify(envelope));
                Reject(delegate { updater.NewerPublishedVersion(Feed, Source(tampered, null), System.Threading.CancellationToken.None); }, "Information rejects unsigned changes");
                Reject(delegate { updater.Check(Feed, Source(tampered, null)); }, "modified signature");
                Reject(delegate { updater.Check(Feed, Source(Index(entry, entry), null)); }, "duplicate target");
                var other = Build(newName, newHash, NewDate);
                other["year"] = 2024;
                Reject(delegate { updater.NewerPublishedVersion(Feed, Source(Index(other), null), System.Threading.CancellationToken.None); }, "Information rejects another Revit year");
                var otherRuntime = Build(newName, newHash, NewDate);
                otherRuntime["runtime"] = "net8.0-windows";
                Reject(delegate { updater.NewerPublishedVersion(Feed, Source(Index(otherRuntime), null), System.Threading.CancellationToken.None); }, "Information rejects another runtime");
                Reject(delegate { updater.Check(Feed, Source(Index(other), null)); }, "other Revit target");
                other["year"] = 2023;
                other["apiFileVersion"] = "24.0.0.0";
                Reject(delegate { updater.Check(Feed, Source(Index(other), null)); }, "mismatched API");
                other = Build("..\\bad", newHash, NewDate);
                Reject(delegate { updater.Check(Feed, Source(Index(other), null)); }, "unsafe assembly name");
                Reject(delegate { updater.Check(Feed, delegate(Uri u, int n) { return u.AbsolutePath.EndsWith(".json") ? index : oldBytes; }); }, "corrupt asset");
                other = Build("BimTd.Revit.Raaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", newHash, NewDate);
                Reject(delegate { updater.Check(Feed, Source(Index(other), newBytes)); }, "signed name mismatches binary");
                other = Build(newName, newHash, OldDate);
                Reject(delegate { updater.Check(Feed, Source(Index(other), null)); }, "ambiguous release timestamp");
                other = Build(newName, newHash, NewDate);
                other["version"] = "0.2.0.0";
                Assert(updater.Check(Feed, Source(Index(other), null)).Message.Contains("newer"), "version downgrade skipped before download");
                Assert(updater.Check(Feed, Source(Index(Build(oldName, oldHash, OldDate)), null)).Message.Contains("up to date"), "running build is latest");
                var source = Source(index, newBytes);
                var results = new EngineUpdateStatus[4];
                Parallel.For(0, results.Length, i => results[i] = updater.Check(Feed, source));
                foreach (var result in results) Assert(result.CanApply && result.MatchesPublished && result.PendingHash == newHash, "concurrent checks identify the exact signed publication");
                var now = (Dictionary<string,object>)RuntimeJson.Parse(File.ReadAllText(metadata));
                Assert((string)now["sha256"] == newHash && Hash(File.ReadAllBytes(Path.Combine(root, (string)now["assemblyFile"]))) == newHash, "atomic target is verified revision");
                Assert((string)now["loaderSha256"] == (string)old["loaderSha256"] && (string)now["loaderFile"] == (string)old["loaderFile"], "loader metadata preserved");
                Assert((string)((Dictionary<string,object>)now["futureField"])["message"] == "retained" && !(bool)now["runtimeTested"], "unknown field preserved and test status reset");
                Assert(File.Exists(Path.Combine(root, oldFile)), "previous revision retained");
                var behind = updater.Check(Feed, Source(Index(Build(oldName, oldHash, OldDate)), null));
                Assert(behind.CanApply && !behind.MatchesPublished, "older publication keeps the local staged update without marking it verified online");
                Assert(updater.Check(Feed, Source(index, null)).CanApply, "already staged build skips asset download");
                Assert(updater.InspectInstalled().PendingHash == newHash, "pending revision verifies offline");
                now["builtUtc"] = "2025-01-01T00:00:00Z";
                File.WriteAllText(metadata, RuntimeJson.Stringify(now));
                Assert(!updater.InspectInstalled().CanApply, "older local revision cannot be applied");
                now["builtUtc"] = NewDate;
                now["year"] = 2024;
                now["apiFileVersion"] = "24.0.0.0";
                File.WriteAllText(metadata, RuntimeJson.Stringify(now));
                Reject(delegate { updater.InspectInstalled(); }, "offline pending for a different Revit year");
                now["year"] = 2023;
                now["apiFileVersion"] = "23.0.0.0";
                File.WriteAllText(metadata, RuntimeJson.Stringify(now));
                File.WriteAllBytes(Path.Combine(root, (string)now["assemblyFile"]), oldBytes);
                Reject(delegate { updater.InspectInstalled(); }, "corrupt offline pending engine");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}

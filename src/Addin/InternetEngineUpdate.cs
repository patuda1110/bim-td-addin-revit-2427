using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using BimTd.Core;

namespace BimTd.Revit
{
    internal sealed class EngineUpdateStatus
    {
        internal readonly string Message;
        internal readonly string PendingHash;
        internal readonly bool MatchesPublished;
        internal bool CanApply { get { return PendingHash != null; } }

        internal EngineUpdateStatus(string message, string pendingHash = null, bool matchesPublished = false)
        {
            Message = message;
            PendingHash = pendingHash;
            MatchesPublished = matchesPublished;
        }
    }

    internal sealed class InternetEngineUpdate
    {
        const string Repository = "patuda1110/bim-td-addin-revit-2427";
        const int IndexLimit = 65536;
        const int EngineLimit = 32 * 1024 * 1024;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        readonly Build running;
        readonly string metadata;
        internal readonly string BuildDirectory;

        internal InternetEngineUpdate(string directory, string year, string runtime)
        {
            BuildDirectory = Path.GetFullPath(directory);
            metadata = Path.Combine(BuildDirectory, "build-info.json");
            running = ReadLocal(metadata);
            if (running.Name != Assembly.GetExecutingAssembly().GetName().Name ||
                running.Year.ToString(CultureInfo.InvariantCulture) != year || running.Runtime != runtime)
                throw new InvalidDataException("The installed metadata no longer matches the running engine.");
        }

        internal EngineUpdateStatus InspectInstalled()
        {
            return InstalledStatus(ReadLocal(metadata));
        }

        EngineUpdateStatus InstalledStatus(Build local, bool matchesPublished = false)
        {
            int order = Compare(running, local);
            if (order > 0)
                return new EngineUpdateStatus("bimTD " + local.VersionText + " is ready to load.", local.Hash, matchesPublished);
            if (order < 0)
                return new EngineUpdateStatus("The running bimTD engine is newer than the installed build.");
            return new EngineUpdateStatus("bimTD " + running.VersionText + " is up to date.");
        }

        internal EngineUpdateStatus Check(CancellationToken cancellation)
        {
            return Check(OfficialFeed(cancellation), (uri, limit) => Download(uri, limit, cancellation), cancellation);
        }

        internal Version NewerPublishedVersion(CancellationToken cancellation)
        {
            return NewerPublishedVersion(OfficialFeed(cancellation), (uri, limit) => Download(uri, limit, cancellation), cancellation);
        }

        static string OfficialFeed(CancellationToken cancellation)
        {
            var address = new Uri("https://github.com/" + Repository + ".git/info/refs?service=git-upload-pack");
            var refs = Download(address, 1024 * 1024, cancellation);
            return "https://raw.githubusercontent.com/" + Repository + "/" + ChannelCommit(refs) + "/";
        }

        internal static string ChannelCommit(byte[] refs)
        {
            // Git's read-only advertisement resolves the branch before the CDN serves any files.
            var matches = Regex.Matches(Encoding.ASCII.GetString(refs),
                @"(?:\A|\n)[0-9a-f]{4}(?<commit>[0-9a-f]{40}) refs/heads/commit-builds(?=[\x00\r\n])");
            if (matches.Count != 1) throw new InvalidDataException("GitHub did not identify the current bimTD update commit.");
            return matches[0].Groups["commit"].Value;
        }

        internal Version NewerPublishedVersion(string feedBaseUrl, Func<Uri, int, byte[]> download, CancellationToken cancellation)
        {
            var release = ReadPublishedBuild(FeedRoot(feedBaseUrl), download, cancellation);
            if (Compare(running, release) <= 0 || release.Version <= running.Version) return null;
            return Compare(ReadLocal(metadata), release) >= 0 ? release.Version : null;
        }

        static Uri FeedRoot(string feedBaseUrl)
        {
            var feed = new Uri(feedBaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
            RequireHttps(feed);
            if (feed.Query.Length != 0 || feed.Fragment.Length != 0)
                throw new InvalidDataException("Use a public HTTPS feed address without a query string or fragment.");
            return feed;
        }

        Build ReadPublishedBuild(Uri feed, Func<Uri, int, byte[]> download, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var index = download(new Uri(feed, "latest.json"), IndexLimit);
            cancellation.ThrowIfCancellationRequested();
            return ReadRelease(index, running);
        }

        internal EngineUpdateStatus Check(string feedBaseUrl, Func<Uri, int, byte[]> download, CancellationToken cancellation = default(CancellationToken))
        {
            var feed = FeedRoot(feedBaseUrl);
            var local = ReadLocal(metadata);
            var release = ReadPublishedBuild(feed, download, cancellation);
            EngineUpdateStatus status = CompareRelease(local, release);
            if (status != null) return status;

            if (release.SetupHash != null && local.Year >= 2024)
            {
                string package = Path.GetFullPath(Path.Combine(BuildDirectory, "..", "..", ".."));
                string marker = Path.Combine(package, "BIMTD.package.json");
                if (File.Exists(marker))
                {
                    var info = ParseObject(File.ReadAllBytes(marker));
                    object support;
                    if (!info.TryGetValue("supportSha256", out support) || !Equals(support, release.SupportHash))
                        return UpdatePackage(feed, release, package, download, cancellation);
                }
            }

            byte[] bytes = download(new Uri(feed, release.Hash + ".dll"), EngineLimit);
            if (bytes.Length == 0 || bytes.Length > EngineLimit || Hash(bytes) != release.Hash)
                throw new InvalidDataException("The downloaded engine does not match its signed checksum.");
            using (AcquireLock(Path.Combine(BuildDirectory, ".internet-update.lock")))
            {
                cancellation.ThrowIfCancellationRequested();
                local = ReadLocal(metadata);
                status = CompareRelease(local, release);
                if (status != null) return status;
                Stage(BuildDirectory, metadata, local, release, bytes);
                return InstalledStatus(release, true);
            }
        }

        static EngineUpdateStatus UpdatePackage(Uri feed, Build target, string package,
            Func<Uri, int, byte[]> download, CancellationToken cancellation)
        {
            const int limit = 96 * 1024 * 1024;
            byte[] bytes = download(new Uri(feed, target.SetupHash + ".exe"), limit);
            if (bytes.Length == 0 || bytes.Length > limit || Hash(bytes) != target.SetupHash)
                throw new InvalidDataException("The package does not match its signed checksum.");
            string file = Path.Combine(Path.GetTempPath(), "bimTD-" + Guid.NewGuid().ToString("N") + ".exe");
            string warning;
            try
            {
                using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    output.Write(bytes, 0, bytes.Length);
                using (var locked = File.OpenRead(file))
                using (var sha = SHA256.Create())
                {
                    if (Hex(sha.ComputeHash(locked)) != target.SetupHash) throw new InvalidDataException("The cached update changed.");
                    cancellation.ThrowIfCancellationRequested();
                    var start = new ProcessStartInfo(file, "--update-installed " + target.Year.ToString(CultureInfo.InvariantCulture) +
                        " " + target.Runtime + " \"" + package + "\"") { UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8 };
                    using (var process = Process.Start(start))
                    {
                        warning = process.StandardError.ReadToEnd().Trim();
                        process.WaitForExit();
                        if (process.ExitCode != 0) throw new IOException(warning);
                    }
                }
            }
            finally { RemoveTemporaryInstaller(file); }
            if (!String.IsNullOrEmpty(warning))
                return new EngineUpdateStatus("bimTD " + target.VersionText + " is installed. Restart Revit.\r\n\r\n" + warning);
            return new EngineUpdateStatus("bimTD " + target.VersionText + " and its MCP server are installed. Restart Revit and Claude Desktop to use them.");
        }

        static void RemoveTemporaryInstaller(string path)
        {
            // Windows may retain the executable image briefly after the installer exits.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try { File.Delete(path); return; }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
                if (attempt < 4) Thread.Sleep(200);
            }
        }

        EngineUpdateStatus CompareRelease(Build local, Build release)
        {
            var installed = InstalledStatus(local, local.Hash == release.Hash);
            int installedOrder = Compare(local, release);
            int runningOrder = Compare(running, release);
            if (installedOrder > 0 && runningOrder > 0) return null;
            if (installed.CanApply) return installed;
            if (installedOrder < 0 || runningOrder < 0)
                return new EngineUpdateStatus("Your bimTD engine is newer than this published build.");
            return installed;
        }

        sealed class Build
        {
            internal Dictionary<string, object> Fields;
            internal int Year;
            internal string Runtime, Hash, Name, VersionText, TimeText, Api, SupportHash, SetupHash;
            internal Version Version;
            internal DateTimeOffset Time;
        }

        static Build ReadLocal(string path)
        {
            byte[] bytes;
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                bytes = ReadLimited(input, IndexLimit);
            var fields = ParseObject(bytes);
            if (Field(fields, "product") != "BIM TD")
                throw new InvalidDataException("The installed build metadata is for another product.");
            var build = ParseBuild(fields);
            string relative = Field(fields, "assemblyFile").Replace('/', '\\');
            build.Name = Path.GetFileNameWithoutExtension(relative);
            ValidateName(build.Name);
            string expected = Path.Combine("revisions", build.Hash, build.Name + ".dll");
            if (!String.Equals(expected, relative, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The installed engine path does not match its build metadata.");
            string assembly = Path.Combine(Path.GetDirectoryName(path), expected);
            VerifyAssembly(assembly, build);
            return build;
        }

        static Build ReadRelease(byte[] index, Build local)
        {
            if (index.Length > IndexLimit) throw new InvalidDataException("The update index is too large.");
            var envelope = ParseObject(index);
            byte[] payload = Convert.FromBase64String(Field(envelope, "payload"));
            byte[] signature = Convert.FromBase64String(Field(envelope, "signature"));
            using (var rsa = RSA.Create())
            {
                rsa.FromXmlString(UpdateTrust.PublicKey);
                if (!rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    throw new InvalidDataException("The release signature is invalid.");
            }
            var manifest = ParseObject(payload);
            if (Integer(manifest, "format") != 1 || Field(manifest, "product") != "BIM TD")
                throw new InvalidDataException("The release index has an unsupported product or format.");
            object value;
            object[] entries = manifest.TryGetValue("builds", out value) ? value as object[] : null;
            if (entries == null) throw new InvalidDataException("The release index is missing its builds.");
            Build result = null;
            foreach (object entry in entries)
            {
                var fields = entry as Dictionary<string, object>;
                if (fields == null) throw new InvalidDataException("The release index contains an invalid build.");
                if (Integer(fields, "year") != local.Year || Field(fields, "runtime") != local.Runtime) continue;
                if (result != null) throw new InvalidDataException("The release index contains duplicate builds for this Revit target.");
                result = ParseBuild(fields);
                result.Name = Field(fields, "assemblyName");
                ValidateName(result.Name);
            }
            if (result == null) throw new InvalidDataException("No published build matches Revit " + local.Year + " (" + local.Runtime + ").");
            if (manifest.ContainsKey("sourceCommit"))
            {
                if (!Regex.IsMatch(Field(manifest, "sourceCommit"), @"\A[0-9a-f]{40}\z"))
                    throw new InvalidDataException("Invalid source commit.");
                result.SetupHash = Field(manifest, "setupSha256");
                result.SupportHash = Field(manifest, "supportSha256");
                if (!Regex.IsMatch(result.SetupHash, @"\A[A-F0-9]{64}\z") || !Regex.IsMatch(result.SupportHash, @"\A[A-F0-9]{64}\z"))
                    throw new InvalidDataException("Invalid signed package metadata.");
            }
            return result;
        }

        static Build ParseBuild(Dictionary<string, object> fields)
        {
            var build = new Build();
            build.Fields = fields;
            build.Year = Integer(fields, "year");
            build.Runtime = Field(fields, "runtime");
            bool compatible = build.Year >= 2022 && build.Year <= 2027 &&
                (build.Year <= 2024 ? build.Runtime == "net48" :
                 build.Runtime == "net10.0-windows" || (build.Year < 2027 && build.Runtime == "net8.0-windows"));
            build.Api = Field(fields, "apiFileVersion");
            Version api;
            if (!compatible || !Version.TryParse(build.Api, out api) || api.Major != build.Year - 2000)
                throw new InvalidDataException("The Revit year, runtime or API version is incompatible.");
            build.Hash = Field(fields, "sha256").ToUpperInvariant();
            if (!Regex.IsMatch(build.Hash, @"\A[0-9A-F]{64}\z"))
                throw new InvalidDataException("The engine checksum is invalid.");
            build.VersionText = Field(fields, "version");
            build.TimeText = Field(fields, "builtUtc");
            if (!Version.TryParse(build.VersionText, out build.Version) ||
                !DateTimeOffset.TryParseExact(build.TimeText, new[] { "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'" },
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out build.Time))
                throw new InvalidDataException("The engine version or UTC build timestamp is invalid.");
            return build;
        }

        static int Compare(Build baseline, Build candidate)
        {
            if (baseline.Year != candidate.Year || baseline.Runtime != candidate.Runtime)
                throw new InvalidDataException("The installed build does not match the running Revit year and runtime.");
            if (baseline.Hash == candidate.Hash)
            {
                if (baseline.Name != candidate.Name || baseline.Version != candidate.Version)
                    throw new InvalidDataException("The build metadata disagrees with the engine identity.");
                return 0;
            }
            if (baseline.Name == candidate.Name)
                throw new InvalidDataException("Different engine revisions must have distinct assembly identities.");
            if (candidate.Version < baseline.Version || candidate.Time < baseline.Time) return -1;
            if (candidate.Version == baseline.Version && candidate.Time == baseline.Time)
                throw new InvalidDataException("Two different engines have the same version and build timestamp.");
            return 1;
        }

        static void Stage(string directory, string metadata, Build local, Build release, byte[] bytes)
        {
            string relative = Path.Combine("revisions", release.Hash, release.Name + ".dll");
            string target = Path.Combine(directory, relative);
            string temp = Path.Combine(directory, ".update-" + Guid.NewGuid().ToString("N"));
            string pending = temp + ".json";
            try
            {
                if (File.Exists(target)) VerifyAssembly(target, release);
                else
                {
                    File.WriteAllBytes(temp, bytes);
                    VerifyAssembly(temp, release);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Move(temp, target);
                }
                var fields = local.Fields;
                fields["version"] = release.VersionText;
                fields["builtUtc"] = release.TimeText;
                fields["apiFileVersion"] = release.Api;
                fields["sha256"] = release.Hash;
                fields["assemblyFile"] = relative;
                fields["runtimeTested"] = false;
                File.WriteAllText(pending, RuntimeJson.Stringify(fields), Utf8);
                File.Replace(pending, metadata, null);
            }
            finally
            {
                File.Delete(temp);
                File.Delete(pending);
            }
        }

        static void VerifyAssembly(string file, Build build)
        {
            using (var stream = File.OpenRead(file))
            using (var sha = SHA256.Create())
            {
                if (Hex(sha.ComputeHash(stream)) != build.Hash || AssemblyName.GetAssemblyName(file).Name != build.Name)
                    throw new InvalidDataException("The engine file does not match its expected checksum or assembly identity.");
            }
        }

        static FileStream AcquireLock(string path)
        {
            var elapsed = Stopwatch.StartNew();
            while (true)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
                catch (IOException ex)
                {
                    int reason = ex.HResult & 0xffff;
                    if ((reason != 32 && reason != 33) || elapsed.ElapsedMilliseconds >= 5000) throw;
                    Thread.Sleep(75);
                }
            }
        }

        static Dictionary<string, object> ParseObject(byte[] bytes)
        {
            var result = RuntimeJson.Parse(Utf8.GetString(bytes).TrimStart('\uFEFF')) as Dictionary<string, object>;
            if (result == null) throw new InvalidDataException("Expected a JSON object in the build metadata.");
            return result;
        }

        static string Field(Dictionary<string, object> fields, string name)
        {
            object value;
            var text = fields.TryGetValue(name, out value) ? value as string : null;
            if (String.IsNullOrWhiteSpace(text)) throw new InvalidDataException("Invalid build metadata field: " + name + ".");
            return text;
        }

        static int Integer(Dictionary<string, object> fields, string name)
        {
            object value;
            if (fields.TryGetValue(name, out value))
            {
                if (value is int) return (int)value;
                if (value is long && (long)value >= Int32.MinValue && (long)value <= Int32.MaxValue) return (int)(long)value;
            }
            throw new InvalidDataException("Invalid integer in build metadata: " + name + ".");
        }

        static void ValidateName(string name)
        {
            if (!Regex.IsMatch(name, @"\ABimTd\.Revit\.R[a-f0-9]{32}\z"))
                throw new InvalidDataException("The engine assembly name is invalid.");
        }

        static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes));
        }

        static string Hex(byte[] digest) { return BitConverter.ToString(digest).Replace("-", ""); }

        static void RequireHttps(Uri uri)
        {
            if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
                throw new InvalidDataException("The release address must use HTTPS without embedded credentials.");
        }

        static byte[] Download(Uri address, int limit, CancellationToken cancellation)
        {
            var stopwatch = Stopwatch.StartNew();
            for (int redirects = 0; redirects <= 5; redirects++)
            {
                cancellation.ThrowIfCancellationRequested();
                RequireHttps(address);
                int timeout = (limit > EngineLimit ? 600000 : 60000) - (int)stopwatch.ElapsedMilliseconds;
                if (timeout <= 0) throw new IOException("The update download timed out.");
                var request = (HttpWebRequest)WebRequest.Create(address);
                request.Method = "GET";
                request.UserAgent = "BIM-TD-Engine-Updater";
                request.AllowAutoRedirect = false;
                request.Credentials = null;
                request.UseDefaultCredentials = false;
                request.Timeout = timeout;
                request.ReadWriteTimeout = Math.Min(15000, timeout);
                using (cancellation.Register(request.Abort))
                using (var timer = new Timer(delegate { request.Abort(); }, null, timeout, Timeout.Infinite))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                    {
                        Uri next;
                        if (!Uri.TryCreate(address, response.Headers["Location"], out next) || String.IsNullOrEmpty(response.Headers["Location"]))
                            throw new InvalidDataException("The release server returned an invalid redirect.");
                        RequireHttps(next);
                        address = next;
                        continue;
                    }
                    if (status != 200) throw new IOException("The release server returned HTTP " + status + ".");
                    if (response.ContentLength > limit) throw new InvalidDataException("The update download exceeds its size limit.");
                    using (var input = response.GetResponseStream()) return ReadLimited(input, limit);
                }
            }
            throw new InvalidDataException("The release server returned too many redirects.");
        }

        static byte[] ReadLimited(Stream input, int limit)
        {
            var buffer = new byte[16384];
            using (var output = new MemoryStream())
            {
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + count > limit) throw new InvalidDataException("The update data exceeds its size limit.");
                    output.Write(buffer, 0, count);
                }
                return output.ToArray();
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using Microsoft.Win32.SafeHandles;

internal static class OldPackages
{
    const string Revision = @"[0-9a-f]{64}(?:-[0-9a-f]{32})?";
    internal const string PackageName = @"(?:" + Revision + @"|bimTD(?: [1-9]\d*)?)";
    const string Runtime = @"(?:net48|net(?:8|10)\.0-windows)";
    const RegexOptions MatchOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    static readonly Guid AddInId = new Guid("d5ddba02-6966-4e40-bc43-7d1bb8ba8a2c");

    static string Year(int year)
    {
        if (year < 2024 || year > 2027) throw new ArgumentOutOfRangeException("year");
        return year.ToString(CultureInfo.InvariantCulture);
    }

    static string Location(string variable)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        if (String.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) throw new IOException(variable);
        return Path.GetFullPath(path);
    }

    static void CheckLinks(string path)
    {
        for (var part = path; part != null; part = Path.GetDirectoryName(part))
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Đường dẫn có liên kết: " + part);
    }

    static bool Missing(string path)
    {
        try { File.GetAttributes(path); return false; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
    }

    static string DirectChild(string parent, string name)
    {
        var path = Path.GetFullPath(Path.Combine(parent, name));
        if (!Paths.Equals(Path.GetDirectoryName(path), parent)) throw new InvalidDataException(path);
        return path;
    }

    static Dictionary<string, object> Metadata(string file)
    {
        CheckLinks(file);
        if (new FileInfo(file).Length > 65536) throw new InvalidDataException(file);
        return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
    }

    static string Value(Dictionary<string, object> values, string key)
    {
        object value;
        return values != null && values.TryGetValue(key, out value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
    }

    // A revision-looking name by itself does not establish ownership.
    static bool IsPackage(string package, int year, string registeredLoader)
    {
        var marker = Path.Combine(package, "BIMTD.package.json");
        if (Missing(marker)) return false;
        var info = Metadata(marker);
        var runtime = Value(info, "runtime");
        if (Value(info, "product") != "BIM TD" || Value(info, "year") != Year(year) ||
            Value(info, "packageFormatVersion") != "1" || !Regex.IsMatch(runtime ?? "", "^" + Runtime + "$", MatchOptions)) return false;
        var build = Path.Combine(package, "bin", Year(year), runtime);
        var metadata = Path.Combine(build, "build-info.json");
        if (Missing(metadata)) return false;
        info = Metadata(metadata);
        var hash = Value(info, "loaderSha256");
        if (Value(info, "product") != "BIM TD" || Value(info, "year") != Year(year) ||
            Value(info, "runtime") != runtime || !Regex.IsMatch(hash ?? "", "^[a-f0-9]{64}$", MatchOptions)) return false;
        var relative = Path.Combine("loader", hash, "BimTd.Loader.dll");
        if (!Paths.Equals(Value(info, "loaderFile"), relative)) return false;
        var loader = Path.Combine(build, relative);
        if ((registeredLoader != null && !Paths.Equals(registeredLoader, loader)) || Missing(loader)) return false;
        CheckLinks(loader);
        using (var stream = File.OpenRead(loader))
            return Paths.Equals(Hash(stream), hash) && AssemblyName.GetAssemblyName(loader).Name == "BimTd.Loader";
    }

    internal static bool IsInstallSlot(string path, int year)
    {
        if (!Directory.Exists(path)) return false;
        CheckLinks(path);
        return IsPackage(path, year, null);
    }

    internal static string RegisteredPackage(int year)
    {
        var manifest = Path.Combine(Location("APPDATA"), @"Autodesk\Revit\Addins", Year(year), "BIMTD.Revit.addin");
        if (Missing(manifest)) return null;
        CheckLinks(manifest);
        var xml = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(manifest, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 1048576 }))
            xml.Load(reader);
        var entries = xml.SelectNodes("/RevitAddIns/AddIn");
        if (entries.Count != 1) return null;
        var entry = entries[0];
        Guid id;
        if (entry["AddInId"] == null || !Guid.TryParse(entry["AddInId"].InnerText, out id) || id != AddInId ||
            entry["FullClassName"] == null || entry["FullClassName"].InnerText.Trim() != "BimTd.Loader.App" || entry["Assembly"] == null) return null;
        var assembly = entry["Assembly"].InnerText.Trim();
        var match = Regex.Match(assembly, @"^(?<package>.+\\Revit " + Year(year) + @"\\" + PackageName + @")\\bin\\" +
            Year(year) + @"\\" + Runtime + @"\\loader\\[0-9a-f]{64}\\BimTd\.Loader\.dll$", MatchOptions);
        if (!match.Success || !Paths.Equals(Path.GetFullPath(assembly), assembly)) return null;
        var package = match.Groups["package"].Value;
        return IsPackage(package, year, assembly) ? package : null;
    }

    internal static string RegisteredYearFolder(int year)
    {
        // A damaged previous installation can still be repaired. Its location is
        // eligible for cleanup only when the manifest and package both verify.
        Year(year);
        try
        {
            var package = RegisteredPackage(year);
            return package == null ? null : Path.GetDirectoryName(package);
        }
        catch (Exception) { return null; }
    }

    static IEnumerable<string> Registrations()
    {
        var roaming = Location("APPDATA");
        var profile = Location("USERPROFILE");
        var codex = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (!String.IsNullOrEmpty(codex)) yield return Path.Combine(Location("CODEX_HOME"), "config.toml");
        yield return Path.Combine(profile, @".codex\config.toml");
        yield return Path.Combine(roaming, @"Claude\claude_desktop_config.json");
        yield return Path.Combine(Location("LOCALAPPDATA"), @"Packages\Claude_pzs8sxrjxfjjc\LocalCache\Roaming\Claude\claude_desktop_config.json");
        yield return Path.Combine(profile, @".gemini\config\mcp_config.json");
        yield return Path.Combine(profile, @".gemini\antigravity\mcp_config.json");
        yield return Path.Combine(profile, ".claude.json");
        yield return Path.Combine(profile, @".cursor\mcp.json");
        yield return Path.Combine(roaming, @"Code\User\mcp.json");
        foreach (var directory in new[] {roaming, Location("ProgramData")})
        {
            var addins = Path.Combine(directory, @"Autodesk\Revit\Addins");
            if (Missing(addins)) continue;
            foreach (var folder in Directory.GetDirectories(addins))
                if (Regex.IsMatch(Path.GetFileName(folder), @"^20\d\d$"))
                    foreach (var manifest in Directory.GetFiles(folder, "*.addin"))
                        yield return manifest;
        }
    }

    static string NormalizeReference(string text)
    {
        return Regex.Replace(text.Replace('/', '\\'), @"\\+", @"\");
    }

    static bool IsReferenced(string candidate, string destination)
    {
        // The same revision can be installed under two different user-selected roots.
        var current = new Regex(Regex.Escape(NormalizeReference(destination)) + @"(?=\\|[""'\s<]|$)", MatchOptions);
        var old = new Regex(Regex.Escape(NormalizeReference(candidate)) + @"(?=\\|[""'\s<]|$)", MatchOptions);
        foreach (var file in Registrations().Distinct(Paths))
        {
            if (Missing(file)) continue;
            if (new FileInfo(file).Length > 64 * 1024 * 1024) throw new IOException(file);
            var raw = File.ReadAllText(file);
            if (Paths.Equals(Path.GetExtension(file), ".addin")) raw = System.Net.WebUtility.HtmlDecode(raw);
            var contents = NormalizeReference(raw);
            if (old.IsMatch(current.Replace(contents, ""))) return true;
        }
        return false;
    }

    internal static Dictionary<string, HashSet<string>> KnownFiles()
    {
        var entries = new Dictionary<string, HashSet<string>>(Paths);
        using (var stream = typeof(OldPackages).Assembly.GetManifestResourceStream("KnownPackageFiles"))
        {
            if (stream == null) throw new InvalidDataException("Thiếu danh mục tệp của bộ cài.");
            using (var reader = new StreamReader(stream))
                for (var line = reader.ReadLine(); line != null; line = reader.ReadLine())
                {
                    if (!Regex.IsMatch(line, @"^[0-9a-f]{64} .+$", MatchOptions)) throw new InvalidDataException("Danh mục tệp của bộ cài không hợp lệ.");
                    var relative = line.Substring(65).Replace('/', '\\');
                    HashSet<string> hashes;
                    if (!entries.TryGetValue(relative, out hashes)) entries.Add(relative, hashes = new HashSet<string>(Paths));
                    hashes.Add(line.Substring(0, 64));
                }
        }
        if (!entries.ContainsKey("BIMTD.package.json")) throw new InvalidDataException("Danh mục tệp của bộ cài không hợp lệ.");
        return entries;
    }

    static string Hash(Stream stream)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    // Read and mark the same file handle for deletion. Deny writers and renames
    // from the hash check until the handle closes.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, ref byte deleteFile, uint length);

    static string NativePath(string path)
    {
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
    }

    static void DeleteKnownFile(string file, HashSet<string> hashes)
    {
        CheckLinks(file);
        using (var handle = CreateFile(NativePath(file), 0x80010000, 1, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero))
        {
            if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            using (var input = new FileStream(handle, FileAccess.Read))
            {
                if (!hashes.Contains(Hash(input))) return;
                byte delete = 1;
                if (!SetFileInformationByHandle(handle, 4, ref delete, 1))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
        }
    }

    static void Inventory(string folder, List<string> files, List<string> directories)
    {
        CheckLinks(folder);
        foreach (var entry in Directory.GetFileSystemEntries(folder))
        {
            DirectChild(folder, Path.GetFileName(entry));
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Đường dẫn có liên kết: " + entry);
            if ((attributes & FileAttributes.Directory) != 0) Inventory(entry, files, directories);
            else files.Add(entry);
        }
        directories.Add(folder);
    }

    sealed class PackageInUseException : IOException
    {
        internal PackageInUseException(string file) : base("Tệp bimTD đang được dùng: " + file) { }
    }

    static void CheckAvailable(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            // A mapped executable image can remain readable after Revit or Node
            // has closed the original handle. Request write access without writing.
            var extension = Path.GetExtension(file);
            uint access = Paths.Equals(extension, ".dll") || Paths.Equals(extension, ".exe") ? 0xC0010000u : 0x80000000u;
            using (var handle = CreateFile(NativePath(file), access, 0, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero))
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 32 || error == 33) throw new PackageInUseException(file);
                    throw new IOException("Không thể truy cập " + file, new System.ComponentModel.Win32Exception(error));
                }
        }
    }

    static void Retire(int year, string yearFolder, string candidate, string destination, Dictionary<string, HashSet<string>> catalog, List<string> warnings)
    {
        var parent = Path.GetDirectoryName(candidate);
        var recoveryRoot = DirectChild(Path.GetDirectoryName(yearFolder), "bimTD Recovered");
        var recovery = DirectChild(recoveryRoot, "Revit " + Year(year));
        var name = Path.GetFileName(candidate);
        var retained = DirectChild(recovery, name.Substring(0, Math.Min(name.Length, 12)) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var files = new List<string>();
        var directories = new List<string>();
        Inventory(candidate, files, directories);
        if (!Paths.Equals(RegisteredPackage(year), destination)) throw new IOException("Đăng ký Revit vừa thay đổi.");
        if (IsReferenced(candidate, destination))
        {
            warnings.Add("Một cấu hình đang dùng bản cũ tại " + candidate);
            return;
        }
        CheckAvailable(files);
        CheckLinks(parent);
        var createdRecoveryRoot = Missing(recoveryRoot);
        Directory.CreateDirectory(recoveryRoot);
        CheckLinks(recoveryRoot);
        Directory.CreateDirectory(recovery);
        CheckLinks(recovery);
        CheckLinks(candidate);
        Directory.Move(candidate, retained);
        try
        {
            var ownedDirectories = new HashSet<string>(Paths);
            foreach (var entry in catalog.Keys)
                for (var dir = Path.GetDirectoryName(entry); !String.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                    ownedDirectories.Add(dir);
            foreach (var oldPath in files)
            {
                var relative = oldPath.Substring(candidate.Length + 1);
                HashSet<string> hashes;
                if (!catalog.TryGetValue(relative, out hashes)) continue;
                var file = Path.GetFullPath(Path.Combine(retained, relative));
                if (!file.StartsWith(retained + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(file);
                try { DeleteKnownFile(file, hashes); }
                catch (Exception e) { warnings.Add("Đã giữ tệp " + file + ". " + e.Message); }
            }
            foreach (var oldPath in directories)
            {
                var relative = oldPath == candidate ? "" : oldPath.Substring(candidate.Length + 1);
                if (relative.Length != 0 && !ownedDirectories.Contains(relative) && !Paths.Equals(relative, "backups") &&
                    !Regex.IsMatch(relative, @"^backups\\install-\d{8}-\d{6}-\d{3}$", MatchOptions)) continue;
                var directory = Path.GetFullPath(retained + oldPath.Substring(candidate.Length));
                if (!Paths.Equals(directory, retained) && !directory.StartsWith(retained + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(directory);
                CheckLinks(directory);
                if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
            }
            CheckLinks(recovery);
            if (!Directory.EnumerateFileSystemEntries(recovery).Any()) Directory.Delete(recovery);
            if (createdRecoveryRoot && !Directory.EnumerateFileSystemEntries(recoveryRoot).Any()) Directory.Delete(recoveryRoot);
        }
        finally
        {
            if (!Missing(retained)) warnings.Add("Các tệp được giữ lại tại " + retained);
        }
    }

    internal static string Clean(int year, string destination, string previousYearFolder)
    {
        bool unused;
        return Clean(year, destination, previousYearFolder, out unused);
    }

    internal static string Clean(int year, string destination, string previousYearFolder, out bool locked)
    {
        locked = false;
        var warnings = new List<string>();
        try
        {
            destination = Path.GetFullPath(destination);
            if (!Paths.Equals(RegisteredPackage(year), destination))
                throw new IOException("Chưa xác nhận được đăng ký Revit cho bản mới.");
            var catalog = KnownFiles();
            var folders = new[] { Path.GetDirectoryName(destination), previousYearFolder };
            foreach (var folder in folders.Where(item => !String.IsNullOrEmpty(item)).Distinct(Paths))
            {
                if (!Paths.Equals(Path.GetFullPath(folder), folder) || !Paths.Equals(Path.GetFileName(folder), "Revit " + Year(year)))
                    throw new InvalidDataException(folder);
                if (Missing(folder)) continue;
                CheckLinks(folder);
                foreach (var candidate in Directory.GetDirectories(folder))
                {
                    var name = Path.GetFileName(candidate);
                    if (!Regex.IsMatch(name, "^" + PackageName + "$", MatchOptions) || Paths.Equals(candidate, destination)) continue;
                    if (destination.StartsWith(candidate + "\\", StringComparison.OrdinalIgnoreCase) ||
                        candidate.StartsWith(destination + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        DirectChild(folder, name);
                        CheckLinks(candidate);
                        if (IsPackage(candidate, year, null)) Retire(year, folder, candidate, destination, catalog, warnings);
                    }
                    catch (PackageInUseException e) { locked = true; warnings.Add(e.Message); }
                    catch (Exception e) { warnings.Add("Chưa dọn hết " + candidate + ". " + e.Message); }
                }
                // Older setup versions kept unrecognized files inside the active version folder.
                // Revisit only verified bimTD packages that still have their original metadata.
                var legacy = DirectChild(folder, "Recovered");
                if (Missing(legacy)) continue;
                CheckLinks(legacy);
                bool retiredLegacy = false;
                foreach (var candidate in Directory.GetDirectories(legacy))
                {
                    if (!Regex.IsMatch(Path.GetFileName(candidate), "^[0-9a-f]{12}-[0-9a-f]{8}$", MatchOptions)) continue;
                    try
                    {
                        CheckLinks(candidate);
                        if (!IsPackage(candidate, year, null)) continue;
                        Retire(year, folder, candidate, destination, catalog, warnings);
                        retiredLegacy |= Missing(candidate);
                    }
                    catch (PackageInUseException e) { locked = true; warnings.Add(e.Message); }
                    catch (Exception e) { warnings.Add("Chưa dọn hết " + candidate + ". " + e.Message); }
                }
                if (retiredLegacy && !Directory.EnumerateFileSystemEntries(legacy).Any()) Directory.Delete(legacy);
            }
        }
        catch (Exception e) { warnings.Add("Chưa dọn hết các bản cũ. " + e.Message); }
        return String.Join(Environment.NewLine, warnings.ToArray());
    }
}

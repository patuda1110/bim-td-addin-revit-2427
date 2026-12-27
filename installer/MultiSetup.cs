using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyProduct("bimTD")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("bimTD Setup for Revit 2024–2027")]

internal sealed class BtdSetup
{
    const string WindowTitle = "bimTD - Setup";
    const string PayloadPrefix = "BimTd.Revit.";
    internal const string NodePayload = "BimTd.Mcp.WindowsX64";
    readonly byte[] payload;
    readonly int year;
    readonly string runtime;

    internal int Year { get { return year; } }
    internal string Runtime { get { return runtime; } }
    internal string CleanupWarning { get; private set; }
    public override string ToString() { return "Revit " + Year; }

    internal BtdSetup(Stream input)
    {
        using (var bytes = new MemoryStream())
        {
            input.CopyTo(bytes);
            payload = bytes.ToArray();
        }
        using (var archive = OpenPackage())
        using (var marker = new StreamReader(archive.GetEntry("BIMTD.package.json").Open()))
        {
            var metadata = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(marker.ReadToEnd());
            year = Convert.ToInt32(metadata["year"], CultureInfo.InvariantCulture);
            runtime = (string)metadata["runtime"];
            if (!Equals(metadata["product"], "BIM TD") || !Equals(metadata["mcpIncluded"], true) || year < 2024 || year > 2027 ||
                (runtime != "net48" && runtime != "net8.0-windows" && runtime != "net10.0-windows"))
                throw new InvalidDataException("Invalid bimTD package metadata.");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            if (args.Length != 0)
            {
                int targetYear;
                if (args.Length != 4 || args[0] != "--update-installed" || !int.TryParse(args[1], out targetYear) ||
                    targetYear < 2024 || targetYear > 2027)
                    throw new InvalidOperationException("The installed Revit version does not match this update.");
                using (var resource = assembly.GetManifestResourceStream(PayloadPrefix + targetYear + "." + args[2]))
                {
                    if (resource == null) throw new InvalidDataException("Unsupported Revit runtime.");
                    var setup = new BtdSetup(resource);
                    setup.UpdateInstalled(args[3]);
                    if (!String.IsNullOrWhiteSpace(setup.CleanupWarning))
                    {
                        using (var writer = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)))
                            writer.WriteLine(setup.CleanupWarning);
                        // Older ribbon versions only read stderr on failure. Keep the warning available after restart.
                        try
                        {
                            var logs = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "BIM TD", "Logs");
                            Directory.CreateDirectory(logs);
                            File.AppendAllText(Path.Combine(logs, "Update.log"), DateTime.Now.ToString("s") + " " +
                                setup.CleanupWarning + Environment.NewLine, Encoding.UTF8);
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
                return 0;
            }
            var available = new List<BtdSetup>();
            foreach (var name in assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith(PayloadPrefix, StringComparison.Ordinal)) continue;
                using (var payload = assembly.GetManifestResourceStream(name))
                    available.Add(new BtdSetup(payload));
            }
            var compatible = CompatiblePackages(available, DetectRuntime).ToArray();
            if (compatible.Length == 0)
            {
                MessageBox.Show("Không tìm thấy bản Revit phù hợp đã cài. Bộ cài dành cho Revit 2024–2027.",
                    WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            using (var dialog = new SetupWindow(compatible))
                dialog.ShowDialog();
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length != 0)
            {
                using (var writer = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)))
                    writer.WriteLine(error.Message);
                return 1;
            }
            MessageBox.Show(error.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    internal static IEnumerable<BtdSetup> CompatiblePackages(IEnumerable<BtdSetup> packages, Func<int, string> detectRuntime)
    {
        foreach (var group in packages.GroupBy(package => package.Year).OrderBy(group => group.Key))
        {
            var runtime = detectRuntime(group.Key);
            var match = group.FirstOrDefault(package => package.Runtime == runtime);
            if (match != null) yield return match;
        }
    }

    internal static string DetectRuntime(int year)
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk", "Revit " + year)
        };
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var version = machine.OpenSubKey(@"SOFTWARE\Autodesk\Revit\" + year))
        {
            if (version != null)
            {
                foreach (var keyName in version.GetSubKeyNames())
                using (var product = version.OpenSubKey(keyName))
                {
                    var location = product == null ? null : product.GetValue("InstallationLocation") as string;
                    if (!String.IsNullOrWhiteSpace(location)) candidates.Add(location);
                }
            }
        }

        foreach (var directory in candidates)
        {
            var api = Path.Combine(directory, "RevitAPI.dll");
            if (!File.Exists(Path.Combine(directory, "Revit.exe")) || !File.Exists(api)) continue;
            var version = FileVersionInfo.GetVersionInfo(api);
            if (version.FileMajorPart != year - 2000) continue;
            var config = Path.Combine(directory, "Revit.runtimeconfig.json");
            var text = File.Exists(config) && (year == 2025 || year == 2026) ? File.ReadAllText(config) : "";
            return RuntimeFor(year, version.FileMinorPart, text);
        }
        return null;
    }

    internal static string RuntimeFor(int releaseYear, int minor, string config)
    {
        if (releaseYear <= 2024) return "net48";
        if (releaseYear >= 2027) return "net10.0-windows";
        if (Regex.IsMatch(config, @"net10\.0|""version""\s*:\s*""10\.")) return "net10.0-windows";
        if (Regex.IsMatch(config, @"net8\.0|""version""\s*:\s*""8\.")) return "net8.0-windows";
        return minor >= 5 ? "net10.0-windows" : "net8.0-windows";
    }

    ZipArchive OpenPackage()
    {
        return new ZipArchive(new MemoryStream(payload, false), ZipArchiveMode.Read);
    }

    static string Hash(Stream contents)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", "");
    }

    static string EntryPath(string folder, string relative)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid file path in bimTD package.");
        return path;
    }

    internal string Install(string selectedFolder)
    {
        return InstallWithLock(selectedFolder, null);
    }

    internal string UpdateInstalled(string runningPackage)
    {
        if (String.IsNullOrEmpty(runningPackage) || !Path.IsPathRooted(runningPackage))
            throw new InvalidDataException("Missing installed package path.");
        return InstallWithLock(null, Path.GetFullPath(runningPackage));
    }

    internal sealed class InstallResult
    {
        internal BtdSetup Package;
        internal string Destination;
        internal string Error;
    }

    // Serialize the entire selection, including registration and old package cleanup.
    static T WithInstallLock<T>(Func<T> action)
    {
        using (var user = WindowsIdentity.GetCurrent())
        using (var mutex = new Mutex(false, @"Global\bimTD.Setup." + user.User.Value))
        {
            try
            {
                if (!mutex.WaitOne(0))
                    throw new InvalidOperationException("Một bộ cài bimTD khác đang chạy. Hãy chờ bộ cài đó hoàn tất rồi thử lại.");
            }
            catch (AbandonedMutexException) { /* We now own the abandoned lock. */ }
            try { return action(); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    internal static InstallResult[] InstallSelected(BtdSetup[] selected, string root,
        Func<int, string> detectRuntime, Action<int> progress)
    {
        if (selected == null || selected.Length == 0 || selected.Select(p => p.Year).Distinct().Count() != selected.Length)
            throw new ArgumentException("Hãy chọn ít nhất một phiên bản và chỉ chọn mỗi năm một lần.");
        return WithInstallLock(delegate
        {
            var results = new List<InstallResult>();
            var mcp = new McpMigration(selected.Length > 1);
            foreach (var package in selected)
            {
                var result = new InstallResult { Package = package };
                results.Add(result);
                if (progress != null) progress(package.Year);
                try
                {
                    if (detectRuntime(package.Year) != package.Runtime)
                        throw new InvalidOperationException("Phiên bản Revit đã thay đổi. Mở lại bộ cài để kiểm tra.");
                    result.Destination = package.InstallForUser(root, mcp);
                }
                catch (Exception error) { result.Error = error.Message; }
            }
            return results.ToArray();
        });
    }

    // One client configuration must keep working if any one Revit year is later removed.
    sealed class McpMigration
    {
        readonly bool multiple;
        bool complete;
        string warning;

        internal McpMigration(bool multipleYears) { multiple = multipleYears; }

        internal string Configure(string destination, int year)
        {
            if (complete) return warning;
            try
            {
                var server = Path.Combine(destination, "bimTD-MCP.exe");
                if (multiple || Enumerable.Range(2024, 4).Any(y => y != year && OldPackages.RegisteredYearFolder(y) != null))
                    server = SharedServer(server);
                Run(server, "--configure migrate", Path.GetDirectoryName(server), Encoding.UTF8);
            }
            catch (Exception error)
            {
                warning = "MCP setup needs attention. Check bimTD > About > MCP Server and retry.\r\n" + error.Message.Trim();
            }
            complete = true;
            return warning;
        }

        static string SharedServer(string source)
        {
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (String.IsNullOrEmpty(local) || !Path.IsPathRooted(local)) throw new IOException("LOCALAPPDATA");
            var folder = Path.Combine(local, "bimTD", "MCP");
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, "bimTD-MCP.exe");
            string expected;
            using (var input = File.OpenRead(source)) expected = Hash(input);
            if (File.Exists(target))
            {
                string existing;
                using (var input = File.OpenRead(target)) existing = Hash(input);
                if (existing == expected) return target;
                if (!OldPackages.KnownFiles()["bimTD-MCP.exe"].Contains(existing))
                    throw new IOException("Không thể xác minh file MCP cũ. Đã giữ nguyên " + target);
            }
            var stage = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(source, stage);
                using (var input = File.OpenRead(stage))
                    if (Hash(input) != expected) throw new IOException("MCP file verification failed.");
                if (File.Exists(target)) File.Replace(stage, target, null);
                else File.Move(stage, target);
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
            return target;
        }
    }

    string InstallWithLock(string selectedFolder, string runningPackage)
    {
        return WithInstallLock(delegate
        {
            if (runningPackage != null)
            {
                string registered = OldPackages.RegisteredPackage(year);
                if (registered == null) throw new InvalidDataException("Cannot verify the registered bimTD package.");
                string metadata = Path.Combine("bin", year.ToString(CultureInfo.InvariantCulture), runtime, "build-info.json");
                var build = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(registered, metadata)));
                var installedVersion = new Version((string)build["version"]);
                var targetVersion = typeof(BtdSetup).Assembly.GetName().Version;
                if (installedVersion > targetVersion ||
                    (!String.Equals(registered, runningPackage, StringComparison.OrdinalIgnoreCase) && installedVersion != targetVersion))
                    throw new InvalidOperationException("The registered package changed. Restart Revit before updating.");
                selectedFolder = Directory.GetParent(registered).Parent.FullName;
            }
            return InstallForUser(selectedFolder, new McpMigration(false));
        });
    }

    string InstallForUser(string selectedFolder, McpMigration mcp)
    {
        CleanupWarning = null;
        var previous = OldPackages.RegisteredYearFolder(year);
        var destination = Extract(selectedFolder);
        var folder = Path.GetDirectoryName(destination);
        var pending = Path.Combine(Environment.GetEnvironmentVariable("APPDATA"), "bimTD", "Setup", "previous-" + year + ".txt");
        var priorFolders = new HashSet<string>(File.Exists(pending) ? File.ReadAllLines(pending) : new string[0],
            StringComparer.OrdinalIgnoreCase);
        if (!String.IsNullOrEmpty(previous) && !String.Equals(folder, previous, StringComparison.OrdinalIgnoreCase) && priorFolders.Add(previous))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pending));
            File.AppendAllLines(pending, new[] { previous });
        }

        var script = Path.Combine(destination, "scripts", "Install.ps1");
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script +
            "\" -Year " + year.ToString(CultureInfo.InvariantCulture) + " -Runtime " + runtime;
        Run(powershell, arguments, destination, null);
        // A failed migration can leave an agent pointing at the previous installation.
        CleanupWarning = mcp.Configure(destination, year);
        if (!String.IsNullOrEmpty(CleanupWarning)) return destination;

        try
        {
            var warnings = new List<string>();
            bool locked = false;
            foreach (var prior in priorFolders.DefaultIfEmpty(null))
            {
                bool retry;
                var warning = OldPackages.Clean(year, destination, prior, out retry);
                locked |= retry;
                if (!String.IsNullOrWhiteSpace(warning)) warnings.Add(warning);
            }
            if (locked)
            {
                StartCleanupWorker(destination);
                warnings.Add("bimTD sẽ thử dọn lại sau khi bạn đóng phiên Revit hoặc ứng dụng đang dùng bản cũ.");
            }
            if (warnings.Count > 0) CleanupWarning = String.Join("\r\n", warnings.Distinct());
            else if (File.Exists(pending)) File.Delete(pending);
        }
        catch (Exception error)
        {
            CleanupWarning = "Hãy chạy lại bộ cài để dọn các gói cũ.\r\n" + error.Message;
        }
        return destination;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfo
    {
        internal int Size;
        internal IntPtr Reserved, Desktop, Title;
        internal int X, Y, Width, Height, Columns, Rows, Attributes, Flags;
        internal short ShowWindow, ReservedSize;
        internal IntPtr ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        internal IntPtr Process, Thread;
        internal int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory,
        ref StartupInfo startup, out ProcessInfo process);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    void StartCleanupWorker(string destination)
    {
        var directory = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "bimTD", "Maintenance");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "Cleanup.exe");
        using (var input = typeof(BtdSetup).Assembly.GetManifestResourceStream("CleanupWorker"))
        {
            string expected = Hash(input);
            bool same = false;
            if (File.Exists(path))
                using (var prior = File.OpenRead(path)) same = Hash(prior) == expected;
            if (!same)
            {
                string temp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    input.Position = 0;
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
                    if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            using (var binary = File.OpenRead(path))
            {
                if (Hash(binary) != expected) throw new IOException("Tệp dọn bản cũ chưa được xác minh.");
                // Old Update clients drain setup's stderr synchronously. A worker may
                // outlive Revit, so it must not inherit that pipe or any file handles.
                var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)) };
                var command = new StringBuilder("\"" + path + "\" " + Year.ToString(CultureInfo.InvariantCulture) +
                    " \"" + destination + "\"");
                ProcessInfo worker;
                const uint CreateNoWindow = 0x08000000;
                if (!CreateProcessW(path, command, IntPtr.Zero, IntPtr.Zero, false, CreateNoWindow, IntPtr.Zero,
                    directory, ref startup, out worker))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                CloseHandle(worker.Thread);
                CloseHandle(worker.Process);
            }
        }
    }

    string Extract(string selectedFolder)
    {
        var folder = Path.Combine(Path.GetFullPath(selectedFolder), "Revit " + year.ToString(CultureInfo.InvariantCulture));
        string destination;
        using (var node = typeof(BtdSetup).Assembly.GetManifestResourceStream(NodePayload))
        using (var archive = OpenPackage())
        {
            if (node == null) throw new InvalidDataException("Missing MCP executable.");
            using (var nodeArchive = new ZipArchive(node, ZipArchiveMode.Read, true))
            {
                var entries = archive.Entries.Concat(nodeArchive.Entries);
                // Keep the registered package intact until its replacement has been verified.
                var slot = 1;
                do
                {
                    var name = slot == 1 ? "bimTD" : "bimTD " + slot.ToString(CultureInfo.InvariantCulture);
                    destination = Path.Combine(folder, name);
                    if (!Directory.Exists(destination) && !File.Exists(destination)) break;
                    if (OldPackages.IsInstallSlot(destination, year) && MatchesPackage(entries, destination)) break;
                    slot++;
                } while (true);
                if (!Directory.Exists(destination))
                {
                    var staging = Path.Combine(folder, ".new-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(staging);
                    foreach (var entry in entries)
                    {
                        if (entry.Name.Length == 0) continue;
                        var file = EntryPath(staging, entry.FullName);
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        using (var input = entry.Open())
                        using (var output = new FileStream(file, FileMode.CreateNew))
                            input.CopyTo(output);
                    }
                    Directory.Move(staging, destination);
                }
            }
        }

        return destination;
    }

    static void Run(string executable, string arguments, string destination, Encoding encoding)
    {
        var start = new ProcessStartInfo(executable, arguments) { UseShellExecute = false,
            CreateNoWindow = true, WorkingDirectory = destination, RedirectStandardOutput = true, RedirectStandardError = true };
        if (encoding != null) start.StandardErrorEncoding = start.StandardOutputEncoding = encoding;
        using (var process = Process.Start(start))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(String.IsNullOrWhiteSpace(error.Result) ? output.Result : error.Result);
        }
    }

    static bool MatchesPackage(IEnumerable<ZipArchiveEntry> entries, string destination)
    {
        foreach (var entry in entries)
        {
            if (entry.Name.Length == 0) continue;
            var file = EntryPath(destination, entry.FullName);
            if (!File.Exists(file)) return false;
            using (var expected = entry.Open())
            using (var actual = File.OpenRead(file))
                if (Hash(expected) != Hash(actual)) return false;
        }
        return true;
    }
}

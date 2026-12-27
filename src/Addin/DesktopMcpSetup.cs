using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace BimTd.Revit
{
    internal sealed class DesktopSetupInfo
    {
        internal readonly string State, ServerFile, ConfigFile;
        internal DesktopSetupInfo(string state, string serverFile, string configFile)
        { State = state; ServerFile = serverFile; ConfigFile = configFile; }
    }

    internal static class DesktopMcpSetup
    {
        static string SharedFolder()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bimTD", "MCP");
        }

        internal static void Configure(string root, string client)
        {
            // Multi-year setups share a server outside the per-year uninstall folders.
            var shared = SharedFolder();
            var standalone = Path.Combine(shared, "bimTD-MCP.exe");
            var bundled = Path.Combine(root, "bimTD-MCP.exe");
            if (File.Exists(standalone) && File.Exists(bundled) && !String.Equals(shared, root, StringComparison.OrdinalIgnoreCase))
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var a = File.OpenRead(standalone))
                using (var b = File.OpenRead(bundled))
                    if (a.Length == b.Length && Convert.ToBase64String(sha.ComputeHash(a)) == Convert.ToBase64String(sha.ComputeHash(b)))
                        root = shared;
            }
            Run(root, client, false);
        }

        internal static DesktopSetupInfo Inspect(string root, string client, bool checkStandalone = true)
        {
            var bundled=ReadInfo(root,client);
            var standalone=SharedFolder();
            if (checkStandalone && bundled.State!="Installed" && !String.Equals(standalone,root,StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(standalone,"bimTD-MCP.exe")))
            {
                var separate=ReadInfo(standalone,client);
                if (separate.State=="Installed") return separate;
            }
            return bundled;
        }

        static DesktopSetupInfo ReadInfo(string root,string client)
        {
            var lines = Run(root, client, true).Replace("\r\n", "\n").Split('\n');
            if (lines.Length != 3 || (lines[0] != "Installed" && lines[0] != "Not set up" && lines[0] != "Needs update") ||
                !Path.IsPathRooted(lines[1]) || !Path.IsPathRooted(lines[2]))
                throw new InvalidDataException("Could not verify desktop setup and file locations.");
            return new DesktopSetupInfo(lines[0], lines[1], lines[2]);
        }

        static string Run(string root, string client, bool inspectOnly)
        {
            if (client != "claude" && client != "codex" && client != "antigravity") throw new ArgumentException("Choose a desktop app.");
            var executable=Path.Combine(root,"bimTD-MCP.exe");
            if (!File.Exists(executable))
                throw new FileNotFoundException("bimTD-MCP.exe is missing. Install the latest bimTD MCP Setup and retry.");
            var start = new ProcessStartInfo {
                FileName = executable, Arguments = "--configure " + (inspectOnly ? "status " + client + " --locations" : client),
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
                RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                string error = process.StandardError.ReadToEnd().Trim();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(String.IsNullOrEmpty(error) ? "Desktop MCP setup failed." : error);
                string result = output.GetAwaiter().GetResult().Trim();
                return result;
            }
        }
    }
}

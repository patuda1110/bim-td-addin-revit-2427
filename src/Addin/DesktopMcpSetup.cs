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
        internal static void Configure(string root, string client) { Run(root, client, false); }

        internal static DesktopSetupInfo Inspect(string root, string client, bool checkStandalone = true)
        {
            var bundled=ReadInfo(root,client);
            var standalone=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"bimTD","MCP");
            if (checkStandalone && bundled.State!="Installed" && !String.Equals(standalone,root,StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(standalone,"server","main.mjs")) && File.Exists(Path.Combine(standalone,"node","node.exe")))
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
            if (!File.Exists(Path.Combine(root, "scripts", "Configure-Desktop.mjs")) ||
                !File.Exists(Path.Combine(root, "server", "main.mjs")))
                throw new FileNotFoundException("The MCP setup files are missing from this bimTD installation. Restore the full package and retry.");

            string node = Path.Combine(root, "node", "node.exe");
            if (!File.Exists(node))
            {
                node = FindNodeOnPath();
                if (node == null) throw new FileNotFoundException("Install the full bimTD package with Node.js, or install Node.js 22 or later, then retry.");
            }
            var start = new ProcessStartInfo {
                FileName = node, Arguments = "\"scripts\\Configure-Desktop.mjs\" " + (inspectOnly ? "status " + client + " --locations" : client),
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

        static string FindNodeOnPath()
        {
            foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                var directory = entry.Trim().Trim('"');
                if (!Path.IsPathRooted(directory) || directory.Length < 3 ||
                    Path.GetPathRoot(directory).Length < 3) continue;
                var candidate = Path.Combine(directory, "node.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }
    }
}


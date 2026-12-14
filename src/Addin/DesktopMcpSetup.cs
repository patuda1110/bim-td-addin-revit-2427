using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace BimTd.Revit
{
    internal static class DesktopMcpSetup
    {
        internal static string Configure(string root, string client, bool inspectOnly = false)
        {
            if (client != "claude" && client != "codex") throw new ArgumentException("Choose a desktop app.");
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
                FileName = node, Arguments = "\"scripts\\Configure-Desktop.mjs\" " + (inspectOnly ? "status " : "") + client,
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
                if (inspectOnly && result != "Installed" && result != "Not set up" && result != "Needs update")
                    throw new InvalidDataException("Could not verify desktop setup.");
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


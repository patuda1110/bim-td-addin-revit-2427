using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BimTd.Revit
{
    internal static class McpInstaller
    {
        const string Title="bimTD - MCP Server";
        static readonly string[] Names={"Claude Desktop","Codex Desktop","Antigravity"};
        static readonly string[] Keys={"claude","codex","antigravity"};

        static bool Installed(string local,string roaming,string profile,string key)
        {
            string app=key=="claude" ? "Claude" : key=="codex" ? "Codex" : "Antigravity";
            if (Directory.Exists(Path.Combine(roaming,app)) || Directory.Exists(Path.Combine(local,"Programs",app))) return true;
            string packages=Path.Combine(local,"Packages");
            if (Directory.Exists(packages) && Directory.EnumerateDirectories(packages,app+"_*").Any()) return true;
            if (key=="claude" && (Directory.Exists(Path.Combine(local,"AnthropicClaude")) || Directory.Exists(Path.Combine(local,"Claude")))) return true;
            if (key=="codex" && ((Directory.Exists(packages) && Directory.EnumerateDirectories(packages,"OpenAI.Codex_*").Any()) ||
                File.Exists(Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(profile,".codex"),"config.toml")))) return true;
            if (key=="antigravity" && (Directory.Exists(Path.Combine(profile,".gemini","antigravity")) ||
                File.Exists(Path.Combine(profile,".gemini","config","mcp_config.json")) ||
                Directory.Exists(Path.Combine(roaming,"Antigravity IDE")) || Directory.Exists(Path.Combine(local,"Programs","Antigravity IDE")))) return true;
            return false;
        }

        static bool Registered(string name)
        {
            foreach (var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
            using (var uninstall=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (uninstall==null) continue;
                foreach (string value in uninstall.GetSubKeyNames())
                {
                    using(var sub=uninstall.OpenSubKey(value))
                    {
                        string title=sub==null ? "" : Convert.ToString(sub.GetValue("DisplayName"));
                        if (title.StartsWith(name,StringComparison.OrdinalIgnoreCase) ||
                            title.StartsWith("Google "+name,StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            return false;
        }

        static string Digest(string file)
        {
            using (var stream=File.OpenRead(file))
            using (var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream));
        }

        static void Extract(string root)
        {
            var changed=new Stack<Action>();
            var temp=new List<string>();
            bool complete=false;
            Directory.CreateDirectory(root);
            try
            {
                using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))
                using (var zip=new ZipArchive(stream,ZipArchiveMode.Read))
                foreach (var item in zip.Entries)
                {
                    var file=Path.GetFullPath(Path.Combine(root,item.FullName));
                    if (!file.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Invalid install path.");
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    var staged=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                    temp.Add(staged);
                    using (var content=item.Open())
                    using (var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write)) content.CopyTo(output);
                    if (File.Exists(file))
                    {
                        if (Digest(staged)==Digest(file)) continue;
                        var backup=staged+".bak";
                        File.Replace(staged,file,backup);
                        changed.Push(()=>File.Replace(backup,file,null));
                        temp.Add(backup);
                    }
                    else
                    {
                        File.Move(staged,file);
                        changed.Push(()=>File.Delete(file));
                    }
                }
                complete=true;
            }
            catch
            {
                foreach (var restore in changed) restore();
                throw;
            }
            finally
            {
                foreach (var file in temp)
                    if (complete || !file.EndsWith(".bak"))
                        try {File.Delete(file);} catch (IOException) {}
            }
        }

        // Only retire exact files shipped by older standalone installers. Leave
        // user changes, unknown files and links alone, even under the old names.
        static bool RemoveLegacyFiles(string root)
        {
            if ((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0) return false;
            var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("LegacyFiles"))
            using (var reader=new StreamReader(stream))
            {
                string line;
                while ((line=reader.ReadLine())!=null) known.Add(line);
            }
            var done=true;
            foreach (string part in new[]{"node","server","scripts"})
            {
                string folder=Path.Combine(root,part);
                if (!Directory.Exists(folder) || (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0) continue;
                foreach (string file in Directory.GetFiles(folder))
                {
                    string name=Path.GetFileName(file);
                    if ((part=="node" && name!="node.exe" && name!="LICENSE") ||
                        (part=="server" && !name.EndsWith(".mjs",StringComparison.OrdinalIgnoreCase)) ||
                        (part=="scripts" && name!="Configure-Desktop.mjs")) continue;
                    if ((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0) continue;
                    try
                    {
                        string record=Digest(file).Replace("-","")+" "+part+"\\"+name;
                        if (known.Contains(record)) File.Delete(file);
                    }
                    catch (IOException) { done=false; }
                    catch (UnauthorizedAccessException) { done=false; }
                }
                if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
            return done;
        }

        [STAThread]
        static int Main(string[] args)
        {
            bool verify=args.Length==1 && args[0]=="--verify";
            Application.EnableVisualStyles();
            try
            {
                if (verify) return Verify();
                var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var root=Path.Combine(local,"bimTD","MCP");
                var agents=Enumerable.Range(0,Keys.Length).Where(i=>Installed(local,roaming,profile,Keys[i]) ||
                    Registered(i==0 ? "Claude" : i==1 ? "Codex" : "Antigravity")).ToArray();
                string detected=agents.Length==0 ? "No desktop agent found. Install an agent and run setup again." :
                    "Configure "+String.Join(", ",agents.Select(i=>Names[i]))+" for this Windows account?";
                if (MessageBox.Show("Install bimTD MCP Server in\n"+root+"\n\n"+detected,Title,MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Information)!=DialogResult.OK) return 0;
                Extract(root);
                var report=new List<string>{"MCP server installed at "+Path.Combine(root,"bimTD-MCP.exe"),""};
                bool error=false;
                foreach(var i in agents)
                {
                    try
                    {
                        DesktopMcpSetup.Configure(root,Keys[i]);
                        var info=DesktopMcpSetup.Inspect(root,Keys[i],false);
                        if(info.State!="Installed") throw new InvalidOperationException(info.State);
                        report.Add(Names[i]+" configured\n"+info.ConfigFile);
                    }
                    catch(Exception ex) { error=true;report.Add(Names[i]+": "+ex.Message); }
                }
                if (!error && agents.Length>0 && !RemoveLegacyFiles(root))
                    report.Add("A previous server is still running. Exit desktop apps and rerun setup to finish cleanup.");
                report.Add(agents.Length==0 ? detected :
                    "\nRevit > bimTD > About > MCP Server > Start Server. Restart the configured desktop apps, then check Connected.");
                MessageBox.Show(String.Join("\n",report),Title,MessageBoxButtons.OK,error ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                return error ? 2 : 0;
            }
            catch(Exception ex)
            {
                if (verify) Console.Error.WriteLine(ex);
                else MessageBox.Show(ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
        }

        // Exercise the actual payload in a new profile. Never touch real desktop settings.
        static int Verify()
        {
            var profile=Path.Combine(Path.GetTempPath(),"bimTD MCP test "+Guid.NewGuid().ToString("N"));
            var local=Path.Combine(profile,"Local");
            var roaming=Path.Combine(profile,"Roaming");
            var root=Path.Combine(local,"bimTD","MCP");
            Environment.SetEnvironmentVariable("USERPROFILE",profile);
            Environment.SetEnvironmentVariable("APPDATA",roaming);
            Environment.SetEnvironmentVariable("LOCALAPPDATA",local);
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(profile,".codex"));
            Directory.CreateDirectory(profile);
            try
            {
                Extract(root);
                Extract(root);
                var files=Directory.GetFiles(root,"*",SearchOption.AllDirectories);
                if (files.Length!=1 || !files[0].EndsWith("\\bimTD-MCP.exe")) throw new Exception("Expected one executable.");
                var sample=Path.Combine(root,"server","main.mjs");
                Directory.CreateDirectory(Path.GetDirectoryName(sample));
                File.WriteAllText(sample,"keep modified files");
                if (!RemoveLegacyFiles(root) || !File.Exists(sample)) throw new Exception("Unexpected cleanup.");
                foreach (var key in Keys)
                {
                    Directory.CreateDirectory(Path.Combine(roaming,key));
                    if (!Installed(local,roaming,profile,key)) throw new Exception("Agent detection failed");
                    if (DesktopMcpSetup.Inspect(root,key,false).State!="Not set up") throw new Exception("Unexpected initial state");
                    if (key=="codex") continue;
                    DesktopMcpSetup.Configure(root,key);
                    var info=DesktopMcpSetup.Inspect(root,key,false);
                    if (info.State!="Installed" || !info.ConfigFile.StartsWith(profile+"\\") || !File.Exists(info.ServerFile))
                        throw new Exception("Unexpected configuration for "+key);
                }
                return 0;
            }
            finally { Directory.Delete(profile,true); }
        }
    }
}

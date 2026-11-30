using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace BimTd.Core
{
    public sealed class ScriptCompiler
    {
        readonly CompilerConfiguration configuration;
        readonly object gate = new object();
        public ScriptCompiler(CompilerConfiguration configuration) { this.configuration = configuration; }
        sealed class CompilerTool { public string Executable, Prefix, Name; public bool Modern; }
        public string Describe()
        {
            var tool = FindCompiler(); References(); return tool.Name;
        }
        public CompilationInfo Compile(string source, Func<bool> isCurrent)
        {
            lock (gate)
            {
                var result = new CompilationInfo { success = false, runtime = configuration.Runtime, diagnostics = new string[0] };
                string staging = null;
                try
                {
                    if (String.IsNullOrWhiteSpace(source) || source.Length > 160000) throw new ArgumentException("Mã C# trống hoặc vượt giới hạn.");
                    if (!isCurrent()) throw new OperationCanceledException("Yêu cầu đã hủy/hết hạn.");
                    var compiler = FindCompiler(); var references = References(); result.compiler = compiler.Name;
                    string identity = source + "\n" + configuration.Runtime + "\n" + compiler.Name + "\n" + String.Join("\n", references.Select(p => p + "|" + new FileInfo(p).Length + "|" + File.GetLastWriteTimeUtc(p).Ticks));
                    result.sourceHash = Hash(Encoding.UTF8.GetBytes(identity));
                    ProtectDirectory(configuration.CacheRoot);
                    string folder = Path.Combine(configuration.CacheRoot, result.sourceHash);
                    if (!Directory.Exists(folder) && Directory.GetDirectories(configuration.CacheRoot).Count(p => IsHashName(Path.GetFileName(p))) >= 256) throw new InvalidOperationException("Cache có 256 bản biên dịch thành công. Dọn cache riêng BIM TD khi Revit đã đóng trước khi thêm mã mới.");
                    string dll = Path.Combine(folder, "BimTd.Dynamic.dll"), hashFile = Path.Combine(folder, "assembly.sha256");
                    if (File.Exists(dll) && File.Exists(hashFile) && Hash(File.ReadAllBytes(dll)) == File.ReadAllText(hashFile).Trim())
                    { result.success = true; result.cacheHit = true; result.AssemblyPath = dll; result.AssemblySha256 = File.ReadAllText(hashFile).Trim(); return result; }
                    if (Directory.Exists(folder)) throw new InvalidOperationException("Artifact cache không toàn vẹn. Dọn thư mục hash riêng BIM TD khi không có script đang dùng; không tự nạp file hỏng.");
                    staging = Path.Combine(configuration.CacheRoot, ".pending-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
                    string compiledDll = Path.Combine(staging, "BimTd.Dynamic.dll");
                    string codeFile = Path.Combine(staging, "Script.cs"), rsp = Path.Combine(staging, "compile.rsp");
                    File.WriteAllText(codeFile, source, new UTF8Encoding(true));
                    var arguments = new List<string> { "/nologo", "/nostdlib+", "/target:library", "/platform:x64", "/optimize+", "/utf8output", compiler.Modern ? "/langversion:latest" : "/langversion:5", "/out:" + Quote(compiledDll) };
                    if (compiler.Modern) arguments.Add("/deterministic+");
                    arguments.AddRange(references.Select(p => "/reference:" + Quote(p))); arguments.Add(Quote(codeFile));
                    File.WriteAllLines(rsp, arguments, new UTF8Encoding(true));
                    var start = new ProcessStartInfo { FileName = compiler.Executable, Arguments = compiler.Prefix + "/noconfig @" + Quote(rsp),
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = staging };
                    start.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
                    start.EnvironmentVariables["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
                    var output = new StringBuilder(); var outputGate = new object();
                    using (var process = new Process { StartInfo = start })
                    {
                        DataReceivedEventHandler collect = (s, e) => { if (e.Data != null) lock (outputGate) { if (output.Length < 32768) output.AppendLine(e.Data.Substring(0, Math.Min(e.Data.Length, 4096))); } };
                        process.OutputDataReceived += collect; process.ErrorDataReceived += collect;
                        process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine();
                        var watch = Stopwatch.StartNew();
                        while (!process.WaitForExit(50))
                        {
                            if (!isCurrent() || watch.ElapsedMilliseconds > 10000)
                            { try { process.Kill(); process.WaitForExit(2000); } catch (InvalidOperationException) { } throw new OperationCanceledException("Biên dịch đã hủy hoặc quá 10 giây; chưa chạy script."); }
                        }
                        process.WaitForExit();
                        result.diagnostics = output.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Take(80).ToArray();
                        if (process.ExitCode != 0 || !File.Exists(compiledDll)) return result;
                    }
                    if (!isCurrent()) throw new OperationCanceledException("Yêu cầu hết hạn sau biên dịch; chưa chạy script.");
                    result.AssemblySha256 = Hash(File.ReadAllBytes(compiledDll)); File.WriteAllText(Path.Combine(staging,"assembly.sha256"), result.AssemblySha256, new UTF8Encoding(false));
                    try { Directory.Move(staging,folder); staging=null; }
                    catch(IOException) {
                        if(!File.Exists(dll)||!File.Exists(hashFile)||Hash(File.ReadAllBytes(dll))!=File.ReadAllText(hashFile).Trim())throw;
                        result.AssemblySha256=File.ReadAllText(hashFile).Trim(); result.cacheHit=true;
                    }
                    result.AssemblyPath = dll; result.success = true; return result;
                }
                catch (Exception ex) { result.diagnostics = new[] { ex.Message }; return result; }
                finally {
                    if(staging!=null) {
                        string full=Path.GetFullPath(staging),root=Path.GetFullPath(configuration.CacheRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                        if(full.StartsWith(root,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(full).StartsWith(".pending-",StringComparison.Ordinal)) {
                            try { if(Directory.Exists(full))Directory.Delete(full,true); } catch(IOException){} catch(UnauthorizedAccessException){}
                        }
                    }
                }
            }
        }
        CompilerTool FindCompiler()
        {
            string root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (String.IsNullOrEmpty(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
            string sdk = Path.Combine(root, "sdk"), dotnet = Path.Combine(root, "dotnet.exe");
            if (File.Exists(dotnet) && Directory.Exists(sdk))
            {
                foreach (string folder in Directory.GetDirectories(sdk).OrderByDescending(p => VersionOf(Path.GetFileName(p))))
                {
                    string compiler = Path.Combine(folder, "Roslyn", "bincore", "csc.dll");
                    if (File.Exists(compiler)) return new CompilerTool { Executable = dotnet, Prefix = Quote(compiler) + " ", Name = "Microsoft C# / SDK " + Path.GetFileName(folder), Modern = true };
                }
            }
            string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319", "csc.exe");
            if (configuration.Runtime == "net48" && File.Exists(legacy)) return new CompilerTool { Executable = legacy, Prefix = "", Name = "Microsoft C# 5 / .NET Framework", Modern = false };
            throw new FileNotFoundException("Không có compiler C# Microsoft phù hợp. Cần .NET SDK/developer reference pack trên máy biên dịch.");
        }
        string[] References()
        {
            var files = new List<string>();
            if (configuration.Runtime == "net48")
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Reference Assemblies", "Microsoft", "Framework", ".NETFramework", "v4.8");
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Thiếu .NET Framework 4.8 Developer Pack.");
                files.AddRange(Directory.GetFiles(root, "*.dll"));
                foreach (var sub in new[] { "WPF", "Facades" }) if (Directory.Exists(Path.Combine(root, sub))) files.AddRange(Directory.GetFiles(Path.Combine(root, sub), "*.dll"));
            }
            else
            {
                int major = configuration.Runtime == "net8.0-windows" ? 8 : configuration.Runtime == "net10.0-windows" ? 10 : 0;
                if (major == 0) throw new ArgumentException("Runtime compiler không được hỗ trợ.");
                string root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
                if (String.IsNullOrEmpty(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
                foreach (var pack in new[] { "Microsoft.NETCore.App.Ref", "Microsoft.WindowsDesktop.App.Ref" })
                {
                    string packRoot = Path.Combine(root, "packs", pack);
                    string folder = Directory.Exists(packRoot) ? Directory.GetDirectories(packRoot).Where(p => VersionOf(Path.GetFileName(p)).Major == major).OrderByDescending(p => VersionOf(Path.GetFileName(p))).FirstOrDefault() : null;
                    string refs = folder == null ? null : Path.Combine(folder, "ref", "net" + major + ".0");
                    if (refs == null || !Directory.Exists(refs)) throw new DirectoryNotFoundException("Thiếu " + pack + " cho .NET " + major + ". Không thay reference pack khác major.");
                    files.AddRange(Directory.GetFiles(refs, "*.dll"));
                }
            }
            files = files.Where(IsManaged).GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            foreach (string reference in configuration.AdditionalReferences ?? new string[0])
            {
                if (!File.Exists(reference)) throw new FileNotFoundException("Thiếu thư viện tham chiếu: " + Path.GetFileName(reference));
                files.RemoveAll(p => String.Equals(Path.GetFileName(p), Path.GetFileName(reference), StringComparison.OrdinalIgnoreCase)); files.Add(reference);
            }
            return files.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        static Version VersionOf(string text) { Version result; return Version.TryParse(text.Split('-')[0], out result) ? result : new Version(0, 0); }
        static bool IsHashName(string name){return name.Length==64&&name.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');}
        static bool IsManaged(string path) { try { AssemblyName.GetAssemblyName(path); return true; } catch (BadImageFormatException) { return false; } }
        static string Quote(string path) { if (path.Contains("\"") || path.Contains("\n") || path.Contains("\r")) throw new ArgumentException("Đường dẫn không hợp lệ."); return "\"" + path + "\""; }
        public static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
        static void ProtectDirectory(string folder)
        {
            Directory.CreateDirectory(folder); var acl = new DirectorySecurity(); acl.SetAccessRuleProtection(true, false);
            SecurityIdentifier owner; using (var identity = WindowsIdentity.GetCurrent()) owner = identity.User; acl.SetOwner(owner);
            foreach (var sid in new[] { owner, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(folder).SetAccessControl(acl);
        }
    }
}

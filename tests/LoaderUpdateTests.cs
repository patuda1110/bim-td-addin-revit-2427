using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;

#if TEST_ENGINE
namespace BimTd.Revit
{
    public sealed class Engine
    {
        public bool IsRunning { get; private set; }
        public void Start(UIControlledApplication application, string root)
        {
#if VERIFIED_UPDATE
            throw new Exception("The loader did not pass its tab to the updated engine.");
#endif
        }
#if VERIFIED_UPDATE
        public void StartOnTab(UIControlledApplication application, string root, string tabName)
        {
            if (tabName != "bimTD") throw new Exception("Incorrect loader tab.");
        }
#endif
        public void Stop() { IsRunning = false; }
        public void Toggle() { IsRunning = !IsRunning; }
#if UPDATE_CHECK
        public bool CheckForUpdates(string directory, IntPtr owner)
        {
            if (owner.ToString() != File.ReadAllText(Path.Combine(directory, "owner"))) throw new Exception("Incorrect update dialog owner.");
            return File.Exists(Path.Combine(directory, "accepted"));
        }
#endif
#if VERIFIED_UPDATE
        public string PrepareUpdate(string directory, IntPtr owner)
        {
            if (owner.ToString() != File.ReadAllText(Path.Combine(directory, "owner"))) throw new Exception("Incorrect update dialog owner.");
            string path = Path.Combine(directory, "verified");
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
#endif
    }
}
#else
using BimTd.Loader;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Windows.Controls;

class LoaderUpdateTests
{
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }

    [STAThread] static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
            string path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run(args);
    }

    static string Stage(string directory, string file, string version)
    {
        string hash;
        using (var stream = File.OpenRead(file))
        using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        var relative = Path.Combine("revisions", hash, Path.GetFileName(file));
        var path = Path.Combine(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.Copy(file, path);
        var build = new EngineBuild { product = "BIM TD", version = version, year = 2023, runtime = "net48", assemblyFile = relative, sha256 = hash };
        using (var metadata = File.Create(Path.Combine(directory, "build-info.json"))) new DataContractJsonSerializer(typeof(EngineBuild)).WriteObject(metadata, build);
        return hash;
    }

    static void Run(string[] args)
    {
        string directory = args[1];
        var host = new System.Windows.Window();
        var owner = new System.Windows.Interop.WindowInteropHelper(host).EnsureHandle();
        File.WriteAllText(Path.Combine(directory, "owner"), owner.ToString());
        var app = new App();
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(App).GetField("buildDirectory", fields).SetValue(app, directory);
        typeof(App).GetField("runtime", fields).SetValue(app, "net48");
        typeof(App).GetField("year", fields).SetValue(app, 2023);
        try
        {
            Stage(directory, args[2], "1.0");
            Check(app.CheckForUpdates(owner) == UpdateResult.LoadedInstalled && app.EngineVersion == "1.0", "missing engine recovers without claiming the latest online version");
            Check(app.CheckForUpdates(owner) == UpdateResult.Unchanged, "legacy engine with no pending revision stays active");
            app.Toggle();
            Stage(directory, args[3], "2.0");
            Check(app.CheckForUpdates(owner) == UpdateResult.LoadedInstalled && app.EngineVersion == "2.0" && app.Connected, "legacy engine switches to a staged update and restores its connection");
            Stage(directory, args[4], "3.0");
            Check(app.CheckForUpdates(owner) == UpdateResult.Closed && app.EngineVersion == "2.0" && app.Connected, "dismissed update preserves the running engine and connection");
            File.WriteAllText(Path.Combine(directory, "accepted"), "");
            Check(app.CheckForUpdates(owner) == UpdateResult.LoadedInstalled && app.EngineVersion == "3.0" && app.Connected, "previous engine interface installs its local build");
            var hash = Stage(directory, args[5], "4.0");
            Check(app.CheckForUpdates(owner) == UpdateResult.Closed, "no online approval leaves the pending build untouched");
            string approval = Path.Combine(directory, "verified");
            File.WriteAllText(approval, new string('F', 64));
            try { app.CheckForUpdates(owner); throw new Exception("accepted a different build"); }
            catch (InvalidDataException) { Check(app.EngineVersion == "3.0" && app.Connected, "changed target rejected without stopping the running engine"); }
            File.WriteAllText(approval, hash);
            Check(app.CheckForUpdates(owner, true) == UpdateResult.LoadedLatest && app.EngineVersion == "4.0" && app.Connected, "one verified click renders loading, activates the expected build and retains connection");
            Check(app.CheckForUpdates(owner) == UpdateResult.Unchanged, "recheck of active hash does not produce a success notification");
            var dialog = ButtonDialog.CreateUpdated(app.EngineVersion, app.Connected);
            var layout = (StackPanel)dialog.Content;
            var body = (StackPanel)layout.Children[0];
            Check(dialog.Title == "bimTD - Update" && ((TextBlock)body.Children[0]).Text == "Latest version loaded successfully." &&
                ((TextBlock)body.Children[1]).Text.Contains("4.0"), "result dialog uses exact success text and active version");
        }
        finally { app.OnShutdown(null); host.Close(); }
    }
}
#endif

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
        public void Start(UIControlledApplication application, string root) {}
        public void Stop() { IsRunning = false; }
        public void Toggle() { IsRunning = !IsRunning; }
#if UPDATE_CHECK
        public bool CheckForUpdates(string directory, IntPtr owner)
        {
            if (owner != new IntPtr(123)) throw new Exception("Incorrect update dialog owner.");
            return File.Exists(Path.Combine(directory, "accepted"));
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

    static void Stage(string directory, string file, string version)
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
    }

    static void Run(string[] args)
    {
        string directory = args[1];
        var owner = new IntPtr(123);
        var app = new App();
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(App).GetField("buildDirectory", fields).SetValue(app, directory);
        typeof(App).GetField("runtime", fields).SetValue(app, "net48");
        typeof(App).GetField("year", fields).SetValue(app, 2023);
        try
        {
            Stage(directory, args[2], "1.0");
            Check(app.CheckForUpdates(owner) == true && app.EngineVersion == "1.0", "missing engine recovers from an installed revision");
            Check(app.CheckForUpdates(owner) == false, "legacy engine with no pending revision stays active");
            app.Toggle();
            Stage(directory, args[3], "2.0");
            Check(app.CheckForUpdates(owner) == true && app.EngineVersion == "2.0" && app.Connected, "legacy engine switches to a staged update and restores its connection");
            Stage(directory, args[4], "3.0");
            Check(app.CheckForUpdates(owner) == null && app.EngineVersion == "2.0" && app.Connected, "dismissed update preserves the running engine and connection");
            File.WriteAllText(Path.Combine(directory, "accepted"), "");
            Check(app.CheckForUpdates(owner) == true && app.EngineVersion == "3.0" && app.Connected, "confirmed update installs during the same command");
            Check(app.CheckForUpdates(owner) == false, "another check of the active revision skips replacement");
            var dialog = ButtonDialog.CreateUpdated(app.EngineVersion, app.Connected);
            var layout = (StackPanel)dialog.Content;
            var body = (StackPanel)layout.Children[0];
            Check(dialog.Title == "BIM TD - Check for Updates" && ((TextBlock)body.Children[0]).Text.Contains("3.0 is installed and running"), "result dialog uses the button title and active version");
        }
        finally { app.OnShutdown(null); }
    }
}
#endif

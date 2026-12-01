using System;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Color = System.Windows.Media.Color;

[assembly: AssemblyTitle("bimTD Loader")]
[assembly: AssemblyCompany("bimTD")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace BimTd.Loader
{
    internal enum UpdateResult { Closed, Unchanged, LoadedInstalled, LoadedLatest }

    public sealed class App : IExternalApplication
    {
        internal const string RibbonTabName = "bimTD";
        internal const string UpdateButtonName = "Update";
        internal static App Current;
        UIControlledApplication application;
        string root, buildDirectory, runtime;
        int year, loads;
        string activeHash;
        RuntimeSlot slot = new RuntimeSlot(null);
        readonly EngineAssemblies assemblies = new EngineAssemblies();
        PushButton toggle;
        internal bool Connected { get { return !slot.IsFaulted && slot.Current != null && slot.Current.IsRunning; } }
        internal string EngineVersion { get; private set; }
        public Result OnStartup(UIControlledApplication app)
        {
            application = app; Current = this;
            try
            {
                root = FindRoot(); year = Int32.Parse(app.ControlledApplication.VersionNumber);
#if NETFRAMEWORK
                runtime = "net48";
#else
                runtime = Environment.Version.Major >= 10 ? "net10.0-windows" : "net8.0-windows";
#endif
                buildDirectory = Path.Combine(root, "bin", year.ToString(), runtime);
                try { app.CreateRibbonTab(RibbonTabName); } catch (Autodesk.Revit.Exceptions.ArgumentException) { }
                var panel = app.CreateRibbonPanel(RibbonTabName, "MCP");
                string dll = Assembly.GetExecutingAssembly().Location;
                var connect = Button("Toggle", "Start MCP Server", dll, typeof(ToggleCommand));
                var status = Button("Status", "Status", dll, typeof(StatusCommand));
                var reload = Button("Reload", UpdateButtonName, dll, typeof(ReloadCommand));
                var buttons = panel.AddStackedItems(connect, status, reload);
                toggle = (PushButton)buttons[0]; toggle.Image = Icon(0);
                toggle.LongDescription = "Disconnected by default. Enables model access, ribbon commands, and full-trust C# execution through MCP. Scripts compile without running by default. Run scripts only for tasks you authorize. Script execution is not sandboxed.";
                ((PushButton)buttons[1]).Image = Icon(1);
                buttons[1].ToolTip = "View the bimTD connection status and version.";
                ((PushButton)buttons[2]).Image = Icon(2);
                buttons[2].ToolTip = "Check online and load the latest bimTD version.";
                buttons[2].LongDescription = "Checks the official release and automatically loads a verified update without closing Revit. Updating preserves the connection state and cancels pending MCP requests.";
                try { LoadLatest(); }
                catch (Exception ex) { ButtonDialog.Show(UpdateButtonName, "Unable to start the bimTD engine. Install a valid build, then click " + UpdateButtonName + ".\n\n" + ex.Message); }
                UpdateButton(); return Result.Succeeded;
            }
            catch (Exception ex)
            {
                try { if (slot.Current != null) slot.Current.Stop(); }
                finally { assemblies.Dispose(); Current = null; }
                ButtonDialog.Show(UpdateButtonName, "Unable to initialize the bimTD loader.\n\n" + ex.Message);
                return Result.Failed;
            }
        }
        public Result OnShutdown(UIControlledApplication app)
        {
            try { if (slot.Current != null) slot.Current.Stop(); }
            finally { assemblies.Dispose(); Current = null; }
            return Result.Succeeded;
        }
        internal void Toggle()
        {
            EnsureHealthy();
            if (slot.Current == null) throw new InvalidOperationException("No engine is active. Install a valid build, then click " + UpdateButtonName + ".");
            var engine = (EngineHandle)slot.Current;
            engine.Toggle(); UpdateButton();
        }
        void EnsureHealthy()
        {
            if (slot.IsFaulted) throw new InvalidOperationException("The engine requires cleanup. Save your work and restart Revit.");
        }
        internal UpdateResult CheckForUpdates(IntPtr owner, bool showLoading = false)
        {
            EnsureHealthy();
            var engine = (EngineHandle)slot.Current;
            string expectedHash = null;
            if (engine != null && engine.CanPrepareUpdate)
            {
                expectedHash = engine.PrepareUpdate(buildDirectory, owner);
                if (expectedHash == null) return UpdateResult.Closed;
            }
            else if (engine != null && engine.CheckForUpdates(buildDirectory, owner) == false) return UpdateResult.Closed;
            // Finish the engine's dialog before stopping it. Re-read the approved hash when loading.
            Func<bool> load = () => LoadLatest(expectedHash);
            bool loaded = showLoading ? ButtonDialog.LoadWithProgress(owner, expectedHash != null, load) : load();
            if (!loaded) return UpdateResult.Unchanged;
            return expectedHash == null ? UpdateResult.LoadedInstalled : UpdateResult.LoadedLatest;
        }
        internal bool LoadLatest(string expectedHash = null)
        {
            EnsureHealthy();
            var build = EngineBuild.Read(buildDirectory, year, runtime);
            if (expectedHash != null && !String.Equals(expectedHash, build.sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The installed revision changed after verification. Click Update to check again.");
            if (slot.Current != null && String.Equals(activeHash, build.sha256, StringComparison.OrdinalIgnoreCase)) return false;
            if (loads >= 16) throw new InvalidOperationException("The session load limit has been reached. Save your work and restart Revit.");
            var assembly = assemblies.Load(build.AssemblyPath); loads++;
            var next = new EngineHandle(assembly, application, root);
            try { slot.Replace(next); activeHash = build.sha256; EngineVersion = build.version; }
            finally { UpdateButton(); }
            return true;
        }
        void UpdateButton()
        {
            if (toggle == null) return;
            toggle.ItemText = Connected ? "Stop MCP Server" : "Start MCP Server";
            toggle.ToolTip = Connected ? "Stop the local Revit MCP listener and disconnect desktop clients." : "Start the local Revit listener for Claude Desktop and Codex Desktop.";
        }
        static PushButtonData Button(string name, string text, string dll, Type command)
        {
            return new PushButtonData("BimTd." + name, text, dll, command.FullName) { AvailabilityClassName = typeof(AlwaysAvailable).FullName };
        }
        static string FindRoot()
        {
            return PackageLocation.FindRoot(Assembly.GetExecutingAssembly().Location);
        }
        static ImageSource Icon(int kind)
        {
            var group = new DrawingGroup();
            // Keep a consistent 16px canvas without an opaque background.
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new System.Windows.Rect(0,0,16,16))));
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(198,90,17)),1.4);
            if (kind == 0) group.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M5,3 L5,6 M11,3 L11,6 M4,6 L12,6 L12,8 Q12,11 8,11 Q4,11 4,8 Z M8,11 L8,14")));
            else if (kind == 1) { group.Children.Add(new GeometryDrawing(null,pen,new EllipseGeometry(new System.Windows.Point(8,8),5.5,5.5))); group.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M8,7 L8,12 M8,4 L8,5"))); }
            else group.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M12,6 A4.5,4.5 0 1 0 12,11 M12,3 L12,6 L9,6")));
            var image = new DrawingImage(group); image.Freeze(); return image;
        }
    }
    internal sealed class EngineHandle : IRuntime
    {
        readonly object instance;
        readonly MethodInfo start, startOnTab, stop, toggle, checkForUpdates, prepareUpdate;
        readonly PropertyInfo running;
        readonly UIControlledApplication app;
        readonly string root;
        public EngineHandle(Assembly assembly, UIControlledApplication app, string root)
        {
            this.app=app;this.root=root;
            var type=assembly.GetType("BimTd.Revit.Engine",true);
            start=type.GetMethod("Start",new[]{typeof(UIControlledApplication),typeof(string)});stop=type.GetMethod("Stop",Type.EmptyTypes);toggle=type.GetMethod("Toggle",Type.EmptyTypes);running=type.GetProperty("IsRunning");
            startOnTab = type.GetMethod("StartOnTab", new[] { typeof(UIControlledApplication), typeof(string), typeof(string) });
            checkForUpdates = type.GetMethod("CheckForUpdates", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string), typeof(IntPtr) }, null);
            prepareUpdate = type.GetMethod("PrepareUpdate", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string), typeof(IntPtr) }, null);
            if(start==null||stop==null||toggle==null||running==null)throw new InvalidDataException("The engine reload interface is incomplete.");
            instance=Activator.CreateInstance(type);
        }
        public bool IsRunning { get { return (bool)running.GetValue(instance,null); } }
        public void Start()
        {
            if (startOnTab != null) Invoke(startOnTab, new object[] { app, root, App.RibbonTabName });
            else Invoke(start, new object[] { app, root });
        }
        public void Stop() { Invoke(stop,null); }
        public void Connect() { if(!IsRunning)Toggle(); }
        internal void Toggle() { Invoke(toggle,null); }
        internal bool CanPrepareUpdate { get { return prepareUpdate != null; } }
        internal string PrepareUpdate(string buildDirectory, IntPtr owner)
        {
            if (prepareUpdate.ReturnType != typeof(string)) throw new InvalidDataException("The engine update interface is incompatible.");
            return (string)Invoke(prepareUpdate, new object[] { buildDirectory, owner });
        }
        internal bool? CheckForUpdates(string buildDirectory, IntPtr owner)
        {
            if (checkForUpdates == null) return null;
            if (checkForUpdates.ReturnType != typeof(bool)) throw new InvalidDataException("The engine update interface is incompatible.");
            return (bool)Invoke(checkForUpdates, new object[] { buildDirectory, owner });
        }
        object Invoke(MethodInfo method,object[] args)
        {
            try { return method.Invoke(instance,args); }
            catch(TargetInvocationException ex) { throw new InvalidOperationException("bimTD engine operation failed.",ex.InnerException ?? ex); }
        }
    }
    public sealed class AlwaysAvailable : IExternalCommandAvailability
    { public bool IsCommandAvailable(UIApplication applicationData,CategorySet selectedCategories) { return true; } }
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class ToggleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        { try { App.Current.Toggle();return Result.Succeeded; } catch(Exception ex) {message=ex.Message;ButtonDialog.Show(App.Current != null && App.Current.Connected ? "Stop MCP Server" : "Start MCP Server",ex.Message);return Result.Failed;} }
    }
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class StatusCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {var app=App.Current;ButtonDialog.Show("Status","Status: "+(app.Connected?"Server started":"Server stopped")+"\nVersion: "+(app.EngineVersion??"Not loaded")+"\nRevit: "+data.Application.Application.VersionNumber+"\n\nClick Start MCP Server on the bimTD tab, then use your configured MCP client.");return Result.Succeeded;}
    }
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class ReloadCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var app = App.Current;
                var owner = data.Application.MainWindowHandle;
                var result = app.CheckForUpdates(owner, true);
                if (result == UpdateResult.LoadedLatest)
                    ButtonDialog.ShowUpdated(owner, app.EngineVersion, app.Connected);
                else if (result == UpdateResult.LoadedInstalled)
                    ButtonDialog.Show(App.UpdateButtonName, "The installed bimTD engine is now running.");
                else if (result == UpdateResult.Unchanged)
                    ButtonDialog.Show(App.UpdateButtonName, "The latest installed bimTD engine is already running.");
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                ButtonDialog.Show(App.UpdateButtonName, ex.Message);
                return Result.Failed;
            }
        }
    }
}

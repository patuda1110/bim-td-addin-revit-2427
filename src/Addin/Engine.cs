using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using BimTd.Core;

[assembly: AssemblyTitle("bimTD Revit MCP Engine")]
[assembly: AssemblyDescription("bimTD local Revit API, Ribbon and C# MCP bridge")]
[assembly: AssemblyCompany("bimTD")]
[assembly: AssemblyProduct("bimTD")]

namespace BimTd.Revit
{
    public sealed class Engine
    {
        internal static Engine Current;
        internal BridgeHost Host;
        internal RevitDispatcher Dispatcher;
        internal ScriptService Scripts;
        RibbonPresentation ribbon;
        SelectionRibbon selectionRibbon;
        PatternDefinitionsRibbon patternDefinitionsRibbon;
        DetectionRibbon detectionRibbon;
        FamilyRibbon familyRibbon;
        AnnotationRibbon annotationRibbon;
        SheetRibbon sheetRibbon;
        HelpRibbon helpRibbon;
        InternetUpdateRibbon updateRibbon;
        InternetEngineUpdate updater;
        RibbonColumnAlignment columnAlignment;
        OptionsBarStatus optionsStatus;
        System.Threading.CancellationTokenSource noticeCancellation;
        System.Threading.Tasks.Task<Version> noticeLookup;
        DateTime nextLookup;
        LegacyDialogTitles dialogTitles;
        IntPtr mainWindow;
        UIControlledApplication application;
        internal McpServerWindow ClientWindow;
        string packageRoot;
        bool mcpIncluded;
        internal async System.Threading.Tasks.Task SetUpDesktop(string client)
        {
            if (!McpIncluded) throw new InvalidOperationException(McpUnavailableMessage);
            await System.Threading.Tasks.Task.Run(() => DesktopMcpSetup.Configure(packageRoot, client));
            try { if (Host!=null && !IsRunning) Toggle(); }
            catch (Exception ex) { throw new InvalidOperationException("Desktop configured. Revit could not start the MCP server. " + ex.Message); }
        }

        internal System.Threading.Tasks.Task<DesktopSetupInfo> GetDesktopSetupStatus(string client)
        {
            return System.Threading.Tasks.Task.Run(() => DesktopMcpSetup.Inspect(packageRoot, client));
        }

        internal bool McpIncluded { get { return mcpIncluded; } }
        internal Version NewerPublishedVersion(System.Threading.CancellationToken cancellation)
        {
            var service = updater;
            return service == null ? null : service.NewerPublishedVersion(cancellation);
        }
        internal const string McpUnavailableMessage = "MCP is not included in this package. Local bimTD tools do not require MCP. Install an MCP-enabled package to use MCP Server.";
        public bool IsRunning { get { return Host != null && Host.IsRunning; } }
        internal static string RibbonTabName { get { return Current == null ? "bimTD" : Current.tabName; } }
        string tabName;

        // Previously installed loaders call Start and own a tab with the original name.
        public void Start(UIControlledApplication app, string root)
        {
            StartOnTab(app, root, "BIM TD");
        }

        public void StartOnTab(UIControlledApplication app, string root, string ribbonTabName)
        {
            if (application != null) throw new InvalidOperationException("The bimTD engine is already started.");
            tabName = ribbonTabName;
            application = app;
            packageRoot = Path.GetFullPath(root);
            var standalone=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"bimTD","MCP");
            if (!File.Exists(Path.Combine(packageRoot,"bimTD-MCP.exe")) && File.Exists(Path.Combine(standalone,"bimTD-MCP.exe")))
                packageRoot=standalone;
            mcpIncluded = File.Exists(Path.Combine(packageRoot,"bimTD-MCP.exe")) || File.Exists(Path.Combine(root,"server","main.mjs"));
            try
            {
                Dispatcher = new RevitDispatcher(); Dispatcher.Initialize();
                var userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bimTD");
                Scripts = new ScriptService(userRoot, Dispatcher);
                Host = new BridgeHost(Path.Combine(userRoot, "runtime"), app.ControlledApplication.VersionNumber, Scripts.Dispatch);
                app.Idling += OnIdling;
                app.ViewActivated += OnViewActivated;
                app.ControlledApplication.DocumentClosing += OnDocumentClosing;
                app.ControlledApplication.DocumentChanged += OnDocumentChanged;
                app.ControlledApplication.DocumentClosed += OnDocumentClosed;
                Current = this;
                ribbon = RevitRibbonButton.Capture(app);
                updateRibbon = new InternetUpdateRibbon(app, ribbon.LegacyReload);
                ribbon.Apply(typeof(Engine).Assembly.Location, typeof(EngineToggleCommand).FullName, typeof(EngineInformationCommand).FullName, typeof(EngineCommandAvailability).FullName, typeof(EngineInformationCommand).FullName);
                selectionRibbon = new SelectionRibbon(app);
                patternDefinitionsRibbon = new PatternDefinitionsRibbon(app);
                detectionRibbon = new DetectionRibbon(app);
                familyRibbon = new FamilyRibbon(app);
                annotationRibbon = new AnnotationRibbon(app);
                sheetRibbon = new SheetRibbon(app);
                helpRibbon = new HelpRibbon(app);
                // Keep the loaded revision's build time even when another process stages an update.
                try { GetUpdater(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("bimTD updater: " + ex.Message); }
                optionsStatus = new OptionsBarStatus(tabName);
                optionsStatus.Installed=typeof(Engine).Assembly.GetName().Version.ToString(3);
                nextLookup=DateTime.MinValue;
                dialogTitles = new LegacyDialogTitles();
                columnAlignment = new RibbonColumnAlignment(tabName);
                try { columnAlignment.Apply(); }
                catch (Exception ex)
                {
                    columnAlignment.Dispose(); columnAlignment = null;
                    System.Diagnostics.Debug.WriteLine("bimTD optional icon alignment is unavailable in this host: " + ex.Message);
                }
            }
            catch { Stop(); throw; }
        }
        public void Stop()
        {
            if (ClientWindow!=null) ClientWindow.CloseForShutdown();
            TDSheetSchedule.Stop();
            ClashReviewSession.Stop();
            SelectElementsCommand.Stop();
            AnnotationOverlapSession.Stop();
            EmptyTagsSession.Stop();
            ModifyFamiliesSession.Stop();
            if (application != null)
            {
                application.Idling -= OnIdling;
                application.ViewActivated -= OnViewActivated;
                application.ControlledApplication.DocumentClosing -= OnDocumentClosing;
                application.ControlledApplication.DocumentChanged -= OnDocumentChanged;
                application.ControlledApplication.DocumentClosed -= OnDocumentClosed;
            }
            if (Host != null) { Host.Dispose(); Host = null; }
            if (Dispatcher != null) { Dispatcher.Dispose(); Dispatcher = null; }
            if (columnAlignment != null) { columnAlignment.Dispose(); columnAlignment = null; }
            if (updateRibbon != null) { updateRibbon.Dispose(); updateRibbon = null; }
            if (helpRibbon != null) { helpRibbon.Dispose(); helpRibbon = null; }
            if (sheetRibbon != null) { sheetRibbon.Dispose(); sheetRibbon = null; }
            if (annotationRibbon != null) { annotationRibbon.Dispose(); annotationRibbon = null; }
            if (familyRibbon != null) { familyRibbon.Dispose(); familyRibbon = null; }
            if (detectionRibbon != null) { detectionRibbon.Dispose(); detectionRibbon = null; }
            if (patternDefinitionsRibbon != null) { patternDefinitionsRibbon.Dispose(); patternDefinitionsRibbon = null; }
            if (selectionRibbon != null) { selectionRibbon.Dispose(); selectionRibbon = null; }
            if (noticeCancellation!=null) { noticeCancellation.Cancel(); noticeCancellation.Dispose(); noticeCancellation=null; }
            noticeLookup=null;
            if (optionsStatus != null) { optionsStatus.Dispose(); optionsStatus = null; }
            if (dialogTitles != null) { dialogTitles.Dispose(); dialogTitles = null; }
            if (ribbon != null) { ribbon.Dispose(); ribbon = null; }
            Scripts = null;
            FloorPlanActions.ClearKeys();
            if (Current == this) Current = null;
            application = null;
        }
        InternetEngineUpdate GetUpdater()
        {
            if (updater == null)
            {
                string year = application.ControlledApplication.VersionNumber;
                string build = InternetUpdateCommand.FindBuildDirectory(typeof(Engine).Assembly.Location, year);
                updater = new InternetEngineUpdate(build, year, new DirectoryInfo(build).Name);
            }
            return updater;
        }

        public bool CheckForUpdates(string buildDirectory, IntPtr owner)
        {
            // Retain the original loader interface for existing installations.
            return PrepareUpdate(buildDirectory, owner) != null;
        }

        public string PrepareUpdate(string buildDirectory, IntPtr owner)
        {
            var service = GetUpdater();
            if (!String.Equals(Path.GetFullPath(buildDirectory), service.BuildDirectory, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The update folder does not match the running bimTD installation.");
            return InternetUpdateWindow.ShowUpdates(service, owner, true);
        }

        internal void CheckForLegacyUpdates(IntPtr owner)
        {
            InternetUpdateWindow.ShowUpdates(GetUpdater(), owner, false);
        }

        public void Toggle()
        {
            if (Host == null) throw new InvalidOperationException("The bimTD engine is not started.");
            if (!mcpIncluded) throw new InvalidOperationException(McpUnavailableMessage);
            if (Host.IsRunning) { Host.Stop(); Dispatcher.CancelPending(); }
            else Host.Start();
            if (ribbon != null) ribbon.UpdateConnection(IsRunning);
            UpdateOptionsStatus();
        }
        void OnIdling(object sender, IdlingEventArgs args)
        {
            // The stable loader updates Connect text after Start returns. Apply engine content on the next UI idle.
            if (ribbon != null) ribbon.RefreshAfterLoader(IsRunning);
            if (columnAlignment != null) columnAlignment.OrderMcpButtons();
            var uiapp = sender as UIApplication;
            if (uiapp != null) mainWindow = uiapp.MainWindowHandle;
            PollUpdateNotice();
            UpdateOptionsStatus();
            if (Dispatcher != null) Dispatcher.OnIdling();
            SelectElementsCommand.OnIdle(uiapp);
        }
        // Fetch only the signed index. Never stage an update from Idling or block the UI thread.
        void PollUpdateNotice()
        {
            if (updater==null || optionsStatus==null) return;
            if (noticeLookup!=null)
            {
                if (!noticeLookup.IsCompleted) return;
                optionsStatus.Available=noticeLookup.Result==null ? null : noticeLookup.Result.ToString(3);
                noticeLookup=null;
                noticeCancellation.Dispose();
                noticeCancellation=null;
            }
            if (DateTime.UtcNow<nextLookup) return;
            nextLookup=DateTime.UtcNow.AddMinutes(30);
            noticeCancellation=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(15));
            var token=noticeCancellation.Token;
            var service=updater;
            noticeLookup=System.Threading.Tasks.Task.Run<Version>(()=>{
                try { return service.NewerPublishedVersion(token); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("bimTD update notice: "+ex.Message); return null; }
            });
        }

        void UpdateOptionsStatus()
        {
            if (optionsStatus == null) return;
            try { optionsStatus.Update(mainWindow, Host != null && Host.HasDesktopClient, application.ControlledApplication.VersionNumber, IsRunning); }
            catch (Exception ex)
            {
                optionsStatus.Dispose(); optionsStatus = null;
                try
                {
                    var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIM TD", "Logs");
                    Directory.CreateDirectory(folder);
                    File.AppendAllText(Path.Combine(folder, "reload-ui.log"), DateTime.UtcNow.ToString("o") + "\n" + ex + "\n");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        void OnDocumentClosing(object sender, Autodesk.Revit.DB.Events.DocumentClosingEventArgs args)
        { SelectElementsCommand.CloseDocument(args.Document); FloorPlanActions.Forget(args.Document); }
        void OnDocumentChanged(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs args)
        {
            SelectElementsCommand.DocumentChanged(args.GetDocument());
            EmptyTagsSession.DocumentChanged(args);
        }
        void OnDocumentClosed(object sender, Autodesk.Revit.DB.Events.DocumentClosedEventArgs args) { EmptyTagsSession.CloseIfDocumentClosed(); }
        void OnViewActivated(object sender, ViewActivatedEventArgs args)
        {
            if (args.Status == Autodesk.Revit.DB.Events.RevitAPIEventStatus.Succeeded)
                EmptyTagsSession.UpdateActiveView(args.CurrentActiveView);
        }
    }
}

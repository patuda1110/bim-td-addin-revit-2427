using System.Linq;
using System.Windows.Media;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class RevitRibbonButton : IRibbonButton
    {
        readonly PushButton button;
        public RevitRibbonButton(PushButton button) { this.button=button; }
        public string Name { get { return button.Name; } }
        public string Text {get{return button.ItemText;}set{button.ItemText=value;}}
        public string ToolTip {get{return button.ToolTip;}set{button.ToolTip=value;}}
        public string LongDescription {get{return button.LongDescription;}set{button.LongDescription=value;}}
        public string AssemblyName {get{return button.AssemblyName;}set{button.AssemblyName=value;}}
        public string ClassName {get{return button.ClassName;}set{button.ClassName=value;}}
        public string AvailabilityClassName {get{return button.AvailabilityClassName;}set{button.AvailabilityClassName=value;}}
        public ImageSource Image {get{return button.Image;}set{button.Image=value;}}
        public ImageSource LargeImage {get{return button.LargeImage;}set{button.LargeImage=value;}}
        public bool Visible {get{return button.Visible;}set{button.Visible=value;}}
        internal static RibbonPresentation Capture(UIControlledApplication app)
        {
            var panels=app.GetRibbonPanels(Engine.RibbonTabName);
            var mcp=panels.Single(p=>p.Name=="MCP");
            var informationPanel=panels.FirstOrDefault(p=>p.Name=="Information");
            var existing=informationPanel==null?null:informationPanel.GetItems().FirstOrDefault(b=>b.Name=="BimTd.Information");
            var information=existing as PushButton;
            if(existing!=null&&information==null)throw new System.InvalidOperationException("The bimTD Information item must be a push button.");
            var presentation = new RibbonPresentation(mcp.GetItems().OfType<PushButton>().Concat(information==null?new PushButton[0]:new[]{information}).Select(b=>(IRibbonButton)new RevitRibbonButton(b)));
            if (informationPanel != null) presentation.HidePanel(() => informationPanel.Visible, value => informationPanel.Visible = value);
            return presentation;
        }
    }
    public sealed class EngineCommandAvailability : IExternalCommandAvailability
    {public bool IsCommandAvailable(UIApplication app,CategorySet selectedCategories){return Engine.Current!=null&&Engine.Current.Host!=null;}}
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class EngineToggleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            if (Engine.Current != null && !Engine.Current.McpIncluded)
            {
                ButtonDialog.Show("MCP Server", Engine.McpUnavailableMessage);
                return Result.Cancelled;
            }
            var engine = Engine.Current;
            try
            {
                if (engine == null) throw new System.InvalidOperationException("The bimTD engine is not loaded.");
                if (engine.ClientWindow!=null)
                {
                    engine.ClientWindow.Activate();
                    return Result.Succeeded;
                }
                var window = new McpServerWindow(engine.GetDesktopSetupStatus, engine.SetUpDesktop, () => engine.IsRunning, engine.Toggle, id => engine.Host!=null && engine.Host.IsConnected(id));
                new System.Windows.Interop.WindowInteropHelper(window).Owner = data.Application.MainWindowHandle;
                // Revit must keep processing Idling and external events while the user checks connections.
                window.Closed+=(s,e)=>engine.ClientWindow=null;
                window.Show();
                engine.ClientWindow=window;
                return Result.Succeeded;
            }
            catch (System.Exception ex)
            {
                string directory = engine == null || engine.Host == null ? null : System.IO.Path.GetDirectoryName(engine.Host.EndpointPath);
                ButtonDialog.Show("MCP Server", ex.GetBaseException().Message +
                    (directory == null ? "" : "\n\nConnection folder: " + directory) +
                    "\n\nUse Revit and the desktop client under the same Windows account.");
                return Result.Cancelled;
            }
        }
    }
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class EngineInformationCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            var engine = Engine.Current;
            var window = new InformationWindow(typeof(Engine).Assembly.GetName().Version,
                token => engine == null ? null : engine.NewerPublishedVersion(token), Engine.RibbonTabName);
            new System.Windows.Interop.WindowInteropHelper(window).Owner = data.Application.MainWindowHandle;
            window.ShowDialog();
            return Result.Succeeded;
        }
    }
}

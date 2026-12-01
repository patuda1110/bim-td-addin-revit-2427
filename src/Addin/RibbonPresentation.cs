using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal interface IRibbonButton
    {
        string Name { get; }
        string Text { get; set; }
        string ToolTip { get; set; }
        string LongDescription { get; set; }
        string AssemblyName { get; set; }
        string ClassName { get; set; }
        string AvailabilityClassName { get; set; }
        ImageSource Image { get; set; }
        ImageSource LargeImage { get; set; }
        bool Visible { get; set; }
    }
    internal sealed class RibbonPresentation : IDisposable
    {
        readonly IRibbonButton connect, status, reload, information;
        readonly List<Action> restore = new List<Action>();
        bool refreshAfterLoader;
        internal bool LegacyReload { get; private set; }
        public RibbonPresentation(IEnumerable<IRibbonButton> buttons)
        {
            var items = buttons.ToDictionary(b => b.Name);
            if (!items.TryGetValue("BimTd.Toggle", out connect) || !items.TryGetValue("BimTd.Status", out status) || !items.TryGetValue("BimTd.Reload", out reload))
                throw new InvalidOperationException("The bimTD ribbon buttons are missing. Install the bimTD loader before loading this engine.");
            LegacyReload = reload.Text == "Reload";
            Capture(connect); Capture(status); Capture(reload);
            if (items.TryGetValue("BimTd.Information", out information)) Capture(information);
        }
        public void Apply(string enginePath, string toggleClass, string statusClass, string availabilityClass, string informationClass = null)
        {
            Bind(connect, enginePath, toggleClass, availabilityClass);
            Bind(status, enginePath, informationClass ?? statusClass, availabilityClass);
            connect.Image = Icon(0); status.Image = Icon(3); reload.Image = Icon(2);
            connect.LongDescription = "Disconnected by default. Enables model access, ribbon commands, and full-trust C# execution through MCP. Scripts compile without running by default. Run scripts only for tasks you authorize. Script execution is not sandboxed.";
            status.Text = "Information"; status.ToolTip = "View bimTD information.";
            status.LongDescription = "View the bimTD version and author information.";
            if (LegacyReload)
            {
                reload.ToolTip = "Load updated bimTD tools, icons and tooltips without closing Revit.";
                reload.LongDescription = "Loads the latest installed engine and preserves the connection state. Pending MCP requests are cancelled.";
            }
            else
            {
                reload.Text = "Update";
                reload.ToolTip = "Check online and load the latest bimTD version.";
                reload.LongDescription = "Checks the official release and automatically loads a verified update without closing Revit. Updating preserves the connection state and cancels pending MCP requests.";
            }
            if (information != null)
            {
                information.Visible = false;
            }
            UpdateConnection(false);
            refreshAfterLoader = true;
        }
        public void RefreshAfterLoader(bool connected)
        {
            if (!refreshAfterLoader) return;
            UpdateConnection(connected);
            refreshAfterLoader = false;
        }
        internal void HidePanel(Func<bool> read, Action<bool> write)
        {
            var previous = read();
            restore.Add(() => write(previous));
            write(false);
        }
        public void UpdateConnection(bool connected)
        {
            connect.Text = connected ? "Stop MCP Server" : "Start MCP Server";
            connect.ToolTip = connected ? "Stop the local Revit MCP listener and disconnect desktop clients." : "Start the local Revit listener for Claude Desktop and Codex Desktop.";
        }
        static void Bind(IRibbonButton button, string assembly, string command, string availability)
        { button.AssemblyName = assembly; button.ClassName = command; button.AvailabilityClassName = availability; }
        void Capture(IRibbonButton button)
        {
            var assembly=button.AssemblyName;var command=button.ClassName;var availability=button.AvailabilityClassName;
            var text=button.Text;var tip=button.ToolTip;var description=button.LongDescription;var image=button.Image;
            var largeImage=button.LargeImage;var visible=button.Visible;
            restore.Add(()=>{if(button.AssemblyName!=assembly)button.AssemblyName=assembly;});restore.Add(()=>{if(button.ClassName!=command)button.ClassName=command;});restore.Add(()=>{if(button.AvailabilityClassName!=availability)button.AvailabilityClassName=availability;});
            restore.Add(()=>button.Text=text);restore.Add(()=>button.ToolTip=tip);restore.Add(()=>button.LongDescription=description);restore.Add(()=>button.Image=image);
            restore.Add(()=>button.LargeImage=largeImage);restore.Add(()=>button.Visible=visible);
        }
        public void Dispose()
        {
            var errors=new List<Exception>();
            for(int i=restore.Count-1;i>=0;i--)
            {
                try { restore[i](); }
                catch(Exception ex)
                {
                    errors.Add(ex);
                    try
                    {
                        var folder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BIM TD","Logs");
                        System.IO.Directory.CreateDirectory(folder);
                        System.IO.File.AppendAllText(System.IO.Path.Combine(folder,"reload-ui.log"),DateTime.UtcNow.ToString("o")+"\n"+ex.ToString()+"\n\n");
                    }
                    catch(Exception) { }
                }
            }
            if(errors.Count>0)throw new AggregateException("Unable to restore the bimTD ribbon. Restart Revit before reconnecting.",errors);
            restore.Clear();
        }
        internal static ImageSource Icon(int kind, int size = 16)
        {
            var group=new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new System.Windows.Rect(0,0,16,16))));
            var pen=new Pen(new SolidColorBrush(Color.FromRgb(198,90,17)),1.4);
            if(kind==0)group.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M5,3 L5,6 M11,3 L11,6 M4,6 L12,6 L12,8 Q12,11 8,11 Q4,11 4,8 Z M8,11 L8,14")));
            else if(kind==1){group.Children.Add(new GeometryDrawing(null,pen,new EllipseGeometry(new System.Windows.Point(8,8),6,6)));group.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M3,8 L4,8 M8,3 L8,4 M12,8 L13,8 M5,12 L11,12 M8,8 L11,5")));group.Children.Add(new GeometryDrawing(pen.Brush,null,new EllipseGeometry(new System.Windows.Point(8,8),1,1)));}
            else if(kind==2)group.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M12,6 A4.5,4.5 0 1 0 12,11 M12,3 L12,6 L9,6")));
            else if(kind==3){group.Children.Add(new GeometryDrawing(null,pen,new EllipseGeometry(new System.Windows.Point(8,8),7,7)));group.Children.Add(new GeometryDrawing(null,pen,Geometry.Parse("M8,6.5 L8,13 M8,3 L8,4.5")));}
            else throw new ArgumentOutOfRangeException("kind");
            if(size!=16)group.Transform=new ScaleTransform(size/16.0,size/16.0);
            var image=new DrawingImage(group);image.Freeze();return image;
        }
    }
}

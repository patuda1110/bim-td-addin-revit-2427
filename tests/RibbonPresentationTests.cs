using System;
using System.Windows.Media;
using BimTd.Revit;
class RibbonPresentationTests
{
    sealed class Button : IRibbonButton
    {
        public string Name {get;set;} public string Text {get;set;} public string ToolTip {get;set;} public string LongDescription {get;set;}
        public bool FailClassOnce,RejectUnchangedBindingWrites; string command,assembly,availability;
        public string AssemblyName {get{return assembly;}set{if(RejectUnchangedBindingWrites&&value==assembly)throw new InvalidOperationException("active command binding");assembly=value;}}
        public string ClassName {get{return command;}set{if(FailClassOnce){FailClassOnce=false;throw new InvalidOperationException("setter failure");}if(RejectUnchangedBindingWrites&&value==command)throw new InvalidOperationException("active command binding");command=value;}}
        public string AvailabilityClassName {get{return availability;}set{if(RejectUnchangedBindingWrites&&value==availability)throw new InvalidOperationException("active command binding");availability=value;}}
        public ImageSource Image {get;set;}
        public ImageSource LargeImage {get;set;}
        public bool Visible {get;set;}
    }
    static Button Make(string name){return new Button{Name="BimTd."+name,Text="original",ToolTip="old tip",LongDescription="old help",AssemblyName="loader.dll",ClassName="Loader."+name,AvailabilityClassName="Loader.Availability"};}
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static byte[] Pixels(ImageSource image)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawImage(image, new System.Windows.Rect(0, 0, 16, 16));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(16, 16, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[16 * 16 * 4];
        bitmap.CopyPixels(pixels, 64, 0);
        return pixels;
    }
    static byte Alpha(byte[] pixels, int x, int y) { return pixels[(y * 16 + x) * 4 + 3]; }
    [STAThread]static void Main()
    {
        var connect=Make("Toggle");var status=Make("Status");var reload=Make("Reload");
        reload.Text="Reload";
        reload.RejectUnchangedBindingWrites=true;
        using(var view=new RibbonPresentation(new IRibbonButton[]{connect,status,reload}))
        {
            view.Apply("engine-1.dll","Engine.Toggle","Engine.Information","Engine.Available");
            Check(view.LegacyReload && reload.Text=="Reload" && reload.ToolTip.Contains("Load updated"),"old loader advertises its local Reload command");
            Check(connect.AssemblyName=="engine-1.dll"&&status.AssemblyName=="engine-1.dll"&&reload.AssemblyName=="loader.dll","commands refreshed while Reload stays stable");
            Check(connect.Image!=null&&status.Image!=null&&reload.Image!=null,"all three icons refreshed");
            Check(status.Text=="Information"&&status.ClassName=="Engine.Information","Information replaces Status in the middle stacked position");
            var startIcon = connect.Image;
            view.UpdateConnection(true);Check(connect.Text=="Stop MCP Server","connected presentation");
            var stopIcon = connect.Image;
            var startPixels = Pixels(startIcon);
            var stopPixels = Pixels(stopIcon);
            Check(Alpha(startPixels, 11, 3) == 0 && Alpha(stopPixels, 11, 3) == 255,
                "Start tapers to the right while Stop has square corners");
            Check(Alpha(startPixels, 7, 8) == 255 && Alpha(stopPixels, 7, 8) == 255,
                "both action glyphs have a solid center");
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    bool insideSquare = x >= 3 && x < 13 && y >= 3 && y < 13;
                    if (Alpha(stopPixels, x, y) != (insideSquare ? 255 : 0))
                        throw new Exception("Stop must contain only a centered square");
                    if ((x < 4 || x >= 14 || y < 2 || y >= 14) && Alpha(startPixels, x, y) != 0)
                        throw new Exception("Start has unexpected artwork outside the play triangle");
                }
            view.UpdateConnection(false);Check(connect.Text=="Start MCP Server","disconnected presentation");
            Check(ReferenceEquals(startIcon,connect.Image),"stopping the listener restores the Start icon");
            connect.Text="loader text";connect.ToolTip="loader tip";connect.Image=null;
            view.RefreshAfterLoader(true);
            Check(connect.Text=="Stop MCP Server"&&connect.ToolTip!="loader tip"&&ReferenceEquals(stopIcon,connect.Image),"deferred refresh restores the running listener icon after legacy loader startup");
            connect.Text="unchanged";view.RefreshAfterLoader(false);
            Check(connect.Text=="unchanged","deferred refresh runs once per engine apply");
        }
        Check(connect.Text=="original"&&status.ToolTip=="old tip"&&connect.AssemblyName=="loader.dll"&&status.ClassName=="Loader.Status"&&reload.Image==null,"shutdown restores all prior content and command bindings");
        using(var view=new RibbonPresentation(new IRibbonButton[]{connect,status,reload}))
        {view.Apply("engine-2.dll","Engine.Toggle","Engine.Information","Engine.Available");Check(connect.AssemblyName=="engine-2.dll"&&status.AssemblyName=="engine-2.dll","next engine updates existing buttons");}
        try {new RibbonPresentation(new IRibbonButton[]{connect,status});throw new Exception("missing button accepted");}catch(InvalidOperationException){}
        Check(connect.AssemblyName=="loader.dll"&&connect.Text=="original","missing button leaves ribbon untouched");
        try {using(var view=new RibbonPresentation(new IRibbonButton[]{connect,status,reload})){connect.FailClassOnce=true;view.Apply("bad.dll","Engine.Toggle","Engine.Information","Engine.Available");}throw new Exception("setter failure ignored");}catch(InvalidOperationException){}
        Check(connect.AssemblyName=="loader.dll"&&status.ClassName=="Loader.Status","partially applied changes roll back on startup failure");
        var information=Make("Information");information.Visible=false;
        using(var view=new RibbonPresentation(new IRibbonButton[]{connect,status,reload,information}))
        {
            view.Apply("engine-3.dll","Engine.Toggle","Engine.Information","Engine.Available","Engine.Information");
            Check(!information.Visible,"previous large Information button is hidden");
            Check(status.AssemblyName=="engine-3.dll"&&status.ClassName=="Engine.Information"&&status.Text=="Information","stacked Information command targets the new engine");
        }
        Check(!information.Visible&&information.AssemblyName=="loader.dll"&&information.LargeImage==null,"Information state restored on engine stop");
        reload.Text="Check for Updates";
        using(var view=new RibbonPresentation(new IRibbonButton[]{connect,status,reload}))
        {
            view.Apply("engine-4.dll","Engine.Toggle","Engine.Information","Engine.Available");
            Check(!view.LegacyReload && reload.Text=="Update" && reload.ToolTip.Contains("online"),"engine-only upgrade renames an installed Check for Updates button to Update");
            Check(reload.ClassName=="Loader.Reload" && reload.AssemblyName=="loader.dll","stable update button keeps its command bindings");
        }
        Check(reload.Text=="Check for Updates" && reload.ToolTip=="old tip","update presentation restored after shutdown");
        var icons = new[] { BimTd.McpServerIcon.ForListener(false), BimTd.McpServerIcon.ForListener(true),
            RibbonPresentation.Icon(1), RibbonPresentation.Icon(2), RibbonPresentation.Icon(3) };
        for(int i=0;i<icons.Length;i++)
        {
            var pixels=Pixels(icons[i]);
            Check(pixels[3]==0&&pixels[1023]==0,"icon "+i+" transparent corners");
            int colored=0;for(int p=0;p<1024;p+=4)if(pixels[p+3]>0){colored++;if(pixels[p+2]<=pixels[p+1]||pixels[p+1]<=pixels[p])throw new Exception("non-orange icon pixel");}
            Check(colored>0,"icon "+i+" dark orange foreground");
        }
    }
}

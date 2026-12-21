using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed partial class TDSheetWindow
    {
        static readonly string[] ImageFormats={"PNG","JPG","TIFF","BMP","TGA"};
        readonly Dictionary<string,Border> formatTiles=new Dictionary<string,Border>();
        readonly Dictionary<FrameworkElement,string[]> formatSections=new Dictionary<FrameworkElement,string[]>();
        readonly WrapPanel settingsBody=new WrapPanel();
        readonly ScrollViewer settingsScroll=new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        readonly CheckBox imageGroup=new CheckBox();
        readonly TextBlock formatTitle=Label(""), formatsSummary=Label("");
        string activeFormat="PDF";
        string[] lastImages={"PNG"};
        static string FormatGroup(string name) { return ImageFormats.Contains(name) ? "Images" : name; }

        Border FormatTile(string name)
        {
            var tick=name=="Images" ? imageGroup : formats[name];
            tick.Content=null;
            tick.VerticalAlignment=VerticalAlignment.Center;
            tick.ToolTip="Export "+name;
            AutomationProperties.SetName(tick,"Export "+name);
            var paper=new Grid { Width=48, Height=43 };
            var shape=Drawing("M3,1 H24 L34,11 V40 H3 Z M24,1 V11 H34",32,40,Muted);
            paper.Children.Add(shape);
            var code=Label(name=="Images" ? "IMG" : name);
            code.Foreground=Brushes.White;
            code.FontSize=11;
            code.FontWeight=FontWeights.SemiBold;
            code.HorizontalAlignment=HorizontalAlignment.Center;
            var band=new Border { Background=Orange, CornerRadius=new CornerRadius(2), Child=code, Height=17,
                Width=40, VerticalAlignment=VerticalAlignment.Bottom, Margin=new Thickness(0,0,0,6) };
            paper.Children.Add(band);
            var button=ActionButton("",delegate { FocusFormat(name); });
            button.Width=50;
            button.Height=48;
            button.Content=paper;
            button.Padding=new Thickness(0);
            button.BorderThickness=new Thickness(0);
            button.Background=Brushes.Transparent;
            button.ToolTip="Show "+name+" settings";
            AutomationProperties.SetName(button,name+" settings");
            var group=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center };
            group.Children.Add(tick);
            group.Children.Add(button);
            var tile=new Border { Child=group, BorderThickness=new Thickness(0,0,0,3),
                Margin=new Thickness(1,0,1,2), Background=Brushes.Transparent };
            // Keep all format choices on a single row, even at the minimum window width.
            tile.SizeChanged+=delegate
            {
                bool compact=tile.ActualWidth<72;
                shape.Visibility=compact ? Visibility.Collapsed : Visibility.Visible;
                paper.Width=compact ? 39 : 48;
                paper.Height=compact ? 23 : 43;
                button.Width=compact ? 41 : 50;
                button.Height=compact ? 30 : 50;
                band.Width=compact ? 38 : 40;
                band.VerticalAlignment=compact ? VerticalAlignment.Center : VerticalAlignment.Bottom;
                band.Margin=new Thickness(0,0,0,compact?0:6);
            };
            formatTiles[name]=tile;
            tick.Click+=delegate
            {
                if (name=="Images")
                {
                    if (tick.IsChecked!=true) lastImages=ImageFormats.Where(i=>formats[i].IsChecked==true).ToArray();
                    foreach (var img in ImageFormats) formats[img].IsChecked=tick.IsChecked==true && lastImages.Contains(img);
                }
                if (tick.IsChecked==true) FocusFormat(name);
                else FormatUnchecked(name);
            };
            return tile;
        }

        void FormatUnchecked(string name)
        {
            if (activeFormat==name)
            {
                var next=TDPlan.Formats.FirstOrDefault(f=>formats[f].IsChecked==true);
                FocusFormat(next==null ? null : FormatGroup(next));
            }
            else RefreshFormats();
        }

        void ArrangeSettings()
        {
            int count=settingsBody.Children.Cast<UIElement>().Count(k=>k.Visibility==Visibility.Visible);
            double width=settingsBody.ActualWidth;
            if (width<=0 || count==0) return;
            int columns=width>=1000 ? 3 : width>=790 ? 2 : 1;
            double columnWidth=Math.Floor(width/Math.Min(count,columns))-9;
            foreach (FrameworkElement group in settingsBody.Children) group.Width=Math.Max(0,columnWidth);
        }

        void FocusFormat(string name)
        {
            activeFormat=name;
            foreach (var pair in formatTiles)
            {
                bool current=pair.Key==name;
                pair.Value.Background=current ? Highlight : Brushes.Transparent;
                pair.Value.BorderBrush=current ? Orange : Brushes.Transparent;
            }
            foreach (var pair in formatSections)
                pair.Key.Visibility=pair.Value.Contains(name) ? Visibility.Visible : Visibility.Collapsed;
            ArrangeSettings();
            settingsScroll.ScrollToTop();
            RefreshFormats();
        }

        void RefreshFormats()
        {
            if (loading) return;
            if (activeFormat=="PDF") UpdatePdf();
            var selected=TDPlan.Formats.Where(f=>formats[f].IsChecked==true).ToList();
            var images=selected.Where(ImageFormats.Contains).ToArray();
            imageGroup.IsChecked=images.Length!=0;
            if (images.Length!=0) lastImages=images;
            imageGroup.ToolTip=images.Length==0 ? "Export images" : String.Join(", ",images);
            formatsSummary.Text=selected.Count==0 ? "No formats selected" : "Export   "+String.Join("  /  ",selected);
            bool included=selected.Any(s=>FormatGroup(s)==activeFormat);
            formatTitle.Text=activeFormat==null ? "Select a format to see its settings" : (activeFormat=="Images" ? "Image" : activeFormat)+" settings"+(included ? "" : "   (not selected)");
            if (options.ContainsKey("ImageLine"))
                options["ImageLine"].IsEnabled=options["ImageShaded"].IsEnabled=images.Length<=1;
            if (options.ContainsKey("Jpeg"))
                ((FrameworkElement)options["Jpeg"].Parent).Visibility=formats["JPG"].IsChecked==true || ValueOf(options["ImageShaded"])=="JPG" || ValueOf(options["ImageLine"])=="JPG" ? Visibility.Visible : Visibility.Collapsed;
        }

        void SettingsSection(string forNames,string title,params FrameworkElement[] children)
        {
            var stack=new StackPanel { Margin=new Thickness(11,8,4,3) };
            foreach (var element in children) stack.Children.Add(element);
            var heading=Label(title);
            heading.FontWeight=FontWeights.SemiBold;
            var group=new GroupBox { Header=heading, Content=stack, BorderBrush=Rule, Margin=new Thickness(0,1,9,8), VerticalAlignment=VerticalAlignment.Top };
            formatSections.Add(group,forNames.Split(' '));
            settingsBody.Children.Add(group);
        }
        static StackPanel SettingField(string name,Control input)
        {
            var row=Field(name,input);
            ((TextBlock)row.Children[0]).Width=92;
            row.Margin=new Thickness(0,0,0,7);
            return row;
        }

        static Expander Details(string title,FrameworkElement body)
        {
            body.Margin=new Thickness(4,10,0,0);
            return new Expander { Header=title, Content=body, Foreground=Muted, Margin=new Thickness(0,4,0,6) };
        }
        static TextBlock Hint(string value)
        {
            var text=Label(value);
            text.Foreground=Muted;
            text.Margin=new Thickness(0,0,0,7);
            return text;
        }
        FrameworkElement Setting(string label,string name,string items,int width=160)
        {
            var list=items.Split('|');
            return SettingField(label,Choice(name,list,list[0],width));
        }

        FrameworkElement Numeric(string name,string value,string label)
        {
            var field=Input(value,106);
            options[name]=field;
            return SettingField(label,field);
        }

        void OtherFormats()
        {
            var cad=Flag("CadOverride","Override setup values");
            var setup=Choice("Dwg",new[]{"Default"}.Concat(data.Dwg),"Default",198);
            var basic=PdfBox("Revit export setup",Line(Field("DWG / DXF setup",setup)),cad,
                Hint("Turn on overrides to adjust the selected setup for this batch."));
            var geo=PdfBox("Geometry and coordinates",Setting("Units","CadUnit","Default|Millimeter|Centimeter|Meter|Foot|Inch"),
                Setting("Solids","CadSolid","Polymesh|ACIS"),Flag("CadShared","Use shared coordinates"),Flag("CadAreas","Export areas as polylines"));
            var layers=PdfBox("File and graphics",Setting("Version","CadVersion","Default|R2018|R2013|R2010|R2007"),
                Setting("Colors","CadColors","IndexColors|TrueColor|TrueColorPerView"),Setting("Line scaling","CadLine","ModelSpace|PaperSpace|ViewScale"));
            var visibility=PdfBox("Visibility",Flag("CadPlanes","Hide reference planes",true),Flag("CadScope","Hide scope boxes",true),
                Flag("CadTags","Hide unreferenced view tags",true),Flag("CadCoincident","Preserve coincident lines"));
            foreach(var box in new[]{geo,layers,visibility}) box.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=cad});
            StackPanel a,b,c;
            FormatColumns("DWG DXF",out a,out b,out c);
            a.Children.Add(basic);
            var xref=PdfBox("DWG references",Flag("Xrefs","Export views and links as external references"));
            a.Children.Add(xref);
            formatSections.Add(xref,new[]{"DWG"});
            b.Children.Add(layers); b.Children.Add(geo); c.Children.Add(visibility);

            var seed=Input("",140);
            options["Seed"]=seed;
            var dgn=Choice("Dgn",new[]{"Default"}.Concat(data.Dgn),"Default",176);
            var refs=Flag("DgnRefs","Keep external references");
            dgn.SelectionChanged+=delegate {refs.IsEnabled=dgn.SelectedIndex==0;};
            SettingsSection("DGN","MicroStation",SettingField("DGN setup",dgn),refs,
                Hint("Saved setups control references. Revit may prompt for unsupported elements."));
            SettingsSection("DGN","V8 seed file",PathField(seed,"DGN seed file|*.dgn"),Hint("Leave blank for the setup seed or the installed 2D / 3D metric seed."));
            var crop=Check("Hide crop boundaries");
            crop.SetBinding(CheckBox.IsCheckedProperty,new System.Windows.Data.Binding("IsChecked"){Source=options["HideCrop"],Mode=System.Windows.Data.BindingMode.TwoWay});
            SettingsSection("DWF DWFx","Sheet",SettingField("Page size",Choice("DwfPaper",data.Papers,"Default")),
                Setting("Layout","DwfOrientation","Auto|Landscape|Portrait"),Line(crop));
            SettingsSection("DWF DWFx","Geometry and properties",Line(Flag("DwfProperties","Export element properties",true),
                Flag("Textures","Export textures"),Flag("Areas","Room, space and area geometry")));
            SettingsSection("DWF DWFx","Images",Setting("Format","DwfImage","Lossless|Lossy"),Setting("Quality","DwfQuality","Default|Low|Medium|High"));
            SettingsSection("NWC","Model",Line(Flag("NwcModel","Entire model per selected 3D view"),Flag("Shared","Use shared coordinates",true),
                Flag("Links","Include linked models"),Flag("NwcCad","Convert linked CAD files",true)),Hint("Select 3D views. Revit needs the Navisworks exporter."));
            SettingsSection("NWC","Conversion",Setting("Faceting","NwcFactor","1|0.25|0.5|2|4"),
                Line(Flag("NwcLevels","Divide into levels",true),Flag("NwcLights","Convert lights"),Flag("NwcMaterials","Find missing materials",true),
                Flag("NwcRooms","Export room geometry"),Flag("NwcParts","Export parts")));
            SettingsSection("NWC","Data",Setting("Parameters","NwcParameters","All|Elements|None"),
                Line(Flag("Properties","Convert element properties",true),Flag("NwcIds","Export element IDs",true),
                Flag("NwcRoomData","Room as attribute",true),Flag("NwcUrls","Export URLs",true)));

            var imageChoices=Line(ImageFormats.Select(f=>formats[f]).ToArray());
            Add(imageChoices,Field("JPEG",Choice("Jpeg",new[]{"Lossless","Medium","Smallest"},"Lossless",120)));
            SettingsSection("Images","Image formats",imageChoices);
            var fitSize=Numeric("Pixels","2400","Pixels");
            var axis=Setting("Direction","ImageAxis","Horizontal|Vertical");
            var zoomSize=Numeric("ImageZoom","100","Zoom (%)");
            var mode=Setting("Sizing","ImageScale","Fit|Zoom");
            Action sizing=delegate {
                bool fitImage=ValueOf(options["ImageScale"])=="Fit";
                fitSize.Visibility=axis.Visibility=fitImage?Visibility.Visible:Visibility.Collapsed;
                zoomSize.Visibility=fitImage?Visibility.Collapsed:Visibility.Visible;
            };
            sizing();
            ((ComboBox)options["ImageScale"]).SelectionChanged+=delegate {sizing();};
            SettingsSection("Images HTML","Image size",mode,fitSize,axis,zoomSize,Setting("Raster DPI","ImageDpi","150|72|300|600"));
            SettingsSection("Images","Single-format override",Setting("Shaded","ImageShaded","Same|PNG|BMP|TIFF|TGA|JPG"),
                Setting("Non-shaded","ImageLine","Same|PNG|BMP|TIFF|TGA|JPG"),Hint("Same uses the selected type. Sheets follow the non-shaded setting."));
            foreach (var field in new[]{"ImageLine","ImageShaded"}) ((ComboBox)options[field]).SelectionChanged+=delegate {RefreshFormats();};
            SettingsSection("HTML","Web gallery",Hint("Each HTML file embeds PNG previews. Use Combine on the Create tab to build a gallery."));
        }

        FrameworkElement FormatPage()
        {
            var panel=new DockPanel();
            var tiles=new System.Windows.Controls.Primitives.UniformGrid { Rows=1, MaxWidth=1120 };
            foreach (string format in TDPlan.Formats)
            {
                var c=Check(format,format=="PDF");
                formats.Add(format,c);
                if (ImageFormats.Contains(format)) c.Click+=delegate
                {
                    if (ImageFormats.Any(i=>formats[i].IsChecked==true)) RefreshFormats();
                    else FormatUnchecked("Images");
                };
            }
            foreach (var name in TDPlan.Formats.Select(FormatGroup).Distinct()) tiles.Children.Add(FormatTile(name));
            DockIn(panel,tiles,Dock.Top);
            var titleRow=new DockPanel { Margin=new Thickness(0,12,0,9) };
            formatTitle.FontSize=16;
            formatTitle.FontWeight=FontWeights.SemiBold;
            DockIn(titleRow,formatTitle,Dock.Left);
            formatsSummary.Foreground=Muted;
            formatsSummary.Margin=new Thickness(12,0,0,0);
            formatsSummary.HorizontalAlignment=HorizontalAlignment.Right;
            titleRow.Children.Add(formatsSummary);
            DockIn(panel,titleRow,Dock.Top);
            DockIn(panel,Hint("Tick the formats to export. Click a file icon to view its settings."),Dock.Bottom);

            PdfSettings();
            OtherFormats();
            IfcSettings();
            XmlSettings();
            settingsBody.Margin=new Thickness(0,0,-9,0);
            settingsBody.SizeChanged+=delegate { ArrangeSettings(); };
            settingsScroll.Content=settingsBody;
            panel.Children.Add(settingsScroll);
            FocusFormat("PDF");
            return panel;
        }
    }
}

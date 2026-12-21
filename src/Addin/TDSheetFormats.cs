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
            int columns=width>=1000 ? 3 : (width>=790 || (activeFormat=="PDF" && width>=644)) ? 2 : 1;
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
            var selected=TDPlan.Formats.Where(f=>formats[f].IsChecked==true).ToList();
            var images=selected.Where(ImageFormats.Contains).ToArray();
            imageGroup.IsChecked=images.Length!=0;
            if (images.Length!=0) lastImages=images;
            imageGroup.ToolTip=images.Length==0 ? "Export images" : String.Join(", ",images);
            formatsSummary.Text=selected.Count==0 ? "No formats selected" : "Export   "+String.Join("  /  ",selected);
            bool included=selected.Any(s=>FormatGroup(s)==activeFormat);
            formatTitle.Text=activeFormat==null ? "Select a format to see its settings" : (activeFormat=="Images" ? "Image" : activeFormat)+" settings"+(included ? "" : "   (not selected)");
            if (options.ContainsKey("Jpeg"))
                ((FrameworkElement)options["Jpeg"].Parent).Visibility=formats["JPG"].IsChecked==true ? Visibility.Visible : Visibility.Collapsed;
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

            var paper=Choice("Paper",data.Papers,"Default",165);
            var orientation=SettingField("Orientation",Choice("Orientation",new[]{"Auto","Portrait","Landscape"},"Auto",133));
            var scale=SettingField("Zoom (%)",Choice("Scale",new[]{"Fit","25","50","75","100","125","150","200"},"100",90));
            var auto=Label("Use the view or title block size.");
            auto.Foreground=Muted;
            auto.Margin=new Thickness(0,0,0,7);
            Action size=delegate
            {
                bool fixedSize=(string)paper.SelectedItem!="Default";
                orientation.Visibility=scale.Visibility=fixedSize ? Visibility.Visible : Visibility.Collapsed;
                auto.Visibility=fixedSize ? Visibility.Collapsed : Visibility.Visible;
            };
            paper.SelectionChanged+=delegate { size(); }; size();
            SettingsSection("PDF","Paper",SettingField("Paper size",paper),orientation,scale,auto);
            var raster=Flag("Raster","Raster processing");
            var quality=SettingField("Raster quality",Choice("RasterQuality",new[]{"Low","Medium","High","Presentation"},"High",120));
            SettingsSection("PDF","Appearance",SettingField("Colors",Choice("Color",new[]{"Color","BlackLine","GrayScale"},"Color",140)),
                SettingField("DPI",Choice("Quality",data.Quality,"300",95)),quality,Line(raster));
            var morePdf=Details("Line and visibility options",Line(Flag("HidePlanes","Hide reference planes",true),
                    Flag("HideScope","Hide scope boxes",true),Flag("HideTags","Hide unreferenced tags"),
                    Flag("Thin","Replace halftone with thin lines"),Flag("Blue","View links in blue")));
            formatSections.Add(morePdf,new[]{"PDF"});
            SettingsSection("PDF DWF DWFx","Visibility",Line(Flag("HideCrop","Hide crop boundaries",true)),morePdf);
            SettingsSection("DWG DXF","Revit export setup",Line(Field("DWG / DXF setup",Choice("Dwg",new[]{"Default"}.Concat(data.Dwg),"Default",256))));
            SettingsSection("DWG","References",Line(Flag("Xrefs","Export views and links as external references")));
            SettingsSection("DGN","Revit export setup",Line(Field("DGN setup",Choice("Dgn",new[]{"Default"}.Concat(data.Dgn),"Default",256))));
            SettingsSection("DWF DWFx","Geometry",Line(Flag("Textures","Export textures"),Flag("Areas","Include room and area geometry")));
            SettingsSection("IFC","Model",Line(Field("IFC version",Choice("Ifc",new[]{"Default","IFC2x3","IFC2x3CV2","IFC4","IFC4RV"},"Default"))),
                Details("IFC options",Line(Flag("Quantities","Export base quantities"),Flag("SplitWalls","Split walls and columns by level"),
                    Field("Space boundary level",Choice("Boundary",new[]{"0","1","2"},"0",62)))),
                Hint("Select a 3D view in the active project for IFC export."));
            SettingsSection("NWC","Model",Line(Flag("Links","Include linked models"),Flag("Shared","Use shared coordinates",true)),
                Hint("NWC requires a 3D view and the Navisworks exporter."));
            SettingsSection("DWF DWFx NWC","Object data",Line(Flag("Properties","Include object properties",true)));
            var imageChoices=Line(ImageFormats.Select(f=>formats[f]).ToArray());
            Add(imageChoices,Field("JPEG",Choice("Jpeg",new[]{"Lossless","Medium","Smallest"},"Lossless",120)));
            SettingsSection("Images","Image formats",imageChoices);
            SettingsSection("Images HTML","Resolution",
                Line(Field("Fit (px)",Choice("Pixels",new[]{"640","1024","1600","1920","2400","3200","4096","6400","8192"},"2400",110)),
                    Choice("ImageAxis",new[]{"Horizontal","Vertical"},"Horizontal",118),
                    Field("DPI",Choice("ImageDpi",new[]{"72","150","300","600"},"150",78))));
            SettingsSection("HTML","Preview",Hint("Each HTML file embeds PNG previews. Use Combine on the Create tab to build a gallery."));
            SettingsSection("XML","Parameters",Line(Flag("ProjectXml","Include project information")),
                Hint("Each XML file contains the parameters of one sheet or view."));
            settingsBody.Margin=new Thickness(0,0,-9,0);
            settingsBody.SizeChanged+=delegate { ArrangeSettings(); };
            settingsScroll.Content=settingsBody;
            panel.Children.Add(settingsScroll);
            FocusFormat("PDF");
            return panel;
        }
    }
}
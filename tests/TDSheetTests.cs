using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BimTd.Revit;

partial class TDSheetTests
{
    static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T) yield return (T)child;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }

    static void Layout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(delegate { }));
        window.UpdateLayout();
    }

    static void Click(Window window,string name)
    {
        var b=Descendants<Button>(window).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)==name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(window);
    }

    static T Named<T>(Window w,string name) where T: FrameworkElement
    {
        return Descendants<T>(w).Single(c=>AutomationProperties.GetName(c)==name && c.IsVisible);
    }

    static void Toggle(Window w,string name)
    {
        var check=Named<CheckBox>(w,name);
        typeof(ToggleButton).GetMethod("OnClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(check,null);
        Layout(w);
    }

    static void ResizeHeader(Window window, DataGrid grid, DataGridColumn column)
    {
        foreach (var delta in new[] { -900d, 85d })
        {
            var header = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == column);
            var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
            grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            grip.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Layout(window);
            var viewer = Descendants<ScrollViewer>(grid).First();
            var last = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns.Last(c => c.Visibility == Visibility.Visible));
            Check(last.TranslatePoint(new Point(), grid).X + last.ActualWidth >= viewer.ViewportWidth - 1, "Trailing space.");
        }
    }

    static void Capture(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        var capture = new DrawingVisual();
        using (var context = capture.RenderOpen())
        {
            var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
            context.DrawRectangle(window.Background, null, bounds);
            context.DrawRectangle(new VisualBrush(content), null, bounds);
        }
        image.Render(capture);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(path)) encoder.Save(stream);
    }

    static void CheckHostOnly(string dir)
    {
        var data=new TDData();
        int reads=0, formats=0, lookups=0, sets=0, fields=0;
        data.ReadFields=delegate { fields++; data.Keys.Add("Office parameter"); };
        data.ReadFormats=delegate { formats++; data.Papers.Add("Default"); data.Quality.Add("300"); };
        for (int i=0;i<2500;i++)
        {
            var row=new TDItem{Sheet=true,Id="s"+i,Fields={{"Project","Studio"},{"Number","A"+i},{"Name","Sheet "+i},{"Type","DrawingSheet"}}};
            row.Lookup=key=>{ lookups++; return key=="Size" ? "A1" : "B"; };
            row.ReadSets=delegate { sets++; return new List<string>{"Issue"}; };
            data.Rows.Add(row);
        }
        data.ReadViews=delegate
        {
            reads++;
            data.Keys.Add("View field");
            data.Rows.Add(new TDItem{Id="v0",Fields={{"Project","Studio"},{"Name","Plan"},{"Type","FloorPlan"}}});
        };
        var w=new TDSheetWindow(data){WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
        var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        try
        {
            w.Show(); Layout(w);
            var grid=Descendants<DataGrid>(w).First();
            Check(grid.Items.Count==2500 && reads==0 && formats==0 && sets==0,"Opening Selection reads only host sheets");
            Check(!Descendants<Button>(w).Any(b=>AutomationProperties.GetName(b)=="Linked files") &&
                !grid.Columns.Any(c=>Equals(c.Header,"File")),"No linked files menu or extra file column");
            var search=Named<TextBox>(w,"Search sheets and views");
            search.Text="not-present"; Layout(w); search.Clear(); Layout(w);
            Check(fields==0 && lookups==0 && grid.Columns.Count==4,"Selection and search must not read outlines, revisions or parameters");
            Click(w,"Custom file name"); Click(w,"Custom file name");
            Check(fields==1 && lookups==0,"Load parameter choices only on demand");
            Console.WriteLine("Initial sheet detail reads: "+lookups+" out of 5000");
            ResizeHeader(w,grid,grid.Columns[1]);
            var p=new TDProfile{Selection=new[]{"s0","Link A|s1","Link B|v0"},Folder=dir,Columns=new[]{"Size","Revision"},
                Overrides=new[]{"Link A|s1","Wrong","s0","Custom plan"}};
            typeof(TDSheetWindow).GetMethod("Apply",flags).Invoke(w,new object[]{p});
            Layout(w);
            var saved=(TDProfile)typeof(TDSheetWindow).GetMethod("Settings",flags).Invoke(w,null);
            Check(lookups>0 && lookups<200 && fields==1 && grid.Columns.Any(c=>Equals(c.Header,"Size")) &&
                grid.Columns.Any(c=>Equals(c.Header,"Revision")),"Optional sheet metadata on demand");
            Check(reads==0 && formats==1 && data.Rows[0].FileName=="Custom plan" &&
                saved.Selection.SequenceEqual(new[]{"s0"}) && data.Rows[1].Override==null,"Ignore linked IDs and overrides in older profiles");
            var views=Descendants<RadioButton>(w).Single(r=>Equals(r.Content,"Views"));
            var sheets=Descendants<RadioButton>(w).Single(r=>Equals(r.Content,"Sheets"));
            views.IsChecked=true; Layout(w);
            Check(reads==1 && grid.Items.Count==1 && !((TDItem)grid.Items[0]).Included &&
                Descendants<ComboBox>(w).Any(c=>c.Items.Contains("FloorPlan")),"Load host views and type filters on demand");
            sheets.IsChecked=true; Layout(w);
            views.IsChecked=true; sheets.IsChecked=true; Layout(w);
            Check(grid.Items.Count==2500 && reads==1 && data.Rows[0].Included && data.Rows[0].FileName=="Custom plan","Cache rows and retain edits");
            Check(sets==0 && data.Rows[0].Get("Set")=="Issue" && data.Rows[0].Sets.Count==1 && sets==1,"Resolve sets once on demand");
            p.Selection=new[]{"Link A|s0"};
            typeof(TDSheetWindow).GetMethod("Apply",flags).Invoke(w,new object[]{p});
            Check(!data.Rows.Any(r=>r.Included),"Linked-only profiles must never select host sheets");
        }
        finally { w.Close(); }

        var schedule=new TDData();
        schedule.Rows.Add(new TDItem{Id="local",Sheet=true,Fields={{"Project","Studio"},{"Name","Sheet"},{"Number","001"}}});
        int tries=0;
        schedule.ReadViews=delegate {
            if (++tries==1) throw new IOException("Temporary failure");
            schedule.Rows.Add(new TDItem{Id="view",Fields={{"Project","Studio"},{"Type","FloorPlan"}}});
        };
        schedule.EnsureSelection(new[]{"local","Link|view","Unavailable|s"});
        Check(tries==0,"A sheet-only schedule must not read views or links");
        try { schedule.EnsureSelection(new[]{"view"}); } catch (IOException) { }
        schedule.EnsureSelection(new[]{"view","Link|local"});
        schedule.EnsureViews();
        Check(tries==2 && schedule.Rows.Count==2,"Retry and cache host views requested by schedules");
        schedule.ReadFormats=delegate { formats++; schedule.Papers.Add("Default"); schedule.Quality.Add("300"); };
        w=new TDSheetWindow(schedule){WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
        try
        {
            w.Show(); Layout(w);
            schedule.Rows[0].Included=true;
            var tabs=Descendants<TabControl>(w).First();
            tabs.SelectedIndex=2; Layout(w);
            Check(formats==2 && tabs.SelectedIndex==2 && Descendants<DataGrid>(w).First().Items.Count==1,"Jump directly to Create");
            tabs.SelectedIndex=1; Layout(w);
            tabs.SelectedIndex=2; Layout(w);
            Check(formats==2,"Read export options once per session");
        }
        finally { w.Close(); }
        Console.WriteLine("PASS TDSheet active project only, 2500 sheets, deferred details, cached views, profile and schedule.");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var source=new TDData { Pdf24Installed=true, Pdf24Printer=true, CanExportIfcLinks=true };
            var office=new TDIfcConfig();
            office.Values["IFCFileType"]="IfcZIP";
            office.Values["IFCVersion"]="IFC4";
            source.IfcSetups.Add("Office IFC",office);
            Check(TDPlan.SheetSize(594,841)=="A1" && TDPlan.SheetSize(420,297)=="A3" && TDPlan.SheetSize(620,300)=="620 x 300 mm","Paper sizes");
            var monday=new DateTime(2026,12,21,18,30,0);
            Check(TDPlan.NextRun(monday,monday.AddMinutes(12),10080,new[]{"Monday","Friday"})==monday.AddDays(4),"Weekly schedule");
            Check(TDPlan.NextRun(monday,monday.AddDays(1).AddMinutes(4),1440,new string[0])==monday.AddDays(2),"No schedule drift");
            source.PdfSetups.Add("Office",new TDProfile { Paper="ISO_A1", Raster=true, PdfCombine="One file" });
            source.Papers.AddRange(new[]{"Default","ISO_A1"});
            source.Quality.Add("300");
            for(int i=1;i<=256;i++)
            {
                var row=new TDItem { Id="sheet"+i, Sheet=true, Included=i<=4 };
                row.Fields["Project"]="Studio";
                row.Fields["Number"]="A-"+(100+i);
                row.Fields["Name"]=new[]{"Ground floor plan","First floor plan","Roof plan","North elevation","South elevation","Building section","Stair details","Wall details"}[(i-1)%8];
                row.Fields["Revision"]=i%3==0?"B":"A";
                row.Fields["Size"]=TDPlan.SheetSize(841,594);
                source.Rows.Add(row);
            }
            string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            CheckHostOnly(dir);
            ResolveEventHandler resolveRevit=(sender,e)=>new System.Reflection.AssemblyName(e.Name).Name=="RevitAPI"
                ? System.Reflection.Assembly.LoadFrom(Path.Combine(args[0],"RevitAPI.dll")) : null;
            AppDomain.CurrentDomain.AssemblyResolve+=resolveRevit;
            try { CheckTags(dir,args.Length>1 ? Path.GetDirectoryName(args[1]) : null); }
            finally { AppDomain.CurrentDomain.AssemblyResolve-=resolveRevit; }
            var p=new TDProfile { Folder=dir, Pattern="test", Split=false, Formats=new[]{"PDF","DWG"} };
            string config=Path.Combine(dir,"settings.json");
            p.Save(config);
            p=TDProfile.Read(config);
            File.WriteAllText(Path.Combine(dir,"test.pdf"),"existing");
            var jobs=TDPlan.Create(source.Rows,p);
            Check(jobs.Count==8 && jobs[0].Target=="test (2).pdf","Collision");
            var report=Path.Combine(dir,"report.csv");
            TDReport.Write(jobs,report,false,new[]{"Revision"});
            Check(File.ReadAllLines(report)[0].EndsWith(",\"Revision\""),"Report parameters");
            var prof=new TDProfile { Folder=dir, Formats=new[]{"PDF","DWF","IFC"}, IfcOptions=office,
                PaperRules=new[]{"PDF|sheet1","ISO_A1","Portrait","DWF|sheet2","ISO_A3","Landscape"} };
            prof.Save(config);
            prof=TDProfile.Read(config);
            var files=TDPlan.Create(source.Rows,prof);
            Check(files.Where(j=>j.Format=="IFC").All(j=>j.Target.EndsWith(".ifczip") && j.Status.StartsWith("Requires")),"IFC ZIP and exclusion");
            Check(prof.ForJob(files.First()).Paper=="ISO_A1" && files.First().Orientation=="Portrait" && prof.Paper=="Default","Local paper rule");
            Check(files.Where(j=>j.Format=="DWF").Skip(1).First().Size=="A3" && files[1].Paper=="Default","Independent DWF rules");
            p.PdfCombine="One file"; p.PdfOrder="Number"; p.PdfDescending=true;
            var aggregate=TDPlan.Create(source.Rows,p);
            Check(aggregate.Count==5 && aggregate[0].Count==4 && aggregate[0].Items.First().Number=="A-104","Independent combined PDF with ordered pages");
            p.PdfCombine="Set";
            source.Rows[0].Sets.Add("Issue A"); source.Rows[0].Sets.Add("Issue B");
            var sets=TDPlan.Create(source.Rows,p).Where(j=>j.Format=="PDF").ToList();
            Check(sets.Count==3 && sets.Sum(j=>j.Count)==5 && sets.Any(j=>j.Target.Contains("Ungrouped")),"Overlapping view sets");
            p.PdfCombine=null;
            p.Skip=true; p.Combine="Revision";
            Check(TDPlan.Create(source.Rows,p).Count==6,"Grouping");
            Check(TDPlan.Clean("../A:9")==".._A_9" && TDPlan.Clean("CON")=="_CON","Invalid names");
            foreach(var r in source.Rows) r.Included=true;
            p.Combine="";
            Check(TDPlan.Create(source.Rows,p).Count==512,"Unlimited jobs");
            foreach(var r in source.Rows.Skip(4)) r.Included=false;
            foreach (string viewKind in new[]{"ThreeD","FloorPlan"})
            {
                var view=new TDItem { Id=viewKind };
                view.Fields["Type"]=viewKind;
                view.Fields["Name"]=viewKind+" QA view";
                source.Rows.Add(view);
            }
            source.SaveSet=delegate { };
            source.Due=()=>"";
            source.Schedule=delegate { };
            var w=new TDSheetWindow(source) { WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000 };
            int exports=0;
            source.Run=(j,o)=>exports++;
            try
            {
                w.Show(); Layout(w);
                var grid=Descendants<DataGrid>(w).First();
                Check(TDExportLabels.Ribbon=="TD\nExporter","Two-line TD Exporter button");
                Check(w.Title=="bimTD - TD Exporter","Exporter window title");
                Check(Descendants<TextBlock>(w).Any(t=>t.IsVisible && t.Text=="TD Exporter"),"Exporter heading");
                foreach(var term in new[] { "TD Exporter", "TDExporter", "TDSheet", "TD Sheet" })
                    Check(HelpCatalog.Find(term).First().Name=="TD Exporter","Quick Search: "+term);
                Check(grid.Items.Count==256,"Row count");
                if (args.Length>1) Capture(w,args[1]);
                Click(w,"Custom file name");
                var pattern=Named<TextBox>(w,"File name");
                var original=pattern.Text;
                Named<TextBox>(w,"Prefix").Text="A_";
                Named<TextBox>(w,"Suffix").Text="_B";
                Check(source.Rows[0].FileName=="A_A-101 - Ground floor plan_B","Name decorations");
                Named<TextBox>(w,"Prefix").Clear(); Named<TextBox>(w,"Suffix").Clear();
                pattern.Text="TEST-{Name}";
                Click(w,"Save set");
                Check(!pattern.IsVisible && Named<TextBox>(w,"New view/sheet set").IsVisible,"Single open disclosure");
                Click(w,"Custom file name");
                Check(pattern.IsVisible && pattern.Text=="TEST-{Name}","Retain edits");
                pattern.Text=original;
                Click(w,"Custom file name");
                var search=Named<TextBox>(w,"Search sheets and views");
                search.Text="missing"; Layout(w);
                Check(grid.Items.Count==0 && !Named<CheckBox>(w,"Select all visible").IsEnabled,"No matches");
                ResizeHeader(w,grid,grid.Columns[1]);
                search.Text="A-101"; Layout(w);
                Check(grid.Items.Count==1,"One matching sheet");
                ResizeHeader(w,grid,grid.Columns[1]);
                Toggle(w,"Select all visible");
                Check(!source.Rows[0].Included && source.Rows[1].Included,"Visible only");
                Toggle(w,"Select all visible");
                Click(w,"Clear search");
                Check(grid.Items.Count==256 && source.Rows[0].Included,"Clear search");
                ResizeHeader(w,grid,grid.Columns[2]);
                var checks=Descendants<SheetSelectionUi.RowCheckBox>(grid).Take(3).ToArray();
                grid.SelectedItems.Add(source.Rows[0]); grid.SelectedItems.Add(source.Rows[1]);
                typeof(SheetSelectionUi.RowCheckBox).GetMethod("OnToggle",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(checks[0],null);
                Check(!source.Rows[0].Included && !source.Rows[1].Included,"Batch toggle");
                Descendants<RadioButton>(w).Single(r=>Equals(r.Content,"Views")).IsChecked=true;
                Layout(w);
                var viewType=Descendants<ComboBox>(w).Single(c=>c.Items.Contains("All view types"));
                viewType.SelectedItem="ThreeD";
                Layout(w);
                Check(grid.Items.Count==1 && ((TDItem)grid.Items[0]).Kind=="ThreeD","Filter by type");
                var header=Descendants<DataGridColumnHeader>(grid).First(h=>h.Column==grid.Columns[1]);
                header.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,
                    System.Windows.Input.MouseButton.Right){RoutedEvent=UIElement.PreviewMouseRightButtonUpEvent});
                Layout(w);
                Descendants<RadioButton>(w).Single(r=>Equals(r.Content,"Sheets")).IsChecked=true;
                var tabs=Descendants<TabControl>(w).First();
                tabs.SelectedIndex=1; Layout(w);
                if (args.Length>1) Capture(w,Path.Combine(Path.GetDirectoryName(args[1]),"tdsheet-format.png"));
                Toggle(w,"Export IFC");
                var ifcVersion=Named<ComboBox>(w,"IFC version");
                var ifcTemplate=Named<ComboBox>(w,"Current setup");
                ifcTemplate.SelectedItem="Office IFC";
                Layout(w);
                Check(Equals(ifcVersion.SelectedItem,"IFC4") && Named<ComboBox>(w,"File type").SelectedItem.ToString()=="IfcZIP","IFC setup");
                ifcTemplate.SelectedIndex=0;
                Layout(w);
                if (args.Length>1) Capture(w,Path.Combine(Path.GetDirectoryName(args[1]),"tdsheet-ifc.png"));
                Toggle(w,"Export IFC");
                Click(w,"XML settings");
                Named<ComboBox>(w,"Output").SelectedItem="Fragment"; Layout(w);
                Check(!Named<TextBox>(w,"Root name").IsEnabled,"Fragment suppresses XML root");
                Named<ComboBox>(w,"Output").SelectedItem="Document";
                Click(w,"PDF settings");
                var printer=Named<ComboBox>(w,"Printer");
                Check(printer.SelectedItem.ToString()=="PDF24","Available PDF24");
                var paper=Named<ComboBox>(w,"Paper size");
                printer.SelectedItem="Revit Native"; Layout(w);
                var preset=Named<ComboBox>(w,"Export setup");
                preset.SelectedIndex=1; Layout(w);
                Check(!paper.IsEnabled && paper.SelectedItem.ToString()=="ISO_A1","Locked native setup");
                preset.SelectedIndex=0; Layout(w);
                Check(paper.IsEnabled,"Manual setup");
                var radios=Descendants<RadioButton>(w).Where(r=>r.IsVisible).ToArray();
                radios.Single(r=>Equals(r.Content,"Offset from corner")).IsChecked=true;
                Descendants<ComboBox>(w).Single(c=>c.Items.Contains("Custom (mm)")).SelectedIndex=1;
                Named<TextBox>(w,"X").Text="3,5";
                Named<TextBox>(w,"Y").Text="11.25";
                radios.Single(r=>Equals(r.Content,"Combine into multiple files")).IsChecked=true;
                Named<ComboBox>(w,"Group by").SelectedItem="Revision";
                var options=(TDProfile)typeof(TDSheetWindow).GetMethod("Settings",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(w,null);
                Check(options.PdfOffset && options.PdfX==3.5 && options.PdfY==11.25 && options.PdfCombine=="Revision","Read placement and grouping");
                radios.Single(r=>Equals(r.Content,"Center")).IsChecked=true;
                radios.Single(r=>Equals(r.Content,"Create separate files")).IsChecked=true;
                radios.Single(r=>Equals(r.Content,"Vector processing")).IsChecked=true;
                printer.SelectedItem="PDF24"; Layout(w);
                paper.SelectedIndex=1; Layout(w);
                Check(Named<ComboBox>(w,"Orientation").IsVisible,"Fixed paper fields");
                Click(w,"DWG settings");
                Check(!paper.IsVisible && Named<CheckBox>(w,"Export DWG").IsChecked==false,"Browsing only");
                Toggle(w,"Export DWG");
                Toggle(w,"Export Images");
                Check(Named<CheckBox>(w,"Export PDF").IsChecked==true &&
                    Descendants<CheckBox>(w).Any(c=>Equals(c.Content,"PNG") && c.IsVisible && c.IsChecked==true),"Image default");
                Toggle(w,"Export Images");
                Check(paper.IsVisible && paper.SelectedIndex==1,"Retain format settings");
                w.Width=760; w.Height=480; Layout(w);
                var xmlButton=Named<Button>(w,"XML settings");
                Check(Math.Abs(xmlButton.TranslatePoint(new Point(),w).Y-Named<Button>(w,"PDF settings").TranslatePoint(new Point(),w).Y)<2,
                    "Keep formats in one row");
                Check(paper.IsVisible && Named<ComboBox>(w,"Orientation").ActualWidth>0,"Small window");
                foreach (var format in new[]{"DWG","DXF","DGN","DWF","DWFx","NWC","IFC","Images","HTML","XML","PDF"})
                {
                    Click(w,format+" settings");
                    var group=Descendants<GroupBox>(w).First(box=>box.IsVisible);
                    Check(group.TranslatePoint(new Point(),w).Y<w.ActualHeight-100,format+" settings off screen");
                }
                w.Width=1160; w.Height=840; Layout(w);
                tabs.SelectedIndex=2; Layout(w);
                var filter=Descendants<ComboBox>(w).Single(c=>c.Items.Contains("All formats"));
                filter.SelectedItem="DWG"; Layout(w);
                Check(Descendants<DataGrid>(w).First().Items.Count==2,"Filter format");
                tabs.SelectedIndex=1; Layout(w);
                Toggle(w,"Export DWG");
                Toggle(w,"Export PDF");
                Check(!paper.IsVisible,"No format, no settings");
                Toggle(w,"Export PDF");
                paper.SelectedIndex=0;
                var assistant=Descendants<CheckBox>(w).Single(c=>Equals(c.Content,"Open PDF24 Assistant"));
                assistant.IsChecked=true;
                tabs.SelectedIndex=2; Layout(w);
                Check(Descendants<Button>(w).Any(b=>Equals(b.Content,"Print")),"Direct print action");
                tabs.SelectedIndex=1; Layout(w); assistant.IsChecked=false;
                tabs.SelectedIndex=2; Layout(w);
                Check(!filter.IsVisible && filter.SelectedIndex==0,"Removed format filter");
                if (args.Length>1)
                {
                    var outputPath=Descendants<TextBox>(w).Single(t=>t.Text==Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                    string originalPath=outputPath.Text;
                    outputPath.Text=@"D:\Project\Exports";
                    Layout(w);
                    Capture(w,Path.Combine(Path.GetDirectoryName(args[1]),"tdsheet-create.png"));
                    outputPath.Text=originalPath;
                }
                grid=Descendants<DataGrid>(w).First();
                Check(grid.Items.Count==2,"Create preview");
                grid.SelectAll(); Layout(w);
                var paperTools=Descendants<Expander>(w).Single(x=>Equals(x.Header,"Set paper size and orientation"));
                paperTools.IsExpanded=true; Layout(w);
                Named<ComboBox>(w,"Set paper size").SelectedItem="ISO_A1";
                Named<ComboBox>(w,"Set orientation").SelectedItem="Portrait";
                Descendants<Button>(w).Single(b=>Equals(b.Content,"Apply to selection")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(w);
                Check(grid.Items.Cast<TDJob>().All(j=>j.Size=="A1" && j.Orientation=="Portrait"),"Queue selection paper overrides");
                Descendants<Button>(w).Single(b=>Equals(b.Content,"Reset selection")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(w);
                Check(grid.Items.Cast<TDJob>().All(j=>j.Paper=="Default"),"Remove paper overrides");
                paperTools.IsExpanded=false;
                ResizeHeader(w,grid,grid.Columns[1]);
                var find=Named<TextBox>(w,"Filter the preview by file, project, sheet or view");
                find.Text="A-103"; Layout(w);
                Check(grid.Items.Count==1,"Queue search");
                Check(Named<ComboBox>(w,"PDF paper size").SelectedIndex==0,"Shared paper choice");
                Click(w,"Folder options");

                Descendants<CheckBox>(w).Single(b=>Equals(b.Content,"Open folder after export")).IsChecked=false;
                Descendants<Button>(w).Single(b=>Equals(b.Content,"Create")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(exports==2 && find.Text=="","Search must not discard exports");
                var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                var saved=(TDProfile)typeof(TDSheetWindow).GetMethod("Settings",flags).Invoke(w,null);
                saved.Formats=new[]{"DWG","JPG"};
                saved.Columns=new[]{"Project"};
                typeof(TDSheetWindow).GetMethod("Apply",flags).Invoke(w,new object[]{saved});
                Layout(w);
                Check(grid.Items.Count==4 && filter.IsVisible,"Restore profile in Create");
                tabs.SelectedIndex=1; Layout(w);
                Check(!paper.IsVisible && Named<ComboBox>(w,"DWG / DXF setup").IsVisible,"Show the first selected format");
                Click(w,"Images settings");
                Check(Named<ComboBox>(w,"JPEG").IsVisible,"Show JPEG options");
                tabs.SelectedIndex=0; Layout(w);
                Check(Descendants<DataGrid>(w).First().Columns.Any(c=>Equals(c.Header,"Project")),"Restore optional columns");
            }
            finally { w.Close(); }
            var clean=new TDData();
            clean.Papers.Add("Default"); clean.Quality.Add("300");
            var nativeWindow=new TDSheetWindow(clean){WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
            try
            {
                nativeWindow.Show(); Layout(nativeWindow);
                Descendants<TabControl>(nativeWindow).Single().SelectedIndex=1; Layout(nativeWindow);
                var choice=Named<ComboBox>(nativeWindow,"Printer");
                Check(choice.Items.Count==1 && choice.Text=="Revit Native","Native fallback");
            }
            finally { nativeWindow.Close(); }
            Console.WriteLine("PASS TDSheet IFC, reports, paper overrides, weekday recurrence, PDF setups, PDF24, native fallback, grouping, duplicates, profile, 512 outputs, header resizing, toggle, disclosures, filters, responsive settings and Create.");
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}

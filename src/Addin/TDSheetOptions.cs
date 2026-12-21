using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BimTd.Revit
{
    internal sealed partial class TDSheetWindow
    {
        readonly Dictionary<string,CheckBox> formats = new Dictionary<string,CheckBox>();
        readonly Dictionary<string,Control> options = new Dictionary<string,Control>();
        readonly TextBox folder=Input(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),470);
        readonly TextBox bundle=Input("{Project} - {Date}",224);
        readonly CheckBox split=Check("Folder per format",true),skip=Check("Skip existing files"),open=Check("Open folder after export",true);
        ComboBox combine,sub;
        readonly ProgressBar progress=new ProgressBar { Height=6, Visibility=Visibility.Collapsed };
        ComboBox Choice(string name,IEnumerable<string> values,string value,double width=148)
        {
            var c=Combo(values.Distinct(),width);
            if (c.Items.Contains(value)) c.SelectedItem=value;
            options[name]=c;
            return c;
        }
        CheckBox Flag(string name,string label,bool value=false)
        {
            var c=Check(label,value);
            options[name]=c;
            return c;
        }
        static void Block(Panel parent,string title,params FrameworkElement[] lines)
        {
            var heading=Label(title);
            heading.FontWeight=FontWeights.SemiBold; heading.Foreground=Orange;
            heading.Margin=new Thickness(0,0,0,10);
            var stack=new StackPanel();
            stack.Children.Add(heading);
            foreach (var c in lines) stack.Children.Add(c);
            parent.Children.Add(new Border { Child=stack, Padding=new Thickness(12,11,10,6), BorderBrush=System.Windows.Media.Brushes.Gainsboro,
                BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(4), Margin=new Thickness(0,0,0,9) });
        }
        FrameworkElement FormatPage()
        {
            var panel=new DockPanel();
            var choices=Line();
            foreach (string format in TDPlan.Formats)
            {
                var c=Check(format,format=="PDF");
                c.FontWeight=FontWeights.SemiBold;
                formats.Add(format,c);
                Add(choices,c);
            }
            choices.Margin=new Thickness(2,6,0,9);
            DockIn(panel,choices,Dock.Top);
            var body=new StackPanel();
            var standard=Choice("Paper",data.Papers,"Default");
            var fixedSize=Line(Label("Orientation"),Choice("Orientation",new[]{"Auto","Portrait","Landscape"},"Auto"),
                Label("Zoom (%)"),Choice("Scale",new[]{"Fit","25","50","75","100","125","150","200"},"100",98));
            fixedSize.IsEnabled=false;
            standard.SelectionChanged += delegate { fixedSize.IsEnabled=(string)standard.SelectedItem!="Default"; };
            Block(body,"PDF   /   Native Revit export",
                Line(Label("Paper"),standard,Label("Color"),Choice("Color",new[]{"Color","BlackLine","GrayScale"},"Color"),
                    Label("DPI"),Choice("Quality",data.Quality,"300",95),Flag("Raster","Raster processing"),
                    Label("Raster quality"),Choice("RasterQuality",new[]{"Low","Medium","High","Presentation"},"High",115)),
                Line(Label("Default paper follows the view or title block. Choose a fixed size to control orientation and zoom.")),fixedSize,
                Line(Flag("HideCrop","Hide crop boundaries",true),Flag("HidePlanes","Hide reference planes",true),
                    Flag("HideScope","Hide scope boxes",true),Flag("HideTags","Hide unreferenced tags")),
                Line(Flag("Thin","Replace halftone with thin lines"),Flag("Blue","View links in blue")));
            Block(body,"CAD   /   Project export setups",
                Line(Label("DWG / DXF"),Choice("Dwg",new[]{"Default"}.Concat(data.Dwg),"Default",215),
                    Label("DGN"),Choice("Dgn",new[]{"Default"}.Concat(data.Dgn),"Default",215),Flag("Xrefs","DWG external references")));
            Block(body,"DWF, DWFx, NWC and IFC",
                Line(Flag("Properties","Include object properties",true),Flag("Links","NWC linked models"),Flag("Shared","NWC shared coordinates",true),
                    Label("IFC version"),Choice("Ifc",new[]{"Default","IFC2x3","IFC2x3CV2","IFC4","IFC4RV"},"Default")),
                Line(Flag("Textures","DWF textures"),Flag("Areas","DWF room geometry"),Flag("Quantities","IFC base quantities"),
                    Flag("SplitWalls","Split walls and columns by level"),Label("IFC boundaries"),Choice("Boundary",new[]{"0","1","2"},"0",60)),
                Line(Label("NWC and IFC require 3D views. NWC uses the installed Navisworks exporter. DWF follows Hide crop boundaries.")));
            Block(body,"Images, HTML and XML",Line(Label("Fit (px)"),Choice("Pixels",new[]{"640","1024","1600","1920","2400","3200","4096","6400","8192"},"2400",105),
                Choice("ImageAxis",new[]{"Horizontal","Vertical"},"Horizontal",114),Label("DPI"),Choice("ImageDpi",new[]{"72","150","300","600"},"150",75),
                Label("JPEG"),Choice("Jpeg",new[]{"Lossless","Medium","Smallest"},"Lossless",109),Flag("ProjectXml","Project information in XML")),
                Line(Label("HTML embeds PNG previews. Use Create to group them into a single gallery.")));
            panel.Children.Add(new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            return panel;
        }

        FrameworkElement CreatePage()
        {
            var panel=new DockPanel();
            var keys=data.Keys.OrderBy(k=>k).ToArray();
            combine=Combo(new[]{"Separate files","One file"}.Concat(keys),185);
            sub=Combo(new[]{"None"}.Concat(keys),155);
            bundle.IsEnabled=false;
            DockIn(panel,Line(Label("Output folder"),folder,ActionButton("Browse...",delegate
            {
                using (var dialog=new System.Windows.Forms.FolderBrowserDialog { SelectedPath=folder.Text })
                    if (dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK) folder.Text=dialog.SelectedPath;
            }),Label("Subfolder by"),sub),Dock.Top);
            DockIn(panel,Line(Label("Combine PDF / DWF / HTML by"),combine,Label("Combined file name"),bundle,split,skip,open),Dock.Top);
            DockIn(panel,Line(Label("Existing files are preserved. A number is added to duplicate names unless Skip is checked."),ActionButton("Refresh",Preview),
                ActionButton("Save report...",SaveReport)),Dock.Top);
            if (data.Schedule!=null)
            {
                var when=Input(DateTime.Now.AddMinutes(10).ToString("HH:mm"),66);
                var repeat=Combo(new[]{"Once","Every hour","Daily","Weekly"},112);
                var due=Label(data.Due());
                var scheduling=Line(Label("Start (HH:mm)"),when,repeat,ActionButton("Schedule",delegate
                {
                    Preview();
                    if (jobs==null || !jobs.Any(j=>j.Status=="Ready")) throw new ArgumentException("Select valid outputs first.");
                    DateTime first;
                    if (!DateTime.TryParseExact(when.Text,"HH:mm",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out first))
                        throw new ArgumentException("Enter a 24-hour time such as 18:30.");
                    if (first<=DateTime.Now) first=first.AddDays(1);
                    var settings=Settings();
                    if (!Directory.Exists(settings.Folder) || !Path.IsPathRooted(settings.Folder)) throw new ArgumentException("Choose an existing output folder.");
                    settings.Selection=jobs.SelectMany(j=>j.Items).Select(r=>r.Id).Distinct().ToArray();
                    if (MessageBox.Show(this,"Schedule export for "+first.ToString("g")+"? This replaces any schedule for this document. Keep Revit open with this project active and close the export dialog.",Caption,MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                    data.Schedule(settings,first,new[]{0,60,1440,10080}[repeat.SelectedIndex]);
                    due.Text=data.Due();
                }),ActionButton("Stop schedule",delegate { data.Schedule(null,DateTime.MinValue,0); due.Text=""; }),due);
                var scheduleBox=new Expander { Header="Schedule   /   Active project in this session only",Content=scheduling,Margin=new Thickness(0,7,0,0) };
                DockIn(panel,scheduleBox,Dock.Bottom);
            }
            DockIn(panel,progress,Dock.Bottom);
            output.Columns.Add(Column("Format","Format",92));
            output.Columns.Add(Column("Source","Source",185));
            output.Columns.Add(Column("Pages","Count",75));
            output.Columns.Add(Column("Output file","Target",382));
            output.Columns.Add(Column("Status","Status",250));
            RevitTableLayout.Apply(output,320,true,false,allowLastColumnShrink:true);
            RevitTableLayout.EnableClickAwaySelection(this,output);
            panel.Children.Add(output);
            combine.SelectionChanged+=delegate { bundle.IsEnabled=combine.SelectedIndex>0; Preview(); };
            sub.SelectionChanged+=delegate { Preview(); };
            bundle.TextChanged+=delegate { Preview(); };
            folder.LostKeyboardFocus+=delegate { Preview(); };
            skip.Click+=delegate { Preview(); };
            split.Click+=delegate { Preview(); };
            return panel;
        }

        TDProfile Settings()
        {
            var profile=new TDProfile {
                Folder=folder.Text.Trim(), Bundle=bundle.Text, Subfolder=sub.SelectedIndex>0?(string)sub.SelectedItem:"",
                Pattern=pattern.Text, Combine=combine.SelectedIndex>0?(string)combine.SelectedItem:"",
                Split=split.IsChecked==true, Skip=skip.IsChecked==true, Open=open.IsChecked==true,
                Formats=formats.Where(f=>f.Value.IsChecked==true).Select(f=>f.Key).ToArray(),
                Columns=extra.ToArray(), Selection=data.Rows.Where(r=>r.Included).Select(r=>r.Id).ToArray(),
                Overrides=data.Rows.Where(r=>!String.IsNullOrWhiteSpace(r.Override)).SelectMany(r=>new[]{r.Id,r.Override}).ToArray()
            };
            foreach (var pair in options)
            {
                var combo=pair.Value as ComboBox;
                typeof(TDProfile).GetField(pair.Key).SetValue(profile,combo!=null?(object)combo.SelectedItem:((CheckBox)pair.Value).IsChecked==true);
            }
            return profile;
        }

        void Apply(TDProfile p)
        {
            loading=true;
            try
            {
                folder.Text=p.Folder; bundle.Text=p.Bundle; pattern.Text=p.Pattern;
                split.IsChecked=p.Split; skip.IsChecked=p.Skip; open.IsChecked=p.Open;
                combine.SelectedIndex=sub.SelectedIndex=0;
                if (combine.Items.Contains(p.Combine)) combine.SelectedItem=p.Combine;
                if (sub.Items.Contains(p.Subfolder)) sub.SelectedItem=p.Subfolder;
                foreach (var pair in formats) pair.Value.IsChecked=p.Formats.Contains(pair.Key);
                foreach (var pair in options)
                {
                    var value=typeof(TDProfile).GetField(pair.Key).GetValue(p);
                    var combo=pair.Value as ComboBox;
                    if (combo==null) ((CheckBox)pair.Value).IsChecked=(bool)value;
                    else combo.SelectedIndex=Math.Max(0,combo.Items.IndexOf(value));
                }
                extra.Clear(); extra.AddRange(p.Columns.Where(data.Keys.Contains).Distinct());
                var included=new HashSet<string>(p.Selection);
                var names=new Dictionary<string,string>();
                for (int i=0;i<p.Overrides.Length;i+=2) names[p.Overrides[i]]=p.Overrides[i+1];
                foreach (var row in data.Rows)
                {
                    row.Included=included.Contains(row.Id);
                    names.TryGetValue(row.Id,out row.Override);
                }
            }
            finally { loading=false; }
            Columns(); Rename(); Filter(); Preview();
            note.Text="Profile loaded. Review the selection before creating files.";
        }
        static string ProfileDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"TDSheet","Profiles"); }
        }
        string ProfileFile()
        {
            string name=TDPlan.Clean(profiles.Text);
            if (name.Length==0 || name!=profiles.Text.Trim()) throw new ArgumentException("Enter a valid profile name.");
            return Path.Combine(ProfileDirectory,name+".json");
        }
        void RefreshProfiles()
        {
            Directory.CreateDirectory(ProfileDirectory);
            profiles.ItemsSource=Directory.GetFiles(ProfileDirectory,"*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(s=>s).ToList();
        }
        void SaveProfile()
        {
            var path=ProfileFile();
            if (File.Exists(path) && MessageBox.Show(this,"Replace this profile?",Caption,MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
            Settings().Save(path); RefreshProfiles(); profiles.Text=Path.GetFileNameWithoutExtension(path); note.Text="Profile saved.";
        }
        void LoadProfile() { Apply(TDProfile.Read(ProfileFile())); }
        void DeleteProfile()
        {
            var path=ProfileFile();
            if (File.Exists(path) && MessageBox.Show(this,"Delete this profile?",Caption,MessageBoxButton.YesNo)==MessageBoxResult.Yes)
            { File.Delete(path); RefreshProfiles(); profiles.Text=""; note.Text="Profile deleted."; }
        }
        void ImportProfile()
        {
            var d=new OpenFileDialog { Filter="TDSheet profile|*.json" };
            if (d.ShowDialog(this)==true) { Apply(TDProfile.Read(d.FileName)); profiles.Text=Path.GetFileNameWithoutExtension(d.FileName); }
        }
        void ExportProfile()
        {
            var d=new SaveFileDialog { Filter="TDSheet profile|*.json",FileName="TDSheet.json" };
            if (d.ShowDialog(this)==true) Settings().Save(d.FileName);
        }
        void SaveReport()
        {
            if (jobs==null || jobs.Count==0) return;
            var d=new SaveFileDialog { Filter="CSV report|*.csv",FileName="TDSheet-report.csv" };
            if (d.ShowDialog(this)!=true) return;
            Func<string,string> quote=s=>"\""+("=+-@\t\r".Contains(s.TrimStart().FirstOrDefault())?"'":"")+s.Replace("\"","\"\"")+"\"";
            File.WriteAllLines(d.FileName,new[]{"Format,Source,Pages,Output,Status"}.Concat(jobs.Select(j=>String.Join(",",j.Format,quote(j.Source),j.Count,quote(j.Target),quote(j.Status)))),new System.Text.UTF8Encoding(true));
        }
        void Preview()
        {
            if (running || loading || pages.SelectedIndex!=2) return;
            try
            {
                var p=Settings();
                var shown=grid.Items.Cast<TDItem>().ToList();
                jobs=TDPlan.Create(shown.Concat(data.Rows.Except(shown)),p);
                output.ItemsSource=jobs;
                note.Text=jobs.Count==0 ? "Select sheets or views and at least one format." : jobs.Count(j=>j.Status=="Ready")+" of "+jobs.Count+" files ready.";
            }
            catch (Exception e) { jobs=null; output.ItemsSource=null; note.Text=e.Message; }
        }

        void Next()
        {
            if (running) { cancel=true; return; }
            grid.CommitEdit();
            if (!data.Rows.Any(i=>i.Included)) { note.Text="Select sheets or views first."; return; }
            if (pages.SelectedIndex==0) { pages.SelectedIndex++; return; }
            if (!formats.Any(pair=>pair.Value.IsChecked==true)) { note.Text="Select an export format."; return; }
            if (pages.SelectedIndex==1) { pages.SelectedIndex++; return; }
            Preview();
            if (jobs==null || !jobs.Any(j=>j.Status=="Ready")) return;
            var p=Settings();
            if (!Path.IsPathRooted(p.Folder) || !Directory.Exists(p.Folder)) { note.Text="Choose an existing output folder."; return; }
            running=true; cancel=false;
            top.IsEnabled=pages.IsEnabled=back.IsEnabled=false; next.Content="Cancel";
            progress.Visibility=Visibility.Visible; progress.Maximum=jobs.Count; progress.Value=0;
            try
            {
                foreach (var j in jobs)
                {
                    if (j.Status=="Ready")
                    {
                        note.Text="Exporting "+(progress.Value+1)+" of "+jobs.Count+"   "+j.Format;
                        // Yield only between exports. All Revit calls stay on the command thread.
                        Dispatcher.Invoke(new Action(delegate { }),DispatcherPriority.Background);
                        if (cancel) j.Report("Cancelled");
                        else try { data.Run(j,p); j.Report("Created"); }
                        catch (Exception ex) { j.Report("Failed - "+ex.Message); }
                    }
                    progress.Value++;
                    if (cancel) break;
                }
            }
            finally
            {
                if (cancel) foreach (var j in jobs.Where(j=>j.Status=="Ready")) j.Report("Cancelled");
                running=false; next.Content="Create";
                progress.Visibility=Visibility.Collapsed;
                top.IsEnabled=pages.IsEnabled=back.IsEnabled=true;
            }
            int created=jobs.Count(j=>j.Status=="Created");
            note.Text=created+" created, "+(jobs.Count-created)+" skipped or failed. See Status for details.";
            if (created>0 && p.Open) Process.Start(new ProcessStartInfo("explorer.exe","\""+Path.GetFullPath(p.Folder)+"\""){ UseShellExecute=false });
        }
    }
}
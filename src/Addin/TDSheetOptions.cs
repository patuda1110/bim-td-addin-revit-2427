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
        readonly TextBox queueSearch=Input("",174);
        readonly ComboBox queueFormat=Combo(new[]{"All formats"},128);
        readonly TextBlock queueCount=Label(""), queueEmpty=Label(""), pathSummary=Label("");
        Button combineButton, report;
        Border combineStrip;
        bool updatingQueue;
        void UpdateOutputList()
        {
            if (updatingQueue) return;
            string query=queueSearch.Text.Trim();
            var all=jobs??new List<TDJob>();
            string filter=queueFormat.SelectedIndex>0 ? (string)queueFormat.SelectedItem : null;
            var filtered=all.Where(j=>(filter==null || j.Format==filter) &&
                (query.Length==0 || j.Target.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                j.Source.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                j.Items.Any(i=>i.Number.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                    i.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0))).ToList();
            output.ItemsSource=filtered;
            queueCount.Text=filtered.Count==all.Count ? "Export queue   "+all.Count : "Showing "+filtered.Count+" of "+all.Count+"   /   Filters only affect the preview.";
            queueEmpty.Visibility=filtered.Count==0 ? Visibility.Visible : Visibility.Collapsed;
            queueEmpty.Text=all.Count>0 ? "No matching files." : "Choose sheets or views and an export format.";
        }
        void SetQueue()
        {
            string current=queueFormat.SelectedItem as string;
            report.IsEnabled=jobs!=null && jobs.Count!=0;
            updatingQueue=true;
            try
            {
                queueFormat.ItemsSource=new[]{"All formats"}.Concat((jobs??new List<TDJob>()).Select(j=>j.Format).Distinct()).ToList();
                queueFormat.SelectedIndex=Math.Max(0,queueFormat.Items.IndexOf(current));
                queueFormat.Visibility=queueFormat.Items.Count>2 ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { updatingQueue=false; }
            UpdateOutputList();
        }
        FrameworkElement CreatePage()
        {
            var panel=new DockPanel();
            var keys=data.Keys.OrderBy(k=>k).ToArray();
            combine=Combo(new[]{"Separate files","One file"}.Concat(keys),185);
            sub=Combo(new[]{"None"}.Concat(keys),155);
            var location=new DockPanel { Margin=new Thickness(0,0,0,8) };
            var browse=ActionButton("Browse...",delegate
            {
                using (var dialog=new System.Windows.Forms.FolderBrowserDialog { SelectedPath=folder.Text })
                    if (dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK) { folder.Text=dialog.SelectedPath; Preview(); }
            });
            browse.Margin=new Thickness(7,0,0,0);
            var folderLabel=Label("Output folder");
            folderLabel.Margin=new Thickness(0,0,10,0);
            folderLabel.FontWeight=FontWeights.SemiBold;
            DockIn(location,folderLabel,Dock.Left);
            DockIn(location,browse,Dock.Right);
            folder.Width=Double.NaN;
            location.Children.Add(folder);
            DockIn(panel,location,Dock.Top);
            DockIn(panel,PdfOutputBar(),Dock.Top);

            var bundleField=Field("Combined file name",bundle);
            bundleField.Visibility=Visibility.Collapsed;
            combineStrip=OptionsStrip(Line(Field("Combine by",combine),bundleField));
            var folderStrip=OptionsStrip(Line(Field("Subfolder by",sub),split,skip,open));
            skip.ToolTip="When unchecked, files with duplicate names receive a number. Existing files are preserved.";
            var folderButton=Disclosure("Folder options",folderStrip,combineStrip);
            combineButton=Disclosure("Combine",combineStrip,folderStrip);
            combineButton.ToolTip="Combine DWF, DWFx or HTML. PDF grouping is on the Format tab.";
            pathSummary.Foreground=Muted;
            var settingsRow=new DockPanel();
            report=ActionButton("Save report...",SaveReport);
            report.VerticalAlignment=VerticalAlignment.Top;
            DockIn(settingsRow,report,Dock.Right);
            settingsRow.Children.Add(Line(folderButton,combineButton,pathSummary));
            DockIn(panel,settingsRow,Dock.Top);
            DockIn(panel,folderStrip,Dock.Top);
            DockIn(panel,combineStrip,Dock.Top);

            var queueBar=new DockPanel { Margin=new Thickness(0,5,0,6) };
            DockIn(queueBar,SearchField(queueSearch,"Filter the preview by file, project, sheet or view"),Dock.Right);
            queueFormat.Margin=new Thickness(0,0,7,0);
            DockIn(queueBar,queueFormat,Dock.Right);
            var refresh=IconButton("Refresh preview","M14,7 A6,6 0 1 1 11,2 L14,4 M14,0 V4 H10",Preview);
            refresh.Margin=new Thickness(0,0,7,0);
            DockIn(queueBar,refresh,Dock.Right);
            queueCount.FontWeight=FontWeights.SemiBold;
            queueBar.Children.Add(queueCount);
            DockIn(panel,queueBar,Dock.Top);
            queueSearch.TextChanged+=delegate { UpdateOutputList(); };
            queueFormat.SelectionChanged+=delegate { UpdateOutputList(); };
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
                    if (settings.Formats.Contains("PDF") && TDSheetPdf.Interactive(settings)) throw new ArgumentException("Turn off PDF24 Assistant before scheduling unattended exports.");
                    if (MessageBox.Show(this,"Schedule export for "+first.ToString("g")+"? This replaces any schedule for this document. Keep Revit open with this project active and close the export dialog.",Caption,MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                    data.Schedule(settings,first,new[]{0,60,1440,10080}[repeat.SelectedIndex]);
                    due.Text=data.Due();
                }),ActionButton("Stop schedule",delegate { data.Schedule(null,DateTime.MinValue,0); due.Text=""; }),due);
                var scheduleBox=Details("Scheduling assistant",scheduling);
                scheduleBox.Margin=new Thickness(0,8,0,0);
                scheduleBox.ToolTip="Schedules run only while this project is active in the current Revit session.";
                Action scheduleStatus=delegate { scheduleBox.Header="Scheduling assistant"+(due.Text==""?"":"    /    "+due.Text); };
                scheduleStatus();
                scheduleBox.Collapsed+=delegate { scheduleStatus(); };
                DockIn(panel,scheduleBox,Dock.Bottom);
            }
            DockIn(panel,progress,Dock.Bottom);
            output.Columns.Add(Column("Format","Format",92));
            if (data.Projects.Count>1) output.Columns.Add(Column("Source","Source",156));
            output.Columns.Add(Column("Sheet / View","Description",224));
            output.Columns.Add(Column("Pages","Count",75));
            output.Columns.Add(Column("Output file","Target",322));
            output.Columns.Add(Column("Status","Status",250));
            RevitTableLayout.Apply(output,320,true,false,allowLastColumnShrink:true);
            RevitTableLayout.EnableClickAwaySelection(this,output);
            var table=new Grid();
            table.Children.Add(output);
            queueEmpty.HorizontalAlignment=HorizontalAlignment.Center;
            queueEmpty.IsHitTestVisible=false;
            queueEmpty.Foreground=Muted;
            table.Children.Add(queueEmpty);
            panel.Children.Add(table);
            combine.SelectionChanged+=delegate { bundleField.Visibility=combine.SelectedIndex>0 ? Visibility.Visible : Visibility.Collapsed; Preview(); };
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
            ReadPdf(profile);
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
                LoadPdf(p);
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
            var firstFormat=TDPlan.Formats.FirstOrDefault(f=>formats[f].IsChecked==true);
            FocusFormat(firstFormat==null?null:FormatGroup(firstFormat));
            Columns(); Rename(); Filter(); UpdatePdf(); Preview();
            note.Text=p.PdfPrinter==TDSheetPdf.Pdf24 && !Equals(printer.SelectedItem,p.PdfPrinter) ?
                "PDF24 is unavailable. Revit Native is selected. Review PDF settings." : "Profile loaded. Review the selection before creating files.";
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
                pdfOutput.Visibility=formats["PDF"].IsChecked==true ? Visibility.Visible : Visibility.Collapsed;
                var p=Settings();
                bool print=p.Formats.Contains("PDF") && TDSheetPdf.Interactive(p);
                next.Content=print && p.Formats.Length==1 ? "Print" : "Create";
                bool combinable=p.Formats.Any(f=>f=="DWF" || f=="DWFx" || f=="HTML");
                combineButton.Visibility=combinable ? Visibility.Visible : Visibility.Collapsed;
                if (!combinable) combineStrip.Visibility=Visibility.Collapsed;
                var summary=new List<string> { p.Split ? "Folder per format" : "Same folder" };
                if (p.Subfolder!="") summary.Add("By "+p.Subfolder);
                if (combinable) summary.Add(p.Combine=="" ? "Separate files" : p.Combine=="One file" ? "One file" : "Group by "+p.Combine);
                if (p.Formats.Contains("PDF")) summary.Add((print ? "Save in PDF24 Assistant" : p.PdfPrinter)+" / "+(p.PdfCombine=="" ? "Separate PDFs" : p.PdfCombine=="One file" ? "One PDF" : "PDF by "+p.PdfCombine));
                if (p.Skip) summary.Add("Skip existing");
                pathSummary.Text=String.Join("   /   ",summary);
                var shown=grid.Items.Cast<TDItem>().ToList();
                jobs=TDPlan.Create(shown.Concat(data.Rows.Except(shown)),p);
                SetQueue();
                note.Text=jobs.Count==0 ? "Select sheets or views and at least one format." : jobs.Count(j=>j.Status=="Ready")+" of "+jobs.Count+" files ready.";
            }
            catch (Exception e) { jobs=null; SetQueue(); note.Text=e.Message; }
        }

        void Next()
        {
            if (running) { cancel=true; return; }
            grid.CommitEdit();
            if (!data.Rows.Any(i=>i.Included)) { note.Text="Select sheets or views first."; return; }
            if (pages.SelectedIndex==0) { pages.SelectedIndex++; return; }
            if (!formats.Any(pair=>pair.Value.IsChecked==true)) { note.Text="Select an export format."; return; }
            if (pages.SelectedIndex==1) { Settings(); pages.SelectedIndex++; return; }
            Preview();
            if (jobs==null || !jobs.Any(j=>j.Status=="Ready")) return;
            var p=Settings();
            if (!Path.IsPathRooted(p.Folder) || !Directory.Exists(p.Folder)) { note.Text="Choose an existing output folder."; return; }
            // Preview filters never change the job list. Show the full queue during export.
            queueSearch.Clear();
            queueFormat.SelectedIndex=0;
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
                        else try { data.Run(j,p); if (j.Status=="Ready") j.Report("Created"); }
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
            int sent=jobs.Count(j=>j.Status.StartsWith("Sent to PDF24"));
            note.Text=created+" created, "+(sent>0 ? sent+" sent to PDF24, " : "")+(jobs.Count-created-sent)+" skipped or failed. See Status for details.";
            if (created>0 && p.Open) Process.Start(new ProcessStartInfo("explorer.exe","\""+Path.GetFullPath(p.Folder)+"\""){ UseShellExecute=false });
        }
    }
}
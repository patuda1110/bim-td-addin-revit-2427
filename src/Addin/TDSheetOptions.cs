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
        readonly ProgressBar progress=new ProgressBar { Height=8, Minimum=0,Maximum=100,Foreground=Orange,Margin=new Thickness(0,7,0,5) };
        readonly TextBlock percent=Label("Completed 0%");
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
            int excluded=all.Count(j=>Excluded(j));
            showExcluded.Visibility=excluded>0?Visibility.Visible:Visibility.Collapsed;
            if(showExcluded.IsChecked!=true && !running) filtered.RemoveAll(Excluded);
            var list=new System.Windows.Data.ListCollectionView(filtered);
            var group=new System.Windows.Data.PropertyGroupDescription("Source");
            list.GroupDescriptions.Add(group);
            output.ItemsSource=list;
            queueCount.Text=filtered.Count==all.Count ? "Export queue   "+all.Count : "Showing "+filtered.Count+" of "+all.Count+"   /   Filters only affect the preview.";
            queueEmpty.Visibility=filtered.Count==0 ? Visibility.Visible : Visibility.Collapsed;
            queueEmpty.Text=all.Count>0 ? excluded==all.Count?"No compatible items. Show excluded items to review the reasons.":"No matching files." : "Choose sheets or views and an export format.";
        }
        void SetQueue()
        {
            string current=queueFormat.SelectedItem as string;
            UpdateQueueTools();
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
            combine=FieldList(185,"Separate files","One file");
            sub=FieldList(155,"None");
            var rules=new DockPanel { Margin=new Thickness(8,4,8,5) };
            var status=new StackPanel { Width=192,Margin=new Thickness(14,5,0,0) };
            percent.FontWeight=FontWeights.SemiBold;
            status.Children.Add(percent); status.Children.Add(progress); status.Children.Add(queueCount);
            DockIn(rules,status,Dock.Right);
            var destination=new StackPanel();
            rules.Children.Add(destination);
            var heading=new GroupBox { Header="Export rules",Content=rules,BorderBrush=Rule,Margin=new Thickness(0,0,0,8) };
            DockIn(panel,heading,Dock.Top);
            heading.SizeChanged+=delegate {status.Width=heading.ActualWidth<900?142:202;};
            var location=new DockPanel { Margin=new Thickness(0,0,0,8) };
            var browse=ActionButton("Browse...",delegate
            {
                using (var dialog=new System.Windows.Forms.FolderBrowserDialog { SelectedPath=folder.Text })
                    if (dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK) { folder.Text=dialog.SelectedPath; Preview(); }
            });
            browse.Margin=new Thickness(7,0,0,0);
            var folderLabel=Label("Local folder");
            folderLabel.Margin=new Thickness(0,0,10,0);
            folderLabel.FontWeight=FontWeights.SemiBold;
            DockIn(location,folderLabel,Dock.Left);
            DockIn(location,browse,Dock.Right);
            folder.Width=Double.NaN;
            location.Children.Add(folder);
            folder.ToolTip="Use a local folder, a synced folder or an environment variable such as %USERPROFILE%.";
            destination.Children.Add(location);
            var same=Radio("Same folder"); var perFormat=Radio("Split by format");
            same.GroupName=perFormat.GroupName="Target";
            perFormat.IsChecked=true;
            same.Checked+=delegate {split.IsChecked=false;Preview();};
            perFormat.Checked+=delegate {split.IsChecked=true;Preview();};
            split.Checked+=delegate {perFormat.IsChecked=true;};
            split.Unchecked+=delegate {same.IsChecked=true;};
            destination.Children.Add(Line(same,perFormat,Choice("AutoReport",new[]{"No report","CSV report","HTML report"},"No report",120)));


            var bundleField=Field("Combined file name",bundle);
            bundleField.Visibility=Visibility.Collapsed;
            combineStrip=OptionsStrip(Line(Field("Combine by",combine),bundleField));
            var folderStrip=OptionsStrip(Line(Field("Subfolder by",sub),skip,open));
            skip.ToolTip="When unchecked, files with duplicate names receive a number. Existing files are preserved.";
            var folderButton=Disclosure("Folder options",folderStrip,combineStrip);
            combineButton=Disclosure("Combine",combineStrip,folderStrip);
            combineButton.ToolTip="Combine DWF, DWFx or HTML. PDF grouping is on the Format tab.";
            pathSummary.Foreground=Muted;
            pathSummary.MaxWidth=400;
            var settingsRow=new DockPanel();
            report=ActionButton("Save report...",SaveReport);
            report.ToolTip="The report includes all extra parameter columns chosen on Selection.";
            report.VerticalAlignment=VerticalAlignment.Top;
            DockIn(settingsRow,report,Dock.Right);
            settingsRow.Children.Add(Line(folderButton,combineButton,pathSummary));
            destination.Children.Add(settingsRow);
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
            showExcluded.Click+=delegate { UpdateOutputList(); };
            showExcluded.Margin=new Thickness(12,5,0,0);
            var paperPanel=PdfOutputBar();
            var queueTools=new WrapPanel();
            queueTools.Children.Add(PaperTools());
            queueTools.Children.Add(showExcluded);
            queueBar.Children.Add(queueTools);
            DockIn(panel,paperPanel,Dock.Top);
            DockIn(panel,queueBar,Dock.Top);
            queueSearch.TextChanged+=delegate { UpdateOutputList(); };
            queueFormat.SelectionChanged+=delegate { UpdateOutputList(); };
            if (data.Schedule!=null)
            {
                var initial=DateTime.Now.AddMinutes(10);
                var date=new DatePicker { Width=138, SelectedDate=initial.Date,DisplayDateStart=DateTime.Today,Height=28 };
                var when=Input(initial.ToString("HH:mm"),66);
                var repeat=Combo(new[]{"Once","Every hour","Daily","Weekly"},112);
                var due=Label(data.Due());
                var weekdays=Enum.GetValues(typeof(DayOfWeek)).Cast<DayOfWeek>().OrderBy(d=>d==DayOfWeek.Sunday?7:(int)d)
                    .Select(day=>new CheckBox { Content=day.ToString().Substring(0,3),Tag=day.ToString(),IsChecked=day==initial.DayOfWeek }).ToArray();
                var days=Line(weekdays);
                days.Visibility=Visibility.Collapsed;
                repeat.SelectionChanged+=delegate {days.Visibility=repeat.SelectedIndex==3?Visibility.Visible:Visibility.Collapsed;};
                var scheduling=Line(Label("Start"),date,when,repeat,ActionButton("Schedule",delegate
                {
                    Preview();
                    if (jobs==null || !jobs.Any(j=>j.Status=="Ready")) throw new ArgumentException("Select valid outputs first.");
                    DateTime first;
                    if (!DateTime.TryParseExact(when.Text,"HH:mm",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out first))
                        throw new ArgumentException("Enter a 24-hour time such as 18:30.");
                    if(!date.SelectedDate.HasValue)throw new ArgumentException("Choose a start date.");
                    first=date.SelectedDate.Value.Date.Add(first.TimeOfDay);
                    var settings=Settings();
                    if(repeat.SelectedIndex==3)
                    {
                        settings.Weekdays=weekdays.Where(c=>c.IsChecked==true).Select(c=>(string)c.Tag).ToArray();
                        if(settings.Weekdays.Length==0)throw new ArgumentException("Select at least one weekday.");
                        first=TDPlan.NextRun(first.AddDays(-7),first.AddSeconds(-1),10080,settings.Weekdays);
                    }
                    if(first<=DateTime.Now)throw new ArgumentException("Choose a start time in the future.");
                    if (!Directory.Exists(settings.Folder) || !Path.IsPathRooted(settings.Folder)) throw new ArgumentException("Choose an existing output folder.");
                    settings.Selection=jobs.SelectMany(j=>j.Items).Select(r=>r.Id).Distinct().ToArray();
                    if(settings.Formats.Contains("DGN") && jobs.Any(j=>j.Format=="DGN" && j.Items.Any(i=>i.ThreeD)))
                        throw new ArgumentException("Export 3D DGN interactively. Revit can ask about unsupported elements.");
                    if(settings.Formats.Contains("IFC") && settings.IfcOptions.Has("StoreIFCGUID")) throw new ArgumentException("Disable Store IFC GUIDs for scheduled jobs.");
                    if (settings.Formats.Contains("PDF") && TDSheetPdf.Interactive(settings)) throw new ArgumentException("Turn off PDF24 Assistant before scheduling unattended exports.");
                    if (MessageBox.Show(this,"Schedule export for "+first.ToString("g")+"? This replaces any schedule for this document. Keep Revit open with this project active and close the export dialog.",Caption,MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                    data.Schedule(settings,first,new[]{0,60,1440,10080}[repeat.SelectedIndex]);
                    due.Text=data.Due();
                }),ActionButton("Stop schedule",delegate { data.Schedule(null,DateTime.MinValue,0); due.Text=""; }),due);
                var scheduleBox=Details("Scheduling assistant",new StackPanel { Children={scheduling,days,Hint("Keep the project active in Revit and close " + TDExportLabels.Name + ". Jobs run when Revit is idle.")} });
                scheduleBox.Expanded+=delegate
                {
                    ((Expander)paperTools).IsExpanded=false;
                    folderStrip.Visibility=combineStrip.Visibility=Visibility.Collapsed;
                };
                scheduleBox.Margin=new Thickness(0,8,0,0);
                scheduleBox.ToolTip="Schedules run only while this project is active in the current Revit session.";
                Action scheduleStatus=delegate { scheduleBox.Header="Scheduling assistant"+(due.Text==""?"":"    /    "+due.Text); };
                scheduleStatus();
                scheduleBox.Collapsed+=delegate { scheduleStatus(); };
                DockIn(panel,scheduleBox,Dock.Bottom);
            }
            QueueColumns();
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
            EnsureExportPages();
            var profile=new TDProfile {
                PaperRules=paperRules.SelectMany(k=>new[]{k.Key,k.Value[0],k.Value[1]}).ToArray(),
                Folder=Environment.ExpandEnvironmentVariables(folder.Text.Trim()), Bundle=bundle.Text, Subfolder=sub.SelectedIndex>0?(string)sub.SelectedItem:"",
                Prefix=prefix.Text,Suffix=suffix.Text,Pattern=pattern.Text, Combine=combine.SelectedIndex>0?(string)combine.SelectedItem:"",
                Split=split.IsChecked==true, Skip=skip.IsChecked==true, Open=open.IsChecked==true,
                Formats=formats.Where(f=>f.Value.IsChecked==true).Select(f=>f.Key).ToArray(),
                Columns=extra.ToArray(), Selection=data.Rows.Where(r=>r.Included).Select(r=>r.Id).ToArray(),
                Overrides=data.Rows.Where(r=>!String.IsNullOrWhiteSpace(r.Override)).SelectMany(r=>new[]{r.Id,r.Override}).ToArray()
            };
            foreach (var pair in options)
            {
                var field=typeof(TDProfile).GetField(pair.Key);
                if (field.FieldType==typeof(bool)) field.SetValue(profile,((CheckBox)pair.Value).IsChecked==true);
                else field.SetValue(profile,ValueOf(pair.Value));
            }
            AdvancedSettings(profile);
            ReadPdf(profile);
            return profile;
        }

        void Apply(TDProfile p)
        {
            EnsureExportPages();
            LoadRows(()=>data.EnsureSelection(p.Selection.Concat(p.Overrides.Where((v,i)=>i%2==0))));
            loading=true;
            try
            {
                folder.Text=p.Folder; bundle.Text=p.Bundle; pattern.Text=p.Pattern; prefix.Text=p.Prefix??""; suffix.Text=p.Suffix??"";
                split.IsChecked=p.Split; skip.IsChecked=p.Skip; open.IsChecked=p.Open;
                combine.SelectedIndex=sub.SelectedIndex=0;
                if (combine.Items.Contains(p.Combine)) combine.SelectedItem=p.Combine;
                if (sub.Items.Contains(p.Subfolder)) sub.SelectedItem=p.Subfolder;
                foreach (var pair in formats) pair.Value.IsChecked=p.Formats.Contains(pair.Key);
                foreach (var pair in options)
                {
                    var value=typeof(TDProfile).GetField(pair.Key).GetValue(p);
                    ShowValue(pair.Value,Convert.ToString(value??typeof(TDProfile).GetField(pair.Key).GetValue(new TDProfile())));
                }
                paperRules.Clear();
                for(int i=0;i+2<p.PaperRules.Length;i+=3) paperRules[p.PaperRules[i]]=new[]{p.PaperRules[i+1],p.PaperRules[i+2]};
                RestoreAdvanced(p);
                LoadPdf(p);
                extra.Clear(); extra.AddRange(p.Columns.Where(data.Keys.Contains).Distinct());
                var included=new HashSet<string>(p.Selection.Where(TDData.IsHostId));
                var names=new Dictionary<string,string>();
                for (int i=0;i<p.Overrides.Length;i+=2) names[p.Overrides[i]]=p.Overrides[i+1];
                foreach (var row in data.Rows)
                {
                    row.Included=included.Contains(row.Id);
                    names.TryGetValue(row.Id,out row.Override);
                }
                var selected=data.Rows.Where(r=>r.Included).ToList();
                if (selected.Count>0)
                {
                    selectedSets.Clear();
                    search.Clear();
                    opened.IsChecked=false;
                    viewType.SelectedIndex=0;
                    (selected.Any(r=>r.Sheet) ? sheets : views).IsChecked=true;
                    UpdateFilters();
                }
            }
            finally { loading=false; }
            var firstFormat=TDPlan.Formats.FirstOrDefault(f=>formats[f].IsChecked==true);
            FocusFormat(firstFormat==null?null:FormatGroup(firstFormat));
            Columns(); Rename(); Filter(); UpdatePdf(); Preview();
            note.Text=p.PdfPrinter==TDSheetPdf.Pdf24 && !Equals(printer.SelectedItem,p.PdfPrinter) ?
                "PDF24 is unavailable. Revit Native is selected. Review PDF settings." : "Profile loaded. Review the selection before creating files.";
            if (p.Selection.Any(id=>!TDData.IsHostId(id))) note.Text+=" Linked sheets and views were skipped.";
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
            var d=new OpenFileDialog { Filter=TDExportLabels.Name + " profile|*.json" };
            if (d.ShowDialog(this)==true) { Apply(TDProfile.Read(d.FileName)); profiles.Text=Path.GetFileNameWithoutExtension(d.FileName); }
        }
        void ExportProfile()
        {
            var d=new SaveFileDialog { Filter=TDExportLabels.Name + " profile|*.json",FileName=TDExportLabels.Name + ".json" };
            if (d.ShowDialog(this)==true) Settings().Save(d.FileName);
        }
        void SaveReport()
        {
            if (jobs==null || jobs.Count==0) return;
            var d=new SaveFileDialog { Filter="CSV report|*.csv",FileName=TDExportLabels.Name + "-report.csv" };
            if (d.ShowDialog(this)!=true) return;
            TDReport.Write(jobs,d.FileName,false,extra.ToArray());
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
                progress.Value=0; percent.Text="Completed 0%";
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
            if(p.Formats.Contains("IFC") && p.IfcOptions.Has("StoreIFCGUID") &&
                MessageBox.Show(this,"Store IFC GUIDs and any header, address or classification edits in this project? This modifies the model.",Caption,MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
            // Preview filters never change the job list. Show the full queue during export.
            running=true;
            queueSearch.Clear();
            queueFormat.SelectedIndex=0;
            UpdateOutputList(); cancel=false;
            top.IsEnabled=pages.IsEnabled=back.IsEnabled=false; next.Content="Cancel";
            progress.Maximum=jobs.Count; progress.Value=0;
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
                        else try { output.ScrollIntoView(j); data.Run(j,p); if (j.Status=="Ready") j.Report("Created"); }
                        catch (Exception ex) { j.Report("Failed - "+ex.Message); }
                    }
                    progress.Value++;
                    percent.Text="Completed "+Math.Floor(progress.Value*100/jobs.Count)+"%";
                    if (cancel) break;
                }
            }
            finally
            {
                if (cancel) foreach (var j in jobs.Where(j=>j.Status=="Ready")) j.Report("Cancelled");
                running=false; next.Content="Create";
                if(cancel) percent.Text="Cancelled";
                top.IsEnabled=pages.IsEnabled=back.IsEnabled=true;
            }
            int created=jobs.Count(j=>j.Status=="Created");
            int sent=jobs.Count(j=>j.Status.StartsWith("Sent to PDF24"));
            note.Text=created+" created, "+(sent>0 ? sent+" sent to PDF24, " : "")+(jobs.Count-created-sent)+" skipped or failed. See Progress for details.";
            try { TDReport.Auto(jobs,p); }
            catch(Exception ex) { note.Text+=" Report failed - "+ex.Message; }
            if (created>0 && p.Open) Process.Start(new ProcessStartInfo("explorer.exe","\""+Path.GetFullPath(p.Folder)+"\""){ UseShellExecute=false });
        }
    }
}

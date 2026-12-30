using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using DB=Autodesk.Revit.DB;
using Document=Autodesk.Revit.DB.Document;
using FilteredElementCollector=Autodesk.Revit.DB.FilteredElementCollector;
using ViewSheet=Autodesk.Revit.DB.ViewSheet;
using ViewSheetSet=Autodesk.Revit.DB.ViewSheetSet;
using View=Autodesk.Revit.DB.View;
using Grid=System.Windows.Controls.Grid;
using Binding=System.Windows.Data.Binding;
using TextBox=System.Windows.Controls.TextBox;

namespace BimTd.Revit
{
    internal sealed class TagSheetRow : INotifyPropertyChanged
    {
        internal string Id;
        public string Number { get; set; }
        public string Name { get; set; }
        bool included;
        public bool Included
        {
            get { return included; }
            set
            {
                if (value==included) return;
                included=value;
                if (PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs("Included"));
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    // Personal sets use sheet UniqueIds so number and title edits do not change membership.
    internal sealed class TagSheetSetStore
    {
        readonly string path;
        public TagSheetSetStore(string path) { this.path=path; }
        public Dictionary<string,string[]> Load()
        {
            var sets=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return sets;
            using (var input=File.OpenRead(path))
            {
                var saved=(Dictionary<string,string[]>)new DataContractJsonSerializer(sets.GetType()).ReadObject(input);
                foreach (var pair in saved)
                    if (!String.IsNullOrWhiteSpace(pair.Key) && pair.Value!=null) sets[pair.Key]=pair.Value;
            }
            return sets;
        }
        public void Save(string name,string[] ids)
        {
            if (String.IsNullOrWhiteSpace(name) || ids.Length==0) throw new ArgumentException("Name the set and select sheets.");
            var sets=Load();
            sets[name.Trim()]=ids;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using (var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
                    new DataContractJsonSerializer(sets.GetType()).WriteObject(output,sets);
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal enum TagSetAction { Choose, Save, Load }

    internal sealed class TagSheetPicker : Window
    {
        readonly List<TagSheetRow> rows;
        readonly TagSheetSetStore store;
        readonly Dictionary<string,string[]> projectSets;
        readonly ComboBox sets=new ComboBox { MinWidth=140,Height=28,VerticalContentAlignment=VerticalAlignment.Center };
        readonly ComboBox destination=new ComboBox { ItemsSource=new[]{"This computer","Revit project"}, SelectedIndex=0,
            Margin=new Thickness(6,0,0,0), Width=132, Height=28,VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="This computer saves a personal set. Revit project adds a named View/Sheet Set to the model." };
        internal string SavedAs { get; private set; }
        readonly TextBox name=Input(), search=Input();
        readonly DataGrid grid=new DataGrid { AutoGenerateColumns=false, IsReadOnly=true, CanUserAddRows=false,
            CanUserDeleteRows=false, HeadersVisibility=DataGridHeadersVisibility.Column,EnableRowVirtualization=true,
            Background=Brushes.White, RowHeight=28,ColumnHeaderHeight=30 };
        readonly TextBlock info=new TextBlock { Foreground=Brushes.Chocolate, TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed };
        readonly TextBlock count=new TextBlock { VerticalAlignment=VerticalAlignment.Center };
        readonly Button accept=ButtonFor("Use Sheets"), load=ButtonFor("Load Set");
        readonly Button save;
        internal bool Accepted { get; private set; }
        internal Action<Action> Dispatch = operation => operation();
        void AcceptSelection()
        {
            Accepted=true;
            Close();
        }
        bool batch;
        int included;
        internal string[] SelectedIds { get {return rows.Where(r=>r.Included).Select(r=>r.Id).ToArray();} }

        internal static TagSheetPicker FromDocument(Document doc,string[] selection,TagSetAction action=TagSetAction.Choose)
        {
            var chosen=new HashSet<string>(selection);
            var sheets=new List<TagSheetRow>();
            using (var all=new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)))
                foreach (ViewSheet sheet in all)
                    if (!sheet.IsPlaceholder && !sheet.IsTemplate)
                        sheets.Add(new TagSheetRow{Id=sheet.UniqueId,Number=sheet.SheetNumber,Name=sheet.Name,Included=chosen.Contains(sheet.UniqueId)});
            var native=new Dictionary<string,string[]>();
            if (action!=TagSetAction.Save)
            {
                using (var all=new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)))
                    foreach (ViewSheetSet set in all)
                    {
                        var ids=set.Views.Cast<View>().OfType<ViewSheet>().Where(s=>!s.IsPlaceholder).Select(s=>s.UniqueId).ToArray();
                        if (ids.Length>0) native[set.Name]=ids;
                    }
            }
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "bimTD","Tags Check",doc.ProjectInformation.UniqueId+".json");
            return new TagSheetPicker(sheets,native,new TagSheetSetStore(path),action,
                (key,ids)=>SaveProjectSet(doc,key,ids));
        }

        // Runs inside the Tags Check external event. Never replace an existing print set.
        internal static void SaveProjectSet(Document doc,string key,string[] ids)
        {
            if (doc.IsReadOnly) throw new InvalidOperationException("This project is read-only. Save on this computer instead.");
            if (String.IsNullOrWhiteSpace(key) || ids.Length==0) throw new ArgumentException("Name the set and select sheets.");
            using (var all=new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)))
                if (all.Cast<ViewSheetSet>().Any(set=>String.Equals(set.Name,key,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("This Revit set already exists. Enter a different name.");
            using (var selected=new DB.ViewSet())
            using (var tx=new DB.Transaction(doc,"Tags Check - Save sheet set"))
            {
                foreach (string id in ids.Distinct())
                {
                    var sheet=doc.GetElement(id) as ViewSheet;
                    if (sheet==null || sheet.IsPlaceholder || !sheet.CanBePrinted)
                        throw new InvalidOperationException("A selected sheet cannot be printed. Save on this computer instead.");
                    selected.Insert(sheet);
                }
                var print=doc.PrintManager;
                print.PrintRange=DB.PrintRange.Select;
                if (tx.Start()!=DB.TransactionStatus.Started) throw new InvalidOperationException("Unable to start saving the sheet set.");
                var settings=print.ViewSheetSetting;
                settings.CurrentViewSheetSet=settings.InSession;
                settings.CurrentViewSheetSet.Views=selected;
                if (!settings.SaveAs(key) || tx.Commit()!=DB.TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit could not save the sheet set.");
            }
        }

        static Button ButtonFor(string label)
        {
            return RevitButtonLayout.Center(new Button { Content=label, Height=28,
                Margin=new Thickness(6,0,0,0),Padding=new Thickness(11,0,11,0) });
        }
        static TextBox Input()
        {
            return new TextBox { Height=28, MinWidth=80, Padding=new Thickness(5,0,5,0),VerticalContentAlignment=VerticalAlignment.Center };
        }
        static DockPanel Line(string title,Control input,params Control[] buttons)
        {
            var line=new DockPanel {Margin=new Thickness(0,0,0,8)};
            line.Children.Add(new TextBlock{Text=title,Width=82,VerticalAlignment=VerticalAlignment.Center});
            foreach (var b in buttons.Reverse()) { DockPanel.SetDock(b,Dock.Right);line.Children.Add(b); }
            line.Children.Add(input);
            return line;
        }
        internal TagSheetPicker(IEnumerable<TagSheetRow> sheets,Dictionary<string,string[]> native,TagSheetSetStore personal,
            TagSetAction action=TagSetAction.Choose,Action<string,string[]> saveProject=null)
        {
            Title="bimTD - Tags Check";
            Width=690; Height=535; MinWidth=510; MinHeight=360; ShowInTaskbar=false;
            FontFamily=new FontFamily("Segoe UI"); FontSize=13; WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(246,247,249));
            rows=sheets.OrderBy(s=>s.Number).ToList(); store=personal; projectSets=native;
            included=rows.Count(r=>r.Included);
            foreach (var r in rows) r.PropertyChanged+=delegate {included+=r.Included?1:-1; if(!batch) UpdateCount();};
            var root=new DockPanel();
            Content=new Border { Padding=new Thickness(16), Child=root };
            var top=new StackPanel();
            DockPanel.SetDock(top,Dock.Top);
            root.Children.Add(top);
            bool saving=action==TagSetAction.Save;
            bool loading=action==TagSetAction.Load;
            save=RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph,"Set","Add set","Save checked sheets.",saving);
            save.Margin=new Thickness(6,0,0,0);
            save.Height=28;
            top.Children.Add(new TextBlock{Text=saving ? "Save sheet set" : loading ? "Load sheet set" : "Choose sheets",FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,10)});
            if (!saving) top.Children.Add(loading ? Line("Saved sets",sets) : Line("Saved sets",sets,load));
            if (!loading) top.Children.Add(saving ? Line("Set name",name,destination) : Line("Set name",name,destination,save));
            System.Windows.Automation.AutomationProperties.SetName(destination,"Save location");
            destination.IsEnabled=saveProject!=null;
            Loaded+=delegate { if (saving) name.Focus(); else if (loading && sets.IsEnabled) sets.Focus(); };
            name.MaxLength=128;
            save.ToolTip="Enter a set name, choose a location and check the sheets to save.";
            load.ToolTip="Replace the current checks with this set. Revit sets include sheets only.";
            var select=ButtonFor("Select all"); var clear=ButtonFor("Clear");
            top.Children.Add(Line("Search",search,select,clear));
            select.ToolTip="Select all visible sheets.";
            clear.ToolTip="Clear checks on visible sheets.";
            top.Children.Add(info);
            var bottom=new DockPanel { Margin=new Thickness(0,10,0,0) };
            DockPanel.SetDock(bottom,Dock.Bottom); root.Children.Add(bottom);
            var cancel=ButtonFor("Cancel");
            cancel.Click+=delegate { Close(); };
            PreviewKeyDown+=(sender,e)=>{
                if (e.Key==System.Windows.Input.Key.Escape && !sets.IsDropDownOpen && !destination.IsDropDownOpen)
                { e.Handled=true; Close(); }
            };
            var primary=saving ? save : accept;
            primary.Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(198,90,17));
            primary.Foreground=Brushes.White;
            DockPanel.SetDock(cancel,Dock.Right); bottom.Children.Add(cancel);
            DockPanel.SetDock(primary,Dock.Right); bottom.Children.Add(primary);
            bottom.Children.Add(count);
            var factory=new FrameworkElementFactory(typeof(SheetSelectionUi.RowCheckBox));
            factory.SetValue(TagProperty,"Included");
            factory.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
            factory.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
            factory.SetBinding(CheckBox.IsCheckedProperty,new Binding("Included"){Mode=BindingMode.OneWay});
            grid.Columns.Add(new DataGridTemplateColumn{Header="Include",Width=75,CellTemplate=new DataTemplate{VisualTree=factory},SortMemberPath="Included"});
            grid.Columns.Add(new DataGridTextColumn{Header="Sheet Number",Binding=new Binding("Number"),Width=160});
            grid.Columns.Add(new DataGridTextColumn{Header="Sheet Name",Binding=new Binding("Name"),Width=310});
            RevitTableLayout.Apply(grid);
            SheetSelectionUi.EnableCheckbox(grid,"Included",o=>true,o=>((TagSheetRow)o).Included,(o,v)=>((TagSheetRow)o).Included=v);
            RevitTableLayout.EnableClickAwaySelection(this,grid);
            var body=new Grid();root.Children.Add(body);body.Children.Add(grid);
            var empty=new TextBlock{Text="No matching sheets.",HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false,Foreground=Brushes.DimGray};
            body.Children.Add(empty);
            Action filter=delegate
            {
                string q=search.Text.Trim();
                grid.ItemsSource=rows.Where(r=>r.Number.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                    r.Name.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
                select.IsEnabled=clear.IsEnabled=grid.Items.Count!=0;
                empty.Visibility=grid.Items.Count==0 ? Visibility.Visible : Visibility.Collapsed;
            };
            search.TextChanged+=delegate {filter();};
            select.Click+=delegate {Change(grid.Items.Cast<TagSheetRow>(),r=>true);};
            clear.Click+=delegate {Change(grid.Items.Cast<TagSheetRow>(),r=>false);};
            name.TextChanged+=delegate {UpdateCount();};
            sets.SelectionChanged+=delegate
            {
                load.IsEnabled=sets.SelectedItem!=null;
                if (loading) LoadSelected();
            };
            Action saveSelection=delegate
            {
                try
                {
                    string key=name.Text.Trim();
                    var selected=SelectedIds;
                    bool project=destination.SelectedIndex==1;
                    if (project)
                    {
                        saveProject(key,selected);
                        projectSets[key]=selected;
                    }
                    else
                    {
                        if (store.Load().ContainsKey(key) && !ButtonDialog.Confirm(this,"Replace the saved sheet set \""+key+"\"?")) return;
                        store.Save(key,selected);
                    }
                    string entry=(project ? "Revit / " : "My sets / ")+key;
                    if (saving)
                    {
                        SavedAs=entry;
                        AcceptSelection();
                        return;
                    }
                    RefreshSets(entry);
                    Notify(project ? "Set saved in this Revit project." : "Set saved on this computer.");
                }
                catch(Exception ex) {Notify(ex.Message);}
            };
            save.Click+=delegate { Dispatch(saveSelection); };
            load.Click+=delegate {LoadSelected();};
            accept.Click+=delegate {Dispatch(AcceptSelection);};
            filter(); UpdateCount();
            if (!saving) RefreshSets(null);
            if (loading && choices.Count==0)
            {
                accept.IsEnabled=grid.IsEnabled=search.IsEnabled=select.IsEnabled=clear.IsEnabled=false;
                if (info.Visibility!=Visibility.Visible) Notify("No saved sets yet. Use + Set in Tags Check to create one.");
            }
        }

        void LoadSelected()
        {
            var entry=sets.SelectedItem as string;
            if (entry==null) return;
            var ids=new HashSet<string>(choices[entry]);
            search.Clear();
            Change(rows,r=>ids.Contains(r.Id));
            name.Text=entry.Substring(entry.IndexOf(" / ",StringComparison.Ordinal)+3);
            int missing=ids.Count-included;
            Notify(missing==0 ? "" : missing+(missing==1 ? " sheet is" : " sheets are")+" no longer available in this project.");
        }

        readonly Dictionary<string,string[]> choices=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        void RefreshSets(string pick)
        {
            choices.Clear();
            foreach (var pair in projectSets) choices["Revit / "+pair.Key]=pair.Value;
            try {foreach (var pair in store.Load()) choices["My sets / "+pair.Key]=pair.Value;}
            catch(Exception ex) {Notify("Could not load personal sets. "+ex.Message);}
            var names=choices.Keys.OrderBy(k=>k).ToList();
            sets.ItemsSource=names;
            sets.SelectedItem=names.FirstOrDefault(k=>String.Equals(k,pick,StringComparison.OrdinalIgnoreCase))??names.FirstOrDefault();
            load.IsEnabled=sets.IsEnabled=names.Count>0;
        }
        void Change(IEnumerable<TagSheetRow> items,Func<TagSheetRow,bool> test)
        {
            batch=true;
            try {foreach (var row in items.ToList()) row.Included=test(row);}
            finally {batch=false; UpdateCount();}
        }
        void UpdateCount()
        {
            accept.IsEnabled=included>0;
            save.IsEnabled=accept.IsEnabled && !String.IsNullOrWhiteSpace(name.Text);
            count.Text=included+" of "+rows.Count+" sheets selected";
            Notify("");
        }
        internal void Notify(string message)
        {
            info.Text=message;
            info.Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
            info.Margin=new Thickness(0,0,0,6);
        }
    }
}

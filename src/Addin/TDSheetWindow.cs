using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace BimTd.Revit
{
    internal sealed class TDData
    {
        internal readonly List<TDItem> Rows = new List<TDItem>();
        internal readonly List<string> Projects = new List<string>(), Dwg = new List<string>(), Dgn = new List<string>(),
            Papers = new List<string>(), Quality = new List<string>();
        internal readonly HashSet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Name","Number","Type","Revision","Size","Project","Date","Time","Year","Month","Day","Hour","Minute","Set" };
        internal readonly Dictionary<string,TDProfile> PdfSetups=new Dictionary<string,TDProfile>();
        internal readonly List<string> Phases=new List<string>(), IfcVersions=new List<string>();
        internal readonly Dictionary<string,TDIfcConfig> IfcSetups=new Dictionary<string,TDIfcConfig>();
        internal bool IfcMaterials, IfcGrids;
        internal bool CanExportIfcLinks, Pdf24Installed, Pdf24Printer;
        internal Action<TDJob,TDProfile> Run;
        internal Action<string> SaveSet;
        internal Action<TDProfile,DateTime,int> Schedule;
        internal Func<string> Due;

        // Keep each reader only until its first successful read, including empty results.
        readonly Dictionary<string,Action> sheetReaders=new Dictionary<string,Action>();
        readonly Dictionary<string,Action> viewReaders=new Dictionary<string,Action>();

        internal void Register(string project, Action<bool> read)
        {
            Projects.Add(project);
            sheetReaders.Add(project,()=>read(true));
            viewReaders.Add(project,()=>read(false));
            if (Projects.Count==1) Ensure(project,true);
        }

        internal void Ensure(string project,bool sheet)
        {
            var readers=sheet ? sheetReaders : viewReaders;
            Action read;
            if (!readers.TryGetValue(project,out read)) return;
            read();
            readers.Remove(project);
        }

        // Scheduled runs and profiles have no menu click. Resolve only referenced files.
        internal void EnsureSelection(IEnumerable<string> ids)
        {
            if (Projects.Count==0) return;
            var remaining=new HashSet<string>(ids.Where(id=>!String.IsNullOrEmpty(id)));
            Func<string,string> project=id=>id.Contains("|") ? id.Substring(0,id.LastIndexOf('|')) : Projects[0];
            foreach (var name in remaining.Select(project).Distinct()) Ensure(name,true);
            remaining.ExceptWith(Rows.Select(r=>r.Id));
            foreach (var name in remaining.Select(project).Distinct()) Ensure(name,false);
        }
    }

    internal sealed partial class TDSheetWindow : RevitToolWindow
    {
#if TDSHEET_STANDALONE
        internal const string Caption = "TDSheet - Batch Export";
#else
        internal const string Caption = "bimTD - TDSheet";
#endif
        readonly TDData data;
        readonly TabControl pages = new TabControl();
        readonly TextBlock count = Label(""), note = Label(""), empty = Label("No matching views or sheets.");
        readonly DataGrid grid = Table(), output = Table();
        readonly TextBox search = Input("",160), pattern = Input("{Number} - {Name}",248);
        readonly TextBox prefix=Input("",102), suffix=Input("",102);
        readonly CheckBox opened = Check("Open only"), picked = Check("Selected only");
        readonly RadioButton sheets = new RadioButton { Content="Sheets", IsChecked=true }, views = new RadioButton { Content="Views" };
        readonly HashSet<string> selectedProjects=new HashSet<string>(),selectedSets=new HashSet<string>();
        Button setFilter, projectFilter, fileNameHeader;
        readonly ComboBox viewType, key, profiles = Combo(new string[0],170);
        readonly DockPanel root = new DockPanel { Margin=new Thickness(14) };
        readonly DockPanel top = new DockPanel();
        CheckBox includeAll;
        readonly Button back, next;
        readonly List<string> extra = new List<string>();
        List<TDJob> jobs;
        bool running, cancel, loading;
        static readonly Brush Orange = new SolidColorBrush(Color.FromRgb(198,90,17));
        static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(81,100,122));

        static DataGrid Table()
        {
            return new DataGrid { AutoGenerateColumns=false, CanUserAddRows=false, CanUserDeleteRows=false, CanUserResizeRows=false,
                HeadersVisibility=DataGridHeadersVisibility.Column, SelectionMode=DataGridSelectionMode.Extended, SelectionUnit=DataGridSelectionUnit.FullRow,
                GridLinesVisibility=DataGridGridLinesVisibility.All, VerticalGridLinesBrush=Rule, HorizontalGridLinesBrush=Rule,
                Background=Brushes.White, RowHeight=29, ColumnHeaderHeight=32, AlternatingRowBackground=new SolidColorBrush(Color.FromRgb(249,250,252)), BorderBrush=Rule, EnableRowVirtualization=true };
        }
        static TextBlock Label(string text)
        {
            return new TextBlock { Text=text, VerticalAlignment=VerticalAlignment.Center, TextWrapping=TextWrapping.Wrap };
        }
        static TextBox Input(string text,double width)
        {
            return new TextBox { Text=text, Width=width, Height=28, VerticalContentAlignment=VerticalAlignment.Center, Padding=new Thickness(4,0,4,0) };
        }
        static ComboBox Combo(IEnumerable<string> values,double width)
        {
            return new ComboBox { ItemsSource=values.ToArray(), Width=width, Height=28, SelectedIndex=0, VerticalContentAlignment=VerticalAlignment.Center, MaxDropDownHeight=290 };
        }
        readonly List<Action> refreshFields=new List<Action>();
        ComboBox FieldList(double width,params string[] fixedItems)
        {
            Func<IEnumerable<string>> values=()=>fixedItems.Concat(data.Keys
                .Where(k=>k!="Set" || !fixedItems.Contains("View/Sheet Set")).OrderBy(k=>k));
            var box=Combo(values(),width);
            refreshFields.Add(()=>RefreshChoices(box,values()));
            return box;
        }

        static void RefreshChoices(ComboBox box,IEnumerable<string> values)
        {
            var selected=box.SelectedItem;
            box.ItemsSource=values.ToArray();
            box.SelectedIndex=Math.Max(0,box.Items.IndexOf(selected));
        }

        Func<TDItem,string> naming;
        void LoadRows(Action read)
        {
            int first=data.Rows.Count, keys=data.Keys.Count;
            bool previous=loading;
            loading=true;
            try { read(); }
            finally
            {
                try
                {
                    // Keep existing checks, file name overrides and parameter choices.
                    bool newViews=false;
                    for (int i=first;i<data.Rows.Count;i++)
                    {
                        var row=data.Rows[i];
                        newViews|=!row.Sheet;
                        row.Changed=UpdateCount;
                        row.SetNaming(naming);
                    }
                    if (data.Keys.Count!=keys) foreach (var refresh in refreshFields) refresh();
                    if (newViews) RefreshChoices(viewType,ViewTypes());
                }
                finally { loading=previous; }
            }
        }

        IEnumerable<string> ViewTypes()
        {
            return new[]{"All view types"}.Concat(data.Rows.Where(i=>!i.Sheet).Select(i=>i.Kind).Distinct().OrderBy(k=>k));
        }

        static CheckBox Check(string name,bool value=false) { return new CheckBox { Content=name, IsChecked=value }; }
        static Button ActionButton(string title, Action click=null, bool primary=false)
        {
            var b = new Button { Content=title, Padding=new Thickness(10,0,10,0), Height=29, MinWidth=30 };
            RevitButtonLayout.Center(b);
            b.Background=Brushes.White;
            b.BorderBrush=Rule;
            if (primary) { b.BorderBrush=Orange; b.Background=Orange; b.Foreground=Brushes.White; }
            if (click!=null) b.Click += delegate { try { click(); } catch (Exception ex) { MessageBox.Show(Window.GetWindow(b),ex.Message,Caption,MessageBoxButton.OK,MessageBoxImage.Warning); } };
            return b;
        }
        static WrapPanel Line(params FrameworkElement[] controls)
        {
            var row = new WrapPanel();
            Add(row,controls);
            return row;
        }
        static void Add(Panel row,params FrameworkElement[] controls)
        {
            foreach (var c in controls)
            {
                c.VerticalAlignment=VerticalAlignment.Center;
                c.Margin=new Thickness(0,0,8,7);
                row.Children.Add(c);
            }
        }
        static void DockIn(DockPanel panel, UIElement child, Dock side)
        {
            DockPanel.SetDock(child,side);
            panel.Children.Add(child);
        }
        static DataGridTextColumn Column(string header,string path,double width)
        {
            return new DataGridTextColumn { Header=header, Binding=new Binding(path){Mode=BindingMode.OneWay}, IsReadOnly=true, Width=width, SortMemberPath=path };
        }
        void Page(string name,FrameworkElement content)
        {
            var tab=new TabItem { Header=name, Padding=new Thickness(24,7,24,7), Content=content,
                BorderBrush=Rule, Background=Surface, MinWidth=106 };
            var style=new Style(typeof(TabItem));
            var selected=new Trigger { Property=TabItem.IsSelectedProperty,Value=true };
            selected.Setters.Add(new Setter(Control.ForegroundProperty,Orange));
            selected.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.SemiBold));
            style.Triggers.Add(selected);
            tab.Style=style;
            content.SetValue(TextElement.ForegroundProperty,Brushes.Black);
            content.SetValue(TextElement.FontWeightProperty,FontWeights.Normal);
            pages.Items.Add(tab);
            content.Margin=new Thickness(10);
        }

        internal TDSheetWindow(TDData source)
        {
            data=source;
            Title=Caption;
            Width=Math.Min(SystemParameters.WorkArea.Width,1160);
            Height=Math.Min(SystemParameters.WorkArea.Height,872);
            MinWidth=750; MinHeight=475;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            FontFamily=new FontFamily("Segoe UI");
            FontSize=13;
            UseLayoutRounding=true;
            Background=Surface;
            pages.BorderBrush=Rule;
            pages.Background=Brushes.White;
            Content=root;
            if (data.Projects.Count>0) selectedProjects.Add(data.Projects[0]);
            viewType=Combo(ViewTypes(),136);
            viewType.Visibility=Visibility.Collapsed;
            key=FieldList(172);
            key.SelectedItem="Number";
            ProfileBar();
            DockIn(root,top,Dock.Top);
            var bottom=new DockPanel { Margin=new Thickness(0,10,0,0) };
            back=ActionButton("Back",()=>pages.SelectedIndex--);
            next=ActionButton("Next",Next,true);
            back.MinWidth=next.MinWidth=86;
            next.Margin=new Thickness(8,0,0,0);
            DockIn(bottom,next,Dock.Right); DockIn(bottom,back,Dock.Right);
            count.FontWeight=FontWeights.SemiBold;
            DockIn(bottom,count,Dock.Left);
            note.Margin=new Thickness(12,0,8,0); note.Foreground=Orange;
            bottom.Children.Add(note);
            DockIn(root,bottom,Dock.Bottom);
            root.Children.Add(pages);
            Page("Selection",SelectionPage());
            Page("Format",FormatPage());
            Page("Create",CreatePage());
            pages.SelectionChanged += delegate(object sender, SelectionChangedEventArgs e)
            {
                if (e.OriginalSource!=pages) return;
                back.IsEnabled=pages.SelectedIndex>0;
                next.Content=pages.SelectedIndex==2 ? "Create" : "Next";
                note.Text="";
                if (pages.SelectedIndex==1) { RefreshFormats(); UpdatePdf(); }
                if (pages.SelectedIndex==2) Preview();
            };
            Closing += delegate(object s,System.ComponentModel.CancelEventArgs e) { if (running) { cancel=true; e.Cancel=true; } };
            back.IsEnabled=false;
            foreach (var item in data.Rows) item.Changed=UpdateCount;
            Rename();
            Filter();
        }

        FrameworkElement SelectionPage()
        {
            var panel = new DockPanel();
            var naming=OptionsStrip(Line(Field("Prefix",prefix),Field("File name",pattern),Field("Suffix",suffix),key,ActionButton("Insert",delegate
            {
                int at=pattern.SelectionStart;
                string token="{"+key.Text+"}";
                pattern.SelectedText=token;
                pattern.Focus();
                pattern.Select(at+token.Length,0);
            }),ActionButton("Reset names",delegate
            {
                foreach (var r in grid.Items.Cast<TDItem>().ToList()) r.FileName=null;
            })));
            prefix.TextChanged+=delegate {Rename();};
            suffix.TextChanged+=delegate {Rename();};
            key.ToolTip="Choose a sheet, view or project parameter to insert in the name.";
            var setName=Input("",206);
            setName.ToolTip="New Revit view/sheet set name";
            var save=ActionButton("Save",delegate
            {
                string name=setName.Text.Trim();
                if (name=="" || data.Rows.Any(i=>i.Sets.Contains(name))) throw new InvalidOperationException("Enter a new set name.");
                if (MessageBox.Show(this,"Save the selected views and sheets as a new set in this Revit project?",Caption,
                    MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                data.SaveSet(name);
                selectedSets.Clear(); selectedSets.Add(name);
                UpdateFilters(); Filter();
                setName.Clear();
                Rename();
            },true);
            var saveStrip=OptionsStrip(Line(Field("New view/sheet set",setName),save));
            var saveButton=Disclosure("Save set",saveStrip,naming);
            saveButton.Visibility=data.SaveSet!=null ? Visibility.Visible : Visibility.Collapsed;
            var fileName=fileNameHeader=Disclosure("Custom file name",naming,saveStrip);
            fileName.Height=26;
            fileName.HorizontalAlignment=HorizontalAlignment.Stretch;
            setFilter=MultipleFilter(selectedSets,()=>data.Rows.SelectMany(r=>r.Sets).Distinct().OrderBy(k=>k),"Filter by view/sheet sets");
            projectFilter=MultipleFilter(selectedProjects,()=>data.Projects,"Filter by linked files");
            UpdateFilters();
            fileName.ToolTip="Build a naming rule or double-click a file name in the table to edit it.";
            var row=new DockPanel();
            DockIn(row,SearchField(search,"Search sheets and views"),Dock.Right);
            var filters=Line(sheets,views,viewType,Field("View/Sheet Set",setFilter),saveButton);
            if (data.Projects.Count>1) Add(filters,Field("Linked files",projectFilter));

            row.Children.Add(filters);
            DockIn(panel,row,Dock.Top);
            DockIn(panel,naming,Dock.Top);
            DockIn(panel,saveStrip,Dock.Top);
            var actions=new DockPanel { Margin=new Thickness(0,8,0,0) };
            var selectionMenu=new ContextMenu();
            AddAction(selectionMenu,"Select all visible",()=>Mark(true));
            AddAction(selectionMenu,"Clear visible",()=>Mark(false));
            AddAction(selectionMenu,"Clear all sheets and views",delegate
            {
                loading=true;
                try { foreach(var r in data.Rows) r.Included=false; }
                finally { loading=false; }
                Filter();
            });
            AddAction(selectionMenu,"Invert selection",()=>Mark(null));
            AddAction(selectionMenu,"Current view",delegate
            {
                if (data.Projects.Count>0 && !data.Rows.Any(r=>r.Active))
                    LoadRows(()=>data.Ensure(data.Projects[0],false));
                var active=data.Rows.FirstOrDefault(r=>r.Active);
                if (active==null) { note.Text="The current view cannot be printed."; return; }
                selectedProjects.Clear(); selectedProjects.Add(active.Project); selectedSets.Clear(); UpdateFilters(); viewType.SelectedIndex=0; search.Clear(); picked.IsChecked=opened.IsChecked=false;
                sheets.IsChecked=active.Sheet; views.IsChecked=!active.Sheet;
                active.Included=true; Filter(); grid.ScrollIntoView(active);
            });
            var select=ActionButton("Select  \u25BE");
            select.Click+=delegate { ShowMenu(select,selectionMenu); };
            var columns=ActionButton("Columns  \u25BE");
            columns.Click+=delegate { ShowColumns(columns,PlacementMode.Top); };
            columns.Margin=new Thickness(7,0,0,0);
            DockIn(actions,select,Dock.Left);
            DockIn(actions,columns,Dock.Left);
            var visible=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center };
            opened.Margin=new Thickness(0,0,14,0);
            opened.Content="Show open only";
            picked.Content="Show selected only";
            visible.Children.Add(opened); visible.Children.Add(picked);
            actions.Children.Add(visible);
            DockIn(panel,actions,Dock.Bottom);
            var table=new Grid();
            table.Children.Add(grid);
            empty.HorizontalAlignment=HorizontalAlignment.Center; empty.Foreground=Muted; empty.IsHitTestVisible=false;
            table.Children.Add(empty);
            panel.Children.Add(table);
            Columns();
            RevitTableLayout.Apply(grid,260,true,false,allowLastColumnShrink:true,allowColumnReorder:true);
            RevitTableLayout.EnableClickAwaySelection(this,grid);
            SheetSelectionUi.EnableCheckbox(grid,"Included",o=>true,o=>((TDItem)o).Included,(o,v)=>((TDItem)o).Included=v);
            grid.PreviewMouseRightButtonUp+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e)
            {
                var header=SheetSelectionUi.Ancestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject);
                if (header==null) return;
                ShowColumns(header,PlacementMode.MousePoint);
                e.Handled=true;
            };
            sheets.Checked += delegate { ChangeKind(true); };
            views.Checked += delegate { ChangeKind(false); };
            viewType.SelectionChanged+=delegate { Filter(); };
            search.TextChanged += delegate { Filter(); };
            pattern.TextChanged += delegate { Rename(); };
            opened.Click += delegate { Filter(); };
            picked.Click += delegate { Filter(); };
            return panel;
        }
        void ChangeKind(bool sheetMode)
        {
            viewType.Visibility=sheetMode ? Visibility.Collapsed : Visibility.Visible;
            if (loading) return;
            if (!ShowProjects(selectedProjects,sheetMode))
            {
                loading=true;
                try { (sheetMode ? views : sheets).IsChecked=true; }
                finally { loading=false; }
                return;
            }
            Columns();
            Filter();
        }

        bool ShowProjects(IEnumerable<string> projects,bool sheetMode)
        {
            var requested=projects.ToArray();
            try
            {
                LoadRows(delegate { foreach (string name in requested) data.Ensure(name,sheetMode); });
            }
            catch (Exception ex) { note.Text=ex.Message; return false; }
            selectedProjects.Clear();
            selectedProjects.UnionWith(requested);
            note.Text="";
            UpdateFilters();
            return true;
        }

        void ChooseFiles(IEnumerable<string> projects)
        {
            if (ShowProjects(projects,sheets.IsChecked==true)) Filter();
        }

        Button MultipleFilter(HashSet<string> active,Func<IEnumerable<string>> available,string title)
        {
            var button=ActionButton("");
            button.Width=164;
            System.Windows.Automation.AutomationProperties.SetName(button,title);
            button.Click+=delegate
            {
                var menu=new ContextMenu { MaxHeight=330 };
                bool files=active==selectedProjects;
                if (files)
                {
                    AddAction(menu,"Current project only",()=>ChooseFiles(data.Projects.Take(1)));
                    AddAction(menu,"All files",()=>ChooseFiles(data.Projects));
                }
                else AddAction(menu,"Clear filter",delegate { active.Clear(); UpdateFilters(); Filter(); });
                menu.Items.Add(new Separator());
                foreach(var name in available())
                {
                    string value=name;
                    var item=new MenuItem { Header=new TextBlock { Text=value }, IsCheckable=true, IsChecked=active.Contains(value), StaysOpenOnClick=true };
                    item.Click+=delegate
                    {
                        if (files)
                        {
                            ChooseFiles(item.IsChecked ? active.Concat(new[]{value}) : active.Where(p=>p!=value));
                            item.IsChecked=active.Contains(value);
                            return;
                        }
                        if(item.IsChecked) active.Add(value); else active.Remove(value);
                        UpdateFilters(); Filter();
                    };
                    menu.Items.Add(item);
                }
                if(menu.Items.Count==2) menu.Items.Add(new MenuItem{Header="No saved sets",IsEnabled=false});
                button.ContextMenu=menu;
                menu.Closed+=delegate { if (button.ContextMenu==menu) button.ContextMenu=null; };
                menu.PlacementTarget=button; menu.Placement=PlacementMode.Bottom; menu.IsOpen=true;
            };
            return button;
        }

        void UpdateFilters()
        {
            Action<Button,HashSet<string>,string> update=(button,active,all)=>
            {
                string label=active.Count==0 ? all : active.Count==1 ? active.First() : active.Count+" selected";
                button.ToolTip=active.Count==0 ? all : String.Join(Environment.NewLine,active);
                button.Content=new TextBlock { Text=label+"   ▾", MaxWidth=138,TextTrimming=TextTrimming.CharacterEllipsis };
            };
            update(setFilter,selectedSets,"All sets");
            update(projectFilter,selectedProjects,"Select files");
            projectFilter.ToolTip+="\nSelect a file to load its sheets or views.";
        }
        void ShowColumns(FrameworkElement anchor,PlacementMode placement)
        {
            var menu=new ContextMenu { PlacementTarget=anchor, Placement=placement, MaxHeight=330 };
            foreach (var name in data.Keys.Where(CanAddColumn).OrderBy(n=>n))
            {
                string field=name;
                var entry=new MenuItem { Header=field, IsCheckable=true, IsChecked=extra.Contains(field),
                    StaysOpenOnClick=placement==PlacementMode.Top };
                entry.Click+=delegate { ToggleColumn(field); };
                menu.Items.Add(entry);
            }
            menu.IsOpen=true;
        }
        bool CanAddColumn(string name)
        {
            if (name=="Name" || (name=="Project" && data.Projects.Count>1)) return false;
            return sheets.IsChecked==true ? name!="Number" && name!="Size" && name!="Revision" && name!="Sheet Number" && name!="Sheet Name" :
                name!="Type" && name!="View Name" && name!="Number" && name!="Size" && name!="Revision";
        }
        void ToggleColumn(string name)
        {
            if (!CanAddColumn(name)) { note.Text="Choose a different parameter for this table."; return; }
            note.Text="";
            if (!extra.Remove(name)) extra.Add(name);
            Columns(); Filter();
        }
        void Columns()
        {
            grid.CommitEdit();
            foreach(var col in grid.Columns.Where(c=>c.Header==fileNameHeader)) col.Header=null;
            grid.Columns.Clear();
            var factory=new FrameworkElementFactory(typeof(SheetSelectionUi.RowCheckBox));
            factory.SetValue(TagProperty,"Included");
            factory.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
            factory.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
            factory.SetBinding(CheckBox.IsCheckedProperty,new Binding("Included"){ Mode=BindingMode.OneWay });
            includeAll=new CheckBox { ToolTip="Select or clear all visible rows",Margin=new Thickness(9,0,0,0),VerticalAlignment=VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(includeAll,"Select all visible");
            includeAll.Click+=delegate { Mark(!grid.Items.Cast<TDItem>().All(i=>i.Included)); };
            grid.Columns.Add(new DataGridTemplateColumn { Header=includeAll, Width=46, MinWidth=45, CellTemplate=new DataTemplate { VisualTree=factory }, SortMemberPath="Included" });
            if (data.Projects.Count>1) grid.Columns.Add(Column("File","Project",148));
            bool sheet=sheets.IsChecked==true;
            grid.Columns.Add(Column(sheet?"Sheet Number":"View Type",sheet?"Number":"Kind",142));
            grid.Columns.Add(Column(sheet?"Sheet Name":"View Name","Name",316));
            if (sheet)
            {
                grid.Columns.Add(Column("Revision","Revision",100));
                grid.Columns.Add(Column("Size","Size",108));
            }
            foreach (var name in extra.Where(CanAddColumn))
            {
                var col=Column(name,"["+name.Replace("^","^^").Replace("]","^]").Replace(",","^,")+"]",158);
                grid.Columns.Add(col);
            }
            grid.Columns.Add(new DataGridTextColumn { Header=fileNameHeader, MinWidth=170, Binding=new Binding("FileName"){ UpdateSourceTrigger=UpdateSourceTrigger.LostFocus }, Width=300 });
        }
        void Rename()
        {
            if (loading) return;
            // Only format names when displayed, searched or exported.
            string before=prefix.Text, rule=pattern.Text, after=suffix.Text;
            naming=item=>TDPlan.FileName(before,rule,after,item);
            foreach (var item in data.Rows) item.SetNaming(naming);
        }
        void Filter()
        {
            if (loading) return;
            var q=search.Text.Trim();
            var rows=data.Rows.Where(r=>r.Sheet==(sheets.IsChecked==true) &&
                (r.Sheet || viewType.SelectedIndex<=0 || r.Kind==(string)viewType.SelectedItem) &&
                (data.Projects.Count<=1 || selectedProjects.Contains(r.Project)) &&
                (selectedSets.Count==0 || r.Sets.Any(selectedSets.Contains)) &&
                (picked.IsChecked!=true || r.Included) && (opened.IsChecked!=true || r.Open) &&
                (q.Length==0 || new[]{r.Project,r.Name,r.Number,r.FileName,r.Kind,r.Size,r.Revision}.Concat(extra.Select(r.Get))
                    .Any(x=>x!=null && x.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)))
                    .OrderBy(r=>r.Project).ThenBy(r=>r.Number).ThenBy(r=>r.Name).ToList();
            grid.ItemsSource=rows;
            empty.Text=selectedProjects.Count==0 && data.Projects.Count>1 ?
                "Choose a project under Linked files." : "No matching views or sheets.";
            empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
            UpdateCount();
        }
        void UpdateCount()
        {
            if (loading) return;
            int checkedRows=grid.Items.Cast<TDItem>().Count(i=>i.Included);
            includeAll.IsEnabled=grid.Items.Count>0;
            includeAll.IsChecked=checkedRows==0 ? (bool?)false : checkedRows==grid.Items.Count ? (bool?)true : null;
            int sheetCount=data.Rows.Count(i=>i.Sheet && i.Included), viewCount=data.Rows.Count(i=>!i.Sheet && i.Included);
            count.Text=sheetCount+" sheet"+(sheetCount==1?"":"s")+"  /  "+viewCount+" view"+(viewCount==1?"":"s")+" selected    |    Total "+(sheetCount+viewCount);
            if (picked.IsChecked==true && grid.Items.Cast<TDItem>().Any(i=>!i.Included))
                Dispatcher.BeginInvoke(new Action(Filter),DispatcherPriority.Background);
        }
        void Mark(bool? value)
        {
            loading=true;
            try
            {
                foreach (var row in grid.Items.Cast<TDItem>().ToList()) row.Included=value??!row.Included;
            }
            finally { loading=false; }
            if (picked.IsChecked==true) Filter(); else UpdateCount();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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
        internal Action<TDJob,TDProfile> Run;
        internal Action<string> SaveSet;
        internal Action<TDProfile,DateTime,int> Schedule;
        internal Func<string> Due;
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
        readonly CheckBox opened = Check("Open only"), picked = Check("Selected only");
        readonly RadioButton sheets = new RadioButton { Content="Sheets", IsChecked=true }, views = new RadioButton { Content="Views" };
        readonly ComboBox projects, sets, viewType, key, profiles = Combo(new string[0],170);
        readonly DockPanel root = new DockPanel { Margin=new Thickness(14) };
        readonly WrapPanel top = Line();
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
                GridLinesVisibility=DataGridGridLinesVisibility.All, VerticalGridLinesBrush=Brushes.Gainsboro, HorizontalGridLinesBrush=Brushes.Gainsboro,
                Background=Brushes.White, RowHeight=29, ColumnHeaderHeight=32, BorderBrush=Brushes.LightSlateGray, EnableRowVirtualization=true };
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
        static CheckBox Check(string name,bool value=false) { return new CheckBox { Content=name, IsChecked=value }; }
        static Button ActionButton(string title, Action click, bool primary=false)
        {
            var b = new Button { Content=title, Padding=new Thickness(10,0,10,0), Height=29, MinWidth=30 };
            if (primary) { b.Background=Orange; b.Foreground=Brushes.White; }
            b.Click += delegate { try { click(); } catch (Exception ex) { MessageBox.Show(Window.GetWindow(b),ex.Message,Caption,MessageBoxButton.OK,MessageBoxImage.Warning); } };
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
            pages.Items.Add(new TabItem { Header=name, Padding=new Thickness(26,7,26,7), Content=content });
            content.Margin=new Thickness(10);
        }

        internal TDSheetWindow(TDData source)
        {
            data=source;
            Title=Caption;
            Width=Math.Min(SystemParameters.WorkArea.Width,1160);
            Height=Math.Min(SystemParameters.WorkArea.Height,680);
            MinWidth=750; MinHeight=475;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Background=new SolidColorBrush(Color.FromRgb(245,247,249));
            Content=root;
            projects=Combo(new[]{"All files"}.Concat(data.Projects),190);
            sets=Combo(new[]{"All sets"}.Concat(data.Rows.SelectMany(i=>i.Sets).Distinct().OrderBy(s=>s)),166);
            viewType=Combo(new[]{"All view types"}.Concat(data.Rows.Where(i=>!i.Sheet).Select(i=>i.Kind).Distinct().OrderBy(k=>k)),136);
            viewType.Visibility=Visibility.Collapsed;
            key=Combo(data.Keys.OrderBy(s=>s),172);
            key.SelectedItem="Number";
            var head=Label("TDSheet");
            head.FontSize=20; head.FontWeight=FontWeights.SemiBold;
            profiles.IsEditable=true;
            profiles.ToolTip="Enter a new profile name to save the current settings and selection.";
            RefreshProfiles();
            Add(top,head,Label("    Profile"),profiles,ActionButton("Load",LoadProfile),ActionButton("Save",SaveProfile),
                ActionButton("Delete",DeleteProfile),ActionButton("Import...",ImportProfile),ActionButton("Export profile...",ExportProfile));
            DockIn(root,top,Dock.Top);
            var bottom=new DockPanel { Margin=new Thickness(0,10,0,0) };
            back=ActionButton("Back",()=>pages.SelectedIndex--);
            next=ActionButton("Next",Next,true);
            back.MinWidth=next.MinWidth=86;
            next.Margin=new Thickness(8,0,0,0);
            DockIn(bottom,next,Dock.Right); DockIn(bottom,back,Dock.Right);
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
            search.ToolTip="Search any displayed field";
            DockIn(panel,Line(sheets,views,viewType,Label("View/Sheet Set"),sets,Label("Linked files"),projects,Label("Search"),search),Dock.Top);
            DockIn(panel,Line(Label("File name"),pattern,key,ActionButton("Insert",delegate
            {
                int at=pattern.CaretIndex;
                string token="{"+key.Text+"}";
                pattern.Text=pattern.Text.Insert(at,token); pattern.CaretIndex=at+token.Length;
            }),ActionButton("Toggle column",delegate
            {
                ToggleColumn(key.Text);
            }),ActionButton("Reset names",delegate
            {
                foreach (var r in grid.Items.Cast<TDItem>()) r.FileName=null;
            })),Dock.Top);
            var setName=Input("",132);
            setName.ToolTip="New Revit view/sheet set name";
            var save=ActionButton("Save set",delegate
            {
                string name=setName.Text.Trim();
                if (name=="" || sets.Items.Contains(name)) throw new InvalidOperationException("Enter a new set name.");
                if (MessageBox.Show(this,"Save the selected views and sheets as a new set in this Revit project?",Caption,
                    MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                data.SaveSet(name);
                sets.ItemsSource=sets.Items.Cast<string>().Concat(new[]{name}).ToArray();
                sets.SelectedItem=name;
                setName.Clear();
                Rename();
            });
            var actions=Line(ActionButton("Select all",()=>Mark(true)),ActionButton("Clear",()=>Mark(false)),
                ActionButton("Invert",()=>Mark(null)),ActionButton("Current view",delegate
                {
                    var active=data.Rows.FirstOrDefault(r=>r.Active);
                    if (active==null) { note.Text="The current view cannot be printed."; return; }
                    projects.SelectedIndex=sets.SelectedIndex=viewType.SelectedIndex=0; search.Clear(); picked.IsChecked=opened.IsChecked=false;
                    sheets.IsChecked=active.Sheet; views.IsChecked=!active.Sheet;
                    active.Included=true; Filter(); grid.ScrollIntoView(active);
                }),opened,picked,Label("New set"),setName,save);
            actions.Margin=new Thickness(0,9,0,0);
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
                var menu=new ContextMenu { PlacementTarget=header, Placement=PlacementMode.MousePoint };
                foreach (var name in data.Keys.Where(CanAddColumn).OrderBy(n=>n))
                {
                    string field=name;
                    var entry=new MenuItem { Header=field, IsCheckable=true, IsChecked=extra.Contains(field) };
                    entry.Click+=delegate { ToggleColumn(field); };
                    menu.Items.Add(entry);
                }
                menu.IsOpen=true;
                e.Handled=true;
            };
            sheets.Checked += delegate { viewType.Visibility=Visibility.Collapsed; Columns(); Filter(); };
            views.Checked += delegate { viewType.Visibility=Visibility.Visible; Columns(); Filter(); };
            viewType.SelectionChanged+=delegate { Filter(); };
            projects.SelectionChanged += delegate { Filter(); };
            sets.SelectionChanged += delegate { Filter(); };
            search.TextChanged += delegate { Filter(); };
            pattern.TextChanged += delegate { Rename(); };
            opened.Click += delegate { Filter(); };
            picked.Click += delegate { Filter(); };
            return panel;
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
            grid.Columns.Clear();
            var factory=new FrameworkElementFactory(typeof(SheetSelectionUi.RowCheckBox));
            factory.SetValue(TagProperty,"Included");
            factory.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
            factory.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
            factory.SetBinding(CheckBox.IsCheckedProperty,new Binding("Included"){ Mode=BindingMode.OneWay });
            grid.Columns.Add(new DataGridTemplateColumn { Header="Include", Width=69, CellTemplate=new DataTemplate { VisualTree=factory }, SortMemberPath="Included" });
            if (data.Projects.Count>1) grid.Columns.Add(Column("File","Project",148));
            bool sheet=sheets.IsChecked==true;
            grid.Columns.Add(Column(sheet?"Sheet Number":"View Type",sheet?"Number":"Kind",142));
            grid.Columns.Add(Column(sheet?"Sheet Name":"View Name","Name",255));
            if (sheet)
            {
                grid.Columns.Add(Column("Revision","Revision",100));
                grid.Columns.Add(Column("Size","Size",144));
            }
            foreach (var name in extra.Where(CanAddColumn))
            {
                var col=Column(name,"["+name.Replace("^","^^").Replace("]","^]").Replace(",","^,")+"]",158);
                grid.Columns.Add(col);
            }
            grid.Columns.Add(new DataGridTextColumn { Header="Custom File Name", Binding=new Binding("FileName"){ UpdateSourceTrigger=UpdateSourceTrigger.LostFocus }, Width=300 });
        }
        void Rename()
        {
            if (loading) return;
            foreach (var item in data.Rows)
            {
                item.Suggested=TDPlan.Clean(TDPlan.Expand(pattern.Text,item));
                item.Notify("FileName");
            }
        }
        void Filter()
        {
            if (loading) return;
            var q=search.Text.Trim();
            var rows=data.Rows.Where(r=>r.Sheet==(sheets.IsChecked==true) &&
                (r.Sheet || viewType.SelectedIndex<=0 || r.Kind==(string)viewType.SelectedItem) &&
                (projects.SelectedIndex<=0 || r.Project==(string)projects.SelectedItem) &&
                (sets.SelectedIndex<=0 || r.Sets.Contains((string)sets.SelectedItem)) &&
                (picked.IsChecked!=true || r.Included) && (opened.IsChecked!=true || r.Open) &&
                (q.Length==0 || new[]{r.Project,r.Name,r.Number,r.FileName,r.Kind,r.Size,r.Revision}.Concat(extra.Select(r.Get))
                    .Any(x=>x!=null && x.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)))
                    .OrderBy(r=>r.Project).ThenBy(r=>r.Number).ThenBy(r=>r.Name).ToList();
            grid.ItemsSource=rows;
            empty.Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
            UpdateCount();
        }
        void UpdateCount()
        {
            if (loading) return;
            count.Text=data.Rows.Count(i=>i.Sheet && i.Included)+" sheets   /   "+data.Rows.Count(i=>!i.Sheet && i.Included)+" views selected";
            if (picked.IsChecked==true && grid.Items.Cast<TDItem>().Any(i=>!i.Included))
                Dispatcher.BeginInvoke(new Action(Filter),DispatcherPriority.Background);
        }
        void Mark(bool? value)
        {
            loading=true;
            foreach (var row in grid.Items.Cast<TDItem>().ToList()) row.Included=value??!row.Included;
            loading=false;
            if (picked.IsChecked==true) Filter(); else UpdateCount();
        }
    }
}
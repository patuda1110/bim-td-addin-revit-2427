using System;
using System.Collections.Generic;
using System.Linq;
using BuiltInCategory = Autodesk.Revit.DB.BuiltInCategory;
using ElementId = Autodesk.Revit.DB.ElementId;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed class AnnotationOverlapWindow : RevitToolWindow
    {
        static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        readonly DataGrid table = new DataGrid {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow, RowHeight = 28, ColumnHeaderHeight = 31,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, BorderThickness = new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        readonly TextBlock summary = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold };
        readonly TextBlock details = Notice();
        readonly TextBlock status = Notice();
        readonly TextBlock empty = new TextBlock {
            Text = "Select Scan to find overlaps.", HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray, Margin = new Thickness(12), IsHitTestVisible = false
        };
        readonly ComboBox scope = AnnotationScanControls.ScopePicker();
        readonly Button scanButton = AnnotationScanControls.ScanButton();
        readonly Button addPair = ActionButton("Annotation Pair");
        readonly Button savePairs=ActionButton("Save Pair Set");
        readonly Button loadPairs=ActionButton("Load Pair Set");
        readonly ComboBox pairName=new ComboBox { IsEditable=true,Width=152,Height=30,VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="Type a new name or choose a saved pair set.",Margin=new Thickness(0,0,8,0) };
        readonly TagSheetSetStore pairStore;
        readonly StackPanel pairRows = new StackPanel();
        readonly IList<SheetViewSearchChoice<AnnotationOverlapType>> annotationChoices;
        readonly Button openSheet = ActionButton("Go to Sheet");
        readonly Button openView = ActionButton("Go to View");
        readonly Action<AnnotationOverlapFinding, bool> navigate;
        DataGridLength[] resultWidths;
        bool working;

        internal ElementId ActiveViewId { get; private set; }
        internal AnnotationOverlapFinding SelectedFinding { get { return table.SelectedItem as AnnotationOverlapFinding; } }

        internal AnnotationOverlapWindow(IList<AnnotationOverlapType> annotationTypes,
            Action<AnnotationScanScope, AnnotationOverlapPairs> scan, Action<AnnotationOverlapFinding, bool> go,
            Action<AnnotationOverlapFinding> trackSelection, TagSheetSetStore store=null, Func<bool> confirmProject=null)
        {
            navigate = go;
            pairStore=store ?? new TagSheetSetStore(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BIM TD","AnnotationPairs.json"));
            annotationChoices = annotationTypes.Select(type => new SheetViewSearchChoice<AnnotationOverlapType>(type, type.Name)).ToArray();
            Title = "bimTD - Annotation Overlaps";
            Width = 1110;
            Height = 550;
            MinWidth = 660;
            MinHeight = 445;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var layout = new DockPanel { Margin = new Thickness(18) };
            Content = layout;
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            summary.Text = "Annotation Overlaps";
            heading.Children.Add(summary);
            heading.Children.Add(details);
            heading.Children.Add(status);
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);

            var scanControls = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
            scanControls.Children.Add(scope);
            scanControls.Children.Add(scanButton);
            heading.Children.Insert(1, scanControls);

            var pairLabel = new StackPanel { Orientation = Orientation.Horizontal };
            pairLabel.Children.Add(new TextBlock { Text = "+", FontSize = 16, Margin = new Thickness(0, 0, 6, 0),
                Foreground = Accent, VerticalAlignment = VerticalAlignment.Center });
            pairLabel.Children.Add(new TextBlock { Text = "Annotation Pair", VerticalAlignment = VerticalAlignment.Center });
            addPair.Content = pairLabel;
            addPair.Margin = new Thickness(12, 0, 0, 0);
            addPair.ToolTip = "Add an annotation pair";
            AutomationProperties.SetName(addPair, "Add annotation pair");
            addPair.Click += (sender, args) => AddPair(null);
            scanControls.Children.Add(addPair);
            var presets=new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
            presets.Children.Add(new TextBlock {Text="Pair set", VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,6,0)});
            AutomationProperties.SetName(pairName,"Pair set name");
            presets.Children.Add(pairName);
            presets.Children.Add(savePairs);
            presets.Children.Add(loadPairs);
            scanControls.Children.Add(presets);
            var warning=Notice();
            warning.Foreground=Accent;
            warning.Text="Entire Project may take a while. For faster scans, use Current Sheet or Current View.";
            warning.TextWrapping=TextWrapping.Wrap;
            scope.SelectionChanged+=(s,e)=>warning.Visibility=scope.SelectedIndex==(int)AnnotationScanScope.EntireProject
                ? Visibility.Visible : Visibility.Collapsed;
            heading.Children.Insert(2,warning);
            savePairs.Click+=(s,e)=>EditSet(true);
            loadPairs.Click+=(s,e)=>EditSet(false);
            try { RefreshSets(); } catch(Exception error) { SetStatus(error.Message,true); }
            heading.Children.Insert(3, new ScrollViewer { MaxHeight = 110, Content = pairRows,
                Margin = new Thickness(0, 0, 0, 3), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            var textCategory = ((long)BuiltInCategory.OST_TextNotes).ToString(System.Globalization.CultureInfo.InvariantCulture);
            AddPair(annotationTypes.FirstOrDefault(type => type.SetKey == textCategory) ?? annotationTypes.FirstOrDefault());

            var close = ActionButton("Close");
            close.Margin = new Thickness(0);
            openSheet.ToolTip = "Open the sheet at this overlap.";
            openView.ToolTip = "Open the view and select the overlapping annotations.";
            var actions = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            DockPanel.SetDock(close, Dock.Right);
            actions.Children.Add(close);
            actions.Children.Add(openSheet);
            actions.Children.Add(openView);
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);

            AddColumn("Sheet No.", "SheetNumber", 92);
            AddColumn("Sheet Name", "SheetName", 168);
            AddColumn("View Name", "ViewName", 168);
            AddColumn("Annotation A", "AnnotationA", 228);
            AddColumn("Annotation B", "AnnotationB", 228);
            AddColumn("Element IDs", "ElementIds", 136);
            RevitTableLayout.Apply(table);
            UseEmptyWidths(true);
            var results = new Grid();
            results.Children.Add(table);
            results.Children.Add(empty);
            layout.Children.Add(new Border {
                Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(215, 219, 224)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = results
            });

            scanButton.Click += (sender, args) =>
            {
                var target=(AnnotationScanScope)scope.SelectedIndex;
                if (!AnnotationScanControls.ConfirmScope(this,target,confirmProject)) return;
                var pairs = new AnnotationOverlapPairs();
                foreach (var row in pairRows.Children.OfType<OverlapPairRow>())
                {
                    var first = row.First.Choice;
                    var second = row.Second.Choice;
                    if (first == null || second == null) return;
                    pairs.Add(first.Value, second.Value);
                }
                scan(target,pairs);
            };
            openSheet.Click += (sender, args) => Navigate(true);
            openView.Click += (sender, args) => Navigate(false);
            close.Click += (sender, args) => Close();
            table.SelectionChanged += (sender, args) => UpdateActions();
            RevitTableLayout.EnableClickAwaySelection(this, table, () => trackSelection(SelectedFinding));
            PreviewKeyDown += (sender, args) => {
                if (args.Key != Key.Escape) return;
                args.Handled = true;
                if (pairRows.Children.OfType<OverlapPairRow>().SelectMany(row => new[] { row.First, row.Second })
                    .Any(picker => (picker.IsDropDownOpen || picker.IsKeyboardFocusWithin) && picker.CancelSearch()))
                    return;
                Close();
            };
            UpdateActions();
        }

        internal void ShowResults(AnnotationOverlapScan results)
        {
            int count = results.Findings.Count;
            summary.Text = count == 0
                ? string.Format("Checked {0:N0} {1}", results.ViewsChecked, results.ViewsChecked == 1 ? "view" : "views")
                : string.Format("{0:N0} {1} | {2:N0} {3} checked", count, count == 1 ? "overlap" : "overlaps",
                    results.ViewsChecked, results.ViewsChecked == 1 ? "view" : "views");
            var notes = new List<string>();
            if (results.EstimatedPairs > 0)
                notes.Add(string.Format("Estimated annotation bounds in {0:N0} {1}.",
                    results.EstimatedPairs, results.EstimatedPairs == 1 ? "result" : "results"));
            if (results.Unreadable > 0)
                notes.Add(string.Format("Revit could not read {0:N0} {1}.",
                    results.Unreadable, results.Unreadable == 1 ? "annotation" : "annotations"));
            details.Text = string.Join("  ", notes);
            details.Visibility = notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            empty.Text = "No annotation overlaps found.";
            empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            table.ItemsSource = results.Findings;
            UseEmptyWidths(count == 0);
            RevitTableLayout.ClearSelection(table);
            SetStatus(null, false);
            UpdateActions();
        }

        internal void SetBusy(bool busy)
        {
            working = busy;
            UpdateActions();
        }

        internal void SetActiveView(ElementId viewId)
        {
            if (ActiveViewId == viewId) return;
            ActiveViewId = viewId;
            UpdateActions();
        }

        internal void SetStatus(string text, bool error)
        {
            status.Text = text ?? string.Empty;
            status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            status.Foreground = error ? Brushes.Firebrick : Brushes.DimGray;
        }

        void UpdateActions()
        {
            var finding = SelectedFinding;
            scope.IsEnabled = addPair.IsEnabled = pairRows.IsEnabled = !working;
            scanButton.IsEnabled = !working && pairRows.Children.OfType<OverlapPairRow>()
                .All(row => row.First.Choice != null && row.Second.Choice != null);
            savePairs.IsEnabled=scanButton.IsEnabled;
            loadPairs.IsEnabled=!working && pairName.Items.Count>0;
            pairName.IsEnabled=!working;
            openSheet.IsEnabled = !working && finding != null && finding.HasSheet && finding.SheetId != ActiveViewId;
            openView.IsEnabled = !working && finding != null && finding.CanOpenView && finding.ViewId != ActiveViewId;
        }

        void Navigate(bool sheet)
        {
            var finding = SelectedFinding;
            if (finding == null || !(sheet ? openSheet : openView).IsEnabled) return;
            navigate(finding, sheet);
        }

        void RefreshSets()
        {
            pairName.ItemsSource=pairStore.Load().Keys.OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        void EditSet(bool save)
        {
            try
            {
                string name=pairName.Text.Trim();
                if (name.Length==0) throw new InvalidOperationException(save ? "Enter a name for this pair set." : "Choose a saved pair set.");
                var sets=pairStore.Load();
                if (save)
                {
                    if (sets.ContainsKey(name) && MessageBox.Show(this,"Replace the saved pairs in "+name+"?",
                        Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                    var keys=pairRows.Children.OfType<OverlapPairRow>().SelectMany(row=>new[]{
                        row.First.Choice.Value.SetKey,row.Second.Choice.Value.SetKey}).ToArray();
                    pairStore.Save(name,keys);
                    RefreshSets();
                    pairName.Text=name;
                    UpdateActions();
                    SetStatus("Saved "+name+" on this computer.",false);
                    return;
                }
                string[] ids;
                if (!sets.TryGetValue(name,out ids) || ids.Length==0 || ids.Length%2!=0)
                    throw new InvalidOperationException("Choose a valid saved pair set.");
                var choices=annotationChoices.ToDictionary(item=>item.Value.SetKey,item=>item.Value);
                if (ids.Any(id=>id==null || !choices.ContainsKey(id)))
                    throw new InvalidOperationException("A category in this set is unavailable in this project. Current pairs were kept.");
                pairRows.Children.Clear();
                for (int i=0;i<ids.Length;i+=2) AddPair(choices[ids[i]],choices[ids[i+1]]);
                table.ItemsSource=null;
                summary.Text="Annotation Overlaps";
                details.Visibility=Visibility.Collapsed;
                empty.Text="Select Scan to find overlaps.";
                empty.Visibility=Visibility.Visible;
                UseEmptyWidths(true);
                SetStatus("Loaded "+name+". Click Scan to check these pairs.",false);
            }
            catch (Exception error) { SetStatus(error.Message,true); }
        }

        void AddPair(AnnotationOverlapType initial,AnnotationOverlapType second=null)
        {
            var row = new OverlapPairRow(annotationChoices, initial,second ?? initial);
            pairRows.Children.Add(row);
            row.First.SelectionChanged += (sender, args) => UpdateActions();
            row.Second.SelectionChanged += (sender, args) => UpdateActions();
            row.Remove.Click += (sender, args) =>
            {
                pairRows.Children.Remove(row);
                UpdatePairActions();
            };
            UpdatePairActions();
        }

        void UpdatePairActions()
        {
            foreach (var row in pairRows.Children.OfType<OverlapPairRow>())
                row.Remove.IsEnabled = pairRows.Children.Count > 1;
            UpdateActions();
        }

        sealed class OverlapPairRow : StackPanel
        {
            internal readonly SheetViewSearchCombo<AnnotationOverlapType> First;
            internal readonly SheetViewSearchCombo<AnnotationOverlapType> Second;
            internal readonly Button Remove;

            internal OverlapPairRow(IList<SheetViewSearchChoice<AnnotationOverlapType>> types, AnnotationOverlapType initial, AnnotationOverlapType second)
            {
                Orientation = Orientation.Horizontal;
                Margin = new Thickness(0, 4, 0, 0);
                First = TypePicker(types, initial, "First annotation type");
                Second = TypePicker(types, second, "Second annotation type");
                var minus = new System.Windows.Shapes.Rectangle { Width = 10, Height = 2, Fill = Accent };
                var minusStyle = new Style(typeof(System.Windows.Shapes.Rectangle));
                var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
                disabled.Setters.Add(new Setter(OpacityProperty, 0.4));
                minusStyle.Triggers.Add(disabled);
                minus.Style = minusStyle;
                Remove = RevitButtonLayout.Center(new Button { Content = minus, Width = 28, MinHeight = 25,
                    Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(0), ToolTip = "Remove this annotation pair" });
                AutomationProperties.SetName(Remove, "Remove annotation pair");
                Children.Add(First);
                Children.Add(new TextBlock { Text = "with", Margin = new Thickness(8, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center });
                Children.Add(Second);
                Children.Add(Remove);
            }

            static SheetViewSearchCombo<AnnotationOverlapType> TypePicker(
                IList<SheetViewSearchChoice<AnnotationOverlapType>> types, AnnotationOverlapType initial, string label)
            {
                var lastChoice = types.FirstOrDefault(choice => choice.Value == initial);
                var picker = new SheetViewSearchCombo<AnnotationOverlapType>(types) {
                    SelectedItem = lastChoice, RestoreChoice = () => lastChoice, Width = 205, MinHeight = 25
                };
                picker.SelectionChanged += (sender, args) =>
                {
                    if (picker.Choice != null) lastChoice = picker.Choice;
                };
                AutomationProperties.SetName(picker, label);
                return picker;
            }
        }

        void AddColumn(string header, string field, double width)
        {
            table.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(field), Width = width });
        }

        void UseEmptyWidths(bool isEmpty)
        {
            // An empty WPF table has no horizontal scroll extent. Fit the headings and
            // preserve the result widths to restore when there are rows again.
            if (isEmpty == (resultWidths != null)) return;
            int count = table.Columns.Count - 1;
            if (isEmpty)
            {
                resultWidths = new DataGridLength[count];
                for (int index = 0; index < count; index++)
                {
                    resultWidths[index] = table.Columns[index].Width;
                    table.Columns[index].Width = DataGridLength.SizeToHeader;
                }
            }
            else
            {
                for (int index = 0; index < count; index++)
                    table.Columns[index].Width = resultWidths[index];
                resultWidths = null;
            }
            RevitTableLayout.RefreshWidths(table);
        }

        static TextBlock Notice()
        {
            return new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray,
                Margin = new Thickness(0, 5, 0, 0), Visibility = Visibility.Collapsed };
        }

        static Button ActionButton(string title)
        {
            return RevitButtonLayout.Center(new Button { Content = title, MinWidth = 86, Padding = new Thickness(11, 6, 11, 6),
                Margin = new Thickness(0, 0, 8, 0) });
        }
    }
}

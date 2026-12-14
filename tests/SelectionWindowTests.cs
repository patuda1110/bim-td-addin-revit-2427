using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BimTd.Revit;

internal static class SelectionWindowTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr window);
    sealed class TestInputSource : PresentationSource
    {
        public override Visual RootVisual { get; set; }
        public override bool IsDisposed { get { return false; } }
        protected override CompositionTarget GetCompositionTargetCore() { return null; }
    }
    static int failures, tests;
    static readonly List<SelectionWindow> windows = new List<SelectionWindow>();
    static readonly string presetRoot = Path.Combine(Path.GetTempPath(), "btd-preset-ui-" + Guid.NewGuid().ToString("N"));
    static readonly SelectionField category = new SelectionField { Key = "category", Label = "Category", Kind = SelectionFieldKind.Choice };
    static readonly SelectionField type = new SelectionField { Key = "material", Label = "Material", Kind = SelectionFieldKind.Choice };
    static readonly SelectionField length = new SelectionField { Key = "length", Label = "Length", UnitHint = "mm", Kind = SelectionFieldKind.Number };
    static readonly SelectionField comments = new SelectionField { Key = "comments", Label = "Comments", Kind = SelectionFieldKind.Text };
    static readonly SelectionField elementName = new SelectionField { Key = "name", Label = "Name", Kind = SelectionFieldKind.Text };
    static readonly SelectionField family = new SelectionField { Key = "family", Label = "Family", Kind = SelectionFieldKind.Choice };
    static SelectionValue Value(string key, string text, double? number) { return new SelectionValue { Key = key, Text = text, Number = number, HasValue = true }; }
    static SelectionRecord Record(string id, string categoryKey, string categoryText, string typeKey, string typeText, double size, string comment)
    {
        string name = id == "wall1" ? "Wall A" : id == "wall2" ? "Wall B" : id == "wall3" ? "Wall C" : "Door D";
        var values = new Dictionary<string, SelectionValue> {
            { "category", Value(categoryKey, categoryText, null) }, { "material", Value(typeKey, typeText, null) },
            { "length", Value("n:" + size, size.ToString(CultureInfo.InvariantCulture), size) }, { "comments", Value("s:" + comment, comment, null) },
            { "name", Value(name, name, null) }
        };
        return new SelectionRecord(id, categoryText + " | " + name, key => values.ContainsKey(key) ? values[key] : null);
    }
    static IList<SelectionRecord> Records()
    {
        return new[] {
            Record("wall1", "walls", "Walls", "wall100", "Basic Wall: 100", 4200, "Exterior wall"),
            Record("wall2", "walls", "Walls", "wall100", "Basic Wall: 100", 2800, "Interior wall"),
            Record("wall3", "walls", "Walls", "wall200", "Basic Wall: 200", 6000, "Exterior wall"),
            Record("door1", "doors", "Doors", "door900", "Single Door: 900", 900, "Entry")
        };
    }
    static IList<SelectionField> Fields(IList<SelectionRecord> candidates)
    {
        var result = new List<SelectionField> { category, type, comments, elementName };
        if (candidates.Any(r => r.Get("category").Key == "walls")) result.Add(length);
        return result;
    }
    static bool Parse(SelectionField field, string text, out double value, out string error)
    {
        bool valid = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
        error = valid ? null : "Enter a finite number.";
        return valid;
    }
    static SelectionWindow Window(params SelectionRule[] rules)
    {
        var window = new SelectionWindow(Records(), Fields, Parse, current => Records(), rules, false, () => null,
            new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model");
        windows.Add(window); window.ShowEditor(); Recalculate(window); return window;
    }
    static object Member(object owner, string name)
    {
        return owner.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(owner);
    }
    static object Row(SelectionWindow window, int index) { return ((IList)Member(window, "rows"))[index]; }
    static T Control<T>(object row, string name) { return (T)Member(row, name); }
    static void Recalculate(SelectionWindow window) { typeof(SelectionWindow).GetMethod("Recalculate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(window, null); }
    static Button Select(SelectionWindow window) { return (Button)Member(window, "select"); }
    static string ActionLabel(Button button)
    {
        var content = button.Content as StackPanel;
        Check(content != null && content.Children.Count == 2 && content.Children[0] is Image && content.Children[1] is TextBlock,
            "The action should show its icon to the left of its label.");
        return ((TextBlock)content.Children[1]).Text;
    }
    static SelectionRule Rule(string field, string choice) { return new SelectionRule { FieldKey = field, ChoiceKey = choice }; }
    static IList<SelectionRecord> CategoryCatalog()
    {
        return new[] { new SelectionRecord("category:walls", "Walls", key => key == "category" ? Value("walls", "Walls", null) : null),
            new SelectionRecord("category:doors", "Doors", key => key == "category" ? Value("doors", "Doors", null) : null) };
    }
    static IList<SelectionRecord> HierarchyRecords(string categoryKey)
    {
        return Records().Where(record => record.Get("category").Key == categoryKey).Select(record =>
            new SelectionRecord(record.Id, record.Label, key => key == "family" ? Value(categoryKey == "walls" ? "basic" : "single", categoryKey == "walls" ? "Basic Wall" : "Single Door", null) : record.Get(key))).ToList();
    }
    static IList<SelectionField> HierarchyFields(IList<SelectionRecord> input)
    {
        if (input.Any(record => record.Id.StartsWith("category:", StringComparison.Ordinal))) throw new Exception("Root queried instance fields.");
        var fields = Fields(input).ToList(); fields.Insert(1, family); return fields;
    }
    static SelectionWindow HierarchyWindow(Action nativeRead, params SelectionRule[] rules)
    {
        var window = new SelectionWindow(CategoryCatalog(), HierarchyFields, Parse, current => CategoryCatalog(), rules, false, () => null,
            new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model", null,
            (current, categoryKey) => { nativeRead(); return HierarchyRecords(categoryKey); });
        windows.Add(window); window.ShowEditor(); Recalculate(window); return window;
    }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static string SelectedIds(SelectionWindow window) { return window.SelectedRecords == null ? "<pending>" : string.Join(",", window.SelectedRecords.Select(r => r.Id)); }
    static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T) yield return (T)node;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (T item in Descendants<T>(VisualTreeHelper.GetChild(node, i))) yield return item;
    }
    static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    static void Test(string name, Action action)
    {
        tests++;
        try { action(); Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex.GetBaseException().Message); }
        finally { foreach (var window in windows) {
            ((DispatcherTimer)Member(window, "debounce")).Stop();
            var savedTimerField = typeof(SelectionWindow).GetField("savedSearchTimer", BindingFlags.Instance | BindingFlags.NonPublic);
            if (savedTimerField != null) ((DispatcherTimer)savedTimerField.GetValue(window)).Stop();
        } }
    }
    [STAThread]
    static int Main(string[] args)
    {
        Test("Elements opens with saved-filter browser before creating filters", delegate {
            var window = new SelectionWindow(CategoryCatalog(), HierarchyFields, Parse, current => CategoryCatalog(), new List<SelectionRule>(), false, () => null,
                new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model", null, (current, key) => HierarchyRecords(key));
            windows.Add(window);
            Check(((Button)Member(window, "saveFilter")).Visibility != Visibility.Visible, "Save Filter appears before Create Filter.");
            Check(((Grid)Member(window, "editorView")).Visibility == Visibility.Collapsed && ((Grid)Member(window, "previewView")).Visibility == Visibility.Visible, "Filter editor is shown on launch.");
            var notice = (DockPanel)Member(window, "emptySavedFiltersNotice");
            Check(notice.Visibility == Visibility.Visible && notice.Children[0] is Image
                && ((TextBlock)notice.Children[1]).Text == "No saved filters to load.", "An empty saved list did not explain why it cannot load.");
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(1240, 680));
            content.Arrange(new Rect(0, 0, 1240, 680));
            content.UpdateLayout();
            var dropdown = (ComboBox)Member(window, "savedFilters");
            Check(Descendants<Button>(content).Any(button => object.Equals(button.Content, "+ New Filter") && button.Visibility == Visibility.Visible), "Landing page has no + New Filter.");
            var dropdownBottom = dropdown.TranslatePoint(new Point(0, dropdown.ActualHeight), content);
            var noticeTop = notice.TranslatePoint(new Point(), content);
            Check(Math.Abs(noticeTop.X - dropdownBottom.X) < 0.5 && noticeTop.Y >= dropdownBottom.Y
                && noticeTop.Y - dropdownBottom.Y <= 8, "The empty notice must align with the dropdown's left edge and sit directly below it.");
            var title = (TextBlock)Member(window, "previewTitle");
            var table = (DataGrid)Member(window, "previewRules");
            double previewGap = table.TranslatePoint(new Point(), content).Y
                - title.TranslatePoint(new Point(0, title.ActualHeight), content).Y;
            Check(previewGap >= 0 && previewGap <= 8, "An empty preview hint leaves extra space between the title and the table.");
            Click((Button)Member(window, "createFilter"));
            Check(((Grid)Member(window, "editorView")).Visibility == Visibility.Visible && ((Grid)Member(window, "savedFilterBar")).Visibility == Visibility.Collapsed, "Create Filter did not replace landing controls with the editor.");
            Check(((Button)Member(window, "saveFilter")).Visibility == Visibility.Visible && window.Rules.Count == 1, "New filter does not show editor actions and a clean first row.");
            Check(((TextBlock)Member(window, "pageTitle")).Text == "New Filter" && ActionLabel((Button)Member(window, "saveFilter")) == "Create Filter", "New filter does not clearly show create mode.");
            var status = (TextBlock)Member(window, "status");
            Check(status.Visibility == Visibility.Visible && status.Text == "Row 1: Choose a value.",
                "The editor should show the Row 1 message when the Category value is empty.");
            Check(((Button)Member(window, "backToSaved")).Content.ToString() == "\u2190 Back", "New filter editor has no explicit Back.");
        });
        Test("Edit names the selected filter and Update changes only that filter", delegate {
            var store = new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N")));
            store.Save(new SelectionPreset { Name = "Exterior", ContextId = "test-model", Rules = new List<SelectionPresetRule> {
                new SelectionPresetRule { FieldKey = "category", ChoiceKey = "walls", Comparison = 0 },
                new SelectionPresetRule { FieldKey = "comments", Text = "Exterior", Comparison = (int)SelectionComparison.Contains } } });
            var window = new SelectionWindow(CategoryCatalog(), HierarchyFields, Parse, current => CategoryCatalog(), new List<SelectionRule>(), false, () => null,
                store, "test-model", null, (current, key) => HierarchyRecords(key));
            windows.Add(window);
            RenderWindow(window, Path.Combine(Path.GetDirectoryName(args[0]), "elements-saved-browser.png"));
            var choiceHint = (TextBlock)Member(window, "savedFilterChoiceHint");
            Check(choiceHint.Visibility == Visibility.Visible && choiceHint.Text == "Choose a saved filter for your task.",
                "An unselected saved list should prompt the user to choose a filter.");
            var saved = (ComboBox)Member(window, "savedFilters"); saved.SelectedIndex = 0;
            Check(choiceHint.Visibility == Visibility.Collapsed, "The choice hint remains after a filter is selected.");
            saved.ApplyTemplate();
            var savedInput = (TextBox)saved.Template.FindName("PART_EditableTextBox", saved);
            var previewTitle = (TextBlock)Member(window, "previewTitle");
            Check(((SolidColorBrush)savedInput.Foreground).Color == Color.FromRgb(198, 90, 17)
                && ((SolidColorBrush)previewTitle.Foreground).Color == Color.FromRgb(198, 90, 17),
                "The selected saved filter name is not highlighted in both places.");
            Check(((DockPanel)Member(window, "emptySavedFiltersNotice")).Visibility == Visibility.Collapsed, "A populated saved list shows the empty notice.");
            var preview = (DataGrid)Member(window, "previewRules");
            Check(preview.Items.Count == 2 && window.Rules[1].Text == "Exterior", "Selecting a preset did not preview its ordered conditions.");
            Check(((TextBlock)Member(window, "availableCount")).Text == "Available: -" && !Select(window).IsEnabled, "Preview ran the selection before Run.");
            RenderWindow(window, Path.Combine(Path.GetDirectoryName(args[0]), "elements-saved-preview.png"));
            var comparisonCells = Descendants<DataGridCell>(preview).Where(cell => cell.Column == preview.Columns[2]).ToList();
            Check(comparisonCells.Any(cell => !cell.IsEnabled && cell.Background is SolidColorBrush && ((SolidColorBrush)cell.Background).Color == Color.FromRgb(233,236,239)), "Category Comparison is not visibly gray and disabled.");
            Check(comparisonCells.Any(cell => cell.IsEnabled), "Text-rule comparison is incorrectly disabled.");
            Click((Button)Member(window, "loadFilter"));
            Check(SelectedIds(window) == "wall1,wall3" && Select(window).IsEnabled, "Run did not populate Available from saved conditions.");
            Click((Button)Member(window, "editFilter"));
            Check(((Grid)Member(window, "editorView")).Visibility == Visibility.Visible && window.Rules.Count == 2, "Edit did not open existing rules directly.");
            Check(((Button)Member(window, "backToSaved")).Content.ToString() == "\u2190 Back", "Saved-filter editor has no explicit Back.");
            var editTitle = (TextBlock)Member(window, "pageTitle");
            Check(editTitle.Text == "Edit Filter: Exterior", "Edit title does not identify the saved filter.");
            var editName = (System.Windows.Documents.Run)editTitle.Inlines.LastInline;
            Check(editName.Text == "Exterior" && ((SolidColorBrush)editName.Foreground).Color == Color.FromRgb(198, 90, 17),
                "The saved filter name is not highlighted in orange.");
            var update = (Button)Member(window, "saveFilter");
            Check(ActionLabel(update) == "Update Filter", "Edit mode does not show Update Filter.");
            Control<TextBox>(Row(window, 1), "input").Text = "Interior"; Recalculate(window);
            Click((Button)Member(window, "backToSaved"));
            Check(store.Load("test-model").Single().Rules[1].Text == "Exterior", "Back saved a draft.");
            Click((Button)Member(window, "editFilter"));
            Control<TextBox>(Row(window, 1), "input").Text = "Interior"; Recalculate(window);
            RenderWindow(window, Path.Combine(Path.GetDirectoryName(args[0]), "elements-filter-editor.png"));
            Click(update);
            var updated = store.Load("test-model").Single();
            Check(updated.Name == "Exterior" && updated.Rules[1].Text == "Interior", "Update did not persist the existing filter by name.");
            Check(((TextBlock)Member(window, "pageTitle")).Text == "Elements", "Update did not return to Elements.");
            Check(((TextBlock)Member(window, "availableCount")).Text == "Available: -" && preview.Items.Count == 2, "Back to saved filters lost preview or exposed stale results.");
            Click((Button)Member(window, "loadFilter"));
            Check(SelectedIds(window) == "wall2", "Updated filter did not run its edited conditions.");
            Check(window.DeletePreset((SelectionPreset)saved.SelectedItem), "Explicit saved-filter deletion failed.");
            Check(store.Load("test-model").Count == 0 && !Select(window).IsEnabled && preview.Items.Count == 0, "Deleting the updated filter retained stale results.");
            Check(((DockPanel)Member(window, "emptySavedFiltersNotice")).Visibility == Visibility.Visible, "Deleting the last saved filter did not show the empty notice.");
            Check(choiceHint.Visibility == Visibility.Collapsed, "An empty saved list should show only the empty notice.");
            Click((Button)Member(window, "createFilter"));
            Check(((TextBlock)Member(window, "pageTitle")).Text == "New Filter" && ActionLabel(update) == "Create Filter", "New filter inherited the previous edit target.");
        });
        Test("Undo and Ctrl+Z restore deleted saved filters in reverse order", delegate {
            var store = new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N")));
            foreach (var name in new[] { "First", "Second" })
                store.Save(new SelectionPreset { Name = name, ContextId = "test-model", CurrentViewOnly = name == "First",
                    Rules = new List<SelectionPresetRule> { new SelectionPresetRule { FieldKey = "category", ChoiceKey = "walls" } } });
            var window = new SelectionWindow(CategoryCatalog(), HierarchyFields, Parse, current => CategoryCatalog(), null, false, () => null,
                store, "test-model", null, (current, key) => HierarchyRecords(key));
            windows.Add(window);
            var undo = (Button)Member(window, "undoFilterDelete");
            var saved = (ComboBox)Member(window, "savedFilters");
            Check(!undo.IsEnabled, "Undo is enabled without a successful deletion.");
            saved.SelectedIndex = 0;
            Check(window.DeletePreset((SelectionPreset)saved.SelectedItem) && undo.IsEnabled, "Deleting First did not enable Undo.");
            saved.SelectedIndex = 0;
            Check(window.DeletePreset((SelectionPreset)saved.SelectedItem) && store.Load("test-model").Count == 0, "Deleting Second did not empty the list.");
            Check(!window.HandleSavedFilterUndoShortcut(System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control, true),
                "Ctrl+Z took over text editing.");
            Click(undo);
            Check(store.Load("test-model").Single().Name == "Second" && saved.Text == "Second", "Undo did not restore and select the last deleted filter.");
            Check(window.HandleSavedFilterUndoShortcut(System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control, false), "Ctrl+Z did not undo the previous deletion.");
            var first = store.Load("test-model").Single(preset => preset.Name == "First");
            Check(first.CurrentViewOnly && first.Rules.Single().ChoiceKey == "walls" && saved.Text == "First" && !Select(window).IsEnabled && !undo.IsEnabled,
                "Undo lost the saved filter's scope or rule or left stale results.");
            Check(window.DeletePreset(first), "Could not prepare a name conflict.");
            store.Save(new SelectionPreset { Name = "First", ContextId = "test-model",
                Rules = new List<SelectionPresetRule> { new SelectionPresetRule { FieldKey = "category", ChoiceKey = "doors" } } });
            Click(undo);
            Check(store.Load("test-model").Single(preset => preset.Name == "First").Rules.Single().ChoiceKey == "doors" && undo.IsEnabled,
                "Undo overwrote a newer filter or lost a failed restore.");
        });
        Test("saved condition labels remain readable when its category has no placed elements", delegate {
            var store = new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N")));
            store.Save(new SelectionPreset { Name = "Door mark", ContextId = "test-model", Rules = new List<SelectionPresetRule> {
                new SelectionPresetRule { FieldKey = "category", FieldLabel = "Category", ChoiceKey = "doors", ValueLabel = "Doors", Comparison = 0 },
                new SelectionPresetRule { FieldKey = "instance:mark", FieldLabel = "Mark", Text = "D01", ValueLabel = "D01", Comparison = (int)SelectionComparison.Contains } } });
            var window = new SelectionWindow(CategoryCatalog(), HierarchyFields, Parse, current => CategoryCatalog(), new List<SelectionRule>(), false, () => null,
                store, "test-model", null, (current, key) => new List<SelectionRecord>());
            windows.Add(window); ((ComboBox)Member(window, "savedFilters")).SelectedIndex = 0;
            var row = ((DataGrid)Member(window, "previewRules")).Items[1];
            Check((string)row.GetType().GetProperty("Property").GetValue(row,null) == "Mark" && (string)row.GetType().GetProperty("Value").GetValue(row,null) == "D01", "Unavailable fields lost their stored condition labels.");
            Check(!Select(window).IsEnabled, "Unavailable saved conditions enabled Select.");
        });
        Test("saved actions align with Available and the two dropdowns match", delegate {
            var window = Window(Rule("category", "walls")); Check(window.SavePreset("Walls"), "Setup failed."); window.ShowBrowser();
            RenderWindow(window, Path.Combine(Path.GetDirectoryName(args[0]), "elements-layout-browser.png"));
            var preview = (Grid)Member(window, "previewView"); var result = (FrameworkElement)Member(window, "availableList");
            var root = (Grid)window.Content; DependencyObject frame = LogicalTreeHelper.GetParent(result);
            while (frame != null && !(frame is Border)) frame = LogicalTreeHelper.GetParent(frame);
            var saved = (Grid)Member(window, "savedFilterBar");
            Check(result.ActualWidth > preview.ActualWidth, "Available is still narrower than the saved preview.");
            var scopeControl = (ComboBox)Member(window, "scope");
            Check(saved.TranslatePoint(new Point(), root).Y >= scopeControl.TranslatePoint(new Point(0, scopeControl.ActualHeight), root).Y, "Saved controls are not below Search in.");
            Check(saved.ActualWidth <= 650 && saved.TranslatePoint(new Point(), root).X < 1, "Saved controls are not compact and left aligned.");
            var dropdown=(ComboBox)Member(window,"savedFilters");
            Check(Math.Abs(scopeControl.ActualWidth-dropdown.ActualWidth)<1 && Math.Abs(scopeControl.TranslatePoint(new Point(),root).X-dropdown.TranslatePoint(new Point(),root).X)<1,"Search in and Saved filters dropdowns do not have matching bounds");
            var create = (Button)Member(window, "createFilter");
            var run=(Button)Member(window,"loadFilter");var edit=(Button)Member(window,"editFilter");var delete=(Button)Member(window,"deleteFilter");
            Check(frame!=null && Math.Abs(run.TranslatePoint(new Point(),root).X-((FrameworkElement)frame).TranslatePoint(new Point(),root).X)<1,"Saved actions are not aligned with Available");
            Check(create.TranslatePoint(new Point(),root).X>=delete.TranslatePoint(new Point(delete.ActualWidth,0),root).X && Math.Abs(create.TranslatePoint(new Point(),root).Y-delete.TranslatePoint(new Point(),root).Y)<1,"New Filter is not next to Delete");
            var undo = (Button)Member(window, "undoFilterDelete");
            double undoRight = undo.TranslatePoint(new Point(undo.ActualWidth, 0), root).X;
            Check(Math.Abs(delete.TranslatePoint(new Point(), root).X - undoRight - 4) < 1
                && Math.Abs(create.TranslatePoint(new Point(), root).X - run.TranslatePoint(new Point(), root).X - 156) < 1,
                "Undo must sit beside Delete and keep + New Filter in its original position.");
            foreach(var action in new[]{run,edit,undo,delete})
                Check(action.Content is Image && action.ActualWidth>=34 && action.ToolTip!=null && !String.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(action)),
                    "Saved action lacks an icon, tooltip or accessible name.");
            foreach(var action in new[]{run,edit,undo,delete,create})
                Check(Math.Abs(action.ActualHeight-dropdown.ActualHeight)<0.5
                    && Math.Abs(action.TranslatePoint(new Point(),root).Y-dropdown.TranslatePoint(new Point(),root).Y)<0.5,
                    "Toolbar buttons must align vertically with the dropdown and match its height.");
            Check(((DataGrid)Member(window, "previewRules")).ActualHeight < 150, "Single-condition preview is still needlessly tall.");
        });
        Test("Available has only real columns and fills after manual resizing", delegate {
            var window = Window(Rule("category", "walls"));
            Check(Member(window, "availableList") is DataGrid, "Available still uses a manually sized GridView with filler space.");
            var grid = (DataGrid)Member(window, "availableList");
            Check(grid.Columns.Count == 3 && !grid.Columns.Last().CanUserResize && !grid.CanUserReorderColumns, "Last real result column is not protected.");
            foreach(var column in grid.Columns.Where(column => column.CanUserResize)) column.Width = 75;
            RenderWindow(window, Path.Combine(Path.GetDirectoryName(args[0]), "elements-available-resized.png"));
            Check(grid.ActualWidth - grid.Columns.Sum(column => column.ActualWidth) <= SystemParameters.VerticalScrollBarWidth + 3, "Available has a trailing blank column after resizing.");
            window.ShowBrowser(); RenderWindow(window, Path.Combine(Path.GetDirectoryName(args[0]), "elements-available-empty.png"));
            Check(grid.Items.Count == 0 && grid.ActualWidth - grid.Columns.Sum(column => column.ActualWidth) <= SystemParameters.VerticalScrollBarWidth + 3, "Empty Available has filler space.");
        });
        Test("Elements resizes freely while tracking and restores its previous size", delegate {
            var window = Window(Rule("category", "walls"));
            var owner = new Window { Width = 300, Height = 200, ShowInTaskbar = false };
            owner.Show();
            try {
                window.Owner = owner;
                window.Show();
                var viewport = Descendants<ScrollViewer>((DependencyObject)window.Content).First(v => v.GetType().Name == "FilterViewport");
                var table = (DataGrid)Member(window, "availableList");
                var tracked = new List<string>();
                window.FocusElementRequested += tracked.Add;
                table.SelectedIndex = 0;
                window.Width = 430; window.Height = 275;
                window.UpdateLayout(); DrainDispatcher();
                Check(window.ActualWidth < 435 && window.ActualHeight < 280 && viewport.ScrollableWidth > 0 && viewport.ScrollableHeight > 0,
                    "Narrowing Elements must scroll its content instead of clamping the window.");
                viewport.ScrollToRightEnd(); viewport.ScrollToBottom(); window.UpdateLayout();
                Check(viewport.HorizontalOffset > 0 && viewport.VerticalOffset > 0 && table.SelectedIndex == 0, "Scrolling lost access to results or reset tracking.");
                window.Width = 1200; window.Height = 650; window.UpdateLayout(); DrainDispatcher();
                Check(viewport.ScrollableWidth < 1 && viewport.ScrollableHeight < 1 && tracked.Count == 1, "Expanding left unnecessary scrollbars or tracked the result again.");
                var ownerHandle = new System.Windows.Interop.WindowInteropHelper(owner).Handle;
                Check(IsWindowEnabled(ownerHandle) && window.IsVisible, "The model owner is unavailable during preview.");
                var minimize = Descendants<Button>((DependencyObject)window.Content).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Minimize");
                Click(minimize); window.UpdateLayout(); DrainDispatcher();
                Check(window.ActualHeight < 80 && IsWindowEnabled(ownerHandle), "Compact preview blocked its native owner.");
                window.RestoreWindow(); window.UpdateLayout(); DrainDispatcher();
                Check(Math.Abs(window.ActualWidth - 1200) < 3 && Math.Abs(window.ActualHeight - 650) < 3 && tracked.Count == 1,
                    "Restoring changed size or focused the model element again.");
                window.Close();
                Check(owner.IsEnabled && tracked.Count == 1, "Closing unexpectedly triggered tracking.");
            } finally { owner.Close(); }
        });
        Test("Available tracks a real row without changing the matches", delegate {
            var tracked = new List<string>();
            var records = Records().Concat(CategoryCatalog()).ToList();
            var window = new SelectionWindow(records, Fields, Parse, current => records,
                new[] { Rule("category", "walls") }, false, () => null);
            window.FocusElementRequested += tracked.Add;
            windows.Add(window);
            window.ShowEditor();
            var grid = (DataGrid)Member(window, "availableList");
            Check(tracked.Count == 0, "Populating Available triggered Revit tracking.");
            var idle = new Queue<Action>();
            window.Show();
            window.InRevit = idle.Enqueue;
            grid.SelectedIndex = 1;
            grid.SelectedIndex = 0;
            Check(tracked.Count == 0, "Tracking ran outside the Revit API callback.");
            while (idle.Count != 0) idle.Dequeue()();
            Check(window.IsVisible && tracked.SequenceEqual(new[] { "wall1" }), "Only the latest result should track, with the window still open.");
            grid.SelectedIndex = 1;
            grid.SelectedIndex = -1;
            while (idle.Count != 0) idle.Dequeue()();
            Check(window.SelectedPreviewId == null && tracked.SequenceEqual(new[] { "wall1" }), "Deselecting must cancel an outstanding focus without navigating elsewhere.");
            window.InRevit = action => action();
            Check(SelectedIds(window) == "wall1,wall2,wall3,category:walls" && Select(window).IsEnabled,
                "Previewing one row changed the matching selection.");
            grid.SelectedIndex = grid.Items.Count - 1;
            Check(tracked.Count == 1, "Selecting a synthetic category row triggered tracking.");
            Recalculate(window);
            window.ShowBrowser();
            Check(tracked.Count == 1 && grid.Items.Count == 0, "Refreshing or clearing results triggered tracking.");
        });
        Test("Elements result and saved preview rendered edges fill after native header drags", delegate {
            var window=Window(Rule("category","walls")); Check(window.SavePreset("Walls"),"Setup failed");window.ShowBrowser();
            var root = (Grid)window.Content;
            window.Show();window.UpdateLayout();
            try {
                foreach(bool editorMode in new[]{false,true}) {
                    if(editorMode)window.ShowEditor();
                    root.UpdateLayout();
                    var grids=editorMode?new[]{(DataGrid)Member(window,"availableList")}:new[]{(DataGrid)Member(window,"availableList"),(DataGrid)Member(window,"previewRules")};
                    foreach(var grid in grids) {
                        foreach(var column in grid.Columns.Take(grid.Columns.Count-1)) foreach(double delta in new[]{-1000.0,100.0,-70.0}) {
                            var header=Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).First(h=>h.Column==column);
                            var grip=(System.Windows.Controls.Primitives.Thumb)header.Template.FindName("PART_RightHeaderGripper",header);
                            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0,0){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragStartedEvent});
                            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(delta,0){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent});
                            grip.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(delta,0,false){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragCompletedEvent});
                            root.UpdateLayout();DrainDispatcher();root.UpdateLayout();
                            var viewer=Descendants<ScrollViewer>(grid).First();viewer.ScrollToRightEnd();root.UpdateLayout();
                            var last=Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).Single(h=>h.Column==grid.Columns.Last());
                            Check(viewer.ViewportWidth-last.TranslatePoint(new Point(last.ActualWidth,0),grid).X<=1,"Rendered trailing filler remains in Elements");
                        }
                        foreach(var column in grid.Columns.Cast<DataGridTextColumn>()) {
                            string path=((System.Windows.Data.Binding)column.Binding).Path.Path;
                            var values=grid.Items.Cast<object>().Select(item=>Convert.ToString(item.GetType().GetProperty(path).GetValue(item,null))).Concat(new[]{column.Header.ToString()});
                            foreach(var value in values){var label=new TextBlock{Text=value,FontFamily=grid.FontFamily,FontSize=grid.FontSize};label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));Check(column.MinWidth>=Math.Ceiling(label.DesiredSize.Width)+12,"Column minimum clips content: "+column.Header);}
                        }
                    }
                }
            }finally{window.Close();}
        });
        Test("first property is user selectable without a forced category", delegate {
            var window = Window(); var row = Row(window, 0); var property = Control<ComboBox>(row, "property");
            Check(property.SelectedItem == null && property.Items.Count == 5, "First property was forced or choices missing");
            property.SelectedItem = comments;
            Control<TextBox>(row, "input").Text = "entry"; Recalculate(window);
            Check(SelectedIds(window) == "door1" && Select(window).IsEnabled, "Choosing Comments first did not filter doors");
        });
        Test("Choice hides comparator while numeric and text display it", delegate {
            var window = Window(Rule("category", "walls")); var row = Row(window, 0);
            Check(Control<ComboBox>(row, "comparison").Visibility == Visibility.Collapsed, "Choice comparator visible");
            Control<ComboBox>(row, "property").SelectedItem = length;
            Check(Control<ComboBox>(row, "comparison").Visibility == Visibility.Visible && Member(row, "input") is TextBox, "Numeric editor not visible");
            Control<ComboBox>(row, "property").SelectedItem = comments;
            Check(Control<ComboBox>(row, "comparison").Visibility == Visibility.Visible && Member(row, "input") is TextBox, "Text editor not visible");
        });
        Test("rows narrow property choices and update Available count", delegate {
            var window = Window(Rule("category", "walls"), Rule("material", "wall100"));
            var options = Control<ComboBox>(Row(window, 1), "choices").Items.Cast<SelectionValue>().Select(v => v.Key).ToArray();
            Check(string.Join(",", options) == "wall100,wall200", "Type choices include upstream-excluded doors");
            Check(((TextBlock)Member(window, "availableCount")).Text == "Available: 2", "Available count not based on all rows");
            Check(SelectedIds(window) == "wall1,wall2", "Rows did not apply AND");
        });
        Test("upstream change clears downstream stale choice and disables Select", delegate {
            var window = Window(Rule("category", "walls"), Rule("material", "wall100"));
            var choices = Control<ComboBox>(Row(window, 0), "choices");
            choices.SelectedItem = choices.Items.Cast<SelectionValue>().Single(v => v.Key == "doors"); Recalculate(window);
            Check(window.Rules[1].ChoiceKey == null, "Stale wall type retained under Doors");
            Check(!Select(window).IsEnabled && window.SelectedRecords == null, "Pending downstream choice can select");
            Check(string.Join(",", Control<ComboBox>(Row(window, 1), "choices").Items.Cast<SelectionValue>().Select(v => v.Key)) == "door900", "Downstream options not refreshed");
        });
        Test("typing a property value substring narrows options without selecting a value", delegate {
            var window = Window(Rule("category", "walls"), Rule("material", null));
            var choices = Control<ComboBox>(Row(window, 1), "choices");
            choices.ApplyTemplate();
            var editableText = (TextBox)choices.Template.FindName("PART_EditableTextBox", choices);
            Check(editableText != null, "Editable choice text box unavailable");
            editableText.Text = "wALL: 2";
            Recalculate(window);
            Check(string.Join(",", choices.Items.Cast<SelectionValue>().Select(v => v.Key)) == "wall200", "Middle substring did not narrow choices case insensitively");
            Check(window.Rules[1].ChoiceKey == null && !Select(window).IsEnabled, "Typed substring silently selected an identity");
            choices.SelectedItem = choices.Items.Cast<SelectionValue>().Single();
            Recalculate(window);
            Check(window.Rules[1].ChoiceKey == "wall200" && SelectedIds(window) == "wall3" && Select(window).IsEnabled, "Selecting narrowed option did not apply its identity");
            Check(string.Join(",", choices.Items.Cast<SelectionValue>().Select(v => v.Key)) == "wall100,wall200", "Exact selection did not restore full upstream options");
        });
        Test("choice filtering preserves source and manual selection through queued updates", delegate {
            var window = Window(Rule("material", null));
            var combo = Control<ComboBox>(Row(window, 0), "choices"); combo.ApplyTemplate();
            var text = (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
            var source = combo.ItemsSource;
            foreach (string query in new[] { "Wall", "Wall:", "Wall", "all" }) {
                text.Text = query; text.Select(1, 2); Recalculate(window); DrainDispatcher();
                Check(object.ReferenceEquals(source, combo.ItemsSource), "Filtering replaced ItemsSource");
                Check(text.Text == query && text.SelectionStart == 1 && text.SelectionLength == 2, "Filtering changed middle edit or manual selection");
            }
            text.SelectAll(); Recalculate(window); DrainDispatcher();
            Check(text.SelectionLength == text.Text.Length, "Filtering destroyed intentional Select All");
            text.Text = "Wall"; text.Select(2, 0); text.SelectedText = ":"; text.Select(3, 0);
            int caret = text.CaretIndex; Recalculate(window); DrainDispatcher();
            Check(text.Text == "Wa:ll" && text.CaretIndex == caret && text.SelectionLength == 0, "Middle insertion moved the caret");
            text.Select(2, 1); text.SelectedText = ""; caret = text.CaretIndex;
            Recalculate(window); DrainDispatcher();
            Check(text.Text == "Wall" && text.CaretIndex == caret && text.SelectionLength == 0, "Middle deletion moved the caret");
        });
        Test("clicking a Category choice leaves its text unselected", delegate {
            var window = HierarchyWindow(() => { }, Rule("category", null));
            window.Show(); window.Activate(); DrainDispatcher();
            try
            {
                var combo = Control<ComboBox>(Row(window, 0), "choices");
                var text = (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
                text.Focus();
                var walls = combo.Items.Cast<SelectionValue>().Single(item => item.Key == "walls");
                foreach (var attempt in new[] { "first choice", "same choice again" })
                {
                    combo.IsDropDownOpen = true; DrainDispatcher();
                    var option = (ComboBoxItem)combo.ItemContainerGenerator.ContainerFromItem(walls);
                    Check(option != null, "The open dropdown did not render Walls.");
                    option.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
                        System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) {
                        RoutedEvent = UIElement.MouseLeftButtonUpEvent
                    });
                    DrainDispatcher(); Recalculate(window); DrainDispatcher();
                    Check(!combo.IsDropDownOpen && window.Rules[0].ChoiceKey == "walls" && text.Text == "Walls",
                        "The category click did not commit Walls.");
                    Check(text.SelectionLength == 0 && text.CaretIndex == text.Text.Length,
                        "Clicking Walls selected its whole text on " + attempt + ".");
                }
                System.Windows.Input.ApplicationCommands.SelectAll.Execute(null, text);
                Recalculate(window); DrainDispatcher();
                Check(text.SelectionLength == text.Text.Length, "An intentional Select All was lost after choosing a category.");
            }
            finally { window.Close(); }
        });
        Test("selected value can be edited in a focused open dropdown without selecting all", delegate {
            var window = Window(Rule("material", "wall100"));
            window.Show(); window.Activate(); DrainDispatcher();
            try {
                var combo = Control<ComboBox>(Row(window, 0), "choices"); combo.ApplyTemplate();
                var text = (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
                int resets = 0;
                ((System.Collections.Specialized.INotifyCollectionChanged)combo.ItemsSource).CollectionChanged += (sender, change) => resets++;
                text.Focus(); combo.IsDropDownOpen = true; DrainDispatcher(); text.Focus();
                text.Select(2, 0); Recalculate(window); DrainDispatcher();
                Check(resets == 0, "Refreshing an unchanged selected value reset the dropdown collection");
                Check(text.SelectionStart == 2 && text.SelectionLength == 0, "Refreshing a selected value selected all text");
                text.SelectAll();
                System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, text, "Wall"));
                Recalculate(window); DrainDispatcher();
                Check(text.Text == "Wall" && text.SelectionStart == 4 && text.SelectionLength == 0, "Typing after choosing a value selected all text");
                System.Windows.Input.TextCompositionManager.StartComposition(new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, text, ":"));
                Recalculate(window); DrainDispatcher();
                Check(text.Text == "Wall:" && text.SelectionStart == 5 && text.SelectionLength == 0, "Continued typing replaced text or selected it all");
            } finally { window.Close(); }
        });
        Test("saved filtering preserves source caret and manual selection through queued updates", delegate {
            var window = Window(Rule("category", "walls"));
            Check(window.SavePreset("Exterior walls") && window.SavePreset("Interior walls"), "Preset setup failed");
            var combo = (ComboBox)Member(window, "savedFilters"); combo.ApplyTemplate();
            var text = (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
            var source = combo.ItemsSource;
            foreach (string query in new[] { "terior", "terior w", "terior", "walls" }) {
                text.Text = query; text.Select(2, 1);
                typeof(SelectionWindow).GetMethod("FilterSavedPresets", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, null);
                DrainDispatcher();
                Check(object.ReferenceEquals(source, combo.ItemsSource), "Saved filtering replaced ItemsSource");
                Check(text.Text == query && text.SelectionStart == 2 && text.SelectionLength == 1, "Saved filtering changed edit selection");
            }
            text.SelectAll();
            typeof(SelectionWindow).GetMethod("FilterSavedPresets", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, null);
            DrainDispatcher(); Check(text.SelectionLength == text.Text.Length, "Saved filtering destroyed intentional Select All");
        });
        Test("plain text and numeric editors keep the same text box and caret on debounce", delegate {
            foreach (string field in new[] { "comments", "length" }) {
                var window = Window(new SelectionRule { FieldKey = field, Text = "1234", Comparison = SelectionComparison.Equal });
                var row = Row(window, 0); var input = Control<TextBox>(row, "input");
                input.Select(1, 2); Recalculate(window); DrainDispatcher();
                Check(object.ReferenceEquals(input, Member(row, "input")), "Debounce rebuilt a plain text editor");
                Check(input.Text == "1234" && input.SelectionStart == 1 && input.SelectionLength == 2, "Debounce changed plain editor caret/selection");
            }
        });
        Test("pending and invalid numeric input block selection", delegate {
            var window = Window(new SelectionRule { FieldKey = "length", Comparison = SelectionComparison.Greater, Text = "3000" });
            Check(Select(window).IsEnabled && SelectedIds(window) == "wall1,wall3", "Valid numeric input rejected");
            var input = Control<TextBox>(Row(window, 0), "input");
            foreach (string invalid in new[] { "", "bad number", "NaN", "Infinity" }) {
                input.Text = invalid;
                Check(!Select(window).IsEnabled, "Text edit left Select enabled before debounce: " + invalid);
                Recalculate(window);
                Check(!Select(window).IsEnabled && window.SelectedRecords == null, "Invalid numeric input accepted: " + invalid);
                Check(!((Button)Member(window, "saveFilter")).IsEnabled && !((Button)Member(window, "addRow")).IsEnabled,
                    "Invalid numeric input still permits saving or extending the filter");
                Check(!window.SavePreset("Invalid input"), "An invalid rule could be saved");
            }
            input.Text = "3000"; Recalculate(window);
            Check(Select(window).IsEnabled && ((Button)Member(window, "addRow")).IsEnabled, "Correcting the number did not restore actions");
        });
        Test("editing text disables Select immediately until recalculation", delegate {
            var window = Window(new SelectionRule { FieldKey = "comments", Comparison = SelectionComparison.Contains, Text = "ext" });
            Check(Select(window).IsEnabled && SelectedIds(window) == "wall1,wall3", "Initial text not applied");
            Control<TextBox>(Row(window, 0), "input").Text = "entry";
            Check(!Select(window).IsEnabled && !(bool)Member(window, "ready"), "Debounce left old selection actionable");
            Recalculate(window); Check(SelectedIds(window) == "door1" && Select(window).IsEnabled, "Edited text not applied");
            Control<TextBox>(Row(window, 0), "input").Text = " "; Recalculate(window);
            Check(!Select(window).IsEnabled && window.SelectedRecords == null, "Blank text became match all");
        });
        Test("adding and removing rows preserves a pending last row", delegate {
            var window = Window(Rule("category", "walls"));
            Click((Button)Member(window, "addRow"));
            Check(window.Rules.Count == 2 && !Select(window).IsEnabled, "Added pending row not blocking");
            Click(Descendants<Button>(Control<Border>(Row(window, 1), "Root")).Single());
            Check(window.Rules.Count == 1 && Select(window).IsEnabled, "Removing pending row did not restore valid filter");
            Click(Descendants<Button>(Control<Border>(Row(window, 0), "Root")).Single());
            Check(window.Rules.Count == 1 && !Select(window).IsEnabled && window.Rules[0].FieldKey == null, "Removing last row allowed unrestricted selection");
        });
        Test("zero matches disable Select and retain an empty result", delegate {
            var window = Window(new SelectionRule { FieldKey = "comments", Comparison = SelectionComparison.Contains, Text = "nonexistent" });
            Check(!Select(window).IsEnabled && SelectedIds(window) == "", "Empty result can select");
        });
        Test("Available count and element table narrow from three to one", delegate {
            var window = Window(Rule("category", "walls"));
            var count = (TextBlock)Member(window, "availableCount");
            var list = (DataGrid)Member(window, "availableList");
            Check(count.Text == "Available: 3" && list.Items.Count == 3, "Wall prefix must show three objects");
            Click((Button)Member(window, "addRow"));
            Check(count.Text == "Available: 3" && list.Items.Count == 3 && !Select(window).IsEnabled, "Pending new row must keep valid-prefix availability without enabling Select");
            Control<ComboBox>(Row(window, 1), "property").SelectedItem = elementName;
            Control<TextBox>(Row(window, 1), "input").Text = "Wall B"; Recalculate(window);
            Check(count.Text == "Available: 1" && list.Items.Count == 1, "Second condition must narrow Available to one");
            object item = list.Items[0];
            Check((string)item.GetType().GetProperty("ElementId").GetValue(item, null) == "wall2", "Element table contains wrong identity");
            Check(!string.IsNullOrEmpty((string)item.GetType().GetProperty("Content").GetValue(item, null)), "Result content missing");
            Control<TextBox>(Row(window, 1), "input").Text = "Wall A";
            Check(list.Items.Count == 0 && !Select(window).IsEnabled, "Debounce must not leave stale element table actionable");
            Recalculate(window); Check(count.Text == "Available: 1", "Available did not recover after editing");
        });
        Test("plus is under row numbers and Search in has both scopes", delegate {
            var window = Window(Rule("category", "walls"));
            var plus = (Button)Member(window, "addRow");
            Check(plus.Content is Image && plus.HorizontalContentAlignment == HorizontalAlignment.Center && plus.VerticalContentAlignment == VerticalAlignment.Center && Grid.GetColumn(plus) == 0 && plus.HorizontalAlignment == HorizontalAlignment.Left, "Plus is not centered in its square or aligned with row numbers");
            Check(!Descendants<Button>((DependencyObject)window.Content).Any(b => object.Equals(b.Content, "Add Row")), "Old Add Row button still visible");
            var scope = (ComboBox)Member(window, "scope");
            Check(scope.Items.Count == 2 && scope.Items.Contains("Current view") && scope.Items.Contains("Entire project"), "Search scopes missing");
        });
        Test("switching search scope resets filters and updates Available", delegate {
            var project = Records();
            var view = project.Where(record => record.Id == "door1").ToList();
            var window = new SelectionWindow(project, Fields, Parse, current => current ? (IList<SelectionRecord>)view : project,
                new[] { Rule("category", "walls") }, false, () => null);
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            var scope = (ComboBox)Member(window, "scope");
            scope.SelectedIndex = 1;
            Check(window.CurrentViewOnly && ((TextBlock)Member(window, "availableCount")).Text == "Available: 1", "Current view did not replace project records; scope=" + scope.SelectedIndex + "; count=" + ((TextBlock)Member(window, "availableCount")).Text + "; status=" + ((TextBlock)Member(window, "status")).Text);
            Check(window.Rules.Count == 1 && window.Rules[0].FieldKey == null && !Select(window).IsEnabled, "Scope change reused old project filters");
            Control<ComboBox>(Row(window, 0), "property").SelectedItem = category;
            var choices = Control<ComboBox>(Row(window, 0), "choices");
            Check(choices.Items.Count == 1 && ((SelectionValue)choices.Items[0]).Key == "doors", "Current view choices include project-only walls");
            choices.SelectedIndex = 0; Recalculate(window);
            Check(SelectedIds(window) == "door1", "Current view filtering returned wrong result");
            scope.SelectedIndex = 0;
            Check(!window.CurrentViewOnly && ((TextBlock)Member(window, "availableCount")).Text == "Available: 4" && !Select(window).IsEnabled, "Entire project did not restore all scope records");
        });
        Test("failed scope read restores last successful scope and records", delegate {
            int scopeReads = 0;
            var window = new SelectionWindow(Records(), Fields, Parse, delegate(bool currentView) {
                scopeReads++;
                if (currentView) throw new InvalidOperationException("View collection failed");
                return Records();
            }, new[] { Rule("category", "walls") }, false, () => null);
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            Check(SelectedIds(window) == "wall1,wall2,wall3", "Initial scope not populated");
            var scope = (ComboBox)Member(window, "scope"); scope.SelectedIndex = 1;
            Check(scopeReads == 1 && scope.SelectedIndex == 0 && !window.CurrentViewOnly, "Failed scope did not roll back to project");
            Check(!Select(window).IsEnabled, "Failed scope collection left Select enabled");
            Recalculate(window);
            Check(SelectedIds(window) == "wall1,wall2,wall3" && Select(window).IsEnabled && !window.CurrentViewOnly, "Recalculation used stale scope or lost project records");
        });
        Test("saved filter restores ordered rules and results after Reset", delegate {
            var window = Window(Rule("category", "walls"), Rule("material", "wall100"),
                new SelectionRule { FieldKey = "length", Comparison = SelectionComparison.Greater, Text = "3000" });
            Check(window.SavePreset("Wall filter"), "Valid filter could not be saved");
            var saved = (ComboBox)Member(window, "savedFilters");
            Check(saved.Items.Count == 1 && ((Button)Member(window, "loadFilter")).IsEnabled, "Saved filter not available for reuse");
            var preset = (SelectionPreset)saved.SelectedItem;
            Check(preset.Rules.Select(rule => rule.FieldKey).SequenceEqual(new[] { "category", "material", "length" }), "Saved rule order changed");
            Click((Button)Member(window, "resetButton"));
            Check(!Select(window).IsEnabled && window.Rules.Count == 1, "Reset did not clear filters");
            Check(window.LoadPreset(preset) && SelectedIds(window) == "wall1", "Loaded filter did not recompute expected result");
            Check(window.DialogResult == null && Select(window).IsEnabled, "Loading must not apply selection or close the window");
            Check(!window.SavePreset("wall FILTER"), "Duplicate filter silently overwritten");
        });
        Test("numeric preset retains internal number until input is edited", delegate {
            var records = Records();
            var window = new SelectionWindow(records, Fields, Parse, current => records,
                new[] { new SelectionRule { FieldKey = "length", Comparison = SelectionComparison.Greater, Text = "3000" } }, false, () => null,
                new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model", (field, number) => "3.000");
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            Check(window.SavePreset("Numeric"), "Numeric preset save failed");
            var preset = (SelectionPreset)((ComboBox)Member(window, "savedFilters")).SelectedItem;
            Check(window.LoadPreset(preset) && window.Rules[0].Number == 3000 && SelectedIds(window) == "wall1,wall3", "Loading reparsed rounded/current-unit display instead of saved internal value");
            Control<TextBox>(Row(window, 0), "input").Text = "5000"; Recalculate(window);
            Check(window.Rules[0].Number == 5000 && SelectedIds(window) == "wall3", "Editing did not resume normal numeric parsing");
        });
        Test("saved filters keep the active scope and refresh results on scope changes", delegate {
            var records = Records();
            var view = records.Where(record => record.Id == "wall1").ToList();
            var window = new SelectionWindow(records, Fields, Parse, current => current ? (IList<SelectionRecord>)view : records,
                new SelectionRule[0], false, () => null,
                new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model");
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            ((ComboBox)Member(window, "scope")).SelectedIndex = 1;
            Control<ComboBox>(Row(window, 0), "property").SelectedItem = category;
            Control<ComboBox>(Row(window, 0), "choices").SelectedIndex = 0; Recalculate(window);
            Click((Button)Member(window, "addRow"));
            Control<ComboBox>(Row(window, 1), "property").SelectedItem = type;
            Control<ComboBox>(Row(window, 1), "choices").SelectedIndex = 0; Recalculate(window);
            Check(window.SavePreset("View walls") && window.CurrentViewOnly, "Saving a filter changed the active scope.");
            window.ShowBrowser();
            var saved = (ComboBox)Member(window, "savedFilters");
            var preset = (SelectionPreset)saved.SelectedItem;
            var scope = (ComboBox)Member(window, "scope");
            scope.SelectedIndex = 0;
            Check(ReferenceEquals(preset, saved.SelectedItem) && !window.CurrentViewOnly && !Select(window).IsEnabled,
                "Changing scope cleared the preset or ran an unrun preview.");
            Click((Button)Member(window, "loadFilter"));
            Check(!window.CurrentViewOnly && SelectedIds(window) == "wall1,wall2", "Run replaced the active scope with the saved scope.");
            scope.SelectedIndex = 1;
            Check(ReferenceEquals(preset, saved.SelectedItem) && window.CurrentViewOnly && SelectedIds(window) == "wall1",
                "A running saved filter did not refresh automatically for Current view.");
            view.Clear();
            view.Add(records.Single(record => record.Id == "wall3"));
            scope.SelectedIndex = 0;
            Check(ReferenceEquals(preset, saved.SelectedItem) && SelectedIds(window) == "wall1,wall2", "Returning to the project lost the saved filter.");
            scope.SelectedIndex = 1;
            Check(ReferenceEquals(preset, saved.SelectedItem) && SelectedIds(window) == "" && !Select(window).IsEnabled,
                "A saved material absent in Current view must return zero matches and keep the saved filter.");
            var preview = (DataGrid)Member(window, "previewRules");
            var material = preview.Items[1];
            Check((string)material.GetType().GetProperty("Value").GetValue(material, null) == "Basic Wall: 100",
                "A value missing from the active scope lost its saved display label.");
        });
        Test("missing saved field blocks selection and complete empty results can save", delegate {
            var window = Window(new SelectionRule { FieldKey = "comments", Comparison = SelectionComparison.Contains, Text = "absent text" });
            Check(!Select(window).IsEnabled && window.SavePreset("Future results"), "Complete filter with no matches must still be savable");
            var preset = (SelectionPreset)((ComboBox)Member(window, "savedFilters")).SelectedItem;
            preset.Rules[0].FieldKey = "removed-parameter";
            Check(window.LoadPreset(preset) && !Select(window).IsEnabled && window.SelectedRecords == null, "Unavailable saved property silently selected elements");
        });
        Test("Create Filter replaces Pick Sample and Reset icon and No header are present", delegate {
            var window = Window(Rule("category", "walls"));
            Check(ActionLabel((Button)Member(window, "saveFilter")) == "Create Filter", "Create Filter missing");
            Check(!Descendants<Button>((DependencyObject)window.Content).Any(button => object.Equals(button.Content, "Pick Sample")), "Pick Sample still visible");
            var reset = (Button)Member(window, "resetButton");
            var content = reset.Content as StackPanel;
            Check(content != null && content.Children[0] is Image && content.Children[1] is TextBlock && ((TextBlock)content.Children[1]).Text == "Reset", "Reset icon must be inside button to the left of text");
            Check(object.Equals(((DataGrid)Member(window, "availableList")).Columns[0].Header, "No."), "Available header not renamed");
        });
        Test("saved filter keyword search requires a selected item before Run", delegate {
            var window = Window(Rule("category", "walls"));
            Check(window.SavePreset("Exterior walls") && window.SavePreset("Interior walls") && window.SavePreset("Doors"), "Could not create searchable presets");
            var saved = (ComboBox)Member(window, "savedFilters");
            Check(saved.IsEditable && !saved.IsTextSearchEnabled, "Saved filters must accept a substring without prefix auto-completion");
            saved.ApplyTemplate();
            var input = (TextBox)saved.Template.FindName("PART_EditableTextBox", saved);
            input.Text = "terior w";
            typeof(SelectionWindow).GetMethod("FilterSavedPresets", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, null);
            Check(saved.Items.Count == 2 && input.Text == "terior w", "Substring search lost query or returned wrong presets");
            var run = (Button)Member(window, "loadFilter");
            Check(System.Windows.Automation.AutomationProperties.GetName(run)=="Run" && !run.IsEnabled, "Typing a keyword enabled Run without choosing a preset");
            var enter = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, new TestInputSource(), 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            saved.RaiseEvent(enter);
            Check(enter.Handled && window.DialogResult == null, "Enter in saved-filter search could trigger the default Select action");
            saved.SelectedItem = saved.Items.Cast<SelectionPreset>().Single(preset => preset.Name == "Exterior walls");
            Check(run.IsEnabled, "Choosing a saved filter did not enable Run");
            Click(run); Check(SelectedIds(window) == "wall1,wall2,wall3" && window.DialogResult == null, "Run did not evaluate the selected preset for review");
            input.Text = "not found";
            typeof(SelectionWindow).GetMethod("FilterSavedPresets", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, null);
            Check(saved.Items.Count == 0 && !run.IsEnabled, "A missing keyword can run an old preset");
        });
        Test("Reset clears selected saved filter and query while retaining scope", delegate {
            var window = HierarchyWindow(() => { }, Rule("category", "walls"));
            Check(window.SavePreset("Walls"), "Preset setup failed");
            var saved = (ComboBox)Member(window, "savedFilters");
            Click((Button)Member(window, "resetButton"));
            Check(saved.SelectedItem == null && saved.Text == "" && saved.Items.Count == 1 && !((Button)Member(window, "loadFilter")).IsEnabled, "Reset retained saved filter state or erased its saved definition");
            Check(window.Rules.Count == 1 && window.Rules[0].FieldKey == "category" && window.Rules[0].ChoiceKey == null && !window.CurrentViewOnly, "Reset changed scope or retained conditions");
            Check(((TextBlock)Member(window, "availableCount")).Text == "Available: -" && !Select(window).IsEnabled, "Reset left previous results active");
        });
        Test("Level aliases occupy one filter slot and become available after removal", delegate {
            var level = new SelectionField { Key = "level", Label = "Level", Kind = SelectionFieldKind.Choice };
            var native = new SelectionField { Key = "instance:level", AliasOf = "level", Label = "Level", Kind = SelectionFieldKind.Choice };
            var fields = new[] { category, level, native, comments };
            var placed = new[] { new SelectionRecord("c1", "Ceiling", key => Value("l1", "LB1", null)) };
            var window = new SelectionWindow(CategoryCatalog(), input => fields, Parse, current => CategoryCatalog(),
                new[] { Rule("category", "walls"), Rule(native.Key, "l1"), new SelectionRule() }, false, () => null,
                null, null, null, (current, key) => placed);
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            Check(window.Rules[1].FieldKey == native.Key, "Existing native Level rule lost its identity.");
            Check(!Control<ComboBox>(Row(window, 2), "property").Items.Cast<SelectionField>().Any(f => f.Label == "Level"), "Level appears again under another key.");
            Click(Descendants<Button>(Control<Border>(Row(window, 1), "Root")).Single(button => Equals(button.ToolTip, "Remove row")));
            Check(Control<ComboBox>(Row(window, 1), "property").Items.Cast<SelectionField>().Count(f => f.Label == "Level") == 1, "Removing Level did not release exactly one option.");
            window.ShowProperties("Wall", new[] { new InstanceProperty { Group = "Identity Data", Name = "Mark", Value = "" },
                new InstanceProperty { Group = "Dimensions", Name = "Area", Value = "12 m2" } });
            var list = (DataGrid)Member(window, "propertyList");
            Check(list.Items.Count == 2 && list.Items.Groups.Count == 2, "Blank or grouped instance properties missing.");
            window.ShowProperties(null, null);
            Check(list.Items.Count == 0, "Clearing properties retained stale data.");
            window.SelectedCategory = () => Rule("category", "walls");
            window.BeginCreateFilter();
            Check(window.Rules[0].ChoiceKey == "walls", "New filter ignored the selected element category.");
        });
        Test("Properties parameters filter by level height and mark and survive saved filters", delegate {
            var baseLevel = new SelectionField { Key = "instance:base", Label = "Base Constraint", Kind = SelectionFieldKind.Choice };
            var height = new SelectionField { Key = "instance:height", Label = "Unconnected Height", Kind = SelectionFieldKind.Number };
            var mark = new SelectionField { Key = "instance:mark", Label = "Mark", Kind = SelectionFieldKind.Text };
            var fields = new List<SelectionField> { category, baseLevel, height, mark };
            var placed = Records().Where(r => r.Get("category").Key == "walls").Select((r, index) => {
                int n = index;
                return new SelectionRecord(r.Id, r.Label, key => key == baseLevel.Key ? Value(n < 2 ? "level1" : "level2", n < 2 ? "TANG 1" : "TANG 2", null) :
                    key == height.Key ? Value("height" + n, (2800 + n * 1200).ToString(), 2800 + n * 1200) :
                    key == mark.Key ? Value("W" + n, "W" + n, null) : r.Get(key));
            }).ToList();
            var window = new SelectionWindow(CategoryCatalog(), input => fields, Parse, current => CategoryCatalog(), new[] { Rule("category", "walls"), new SelectionRule() }, false, () => null,
                new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model", null, (current, key) => placed);
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            var properties = Control<ComboBox>(Row(window, 1), "property");
            Check(properties.Items.Cast<SelectionField>().Any(f => f.Key == baseLevel.Key), "Base Constraint is missing from Properties.");
            properties.SelectedItem = baseLevel; Recalculate(window);
            var levels = Control<ComboBox>(Row(window, 1), "choices");
            levels.SelectedItem = levels.Items.Cast<SelectionValue>().First(v => v.Key == "level1"); Recalculate(window);
            Check(window.SelectedRecords.Count == 2, "Base Constraint did not filter by level identity.");
            Click((Button)Member(window, "addRow"));
            Check(!Control<ComboBox>(Row(window, 2), "property").Items.Cast<SelectionField>().Any(f => f.Key == baseLevel.Key), "Used Properties parameter is repeated.");
            Control<ComboBox>(Row(window, 2), "property").SelectedItem = height;
            window.Rules[2].Comparison = SelectionComparison.Greater;
            window.Rules[2].Text = "3000"; Recalculate(window);
            Check(window.SelectedRecords.Count == 1 && window.SelectedRecords[0].Id == "wall2", "Height did not narrow the level-filtered walls.");
            Click((Button)Member(window, "addRow"));
            Control<ComboBox>(Row(window, 3), "property").SelectedItem = mark;
            Control<TextBox>(Row(window, 3), "input").Text = "W1"; Recalculate(window);
            Check(window.SavePreset("Properties"), "Properties filter did not save.");
            var preset = ((IList<SelectionPreset>)Member(window, "allPresets")).Single();
            Click((Button)Member(window, "resetButton"));
            Check(window.LoadPreset(preset) && window.SelectedRecords.Count == 1 && Select(window).IsEnabled, "Saved Properties filters did not restore.");
        });
        Test("editor actions sit at bottom left with Available retained and no duplicate toolbar", delegate {
            var window = Window(Rule("category", "walls"));
            var content = (Grid)window.Content; content.Measure(new Size(1240, 680)); content.Arrange(new Rect(0, 0, 1240, 680)); content.UpdateLayout();
            var bar = (Grid)Member(window, "savedFilterBar");
            var available = (DataGrid)Member(window, "availableList");
            DependencyObject panel = LogicalTreeHelper.GetParent(available);
            while (panel != null && !(panel is Border)) panel = LogicalTreeHelper.GetParent(panel);
            var save = (Button)Member(window, "saveFilter"); var reset = (Button)Member(window, "resetButton");
            Check(panel != null && ((FrameworkElement)panel).Visibility == Visibility.Visible, "Available panel was removed.");
            Check(bar.Visibility == Visibility.Collapsed && ((Button)Member(window, "createFilter")).Visibility == Visibility.Collapsed, "Duplicate landing controls remain in editor.");
            Check(save.TranslatePoint(new Point(), content).X < 5 && save.TranslatePoint(new Point(), content).Y > 500 && reset.TranslatePoint(new Point(), content).X > save.TranslatePoint(new Point(), content).X, "Save Filter and Reset are not at the lower left.");
            Check(!Descendants<TextBlock>(content).Any(text => text.Text == "#"), "A # heading remains in the filter table");
            var back = (Button)Member(window, "backToSaved"); var search = (ComboBox)Member(window, "scope");
            Check(back.TranslatePoint(new Point(back.ActualWidth, 0), content).X < search.TranslatePoint(new Point(), content).X, "Back is not before Search in.");
            var editor = (Grid)Member(window, "editorView");
            double editorShare = editor.ActualWidth / (editor.ActualWidth + ((FrameworkElement)panel).ActualWidth);
            Check(editorShare >= 0.53 && editorShare <= 0.55, "The editor does not allocate nearly half its width to Available.");
            Check(search.ActualWidth >= 150 && search.ActualWidth <= 220, "The editor scope control is not compact.");
            var filterRows = (StackPanel)Member(window, "rowPanel");
            Check(Math.Abs(filterRows.TranslatePoint(new Point(), content).Y -
                available.TranslatePoint(new Point(), content).Y) <= 1, "Filter rows and Available do not share a top edge.");
            Check(((TextBlock)Member(window, "status")).Visibility == Visibility.Collapsed, "Routine footer notes remain visible.");
            Check(!Descendants<TextBlock>(content).Any(text => text.Text.StartsWith("Elements in the active document only.")), "Bottom definition note remains.");
        });
        Test("Reset icon has clear padding on all four edges", delegate {
            var window = Window();
            var image = (Image)((StackPanel)((Button)Member(window, "resetButton")).Content).Children[0];
            var rendered = new Image { Source = image.Source, Width = 16, Height = 16 };
            rendered.Measure(new Size(16, 16)); rendered.Arrange(new Rect(0, 0, 16, 16));
            var bitmap = new RenderTargetBitmap(16, 16, 96, 96, PixelFormats.Pbgra32); bitmap.Render(rendered);
            var pixels = new byte[16 * 16 * 4]; bitmap.CopyPixels(pixels, 16 * 4, 0);
            for(int point = 0; point < 16; point++) {
                Check(pixels[point * 4 + 3] == 0 && pixels[((15 * 16) + point) * 4 + 3] == 0 && pixels[(point * 16) * 4 + 3] == 0 && pixels[((point * 16) + 15) * 4 + 3] == 0, "Reset glyph reaches the canvas edge and can clip");
            }
        });
        Test("Type fields and Type presets are unavailable while door Properties remain", delegate {
            var mark = new SelectionField { Key = "instance:mark", Label = "Mark", Kind = SelectionFieldKind.Text };
            var fields = new List<SelectionField> { category, mark,
                new SelectionField { Key = "type", Label = "Type", Kind = SelectionFieldKind.Choice },
                new SelectionField { Key = "type:width", Label = "Type: Width", Kind = SelectionFieldKind.Number } };
            var window = new SelectionWindow(CategoryCatalog(), input => fields, Parse, current => CategoryCatalog(),
                new[] { Rule("category", "doors"), new SelectionRule() }, false, () => null,
                new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model", null,
                (current, key) => HierarchyRecords(key));
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            var keys = Control<ComboBox>(Row(window, 1), "property").Items.Cast<SelectionField>().Select(f => f.Key).ToList();
            Check(keys.Contains("instance:mark") && !keys.Any(k => k == "type" || k.StartsWith("type:")), "Type fields remain or door Properties were excluded.");
            var preset = new SelectionPreset { Name = "Old Type", ContextId = "test-model", Rules = new List<SelectionPresetRule> {
                new SelectionPresetRule { FieldKey = "category", ChoiceKey = "doors", Comparison = 0 },
                new SelectionPresetRule { FieldKey = "type:width", Comparison = 0, Number = 900, Text = "900" } } };
            Check(window.LoadPreset(preset) && !Select(window).IsEnabled, "Old Type preset silently matched all doors.");
        });
        Test("zero Available locks child filters without loading type definitions", delegate {
            int schemaReads = 0;
            Func<string, IList<SelectionRecord>> schema = key => { schemaReads++; return HierarchyRecords(key); };
            var constructor = typeof(SelectionWindow).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
            var arguments = new List<object> { CategoryCatalog(),
                new Func<IList<SelectionRecord>, IList<SelectionField>>(input => input.Count == 0 ? new List<SelectionField>() : HierarchyFields(input)),
                new SelectionNumberParser(Parse), new Func<bool, IList<SelectionRecord>>(current => CategoryCatalog()),
                new List<SelectionRule>(), false, new Func<string>(() => null), null, null, null,
                new Func<bool, string, IList<SelectionRecord>>((current, key) => new List<SelectionRecord>()) };
            if (constructor.GetParameters().Length > arguments.Count) arguments.Add(schema);
            var window = (SelectionWindow)constructor.Invoke(arguments.ToArray());
            windows.Add(window); window.ShowEditor(); Recalculate(window);
            Check(schemaReads == 0, "Read type definitions before choosing a category.");
            Control<ComboBox>(Row(window, 0), "choices").SelectedItem = Control<ComboBox>(Row(window, 0), "choices").Items.Cast<SelectionValue>().First(v => v.Key == "walls");
            Recalculate(window); ((Button)Member(window, "addRow")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var properties = Control<ComboBox>(Row(window, 1), "property");
            Check(!((FrameworkElement)Member(Row(window, 1), "Root")).IsEnabled, "Child filter is enabled with zero placed elements.");
            Check(properties.Items.Count == 0 && schemaReads == 0, "Loaded Type definitions for an empty category.");
            Check(!((Button)Member(window, "addRow")).IsEnabled && ((Button)Member(window, "addRow")).Visibility == Visibility.Collapsed && !Select(window).IsEnabled, "Zero matches still show the square Add filter button.");
            Check(((Image)Member(window, "noElementsIcon")).Visibility == Visibility.Visible && LogicalTreeHelper.GetParent((Image)Member(window, "noElementsIcon")) is Grid, "Zero matches do not show an unbordered information icon.");
            Check(((TextBlock)Member(window, "addHint")).Text.Contains("no matching elements"), "Zero matches lack the explanation beside the icon.");
            RenderWindow(window, Path.Combine(Path.GetDirectoryName(args[0]), "elements-zero-results.png"));
        });
        Test("zero matches after a property locks later rows and recovers after editing above", delegate {
            var window = Window(Rule("category", "walls"), new SelectionRule { FieldKey = "comments", Text = "missing", Comparison = SelectionComparison.Contains }, new SelectionRule());
            Check(!((FrameworkElement)Member(Row(window, 2), "Root")).IsEnabled, "Later row is active with no matching objects.");
            Check(((FrameworkElement)Member(Row(window, 1), "Root")).IsEnabled, "The filter causing zero matches cannot be edited.");
            Control<TextBox>(Row(window, 1), "input").Text = "Exterior"; Recalculate(window);
            Check(((FrameworkElement)Member(Row(window, 2), "Root")).IsEnabled && ((Button)Member(window, "addRow")).IsEnabled, "Child filter did not unlock after matches returned.");
            Check(((Button)Member(window, "addRow")).Visibility == Visibility.Visible && ((Image)Member(window, "noElementsIcon")).Visibility == Visibility.Collapsed, "Add filter did not return after matches recovered.");
            Check(((TextBlock)Member(window, "availableCount")).Text == "Available: 2", "Recovered result count is wrong.");
        });
        Test("category catalog does not read instances before a root value is chosen", delegate {
            int reads = 0; var window = HierarchyWindow(() => reads++);
            var property = Control<ComboBox>(Row(window, 0), "property");
            Check(reads == 0 && property.Items.Count == 1 && ((SelectionField)property.Items[0]).Key == "category", "Opening listed all instance fields");
            Check(((DataGrid)Member(window, "availableList")).Items.Count == 0 && !Select(window).IsEnabled, "Catalog records leaked into results");
            var choices = Control<ComboBox>(Row(window, 0), "choices"); choices.SelectedItem = choices.Items.Cast<SelectionValue>().Single(value => value.Key == "walls");
            Recalculate(window);
            Check(reads > 0 && SelectedIds(window) == "wall1,wall2,wall3", "Category did not resolve its own elements");
        });
        Test("child rows exclude used properties and parent hierarchy", delegate {
            var window = HierarchyWindow(() => { }, Rule("category", "walls"), Rule("family", "basic"), Rule("material", "wall100"));
            var familyOptions = Control<ComboBox>(Row(window, 1), "property").Items.Cast<SelectionField>().Select(field => field.Key).ToList();
            var typeOptions = Control<ComboBox>(Row(window, 2), "property").Items.Cast<SelectionField>().Select(field => field.Key).ToList();
            Check(!familyOptions.Contains("category") && !typeOptions.Contains("category") && !typeOptions.Contains("family"), "Used parents reappeared below");
            Click((Button)Member(window, "addRow"));
            var childOptions = Control<ComboBox>(Row(window, 3), "property").Items.Cast<SelectionField>().Select(field => field.Key).ToList();
            Check(!childOptions.Contains("category") && !childOptions.Contains("family") && !childOptions.Contains("material") && childOptions.Contains("length"), "Type children include parents or omit their parameters");
            Control<ComboBox>(Row(window, 3), "property").SelectedItem = length;
            Control<TextBox>(Row(window, 3), "input").Text = "4200"; Recalculate(window);
            Click((Button)Member(window, "addRow"));
            Check(!Control<ComboBox>(Row(window, 4), "property").Items.Cast<SelectionField>().Any(field => field.Key == "length"), "Used property appeared a second time");
        });
        Test("changing category invalidates old family and property choices", delegate {
            var window = HierarchyWindow(() => { }, Rule("category", "walls"), Rule("family", "basic"), Rule("material", "wall100"));
            var categories = Control<ComboBox>(Row(window, 0), "choices");
            categories.SelectedItem = categories.Items.Cast<SelectionValue>().Single(value => value.Key == "doors"); Recalculate(window);
            Check(window.Rules[1].ChoiceKey == null && !Select(window).IsEnabled, "Wall family stayed valid under Doors");
            Check(Control<ComboBox>(Row(window, 1), "choices").Items.Cast<SelectionValue>().Single().Key == "single", "Child family list was not category-specific");
        });
        Test("legacy noncategory preset is blocked rather than scanning all instances", delegate {
            int reads = 0; var window = HierarchyWindow(() => reads++);
            var preset = new SelectionPreset { Name = "Old", ContextId = "test-model", Rules = new List<SelectionPresetRule> {
                new SelectionPresetRule { FieldKey = "comments", Comparison = (int)SelectionComparison.Contains, Text = "ext" } } };
            Check(window.LoadPreset(preset) && reads == 0 && !Select(window).IsEnabled, "Legacy preset bypassed category root");
        });
        Test("numeric presets format only after category child metadata is available", delegate {
            bool categoryRead = false;
            var window = new SelectionWindow(CategoryCatalog(), HierarchyFields, Parse, current => CategoryCatalog(),
                new[] { Rule("category", "walls"), new SelectionRule { FieldKey = "length", Comparison = SelectionComparison.Greater, Text = "3000" } }, false, () => null,
                new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "test-model",
                (field, number) => { Check(categoryRead, "Numeric formatting queried root metadata"); return "3.000"; },
                (current, key) => { categoryRead = true; return HierarchyRecords(key); });
            windows.Add(window); window.ShowEditor(); Recalculate(window); Check(window.SavePreset("Category numeric"), "Category preset failed to save");
            var preset = (SelectionPreset)((ComboBox)Member(window, "savedFilters")).SelectedItem;
            categoryRead = false;
            Check(window.LoadPreset(preset) && categoryRead && window.Rules[1].Number == 3000 && SelectedIds(window) == "wall1,wall3", "Numeric preset did not restore its deferred category context");
        });
        Test("selection icon has a warm filled background and a larger viewport asset", delegate {
            var icon = SelectionIcon.Create(40);
            var image = new Image { Source = icon, Width = 40, Height = 40 };
            image.Measure(new Size(40, 40)); image.Arrange(new Rect(0, 0, 40, 40));
            var bitmap = new RenderTargetBitmap(40, 40, 96, 96, PixelFormats.Pbgra32); bitmap.Render(image);
            var pixels = new byte[40 * 40 * 4]; bitmap.CopyPixels(pixels, 40 * 4, 0);
            int center = (20 * 40 + 5) * 4;
            Check(pixels[center + 3] == 255 && pixels[center + 2] > pixels[center], "Icon has no opaque warm background");
            string output = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])), "select-elements-icon.png");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(output)) encoder.Save(file);
        });
        Test("headless previews render Available three then one", delegate { Render(args.Length == 0 ? "select-elements-preview.png" : args[0]); });
        Console.WriteLine("Tests: " + tests + "; failed: " + failures);
        if (Directory.Exists(presetRoot)) Directory.Delete(presetRoot, true);
        return failures == 0 ? 0 : 1;
    }
    static void DrainDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
    static void Render(string outputPath)
    {
        string beforePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath)), Path.GetFileNameWithoutExtension(outputPath) + "-available-3.png");
        RenderState(beforePath, new[] { Rule("category", "walls") }, 3);
        RenderState(outputPath, new[] { Rule("category", "walls"), Rule("family", "basic"), Rule("material", "wall100"),
            new SelectionRule { FieldKey = "name", Comparison = SelectionComparison.Equal, Text = "Wall A" } }, 1);
    }
    static void RenderWindow(SelectionWindow window, string outputPath)
    {
        var content = (Grid)window.Content; content.Margin = new Thickness(0); content.Width = 1240; content.Height = 680;
        content.Measure(new Size(1240,680)); content.Arrange(new Rect(0,0,1240,680)); content.UpdateLayout(); DrainDispatcher();
        if ((bool)Member(window, "editing")) Recalculate(window);
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1280,720,96,96,PixelFormats.Pbgra32); var visual = new DrawingVisual();
        using(var drawing = visual.RenderOpen()) {
            drawing.DrawRectangle(window.Background,null,new Rect(0,0,1280,720));
            drawing.DrawRectangle(new VisualBrush(content) { Stretch=Stretch.None,AlignmentX=AlignmentX.Left,AlignmentY=AlignmentY.Top },null,new Rect(20,20,1240,680));
        }
        bitmap.Render(visual); Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(outputPath))encoder.Save(file);
    }
    static void RenderState(string outputPath, IList<SelectionRule> rules, int expectedCount)
    {
        var ids = new Dictionary<string, string> { { "wall1", "100101" }, { "wall2", "100102" }, { "wall3", "100103" }, { "door1", "100201" } };
        var records = HierarchyRecords("walls").Concat(HierarchyRecords("doors")).Select(record => new SelectionRecord(ids[record.Id], record.Label, record.Get)).ToList();
        var window = new SelectionWindow(CategoryCatalog(), HierarchyFields, Parse, current => CategoryCatalog(), rules, false, () => null,
            new SelectionPresetStore(Path.Combine(presetRoot, Guid.NewGuid().ToString("N"))), "preview-model", null,
            (current, key) => records.Where(record => record.Get("category").Key == key).ToList());
        windows.Add(window); window.ShowEditor(); Recalculate(window);
        Check(window.SavePreset(expectedCount == 3 ? "Walls" : "Wall A"), "Preview preset could not be saved");
        var content = (Grid)window.Content;
        // The backdrop supplies the window's outer margin for this detached render.
        content.Margin = new Thickness(0);
        content.Width = 1240; content.Height = 680;
        content.Measure(new Size(1240, 680)); content.Arrange(new Rect(0, 0, 1240, 680)); content.UpdateLayout();
        Recalculate(window); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
        if (expectedCount == 1)
        {
            window.ShowProperties("Wall A", new[] {
                new InstanceProperty { Group = "Constraints", Name = "Base Constraint", Value = "Level 1" },
                new InstanceProperty { Group = "Constraints", Name = "Base Offset", Value = "0 mm" },
                new InstanceProperty { Group = "Identity Data", Name = "Comments", Value = "" },
                new InstanceProperty { Group = "Dimensions", Name = "Length", Value = "4,480 mm" }
            });
            content.UpdateLayout();
        }
        var backdrop = new DrawingVisual();
        using (DrawingContext context = backdrop.RenderOpen()) {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, 1280, 720));
            context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(20, 20, 1240, 680));
        }
        bitmap.Render(backdrop);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(outputPath)) encoder.Save(file);
        Console.WriteLine("Preview: " + Path.GetFullPath(outputPath));
        Check(Select(window).IsEnabled && window.SelectedRecords.Count == expectedCount, "Representative preview has incorrect result count");
        Check(new FileInfo(outputPath).Length > 10000, "Preview rendering was unexpectedly empty");
    }
}

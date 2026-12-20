using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using UIDocument = Autodesk.Revit.UI.UIDocument;
using DB = Autodesk.Revit.DB;
using IO = System.IO;

namespace BimTd.Revit
{
    internal sealed partial class ModifyFamiliesWindow
    {
        internal sealed class WorkRow
        {
            internal DB.ElementId TypeId;
            internal DB.ElementId[] Ids;
            internal string Original;
            public string Family { get; set; }
            public string Type { get; set; }
            public string Category { get; set; }
            public string Workset { get; set; }
            public int Count { get { return Ids.Length; } }
        }

        [System.Runtime.Serialization.DataContract]
        internal sealed class WorkRule
        {
            [System.Runtime.Serialization.DataMember] public string Name { get; set; }
            [System.Runtime.Serialization.DataMember] public string[] Categories;
            [System.Runtime.Serialization.DataMember] public string[] Fields;
            [System.Runtime.Serialization.DataMember] public string[] Tests;
            [System.Runtime.Serialization.DataMember] public string[] Values;
            public override string ToString() { return Name; }
            internal bool Matches(WorkRow row)
            {
                if (Categories != null && !Categories.Contains(row.Category)) return false;
                for (int i = 0; i < 2; i++)
                {
                    if (Fields[i] == "(none)") continue;
                    var value = Fields[i] == "Family Name" ? row.Family : Fields[i] == "Type Name" ? row.Type :
                        Fields[i] == "Category" ? row.Category : row.Original;
                    bool equal = string.Equals(value, Values[i], StringComparison.OrdinalIgnoreCase);
                    if (Tests[i] == "Contains" ? value.IndexOf(Values[i], StringComparison.OrdinalIgnoreCase) < 0 :
                        Tests[i] == "Equals To" ? !equal : equal) return false;
                }
                return true;
            }
        }

        static ComboBox Choices(params string[] values)
        {
            return new ComboBox { ItemsSource = values, SelectedIndex = 0, Height = 28 };
        }

        FrameworkElement WorksetsPanel()
        {
            DockPanel top, bottom;
            var layout = Page(out top, out bottom);
            var scopes = new[] { Area("Whole Model"), Area("Active View"), Area("Current Selection") };
            scopes[0].IsChecked = true;
            var manage = Button("Manage Workset");
            var reload = Button("Refresh");
            var keyword = Input(180, "Search worksets");
            Right(top, Field(keyword, "Search"));
            Right(top, manage);
            Right(top, reload);
            var radios = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var r in scopes) radios.Children.Add(r);
            top.Children.Add(radios);
            var save = Button("Apply");
            var reset = Button("Undo");
            var info = Label("");
            SetPrimary(save);
            Right(bottom, save);
            Right(bottom, reset);
            bottom.Children.Add(info);
            var left = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            layout.Children.Add(new ScrollViewer { Content = left, Width = 316, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var cats = new NameFilter("Categories");
            var ruleCats = new NameFilter("Categories");
            left.Children.Add(cats);
            var fields = new[] { Choices("Family Name", "Type Name", "Category", "Workset"),
                Choices("(none)", "Family Name", "Type Name", "Category", "Workset") };
            var tests = new[] { Choices("Equals To", "Not Equals To", "Contains"), Choices("Equals To", "Not Equals To", "Contains") };
            var values = new[] { Input(double.NaN, "Filter value"), Input(double.NaN, "And value") };
            var create = Button("New");
            var open = Button("Open");
            var write = Button("Save");
            var use = Button("Apply");
            foreach (var b in new[] { create, open, write, use }) { b.MinWidth = 54; b.Padding = new Thickness(5, 0, 5, 0); }
            left.Children.Add(Section("Define Rule", ruleCats, Label("Filter By"), fields[0], tests[0], values[0],
                Label("And By"), fields[1], tests[1], values[1], Actions(create, open, write, use)));
            var rules = new ListBox { Height = 94 };
            var filterRules = Input(double.NaN, "Search rules");
            left.Children.Add(Section("Rules", Field(filterRules, "Search rules"), rules));
            var grid = Table(false);
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            grid.Columns.Add(Column("Family Name", "Family", 210, true));
            grid.Columns.Add(Column("Type Name", "Type", 210, true));
            var column = new DataGridComboBoxColumn { Header = "Workset", Width = 180, SortMemberPath = "Workset",
                SelectedItemBinding = new Binding("Workset") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } };
            grid.Columns.Add(column);
            grid.Columns.Add(Column("Count", "Count", 86, true));
            Prepare(grid);
            layout.Children.Add(grid);
            var data = new List<WorkRow>();
            var names = new Dictionary<string, int>();
            WorkRule active = null;
            Action counts = () =>
            {
                int changed = data.Where(r => r.Workset != r.Original).Sum(r => r.Count);
                save.IsEnabled = reset.IsEnabled = changed > 0;
                if (data.Count > 0) info.Text = grid.Items.Cast<WorkRow>().Sum(r => r.Count) + " elements   |   " +
                    grid.SelectedItems.Count + " selected rows   |   " + changed + " changes";
            };
            Action filter = () =>
            {
                if (grid.ItemsSource == null) return;
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                var view = CollectionViewSource.GetDefaultView(grid.ItemsSource);
                view.Filter = o =>
                {
                    var row = (WorkRow)o;
                    return cats.Includes(row.Category) && (active == null || active.Matches(row)) &&
                        (row.Family + " " + row.Type + " " + row.Category + " " + row.Workset)
                            .IndexOf(keyword.Text, StringComparison.OrdinalIgnoreCase) >= 0;
                };
                view.Refresh();
                counts();
            };
            grid.SelectionChanged += (s, e) => counts();
            cats.Changed = filter;
            ruleCats.Changed = () => {};
            keyword.TextChanged += (s, e) => filter();
            // Snapshot the selection before WPF starts editing the workset cell.
            WorkRow[] batch = null;
            grid.PreviewMouseLeftButtonDown += (s, e) =>
            {
                var cell = RevitTableLayout.FindCell(e.OriginalSource as DependencyObject);
                if (cell == null || cell.Column != column || !(cell.DataContext is WorkRow) ||
                    System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None) return;
                batch = grid.SelectedItems.Contains(cell.DataContext) ? grid.SelectedItems.Cast<WorkRow>().ToArray() :
                    new[] { (WorkRow)cell.DataContext };
                if (cell.IsEditing) { batch = null; return; }
                grid.CurrentCell = new DataGridCellInfo(cell.DataContext, column);
                grid.BeginEdit();
                e.Handled = true;
            };
            grid.CellEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(counts));
            grid.PreparingCellForEdit += (s, e) =>
            {
                var box = (ComboBox)e.EditingElement;
                var targets = batch ?? new[] { (WorkRow)e.Row.Item };
                batch = null;
                box.DropDownClosed += (o, a) =>
                {
                    var choice = box.SelectedItem as string;
                    if (choice == null || !names.ContainsKey(choice)) return;
                    foreach (var r in targets) r.Workset = choice;
                    Dispatcher.BeginInvoke(new Action(filter));
                };
                box.IsDropDownOpen = true;
            };
            int loadedArea = 0;
            bool restoring = false;
            Action refresh = () =>
            {
                if (restoring) return;
                if (data.Any(r => r.Workset != r.Original) && !Confirm("Discard pending workset assignments and refresh?"))
                {
                    restoring = true;
                    scopes[loadedArea].IsChecked = true;
                    restoring = false;
                    return;
                }
                int area = Array.FindIndex(scopes, r => r.IsChecked == true);
                InRevit(ui =>
                {
                    Dictionary<string, int> choices;
                    try { data = WorkRows(ui, area, out choices); }
                    catch
                    {
                        restoring = true;
                        scopes[loadedArea].IsChecked = true;
                        restoring = false;
                        throw;
                    }
                    loadedArea = area;
                    names = choices;
                    column.ItemsSource = names.Keys.OrderBy(v => v).ToArray();
                    grid.ItemsSource = data;
                    cats.Reset(data.Select(r => r.Category));
                    ruleCats.Reset(data.Select(r => r.Category));
                    active = null;
                    info.Text = ui.Document.IsWorkshared ? "No editable elements in this scope." : "Worksharing is off. Use Manage Workset to set it up in Revit.";
                    filter();
                });
            };
            foreach (var r in scopes) r.Checked += (s, e) => refresh();
            reload.Click += (s, e) => refresh();
            manage.Click += (s, e) => InRevit(ui =>
            {
                var command = Autodesk.Revit.UI.RevitCommandId.LookupPostableCommandId(Autodesk.Revit.UI.PostableCommand.Worksets);
                if (!ui.Application.CanPostCommand(command)) throw new InvalidOperationException("Worksets are unavailable for this document.");
                ui.Application.PostCommand(command);
                info.Text = "Refresh after changing worksets in Revit.";
            });
            reset.Click += (s, e) => { foreach (var r in data) r.Workset = r.Original; filter(); };
            save.Click += (s, e) =>
            {
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                var edits = data.Where(r => r.Original != r.Workset).ToList();
                if (edits.Count == 0 || !Confirm("Change workset for " + edits.Sum(r => r.Count) + " elements, including any hidden by filters?")) return;
                InRevit(ui =>
                {
                    SetWorksets(ui.Document, edits, names);
                    foreach (var r in edits) r.Original = r.Workset;
                    filter();
                    info.Text = "Updated " + edits.Sum(r => r.Count) + " elements. Refresh to regroup the list.";
                });
            };
            Func<WorkRule> read = () => new WorkRule {
                Name = fields[0].Text + " " + tests[0].Text + " " + values[0].Text,
                Categories = ruleCats.Selection, Fields = fields.Select(b => b.Text).ToArray(),
                Tests = tests.Select(b => b.Text).ToArray(), Values = values.Select(b => b.Text).ToArray() };
            create.Click += (s, e) =>
            {
                active = null;
                rules.SelectedIndex = -1;
                ruleCats.Selection = null;
                foreach (var f in fields.Concat(tests)) f.SelectedIndex = 0;
                foreach (var v in values) v.Clear();
                filter();
            };
            rules.SelectionChanged += (s, e) =>
            {
                active = rules.SelectedItem as WorkRule;
                if (active != null)
                {
                    ruleCats.Selection = active.Categories;
                    for (int i = 0; i < 2; ++i)
                    {
                        fields[i].SelectedItem = active.Fields[i];
                        tests[i].SelectedItem = active.Tests[i];
                        values[i].Text = active.Values[i];
                    }
                }
                filter();
            };
            filterRules.TextChanged += (s, e) => rules.Items.Filter = o => o.ToString().IndexOf(filterRules.Text, StringComparison.OrdinalIgnoreCase) >= 0;
            Action<WorkRule> add = rule =>
            {
                filterRules.Clear();
                rules.Items.Add(rule);
                rules.SelectedItem = rule;
            };
            use.Click += (s, e) => add(read());
            write.Click += (s, e) =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Workset rule|*.json", FileName = "Workset rule" };
                try { if (dialog.ShowDialog(this) == true) IO.File.WriteAllText(dialog.FileName, BimTd.Core.JsonCodec.Write(read())); }
                catch (Exception ex) { Alert(ex.Message); }
            };
            open.Click += (s, e) =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Workset rule|*.json" };
                if (dialog.ShowDialog(this) != true) return;
                try
                {
                    var rule = BimTd.Core.JsonCodec.Read<WorkRule>(IO.File.ReadAllText(dialog.FileName));
                    if (string.IsNullOrWhiteSpace(rule.Name) || rule.Fields.Length != 2 || rule.Tests.Length != 2 ||
                        rule.Values.Length != 2 || Enumerable.Range(0, 2).Any(i => !fields[i].Items.Contains(rule.Fields[i]) ||
                        !tests[i].Items.Contains(rule.Tests[i]) || rule.Values[i] == null)) throw new IO.InvalidDataException();
                    add(rule);
                }
                catch (Exception) { Alert("Choose a valid bimTD workset rule."); }
            };
            counts();
            refresh();
            return layout;
        }

        static List<WorkRow> WorkRows(UIDocument ui, int area, out Dictionary<string, int> names)
        {
            var doc = ui.Document;
            names = new Dictionary<string, int>();
            if (!doc.IsWorkshared) return new List<WorkRow>();
            using (var sets = new DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset))
                foreach (var set in sets) names.Add(set.Name, set.Id.IntegerValue);
            var worksets = names.ToDictionary(p => p.Value, p => p.Key);
            if (area == 2 && ui.Selection.GetElementIds().Count == 0) return new List<WorkRow>();
            using (var elements = area == 2 ? new DB.FilteredElementCollector(doc, ui.Selection.GetElementIds()) :
                area == 1 ? new DB.FilteredElementCollector(doc, ui.ActiveView.Id) : new DB.FilteredElementCollector(doc))
            {
                var query = elements.WhereElementIsNotElementType().Where(r => r.Category != null &&
                    worksets.ContainsKey(r.WorksetId.IntegerValue) && r.GetTypeId() != DB.ElementId.InvalidElementId &&
                    r.get_Parameter(DB.BuiltInParameter.ELEM_PARTITION_PARAM) != null &&
                    !r.get_Parameter(DB.BuiltInParameter.ELEM_PARTITION_PARAM).IsReadOnly);
                return query.GroupBy(r => new { Type = r.GetTypeId(), Category = r.Category.Name, Work = r.WorksetId.IntegerValue })
                    .Select(g =>
                    {
                        var t = (DB.ElementType)doc.GetElement(g.Key.Type);
                        return new WorkRow { Family = t.FamilyName, Type = t.Name, Category = g.Key.Category,
                            TypeId = t.Id, Ids = g.Select(el => el.Id).ToArray(), Workset = worksets[g.Key.Work], Original = worksets[g.Key.Work] };
                    }).OrderBy(r => r.Family).ThenBy(r => r.Type).ToList();
            }
        }

        static void SetWorksets(DB.Document doc, IList<WorkRow> changes, IDictionary<string, int> names)
        {
            ModifyFamiliesService.Modify(doc, "Assign worksets", () =>
            {
                foreach (var row in changes)
                {
                    int id = names[row.Workset];
                    var set = doc.GetWorksetTable().GetWorkset(new DB.WorksetId(id));
                    if (set == null || set.Name != row.Workset) throw new InvalidOperationException("Refresh the worksets first.");
                    foreach (var item in row.Ids)
                    {
                        var element = doc.GetElement(item);
                        if (element == null || element.GetTypeId() != row.TypeId || element.WorksetId.IntegerValue != names[row.Original] ||
                            !element.get_Parameter(DB.BuiltInParameter.ELEM_PARTITION_PARAM).Set(id))
                            throw new InvalidOperationException("Element changed or locked. Refresh and try again. ID " + RevitDispatcher.Id(item));
                    }
                }
            });
        }
    }
}

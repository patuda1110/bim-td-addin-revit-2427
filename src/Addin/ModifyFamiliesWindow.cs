using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal sealed partial class ModifyFamiliesWindow : RevitToolWindow
    {
        internal const string ButtonName = "Modify Families";
        const string Caption = "bimTD - " + ButtonName;
        readonly DataGrid table = Table(false);
        readonly ComboBox group = new ComboBox { Height = 28 };
        readonly ComboBox target = new ComboBox { Height = 28 };
        readonly RadioButton[] areas = { Area("All Families"), Area("Active View"), Area("Selected Families") };
        readonly TextBox search = Input(210, "Search");
        readonly TextBox find = Input(double.NaN, "Find"), replace = Input(double.NaN, "Replace");
        readonly TextBox prefix = Input(double.NaN, "Prefix"), suffix = Input(double.NaN, "Suffix");
        readonly ToggleButton match = new ToggleButton { Content = "Aa", IsChecked = true, Width = 34, ToolTip = "Match case" };
        readonly Button next = Button("Find Next"), all = Button("Find All");
        readonly Button one = Button("Replace"), every = Button("Replace All");
        readonly Button prefixSelected = Button("Selected"), prefixAll = Button("All");
        readonly Button suffixSelected = Button("Selected"), suffixAll = Button("All");
        readonly Button changeCategory = Button("Change Category"), goToView = Button("Go to View");
        readonly Button convertInPlace = Button("Convert In-Place"), apply = Button("Apply"), undo = Button("Undo");
        readonly TextBlock count = Label(""), notice = Label(""), noRows = Label("No matching families.");
        readonly HashSet<ElementId> placed = new HashSet<ElementId>(), tracked = new HashSet<ElementId>();
        readonly Stack<Action> history = new Stack<Action>();
        readonly NameFilter categories = new NameFilter("Categories"), names = new NameFilter("Families");
        ModifyFamilyScope current;
        IList<ModifyFamilyRow> rows;
        ModifyFamilyRow[] entities;
        ModifyFamilyChange[] changes = new ModifyFamilyChange[0];
        Dictionary<ElementId, ModifyFamilyRow> rowsById;
        Action<FamilyTarget, FamilyScope> requestScope;
        bool busy, canConvert, syncing;
        string[] words = new string[0];

        internal ModifyFamiliesWindow(IList<ModifyFamilyRow> families, Action<IList<ModifyFamilyRow>> category,
            Action<IList<ModifyFamilyChange>> applyChanges, Action<ModifyFamilyRow> navigate, Action<ModifyFamilyRow> convert,
            ModifyFamilyScope scope, Action<FamilyTarget, FamilyScope> changeScope, Action<Action<Autodesk.Revit.UI.UIDocument>> queue = null)
        {
            requestScope = changeScope;
            Setup(this, 1140, 760, 880, 480);
            var layout = new DockPanel();
            InitializeTabs(layout, queue);
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            DockPanel.SetDock(top, Dock.Top);
            layout.Children.Add(top);
            foreach (var radio in areas)
            {
                top.Children.Add(radio);
                radio.Checked += (s, e) => RequestRefresh();
            }
            var refresh = Button("↻");
            refresh.MinWidth = 34;
            refresh.FontSize = 17;
            refresh.Padding = new Thickness(4, 0, 4, 0);
            refresh.Foreground = Brushes.Chocolate;
            refresh.ToolTip = "Reload from Revit";
            refresh.Click += (s, e) => RequestRefresh();
            var file = Button("Export  ▾");
            var menu = new ContextMenu { PlacementTarget = file, Placement = PlacementMode.Bottom };
            foreach (string operation in new[] { "Export to Excel", "Element IDs to CSV", "Import From Excel" })
            {
                var option = new MenuItem { Header = operation };
                option.Click += (s, e) => Exchange(operation);
                menu.Items.Add(option);
            }
            file.Click += (s, e) => menu.IsOpen = true;
            var tools = Actions(refresh, file);
            tools.Margin = new Thickness(0, 0, 8, 0);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(tools);
            right.Children.Add(Field(search, "Search"));
            top.Children.Add(right);
            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            var status = new DockPanel();
            status.Children.Add(count);
            notice.TextTrimming = TextTrimming.CharacterEllipsis;
            status.Children.Add(notice);
            footer.Children.Add(status);
            var actions = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            actions.Children.Add(goToView);
            actions.Children.Add(changeCategory);
            actions.Children.Add(convertInPlace);
            var save = Actions(undo, apply);
            save.Margin = new Thickness(0);
            SetPrimary(apply);
            actions.Children.Add(save);
            footer.Children.Add(actions);

            var left = new StackPanel { Margin = new Thickness(0, 0, 9, 0) };
            var scroll = new ScrollViewer { Width = 316, Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            layout.Children.Add(scroll);
            group.ItemsSource = new[] { "Loadable Families", "System Families", "Model Groups", "Assemblies", "Model In-Place" };
            target.ItemsSource = new[] { "Family Name", "Type Name" };
            group.SelectionChanged += (s, e) => RequestRefresh();
            target.SelectionChanged += (s, e) => UpdateActions();
            categories.Changed = () => { ResetNames(); Filter(); };
            names.Changed = Filter;
            left.Children.Add(Section("Families", group, categories, names, target));
            var line = new DockPanel();
            DockPanel.SetDock(match, Dock.Right);
            line.Children.Add(match);
            line.Children.Add(Field(find, "Find..."));
            left.Children.Add(Section("Find and Replace", line, Actions(next, all), Field(replace, "Replace..."), Actions(one, every)));
            left.Children.Add(Section("Prefix/Suffix", Field(prefix, "Prefix..."), Actions(prefixSelected, prefixAll),
                Field(suffix, "Suffix..."), Actions(suffixSelected, suffixAll)));
            var clear = Button("Clear");
            clear.Click += (s, e) => { find.Clear(); replace.Clear(); prefix.Clear(); suffix.Clear(); ShowNotice(null, false); };
            var clearPanel = Actions(clear);
            clearPanel.Margin = new Thickness(0, 6, 0, 0);
            left.Children.Add(clearPanel);
            var main = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            layout.Children.Add(main);
            main.Children.Add(table);
            noRows.HorizontalAlignment = HorizontalAlignment.Center;
            noRows.Foreground = Brushes.DimGray;
            main.Children.Add(noRows);
            var familyColumn = Column("Family Name", "FamilyText", 270, false);
            var typeColumn = Column("Type Name", "TypeText", 280, false);
            table.Columns.Add(familyColumn);
            table.Columns.Add(typeColumn);
            table.Columns.Add(Column("Category", "DisplayCategory", 185, true));
            table.RowHeight = 24;
            table.IsSynchronizedWithCurrentItem = false;
            RevitTableLayout.Apply(table, extraHeaderWidth: column => 24);
            var header = SortableHeader(table.ColumnHeaderStyle);
            foreach (var column in table.Columns) column.HeaderStyle = header;
            foreach (string property in new[] { "Pending", "MatchesRevitSelection" })
            {
                var mark = new MultiDataTrigger();
                mark.Conditions.Add(new System.Windows.Condition(new Binding(property), true));
                mark.Conditions.Add(new System.Windows.Condition(new Binding("IsSelected") { RelativeSource = RelativeSource.Self }, false));
                mark.Setters.Add(new Setter(Control.BackgroundProperty, property == "Pending" ?
                    new SolidColorBrush(Color.FromRgb(255, 232, 209)) : Brushes.LightCyan));
                table.CellStyle.Triggers.Add(mark);
            }
            familyColumn.CellStyle = LockedCells(table, "CanEditFamily");
            typeColumn.CellStyle = LockedCells(table, "CanEditType");
            RevitTableLayout.EditOnDoubleClick(table, familyColumn);
            RevitTableLayout.EditOnDoubleClick(table, typeColumn);
            table.BeginningEdit += (s, e) =>
            {
                var row = (ModifyFamilyRow)e.Row.Item;
                if (e.Column == familyColumn ? !row.CanEditFamily : !row.CanEditType) e.Cancel = true;
            };
            table.CellEditEnding += (s, e) =>
            {
                if (e.EditAction != DataGridEditAction.Commit) return;
                var row = (ModifyFamilyRow)e.Row.Item;
                var item = e.Column == familyColumn ? row.FamilyRow : row;
                var old = item.Name;
                string value = ((TextBox)e.EditingElement).Text;
                if (old == value) return;
                item.Name = value;
                history.Push(() => item.Name = old);
                Recount();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (table.CurrentCell.IsValid && table.CurrentCell.Column.GetCellContent(table.CurrentCell.Item) is TextBox)
                        return;
                    Filter();
                }));
            };
            table.SelectionChanged += (s, e) => UpdateActions();
            PreviewMouseDown += (s, e) =>
            {
                var source = e.OriginalSource as DependencyObject;
                if (tabs.SelectedIndex != 2 || IsCaptionSource(source)) return;
                while (source != null)
                {
                    if (source is DataGridCell || source is ButtonBase || source is TextBoxBase ||
                        source is ComboBox || source is ScrollBar || source is Thumb) return;
                    source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
                }
                if (CommitEdit()) RevitTableLayout.ClearSelection(table);
            };
            search.TextChanged += (s, e) => { words = search.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); Filter(); };
            foreach (var field in new[] { find, prefix, suffix }) field.TextChanged += (s, e) => UpdateActions();
            next.Click += (s, e) => Find(false, false);
            all.Click += (s, e) => Find(true, false);
            one.Click += (s, e) => Find(false, true);
            every.Click += (s, e) => Find(true, true);
            prefixSelected.Click += (s, e) => Affix(true, false);
            prefixAll.Click += (s, e) => Affix(true, true);
            suffixSelected.Click += (s, e) => Affix(false, false);
            suffixAll.Click += (s, e) => Affix(false, true);
            undo.Click += (s, e) => { if (CommitEdit() && history.Count > 0) { history.Pop()(); RefreshDraft(); } };
            changeCategory.Click += (s, e) => { if (CommitEdit()) category(SelectedOwners()); };
            apply.Click += (s, e) => { if (CommitEdit() && changes.Length > 0) applyChanges(changes); };
            goToView.Click += (s, e) => { var row = NavigationRow(); if (row != null) navigate(row); };
            convertInPlace.Click += (s, e) => { var row = NavigationRow(); if (row != null) convert(row); };
            ChangeScope(scope, families);
        }

        static RadioButton Area(string text)
        {
            return new RadioButton { Content = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        }

        static Grid Field(TextBox box, string hint)
        {
            var grid = new Grid();
            box.Margin = new Thickness(0);
            box.Height = 30;
            grid.Children.Add(box);
            var label = Label(hint);
            label.Foreground = Brushes.Gray;
            label.IsHitTestVisible = false;
            label.Margin = new Thickness(8, 0, 0, 0);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(label);
            box.TextChanged += (s, e) => label.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            return grid;
        }

        static GroupBox Section(string label, params FrameworkElement[] fields)
        {
            var panel = new StackPanel();
            foreach (var field in fields)
            {
                field.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(field);
            }
            return new GroupBox { Header = label, Content = panel, Padding = new Thickness(6, 0, 6, 6),
                Margin = new Thickness(0, 0, 0, 4) };
        }

        sealed class NameFilter : Button
        {
            internal Action Changed;
            readonly string label;
            string[] options = new string[0];
            HashSet<string> selected;
            internal NameFilter(string label)
            {
                this.label = label;
                ShowCount();
                Height = 28;
                HorizontalContentAlignment = HorizontalAlignment.Left;
                Padding = new Thickness(6, 0, 6, 0);
                Click += (s, e) => OpenList();
            }
            internal string[] Selection
            {
                get { return selected == null ? null : selected.ToArray(); }
                set { selected = value == null ? null : new HashSet<string>(value); ShowCount(); }
            }
            internal bool Includes(string value) { return selected == null || selected.Contains(value); }
            internal void Reset(IEnumerable<string> values)
            {
                options = values.Distinct().OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase).ToArray();
                selected = null;
                ShowCount();
            }
            void ShowCount()
            {
                IsEnabled = options.Length > 0;
                Content = (selected == null ? "All " + label : label + " (" + selected.Count + ")") + "   ▾";
            }
            void OpenList()
            {
                var panel = new StackPanel { Margin = new Thickness(6) };
                var all = new CheckBox { Content = "All " + label, IsChecked = selected == null, Margin = new Thickness(3) };
                panel.Children.Add(all);
                var list = new StackPanel();
                panel.Children.Add(new ScrollViewer { MaxHeight = 260, Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                var popup = new Popup { PlacementTarget = this, Placement = PlacementMode.Bottom, StaysOpen = false,
                    Child = new Border { MinWidth = ActualWidth, Background = Brushes.White, BorderThickness = new Thickness(1),
                        BorderBrush = Brushes.DarkGray, Child = panel } };
                var boxes = options.Select(v => new CheckBox { Content = v, IsChecked = Includes(v), Margin = new Thickness(3) }).ToArray();
                Action update = () =>
                {
                    selected = boxes.All(b => b.IsChecked == true) ? null :
                        new HashSet<string>(boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Content));
                    all.IsChecked = selected == null;
                    ShowCount();
                    Changed();
                };
                all.Click += (s, e) => { foreach (var box in boxes) box.IsChecked = all.IsChecked; update(); };
                foreach (var box in boxes)
                {
                    list.Children.Add(box);
                    box.Click += (s, e) => update();
                }
                popup.IsOpen = true;
            }
        }

        void RequestRefresh()
        {
            if (syncing || current == null) return;
            if (busy || !CommitEdit() || (changes.Length > 0 && MessageBox.Show(this,
                "Discard pending changes and reload families?", Caption, MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes))
            {
                SyncScope();
                return;
            }
            int index = Array.FindIndex(areas, r => r.IsChecked == true);
            if (index >= 0 && group.SelectedIndex >= 0)
                requestScope((FamilyTarget)group.SelectedIndex, (FamilyScope)index);
        }

        void SyncScope()
        {
            syncing = true;
            group.SelectedIndex = (int)current.Target;
            areas[(int)current.Scope].IsChecked = true;
            syncing = false;
        }

        internal void ChangeScope(ModifyFamilyScope scope, IList<ModifyFamilyRow> families)
        {
            current = scope;
            SyncScope();
            target.SelectedIndex = scope.Target == FamilyTarget.LoadableType || !scope.Types ? 0 : 1;
            target.IsEnabled = scope.Target == FamilyTarget.LoadableType;
            convertInPlace.Visibility = scope.Types ? Visibility.Collapsed : Visibility.Visible;
            changeCategory.Visibility = target.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            search.Clear();
            ShowNotice(null, false);
            SetRows(families, false);
        }

        static string OriginalFamily(ModifyFamilyRow r) { return r.FamilyRow == null ? r.FamilyName : r.FamilyRow.OriginalName; }

        void ResetNames()
        {
            names.Reset(rows.Where(r => categories.Includes(r.OriginalCategory.Name)).Select(OriginalFamily));
        }

        internal void SetRows(IList<ModifyFamilyRow> families, bool keepDraft)
        {
            if (rows != null) CommitEdit();
            var drafts = keepDraft ? changes.ToDictionary(c => c.Id) : new Dictionary<ElementId, ModifyFamilyChange>();
            history.Clear();
            rows = families;
            rowsById = rows.ToDictionary(r => r.Id);
            entities = rows.Concat(rows.Select(r => r.Owner).Where(r => r != null)).Distinct().ToArray();
            foreach (var row in entities)
            {
                ModifyFamilyChange change;
                if (drafts.TryGetValue(row.Id, out change) && change.OriginalName == row.OriginalName &&
                    change.OriginalCategory.Id == row.OriginalCategory.Id && row.CanRename)
                {
                    row.Name = change.NewName;
                    if (row.CanChangeCategory) row.SetCategory(change.NewCategory);
                }
                row.MatchesRevitSelection = tracked.Contains(row.Id);
            }
            if (drafts.Count > 0)
            {
                history.Push(() => { foreach (var r in entities) { r.Name = r.OriginalName; r.SetCategory(r.OriginalCategory); } });
                if (entities.Count(r => r.Changed) != drafts.Count)
                    ShowNotice("Some items changed in Revit. Review the remaining edits.", true);
            }
            var selectedCategories = keepDraft ? categories.Selection : null;
            var selectedFamilies = keepDraft ? names.Selection : null;
            categories.Reset(rows.Select(r => r.OriginalCategory.Name));
            categories.Selection = selectedCategories;
            ResetNames();
            names.Selection = selectedFamilies;
            table.ItemsSource = rows.ToList();
            var view = CollectionViewSource.GetDefaultView(table.ItemsSource);
            view.Filter = item =>
            {
                var r = (ModifyFamilyRow)item;
                return categories.Includes(r.OriginalCategory.Name) && names.Includes(OriginalFamily(r)) &&
                    words.All(word => new[] { r.FamilyText, r.TypeText, r.DisplayCategory }.Any(v =>
                        v != null && v.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0));
            };
            view.Refresh();
            Recount();
            RevitTableLayout.RefreshWidths(table);
        }

        void Filter()
        {
            if (rows == null || !CommitEdit()) return;
            CollectionViewSource.GetDefaultView(table.ItemsSource).Refresh();
            RevitTableLayout.RefreshWidths(table);
            UpdateActions();
        }

        void Recount()
        {
            changes = entities.Where(r => r.Changed).Select(r => r.ToChange()).ToArray();
            UpdateActions();
        }

        void RefreshDraft()
        {
            ShowNotice(null, false);
            Recount();
            Filter();
        }

        IEnumerable<ModifyFamilyRow> Visible(bool selected)
        {
            return selected ? table.SelectedItems.Cast<ModifyFamilyRow>() : table.Items.Cast<ModifyFamilyRow>();
        }

        ModifyFamilyRow[] SelectedOwners()
        {
            return Visible(true).Select(r => r.FamilyRow).Where(r => r != null).Distinct().ToArray();
        }

        ModifyFamilyRow TargetOf(ModifyFamilyRow row) { return target.SelectedIndex == 0 ? row.FamilyRow : row; }

        void Stage(IDictionary<ModifyFamilyRow, string> values)
        {
            var before = values.Where(kv => kv.Key.Name != kv.Value && kv.Key.CanRename).ToDictionary(kv => kv.Key, kv => kv.Key.Name);
            if (before.Count == 0) { ShowNotice("No names changed.", false); return; }
            history.Push(() => { foreach (var pair in before) pair.Key.Name = pair.Value; });
            foreach (var item in before.Keys) item.Name = values[item];
            RefreshDraft();
        }

        void Affix(bool first, bool allRows)
        {
            if (!CommitEdit()) return;
            string text = first ? prefix.Text : suffix.Text;
            Stage(Visible(!allRows).Select(TargetOf).Where(r => r != null).Distinct().ToDictionary(r => r, r =>
                first ? (r.Name.StartsWith(text, StringComparison.Ordinal) ? r.Name : text + r.Name) :
                    (r.Name.EndsWith(text, StringComparison.Ordinal) ? r.Name : r.Name + text)));
        }

        void Find(bool many, bool change)
        {
            if (!CommitEdit() || find.Text.Length == 0) return;
            var comparison = match.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var list = Visible(false).Where(r => TargetOf(r) != null && TargetOf(r).Name.IndexOf(find.Text, comparison) >= 0).ToList();
            if (list.Count == 0) { ShowNotice("No matching names.", false); return; }
            ShowNotice(null, false);
            if (!many)
            {
                int i = list.IndexOf(table.SelectedItem as ModifyFamilyRow);
                list = new List<ModifyFamilyRow> { list[i < 0 ? 0 : change ? i : (i + 1) % list.Count] };
            }
            table.UnselectAll();
            if (list.Count == table.Items.Count) table.SelectAll();
            else foreach (var row in list) table.SelectedItems.Add(row);
            table.ScrollIntoView(list.First());
            if (!change) return;
            var values = new Dictionary<ModifyFamilyRow, string>();
            foreach (var item in list.Select(TargetOf).Distinct())
            {
                int start = 0, pos;
                var value = new System.Text.StringBuilder();
                while ((pos = item.Name.IndexOf(find.Text, start, comparison)) >= 0)
                {
                    value.Append(item.Name, start, pos - start).Append(replace.Text);
                    start = pos + find.Text.Length;
                }
                values.Add(item, value.Append(item.Name.Substring(start)).ToString());
            }
            Stage(values);
        }

        void Exchange(string operation)
        {
            if (!CommitEdit()) return;
            try
            {
                if (operation == "Import From Excel")
                {
                    var open = new Microsoft.Win32.OpenFileDialog { Filter = "Excel workbook|*.xlsx" };
                    if (open.ShowDialog(this) == true) Stage(FamilyWorkbook.Read(open.FileName, rows));
                    return;
                }
                var visible = Visible(false).ToArray();
                if (visible.Length == 0) { ShowNotice("No visible items to export.", false); return; }
                bool csv = operation == "Element IDs to CSV";
                var save = new Microsoft.Win32.SaveFileDialog { FileName = csv ? "Element IDs" : "Families",
                    Filter = csv ? "CSV|*.csv" : "Excel workbook|*.xlsx" };
                if (save.ShowDialog(this) != true) return;
                FamilyWorkbook.Write(save.FileName, visible, csv);
                ShowNotice("Exported " + visible.Length + " rows.", false);
            }
            catch (Exception error) { ShowNotice(error.Message, true); }
        }

        void UpdateActions()
        {
            if (rows == null) return;
            bool some = table.SelectedItems.Count > 0, any = table.HasItems;
            noRows.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            next.IsEnabled = all.IsEnabled = one.IsEnabled = every.IsEnabled = any && find.Text.Length > 0;
            prefixAll.IsEnabled = any && prefix.Text.Length > 0;
            prefixSelected.IsEnabled = some && prefixAll.IsEnabled;
            suffixAll.IsEnabled = any && suffix.Text.Length > 0;
            suffixSelected.IsEnabled = some && suffixAll.IsEnabled;
            changeCategory.IsEnabled = some && Visible(true).All(r => r.FamilyRow != null && r.FamilyRow.CanChangeCategory);
            apply.IsEnabled = changes.Length > 0;
            undo.IsEnabled = history.Count > 0;
            var row = NavigationRow();
            goToView.IsEnabled = row != null && placed.Contains(row.Id);
            convertInPlace.IsEnabled = goToView.IsEnabled && canConvert && row.IsInPlace;
            count.Text = table.Items.Count + " found   |   " + table.SelectedItems.Count + " selected   |   " + changes.Length + " changes";
            if (notice.Visibility == Visibility.Collapsed || Equals(notice.Tag, "hint"))
            {
                var text = row == null ? null : row.EditHint ?? (row.Owner == null ? null : row.Owner.EditHint);
                ShowNotice(text, false);
                notice.Tag = "hint";
                notice.Foreground = Brushes.Chocolate;
            }
        }

        internal void SetBusy(bool value)
        {
            if (busy == value) return;
            busy = value;
            tabs.IsEnabled = !busy && step == null;
            if (!busy) SyncScope();
            UpdateActions();
        }

        ModifyFamilyRow NavigationRow()
        {
            if (table.SelectedItems.Count == 1) return table.SelectedItem as ModifyFamilyRow;
            if (table.SelectedItems.Count == 0 && tracked.Count == 1)
                return table.Items.Cast<ModifyFamilyRow>().FirstOrDefault(row => tracked.Contains(row.Id));
            return null;
        }

        internal void SetPlacements(IEnumerable<ElementId> ids, bool writable)
        {
            placed.Clear();
            placed.UnionWith(ids);
            canConvert = writable;
            UpdateActions();
        }

        internal void TrackSelection(ICollection<ElementId> ids)
        {
            if (tracked.SetEquals(ids)) return;
            var previouslyTracked = tracked.ToArray();
            tracked.Clear();
            tracked.UnionWith(ids);
            foreach (var id in previouslyTracked.Concat(ids).Distinct())
            {
                ModifyFamilyRow row;
                if (rowsById.TryGetValue(id, out row)) row.MatchesRevitSelection = tracked.Contains(id);
            }
            if (tracked.Count > 0)
            {
                var first = table.Items.Cast<ModifyFamilyRow>().FirstOrDefault(row => row.MatchesRevitSelection);
                if (first != null) table.ScrollIntoView(first);
            }
            UpdateActions();
        }

        bool CommitEdit()
        {
            return table.CommitEdit(DataGridEditingUnit.Cell, true) && table.CommitEdit(DataGridEditingUnit.Row, true);
        }

        internal void EditCategories(IList<ModifyFamilyRow> selected, IList<ModifyFamilyCategory> options)
        {
            if (options.Count == 0)
            {
                ShowNotice("The selected families have no compatible category in common.", true);
                return;
            }
            var dialog = new CategoryDraft(options, selected.Count) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                var before = selected.ToDictionary(r => r, r => r.ToChange().NewCategory);
                history.Push(() => { foreach (var pair in before) pair.Key.SetCategory(pair.Value); });
                foreach (var row in selected) row.SetCategory(dialog.Category);
                RefreshDraft();
            }
        }

        internal void ShowNotice(string message, bool error)
        {
            notice.Tag = null; notice.ToolTip = notice.Text = message ?? "";
            notice.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
            notice.Foreground = error ? Brushes.Firebrick : Brushes.DimGray;
        }

        static Style LockedCells(DataGrid grid, string property)
        {
            var style = new Style(typeof(DataGridCell), grid.CellStyle);
            var locked = new DataTrigger { Binding = new Binding(property), Value = false };
            locked.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.DimGray));
            locked.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(239, 240, 242))));
            locked.Setters.Add(new Setter(ToolTipProperty, new Binding("EditHint")));
            style.Triggers.Add(locked);
            return style;
        }

        static Style SortableHeader(Style basis)
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(218, 222, 227)));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 1, 1));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 246, 248)));
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            panel.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            panel.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            panel.SetValue(MarginProperty, new Thickness(6, 0, 8, 0));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter), "HeaderLabel");
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            panel.AppendChild(presenter);
            var marker = new FrameworkElementFactory(typeof(Path), "SortMarker");
            marker.SetValue(WidthProperty, 14.0);
            marker.SetValue(HeightProperty, 14.0);
            marker.SetValue(MarginProperty, new Thickness(5, 0, 0, 0));
            marker.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            marker.SetValue(Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(198, 90, 17)));
            marker.SetValue(Shape.StrokeThicknessProperty, 1.4);
            marker.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
            marker.SetValue(Path.DataProperty, Geometry.Parse("M7,1.5 V12.5 M3.5,5 L7,1.5 L10.5,5 M3.5,9 L7,12.5 L10.5,9"));
            panel.AppendChild(marker);
            border.AppendChild(panel);
            var layout = new FrameworkElementFactory(typeof(Grid));
            layout.AppendChild(border);
            foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
            {
                var grip = new FrameworkElementFactory(typeof(Thumb), side == HorizontalAlignment.Left
                    ? "PART_LeftHeaderGripper" : "PART_RightHeaderGripper");
                grip.SetValue(HorizontalAlignmentProperty, side);
                grip.SetValue(WidthProperty, 7.0);
                grip.SetValue(CursorProperty, Cursors.SizeWE);
                var hitArea = new FrameworkElementFactory(typeof(Border));
                hitArea.SetValue(Border.BackgroundProperty, Brushes.Transparent);
                grip.SetValue(Control.TemplateProperty, new ControlTemplate(typeof(Thumb)) { VisualTree = hitArea });
                layout.AppendChild(grip);
            }
            var template = new ControlTemplate(typeof(DataGridColumnHeader)) { VisualTree = layout };
            foreach (var direction in new[] { ListSortDirection.Ascending, ListSortDirection.Descending })
            {
                var indicator = new Trigger { Property = DataGridColumnHeader.SortDirectionProperty, Value = direction };
                string arrow = direction == ListSortDirection.Ascending ? "M7,1.5 V12.5 M3.5,5 L7,1.5 L10.5,5"
                    : "M7,1.5 V12.5 M3.5,9 L7,12.5 L10.5,9";
                indicator.Setters.Add(new Setter(Path.DataProperty, Geometry.Parse(arrow), "SortMarker"));
                template.Triggers.Add(indicator);
            }
            var style = new Style(typeof(DataGridColumnHeader), basis);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        static void Setup(Window window, double width, double height, double minWidth, double minHeight)
        {
            window.Title = Caption;
            window.Width = width;
            window.Height = height;
            window.MinWidth = minWidth;
            window.MinHeight = minHeight;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowInTaskbar = false;
            window.FontFamily = new FontFamily("Segoe UI");
            window.FontSize = 13;
            window.Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
        }

        static DataGrid Table(bool readOnly)
        {
            var grid = new DataGrid
            {
                AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, IsReadOnly = readOnly,
                HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Extended,
                SelectionUnit = DataGridSelectionUnit.FullRow, GridLinesVisibility = DataGridGridLinesVisibility.All,
                VerticalGridLinesBrush = new SolidColorBrush(Color.FromRgb(211, 215, 221)),
                HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(219, 223, 228)),
                RowHeight = 29, ColumnHeaderHeight = 31, EnableRowVirtualization = true
            };
            grid.LoadingRow += (sender, args) => args.Row.Tag = args.Row.GetIndex() + 1;
            return grid;
        }

        static DataGridTextColumn Column(string header, string property, int width, bool readOnly, bool sortable = true)
        {
            return new DataGridTextColumn { Header = header, Width = width, IsReadOnly = readOnly,
                CanUserSort = sortable, SortMemberPath = property,
                Binding = new Binding(property) { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.Explicit } };
        }

        static TextBlock Heading(string label)
        {
            return new TextBlock { Text = label, FontSize = 19, FontWeight = FontWeights.SemiBold };
        }

        static TextBlock Label(string label)
        {
            return new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        }

        static TextBox Input(double width, string name)
        {
            var input = new TextBox { Width = width, Height = 32, Margin = new Thickness(0, 0, 9, 0),
                Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(input, name);
            return input;
        }

        static Button Button(string text)
        {
            return RevitButtonLayout.Center(new Button { Content = text, MinHeight = 32, MinWidth = 72,
                Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) });
        }

        static void SetPrimary(Button button)
        {
            button.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            button.Foreground = Brushes.White;
        }

        static StackPanel Actions(params Button[] buttons)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            foreach (var button in buttons) panel.Children.Add(button);
            buttons[buttons.Length - 1].Margin = new Thickness(0);
            return panel;
        }

        sealed class CategoryDraft : Window
        {
            internal ModifyFamilyCategory Category { get; private set; }
            internal CategoryDraft(IList<ModifyFamilyCategory> categories, int familyCount)
            {
                Setup(this, 455, 175, 400, 170);
                ResizeMode = ResizeMode.NoResize;
                var layout = new DockPanel { Margin = new Thickness(18) };
                Content = layout;
                var heading = Heading("Change category for " + familyCount + (familyCount == 1 ? " family" : " families"));
                DockPanel.SetDock(heading, Dock.Top);
                layout.Children.Add(heading);
                var accept = Button("Apply");
                SetPrimary(accept);
                accept.IsEnabled = false;
                var cancel = Button("Cancel");
                cancel.IsCancel = true;
                var actions = Actions(accept, cancel);
                DockPanel.SetDock(actions, Dock.Bottom);
                layout.Children.Add(actions);
                var picker = new SheetViewSearchCombo<ModifyFamilyCategory>(categories
                    .Select(category => new SheetViewSearchChoice<ModifyFamilyCategory>(category, category.Name)).ToArray())
                {
                    Height = 31, VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Choose a category or type to filter compatible categories."
                };
                AutomationProperties.SetName(picker, "Target category");
                picker.SelectionChanged += (sender, args) => accept.IsEnabled = picker.Choice != null;
                accept.Click += (sender, args) =>
                {
                    if (picker.Choice == null) return;
                    Category = picker.Choice.Value;
                    DialogResult = true;
                };
                layout.Children.Add(picker);
            }
        }

    }
}

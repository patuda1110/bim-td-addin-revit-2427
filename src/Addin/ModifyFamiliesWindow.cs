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
    internal sealed class ModifyFamiliesWindow : RevitToolWindow
    {
        internal const string ButtonName = "Modify Families";
        const string Caption = "bimTD - " + ButtonName;
        readonly DataGrid table = Table(false);
        readonly DataGrid preview = Table(true);
        readonly TextBlock scopeLabel = Label("");
        readonly Button categories = Button("Categories");
        readonly Button choose = Button("Change...");
        readonly Button reset = Button("Clear Changes");
        readonly TextBlock noRows = Label("No matching families.");
        readonly HashSet<string> categoryFilter = new HashSet<string>();
        readonly TextBox keyword = Input(185, "Search families");
        readonly Button rename = Button("Rename");
        readonly Button changeCategory = Button("Change Category");
        readonly Button goToView = Button("Go to View");
        readonly Button convertInPlace = Button("Convert In-Place");
        readonly Button apply = Button("Apply");
        readonly TextBlock count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray };
        readonly TextBlock editRestriction = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(198, 90, 17)), FontWeight = FontWeights.SemiBold,
            Height = 18, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed
        };
        readonly TextBlock notice = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed
        };
        readonly TextBlock previewHeading = Heading("Preview");
        readonly HashSet<ElementId> tracked = new HashSet<ElementId>();
        readonly HashSet<ElementId> placed = new HashSet<ElementId>();
        IList<ModifyFamilyChange> changes = new ModifyFamilyChange[0];
        IList<ModifyFamilyRow> rows;
        Dictionary<ElementId, ModifyFamilyRow> rowsById;
        ICollectionView view;
        string[] searchWords = new string[0];
        bool updatingDraft;
        bool busy;
        bool canConvert;

        internal ModifyFamiliesWindow(IList<ModifyFamilyRow> families, Action<IList<ModifyFamilyRow>> category,
            Action<IList<ModifyFamilyChange>> applyChanges, Action<ModifyFamilyRow> navigate, Action<ModifyFamilyRow> convert,
            ModifyFamilyScope scope, Action changeScope)
        {
            Setup(this, 1210, 615, 860, 440);
            var layout = new DockPanel { Margin = new Thickness(18) };
            Content = layout;
            var heading = Heading(ButtonName);
            var header = new WrapPanel();
            heading.Margin = new Thickness(0, 0, 16, 0);
            heading.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(heading);
            header.Children.Add(scopeLabel);
            header.Children.Add(choose);
            header.Children.Add(categories);
            header.Margin = new Thickness(0, 0, 0, 9);
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);
            choose.ToolTip = "Choose a family group, scope and name to edit. Reopen the same options to refresh.";
            choose.Click += (sender, args) =>
            {
                if (!CommitEdit()) return;
                if (changes.Count > 0 && MessageBox.Show(this, "Discard pending changes and choose families again?",
                    Caption, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                changeScope();
            };
            categories.Click += (sender, args) => ChooseCategories();

            var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            toolbar.Children.Add(Label("Keyword"));
            keyword.ToolTip = "Filter by family name, type name or category.";
            toolbar.Children.Add(keyword);
            rename.ToolTip = "Rename selected families using Find, Replace, Prefix and Suffix.";
            changeCategory.ToolTip = "Choose a compatible category for the selected families.";
            toolbar.Children.Add(rename);
            toolbar.Children.Add(changeCategory);
            toolbar.Children.Add(count);

            var close = Button("Close");
            goToView.ToolTip = "Open the matching view and focus a placed instance of the selected family.";
            convertInPlace.ToolTip = "Run Convert In-Place for the selected model instance.";
            SetPrimary(apply);
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var actions = Actions(apply, close);
            actions.Margin = new Thickness(0);
            DockPanel.SetDock(actions, Dock.Right);
            footer.Children.Add(actions);
            var navigation = new StackPanel { Orientation = Orientation.Horizontal };
            navigation.Children.Add(goToView);
            navigation.Children.Add(convertInPlace);
            navigation.Children.Add(reset);
            reset.Click += (sender, args) =>
            {
                if (!CommitEdit()) return;
                UpdateDraft(() =>
                {
                    foreach (var row in rows) { row.Name = row.OriginalName; row.SetCategory(row.OriginalCategory); }
                });
            };
            footer.Children.Add(navigation);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);

            var feedback = new StackPanel();
            feedback.Children.Add(editRestriction);
            feedback.Children.Add(notice);
            DockPanel.SetDock(feedback, Dock.Bottom);
            layout.Children.Add(feedback);

            var typeColumn = Column("Family Name", "FamilyName", 150, true);
            var categoryColumn = Column("Category", "Category", 150, true);
            var name = Column("Name", "Name", 390, false);
            table.Columns.Add(NumberColumn());
            table.Columns.Add(typeColumn);
            table.Columns.Add(categoryColumn);
            table.Columns.Add(name);
            RevitTableLayout.Apply(table, extraHeaderWidth: column => column.CanUserSort ? 24 : 0);
            var headerStyle = SortableHeader(table.ColumnHeaderStyle);
            typeColumn.HeaderStyle = categoryColumn.HeaderStyle = name.HeaderStyle = headerStyle;
            name.CellStyle = LockedCells(table, "CanRename");
            var trackedCell = new MultiDataTrigger();
            trackedCell.Conditions.Add(new System.Windows.Condition(new Binding("MatchesRevitSelection"), true));
            trackedCell.Conditions.Add(new System.Windows.Condition(new Binding("IsSelected") { RelativeSource = RelativeSource.Self }, false));
            trackedCell.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(234, 244, 255))));
            trackedCell.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
            table.CellStyle.Triggers.Add(trackedCell);
            RevitTableLayout.EnableClickAwaySelection(this, table);

            preview.Columns.Add(NumberColumn());
            preview.Columns.Add(Column("Category", "Category", 152, true, false));
            preview.Columns.Add(Column("Family Name", "FamilyName", 115, true, false));
            preview.Columns.Add(Column("Name", "Name", 250, true, false));
            RevitTableLayout.Apply(preview);
            RevitTableLayout.EnableClickAwaySelection(this, preview);
            var panes = new Grid();
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58, GridUnitType.Star), MinWidth = 360 });
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42, GridUnitType.Star), MinWidth = 330 });
            panes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panes.RowDefinitions.Add(new RowDefinition());
            panes.Children.Add(toolbar);
            Grid.SetRow(table, 1);
            panes.Children.Add(table);
            noRows.Foreground = Brushes.DimGray;
            noRows.HorizontalAlignment = HorizontalAlignment.Center;
            noRows.IsHitTestVisible = false;
            Grid.SetRow(noRows, 1);
            panes.Children.Add(noRows);
            var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
            Grid.SetColumn(splitter, 1);
            Grid.SetRow(splitter, 1);
            panes.Children.Add(splitter);
            previewHeading.Margin = new Thickness(0, 0, 0, 8);
            previewHeading.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(previewHeading, 2);
            panes.Children.Add(previewHeading);
            var previewBody = new Grid();
            previewBody.Children.Add(preview);
            var empty = new TextBlock { Text = "No changes to preview.", Foreground = Brushes.DimGray,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var emptyStyle = new Style(typeof(TextBlock));
            emptyStyle.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            var noChanges = new DataTrigger { Binding = new Binding("HasItems") { Source = preview }, Value = false };
            noChanges.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible));
            emptyStyle.Triggers.Add(noChanges);
            empty.Style = emptyStyle;
            previewBody.Children.Add(empty);
            Grid.SetColumn(previewBody, 2);
            Grid.SetRow(previewBody, 1);
            panes.Children.Add(previewBody);
            layout.Children.Add(panes);

            RevitTableLayout.EditOnDoubleClick(table, name);
            table.BeginningEdit += (sender, args) =>
            {
                if (args.Cancel) return;
                var row = args.Row.Item as ModifyFamilyRow;
                if (row == null || !row.CanRename) args.Cancel = true;
                else ShowNotice(null, false);
            };
            table.CellEditEnding += (sender, args) => Dispatcher.BeginInvoke(new Action(() => RevitTableLayout.RefreshWidths(table)));
            table.SelectionChanged += (sender, args) => UpdateActions();
            Deactivated += (sender, args) =>
            {
                if (!IsCompact && !busy && CommitEdit()) RevitTableLayout.ClearSelection(table);
            };
            keyword.TextChanged += (sender, args) =>
            {
                searchWords = keyword.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (view != null && CommitEdit())
                {
                    view.Refresh();
                    RevitTableLayout.RefreshWidths(table);
                    UpdateActions();
                }
            };
            rename.Click += (sender, args) => RenameSelected();
            changeCategory.Click += (sender, args) =>
            {
                if (!CommitEdit()) return;
                var selected = table.SelectedItems.Cast<ModifyFamilyRow>().Where(row => row.CanChangeCategory).ToArray();
                if (selected.Length > 0) category(selected);
            };
            apply.Click += (sender, args) =>
            {
                if (CommitEdit() && changes.Count > 0) applyChanges(changes);
            };
            goToView.Click += (sender, args) => { var row = NavigationRow(); if (row != null) navigate(row); };
            convertInPlace.Click += (sender, args) => { var row = NavigationRow(); if (row != null) convert(row); };
            close.Click += (sender, args) => Close();
            ChangeScope(scope, families);
        }

        internal void ChangeScope(ModifyFamilyScope scope, IList<ModifyFamilyRow> families)
        {
            keyword.Clear();
            categoryFilter.Clear();
            categories.Content = "Categories";
            scopeLabel.Text = scope.Label;
            changeCategory.Visibility = scope.Target == FamilyTarget.Loadable ? Visibility.Visible : Visibility.Collapsed;
            convertInPlace.Visibility = scope.Target == FamilyTarget.InPlace ? Visibility.Visible : Visibility.Collapsed;
            preview.Columns[1].Visibility = scope.Types ? Visibility.Collapsed : Visibility.Visible;
            table.Columns[1].Visibility = preview.Columns[2].Visibility = scope.Types ? Visibility.Visible : Visibility.Collapsed;
            table.Columns[3].Header = preview.Columns[3].Header = scope.Types ? "Type Name" : "Family Name";
            table.Columns[2].CellStyle = scope.Target == FamilyTarget.Loadable ? LockedCells(table, "CanChangeCategory") : table.CellStyle;
            view = null;
            ShowNotice(null, false);
            SetRows(families, keepDraft: false);
        }

        void ChooseCategories()
        {
            if (!CommitEdit()) return;
            var dialog = new Window { Owner = this };
            Setup(dialog, 400, 455, 330, 270);
            var panel = new DockPanel { Margin = new Thickness(16) };
            dialog.Content = panel;
            var header = Heading("Categories");
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            var all = Button("All");
            var none = Button("None");
            var ok = Button("Apply");
            SetPrimary(ok);
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            var buttons = Actions(all, none, ok, cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            var list = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = list, Margin = new Thickness(0, 10, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var options = rows.Select(r => r.OriginalCategory.Name).Distinct().OrderBy(c => c).Select(c =>
                new CheckBox { Content = c, IsChecked = categoryFilter.Count == 0 || categoryFilter.Contains(c),
                    Padding = new Thickness(5, 0, 0, 0), Margin = new Thickness(2, 4, 2, 4) }).ToList();
            foreach (var option in options)
            {
                list.Children.Add(option);
                option.Click += (s, e) => ok.IsEnabled = options.Any(o => o.IsChecked == true);
            }
            all.Click += (s, e) => { foreach (var o in options) o.IsChecked = true; ok.IsEnabled = true; };
            none.Click += (s, e) => { foreach (var o in options) o.IsChecked = false; ok.IsEnabled = false; };
            ok.Click += (s, e) => dialog.DialogResult = true;
            if (dialog.ShowDialog() != true) return;
            categoryFilter.Clear();
            if (options.Any(o => o.IsChecked != true))
                categoryFilter.UnionWith(options.Where(o => o.IsChecked == true).Select(o => (string)o.Content));
            categories.Content = categoryFilter.Count == 0 ? "Categories" : "Categories (" + categoryFilter.Count + ")";
            view.Refresh();
            RevitTableLayout.RefreshWidths(table);
            UpdateActions();
        }

        internal void SetRows(IList<ModifyFamilyRow> latest, bool keepDraft)
        {
            if (keepDraft && rows != null)
            {
                var pending = rows.Where(row => row.Changed).Select(row => row.ToChange()).ToDictionary(change => change.Id);
                foreach (var row in latest)
                {
                    ModifyFamilyChange change;
                    if (!pending.TryGetValue(row.Id, out change) || row.OriginalName != change.OriginalName
                        || row.OriginalCategory.Id != change.OriginalCategory.Id) continue;
                    row.Name = change.NewName;
                    row.SetCategory(change.NewCategory);
                }
            }
            if (rows != null)
                foreach (var row in rows) row.PropertyChanged -= DraftChanged;
            var sorting = view == null ? new SortDescription[0] : view.SortDescriptions.ToArray();
            rows = latest;
            rowsById = rows.ToDictionary(row => row.Id);
            foreach (var row in rows)
            {
                row.MatchesRevitSelection = tracked.Contains(row.Id);
                row.PropertyChanged += DraftChanged;
            }
            view = CollectionViewSource.GetDefaultView(rows);
            view.Filter = item => Matches((ModifyFamilyRow)item);
            foreach (var sort in sorting) view.SortDescriptions.Add(sort);
            table.ItemsSource = view;
            foreach (var column in table.Columns)
            {
                var matches = sorting.Where(sort => sort.PropertyName == column.SortMemberPath).ToArray();
                column.SortDirection = matches.Length == 0 ? (ListSortDirection?)null : matches[0].Direction;
            }
            RevitTableLayout.RefreshWidths(table);
            UpdatePreview();
            UpdateActions();
        }

        bool Matches(ModifyFamilyRow row)
        {
            if (categoryFilter.Count != 0 && !categoryFilter.Contains(row.OriginalCategory.Name)) return false;
            return searchWords.All(word => HasWord(row.FamilyName, word) || HasWord(row.Name, word) || HasWord(row.OriginalName, word)
                || HasWord(row.Category, word) || HasWord(row.OriginalCategory.Name, word) || HasWord(row.TypeNames, word));
        }

        static bool HasWord(string value, string word)
        {
            return value != null && value.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        void DraftChanged(object sender, PropertyChangedEventArgs args)
        {
            if (updatingDraft || (args.PropertyName != "Name" && args.PropertyName != "Category")) return;
            ShowNotice(null, false);
            UpdatePreview();
            UpdateActions();
        }

        void UpdatePreview()
        {
            changes = rows.Where(row => row.Changed).Select(row => row.ToChange()).ToArray();
            preview.ItemsSource = changes;
            previewHeading.Text = changes.Count == 0 ? "Preview" : "Preview (" + changes.Count + ")";
            RevitTableLayout.RefreshWidths(preview);
        }

        ModifyFamilyRow NavigationRow()
        {
            if (table.SelectedItems.Count == 1) return table.SelectedItem as ModifyFamilyRow;
            if (table.SelectedItems.Count == 0 && tracked.Count == 1)
                return table.Items.Cast<ModifyFamilyRow>().FirstOrDefault(row => tracked.Contains(row.Id));
            return null;
        }

        internal void SetBusy(bool value)
        {
            if (busy == value) return;
            busy = value;
            table.IsEnabled = keyword.IsEnabled = !busy;
            UpdateActions();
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

        void UpdateActions()
        {
            var selected = table.SelectedItems.Cast<ModifyFamilyRow>().ToArray();
            choose.IsEnabled = !busy;
            categories.IsEnabled = !busy && rows != null && rows.Count > 0;
            reset.IsEnabled = !busy && changes.Count > 0;
            noRows.Visibility = table.HasItems ? Visibility.Collapsed : Visibility.Visible;
            rename.IsEnabled = !busy && (selected.Length == 0 ? table.Items.Cast<ModifyFamilyRow>() : selected).Any(row => row.CanRename);
            rename.Content = selected.Length == 0 ? "Rename All" : "Rename";
            rename.ToolTip = selected.Length == 0 ? "Rename all visible editable rows." : "Rename the selected editable rows.";
            changeCategory.IsEnabled = !busy && selected.Any(row => row.CanChangeCategory);
            apply.IsEnabled = !busy && changes.Count > 0;
            var target = NavigationRow();
            goToView.IsEnabled = !busy && target != null && placed.Contains(target.Id);
            convertInPlace.IsEnabled = goToView.IsEnabled && canConvert && target.IsInPlace;
            count.Text = table.Items.Count + " visible" + (selected.Length == 0 ? "" : "  |  " + selected.Length + " selected");
            var restrictions = selected.Select(row => row.EditHint)
                .Where(hint => !string.IsNullOrWhiteSpace(hint)).Distinct().ToArray();
            editRestriction.Text = string.Join("  |  ", restrictions);
            editRestriction.ToolTip = restrictions.Length == 0 ? null : string.Join(Environment.NewLine, restrictions);
            editRestriction.Visibility = restrictions.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        bool CommitEdit()
        {
            return table.CommitEdit(DataGridEditingUnit.Cell, true) && table.CommitEdit(DataGridEditingUnit.Row, true);
        }

        void RenameSelected()
        {
            if (!CommitEdit()) return;
            var targets = table.SelectedItems.Count == 0 ? table.Items.Cast<ModifyFamilyRow>() :
                table.SelectedItems.Cast<ModifyFamilyRow>();
            var selected = targets.Where(row => row.CanRename).ToArray();
            if (selected.Length == 0) return;
            var dialog = new RenameDraft(selected) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            UpdateDraft(() =>
            {
                foreach (var item in dialog.Proposals) item.Row.Name = item.Name;
            });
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
                UpdateDraft(() =>
                {
                    foreach (var row in selected) row.SetCategory(dialog.Category);
                });
        }

        void UpdateDraft(Action edit)
        {
            updatingDraft = true;
            try { edit(); }
            finally { updatingDraft = false; }
            view.Refresh();
            RevitTableLayout.RefreshWidths(table);
            ShowNotice(null, false);
            UpdatePreview();
            UpdateActions();
        }

        internal void ShowNotice(string message, bool error)
        {
            notice.Text = message ?? "";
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

        static DataGridTextColumn NumberColumn()
        {
            return new DataGridTextColumn
            {
                Header = "No.", Width = 54, CanUserSort = false, IsReadOnly = true,
                Binding = new Binding("Tag")
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridRow), 1),
                    Mode = BindingMode.OneWay
                }
            };
        }

        static DataGridTextColumn Column(string header, string property, int width, bool readOnly, bool sortable = true)
        {
            return new DataGridTextColumn { Header = header, Width = width, IsReadOnly = readOnly,
                CanUserSort = sortable, SortMemberPath = property,
                Binding = new Binding(property) { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } };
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

        static DockPanel ReviewLayout(Window target, string title, DataGrid grid, Button proceed, Button cancel)
        {
            var layout = new DockPanel { Margin = new Thickness(18) };
            target.Content = layout;
            var heading = Heading(title);
            heading.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);
            cancel.IsCancel = true;
            var actions = Actions(proceed, cancel);
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);
            layout.Children.Add(grid);
            RevitTableLayout.Apply(grid);
            RevitTableLayout.EnableClickAwaySelection(target, grid);
            return layout;
        }

        internal sealed class RenameDraft : Window
        {
            internal sealed class Proposal
            {
                internal readonly ModifyFamilyRow Row;
                internal Proposal(ModifyFamilyRow row) { Row = row; Name = row.Name; }
                public string FamilyName { get { return Row.FamilyName; } }
                public string CurrentName { get { return Row.Name; } }
                public string Name { get; set; }
            }

            internal IList<Proposal> Proposals { get; private set; }
            internal RenameDraft(IEnumerable<ModifyFamilyRow> selected)
            {
                Setup(this, 825, 485, 680, 355);
                Proposals = selected.Select(row => new Proposal(row)).ToArray();
                var grid = Table(false);
                var bulk = new BulkRenameControls(Button("Preview All"), 95) { Margin = new Thickness(0, 0, 0, 10) };
                var newName = bulk.NewNameColumn("Name", new DataGridLength(310));
                grid.Columns.Add(NumberColumn());
                if (Proposals[0].FamilyName != null) grid.Columns.Add(Column("Family Name", "FamilyName", 150, true));
                grid.Columns.Add(Column("Current Name", "CurrentName", 270, true));
                grid.Columns.Add(newName);
                grid.ItemsSource = Proposals;
                var accept = Button("Apply");
                SetPrimary(accept);
                var noun = Proposals[0].FamilyName == null ? (Proposals.Count == 1 ? " family" : " families")
                    : (Proposals.Count == 1 ? " type" : " types");
                var layout = ReviewLayout(this, "Rename " + Proposals.Count + noun,
                    grid, accept, Button("Cancel"));
                DockPanel.SetDock(bulk, Dock.Top);
                layout.Children.Insert(1, bulk);
                var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                var matchCase = new CheckBox { Content = "Match case", IsChecked = true, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 14, 0) };
                var next = Button("Find Next");
                var findAll = Button("Find All");
                var replace = Button("Replace Next");
                var undo = Button("Undo");
                var status = Label("");
                var history = new Stack<string[]>();
                undo.IsEnabled = false;
                foreach (var control in new FrameworkElement[] { matchCase, next, findAll, replace, undo, status })
                    tools.Children.Add(control);
                DockPanel.SetDock(tools, Dock.Top);
                layout.Children.Insert(2, tools);
                int cursor = -1;
                Func<Proposal, bool> matches = p => bulk.Matches(p.CurrentName, matchCase.IsChecked == true);
                Action snapshot = () => { history.Push(Proposals.Select(p => p.Name).ToArray()); undo.IsEnabled = true; };
                Action refresh = () => { grid.Items.Refresh(); RevitTableLayout.RefreshWidths(grid); };
                Func<bool> commit = () => grid.CommitEdit(DataGridEditingUnit.Cell, true) && grid.CommitEdit(DataGridEditingUnit.Row, true);
                Action<bool> find = all =>
                {
                    if (!commit()) return;
                    var order = grid.Items.Cast<Proposal>().ToList();
                    grid.SelectedItems.Clear();
                    var hits = Enumerable.Range(1, order.Count).Select(i => (cursor + i) % order.Count)
                        .Where(i => matches(order[i])).ToList();
                    if (hits.Count == 0) { status.Text = "No match."; cursor = -1; return; }
                    cursor = hits[0];
                    if (all) foreach (int i in hits) grid.SelectedItems.Add(order[i]);
                    else grid.SelectedItem = order[cursor];
                    grid.ScrollIntoView(order[cursor]);
                    status.Text = hits.Count + (hits.Count == 1 ? " match" : " matches");
                };
                // Apply search selection after the window's click-away handler.
                next.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => find(false)));
                findAll.Click += (s, e) => Dispatcher.BeginInvoke(new Action(() => find(true)));
                bulk.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((s, e) => { cursor = -1; status.Text = ""; }));
                matchCase.Click += (s, e) => { cursor = -1; status.Text = ""; };
                replace.Click += (s, e) =>
                {
                    if (!commit()) return;
                    if (cursor < 0 || !matches((Proposal)grid.Items[cursor])) find(false);
                    if (cursor < 0) return;
                    var item = (Proposal)grid.Items[cursor];
                    snapshot();
                    item.Name = bulk.FamilyPreview(item.CurrentName, matchCase.IsChecked == true, false);
                    refresh();
                    Dispatcher.BeginInvoke(new Action(() => find(false)));
                };
                bulk.Connect(grid, newName, () =>
                {
                    snapshot();
                    foreach (var item in Proposals) item.Name = bulk.FamilyPreview(item.CurrentName, matchCase.IsChecked == true, true);
                    status.Text = Proposals.Count(p => p.CurrentName != p.Name) + " changed";
                });
                undo.Click += (s, e) =>
                {
                    if (!commit() || history.Count == 0) return;
                    var prior = history.Pop();
                    for (int i = 0; i < prior.Length; i++) Proposals[i].Name = prior[i];
                    undo.IsEnabled = history.Count > 0;
                    status.Text = "";
                    refresh();
                };
                accept.Click += (sender, args) =>
                {
                    if (grid.CommitEdit(DataGridEditingUnit.Cell, true) && grid.CommitEdit(DataGridEditingUnit.Row, true))
                        DialogResult = true;
                };
            }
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

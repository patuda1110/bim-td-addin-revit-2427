using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ElementId = Autodesk.Revit.DB.ElementId;
using ViewDuplicateOption = Autodesk.Revit.DB.ViewDuplicateOption;

namespace BimTd.Revit
{
    internal sealed partial class SheetViewBatchWindow : RevitToolWindow
    {
        const string DialogTitle = "bimTD - " + SheetViewBatchCommand.ButtonName;
        static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        static readonly DuplicateChoice[] DuplicateModes = {
            new DuplicateChoice(ViewDuplicateOption.Duplicate, "Duplicate"),
            new DuplicateChoice(ViewDuplicateOption.WithDetailing, "With Detailing"),
            new DuplicateChoice(ViewDuplicateOption.AsDependent, "As Dependent")
        };

        readonly SheetGridRows<SheetViewRequest> rows = new SheetGridRows<SheetViewRequest>();
        readonly SheetGridHistory history = new SheetGridHistory();
        readonly DataGrid grid = new DataGrid {
            AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Extended,
            SelectionUnit = DataGridSelectionUnit.CellOrRowHeader, RowHeight = 36, ColumnHeaderHeight = 32,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, BorderThickness = new Thickness(0), Background = Brushes.White,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(218, 223, 229))
        };
        readonly TextBlock validation = new TextBlock {
            Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 8)
        };
        readonly TextBlock emptyRows = new TextBlock {
            Foreground = Brushes.DimGray, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18)
        };
        readonly Button add = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "View", "Add View",
            "Choose an existing view to duplicate.");
        readonly Button addRow = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Row", "Add Row",
            "Insert a row below the selected row in the same source view group.");
        readonly Button addParameter = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Parameter", "Add Parameter",
            "Add a view parameter column.");
        readonly Button remove = RevitButtonLayout.IconAction(RevitButtonLayout.DeleteGlyph, "Row", "Delete Row",
            "Delete the selected rows (Delete).");
        readonly Button create = Action("Create Views");
        readonly IList<SheetViewSearchChoice<SheetViewTemplateOption>> sourceChoices;
        readonly DataGridTextColumn nameColumn;
        readonly DataGridColumn duplicateColumn;
        readonly DataGridColumn placementColumn;
        readonly DataGridColumn sheetColumn;
        readonly Dictionary<ElementId, SourceAffixEditor> sourceGroups;
        readonly ListCollectionView groupedRows;
        readonly Dictionary<ElementId, DuplicateChoice[]> duplicateChoices;
        readonly Dictionary<ElementId, SheetViewSearchChoice<SheetViewTargetOption>> sheets;
        readonly IList<SheetViewSearchChoice<SheetViewTargetOption>> sheetChoices;
        readonly HashSet<string> addedParameters = new HashSet<string>(StringComparer.Ordinal);
        readonly Func<IEnumerable<ElementId>, IList<SheetViewParameterOption>> collectParameters;

        internal SheetViewBatchWindow(IList<SheetViewTemplateOption> templates, IList<SheetViewTargetOption> sheets,
            Func<IEnumerable<ElementId>, IList<SheetViewParameterOption>> collectParameters)
        {
            this.collectParameters = collectParameters;
            duplicateChoices = templates.ToDictionary(view => view.Id, AvailableModes);
            var usable = templates.Where(view => duplicateChoices[view.Id].Length > 0).ToArray();
            sourceGroups = usable.ToDictionary(view => view.Id, view => new SourceAffixEditor(view));
            sheetChoices = sheets.Select(sheet => new SheetViewSearchChoice<SheetViewTargetOption>(sheet, sheet.Label)).ToArray();
            this.sheets = sheetChoices.ToDictionary(choice => choice.Value.Id);
            sourceChoices = usable.Select(view =>
                new SheetViewSearchChoice<SheetViewTemplateOption>(view, view.Name + " (" + view.Kind + ")")).ToArray();
            Title = DialogTitle;
            Width = 1100;
            Height = 570;
            MinWidth = 730;
            MinHeight = 390;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
            ShowInTaskbar = false;

            SheetGridHistory.AddNumberColumn(grid);
            nameColumn = new ViewNameColumn {
                Header = "View Name", Binding = EditBinding("Name"), Width = 280
            };
            grid.Columns.Add(nameColumn);
            duplicateColumn = ControlColumn("Duplicate Option", 148,
                MeasureColumn("Duplicate Option", DuplicateModes.Select(mode => mode.Label)), DuplicateControl);
            grid.Columns.Add(duplicateColumn);
            SheetViewParameterGrid.RegisterChoice<SheetViewRequest, DuplicateChoice>(duplicateColumn,
                row => duplicateChoices[row.SourceViewId].FirstOrDefault(choice => choice.Mode == row.DuplicateOption),
                row => duplicateChoices[row.SourceViewId], choice => choice == null ? "" : choice.Label,
                (row, choice) => { if (choice != null) row.DuplicateOption = choice.Mode; });
            if (sheetChoices.Count > 0)
            {
                placementColumn = ControlColumn("Place on Sheet", 115, MeasureColumn("Place on Sheet"), PlacementControl);
                grid.Columns.Add(placementColumn);
                SheetViewParameterGrid.RegisterChoice<SheetViewRequest, bool>(placementColumn, row => row.PlaceOnSheet,
                    row => new[] { false, true }, value => value ? "True" : "False", (row, value) => row.PlaceOnSheet = value,
                    CapturePlacement);
                sheetColumn = ControlColumn("Sheet", 235, MeasureColumn("Sheet", sheetChoices.Select(choice => choice.Caption)), SheetControl);
                grid.Columns.Add(sheetColumn);
                SheetViewParameterGrid.RegisterChoice<SheetViewRequest, SheetViewSearchChoice<SheetViewTargetOption>>(sheetColumn,
                    row => {
                        SheetViewSearchChoice<SheetViewTargetOption> candidate;
                        return row.SheetId != null && this.sheets.TryGetValue(row.SheetId, out candidate) ? candidate : null;
                    }, row => sheetChoices.Concat(new SheetViewSearchChoice<SheetViewTargetOption>[] { null }),
                    choice => choice == null ? "" : choice.Caption, SetSheet, canEdit: row => row.PlaceOnSheet);
            }
            RevitTableLayout.Apply(grid, displayText: (column, item) =>
                column == nameColumn && item is SheetViewRequest ? FinalViewName((SheetViewRequest)item) : null);
            EnableSelectionTint();
            if (sheetColumn != null)
            {
                var sheetCell = new Style(typeof(DataGridCell), grid.CellStyle);
                var uncheckedPlacement = new DataTrigger { Binding = new Binding("PlaceOnSheet"), Value = false };
                uncheckedPlacement.Setters.Add(new Setter(UIElement.IsEnabledProperty, false));
                uncheckedPlacement.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Gainsboro));
                sheetCell.Triggers.Add(uncheckedPlacement);
                sheetColumn.CellStyle = sheetCell;
            }
            RevitTableLayout.EnableRowInsertion(grid, InsertRow);
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            VirtualizingPanel.SetIsVirtualizing(grid, true);
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(grid, true);
            VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);

            groupedRows = new ListCollectionView(rows);
            groupedRows.GroupDescriptions.Add(new SourceViewGrouping(sourceGroups));
            grid.GroupStyle.Add(new GroupStyle { HeaderTemplate = SourceHeader(), ContainerStyle = SourceGroupStyle() });
            grid.GroupStyle.Add(new GroupStyle { HeaderTemplate = AffixBandTemplate(), ContainerStyle = SourceGroupStyle() });
            grid.ItemsSource = groupedRows;

            var layout = new DockPanel { Margin = new Thickness(18) };
            Content = layout;
            Put(layout, SheetViewParameterGrid.ExcelHint(), Dock.Top);
            var toolbar = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 9) };
            foreach (var button in new[] { add, addRow, remove })
                toolbar.Children.Add(button);
            var openExcel = SheetViewParameterGrid.OpenExcelButton(this, ShowError);
            openExcel.Margin = new Thickness(0);
            Put(toolbar, openExcel, Dock.Right);
            Put(layout, toolbar, Dock.Top);
            if (sheetChoices.Count == 0 && usable.Length > 0)
                Put(layout, new TextBlock { Text = "No sheets are available. You can still create views.",
                    Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8) }, Dock.Top);
            Put(layout, validation, Dock.Top);
            sourceAffixToolbar = BuildSourceAffixToolbar();
            Put(layout, sourceAffixToolbar, Dock.Top);
            Put(layout, Footer(), Dock.Bottom);

            emptyRows.Text = usable.Length == 0 ? "No views are available to duplicate." :
                "Click + View to choose a source, or paste a column of view names from Excel.";
            var table = new Grid();
            table.Children.Add(grid);
            table.Children.Add(emptyRows);
            layout.Children.Add(new Border {
                BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(214, 219, 225)),
                Background = Brushes.White, Child = table
            });

            add.Click += (sender, args) => AddView();
            addRow.Click += (sender, args) => InsertRow(SelectedRow(), true);
            addParameter.Click += (sender, args) => AddParameter();
            remove.Click += (sender, args) => RemoveViews();
            create.Click += (sender, args) => Confirm();
            grid.SelectedCellsChanged += (sender, args) => UpdateActions();
            grid.PreviewMouseLeftButtonDown += (sender, args) => { if (rows.Count == 0) grid.Focus(); };
            EnableModifiedCellSelection();
            EnableMissingAffixesNoticeDismissal();
            SheetViewParameterGrid.EnableEditing(grid, rows, NewRow, history, RowsChanged, ShowError);
            history.EnableSorting(grid, rows, (column, row) => column == nameColumn ? FinalViewName(row) :
                SheetViewParameterGrid.SortText(column, row), CommitPendingEdit, RowsChanged, row => row.SourceViewId);
            history.EnableShortcuts(this, grid, RemoveViews, RowsChanged);
            UpdateActions();
        }

        internal IList<SheetViewRequest> RequestedViews { get; private set; }

        SheetViewSearchChoice<SheetViewTemplateOption> ChooseSource(bool askForCount, out int count)
        {
            count = 1;
            if (sourceChoices.Count == 0) return null;
            var dialog = new Window {
                Title = DialogTitle, Owner = this, Width = 470, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FontFamily = FontFamily, FontSize = FontSize, Background = Background
            };
            var body = new StackPanel { Margin = new Thickness(16) };
            dialog.Content = body;
            body.Children.Add(new TextBlock { Text = "Choose a view to duplicate", FontSize = 17, FontWeight = FontWeights.SemiBold });
            var source = new SheetViewSearchCombo<SheetViewTemplateOption>(sourceChoices) {
                Height = 32, Margin = new Thickness(0, 9, 0, 0), ToolTip = "Search by view name or type."
            };
            AutomationProperties.SetName(source, "View to duplicate");
            var previous = (grid.CurrentItem as SheetViewRequest) ?? rows.LastOrDefault();
            if (previous != null)
                source.SelectedItem = sourceChoices.FirstOrDefault(choice => choice.Value.Id.Equals(previous.SourceViewId));
            body.Children.Add(source);

            var quantity = new TextBox { Text = "1", Height = 30, Padding = new Thickness(6, 0, 6, 0),
                VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(quantity, "Number of views");
            var countError = new TextBlock { Foreground = Brushes.Firebrick, Text = "Enter a positive whole number.",
                Margin = new Thickness(0, 5, 0, 0), Visibility = Visibility.Collapsed };
            if (askForCount)
            {
                body.Children.Add(new Label { Content = "Number of views", Target = quantity, Padding = new Thickness(0, 9, 0, 4) });
                body.Children.Add(quantity);
                body.Children.Add(countError);
            }

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            var select = askForCount
                ? RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Views", "Add Views", "Add this many views to the batch.")
                : Action("Select");
            select.IsDefault = true;
            select.Margin = new Thickness(0, 0, 8, 0);
            if (!askForCount)
            {
                select.Background = Accent;
                select.Foreground = Brushes.White;
            }
            int requested = 1;
            Action update = () =>
            {
                bool chosen = source.Choice != null;
                bool valid = Int32.TryParse(quantity.Text, out requested) && requested > 0 && requested <= Int32.MaxValue - rows.Count;
                quantity.IsEnabled = chosen;
                countError.Visibility = chosen && !valid ? Visibility.Visible : Visibility.Collapsed;
                select.IsEnabled = chosen && valid;
            };
            quantity.TextChanged += (sender, args) => update();
            source.SelectionChanged += (sender, args) => update();
            select.Click += (sender, args) => { if (select.IsEnabled) dialog.DialogResult = true; };
            update();
            actions.Children.Add(select);
            var cancel = Action("Cancel");
            cancel.IsCancel = true;
            actions.Children.Add(cancel);
            body.Children.Add(actions);

            dialog.Loaded += (sender, args) => source.Focus();
            if (dialog.ShowDialog() != true) return null;
            count = requested;
            return source.Choice;
        }

        DockPanel Footer()
        {
            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 11, 0, 0) };
            Put(footer, addParameter, Dock.Left);
            var cancel = Action("Cancel");
            cancel.IsCancel = true;
            Put(footer, cancel, Dock.Right);
            create.Background = Accent;
            create.Foreground = Brushes.White;
            create.Margin = new Thickness(0, 0, 8, 0);
            Put(footer, create, Dock.Right);
            return footer;
        }

        void AddView()
        {
            if (!CommitPendingEdit()) return;
            int count;
            var source = ChooseSource(true, out count);
            if (source == null) return;
            var added = Enumerable.Range(0, count).Select(index => NewRowFrom(source.Value.Id)).ToArray();
            foreach (var row in added) rows.Add(row);
            history.Record(() =>
            {
                for (int i = added.Length - 1; i >= 0; i--) rows.Remove(added[i]);
            });
            RowsChanged();
            FocusCell(added[0], nameColumn, true);
        }

        SheetViewRequest SelectedRow()
        {
            var current = grid.CurrentCell;
            if (current.IsValid && grid.SelectedCells.Contains(current)) return current.Item as SheetViewRequest;
            return grid.SelectedCells.Select(cell => cell.Item).OfType<SheetViewRequest>().FirstOrDefault();
        }

        void InsertRow(object item, bool below)
        {
            var anchor = item as SheetViewRequest;
            if (anchor == null || !CommitPendingEdit()) return;
            int index = rows.IndexOf(anchor);
            if (index < 0) return;

            var row = NewRow(anchor);
            CopyAffixesInsideRange(row, anchor, below);
            rows.Insert(below ? index + 1 : index, row);
            history.Record(() => rows.Remove(row));
            RowsChanged();
            grid.ScrollIntoView(row, nameColumn);
        }

        SheetViewRequest NewRow(SheetViewRequest previous)
        {
            if (previous != null)
                return new SheetViewRequest { SourceViewId = previous.SourceViewId, DuplicateOption = previous.DuplicateOption };
            int count;
            var selected = ChooseSource(false, out count);
            return selected == null ? null : NewRowFrom(selected.Value.Id);
        }

        SheetViewRequest NewRowFrom(ElementId id)
        {
            return new SheetViewRequest { SourceViewId = id, DuplicateOption = duplicateChoices[id][0].Mode };
        }

        void RowsChanged()
        {
            RefreshAffixBands();
            SheetGridHistory.Renumber(grid);
            UpdateAffixSources();
            validation.Visibility = Visibility.Collapsed;
            UpdateActions();
        }

        void RemoveViews()
        {
            if (!CommitPendingEdit()) return;
            var selected = grid.SelectedCells.Select(cell => cell.Item).OfType<SheetViewRequest>().Distinct().ToArray();
            history.RemoveRows(rows, selected);
            RowsChanged();
        }

        void AddParameter()
        {
            if (!CommitPendingEdit()) return;
            var options = collectParameters(rows.Select(row => row.SourceViewId).Distinct())
                .Where(option => !addedParameters.Contains(option.Key)).ToList();
            if (options.Count == 0)
            {
                ShowError("There are no more editable view parameters for the source views in the list.");
                return;
            }
            var choice = SheetViewParameterGrid.Choose(this, DialogTitle, options, primaryAdd: true);
            if (choice == null) return;
            var column = SheetViewParameterGrid.AddColumn(grid, choice, true);
            if (column == null) return;
            addedParameters.Add(choice.Key);
            history.Record(() => { grid.Columns.Remove(column); addedParameters.Remove(choice.Key); });
            RowsChanged();
        }

        void Confirm()
        {
            if (!CommitPendingEdit() || rows.Count == 0) return;
            var ordered = grid.Items.OfType<SheetViewRequest>().ToList();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in ordered)
            {
                string name = FinalViewName(row);
                if (name.Length == 0)
                {
                    ShowError("Enter a view name for the empty row.");
                    FocusCell(row, nameColumn, true);
                    return;
                }
                if (!names.Add(name))
                {
                    ShowError("The view name \"" + name + "\" is used more than once in the list.");
                    FocusCell(row, nameColumn, true);
                    return;
                }
                if (row.PlaceOnSheet && (row.SheetId == null || !sheets.ContainsKey(row.SheetId)))
                {
                    ShowError("Choose a sheet for \"" + name + "\" or clear Place on Sheet.");
                    FocusCell(row, sheetColumn, false);
                    return;
                }
            }
            foreach (var row in ordered)
            {
                row.Name = FinalViewName(row);
                if (!row.PlaceOnSheet) row.SheetId = ElementId.InvalidElementId;
            }
            RequestedViews = ordered;
            DialogResult = true;
        }

        bool CommitPendingEdit()
        {
            if (grid.CommitEdit(DataGridEditingUnit.Cell, true) && grid.CommitEdit(DataGridEditingUnit.Row, true)) return true;
            ShowError("Finish editing the current row to continue.");
            return false;
        }

        void FocusCell(SheetViewRequest row, DataGridColumn column, bool edit)
        {
            if (column == null) return;
            grid.ScrollIntoView(row, column);
            grid.CurrentCell = new DataGridCellInfo(row, column);
            grid.SelectedCells.Clear();
            grid.SelectedCells.Add(grid.CurrentCell);
            grid.Focus();
            if (edit) grid.BeginEdit();
        }

        void UpdateActions()
        {
            add.IsEnabled = sourceChoices.Count > 0;
            addParameter.IsEnabled = create.IsEnabled = rows.Count > 0;
            addRow.IsEnabled = remove.IsEnabled = SelectedRow() != null;
            emptyRows.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowError(string message)
        {
            validation.Text = message;
            validation.Visibility = Visibility.Visible;
        }

        FrameworkElement DuplicateControl(SheetViewRequest row)
        {
            var choices = duplicateChoices[row.SourceViewId]
                .Select(choice => new SheetViewSearchChoice<DuplicateChoice>(choice, choice.Label)).ToArray();
            var combo = new SheetViewSearchCombo<DuplicateChoice>(choices) {
                TintEditor = true, Style = gridPickerStyle, SelectedValuePath = "Value.Mode", Margin = new Thickness(3), MinHeight = 26,
                ToolTip = "Type to find a supported duplicate option.",
                RestoreChoice = () => choices.FirstOrDefault(choice => choice.Value.Mode == row.DuplicateOption)
            };
            AutomationProperties.SetName(combo, "Duplicate Option");
            combo.SetBinding(ComboBox.SelectedValueProperty, new Binding("DuplicateOption") { Mode = BindingMode.OneWay });
            SheetViewParameterGrid.EnableChoiceEditing(grid, combo, new DataGridCellInfo(row, duplicateColumn),
                () => combo.Choice == null ? null : combo.Choice.Caption, history, ShowError);
            return combo;
        }

        FrameworkElement PlacementControl(SheetViewRequest row)
        {
            var cell = new DataGridCellInfo(row, placementColumn);
            var check = new PlacementCheckBox(value =>
                SheetViewParameterGrid.ApplyChoiceEdit(grid, cell, value ? "True" : "False", history, ShowError)) {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(check, "Place on Sheet");
            check.SetBinding(CheckBox.IsCheckedProperty, new Binding("PlaceOnSheet") { Mode = BindingMode.OneWay });
            return check;
        }

        sealed class PlacementCheckBox : CheckBox
        {
            readonly Action<bool> change;
            internal PlacementCheckBox(Action<bool> change) { this.change = change; }
            protected override void OnToggle() { change(IsChecked != true); }
        }

        FrameworkElement SheetControl(SheetViewRequest row)
        {
            var picker = new SheetViewSearchCombo<SheetViewTargetOption>(sheetChoices) {
                TintEditor = true, Style = gridPickerStyle, Margin = new Thickness(3), MinHeight = 26, SelectedValuePath = "Value.Id",
                ToolTip = "Check Place on Sheet, then search by sheet number or name.",
                RestoreChoice = () => {
                    SheetViewSearchChoice<SheetViewTargetOption> choice;
                    return row.SheetId != null && sheets.TryGetValue(row.SheetId, out choice) ? choice : null;
                }
            };
            AutomationProperties.SetName(picker, "Sheet");
            picker.SetBinding(VisibilityProperty, new Binding("PlaceOnSheet") { Converter = new BooleanToVisibilityConverter() });
            picker.SetBinding(ComboBox.SelectedValueProperty, new Binding("SheetId") { Mode = BindingMode.OneWay });
            SheetViewParameterGrid.EnableChoiceEditing(grid, picker, new DataGridCellInfo(row, sheetColumn),
                () => picker.Choice == null ? null : picker.Choice.Caption, history, ShowError);
            return picker;
        }

        static void SetSheet(SheetViewRequest row, SheetViewSearchChoice<SheetViewTargetOption> choice)
        {
            row.SheetId = choice == null ? ElementId.InvalidElementId : choice.Value.Id;
        }

        static Action CapturePlacement(SheetViewRequest row)
        {
            var sheetId = row.SheetId;
            bool placed = row.PlaceOnSheet;
            return () => { row.PlaceOnSheet = placed; row.SheetId = sheetId; };
        }

        double MeasureColumn(string header, IEnumerable<string> choices = null)
        {
            double headerWidth = MeasureText(header) + 20;
            return choices == null ? Math.Ceiling(headerWidth)
                : Math.Ceiling(Math.Max(headerWidth, choices.Select(value => MeasureText(value)).Max() + 38));
        }

        double MeasureText(string text)
        {
            var label = new TextBlock { Text = text, FontFamily = FontFamily, FontSize = FontSize, FontWeight = FontWeights.SemiBold };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return label.DesiredSize.Width;
        }

        static Style SourceGroupStyle()
        {
            // The default GroupItem template indents rows by 5 DIPs, shifting them off their column headers.
            var stack = new FrameworkElementFactory(typeof(StackPanel));
            stack.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            stack.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            var style = new Style(typeof(GroupItem));
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(GroupItem)) { VisualTree = stack }));
            return style;
        }

        static DuplicateChoice[] AvailableModes(SheetViewTemplateOption view)
        {
            var allowed = new[] { view.CanDuplicate, view.CanDuplicateWithDetailing, view.CanDuplicateAsDependent };
            return DuplicateModes.Where((choice, index) => allowed[index]).ToArray();
        }

        static DataGridColumn ControlColumn(string title, double width, double minimum, Func<SheetViewRequest, FrameworkElement> create)
        {
            return new RequestControlColumn(create) { Header = title, Width = Math.Max(width, minimum), MinWidth = minimum,
                IsReadOnly = true, CanUserSort = true };
        }

        static Binding EditBinding(string property)
        {
            return new Binding(property) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
        }

        static Button Action(string label)
        {
            return RevitButtonLayout.Center(new Button { Content = label, Height = 32, MinWidth = 88, Padding = new Thickness(10, 0, 10, 0) });
        }

        static void Put(DockPanel panel, UIElement item, Dock position)
        {
            DockPanel.SetDock(item, position);
            panel.Children.Add(item);
        }

        sealed class DuplicateChoice
        {
            internal DuplicateChoice(ViewDuplicateOption mode, string label) { Mode = mode; Label = label; }
            public ViewDuplicateOption Mode { get; private set; }
            public string Label { get; private set; }
        }

        sealed class SourceViewGrouping : GroupDescription
        {
            readonly Dictionary<ElementId, SourceAffixEditor> sources;

            internal SourceViewGrouping(Dictionary<ElementId, SourceAffixEditor> sources) { this.sources = sources; }

            public override object GroupNameFromItem(object item, int level, System.Globalization.CultureInfo culture)
            {
                return sources[((SheetViewRequest)item).SourceViewId];
            }
        }

        sealed class RequestControlColumn : DataGridColumn
        {
            readonly Func<SheetViewRequest, FrameworkElement> create;

            internal RequestControlColumn(Func<SheetViewRequest, FrameworkElement> create) { this.create = create; }

            protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
            {
                var row = dataItem as SheetViewRequest;
                return row == null ? new TextBlock() : create(row);
            }

            protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
            {
                return GenerateElement(cell, dataItem);
            }
        }
    }
}

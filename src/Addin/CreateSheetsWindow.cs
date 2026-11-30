using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Data;
using System.Windows.Media;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal sealed partial class CreateSheetsWindow : RevitToolWindow
    {
        private readonly SheetGridRows<CreateSheetRow> rows = new SheetGridRows<CreateSheetRow>();
        private readonly IList<SheetViewParameterOption> parameters;
        private readonly SheetGridHistory history = new SheetGridHistory();
        private readonly HashSet<string> addedParameters = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> existingNumbers;
        private readonly ElementId defaultTitleBlockTypeId;
        private readonly DataGridTextColumn nameColumn;
        private readonly DataGrid grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            SelectionMode = DataGridSelectionMode.Extended,
            SelectionUnit = DataGridSelectionUnit.Cell,
            RowHeight = 32,
            ColumnHeaderHeight = 34,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0)
        };
        private readonly TextBlock validation = new TextBlock
        {
            Foreground = Brushes.Firebrick,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed
        };
        private readonly DataGrid preview = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            RowHeight = 32, ColumnHeaderHeight = 34, BorderThickness = new Thickness(0)
        };
        private readonly ColumnDefinition previewColumn = new ColumnDefinition { Width = new GridLength(0) };
        private readonly TextBlock previewHeading = new TextBlock { Text = "Preview", FontSize = 17, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 9), Visibility = Visibility.Collapsed };
        private readonly Border previewFrame;
        private readonly Button previewButton = Action("Preview");
        private readonly Button removeRow = RevitButtonLayout.IconAction(RevitButtonLayout.DeleteGlyph, "Row", "Delete Row",
            "Delete the selected rows (Delete).");
        private readonly Button create = Action("Create");
        private readonly Button addParameter = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Parameter", "Add Parameter",
            "Add a sheet parameter column.");

        internal CreateSheetsWindow(IList<CreateSheetTitleBlock> titleBlocks, ElementId defaultTitleBlockTypeId,
            IList<SheetViewParameterOption> parameters, HashSet<string> existingNumbers)
        {
            this.parameters = parameters;
            this.existingNumbers = existingNumbers;
            var defaultTitleBlock = titleBlocks.FirstOrDefault(option => option.Id.Equals(defaultTitleBlockTypeId));
            this.defaultTitleBlockTypeId = defaultTitleBlock != null && defaultTitleBlock.Id != ElementId.InvalidElementId
                ? defaultTitleBlock.Id : titleBlocks[titleBlocks.Count > 1 ? 1 : 0].Id;

            Title = "BIM TD - " + CreateSheetsCommand.ButtonName;
            Width = 920;
            Height = 505;
            MinWidth = 565;
            MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var layout = new DockPanel { Margin = new Thickness(20) };
            Content = layout;
            var hint = SheetViewParameterGrid.ExcelHint();
            DockPanel.SetDock(hint, Dock.Top);
            layout.Children.Add(hint);
            var toolbar = BuildToolbar();
            DockPanel.SetDock(toolbar, Dock.Top);
            layout.Children.Add(toolbar);
            DockPanel.SetDock(validation, Dock.Top);
            layout.Children.Add(validation);

            previewFrame = GridFrame(preview);
            previewFrame.Margin = new Thickness(12, 0, 0, 0);
            previewFrame.Visibility = Visibility.Collapsed;
            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            addParameter.Click += (sender, args) => AddParameter();
            DockPanel.SetDock(addParameter, Dock.Left);
            footer.Children.Add(addParameter);
            var cancel = Action("Cancel");
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0);
            DockPanel.SetDock(cancel, Dock.Right);
            footer.Children.Add(cancel);
            create.IsDefault = true;
            create.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            create.Foreground = Brushes.White;
            create.Click += (sender, args) => Confirm();
            DockPanel.SetDock(create, Dock.Right);
            footer.Children.Add(create);
            previewButton.ToolTip = "Show or hide the final sheet names and numbers.";
            previewButton.Click += (sender, args) =>
            {
                if (CommitGrid()) ShowPreview(previewFrame.Visibility != Visibility.Visible);
            };
            DockPanel.SetDock(previewButton, Dock.Right);
            footer.Children.Add(previewButton);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);

            SheetGridHistory.AddNumberColumn(grid);
            nameColumn = new SheetAffixColumn("Sheet Name", "SheetName", "FinalSheetName", 250);
            grid.Columns.Add(nameColumn);
            var numberColumn = new SheetAffixColumn("Sheet Number", "SheetNumber", "FinalSheetNumber", 155);
            grid.Columns.Add(numberColumn);
            var titleBlock = TitleBlockColumn(titleBlocks);
            grid.Columns.Add(titleBlock);
            EnableTitleBlockDropdown(titleBlock);
            SheetViewParameterGrid.RegisterChoice<CreateSheetRow, CreateSheetTitleBlock>(titleBlock,
                row => titleBlocks.FirstOrDefault(option => option.Id.Equals(row.TitleBlockTypeId)), row => titleBlocks,
                option => option == null ? "" : option.Name,
                (row, option) => row.TitleBlockTypeId = option == null ? ElementId.InvalidElementId : option.Id);
            grid.ItemsSource = rows;
            grid.SelectedCellsChanged += (sender, args) => UpdateActions();
            grid.CellEditEnding += (sender, args) =>
            {
                ClearValidation();
                if (previewFrame.Visibility == Visibility.Visible)
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(() => RevitTableLayout.RefreshWidths(preview)));
            };
            RevitTableLayout.Apply(grid, displayText: (column, item) =>
            {
                var row = item as CreateSheetRow;
                if (row == null) return null;
                if (column == nameColumn) return row.FinalSheetName;
                return column == numberColumn ? row.FinalSheetNumber : null;
            });
            RevitTableLayout.EnableRowInsertion(grid, InsertRow);
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            SheetViewParameterGrid.EnableEditing(grid, rows, previous => NewRow(), history, RowsChanged, ShowValidation,
                skipBlankClipboardRows: true);
            history.EnableShortcuts(this, grid, RemoveRows, RowsChanged);
            layout.Children.Add(BuildTables());
            history.EnableSorting(grid, rows, (column, row) =>
            {
                if (column == nameColumn) return row.FinalSheetName;
                if (column == numberColumn) return row.FinalSheetNumber;
                return SheetViewParameterGrid.SortText(column, row);
            }, CommitGrid, RowsChanged, mirror: preview);
            rows.Add(NewRow());
            RowsChanged();
            Loaded += (sender, args) => FocusRow(rows[0]);
        }

        internal IList<CreateSheetRow> Requests { get; private set; }

        private DockPanel BuildToolbar()
        {
            var toolbar = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 9) };
            var addRow = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Row", "Add Row", "Add a sheet row.");
            addRow.Click += (sender, args) => AddRow(rows.Count, selectName: true);
            removeRow.Click += (sender, args) => RemoveRows();
            toolbar.Children.Add(addRow);
            toolbar.Children.Add(removeRow);
            var openExcel = SheetViewParameterGrid.OpenExcelButton(this, ShowValidation);
            openExcel.Margin = new Thickness(0);
            DockPanel.SetDock(openExcel, Dock.Right);
            toolbar.Children.Add(openExcel);
            return toolbar;
        }

        private Grid BuildTables()
        {
            var tables = new Grid();
            tables.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            tables.ColumnDefinitions.Add(previewColumn);
            tables.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tables.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tables.RowDefinitions.Add(new RowDefinition());
            affixEditor.Content = affixInput;
            affixEditor.ContentTemplate = AffixEditorTemplate();
            Grid.SetColumnSpan(affixEditor, 2);
            tables.Children.Add(affixEditor);
            var appliedAffixes = BuildAffixBands();
            Grid.SetRow(appliedAffixes, 1);
            tables.Children.Add(appliedAffixes);
            Grid.SetRow(previewHeading, 1);
            Grid.SetColumn(previewHeading, 1);
            tables.Children.Add(previewHeading);

            var inputFrame = GridFrame(grid);
            Grid.SetRow(inputFrame, 2);
            tables.Children.Add(inputFrame);
            SheetGridHistory.AddNumberColumn(preview);
            preview.Columns.Add(new DataGridTextColumn { Header = "Sheet Name", Binding = new Binding("FinalSheetName"), Width = 155 });
            preview.Columns.Add(new DataGridTextColumn { Header = "Sheet Number", Binding = new Binding("FinalSheetNumber"), Width = 110 });
            preview.ItemsSource = rows;
            RevitTableLayout.Apply(preview);
            RevitTableLayout.EnableClickAwaySelection(this, preview);
            Grid.SetRow(previewFrame, 2);
            Grid.SetColumn(previewFrame, 1);
            tables.Children.Add(previewFrame);
            return tables;
        }

        private static Border GridFrame(DataGrid table)
        {
            return new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(215, 219, 224)), BorderThickness = new Thickness(1),
                Background = Brushes.White, CornerRadius = new CornerRadius(5), Child = table };
        }

        private void ShowPreview(bool show)
        {
            previewHeading.Visibility = previewFrame.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            previewColumn.Width = show ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
            MinWidth = show ? 820 : 565;
            previewButton.Content = show ? "Hide Preview" : "Preview";
            if (show) RevitTableLayout.RefreshWidths(preview);
        }

        private double MeasureText(string label)
        {
            var text = new TextBlock { Text = label, FontFamily = FontFamily, FontSize = FontSize, FontWeight = FontWeights.SemiBold };
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(text.DesiredSize.Width);
        }

        private static Binding EditBinding(string path)
        {
            return new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
        }

        private static Button Action(string label)
        {
            return RevitButtonLayout.Center(new Button { Content = label, Padding = new Thickness(13, 0, 13, 0), Height = 32,
                Margin = new Thickness(0, 0, 8, 0) });
        }

        private bool CommitGrid()
        {
            return grid.CommitEdit(DataGridEditingUnit.Cell, true) && grid.CommitEdit(DataGridEditingUnit.Row, true);
        }

        private void AddRow(int index, bool selectName = false)
        {
            if (!CommitGrid()) return;
            var row = NewRow();
            CopyAffixesInsideRange(row, index);
            rows.Insert(index, row);
            history.Record(() => rows.Remove(row));
            RowsChanged();
            if (selectName && IsLoaded) FocusRow(row);
            else grid.ScrollIntoView(row);
        }

        private void InsertRow(object item, bool below)
        {
            int index = rows.IndexOf(item as CreateSheetRow);
            if (index >= 0) AddRow(below ? index + 1 : index);
        }

        private CreateSheetRow NewRow()
        {
            return new CreateSheetRow { TitleBlockTypeId = defaultTitleBlockTypeId };
        }

        private void RemoveRows()
        {
            if (!CommitGrid()) return;
            var targets = grid.SelectedCells.Select(cell => cell.Item).OfType<CreateSheetRow>().Distinct().ToArray();
            history.RemoveRows(rows, targets);
            RowsChanged();
        }

        private void AddParameter()
        {
            if (!CommitGrid()) return;
            var choices = parameters.Where(option => !addedParameters.Contains(option.Key)).ToList();
            var selected = SheetViewParameterGrid.Choose(this, Title, choices);
            if (selected == null) return;
            var column = SheetViewParameterGrid.AddColumn(grid, selected);
            if (column == null) return;
            addedParameters.Add(selected.Key);
            history.Record(() => { grid.Columns.Remove(column); addedParameters.Remove(selected.Key); });
            RowsChanged();
        }

        private void FocusRow(CreateSheetRow row)
        {
            grid.SelectedCells.Clear();
            grid.ScrollIntoView(row, nameColumn);
            var cell = new DataGridCellInfo(row, nameColumn);
            grid.CurrentCell = cell;
            if (!grid.SelectedCells.Contains(cell)) grid.SelectedCells.Add(cell);
            grid.Focus();
        }

        private void UpdateActions()
        {
            addParameter.IsEnabled = addedParameters.Count < parameters.Count;
            removeRow.IsEnabled = grid.SelectedCells.Any(cell => cell.Item is CreateSheetRow);
            affixEditor.IsEnabled = create.IsEnabled = rows.Count > 0;
        }

        private void RowsChanged()
        {
            SheetGridHistory.Renumber(grid);
            RefreshAffixBands();
            if (previewFrame.Visibility == Visibility.Visible) RevitTableLayout.RefreshWidths(preview);
            ClearValidation();
            UpdateActions();
        }

        private void ClearValidation()
        {
            validation.Visibility = Visibility.Collapsed;
            validation.Text = string.Empty;
        }

        private void ShowValidation(string message)
        {
            validation.Text = message;
            validation.Visibility = Visibility.Visible;
        }

        private void Confirm()
        {
            if (!CommitGrid() || rows.Count == 0) return;
            var usedNumbers = new HashSet<string>(existingNumbers, existingNumbers.Comparer);
            for (int index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                string error = CreateSheetsService.ValidateRow(row, usedNumbers);
                if (error != null)
                {
                    ShowValidation(CreateSheetsService.RowError(index, error));
                    FocusRow(row);
                    return;
                }
                usedNumbers.Add(row.FinalSheetNumber);
            }
            Requests = rows.ToList();
            DialogResult = true;
        }
    }
}

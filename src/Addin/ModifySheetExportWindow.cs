using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace BimTd.Revit
{
    internal sealed class ModifySheetExportWindow : RevitToolWindow
    {
        readonly IList<ModifySheetExportRow> rows;
        readonly List<CheckBox> optional = new List<CheckBox>();
        readonly ComboBox group = new ComboBox { Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
        readonly TextBlock count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick,
            Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        readonly Button export = ActionButton("Export");
        bool updating;
        internal bool BackRequested { get; private set; }

        internal ModifySheetExportWindow(IList<ModifySheetExportRow> rows, IList<ModifySheetExportField> fields)
        {
            this.rows = rows;
            Title = "bimTD - Modify Sheets";
            Width = 900;
            Height = 550;
            MinWidth = 645;
            MinHeight = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var root = new DockPanel { Margin = new Thickness(16) };
            Content = root;
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var back = ActionButton("← Back");
            back.Click += (s, e) => { BackRequested = true; Close(); };
            toolbar.Children.Add(back);
            toolbar.Children.Add(new TextBlock { Text = "Sheet Export", FontSize = 18, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(toolbar, Dock.Top);
            root.Children.Add(toolbar);

            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 10, 0, 0) };
            var cancel = ActionButton("Cancel");
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0);
            DockPanel.SetDock(cancel, Dock.Right);
            footer.Children.Add(cancel);
            export.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            export.Foreground = Brushes.White;
            export.Click += (s, e) => Save();
            DockPanel.SetDock(export, Dock.Right);
            footer.Children.Add(export);
            footer.Children.Add(count);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            DockPanel.SetDock(error, Dock.Bottom);
            root.Children.Add(error);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            var left = new DockPanel { Margin = new Thickness(0, 0, 12, 0) };
            var sheetTools = new DockPanel { LastChildFill = false, Height = 32, Margin = new Thickness(0, 0, 0, 6) };
            var clear = ActionButton("Clear");
            clear.Margin = new Thickness(0);
            clear.Click += (s, e) => SetIncluded(rows, false);
            DockPanel.SetDock(clear, Dock.Right);
            sheetTools.Children.Add(clear);
            var all = ActionButton("Select all");
            all.Click += (s, e) => SetIncluded(rows, true);
            DockPanel.SetDock(all, Dock.Right);
            sheetTools.Children.Add(all);
            sheetTools.Children.Add(Heading("Sheets"));
            DockPanel.SetDock(sheetTools, Dock.Top);
            left.Children.Add(sheetTools);
            left.Children.Add(BuildTable());
            body.Children.Add(left);

            var right = new DockPanel();
            var fieldsHeading = Heading("Export columns");
            fieldsHeading.Height = 32;
            fieldsHeading.Margin = new Thickness(0, 0, 0, 6);
            DockPanel.SetDock(fieldsHeading, Dock.Top);
            right.Children.Add(fieldsHeading);
            var grouping = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var label = new Label { Content = "Group by", Target = group, Padding = new Thickness(0, 0, 0, 4) };
            grouping.Children.Add(label);
            group.Items.Add(new ComboBoxItem { Content = "No grouping" });
            foreach (var field in new[] { ModifySheetExportField.Number, ModifySheetExportField.SheetName }.Concat(fields))
                group.Items.Add(new ComboBoxItem { Content = field.Name, Tag = field });
            group.SelectedIndex = 0;
            grouping.Children.Add(group);
            DockPanel.SetDock(grouping, Dock.Bottom);
            right.Children.Add(grouping);
            var options = new StackPanel { Margin = new Thickness(8, 4, 8, 4) };
            foreach (var field in new[] { ModifySheetExportField.Number, ModifySheetExportField.SheetName }.Concat(fields))
            {
                var required = field == ModifySheetExportField.Number || field == ModifySheetExportField.SheetName;
                var choice = new CheckBox { Content = field.Name, Tag = field, IsChecked = required, IsEnabled = !required,
                    VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 3),
                    ToolTip = required ? "Always included in the workbook." : field.Name };
                options.Children.Add(choice);
                if (!required) optional.Add(choice);
            }
            CheckBox groupedColumn = null;
            bool wasChecked = false;
            group.SelectionChanged += (s, e) =>
            {
                if (groupedColumn != null)
                {
                    groupedColumn.IsEnabled = true;
                    groupedColumn.IsChecked = wasChecked;
                }
                var selected = (ComboBoxItem)group.SelectedItem;
                groupedColumn = optional.FirstOrDefault(choice => choice.Tag == selected.Tag);
                if (groupedColumn == null) return;
                wasChecked = groupedColumn.IsChecked == true;
                groupedColumn.IsChecked = true;
                groupedColumn.IsEnabled = false;
            };
            right.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = Brushes.LightGray, Background = Brushes.White,
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = options } });
            Grid.SetColumn(right, 1);
            body.Children.Add(right);
            root.Children.Add(body);
            foreach (var row in rows) row.PropertyChanged += (s, e) => { if (!updating) UpdateCount(); };
            UpdateCount();
        }

        DataGrid BuildTable()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
                IsReadOnly = true, CanUserSortColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow,
                RowHeight = 29, ColumnHeaderHeight = 31, ItemsSource = rows };
            var check = new FrameworkElementFactory(typeof(CheckBox));
            check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            check.SetBinding(ToggleButton.IsCheckedProperty, new Binding("Included") { Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            grid.Columns.Add(new DataGridTemplateColumn { Header = "Include", MinWidth = 75, Width = 75,
                CellTemplate = new DataTemplate { VisualTree = check } });
            grid.Columns.Add(new DataGridTextColumn { Header = "Sheet Number", Width = 145, Binding = new Binding("Number") });
            grid.Columns.Add(new DataGridTextColumn { Header = "Sheet Name", Width = 215, Binding = new Binding("Name") });
            grid.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Space || grid.SelectedItems.Count == 0) return;
                var highlighted = grid.SelectedItems.Cast<ModifySheetExportRow>().ToList();
                SetIncluded(highlighted, highlighted.Any(row => !row.Included));
                e.Handled = true;
            };
            RevitTableLayout.Apply(grid);
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            return grid;
        }

        void SetIncluded(IEnumerable<ModifySheetExportRow> sheets, bool included)
        {
            updating = true;
            try { foreach (var sheet in sheets) sheet.Included = included; }
            finally { updating = false; }
            UpdateCount();
        }

        void UpdateCount()
        {
            var selected = rows.Count(row => row.Included);
            count.Text = rows.Count == 0 ? "No project sheets available." : string.Format("{0} of {1} sheets selected", selected, rows.Count);
            export.IsEnabled = selected > 0;
        }

        void Save()
        {
            var picker = new SaveFileDialog { Title = Title, Filter = "Excel workbook (*.xlsx)|*.xlsx", DefaultExt = ".xlsx",
                FileName = "Sheets.xlsx", AddExtension = true, OverwritePrompt = true };
            if (picker.ShowDialog(this) != true) return;
            try
            {
                var columns = optional.Where(choice => choice.IsChecked == true).Select(choice => (ModifySheetExportField)choice.Tag).ToList();
                var selectedGroup = (ModifySheetExportField)((ComboBoxItem)group.SelectedItem).Tag;
                ModifySheetExportWorkbook.Write(picker.FileName, rows.Where(row => row.Included).ToList(), columns, selectedGroup);
                Close();
            }
            catch (Exception ex)
            {
                error.Text = "Could not export the workbook. " + ex.Message;
                error.Visibility = Visibility.Visible;
            }
        }

        static TextBlock Heading(string text)
        {
            return new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        }

        static Button ActionButton(string text)
        {
            return RevitButtonLayout.Center(new Button { Content = text, Height = 30, Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 8, 0) });
        }
    }
}

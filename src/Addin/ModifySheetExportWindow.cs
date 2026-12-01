using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Automation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;

namespace BimTd.Revit
{
    internal sealed class ModifySheetExportWindow : RevitToolWindow
    {
        readonly IList<ModifySheetExportRow> rows;
        readonly IList<ModifySheetExportField> fields;
        readonly List<ModifySheetExportField> rules = new List<ModifySheetExportField> { null };
        readonly Dictionary<DataGridColumn, ModifySheetExportField> columns = new Dictionary<DataGridColumn, ModifySheetExportField>();
        readonly StackPanel rulePanel = new StackPanel();
        readonly DataGrid sheets = Table();
        readonly DataGrid parameters = Table();
        readonly Button addRule = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "", "Add grouping rule", "Group sheets by another parameter.");
        readonly Run count = new Run { FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Brushes.DimGray };
        readonly TextBlock error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick,
            Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        readonly Button export = ActionButton("Export");
        const string ColumnHint = "Excel uses the column order shown above. Drag headers to reorder.";
        readonly TextBlock hint = new TextBlock { Text = ColumnHint, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        bool exportPositions;
        public bool ExportPositions
        {
            get { return exportPositions; }
            set
            {
                exportPositions = value;
                hint.Text = value ? "Excel will include the No. values shown in the preview. Drag headers to reorder the other columns." : ColumnHint;
            }
        }
        bool updating;
        internal bool BackRequested { get; private set; }

        internal ModifySheetExportWindow(IList<ModifySheetExportRow> rows, IList<ModifySheetExportField> fields)
        {
            this.rows = rows;
            this.fields = new[] { ModifySheetExportField.Number, ModifySheetExportField.SheetName }.Concat(fields).ToList();
            Title = "bimTD - Modify Sheets";
            Width = 1070;
            Height = 580;
            MinWidth = 730;
            MinHeight = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var root = new DockPanel { Margin = new Thickness(16) };
            Content = root;
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var back = SheetSelectionUi.BackButton();
            back.Margin = new Thickness(0, 0, 8, 0);
            back.Click += (s, e) => { BackRequested = true; Close(); };
            toolbar.Children.Add(back);
            toolbar.Children.Add(new TextBlock { Text = "Export Sheets to Excel", FontSize = 18, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(toolbar, Dock.Top);
            root.Children.Add(toolbar);

            var footer = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 10, 0, 0) };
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
            hint.Foreground = export.Background;
            footer.Children.Add(hint);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            DockPanel.SetDock(error, Dock.Bottom);
            root.Children.Add(error);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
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
            var sheetsHeading = Heading("Sheets");
            sheetsHeading.Inlines.Add(new Run("   "));
            sheetsHeading.Inlines.Add(count);
            sheetTools.Children.Add(sheetsHeading);
            DockPanel.SetDock(sheetTools, Dock.Top);
            left.Children.Add(sheetTools);
            BuildSheets();
            left.Children.Add(sheets);
            body.Children.Add(left);

            var right = new DockPanel();
            var fieldsHeading = Heading("Export columns");
            fieldsHeading.Height = 32;
            fieldsHeading.Margin = new Thickness(0, 0, 0, 6);
            DockPanel.SetDock(fieldsHeading, Dock.Top);
            right.Children.Add(fieldsHeading);
            var grouping = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            addRule.Height = 28;
            addRule.Width = 28;
            addRule.Padding = new Thickness(0);
            addRule.Margin = new Thickness(4, 0, 0, 0);
            addRule.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(addRule, Dock.Right);
            addRule.Click += (s, e) => { rules.Add(null); RefreshRules(); };
            grouping.Children.Add(addRule);
            grouping.Children.Add(new ScrollViewer { Content = rulePanel, MaxHeight = 185, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            DockPanel.SetDock(grouping, Dock.Bottom);
            right.Children.Add(grouping);
            BuildParameters();
            right.Children.Add(parameters);
            Grid.SetColumn(right, 1);
            body.Children.Add(right);
            root.Children.Add(body);
            foreach (var row in rows) row.PropertyChanged += (s, e) => QueueCount();
            UpdateColumns();
            RefreshRules();
            UpdateCount();
        }

        static DataGrid Table()
        {
            return new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
                IsReadOnly = true, CanUserSortColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow,
                RowHeight = 29, ColumnHeaderHeight = 31 };
        }

        static DataGridTemplateColumn IncludeColumn(bool parameter)
        {
            var check = new FrameworkElementFactory(typeof(SheetSelectionUi.RowCheckBox));
            check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            check.SetValue(FrameworkElement.TagProperty, "Included");
            check.SetBinding(ToggleButton.IsCheckedProperty, new Binding("Included") { Mode = BindingMode.OneWay });
            if (parameter) check.SetBinding(UIElement.IsEnabledProperty, new Binding("Editable"));
            check.SetBinding(AutomationProperties.NameProperty, new Binding(parameter ? "Name" : "Number") { StringFormat = "Include {0}" });
            return new DataGridTemplateColumn { Header = "Include", MinWidth = 70, Width = 70, SortMemberPath = "Included",
                CanUserReorder = false, CellTemplate = new DataTemplate { VisualTree = check } };
        }

        void BuildSheets()
        {
            var index = new DataGridTextColumn { Header = "No.", Binding = new Binding("RowNumber") { Mode = BindingMode.OneWay },
                Width = 58, IsReadOnly = true, CanUserReorder = false };
            var toggle = new FrameworkElementFactory(typeof(CheckBox));
            toggle.SetValue(ContentControl.ContentProperty, "No.");
            toggle.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            toggle.SetValue(AutomationProperties.NameProperty, "Export No. to Excel");
            toggle.SetValue(FrameworkElement.ToolTipProperty, "Include the preview row numbers in Excel.");
            toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding("ExportPositions") { Source = this, Mode = BindingMode.TwoWay });
            index.HeaderTemplate = new DataTemplate { VisualTree = toggle };
            var include = IncludeColumn(false);
            sheets.Columns.Add(index);
            sheets.Columns.Add(include);
            sheets.FrozenColumnCount = 2;
            var heading = new FrameworkElementFactory(typeof(TextBlock));
            heading.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            heading.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            var ancestors = new FrameworkElementFactory(typeof(Run));
            ancestors.SetBinding(Run.TextProperty, new Binding("Ancestors") { Mode = BindingMode.OneWay });
            ancestors.SetValue(TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(80, 91, 101)));
            heading.AppendChild(ancestors);
            var leaf = new FrameworkElementFactory(typeof(Run));
            leaf.SetBinding(Run.TextProperty, new Binding("Leaf") { Mode = BindingMode.OneWay });
            leaf.SetValue(TextElement.FontWeightProperty, FontWeights.SemiBold);
            heading.AppendChild(leaf);
            var band = new FrameworkElementFactory(typeof(Border));
            band.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(239, 243, 246)));
            band.SetValue(Border.PaddingProperty, new Thickness(9, 2, 9, 2));
            band.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Description"));
            band.AppendChild(heading);
            var groupStyle = new Style(typeof(DataGridRow));
            groupStyle.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(DataGridRow)) { VisualTree = band }));
            groupStyle.Setters.Add(new Setter(UIElement.FocusableProperty, false));
            sheets.RowStyleSelector = new GroupRowStyle(groupStyle);
            RevitTableLayout.Apply(sheets, allowColumnReorder: true, extraHeaderWidth: column => column == index ? 19 : 0, displayText: (column, item) =>
            {
                var row = item as ModifySheetExportRow;
                if (column == index && row != null) return row.RowNumber.ToString();
                ModifySheetExportField field;
                return row != null && columns.TryGetValue(column, out field) ? row.Value(field) : "";
            });
            var selectionHeader = new Style(typeof(DataGridColumnHeader), sheets.ColumnHeaderStyle);
            selectionHeader.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, "Include selects sheets and is omitted from Excel."));
            include.HeaderStyle = selectionHeader;
            var indexHeader = new Style(typeof(DataGridColumnHeader), sheets.ColumnHeaderStyle);
            indexHeader.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, "Include the preview row numbers in Excel."));
            index.HeaderStyle = indexHeader;
            SheetSelectionUi.EnableCheckbox(sheets, "Included", item => item is ModifySheetExportRow,
                item => ((ModifySheetExportRow)item).Included, (item, value) => ((ModifySheetExportRow)item).Included = value);
            RevitTableLayout.EnableClickAwaySelection(this, sheets);
        }

        sealed class GroupRowStyle : StyleSelector
        {
            readonly Style header;
            internal GroupRowStyle(Style header) { this.header = header; }
            public override Style SelectStyle(object item, DependencyObject container)
            {
                return item is ModifySheetExportPath ? header : null;
            }
        }

        void BuildParameters()
        {
            parameters.Columns.Add(IncludeColumn(true));
            parameters.Columns.Add(new DataGridTextColumn { Header = "Parameter", Width = 150, Binding = new Binding("Name") });
            parameters.ItemsSource = fields;
            RevitTableLayout.Apply(parameters);
            SheetSelectionUi.EnableCheckbox(parameters, "Included",
                item => item is ModifySheetExportField && ((ModifySheetExportField)item).Editable,
                item => ((ModifySheetExportField)item).Included,
                (item, value) => { ((ModifySheetExportField)item).Choose(value); UpdateColumns(); });
            RevitTableLayout.EnableClickAwaySelection(this, parameters);
        }

        void UpdateColumns()
        {
            foreach (var pair in columns.Where(pair => !pair.Value.Included).ToArray())
            {
                columns.Remove(pair.Key);
                sheets.Columns.Remove(pair.Key);
            }
            var existing = new HashSet<ModifySheetExportField>(columns.Values);
            foreach (var field in fields.Where(field => field.Included && !existing.Contains(field)))
            {
                var path = field == ModifySheetExportField.Number ? "Number" : field == ModifySheetExportField.SheetName ? "Name" :
                    "[" + field.Id.ToString(CultureInfo.InvariantCulture) + "]";
                var column = new DataGridTextColumn { Header = field.Name, Width = field == ModifySheetExportField.SheetName ? 180 : 130,
                    Binding = new Binding(path) { Mode = BindingMode.OneWay } };
                columns.Add(column, field);
                sheets.Columns.Add(column);
            }
        }

        internal IList<ModifySheetExportField> OrderedColumns()
        {
            var ordered = columns.OrderBy(pair => pair.Key.DisplayIndex).Select(pair => pair.Value).ToList();
            if (ExportPositions) ordered.Insert(0, ModifySheetExportField.Position);
            return ordered;
        }

        internal IList<ModifySheetExportField> GroupFields()
        {
            return rules.Where(field => field != null).ToList();
        }

        void RefreshRules()
        {
            rulePanel.Children.Clear();
            for (int i = 0; i < rules.Count; i++)
            {
                int index = i;
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
                var combo = new ComboBox { Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
                var label = new Label { Content = i == 0 ? "Group by" : "Then by", Target = combo, Width = 61,
                    Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(label, Dock.Left);
                line.Children.Add(label);
                AutomationProperties.SetName(combo, (i == 0 ? "Group by" : "Then by " + i));
                var remove = RevitButtonLayout.IconAction(RevitButtonLayout.DeleteGlyph, "", "Remove grouping rule", "Remove this grouping rule.");
                remove.Height = 28;
                remove.Margin = new Thickness(4, 0, 0, 0);
                remove.Width = 28;
                remove.Padding = new Thickness(0);
                remove.Visibility = rules.Count > 1 || rules[i] != null ? Visibility.Visible : Visibility.Collapsed;
                remove.Click += (s, e) => { rules.RemoveAt(index); if (rules.Count == 0) rules.Add(null); RefreshRules(); };
                DockPanel.SetDock(remove, Dock.Right);
                line.Children.Add(remove);
                combo.Items.Add(new ComboBoxItem { Content = i == 0 ? "No grouping" : "Select a parameter" });
                foreach (var field in fields.Where(field => field == rules[index] || !rules.Contains(field)))
                {
                    var option = new ComboBoxItem { Content = field.Name, Tag = field };
                    combo.Items.Add(option);
                    if (field == rules[index]) combo.SelectedItem = option;
                }
                if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
                combo.SelectionChanged += (s, e) =>
                {
                    var selection = combo.SelectedItem as ComboBoxItem;
                    if (selection == null) return;
                    rules[index] = selection.Tag as ModifySheetExportField;
                    if (rules[index] == null) rules.RemoveRange(index + 1, rules.Count - index - 1);
                    RefreshRules();
                };
                line.Children.Add(combo);
                rulePanel.Children.Add(line);
            }
            var grouped = GroupFields();
            addRule.Visibility = grouped.Count < fields.Count && rules.All(field => field != null) ? Visibility.Visible : Visibility.Collapsed;
            sheets.ItemsSource = ModifySheetExportOrder.Preview(rows, grouped).ToList();
        }

        bool countQueued;
        void QueueCount()
        {
            if (updating || countQueued) return;
            countQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { countQueued = false; UpdateCount(); }));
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
            count.Text = rows.Count == 0 ? "No project sheets available." : string.Format("{0} of {1} {2} selected", selected, rows.Count, rows.Count == 1 ? "sheet" : "sheets");
            export.IsEnabled = selected > 0;
        }

        void Save()
        {
            var picker = new SaveFileDialog { Title = Title, Filter = "Excel workbook (*.xlsx)|*.xlsx", DefaultExt = ".xlsx",
                FileName = "Sheets.xlsx", AddExtension = true, OverwritePrompt = true };
            if (picker.ShowDialog(this) != true) return;
            try
            {
                ModifySheetExportWorkbook.Write(picker.FileName, rows.Where(row => row.Included).ToList(), OrderedColumns(), GroupFields());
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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace BimTd.Revit
{
    internal sealed class ModifySheetRenameWindow : RevitToolWindow
    {
        readonly IList<ModifySheetRenameRow> rows;
        readonly IList<string> existingNumbers;
        const string NameKey = "SheetName", NumberKey = "SheetNumber";
        readonly Grid ruleBar = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        readonly Dictionary<string, ModifySheetRule> rules = new Dictionary<string, ModifySheetRule>();
        readonly Dictionary<string, DataGridColumn> results = new Dictionary<string, DataGridColumn>();
        readonly Dictionary<DataGridColumn, string> editable = new Dictionary<DataGridColumn, string>();
        readonly Func<IList<SheetViewParameterOption>> options;
        readonly Func<ModifySheetRenameRow, SheetViewParameterOption, string> readValue;
        readonly StackPanel scopes = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        Style previewHeader;
        readonly TextBlock ruleHint = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(198, 90, 17)),
            Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        string firstNumber = "001";
        readonly TextBlock count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        readonly Button rename = Button("Apply");
        readonly DataGrid grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false,
            CanUserDeleteRows = false, CanUserSortColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(218, 222, 227)),
            VerticalGridLinesBrush = new SolidColorBrush(Color.FromRgb(218, 222, 227)),
            SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow,
            RowHeight = 30, ColumnHeaderHeight = 32, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        bool refreshQueued;
        internal bool Back { get; private set; }
        internal IList<ModifySheetRenameRow> Changes { get; private set; }

        internal ModifySheetRenameWindow(IList<ModifySheetRenameRow> sheets, IList<string> existingNumbers,
            Func<IList<SheetViewParameterOption>> options = null, Func<ModifySheetRenameRow, SheetViewParameterOption, string> readValue = null)
        {
            this.options = options;
            this.readValue = readValue;
            rows = sheets;
            for (int i = 0; i < rows.Count; i++) rows[i].RowNumber = i + 1;
            this.existingNumbers = existingNumbers;
            Title = "bimTD - " + ModifySheetRename.ButtonName;
            Width = 1040;
            Height = 590;
            MinWidth = 590;
            MinHeight = 360;
            FontSize = 13;
            FontFamily = new FontFamily("Segoe UI");
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            var layout = new DockPanel { Margin = new Thickness(18) };
            Content = layout;
            var top = new StackPanel();
            DockPanel.SetDock(top, Dock.Top);
            layout.Children.Add(top);
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var back = SheetSelectionUi.BackButton();
            back.Margin = new Thickness(0, 0, 8, 0);
            back.Click += (s, e) => { Back = true; DialogResult = false; };
            heading.Children.Add(back);
            heading.Children.Add(new TextBlock { Text = "Modify Sheet", FontSize = 20, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            top.Children.Add(heading);

            var add = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Parameter", "Add Parameter", "Add a sheet parameter or a naming rule.");
            add.Margin = new Thickness(14, 0, 0, 0);
            add.Height = 28;
            add.Click += (s, e) => ChooseField();
            heading.Children.Add(add);
            var ruleScroll = new ScrollViewer { Content = ruleBar, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            top.Children.Add(ruleScroll);

            var actions = new WrapPanel { Margin = new Thickness(0, 9, 0, 7) };
            var all = Button("Select all");
            var none = Button("Clear selection");
            all.Click += (s, e) => { ShowControls(); foreach (var row in rows) row.Included = true; };
            none.Click += (s, e) => { foreach (var row in rows) row.Included = false; };
            actions.Children.Add(all);
            actions.Children.Add(none);
            actions.Children.Add(count);
            actions.Children.Add(ruleHint);
            top.Children.Add(actions);

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            layout.Children.Add(bottom);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var cancel = Button("Cancel");
            cancel.Margin = new Thickness(0);
            cancel.IsCancel = true;
            rename.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            rename.Foreground = Brushes.White;
            rename.Click += (s, e) => Confirm();
            buttons.Children.Add(rename);
            buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            var everySheet = Button("Renumber All Sheets");
            everySheet.Background = rename.Background;
            everySheet.Foreground = Brushes.White;
            everySheet.Click += (s, e) => Renumber(true);
            var specified = Button("Renumber Specified Sheets");
            specified.ToolTip = "Tick Include for the sheets to renumber.";
            specified.Click += (s, e) => Renumber(false);
            scopes.Children.Add(everySheet);
            scopes.Children.Add(specified);
            DockPanel.SetDock(scopes, Dock.Left);
            bottom.Children.Add(scopes);
            bottom.Children.Add(error);

            var include = CheckColumn("Include", "Included", 70);
            var viewports = CheckColumn("Show viewports", "ShowViewports", 115, "HasViewports");
            SheetGridHistory.AddNumberColumn(grid);
            grid.Columns.Add(include);
            grid.Columns.Add(viewports);
            var currentNumber = Column("Sheet Number", "CurrentNumber", 124, false);
            grid.Columns.Add(currentNumber);
            var number = Column("New number", "NewNumber", 120, false);
            var current = Column("Sheet Name", "CurrentName", 225, false);
            var name = Column("New name", "NewName", 240, false);
            grid.Columns.Add(number);
            grid.Columns.Add(current);
            grid.Columns.Add(name);
            editable.Add(currentNumber, NumberKey);
            editable.Add(current, NameKey);
            results.Add(NumberKey, number);
            results.Add(NameKey, name);
            foreach (var column in grid.Columns.Where(c => c != currentNumber && c != current))
                column.Visibility = Visibility.Collapsed;
            RevitTableLayout.Apply(grid, displayText: (col, item) =>
            {
                var field = col.SortMemberPath;
                SheetParameterDraft value;
                if (field == null || !((ModifySheetRenameRow)item).Fields.TryGetValue(field, out value)) return null;
                return editable.ContainsKey(col) ? value.Current : value.Result;
            });
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            SheetSelectionUi.EnableCheckbox(grid, "Included", item => true, item => ((ModifySheetRenameRow)item).Included,
                (item, value) => ((ModifySheetRenameRow)item).Included = value);
            SheetSelectionUi.EnableCheckbox(grid, "ShowViewports", item => ((ModifySheetRenameRow)item).HasViewports,
                item => ((ModifySheetRenameRow)item).ShowViewports, (item, value) => ((ModifySheetRenameRow)item).ShowViewports = value);
            var originalHint = new Style(typeof(DataGridCell), grid.CellStyle);
            originalHint.Setters.Add(new Setter(ToolTipProperty, new Binding("OriginalName") { StringFormat = "Original name: {0}" }));
            current.CellStyle = originalHint;
            var originalNumberHint = new Style(typeof(DataGridCell), grid.CellStyle);
            originalNumberHint.Setters.Add(new Setter(ToolTipProperty, new Binding("Number") { StringFormat = "Original number: {0}" }));
            currentNumber.CellStyle = originalNumberHint;
            previewHeader = new Style(typeof(DataGridColumnHeader), grid.ColumnHeaderStyle);
            previewHeader.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(198, 90, 17))));
            name.HeaderStyle = number.HeaderStyle = previewHeader;
            name.CellStyle = ResultCells(false);
            number.CellStyle = ResultCells(true);
            viewports.CellStyle = LockedCells("HasViewports");
            foreach (var column in new[] { currentNumber, current, name, number }) RevitTableLayout.EditOnDoubleClick(grid, column);
            grid.BeginningEdit += (s, e) =>
            {
                string key;
                var row = (ModifySheetRenameRow)e.Row.Item;
                if (editable.TryGetValue(e.Column, out key))
                {
                    SheetParameterDraft draft;
                    if (row.Fields.TryGetValue(key, out draft) && !draft.Editable) { e.Cancel = true; return; }
                    ShowResult(key);
                }
                else if (!row.Included) e.Cancel = true;
            };
            ConfigureViewportDetails();
            grid.ItemsSource = rows;
            var body = new Grid();
            body.Children.Add(grid);
            layout.Children.Add(body);
            if (rows.Count == 0)
            {
                body.Children.Add(new TextBlock { Text = "This project contains no sheets to modify.",
                    Foreground = Brushes.DimGray, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
                add.IsEnabled = actions.IsEnabled = false;
            }
            foreach (var row in rows) row.PropertyChanged += (s, e) => { if (e.PropertyName != "ShowViewports") QueueRefresh(); };
            Refresh();
        }

        void Renumber(bool allSheets)
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            int total = allSheets ? rows.Count : rows.Count(row => row.Included);
            if (total == 0)
            {
                error.Text = rows.Count == 0 ? "This project has no sheets to renumber." : "Tick Include for the sheets you want to renumber.";
                error.Visibility = Visibility.Visible;
                return;
            }
            var dialog = new Window { Owner = this, Title = Title, Width = 375, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FontFamily = FontFamily, FontSize = FontSize, Background = Background };
            var panel = new StackPanel { Margin = new Thickness(16) };
            dialog.Content = panel;
            panel.Children.Add(new TextBlock { Text = "Renumber " + ModifySheetRename.SheetCount(total),
                FontWeight = FontWeights.SemiBold, FontSize = 17, Margin = new Thickness(0, 0, 0, 12) });
            if (allSheets) panel.Children.Add(new TextBlock { Text = "This will renumber all " + ModifySheetRename.SheetCount(total)
                + " listed for this project, including unchecked sheets. Review the new numbers before applying them to the model.",
                TextWrapping = TextWrapping.Wrap, Foreground = ruleHint.Foreground, Margin = new Thickness(0, 0, 0, 10) });
            var input = new TextBox { Text = firstNumber, Height = 28, Padding = new Thickness(5, 0, 5, 0),
                VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(input, "First number");
            panel.Children.Add(new Label { Content = "_First number", Target = input, Padding = new Thickness(0, 0, 0, 3) });
            panel.Children.Add(input);
            var example = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(example);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            var apply = Button("Apply");
            apply.IsDefault = true;
            apply.Click += (s, e) => dialog.DialogResult = true;
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0);
            actions.Children.Add(apply);
            actions.Children.Add(cancel);
            panel.Children.Add(actions);
            Action preview = () =>
            {
                apply.IsEnabled = ModifySheetRename.ValidFirstNumber(input.Text);
                example.Text = apply.IsEnabled ? "Sequence: " + input.Text + " → " + ModifySheetRename.NextNumber(input.Text)
                    : "Enter a sheet number using characters allowed by Revit.";
            };
            input.TextChanged += (s, e) => preview();
            preview();
            dialog.ContentRendered += (s, e) => { input.Focus(); input.SelectAll(); };
            if (dialog.ShowDialog() == true && ModifySheetRename.SetSequence(grid.Items.Cast<ModifySheetRenameRow>(), input.Text, allSheets))
            {
                firstNumber = input.Text;
                ShowResult(NumberKey);
            }
        }

        Style ResultCells(bool number)
        {
            var style = LockedCells("Included");
            var menu = new ContextMenu();
            var restore = new MenuItem { Header = number ? "Restore generated number" : "Restore generated name" };
            var rule = new MenuItem { Header = "Return to number rule" };
            menu.Items.Add(restore);
            if (number) menu.Items.Add(rule);
            Func<ModifySheetRenameRow> target = () => ((DataGridCell)menu.PlacementTarget).DataContext as ModifySheetRenameRow;
            menu.Opened += (s, e) =>
            {
                var row = target();
                restore.IsEnabled = row.Included && (number ? row.HasManualNumber : row.HasManualName);
                rule.Visibility = row.Included && row.HasSequence ? Visibility.Visible : Visibility.Collapsed;
            };
            restore.Click += (s, e) =>
            {
                var row = target();
                if (number) row.RestoreNumber(); else row.RestoreName();
            };
            rule.Click += (s, e) => target().RestoreNumber(true);
            style.Setters.Add(new Setter(ContextMenuService.ContextMenuProperty, menu));
            return style;
        }

        void ShowControls()
        {
            foreach (var col in grid.Columns.Take(3)) col.Visibility = Visibility.Visible;
        }

        void ShowResult(string key)
        {
            ShowControls();
            results[key].Visibility = Visibility.Visible;
            RevitTableLayout.RefreshWidths(grid);
        }

        void ChooseField()
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            var choices = new[] {
                new SheetViewParameterOption { Key = NumberKey, Name = "Sheet Number", Hint = "Renumber or edit sheet numbers" },
                new SheetViewParameterOption { Key = NameKey, Name = "Sheet Name", Hint = "Edit sheet names" }
            }.Concat(options == null ? Enumerable.Empty<SheetViewParameterOption>() : options())
                .Where(option => !rules.ContainsKey(option.Key)).ToList();
            if (choices.Count == 0) { error.Text = "All editable sheet parameters have been added."; error.Visibility = Visibility.Visible; return; }
            var optionToAdd = SheetViewParameterGrid.Choose(this, Title, choices);
            if (optionToAdd != null) AddField(optionToAdd);
        }

        internal void AddField(SheetViewParameterOption option)
        {
            var key = option.Key;
            if (rules.ContainsKey(key)) return;
            rules.Add(key, new ModifySheetRule());
            ShowControls();
            if (key == NumberKey) scopes.Visibility = Visibility.Visible;
            if (!results.ContainsKey(key))
            {
                foreach (var row in rows)
                    row.Fields.Add(key, new SheetParameterDraft(row, option, readValue(row, option)));
                string path = "Fields[" + key + "].";
                var current = Column(option.Name, path + "Current", 155, false);
                var result = Column("New " + option.Name, path + "Result", 155, false);
                current.SortMemberPath = result.SortMemberPath = key;
                editable.Add(current, key);
                results.Add(key, result);
                result.HeaderStyle = previewHeader;
                result.Visibility = Visibility.Collapsed;
                grid.Columns.Add(current);
                grid.Columns.Add(result);
                current.CellStyle = LockedCells(path + "Editable", true);
                result.CellStyle = LockedCells(path + "ResultEditable", true);
                RevitTableLayout.EditOnDoubleClick(grid, current);
                RevitTableLayout.EditOnDoubleClick(grid, result);
            }

            var labels = new[] { "Find", "Replace with", "Prefix", "Suffix" };
            if (ruleBar.RowDefinitions.Count == 0)
            {
                ruleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ruleBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int i = 0; i < labels.Length; i++)
                {
                    ruleBar.ColumnDefinitions.Add(new ColumnDefinition());
                    var title = new TextBlock { Text = labels[i] };
                    Grid.SetColumn(title, i + 1);
                    ruleBar.Children.Add(title);
                }
            }
            int line = ruleBar.RowDefinitions.Count;
            ruleBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = option.Name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            Grid.SetRow(label, line);
            ruleBar.Children.Add(label);
            var boxes = new TextBox[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                var box = new TextBox { Height = 27, Padding = new Thickness(5, 0, 5, 0),
                    VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, i == 3 ? 0 : 8, 1) };
                boxes[i] = box;
                AutomationProperties.SetName(box, option.Name + " " + labels[i]);
                Grid.SetRow(box, line);
                Grid.SetColumn(box, i + 1);
                ruleBar.Children.Add(box);
            }
            foreach (var box in boxes) box.TextChanged += (s, e) =>
            {
                var rule = new ModifySheetRule(boxes[0].Text, boxes[1].Text, boxes[2].Text, boxes[3].Text);
                rules[key] = rule;
                ShowResult(key);
                if (key == NameKey || key == NumberKey)
                {
                    var names = GetRule(NameKey);
                    var numbers = GetRule(NumberKey);
                    foreach (var row in rows) row.UpdateRules(names, numbers);
                }
                else foreach (var row in rows) row.Fields[key].SetRule(rule);
                QueueRefresh();
            };
            ruleBar.Visibility = Visibility.Visible;
        }

        ModifySheetRule GetRule(string key)
        {
            ModifySheetRule rule;
            return rules.TryGetValue(key, out rule) ? rule : new ModifySheetRule();
        }

        static DataGridTemplateColumn CheckColumn(string label, string property, double width, string enabled = null)
        {
            var check = new FrameworkElementFactory(typeof(SheetSelectionUi.RowCheckBox));
            check.SetValue(TagProperty, property);
            check.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            check.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            check.SetBinding(ToggleButton.IsCheckedProperty, new Binding(property) { Mode = BindingMode.OneWay });
            if (enabled != null) check.SetBinding(IsEnabledProperty, new Binding(enabled));
            check.SetBinding(AutomationProperties.NameProperty, new Binding("Number") {
                StringFormat = (property == "Included" ? "Include sheet {0}" : "Show viewports on sheet {0}") });
            return new DataGridTemplateColumn { Header = label, Width = width, MinWidth = width, IsReadOnly = true,
                SortMemberPath = property, CellTemplate = new DataTemplate { VisualTree = check } };
        }

        Style LockedCells(string eligible, bool disable = false)
        {
            var style = new Style(typeof(DataGridCell), grid.CellStyle);
            var locked = new DataTrigger { Binding = new Binding(eligible), Value = false };
            locked.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(239, 240, 242))));
            locked.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.DimGray));
            if (disable) locked.Setters.Add(new Setter(IsEnabledProperty, false));
            style.Triggers.Add(locked);
            return style;
        }

        void ConfigureViewportDetails()
        {
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.MarginProperty, new Thickness(21, 4, 8, 6));
            var heading = new FrameworkElementFactory(typeof(TextBlock));
            heading.SetBinding(TextBlock.TextProperty, new Binding("Number") { StringFormat = "Viewports on {0}" });
            heading.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            panel.AppendChild(heading);
            panel.AppendChild(ViewportLine(true));
            var list = new FrameworkElementFactory(typeof(ItemsControl));
            list.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Viewports"));
            list.SetValue(ItemsControl.ItemTemplateProperty, new DataTemplate { VisualTree = ViewportLine(false) });
            panel.AppendChild(list);
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(244, 248, 251)));
            frame.AppendChild(panel);
            grid.RowDetailsTemplate = new DataTemplate { VisualTree = frame };
            var style = new Style(typeof(DataGridRow));
            style.Setters.Add(new Setter(DataGridRow.DetailsVisibilityProperty,
                new Binding("ShowViewports") { Converter = new BooleanToVisibilityConverter() }));
            grid.RowStyle = style;
            grid.AreRowDetailsFrozen = true;
        }

        static FrameworkElementFactory ViewportLine(bool header)
        {
            var line = new FrameworkElementFactory(typeof(DockPanel));
            var labels = new[] { "No.", "Detail no.", "View name" };
            var fields = new[] { "Position", "DetailNumber", "ViewName" };
            for (int i = 0; i < fields.Length; i++)
            {
                var text = new FrameworkElementFactory(typeof(TextBlock));
                if (i < 2) text.SetValue(FrameworkElement.WidthProperty, i == 0 ? 42d : 80d);
                text.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 8, 1));
                text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
                if (header)
                {
                    text.SetValue(TextBlock.TextProperty, labels[i]);
                    text.SetValue(TextBlock.ForegroundProperty, Brushes.DimGray);
                }
                else text.SetBinding(TextBlock.TextProperty, new Binding(fields[i]) { TargetNullValue = "—" });
                line.AppendChild(text);
            }
            return line;
        }

        void QueueRefresh()
        {
            if (refreshQueued) return;
            refreshQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
            {
                refreshQueued = false;
                Refresh();
            }));
        }

        static bool Matches(ModifySheetRenameRow row, string key, ModifySheetRule rule)
        {
            if (key == NameKey) return rule.Matches(row.CurrentName);
            if (key == NumberKey) return rule.Matches(row.CurrentNumber);
            var draft = row.Fields[key];
            return draft.Editable && rule.Matches(draft.Current);
        }

        void Refresh()
        {
            int changed = rows.Count(r => r.Changed);
            int selected = rows.Count(r => r.Included);
            string hint = "";
            if (rules.Values.Any(rule => rule.HasInput))
            {
                if (selected == 0) hint = "Please select at least one sheet.";
                else if (!rows.Any(row => row.Included && rules.Any(pair => Matches(row, pair.Key, pair.Value))))
                    hint = "No selected sheets match the entered rules.";
            }
            ruleHint.Text = hint;
            ruleHint.Visibility = hint.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            count.Text = selected + " selected  ·  " + changed + " changed";
            rename.IsEnabled = changed > 0;
            error.Visibility = Visibility.Collapsed;
            RevitTableLayout.RefreshWidths(grid);
        }

        void Confirm()
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            var changes = rows.Where(r => r.Changed).ToArray();
            if (changes.Length == 0) return;
            var message = ModifySheetRename.Validate(changes, existingNumbers);
            if (message != null)
            {
                error.Text = message;
                error.Visibility = Visibility.Visible;
                return;
            }
            if (MessageBox.Show(this, "Update " + ModifySheetRename.SheetCount(changes.Length) + " as shown in the preview?",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Changes = changes;
            DialogResult = true;
        }

        static Button Button(string label)
        {
            return RevitButtonLayout.Center(new Button { Content = label, Height = 28, MinWidth = 65,
                Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 0, 7, 0) });
        }

        static DataGridTextColumn Column(string label, string property, int width, bool readOnly)
        {
            return new DataGridTextColumn { Header = label, Width = width, IsReadOnly = readOnly,
                Binding = new Binding(property) { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } };
        }
    }
}

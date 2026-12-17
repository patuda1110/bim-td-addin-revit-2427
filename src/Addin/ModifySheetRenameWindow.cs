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
        readonly ScrollViewer ruleScroll;
        readonly Grid ruleBar = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        readonly Dictionary<string, ModifySheetRule> rules = new Dictionary<string, ModifySheetRule>();
        sealed class SheetColumn : DataGridTextColumn
        {
            internal string Key;
            internal bool Preview;
        }

        readonly TextBlock prompt = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        readonly WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 9, 0, 7) };
        readonly HashSet<ModifySheetRenameRow> initiallyIncluded;
        Size tableSize = new Size(1040, 590);
        readonly Func<IList<SheetViewParameterOption>> options;
        readonly Func<ModifySheetRenameRow, SheetViewParameterOption, string> readValue;
        readonly StackPanel scopes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 3) };
        readonly Style previewHeader;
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
            initiallyIncluded = new HashSet<ModifySheetRenameRow>(rows.Where(row => row.Included));
            for (int i = 0; i < rows.Count; i++) rows[i].RowNumber = i + 1;
            this.existingNumbers = existingNumbers;
            Title = "bimTD - " + ModifySheetRename.ButtonName;
            Width = MinWidth = 590;
            Height = MinHeight = 172;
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
            add.Height = 28;
            add.Click += (s, e) => ChooseField();
            ruleScroll = new ScrollViewer { Content = ruleBar, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            top.Children.Add(ruleScroll);

            var all = Button("Select all");
            var none = Button("Clear selection");
            all.Click += (s, e) => { foreach (var row in rows) row.Included = true; };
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
            DockPanel.SetDock(add, Dock.Left);
            bottom.Children.Add(add);
            bottom.Children.Add(error);

            var include = CheckColumn("Include", "Included", 70);
            var viewports = CheckColumn("Show viewports", "ShowViewports", 115, "HasViewports");
            SheetGridHistory.AddNumberColumn(grid);
            grid.Columns.Add(include);
            grid.Columns.Add(viewports);
            RevitTableLayout.Apply(grid, displayText: (col, item) =>
            {
                var field = col as SheetColumn;
                SheetParameterDraft value;
                if (field == null || !((ModifySheetRenameRow)item).Fields.TryGetValue(field.Key, out value)) return null;
                return field.Preview ? value.Result : value.Current;
            });
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            SheetSelectionUi.EnableCheckbox(grid, "Included", item => true, item => ((ModifySheetRenameRow)item).Included,
                (item, value) => ((ModifySheetRenameRow)item).Included = value);
            SheetSelectionUi.EnableCheckbox(grid, "ShowViewports", item => ((ModifySheetRenameRow)item).HasViewports,
                item => ((ModifySheetRenameRow)item).ShowViewports, (item, value) => ((ModifySheetRenameRow)item).ShowViewports = value);
            previewHeader = new Style(typeof(DataGridColumnHeader), grid.ColumnHeaderStyle);
            previewHeader.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(198, 90, 17))));
            viewports.CellStyle = LockedCells("HasViewports");
            grid.BeginningEdit += (s, e) =>
            {
                var column = e.Column as SheetColumn;
                if (column == null) return;
                var mouse = e.EditingEventArgs as System.Windows.Input.MouseButtonEventArgs;
                var row = (ModifySheetRenameRow)e.Row.Item;
                SheetParameterDraft draft;
                e.Cancel = (mouse != null && mouse.ClickCount < 2) || (column.Preview && !row.Included)
                    || (row.Fields.TryGetValue(column.Key, out draft) && !draft.Editable);
            };
            ConfigureViewportDetails();
            var body = new Grid();
            body.Children.Add(grid);
            body.Children.Add(prompt);
            layout.Children.Add(body);
            add.IsEnabled = rows.Count > 0;
            prompt.Text = ModifySheetRename.SheetCount(rows.Count) + " in this project. " +
                (rows.Count == 0 ? "There are no sheets to modify." : "Please choose a parameter to modify.");
            SetTableVisible(false);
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

        void SetTableVisible(bool visible)
        {
            prompt.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            grid.Visibility = actions.Visibility = ruleBar.Visibility = rename.Visibility =
                visible ? Visibility.Visible : Visibility.Collapsed;
            grid.ItemsSource = visible ? rows : null;
            MinHeight = visible ? 360 : 172;
            if (!IsLoaded || WindowState != WindowState.Normal) return;
            if (!visible) tableSize = new Size(ActualWidth, ActualHeight);
            var target = visible ? tableSize : new Size(590, 172);
            double left = Left + (ActualWidth - target.Width) / 2;
            double top = Top + (ActualHeight - target.Height) / 2;
            if (visible && WindowStartupLocation != WindowStartupLocation.Manual)
            {
                var bounds = WindowWorkArea();
                left = Math.Max(bounds.Left, Math.Min(left, bounds.Right - target.Width));
                top = Math.Max(bounds.Top, Math.Min(top, bounds.Bottom - target.Height));
            }
            Width = target.Width;
            Height = target.Height;
            Left = left;
            Top = top;
        }

        void RemoveField(string key, int line)
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            if (!rules.Remove(key)) return;
            foreach (var col in grid.Columns.OfType<SheetColumn>().Where(c => c.Key == key).ToList())
                grid.Columns.Remove(col);
            int lines = key == NumberKey ? 2 : 1;
            foreach (var control in ruleBar.Children.Cast<UIElement>().ToList())
            {
                int index = Grid.GetRow(control);
                if (index >= line + lines) Grid.SetRow(control, index - lines);
                else if (index >= line) ruleBar.Children.Remove(control);
            }
            for (int i = 0; i < lines; i++) ruleBar.RowDefinitions.RemoveAt(line);
            if (key == NumberKey) firstNumber = "001";
            foreach (var row in rows)
            {
                if (key == NameKey) row.DiscardName();
                else if (key == NumberKey) row.DiscardNumber();
                else row.Fields.Remove(key);
                if (rules.Count == 0)
                {
                    row.Included = initiallyIncluded.Contains(row);
                    row.ShowViewports = false;
                }
            }
            if (rules.Count == 0) SetTableVisible(false);
            Refresh();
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
            var optionToAdd = SheetViewParameterGrid.Choose(this, Title, choices, primaryAdd: true);
            if (optionToAdd == null) return;
            AddField(optionToAdd);
            var last = grid.Columns.Last();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (!grid.Columns.Contains(last)) return;
                ruleScroll.ScrollToEnd();
                grid.ScrollIntoView(null, last);
            }));
        }

        internal void AddField(SheetViewParameterOption option)
        {
            var key = option.Key;
            if (rows.Count == 0 || rules.ContainsKey(key)) return;
            bool number = key == NumberKey;
            bool builtIn = number || key == NameKey;
            string path = "Fields[" + key + "].";
            string source = builtIn ? (number ? "CurrentNumber" : "CurrentName") : path + "Current";
            string preview = builtIn ? (number ? "NewNumber" : "NewName") : path + "Result";
            var current = Column(option, source, false);
            var result = Column(option, preview, true);
            result.HeaderStyle = previewHeader;
            if (builtIn)
            {
                var hint = new Style(typeof(DataGridCell), grid.CellStyle);
                hint.Setters.Add(new Setter(ToolTipProperty, new Binding(number ? "Number" : "OriginalName")
                    { StringFormat = number ? "Original number: {0}" : "Original name: {0}" }));
                current.CellStyle = hint;
                result.CellStyle = ResultCells(number);
            }
            else
            {
                var drafts = rows.Select(row => new SheetParameterDraft(row, option, readValue(row, option))).ToArray();
                for (int i = 0; i < rows.Count; i++) rows[i].Fields.Add(key, drafts[i]);
                current.CellStyle = LockedCells(path + "Editable", true);
                result.CellStyle = LockedCells(path + "ResultEditable", true);
            }
            rules.Add(key, new ModifySheetRule());
            grid.Columns.Add(current);
            grid.Columns.Add(result);
            if (rules.Count == 1) SetTableVisible(true);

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
                ruleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
            int line = ruleBar.RowDefinitions.Count;
            ruleBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = option.Name, ToolTip = option.Name, MaxWidth = 190,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0) };
            Grid.SetRow(label, line);
            ruleBar.Children.Add(label);
            var remove = RevitButtonLayout.IconAction(RevitButtonLayout.DeleteGlyph, "", "Remove " + option.Name,
                "Remove " + option.Name + " and discard its pending changes.");
            remove.Height = 27;
            remove.Width = 30;
            remove.Margin = new Thickness(8, 2, 0, 1);
            remove.Padding = new Thickness(0);
            Grid.SetRow(remove, line);
            Grid.SetColumn(remove, labels.Length + 1);
            remove.Click += (sender, args) => RemoveField(key, Grid.GetRow(remove));
            ruleBar.Children.Add(remove);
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
            if (number)
            {
                ruleBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(scopes, line + 1);
                Grid.SetColumnSpan(scopes, ruleBar.ColumnDefinitions.Count);
                ruleBar.Children.Add(scopes);
            }
            foreach (var box in boxes) box.TextChanged += (s, e) =>
            {
                var rule = new ModifySheetRule(boxes[0].Text, boxes[1].Text, boxes[2].Text, boxes[3].Text);
                rules[key] = rule;
                if (key == NameKey || key == NumberKey)
                {
                    var names = GetRule(NameKey);
                    var numbers = GetRule(NumberKey);
                    foreach (var row in rows) row.UpdateRules(names, numbers);
                }
                else foreach (var row in rows) row.Fields[key].SetRule(rule);
                QueueRefresh();
            };
            Refresh();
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
            count.Text = selected + " of " + ModifySheetRename.SheetCount(rows.Count) + " selected  ·  " + changed + " changed";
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

        static SheetColumn Column(SheetViewParameterOption option, string property, bool preview)
        {
            return new SheetColumn {
                Key = option.Key, Preview = preview, Header = (preview ? "New " : "Current ") + option.Name,
                Width = option.Key == NameKey ? 210 : 155, SortMemberPath = property,
                Binding = new Binding(property) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
            };
        }
    }
}

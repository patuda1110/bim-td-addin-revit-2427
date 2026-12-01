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
        readonly TextBox find = new TextBox(), replace = new TextBox(), prefix = new TextBox(), suffix = new TextBox();
        readonly TextBlock count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        readonly Button rename = Button("Rename");
        readonly DataGrid grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false,
            CanUserDeleteRows = false, CanUserSortColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(218, 222, 227)),
            VerticalGridLinesBrush = new SolidColorBrush(Color.FromRgb(218, 222, 227)),
            RowHeight = 30, ColumnHeaderHeight = 32, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        bool refreshQueued;
        internal bool Back { get; private set; }
        internal IList<ModifySheetRenameRow> Changes { get; private set; }

        internal ModifySheetRenameWindow(IList<ModifySheetRenameRow> sheets)
        {
            rows = sheets;
            Title = "bimTD - " + ModifySheetRename.ButtonName;
            Width = 880;
            Height = 530;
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
            var back = Button("Back");
            back.Click += (s, e) => { Back = true; DialogResult = false; };
            heading.Children.Add(back);
            heading.Children.Add(new TextBlock { Text = "Rename Sheets", FontSize = 20, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
            top.Children.Add(heading);

            var fields = new UniformGrid { Rows = 1, Columns = 4 };
            foreach (var pair in new[] { new { Name = "Find", Box = find }, new { Name = "Replace with", Box = replace },
                new { Name = "Prefix", Box = prefix }, new { Name = "Suffix", Box = suffix } })
            {
                var field = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                field.Children.Add(new TextBlock { Text = pair.Name, Margin = new Thickness(0, 0, 0, 3) });
                AutomationProperties.SetName(pair.Box, pair.Name);
                pair.Box.Height = 28;
                pair.Box.VerticalContentAlignment = VerticalAlignment.Center;
                pair.Box.Padding = new Thickness(5, 0, 5, 0);
                pair.Box.TextChanged += (s, e) => UpdateRules();
                field.Children.Add(pair.Box);
                fields.Children.Add(field);
            }
            find.ToolTip = "Find literal text in the original sheet name, ignoring case.";
            top.Children.Add(fields);

            var actions = new WrapPanel { Margin = new Thickness(0, 9, 0, 7) };
            var all = Button("Select all");
            var none = Button("Clear selection");
            var reset = Button("Use rule");
            all.Click += (s, e) => { foreach (var row in rows) row.Included = true; };
            none.Click += (s, e) => { foreach (var row in rows) row.Included = false; };
            reset.ToolTip = "Replace manual edits on selected sheets with the current find, replace, prefix and suffix result.";
            reset.Click += (s, e) => { foreach (var row in rows.Where(r => r.Included)) row.UseRule(); };
            foreach (var button in new[] { all, none, reset }) actions.Children.Add(button);
            actions.Children.Add(count);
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
            bottom.Children.Add(error);

            var include = new FrameworkElementFactory(typeof(CheckBox));
            include.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            include.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            include.SetBinding(AutomationProperties.NameProperty, new Binding("Number") { StringFormat = "Include sheet {0}" });
            include.SetBinding(ToggleButton.IsCheckedProperty, new Binding("Included") { Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            grid.Columns.Add(new DataGridTemplateColumn { Header = "Include", Width = 70, MinWidth = 70, IsReadOnly = true,
                CellTemplate = new DataTemplate { VisualTree = include } });
            grid.Columns.Add(Column("Sheet number", "Number", 136, true));
            grid.Columns.Add(Column("Current name", "OriginalName", 265, true));
            var name = Column("New name", "NewName", 280, false);
            grid.Columns.Add(name);
            RevitTableLayout.Apply(grid);
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            RevitTableLayout.EditOnDoubleClick(grid, name);
            var style = new Style(typeof(DataGridCell), grid.CellStyle);
            var locked = new DataTrigger { Binding = new Binding("Included"), Value = false };
            locked.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(239, 240, 242))));
            locked.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.DimGray));
            style.Triggers.Add(locked);
            name.CellStyle = style;
            grid.BeginningEdit += (s, e) => { if (!((ModifySheetRenameRow)e.Row.Item).Included) e.Cancel = true; };
            grid.ItemsSource = rows;
            var body = new Grid();
            body.Children.Add(grid);
            layout.Children.Add(body);
            if (rows.Count == 0)
            {
                body.Children.Add(new TextBlock { Text = "This project contains no sheets to rename.",
                    Foreground = Brushes.DimGray, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
                fields.IsEnabled = actions.IsEnabled = false;
            }
            foreach (var row in rows) row.PropertyChanged += (s, e) => QueueRefresh();
            Refresh();
        }

        void UpdateRules()
        {
            foreach (var row in rows)
                row.UpdateRule(find.Text, replace.Text, prefix.Text, suffix.Text);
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

        void Refresh()
        {
            int changed = rows.Count(r => r.Changed);
            count.Text = rows.Count(r => r.Included) + " selected  ·  " + changed + " changed";
            rename.IsEnabled = changed > 0;
            error.Visibility = Visibility.Collapsed;
            RevitTableLayout.RefreshWidths(grid);
        }

        void Confirm()
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            var changes = rows.Where(r => r.Changed).ToArray();
            if (changes.Length == 0) return;
            var message = ModifySheetRename.Validate(changes);
            if (message != null)
            {
                error.Text = message;
                error.Visibility = Visibility.Visible;
                return;
            }
            if (MessageBox.Show(this, "Rename " + ModifySheetRename.SheetCount(changes.Length) + " as shown in the preview?",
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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace BimTd.Revit
{
    internal sealed class PatternDefinitionsWindow : RevitToolWindow
    {
        readonly Func<string, IList<PatternDefinition>> load;
        readonly Func<IList<PatternRename>, PatternActionResult> rename;
        readonly Func<IList<PatternDefinition>, PatternActionResult> delete;
        readonly Func<PatternActionResult> undo;
        readonly Func<bool> canUndo;
        readonly Func<PatternDefinition, IList<MaterialIdentityField>> loadIdentity;
        readonly Func<PatternDefinition, IList<MaterialIdentityField>, PatternActionResult> applyIdentity;
        readonly bool canEdit;
        readonly ComboBox classes = new ComboBox { Width = 245, Margin = new Thickness(8, 0, 24, 0) };
        readonly TextBox keyword = new TextBox { MinWidth = 180, Padding = new Thickness(5, 3, 5, 3) };
        readonly DataGrid table = DefinitionTable();
        readonly TextBlock count = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold };
        readonly TextBlock selectedCount = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        readonly Button selectAll=Button("Select All"),clearAll=Button("Clear Selection");
        readonly Button renameButton = Button("Rename");
        readonly Button deleteButton = IconButton("Delete", "Delete selected definitions.",
            "M5,8 H23 M10,8 V4 H18 V8 M7,8 L8,25 H20 L21,8 M12,12 V21 M16,12 V21");
        readonly Button undoButton = IconButton("Undo", "Undo the last rename or delete (Ctrl+Z).",
            "M11,6 L4,13 L11,20 M4,13 H17 A6,6 0 0 1 23,19 V23");
        readonly Button identityButton = IconButton("Identity Data", "Select one material to edit its Identity Data.",
            "M4,5 H24 V23 H4 Z M8,10 H20 M8,14 H20 M8,18 H16");
        IList<PatternDefinition> definitions = new List<PatternDefinition>();

        internal PatternDefinitionsWindow(Func<string, IList<PatternDefinition>> load,
            Func<IList<PatternRename>, PatternActionResult> rename,
            Func<IList<PatternDefinition>, PatternActionResult> delete, bool canEdit,
            Func<PatternActionResult> undo = null, Func<bool> canUndo = null,
            Func<PatternDefinition, IList<MaterialIdentityField>> loadIdentity = null,
            Func<PatternDefinition, IList<MaterialIdentityField>, PatternActionResult> applyIdentity = null)
        {
            this.load = load; this.rename = rename; this.delete = delete; this.canEdit = canEdit;
            this.undo = undo; this.canUndo = canUndo;
            this.loadIdentity = loadIdentity; this.applyIdentity = applyIdentity;
            Title = "bimTD - Pattern"; Width = 1050; Height = 650; MinWidth = 780; MinHeight = 430;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
            var layout = new Grid { Margin = new Thickness(20) };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = layout;
            var heading = new StackPanel();
            heading.Children.Add(new TextBlock { Text = "Pattern", FontSize = 23, FontWeight = FontWeights.SemiBold });
            heading.Children.Add(new TextBlock { Text = "Browse Line Styles, Line Patterns, Fill Patterns and Materials.", Foreground = Brushes.DimGray, Margin = new Thickness(0, 5, 0, 14), TextWrapping = TextWrapping.Wrap });
            var tools = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tools.Children.Add(new TextBlock { Text = "Group", VerticalAlignment = VerticalAlignment.Center });
            classes.Items.Add(new ClassChoice("style", "Line Styles")); classes.Items.Add(new ClassChoice("line", "Line Patterns")); classes.Items.Add(new ClassChoice("fill", "Fill Patterns"));
            if (loadIdentity != null) classes.Items.Add(new ClassChoice(PatternDefinitionPolicy.MaterialKey, "Materials"));
            Grid.SetColumn(classes, 1); tools.Children.Add(classes);
            var searchLabel = new TextBlock { Text = "Keyword", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            Grid.SetColumn(searchLabel, 2); tools.Children.Add(searchLabel);
            Grid.SetColumn(keyword, 3); tools.Children.Add(keyword);
            count.Margin = new Thickness(20, 0, 0, 0); count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, 4); tools.Children.Add(count); heading.Children.Add(tools);
            layout.Children.Add(heading);
            var frame = new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(215, 219, 224)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = table };
            Grid.SetRow(frame, 1); layout.Children.Add(frame);
            var footer = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            var actions = new DockPanel();
            var close = IconButton("Close", "Close Pattern (Esc).", "M7,7 L21,21 M21,7 L7,21");
            close.IsCancel = true;
            close.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(close, Dock.Right);
            actions.Children.Add(close);
            var editButtons = new StackPanel { Orientation = Orientation.Horizontal };
            renameButton.Margin = new Thickness(0, 0, 8, 0); editButtons.Children.Add(renameButton);
            editButtons.Children.Add(deleteButton);
            editButtons.Children.Add(identityButton);
            undoButton.Margin = new Thickness(8, 0, 0, 0);
            editButtons.Children.Add(undoButton);
            DockPanel.SetDock(editButtons, Dock.Right); actions.Children.Add(editButtons);
            selectAll.Margin=clearAll.Margin=new Thickness(0,0,8,0);
            selectAll.Click+=(s,e)=>table.SelectAll();
            clearAll.Click+=(s,e)=>RevitTableLayout.ClearSelection(table);
            actions.Children.Add(selectAll);
            actions.Children.Add(clearAll);
            actions.Children.Add(selectedCount);
            footer.Children.Add(actions); footer.Children.Add(status);
            Grid.SetRow(footer, 2); layout.Children.Add(footer);
            classes.SelectionChanged += (s, e) => { keyword.Text = ""; Reload(); };
            keyword.TextChanged += (s, e) => ApplySearch();
            table.SelectionChanged += (s, e) => UpdateActions();
            RevitTableLayout.EnableClickAwaySelection(this, table, null,selectAll,clearAll);
            renameButton.Click += (s, e) => OpenRename();
            deleteButton.Click += (s, e) => OpenDelete();
            undoButton.Click += (s, e) => ApplyUndo();
            identityButton.Click += (s, e) => OpenIdentity();
            PreviewKeyDown += (s, e) => {
                if (HandleUndoShortcut(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement is TextBoxBase)) e.Handled = true;
            };
            classes.SelectedIndex = 0;
        }

        static Button Button(string name)
        { return RevitButtonLayout.Center(new Button { Content = name, MinWidth = 88, Padding = new Thickness(13, 7, 13, 7) }); }

        static Button IconButton(string name, string description, string path)
        {
            var accent = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var stroke = new Pen(accent, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 28, 28))));
            drawing.Children.Add(new GeometryDrawing(null, stroke, Geometry.Parse(path)));
            var source = new DrawingImage(drawing);
            source.Freeze();
            var icon = new Image { Source = source, Width = 23, Height = 23 };
            var style = new Style(typeof(Image));
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(OpacityProperty, 0.35));
            style.Triggers.Add(disabled);
            icon.Style = style;

            var button = RevitButtonLayout.Center(new Button { Width = 40, Height = 34, Content = icon, ToolTip = description });
            ToolTipService.SetShowOnDisabled(button, true);
            AutomationProperties.SetName(button, name);
            return button;
        }

        static DataGrid DefinitionTable()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
                SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow, HeadersVisibility = DataGridHeadersVisibility.Column,
                BorderThickness = new Thickness(0), Background = Brushes.White, EnableRowVirtualization = true };
            grid.Columns.Add(new DataGridTextColumn { Header = "No.", Binding = new Binding("Number"), Width = 48 });
            var nameColumn = new DataGridTextColumn { Header = "Name", Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
            grid.Columns.Add(nameColumn);
            grid.Columns.Add(new DataGridTextColumn { Header = "Group", Binding = new Binding("Group"), Width = 105 });
            var detailsColumn = new DataGridTextColumn { Header = "Details", Binding = new Binding("Details"), Width = 230 };
            grid.Columns.Add(detailsColumn);
            grid.Columns.Add(new DataGridTextColumn { Header="Status", Binding=new Binding("Status"), Width=102 });
            grid.Columns.Add(new DataGridTextColumn { Header = "Element ID", Binding = new Binding("Id"), Width = new DataGridLength(0.25, DataGridLengthUnitType.Star) });
            RevitTableLayout.Apply(grid, allowLastColumnGrowth: true, measureCellContents: false, allowLastColumnShrink: true);
            return grid;
        }

        void Reload()
        {
            try { definitions = load(((ClassChoice)classes.SelectedItem).Key); ApplySearch(); }
            catch (Exception ex) { definitions = new List<PatternDefinition>(); ApplySearch(); SetStatus("Unable to read definitions: " + ex.Message, false); }
        }

        bool MaterialsSelected
        {
            get
            {
                var choice = classes.SelectedItem as ClassChoice;
                return choice != null && choice.Key == PatternDefinitionPolicy.MaterialKey;
            }
        }

        void ApplySearch()
        {
            var query = keyword.Text ?? "";
            bool materials = MaterialsSelected;
            table.Columns[2].Header = materials ? "Class" : "Group";
            table.Columns[3].Header = materials ? "Description" : "Details";
            table.Columns[3].Visibility = !materials || definitions.Any(item => !string.IsNullOrWhiteSpace(item.Details))
                ? Visibility.Visible : Visibility.Collapsed;
            table.ItemsSource = definitions.Where(item => Matches(item.Name, query) ||
                    (materials && (Matches(item.Group, query) || Matches(item.Details, query))))
                .Select((item, index) => new Entry(index + 1, item)).ToList();
            count.Text = "Available: " + table.Items.Count.ToString("N0"); UpdateActions();
        }

        static bool Matches(string text, string query)
        {
            return text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        IList<PatternDefinition> Selected()
        { return table.SelectedItems.Cast<Entry>().Select(entry => entry.Definition).ToList(); }

        void UpdateActions()
        {
            var selected = Selected();
            selectAll.IsEnabled=table.Items.Count>selected.Count;
            clearAll.IsEnabled=selected.Count>0;
            bool protectedItem = selected.Any(item => item.Protected);
            bool materials = MaterialsSelected;
            renameButton.IsEnabled = canEdit && selected.Count > 0 && !protectedItem;
            deleteButton.Visibility = materials ? Visibility.Collapsed : Visibility.Visible;
            deleteButton.IsEnabled = !materials && renameButton.IsEnabled;
            identityButton.Visibility = materials ? Visibility.Visible : Visibility.Collapsed;
            identityButton.IsEnabled = materials && loadIdentity != null && selected.Count == 1;
            selectedCount.Text = "Selected: " + selected.Count;
            undoButton.IsEnabled = canEdit && undo != null && canUndo != null && canUndo();
            renameButton.Content = selected.Count > 1 ? "Rename (" + selected.Count + ")" : "Rename";
            string reason = !canEdit ? "The active document is read-only." : protectedItem ? "System definitions in this selection are protected." : null;
            renameButton.ToolTip = reason ?? "Rename selected definitions.";
            deleteButton.ToolTip = reason ?? "Delete selected definitions.";
            if (selected.Any(item=>item.InUse) && !materials)
                SetStatus("Selected items in use cannot be deleted.",false);
            else if (status.Text=="Selected items in use cannot be deleted.") SetStatus("",true);
        }

        void SetStatus(string message, bool success)
        { status.Text = message; status.Foreground = success ? Brushes.DarkSlateGray : Brushes.Firebrick; }

        internal PatternActionResult ApplyRename(IList<PatternRename> requests)
        {
            if (!canEdit) return new PatternActionResult { Success = false, Message = "The active document is read-only." };
            PatternActionResult result;
            try { result = rename(requests); }
            catch (Exception ex) { result = new PatternActionResult { Success = false, Message = ex.Message }; }
            if (result.Success) Reload(); SetStatus(result.Message, result.Success); return result;
        }

        internal PatternActionResult ApplyDelete(IList<PatternDefinition> selected)
        {
            if (!canEdit) return new PatternActionResult { Success = false, Message = "The active document is read-only." };
            PatternActionResult result;
            var used=selected.FirstOrDefault(item=>item.InUse);
            try { result = used==null ? delete(selected) : new PatternActionResult { Message=used.Name+" is in use. Nothing was deleted." }; }
            catch (Exception ex) { result = new PatternActionResult { Success = false, Message = ex.Message }; }
            if (result.Success) Reload(); SetStatus(result.Success ? "" : result.Message, result.Success); return result;
        }

        internal PatternActionResult ApplyUndo()
        {
            if (!undoButton.IsEnabled) return new PatternActionResult { Message = "No Pattern changes to undo." };
            PatternActionResult result;
            try { result = undo(); }
            catch (Exception ex) { result = new PatternActionResult { Message = ex.Message }; }
            if (result.Success) Reload(); else UpdateActions();
            SetStatus(result.Success ? "" : result.Message, result.Success); return result;
        }

        internal bool HandleUndoShortcut(Key key, ModifierKeys modifiers, bool textEditing)
        {
            if (key != Key.Z || modifiers != ModifierKeys.Control || textEditing) return false;
            ApplyUndo(); return true;
        }

        void OpenIdentity()
        {
            if (!identityButton.IsEnabled) return;
            var material = Selected().Single();
            try
            {
                var fields = loadIdentity(material);
                Func<IList<MaterialIdentityField>, PatternActionResult> write = null;
                if (canEdit && applyIdentity != null)
                    write = values => applyIdentity(material, values);
                var dialog = new MaterialIdentityWindow(material.Name, fields, write) { Owner = this };
                if (dialog.ShowDialog() == true) { Reload(); SetStatus("", true); }
            }
            catch (Exception error) { SetStatus(error.Message, false); }
        }

        void OpenRename()
        {
            var chosen = Selected(); if (!renameButton.IsEnabled || chosen.Count == 0) return;
            var dialog = new RenameDialog(chosen, ApplyRename) { Owner = this };
            dialog.ShowDialog();
        }

        void OpenDelete()
        {
            var chosen = Selected(); if (!deleteButton.IsEnabled || chosen.Count == 0) return;
            var used=chosen.FirstOrDefault(item=>item.InUse);
            if (used!=null) { SetStatus(used.Name+" is in use. Nothing was deleted.",false); return; }
            var dialog = new DeleteDialog(chosen) { Owner = this };
            dialog.ShowDialog();
            if (dialog.Confirmed)
            {
                var result = ApplyDelete(chosen);
                if (result.Success) new DeleteResultDialog(result.Changed, chosen[0].ClassKey) { Owner = this }.ShowDialog();
            }
        }

        sealed class ClassChoice
        {
            public readonly string Key; readonly string label;
            public ClassChoice(string key, string label) { Key = key; this.label = label; }
            public override string ToString() { return label; }
        }

        sealed class Entry
        {
            public int Number { get; private set; }
            public PatternDefinition Definition { get; private set; }
            public string Id { get { return Definition.Id; } }
            public string Name { get { return Definition.Name; } }
            public string Group { get { return Definition.Group; } }
            public string Status { get { return Definition.InUse ? "In use" : "Not in use"; } }
            public string Details { get { return Definition.Protected ? Definition.ProtectedReason : Definition.Details; } }
            public Entry(int number, PatternDefinition definition) { Number = number; Definition = definition; }
        }

        internal sealed class DeleteDialog : Window
        {
            public bool Confirmed { get; private set; }
            internal DeleteDialog(IList<PatternDefinition> selected)
            {
                Title = "bimTD - Pattern"; Width = 650; Height = 440; MinWidth = 550; MinHeight = 350;
                WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
                var layout = new Grid { Margin = new Thickness(18) };
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Content = layout;
                var text = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                text.Children.Add(new TextBlock { Text = "Delete " + selected.Count + " definitions?", FontSize = 18, FontWeight = FontWeights.SemiBold });
                text.Children.Add(new TextBlock { Text = "Deleting definitions may change graphics where they are used. If Revit would delete additional elements, the operation will be cancelled.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }); layout.Children.Add(text);
                var list = DefinitionTable(); list.Columns.RemoveAt(3); list.ItemsSource = selected.Select((item, index) => new Entry(index + 1, item)).ToList();
                RevitTableLayout.EnableClickAwaySelection(this, list);
                Grid.SetRow(list, 1); layout.Children.Add(list);
                var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
                var confirm = Button("Delete"); confirm.Margin = new Thickness(0, 0, 8, 0);
                confirm.Background = new SolidColorBrush(Color.FromRgb(242, 184, 141));
                confirm.BorderBrush = confirm.Background; confirm.Foreground = Brushes.Black; confirm.FontWeight = FontWeights.SemiBold;
                confirm.Click += (s, e) => { Confirmed = true; Close(); };
                var cancel = Button("Cancel"); cancel.IsCancel = true; cancel.IsDefault = true;
                actions.Children.Add(confirm); actions.Children.Add(cancel); Grid.SetRow(actions, 2); layout.Children.Add(actions);
            }
        }

        internal sealed class DeleteResultDialog : Window
        {
            internal DeleteResultDialog(int count, string classKey)
            {
                Title = "bimTD - Pattern"; Width = 360; Height = 180; ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
                var layout = new Grid { Margin = new Thickness(18) };
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); Content = layout;
                var heading = new StackPanel();
                heading.Children.Add(new TextBlock { Text = "Deletion complete", FontSize = 17, FontWeight = FontWeights.SemiBold });
                heading.Children.Add(new TextBlock { Text = "Successfully deleted " + count + " " + (classKey == "style" ? "line style" : classKey == "line" ? "line pattern" : "fill pattern") + (count == 1 ? "." : "s."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                layout.Children.Add(heading);
                var close = Button("OK"); close.IsCancel = true; close.IsDefault = true;
                close.HorizontalAlignment = HorizontalAlignment.Right; close.VerticalAlignment = VerticalAlignment.Bottom; close.Margin = new Thickness(0, 14, 0, 0);
                Grid.SetRow(close, 1); layout.Children.Add(close);
                bool notified = false;
                ContentRendered += (s, e) => { if (notified) return; notified = true; PatternNotificationSound.TryPlay(); };
            }
        }

        internal sealed class RenameDialog : Window
        {
            internal RenameDialog(IList<PatternDefinition> selected, Func<IList<PatternRename>, PatternActionResult> apply)
            {
                Title = "bimTD - Pattern"; Width = 1000; Height = 500; MinWidth = 820; MinHeight = 400;
                WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
                var requests = selected.Select(item => new PatternRename { Id = item.Id, ExpectedName = item.Name, NewName = item.Name, ClassKey = item.ClassKey, Group = item.Group }).ToList();
                var layout = new Grid { Margin = new Thickness(18) };
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Content = layout;
                var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                string record = selected[0].ClassKey == PatternDefinitionPolicy.MaterialKey ? "material" : "definition";
                heading.Children.Add(new TextBlock { Text = "Rename " + selected.Count + " " + record + (selected.Count == 1 ? "" : "s"),
                    FontSize = 18, FontWeight = FontWeights.SemiBold });
                heading.Children.Add(new TextBlock { Text = "Preview applies to every selected row, starting from Current Name. You can also edit New Name individually.", Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) });
                var bulk = new BulkRenameControls(Button("Preview"), 110);
                heading.Children.Add(bulk); layout.Children.Add(heading);
                var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, ItemsSource = requests, HeadersVisibility = DataGridHeadersVisibility.Column };
                var oldName = new DataGridTextColumn { Header = "Current Name", Binding = new Binding("ExpectedName"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
                var newName = bulk.NewNameColumn("NewName", new DataGridLength(1, DataGridLengthUnitType.Star));
                grid.Columns.Add(oldName); grid.Columns.Add(newName);
                grid.Columns.Add(new DataGridTextColumn { Header = "Group", Binding = new Binding("Group"), IsReadOnly = true, Width = 95 });
                grid.Columns.Add(new DataGridTextColumn { Header = "Element ID", Binding = new Binding("Id"), IsReadOnly = true, Width = new DataGridLength(0.25, DataGridLengthUnitType.Star) });
                RevitTableLayout.Apply(grid, allowLastColumnGrowth: true, measureCellContents: false, allowLastColumnShrink: true);
                RevitTableLayout.EnableClickAwaySelection(this, grid);
                Grid.SetRow(grid, 1); layout.Children.Add(grid);
                var error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) }; Grid.SetRow(error, 2); layout.Children.Add(error);
                bulk.Connect(grid, newName, () =>
                {
                    foreach (var request in requests) request.NewName = bulk.PreviewName(request.ExpectedName);
                    error.Foreground = Brushes.DimGray;
                    error.Text = "Review New Name, then click Apply.";
                });
                var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
                var confirm = Button("Apply");
                confirm.Margin = new Thickness(0, 0, 8, 0);
                confirm.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17));
                confirm.Foreground = Brushes.White;
                confirm.Click += (s, e) => {
                    if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) { error.Text = "Finish editing the new name first."; return; }
                    var result = apply(requests); if (result.Success) Close(); else { error.Foreground = Brushes.Firebrick; error.Text = result.Message; }
                };
                var cancel = Button("Cancel"); cancel.IsCancel = true;
                actions.Children.Add(confirm); actions.Children.Add(cancel); Grid.SetRow(actions, 3); layout.Children.Add(actions);
            }
        }
    }
}

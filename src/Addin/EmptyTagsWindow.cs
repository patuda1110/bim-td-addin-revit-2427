using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal sealed class EmptyTagsWindow : RevitToolWindow
    {
        readonly DataGrid table = CreateTable();
        readonly ComboBox scope = AnnotationScanControls.ScopePicker();
        readonly Button scanButton = AnnotationScanControls.ScanButton();
        readonly TextBlock summary = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold };
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        readonly TextBlock emptyText = new TextBlock { Text = "Select Scan to find empty tags and keynotes.",
            Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel empty = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        readonly Button openView = ActionButton("Go to View");
        readonly Button openSheet = ActionButton("Go To Sheet");
        string scanWarning;
        bool busy;

        internal ElementId ActiveViewId { get; private set; }
        internal EmptyTagFinding SelectedFinding { get { return table.SelectedItem as EmptyTagFinding; } }

        internal EmptyTagsWindow(Action<AnnotationScanScope> scan, Action<EmptyTagFinding, EmptyTagSheet> navigate,
            Action<EmptyTagFinding> trackSelection)
        {
            Title = "BIM TD - Empty Tags";
            Width = 900;
            Height = 510;
            MinWidth = 700;
            MinHeight = 390;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var layout = new Grid { Margin = new Thickness(20) };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = layout;

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var toolbar = new DockPanel();
            summary.Text = "Empty Tags";
            summary.VerticalAlignment = VerticalAlignment.Center;
            var scanControls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
            scanControls.Children.Add(scope);
            scanControls.Children.Add(scanButton);
            DockPanel.SetDock(scanControls, Dock.Right);
            toolbar.Children.Add(scanControls);
            toolbar.Children.Add(summary);
            header.Children.Add(toolbar);
            header.Children.Add(status);
            layout.Children.Add(header);

            var results = new Grid();
            results.Children.Add(table);
            empty.Children.Add(new TextBlock { Text = "\u24D8", Foreground = Brushes.SteelBlue, FontSize = 19,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            empty.Children.Add(emptyText);
            results.Children.Add(empty);
            var frame = new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(215, 219, 224)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = results };
            Grid.SetRow(frame, 1);
            layout.Children.Add(frame);

            var actions = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 14, 0, 0) };
            var close = ActionButton("Close");
            close.Click += (sender, args) => Close();
            DockPanel.SetDock(close, Dock.Right);
            actions.Children.Add(close);

            var navigation = new StackPanel { Orientation = Orientation.Horizontal };
            openView.Margin = new Thickness(0, 0, 8, 0);
            openView.ToolTip = "Go to the source view and select the tag.";
            navigation.Children.Add(openView);
            navigation.Children.Add(openSheet);
            actions.Children.Add(navigation);
            Grid.SetRow(actions, 2);
            layout.Children.Add(actions);

            PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.Escape || scope.IsDropDownOpen) return;
                args.Handled = true;
                Close();
            };
            table.SelectionChanged += (sender, args) => UpdateActions();
            RevitTableLayout.EnableClickAwaySelection(this, table, () => trackSelection(SelectedFinding));
            scanButton.Click += (sender, args) => scan((AnnotationScanScope)scope.SelectedIndex);
            openView.Click += (sender, args) =>
            {
                var finding = SelectedFinding;
                if (finding != null) navigate(finding, null);
            };
            openSheet.Click += (sender, args) => ChooseSheet(navigate);
            SetError(null);
            UpdateActions();
        }

        internal void ShowResults(EmptyTagScan result)
        {
            int count = result.Findings.Count;
            for (int i = 0; i < count; i++) result.Findings[i].Number = i + 1;
            summary.Text = "Empty tags and keynotes found: " + count.ToString("N0");
            scanWarning = result.UnreadableTagCount > 0
                ? string.Format("Revit could not read {0:N0} {1}.", result.UnreadableTagCount,
                    result.UnreadableTagCount == 1 ? "tag" : "tags") : "";
            SetError(null);
            emptyText.Text = "No empty tags or keynotes were found.";
            empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            table.ItemsSource = result.Findings;
            RevitTableLayout.ClearSelection(table);
            UpdateActions();
        }

        internal void SetBusy(bool value)
        {
            busy = value;
            scope.IsEnabled = scanButton.IsEnabled = !value;
            UpdateActions();
        }

        internal void SetActiveView(ElementId viewId)
        {
            if (ActiveViewId == viewId) return;
            ActiveViewId = viewId;
            UpdateActions();
        }

        internal void SetError(string message)
        {
            status.Text = message ?? scanWarning ?? "";
            status.Foreground = message == null ? Brushes.DimGray : Brushes.Firebrick;
            status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void UpdateActions()
        {
            var finding = SelectedFinding;
            var canOpenSheet = finding != null && finding.Sheets.Any(sheet => sheet.Id != ActiveViewId);
            openView.IsEnabled = !busy && finding != null && finding.CanOpenSource && finding.ViewId != ActiveViewId;
            openSheet.IsEnabled = !busy && canOpenSheet;
            openSheet.ToolTip = finding == null || !finding.HasSheets ? "No sheet is available."
                : !canOpenSheet ? "The destination sheet is already active."
                : finding.Sheets.Count == 1 ? "Go to " + finding.Sheets[0].Label + "." : "Choose a destination sheet.";
        }

        void ChooseSheet(Action<EmptyTagFinding, EmptyTagSheet> navigate)
        {
            var finding = SelectedFinding;
            if (finding == null || !finding.HasSheets) return;
            if (finding.Sheets.Count == 1)
            {
                var sheet = finding.Sheets[0];
                if (sheet.Id != ActiveViewId) navigate(finding, sheet);
                return;
            }

            var choices = new ContextMenu { PlacementTarget = openSheet, Placement = PlacementMode.Top };
            foreach (var sheet in finding.Sheets)
            {
                var choice = new MenuItem { Header = sheet.Label, IsEnabled = sheet.Id != ActiveViewId };
                choice.Click += (sender, args) => navigate(finding, sheet);
                choices.Items.Add(choice);
            }
            choices.IsOpen = true;
        }

        static Button ActionButton(string label)
        {
            return RevitButtonLayout.Center(new Button { Content = label, MinWidth = 88, Padding = new Thickness(13, 7, 13, 7) });
        }

        static DataGrid CreateTable()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column, BorderThickness = new Thickness(0), Background = Brushes.White,
                EnableRowVirtualization = true };
            grid.Columns.Add(TextColumn("No.", "Number", 48));
            grid.Columns.Add(TextColumn("Category", "Category", 145));
            grid.Columns.Add(TextColumn("Issue", "Reason", 110));
            grid.Columns.Add(TextColumn("Source View", "SourceView", 150));
            var sheetColumn = TextColumn("Sheets", "SheetLocations", 103);
            grid.Columns.Add(sheetColumn);
            grid.Columns.Add(TextColumn("Element ID", "ElementId", 105));
            RevitTableLayout.Apply(grid);

            var cellStyle = new Style(typeof(DataGridCell), grid.CellStyle);
            var unplaced = new MultiDataTrigger();
            unplaced.Conditions.Add(new Condition(new Binding("HasSheets"), false));
            unplaced.Conditions.Add(new Condition(new Binding("IsSelected") { RelativeSource = RelativeSource.Self }, false));
            unplaced.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Gainsboro));
            unplaced.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.DimGray));
            cellStyle.Triggers.Add(unplaced);
            sheetColumn.CellStyle = cellStyle;
            return grid;
        }

        static DataGridTextColumn TextColumn(string title, string binding, double width)
        {
            return new DataGridTextColumn { Header = title, Binding = new Binding(binding), Width = new DataGridLength(width) };
        }
    }
}

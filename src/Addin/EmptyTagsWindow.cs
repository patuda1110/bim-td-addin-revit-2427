using System;
using System.Linq;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
        readonly DataGrid table;
        readonly ComboBox scope = AnnotationScanControls.ScopePicker(true);
        readonly Button choose = ActionButton("Choose Sheets...");
        readonly Button saveSet = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Set", "Add set", "Save a sheet set.");
        readonly Button loadSet = ActionButton("Load Set");
        int sheetCount;
        readonly Button scanButton = AnnotationScanControls.ScanButton();
        readonly TextBlock summary = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold };
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        readonly TextBlock emptyText = new TextBlock { Text = "Click Scan to check tags in views placed on sheets.",
            Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel empty = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        readonly Button openView = ActionButton("Go to View");
        readonly Button openSheet = ActionButton("Go to Sheet");
        readonly Button delete = RevitButtonLayout.IconAction(RevitButtonLayout.DeleteGlyph, null, "Delete", "Delete selected tags.");
        readonly Button reload = RevitButtonLayout.IconAction(Geometry.Parse("M12,6 A5.2,5.2 0 1 0 11.6,10 M12,2 V6 H8"),
            null, "Reload", "Recheck only listed tags. To find new issues, use Scan.");
        readonly ObservableCollection<EmptyTagFinding> results = new ObservableCollection<EmptyTagFinding>();
        readonly Dictionary<long,EmptyTagFinding> listed = new Dictionary<long,EmptyTagFinding>();
        readonly Dictionary<long,EmptyTagFinding> deletedTags = new Dictionary<long,EmptyTagFinding>();
        string scanWarning;
        bool busy;

        internal ElementId ActiveViewId { get; private set; }
        internal EmptyTagFinding SelectedFinding { get { return table.SelectedItems.Count==1 ? table.SelectedItem as EmptyTagFinding : null; } }

        internal EmptyTagsWindow(Action<AnnotationScanScope> scan, Action<EmptyTagFinding, EmptyTagSheet> navigate,
            Action<EmptyTagFinding> trackSelection, Action<TagSetAction> chooseSheets, Action<string> copyId = null, Action<EmptyTagFinding[]> deleteTags = null,
            Action reloadTags = null, Func<bool> confirmProject = null)
        {
            table = CreateTable(copyId ?? CopyId);
            Title = "bimTD - Tags Check";
            Width = 995;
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
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            tools.Children.Add(delete);
            tools.Children.Add(reload);
            tools.Children.Add(summary);
            reload.Click += delegate { if (!busy && reloadTags != null) reloadTags(); };
            summary.Text = "Tags Check";
            summary.VerticalAlignment = VerticalAlignment.Center;
            var scanControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0) };
            scanControls.Children.Add(scope);
            choose.Margin=new Thickness(8,0,0,0);
            choose.Visibility=Visibility.Collapsed;
            choose.Click+=(sender,args)=>chooseSheets(TagSetAction.Choose);
            scanControls.Children.Add(choose);
            saveSet.ToolTip="Choose sheets and save a set on this computer or in the Revit project.";
            loadSet.ToolTip="Load a saved sheet set from this computer or the Revit project.";
            saveSet.Click+=(sender,args)=>chooseSheets(TagSetAction.Save);
            loadSet.Click+=(sender,args)=>chooseSheets(TagSetAction.Load);
            foreach (var button in new[]{saveSet,loadSet})
            {
                button.Margin=new Thickness(8,0,0,0);
                button.MinWidth=0;
                if (button==loadSet) button.Padding=new Thickness(9,6,9,6);
                scanControls.Children.Add(button);
            }
            scanControls.Children.Add(scanButton);
            DockPanel.SetDock(scanControls, Dock.Right);
            toolbar.Children.Add(scanControls);
            toolbar.Children.Add(tools);
            var projectNote = new TextBlock
            {
                Text = "Entire Project may take a while. Use Current Sheet for a faster scan.",
                Foreground = new SolidColorBrush(Color.FromRgb(198, 90, 17)), FontSize = 12,
                TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 5, 0, 0), VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(toolbar);
            header.Children.Add(projectNote);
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
            openView.ToolTip = "Locate the tag in its source view without changing the crop.";
            navigation.Children.Add(openView);
            navigation.Children.Add(openSheet);
            delete.ToolTip="Delete the selected tags only. Use Ctrl or Shift to select multiple rows.";
            delete.Click+=(sender,args)=> {
                var rows=table.SelectedItems.Cast<EmptyTagFinding>().ToArray();
                if (!busy && rows.Length>0 && deleteTags!=null) deleteTags(rows);
            };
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
            RevitTableLayout.EnableClickAwaySelection(this, table, () => trackSelection(SelectedFinding), openView, openSheet, delete, reload);
            scope.SelectionChanged+=(sender,args)=>
            {
                var selectedScope=(AnnotationScanScope)scope.SelectedIndex;
                projectNote.Visibility=selectedScope==AnnotationScanScope.EntireProject ? Visibility.Visible : Visibility.Collapsed;
                bool useSet=selectedScope==AnnotationScanScope.SheetSet;
                choose.Visibility=useSet ? Visibility.Visible : Visibility.Collapsed;
                ResetResults();
                if (useSet && sheetCount==0) chooseSheets(TagSetAction.Choose);
            };
            scanButton.Click += delegate
            {
                var target = (AnnotationScanScope)scope.SelectedIndex;
                if (AnnotationScanControls.ConfirmScope(this, target, confirmProject)) scan(target);
            };
            openView.Click += (sender, args) =>
            {
                var finding = SelectedFinding;
                if (finding != null) navigate(finding, null);
            };
            openSheet.Click += (sender, args) => ChooseSheet(navigate);
            SetError(null);
            UpdateActions();
        }

        void ResetResults()
        {
            table.ItemsSource=null;
            results.Clear();
            listed.Clear();
            deletedTags.Clear();
            scanWarning=null;
            SetError(null);
            empty.Visibility=Visibility.Visible;
            bool needsSheets=(AnnotationScanScope)scope.SelectedIndex==AnnotationScanScope.SheetSet && sheetCount==0;
            emptyText.Text=needsSheets ? "Choose sheets or load a saved set." : "Click Scan to check tags in views placed on sheets.";
            summary.Text="Tags Check";
            SetBusy(busy);
        }

        internal void SetSheetCount(int count, string savedAs=null, bool sameSelection=false)
        {
            sheetCount=count;
            choose.Content="Sheets ("+count+")...";
            choose.ToolTip="Review or change the sheets to scan.";
            if ((AnnotationScanScope)scope.SelectedIndex!=AnnotationScanScope.SheetSet)
                scope.SelectedIndex=(int)AnnotationScanScope.SheetSet;
            else if (!sameSelection) ResetResults();
            if (!String.IsNullOrEmpty(savedAs))
            {
                status.Text="Saved " + savedAs + " (" + count + (count==1 ? " sheet)." : " sheets).");
                status.Foreground=Brushes.DarkGreen;
                status.Visibility=Visibility.Visible;
            }
        }

        internal void ShowResults(EmptyTagScan result)
        {
            scanWarning = result.UnreadableTagCount > 0
                ? string.Format("Revit could not read {0:N0} {1}.", result.UnreadableTagCount,
                    result.UnreadableTagCount == 1 ? "tag" : "tags") : "";
            SetError(null);
            emptyText.Text = result.UnreadableTagCount>0 ? "No other issues found. Review the warning above." : "No tag issues found.";
            table.ItemsSource = null;
            results.Clear();
            listed.Clear();
            deletedTags.Clear();
            foreach (var row in result.Findings)
            {
                row.ScanPosition=results.Count+1;
                results.Add(row);
                listed.Add(row.ElementId,row);
            }
            UpdateCount();
            table.ItemsSource = results;
            RevitTableLayout.ClearSelection(table);
        }

        internal bool HasScan { get { return listed.Count>0 || deletedTags.Count>0; } }
        internal long[] DeletedIds() { return deletedTags.Keys.ToArray(); }

        internal void RemoveResults(EmptyTagFinding[] removed)
        {
            SyncDeletions(removed.Select(row=>row.ElementId), Enumerable.Empty<long>(), null);
        }

        internal void SyncDeletions(IEnumerable<long> removed, IEnumerable<long> added, Func<EmptyTagFinding,bool> sameTag)
        {
            bool changed=false;
            EmptyTagFinding row;
            foreach (long id in removed)
            {
                if (!listed.TryGetValue(id,out row)) continue;
                listed.Remove(id);
                deletedTags[id]=row;
                results.Remove(row);
                changed=true;
            }
            // Undo can restore a listed tag. Never introduce an unrelated new annotation.
            foreach (long id in added)
            {
                if (!deletedTags.TryGetValue(id,out row) || !sameTag(row)) continue;
                deletedTags.Remove(id);
                listed[id]=row;
                int pos=0;
                while (pos<results.Count && results[pos].ScanPosition<row.ScanPosition) pos++;
                results.Insert(pos,row);
                changed=true;
            }
            if (changed) UpdateCount();
        }

        internal void ReloadListed(Func<EmptyTagFinding,bool> stillAnIssue)
        {
            try
            {
                for (int i=results.Count-1;i>=0;i--)
                {
                    var row=results[i];
                    if (stillAnIssue(row)) continue;
                    listed.Remove(row.ElementId);
                    results.RemoveAt(i);
                }
            }
            finally { UpdateCount(); }
            SetError(null);
        }

        void UpdateCount()
        {
            for (int i=0;i<results.Count;i++) results[i].Number=i+1;
            summary.Text="Tag issues: "+results.Count.ToString("N0");
            empty.Visibility=results.Count==0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateActions();
        }

        internal void SetBusy(bool value)
        {
            busy = value;
            scope.IsEnabled = choose.IsEnabled = saveSet.IsEnabled = loadSet.IsEnabled = !value;
            scanButton.IsEnabled = !value && ((AnnotationScanScope)scope.SelectedIndex!=AnnotationScanScope.SheetSet || sheetCount>0);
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
            delete.IsEnabled=!busy && table.SelectedItems.Count>0;
            reload.IsEnabled=!busy && results.Count>0;
            var canOpenSheet = finding != null && finding.Sheets.Any(sheet => sheet.Id != ActiveViewId);
            openView.IsEnabled = !busy && finding != null && finding.CanOpenSource;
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

        void CopyId(string text)
        {
            try { Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                SetError("Clipboard is busy. Try copying the tag ID again.");
            }
        }

        static DataGrid CreateTable(Action<string> copyId)
        {
            var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column, BorderThickness = new Thickness(0), Background = Brushes.White,
                EnableRowVirtualization = true };
            grid.Columns.Add(TextColumn("No.", "Number", 48));
            grid.Columns.Add(TextColumn("Category", "Category", 145));
            grid.Columns.Add(TextColumn("Issue", "Reason", 200));
            grid.Columns.Add(TextColumn("Source View", "SourceView", 150));
            var cropColumn = TextColumn("Annotation Crop", "AnnotationCrop", 128);
            grid.Columns.Add(cropColumn);
            var sheetColumn = TextColumn("Sheets", "SheetLocations", 103);
            grid.Columns.Add(sheetColumn);
            var idColumn = TextColumn("Element ID", "ElementId", 105);
            grid.Columns.Add(idColumn);
            RevitTableLayout.Apply(grid);
            EnableIdCopy(grid, idColumn, copyId);

            var cropStyle = new Style(typeof(DataGridCell), grid.CellStyle);
            cropStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,
                "Tag head relative to the source view's Annotation Crop. Not cropped means no annotation crop applies."));
            var outside = new DataTrigger { Binding = new Binding("AnnotationCrop"), Value = "Outside" };
            outside.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(185, 76, 6))));
            outside.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            cropStyle.Triggers.Add(outside);
            cropColumn.CellStyle = cropStyle;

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

        static void EnableIdCopy(DataGrid grid, DataGridColumn column, Action<string> write)
        {
            Action<EmptyTagFinding> copy = row =>
            {
                if (row != null) write(row.ElementId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            };
            // Keep full-row selection for tracking. Override WPF's row copy only in the ID column.
            CommandManager.AddPreviewExecutedHandler(grid, (sender, e) =>
            {
                if (e.Command != ApplicationCommands.Copy || grid.CurrentCell.Column != column ||
                    grid.SelectedItem == null || !ReferenceEquals(grid.SelectedItem, grid.CurrentCell.Item)) return;
                e.Handled = true;
                copy(grid.CurrentCell.Item as EmptyTagFinding);
            });
            var menu = new ContextMenu();
            var item = new MenuItem { Header = "Copy Element ID", InputGestureText = "Ctrl+C" };
            item.Click += delegate
            {
                var cell = menu.PlacementTarget as DataGridCell;
                if (cell != null) copy(cell.DataContext as EmptyTagFinding);
            };
            menu.Items.Add(item);
            var style = new Style(typeof(DataGridCell), grid.CellStyle);
            style.Setters.Add(new Setter(FrameworkElement.ContextMenuProperty, menu));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,
                "Tag ID in this project. Press Ctrl+C or right-click to copy just the number."));
            column.CellStyle = style;
        }

        static DataGridTextColumn TextColumn(string title, string binding, double width)
        {
            return new DataGridTextColumn { Header = title, Binding = new Binding(binding), Width = new DataGridLength(width) };
        }
    }
}

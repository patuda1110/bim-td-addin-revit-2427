using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal sealed class AutoElevationWindow : RevitToolWindow
    {
        static readonly Brush WindowBackground = new SolidColorBrush(Color.FromRgb(246, 247, 249));
        static readonly Brush FrameBorder = new SolidColorBrush(Color.FromRgb(215, 219, 224));
        static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        static readonly Brush ErrorText = new SolidColorBrush(Color.FromRgb(151, 51, 22));

        readonly IList<AutoElevationViewRow> views;
        readonly Func<AutoElevationViewRow, ImageSource> renderView;
        readonly Func<AutoElevationViewRow, AutoElevationSettings, AutoElevationPreview> renderPreview;
        readonly Action<AutoElevationViewRow> navigateToView;
        readonly DataGrid table = CreateTable();
        readonly ComboBox floorTypes = TypePicker("Floor spot elevation type");
        readonly ComboBox ceilingTypes = TypePicker("Ceiling spot elevation type");
        readonly RadioButton alignLeft = new RadioButton { Content = "Left", Margin = new Thickness(0, 0, 14, 0) };
        readonly RadioButton alignRight = new RadioButton { Content = "Right", IsChecked = true };
        readonly TextBox offset = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0), MinHeight = 26 };
        readonly Button apply = ActionButton("Apply");
        readonly Button goToView = ActionButton("Go to View");
        readonly Button selectAll = ActionButton("Select All");
        readonly Button clearSelection = ActionButton("Clear Selection");
        readonly Button previewView = ActionButton("Preview");
        readonly AutoElevationPreviewViewport previewViewport = new AutoElevationPreviewViewport();
        AutoElevationViewRow previewRow;
        ImageSource baseViewImage;
        ElementId activeViewId;
        readonly TextBlock previewName = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.DimGray };
        readonly TextBlock previewStatus = new TextBlock { Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock checkedCount = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray };
        readonly TextBlock checkingStatus = new TextBlock { VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.DimGray, Margin = new Thickness(16, 0, 0, 0), Visibility = Visibility.Collapsed };
        readonly TextBlock viewsStatus = new TextBlock { Foreground = Brushes.DimGray, Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        bool settingChecks;
        bool closed;
        bool rendering;
        int availabilityRemaining;
        const double DefaultOffsetMillimeters = 10;

        internal AutoElevationWindow(IList<AutoElevationViewRow> views, IList<AutoElevationTypeOption> types,
            Func<AutoElevationViewRow, ImageSource> renderView,
            Func<AutoElevationViewRow, AutoElevationSettings, AutoElevationPreview> renderPreview,
            Action<AutoElevationViewRow> navigateToView = null, ElementId activeViewId = null)
        {
            this.views = views;
            this.renderView = renderView;
            this.renderPreview = renderPreview;
            this.navigateToView = navigateToView;
            this.activeViewId = activeViewId;
            Title = "BIM TD - Auto Tag Elevation";
            Width = 1100;
            Height = 655;
            MinWidth = 815;
            MinHeight = 535;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = WindowBackground;
            UseLayoutRounding = true;

            foreach (var view in views)
            {
                view.IsChecked = false;
                view.PropertyChanged += OnRowChanged;
            }
            floorTypes.ItemsSource = ceilingTypes.ItemsSource = types;
            floorTypes.SelectedIndex = ceilingTypes.SelectedIndex = types.Count > 0 ? 0 : -1;
            offset.Text = DefaultOffsetMillimeters.ToString(CultureInfo.CurrentCulture);
            AutomationProperties.SetName(offset, "Leader offset on paper in millimeters");
            offset.ToolTip = "Distance from the outermost host surface to the aligned leader ends, measured on paper.";
            alignLeft.ToolTip = "Align the leader ends along the left side of the tagged surfaces.";
            alignRight.ToolTip = "Align the leader ends along the right side of the tagged surfaces.";
            goToView.ToolTip = "Select one view to open it in Revit.";
            ToolTipService.SetShowOnDisabled(goToView, true);
            selectAll.ToolTip = "Check every view with a taggable floor or ceiling.";
            clearSelection.ToolTip = "Clear the selected rows and all Apply checkboxes.";
            apply.ToolTip = "Place spot elevations in the checked views.";
            ToolTipService.SetShowOnDisabled(apply, true);
            apply.Background = new SolidColorBrush(Color.FromRgb(242, 184, 141));
            apply.Foreground = Brushes.Black;
            previewViewport.AddTool("Enlarge", "Open a larger preview", ShowEnlargedView);
            ToolTipService.SetShowOnDisabled(previewView, true);

            var layout = new Grid { Margin = new Thickness(20) };
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.58, GridUnitType.Star) });
            var optionsAndPreview = new Grid { Margin = new Thickness(0, 0, 14, 0) };
            optionsAndPreview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            optionsAndPreview.RowDefinitions.Add(new RowDefinition());
            optionsAndPreview.Children.Add(CreateSettings());
            var preview = CreatePreview();
            Grid.SetRow(preview, 1);
            optionsAndPreview.Children.Add(preview);
            layout.Children.Add(optionsAndPreview);
            var viewsPanel = CreateViews();
            Grid.SetColumn(viewsPanel, 1);
            layout.Children.Add(viewsPanel);

            var actions = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
            var cancel = ActionButton("Cancel");
            cancel.IsCancel = true;
            cancel.MinWidth = 84;
            DockPanel.SetDock(cancel, Dock.Right);
            actions.Children.Add(cancel);
            apply.MinWidth = 84;
            apply.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(apply, Dock.Right);
            actions.Children.Add(apply);
            actions.Children.Add(checkedCount);
            actions.Children.Add(checkingStatus);
            Grid.SetRow(actions, 1);
            Grid.SetColumnSpan(actions, 2);
            layout.Children.Add(actions);
            Content = layout;

            table.SelectionChanged += (sender, args) =>
            {
                var row = table.SelectedItem as AutoElevationViewRow;
                if (row != null && !ReferenceEquals(row, previewRow))
                {
                    previewRow = row;
                    LoadBaseView();
                }
                else UpdateActions();
            };
            RevitTableLayout.EnableClickAwaySelection(this, table);
            BindGroupedViews();
            table.PreviewKeyDown += ToggleSelectedView;
            goToView.Click += (sender, args) => NavigateToSelectedView();
            selectAll.Click += (sender, args) => SetChecks(views, true);
            clearSelection.Click += (sender, args) =>
            {
                table.UnselectAll();
                SetChecks(views, false);
            };
            floorTypes.SelectionChanged += (sender, args) => SettingsChanged();
            ceilingTypes.SelectionChanged += (sender, args) => SettingsChanged();
            alignLeft.Checked += (sender, args) => SettingsChanged();
            alignRight.Checked += (sender, args) => SettingsChanged();
            offset.TextChanged += (sender, args) => SettingsChanged();
            previewView.Click += (sender, args) => LoadViewPreview();
            apply.Click += (sender, args) => Apply();
            Closed += (sender, args) =>
            {
                closed = true;
                foreach (var view in views) view.PropertyChanged -= OnRowChanged;
            };
            LoadBaseView();
        }

        internal IList<AutoElevationViewRow> RequestedViews { get; private set; }
        internal AutoElevationSettings RequestedSettings { get; private set; }

        internal void CheckAvailability(Func<AutoElevationViewRow, AutoElevationResult, IEnumerable<bool>> inspect)
        {
            if (views.Count == 0) return;
            availabilityRemaining = views.Count;
            checkingStatus.Visibility = Visibility.Visible;
            UpdateCheckingStatus();
            UpdateActions();

            var pending = views.OrderByDescending(view => view.Id == activeViewId).ToList();
            AutoElevationViewRow row = null;
            AutoElevationResult result = null;
            IEnumerator<bool> scan = null;
            Action finishRow = () =>
            {
                if (scan != null) scan.Dispose();
                scan = null;
                pending.Remove(row);
                availabilityRemaining = pending.Count;
                row.SetAvailability(result);
                if (row == previewRow) ShowSettingsStatus();
            };
            Action next = null;
            next = () =>
            {
                if (closed) return;
                var elapsed = Stopwatch.StartNew();
                for (int steps = 0; steps < 12 && pending.Count > 0; steps++)
                {
                    if (closed) return;
                    try
                    {
                        if (scan == null)
                        {
                            row = previewRow != null && pending.Contains(previewRow) ? previewRow : pending[0];
                            result = new AutoElevationResult();
                            scan = inspect(row, result).GetEnumerator();
                        }
                        if (!scan.MoveNext()) finishRow();
                    }
                    catch (Exception exception)
                    {
                        result.Errors.Add("Could not check this view. " + exception.Message);
                        finishRow();
                    }
                    if (elapsed.ElapsedMilliseconds >= 16) break;
                }
                UpdateCheckingStatus();
                UpdateActions();
                if (pending.Count != 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, next);
            };
            EventHandler beginChecks = null;
            beginChecks = (sender, args) =>
            {
                ContentRendered -= beginChecks;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, next);
            };
            ContentRendered += beginChecks;
            Closed += (sender, args) => { if (scan != null) scan.Dispose(); };
        }

        void UpdateCheckingStatus()
        {
            checkingStatus.Visibility = availabilityRemaining == 0 ? Visibility.Collapsed : Visibility.Visible;
            checkingStatus.Text = string.Format(CultureInfo.CurrentCulture, "Checking views… {0:N0} of {1:N0}",
                views.Count - availabilityRemaining, views.Count);
        }

        void BindGroupedViews()
        {
            if (views.Count == 0) return;
            var grouped = new ListCollectionView(views.ToList());
            var grouping = new PropertyGroupDescription("TagGroup") { CustomSort = new ViewGroupComparer() };
            grouped.GroupDescriptions.Add(grouping);
            grouped.LiveGroupingProperties.Add("TagGroup");
            grouped.IsLiveGrouping = true;
            table.ItemsSource = grouped;
        }

        sealed class ViewGroupComparer : IComparer
        {
            static readonly string[] Order = { AutoElevationViewRow.FloorAndCeiling, AutoElevationViewRow.FloorOnly,
                AutoElevationViewRow.CeilingOnly, AutoElevationViewRow.CannotTag, AutoElevationViewRow.Checking };

            public int Compare(object first, object second)
            {
                return Rank(first).CompareTo(Rank(second));
            }

            static int Rank(object item)
            {
                return Array.IndexOf(Order, ((CollectionViewGroup)item).Name as string);
            }
        }

        Border CreateViews()
        {
            var panel = new DockPanel();
            var header = new DockPanel { Margin = new Thickness(12, 10, 12, 10) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            selectAll.Margin = new Thickness(0, 0, 6, 0);
            buttons.Children.Add(selectAll);
            buttons.Children.Add(clearSelection);
            DockPanel.SetDock(buttons, Dock.Right);
            header.Children.Add(buttons);
            var heading = Heading("Views");
            heading.VerticalAlignment = VerticalAlignment.Center;
            heading.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(heading, Dock.Left);
            header.Children.Add(heading);

            const string visibleSurfacesNote = "Tags require visible floors and ceilings.";
            header.Children.Add(new TextBlock { Text = visibleSurfacesNote, ToolTip = visibleSurfacesNote,
                Foreground = Accent, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) });
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            var grid = new Grid();
            grid.Children.Add(table);
            if (views.Count == 0)
            {
                viewsStatus.Text = "No elevation, section or section detail views are available.";
                viewsStatus.Visibility = Visibility.Visible;
            }
            grid.Children.Add(viewsStatus);
            panel.Children.Add(grid);
            return Frame(panel);
        }

        Border CreateSettings()
        {
            var panel = new StackPanel { Margin = new Thickness(12, 10, 12, 11) };
            var heading = Heading("Spot Elevation Settings");
            heading.Margin = new Thickness(0, 0, 0, 5);
            panel.Children.Add(heading);
            AddSpotTypeField(panel, "_Ceiling type", ceilingTypes);
            AddSpotTypeField(panel, "_Floor type", floorTypes);

            var placement = new Grid { Margin = new Thickness(0, 2, 0, 0) };
            placement.ColumnDefinitions.Add(new ColumnDefinition());
            placement.ColumnDefinitions.Add(new ColumnDefinition());
            panel.Children.Add(placement);
            var alignment = new StackPanel();
            alignment.Children.Add(FieldLabel("A_lignment", alignLeft));
            var radios = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            radios.Children.Add(alignLeft);
            radios.Children.Add(alignRight);
            alignment.Children.Add(radios);
            placement.Children.Add(alignment);
            var distance = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            distance.Children.Add(FieldLabel("_Offset (paper mm)", offset));
            distance.Children.Add(offset);
            Grid.SetColumn(distance, 1);
            placement.Children.Add(distance);
            return Frame(panel);
        }

        Border CreatePreview()
        {
            var panel = new DockPanel { Margin = new Thickness(12, 10, 12, 10) };
            var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 7) };
            var title = new TextBlock { Text = "Preview", FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = Accent, VerticalAlignment = VerticalAlignment.Center };
            title.Margin = new Thickness(0, 0, 10, 0);
            header.Children.Add(title);
            previewName.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(previewName);
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            var controls = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            previewView.Margin = new Thickness(0, 0, 6, 0);
            buttons.Children.Add(previewView);
            buttons.Children.Add(goToView);
            controls.Children.Add(buttons);
            previewStatus.Margin = new Thickness(0, 6, 0, 0);
            previewStatus.MaxHeight = 48;
            previewStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            AutomationProperties.SetLiveSetting(previewStatus, AutomationLiveSetting.Polite);
            controls.Children.Add(previewStatus);
            DockPanel.SetDock(controls, Dock.Bottom);
            panel.Children.Add(controls);
            panel.Children.Add(previewViewport);

            var frame = Frame(panel);
            frame.Margin = new Thickness(0, 12, 0, 0);
            return frame;
        }

        void OnRowChanged(object sender, PropertyChangedEventArgs args)
        {
            if (!settingChecks && (args.PropertyName == "IsChecked" || string.IsNullOrEmpty(args.PropertyName)))
                UpdateActions();
        }

        void SetChecks(IEnumerable<AutoElevationViewRow> rows, bool value)
        {
            settingChecks = true;
            try
            {
                foreach (var view in rows) view.IsChecked = value;
            }
            finally
            {
                settingChecks = false;
            }
            UpdateActions();
        }

        void ToggleSelectedView(object sender, KeyEventArgs args)
        {
            if (args.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None || table.SelectedItems.Count == 0 ||
                Keyboard.FocusedElement is CheckBox) return;
            var selected = table.SelectedItems.OfType<AutoElevationViewRow>().Where(row => row.CanTag).ToArray();
            SetChecks(selected, selected.Any(row => !row.IsChecked));
            args.Handled = true;
        }

        AutoElevationSettings ReadSettings()
        {
            var floor = floorTypes.SelectedItem as AutoElevationTypeOption;
            var ceiling = ceilingTypes.SelectedItem as AutoElevationTypeOption;
            double distance;
            if (floor == null || ceiling == null || !ReadOffset(out distance)) return null;
            return new AutoElevationSettings { FloorTypeId = floor.Id, CeilingTypeId = ceiling.Id,
                AlignLeft = alignLeft.IsChecked == true, OffsetMillimeters = distance };
        }

        bool ReadOffset(out double distance)
        {
            const NumberStyles decimalNumber = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite |
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
            return (double.TryParse(offset.Text, decimalNumber, CultureInfo.CurrentCulture, out distance) ||
                double.TryParse(offset.Text, decimalNumber, CultureInfo.InvariantCulture, out distance)) &&
                !double.IsNaN(distance) && !double.IsInfinity(distance) && distance >= 0;
        }

        AutoElevationViewRow NavigationTarget()
        {
            if (rendering || navigateToView == null || table.SelectedItems.Count != 1) return null;
            var row = table.SelectedItem as AutoElevationViewRow;
            return row != null && row.Id != activeViewId ? row : null;
        }

        void NavigateToSelectedView()
        {
            var row = NavigationTarget();
            if (row == null) return;
            try
            {
                navigateToView(row);
                activeViewId = row.Id;
            }
            catch (Exception exception)
            {
                SetPreviewStatus(exception.Message, true);
            }
            UpdateActions();
        }

        void UpdateActions()
        {
            var count = views.Count(view => view.IsChecked);
            var valid = ReadSettings() != null;
            checkedCount.Text = count.ToString("N0") + (count == 1 ? " view to tag" : " views to tag");
            goToView.IsEnabled = NavigationTarget() != null;
            selectAll.IsEnabled = availabilityRemaining == 0 && count < views.Count(view => view.CanTag);
            clearSelection.IsEnabled = count > 0 || table.SelectedItems.Count > 0;
            previewView.IsEnabled = !rendering && valid && previewRow != null && previewRow.AvailabilityChecked && renderPreview != null;
            previewView.ToolTip = previewRow == null ? "Select a view first."
                : !previewRow.AvailabilityChecked ? previewRow.ApplyHint
                : "Preview spot elevations in the selected view using the current settings.";
            apply.IsEnabled = !rendering && valid && count > 0;
        }

        void LoadBaseView()
        {
            if (rendering) return;
            var view = previewRow;
            previewName.Text = view == null ? "" : view.Name;
            previewName.ToolTip = view == null ? null : view.Name;
            baseViewImage = null;
            previewViewport.Source = null;
            if (view == null)
            {
                previewViewport.Message = "Select a view to preview it.";
                SetPreviewStatus("", false);
                UpdateActions();
                return;
            }

            Render(() =>
            {
                previewViewport.Message = "Loading view...";
                baseViewImage = renderView(view);
                previewViewport.Source = baseViewImage;
                if (baseViewImage == null) previewViewport.Message = "This view could not be displayed.";
                ShowSettingsStatus();
            });
        }

        void SettingsChanged()
        {
            previewViewport.Source = baseViewImage;
            ShowSettingsStatus();
            UpdateActions();
        }

        void ShowSettingsStatus()
        {
            var invalid = previewRow != null && ReadSettings() == null;
            var notice = previewRow != null && !previewRow.CanTag ? previewRow.ApplyHint : null;
            SetPreviewStatus(invalid ? "Select the spot elevation types and enter a non-negative offset." : notice, invalid);
        }

        void LoadViewPreview()
        {
            var view = previewRow;
            var settings = ReadSettings();
            if (rendering || view == null || !view.AvailabilityChecked || settings == null || renderPreview == null) return;

            previewViewport.Source = baseViewImage;
            Render(() =>
            {
                var preview = renderPreview(view, settings);
                var placement = preview.Placement;
                previewViewport.Source = preview.Image ?? baseViewImage;
                if (previewViewport.Source == null) previewViewport.Message = "Preview unavailable.";

                var error = placement.Errors.FirstOrDefault();
                if (error == null && placement.Created > 0 && preview.Image == null)
                    error = "Revit verified the spot elevations. The preview image is unavailable.";
                var notice = placement.VisibilityNotice;
                var status = error ?? (placement.Created == 0 && placement.Existing > 0
                    ? "Spot elevations already exist at the detected locations." : null);
                if (notice != null)
                    status = status == null ? notice : notice + " " + status;
                SetPreviewStatus(status ?? "", error != null);
            });
        }

        void Render(Action load)
        {
            var previousCursor = Mouse.OverrideCursor;
            rendering = true;
            UpdateActions();
            Mouse.OverrideCursor = Cursors.Wait;
            try { load(); }
            catch (Exception exception)
            {
                if (previewViewport.Source == null) previewViewport.Message = "Preview unavailable.";
                SetPreviewStatus(exception.Message, true);
            }
            finally
            {
                Mouse.OverrideCursor = previousCursor;
                rendering = false;
                UpdateActions();
            }
        }

        void SetPreviewStatus(string message, bool error)
        {
            previewStatus.Text = message;
            previewStatus.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
            previewStatus.Foreground = error ? ErrorText : Brushes.DimGray;
            previewStatus.ToolTip = error ? message : null;
        }

        void ShowEnlargedView()
        {
            if (previewViewport.Source == null) return;
            var dialog = new Window { Title = Title, Owner = this, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 890, Height = 660,
                MinWidth = 420, MinHeight = 300, FontFamily = FontFamily, FontSize = FontSize, Background = Background };
            dialog.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.Escape) return;
                args.Handled = true;
                dialog.Close();
            };
            var content = new DockPanel { Margin = new Thickness(14) };
            var title = Heading(previewName.Text);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = previewName.Text;
            title.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(title, Dock.Top);
            content.Children.Add(title);
            content.Children.Add(new AutoElevationPreviewViewport(showToolbar: false) { Source = previewViewport.Source });
            dialog.Content = content;
            dialog.ShowDialog();
        }

        void Apply()
        {
            var settings = ReadSettings();
            if (rendering || settings == null) return;
            var selected = table.Items.OfType<AutoElevationViewRow>().Where(view => view.IsChecked).ToList();
            if (selected.Count == 0) return;
            RequestedViews = selected;
            RequestedSettings = settings;
            DialogResult = true;
        }

        sealed class ApplyCheckBox : CheckBox
        {
            protected override void OnToggle()
            {
                var window = GetWindow(this) as AutoElevationWindow;
                var row = DataContext as AutoElevationViewRow;
                if (window == null || row == null || !row.CanTag) return;
                var selected = window.table.SelectedItems;
                var targets = selected.Contains(row) ? selected.OfType<AutoElevationViewRow>().ToArray() : new[] { row };
                window.SetChecks(targets, !row.IsChecked);
            }
        }

        static DataGrid CreateTable()
        {
            var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                CanUserDeleteRows = false, SelectionMode = DataGridSelectionMode.Extended,
                SelectionUnit = DataGridSelectionUnit.FullRow, HeadersVisibility = DataGridHeadersVisibility.Column,
                BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = FrameBorder, Background = Brushes.White,
                EnableRowVirtualization = true, HorizontalGridLinesBrush = WindowBackground,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal };
            AutomationProperties.SetName(grid, "Elevation, section and detail views");
            AutomationProperties.SetHelpText(grid,
                "Select rows with Ctrl or Shift, then click an Apply checkbox in the selection or press Space.");
            ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(grid, true);
            grid.GroupStyle.Add(ViewGroupStyle());
            var checkbox = new FrameworkElementFactory(typeof(ApplyCheckBox));
            checkbox.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            checkbox.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            checkbox.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new Binding("IsChecked") { Mode = BindingMode.OneWay });
            checkbox.SetBinding(AutomationProperties.NameProperty, new Binding("Name") { StringFormat = "Include {0}" });
            checkbox.SetBinding(FrameworkElement.IsEnabledProperty, new Binding("CanTag"));
            checkbox.SetBinding(FrameworkElement.ToolTipProperty, new Binding("ApplyHint"));
            checkbox.SetValue(ToolTipService.ShowOnDisabledProperty, true);
            var inclusion = new DataGridTemplateColumn { Header = "Apply", Width = new DataGridLength(62), MinWidth = 52,
                SortMemberPath = "IsChecked",
                CellTemplate = new DataTemplate { VisualTree = checkbox } };
            grid.Columns.Add(inclusion);
            grid.Columns.Add(TextColumn("View Name", "Name", 180));
            grid.Columns.Add(TextColumn("View Type", "Kind", 94));
            var scale = TextColumn("Scale", "Scale", 64);
            scale.SortMemberPath = "ScaleDenominator";
            grid.Columns.Add(scale);
            var sheet = TextColumn("Sheet Number / Name", "Sheet", 145);
            grid.Columns.Add(sheet);
            RevitTableLayout.Apply(grid, allowLastColumnGrowth: true, measureCellContents: false, allowLastColumnShrink: true);

            var unavailableStyle = new Style(typeof(DataGridCell), grid.CellStyle);
            var unavailable = new DataTrigger { Binding = new Binding("CanTag"), Value = false };
            unavailable.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Gainsboro));
            unavailable.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding("ApplyHint")));
            unavailableStyle.Triggers.Add(unavailable);
            inclusion.CellStyle = unavailableStyle;

            var cellStyle = new Style(typeof(DataGridCell), grid.CellStyle);
            var unplaced = new DataTrigger { Binding = new Binding("IsOnSheet"), Value = false };
            unplaced.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Gainsboro));
            unplaced.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.DimGray));
            cellStyle.Triggers.Add(unplaced);
            sheet.CellStyle = cellStyle;
            return grid;
        }

        static GroupStyle ViewGroupStyle()
        {
            var title = new FrameworkElementFactory(typeof(TextBlock));
            title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            title.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 4, 8, 4));
            var caption = new MultiBinding { StringFormat = "{0}: {1}" };
            caption.Bindings.Add(new Binding("Name"));
            caption.Bindings.Add(new Binding("ItemCount"));
            title.SetBinding(TextBlock.TextProperty, caption);
            var band = new FrameworkElementFactory(typeof(Border));
            band.SetValue(Border.BackgroundProperty, WindowBackground);
            band.SetValue(Border.BorderBrushProperty, FrameBorder);
            band.SetValue(Border.BorderThicknessProperty, new Thickness(0, 1, 0, 1));
            band.AppendChild(title);

            // Use the same origin for the group bands, rows and column headers.
            var stack = new FrameworkElementFactory(typeof(StackPanel));
            stack.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            stack.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            var container = new Style(typeof(GroupItem));
            container.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(GroupItem)) { VisualTree = stack }));
            return new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = band }, ContainerStyle = container };
        }

        static DataGridTextColumn TextColumn(string header, string property, double width)
        {
            return new DataGridTextColumn { Header = header, Binding = new Binding(property), Width = new DataGridLength(width) };
        }

        static ComboBox TypePicker(string accessibleName)
        {
            var combo = new ComboBox { DisplayMemberPath = "Name", VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 0, 6, 0), MinHeight = 28, IsTextSearchEnabled = true };
            combo.SetBinding(FrameworkElement.ToolTipProperty, new Binding("SelectedItem.Name")
                { RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
            AutomationProperties.SetName(combo, accessibleName);
            return combo;
        }

        static void AddSpotTypeField(Panel panel, string caption, FrameworkElement control)
        {
            var label = FieldLabel(caption, control);
            label.Foreground = Accent;
            label.FontWeight = FontWeights.Bold;
            panel.Children.Add(label);
            control.Margin = new Thickness(0, 0, 0, 7);
            panel.Children.Add(control);
        }

        static Label FieldLabel(string caption, UIElement target)
        {
            return new Label { Content = caption, Target = target, Padding = new Thickness(0, 0, 0, 4) };
        }

        static Button ActionButton(string caption)
        {
            return RevitButtonLayout.Center(new Button { Content = caption, Padding = new Thickness(11, 5, 11, 5), MinHeight = 28 });
        }

        static TextBlock Heading(string text)
        {
            return new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold };
        }

        static Border Frame(UIElement content)
        {
            return new Border { Background = Brushes.White, BorderBrush = FrameBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5), Child = content };
        }
    }
}

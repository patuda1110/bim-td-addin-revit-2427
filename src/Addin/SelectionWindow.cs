using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BimTd.Revit
{
    internal delegate bool SelectionNumberParser(SelectionField field, string text, out double value, out string error);

    internal sealed class SelectionWindow : RevitToolWindow
    {
        readonly Func<IList<SelectionRecord>, IList<SelectionField>> getFields;
        readonly SelectionNumberParser parseNumber;
        readonly Func<bool, IList<SelectionRecord>> collect;
        readonly Func<string> warnings;
        readonly SelectionPresetStore presetStore;
        readonly string presetContext;
        readonly Func<SelectionField, double, string> formatSavedNumber;
        readonly Func<bool, string, IList<SelectionRecord>> collectCategory;
        internal event Action<string> FocusElementRequested;
        internal Func<SelectionRule> SelectedCategory;
        internal event Action<IList<SelectionRecord>> ApplyRequested;
        internal Action<Action> InRevit = action => action();
        readonly Brush filterNameBrush = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        readonly Button saveFilter = ToolButton("Create Filter");
        readonly Button loadFilter = ToolButton("Run");
        readonly Button resetButton = ToolButton("Reset");
        readonly Button createFilter = ToolButton("+ New Filter");
        readonly Button editFilter = ToolButton("Edit");
        readonly Button undoFilterDelete = ToolButton("Undo");
        readonly Button deleteFilter = ToolButton("Delete");
        readonly Button backToSaved = ToolButton("\u2190 Back");
        const string CreateFilterGlyph = "M2.5,8 H13.5 M8,2.5 V13.5";
        const string UpdateFilterGlyph = "M3,11 L10,4 L12,6 L5,13 L2.5,13.5 Z M10,4 L11.5,2.5 L13.5,4.5 L12,6";
        const double ScopeLabelWidth = 80;
        const double EditorScopeWidth = 200;
        const double FilterPropertyWidth = 210;
        const double BrowserControlHeight = 32;
        readonly ColumnDefinition bodyLeftColumn = new ColumnDefinition();
        readonly ColumnDefinition bodyRightColumn = new ColumnDefinition();
        readonly ColumnDefinition toolbarLeftColumn = new ColumnDefinition();
        readonly ColumnDefinition toolbarRightColumn = new ColumnDefinition();
        readonly Grid editorView = new Grid();
        readonly Grid previewView = new Grid();
        readonly Expander propertyPanel = new Expander { IsExpanded = true, Visibility = Visibility.Collapsed };
        readonly DataGrid propertyList = new DataGrid { IsReadOnly = true, AutoGenerateColumns = false,
            CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, MaxHeight = 195 };
        readonly TextBlock pageTitle = new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        readonly StackPanel editorActions = new StackPanel { Orientation = Orientation.Horizontal };
        readonly TextBlock previewTitle = new TextBlock { Text = "Saved filters", FontSize = 16, FontWeight = FontWeights.SemiBold };
        readonly TextBlock instructions = new TextBlock { Foreground = Brushes.DimGray, Margin = new Thickness(0, 5, 0, 12), TextWrapping = TextWrapping.Wrap };
        readonly TextBlock previewHint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 7, 0, 6) };
        readonly DockPanel emptySavedFiltersNotice = new DockPanel { Margin = new Thickness(ScopeLabelWidth, 6, 0, 0), Visibility = Visibility.Collapsed };
        readonly TextBlock savedFilterChoiceHint = new TextBlock { Text = "Choose a saved filter for your task.", FontSize = 11,
            Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        readonly DataGrid previewRules = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, BorderThickness = new Thickness(0), Background = Brushes.White };
        readonly SearchComboBox savedFilters = new SearchComboBox { MinWidth = 140, Margin = new Thickness(8, 0, 8, 0), MaxDropDownHeight = 280 };
        readonly Grid savedFilterBar = new Grid { VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel savedActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        readonly DispatcherTimer savedSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        readonly Stack<SelectionPreset> deletedPresets = new Stack<SelectionPreset>();
        IList<SelectionPreset> allPresets = new List<SelectionPreset>();
        bool updatingSavedFilters;
        readonly StackPanel rowPanel = new StackPanel();
        readonly List<FilterRow> rows = new List<FilterRow>();
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly TextBlock trackingError = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick,
            Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        readonly TextBlock availableCount = new TextBlock { Text = "Available: 0", FontSize = 21, FontWeight = FontWeights.SemiBold };
        readonly TextBlock availableStep = new TextBlock { Foreground = Brushes.DimGray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 12) };
        readonly DataGrid availableList = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.DarkSlateGray,
            SelectionUnit = DataGridSelectionUnit.FullRow, SelectionMode = DataGridSelectionMode.Single,
            EnableRowVirtualization = true, EnableColumnVirtualization = true };
        readonly Image noElementsIcon = new Image { Source = InfoIcon(), Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, ToolTip = "No matching elements" };
        readonly TextBlock addHint = new TextBlock { Text = "Add filter", Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        readonly Button addRow = RevitButtonLayout.Center(new Button {
            Content = new Image { Source = PlusIcon(), Width = 12, Height = 12, Stretch = Stretch.Uniform }, Width = 28, Height = 28,
            HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), ToolTip = "Add filter row",
            UseLayoutRounding = true, SnapsToDevicePixels = true
        });
        readonly Button select = RevitButtonLayout.Center(new Button { Content = "Select", MinWidth = 110, IsDefault = true });
        readonly ComboBox scope = new ComboBox { MinWidth = 140, Height = BrowserControlHeight, VerticalContentAlignment = VerticalAlignment.Center };
        readonly DispatcherTimer debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        IList<SelectionRecord> records;
        bool updating;
        bool ready;
        bool rulesComplete;
        bool activeScopeCurrentView;
        bool editing;
        bool hasRun;
        string editingPresetName;
        string presetError;
        public bool CurrentViewOnly { get { return scope.SelectedIndex == 1; } }
        public IList<SelectionRecord> SelectedRecords { get; private set; }
        public IList<SelectionRule> Rules { get { return rows.Select(r => r.Rule).ToList(); } }

        internal SelectionWindow(IList<SelectionRecord> records,
            Func<IList<SelectionRecord>, IList<SelectionField>> getFields,
            SelectionNumberParser parseNumber, Func<bool, IList<SelectionRecord>> collect,
            IList<SelectionRule> initialRules, bool currentViewOnly, Func<string> warnings,
            SelectionPresetStore presetStore = null, string presetContext = null,
            Func<SelectionField, double, string> formatSavedNumber = null,
            Func<bool, string, IList<SelectionRecord>> collectCategory = null)
        {
            this.records = records; this.getFields = getFields; this.parseNumber = parseNumber;
            this.collect = collect; this.warnings = warnings;
            this.presetStore = presetStore; this.presetContext = presetContext; this.formatSavedNumber = formatSavedNumber;
            this.collectCategory = collectCategory;
            activeScopeCurrentView = currentViewOnly;
            Title = "bimTD - Elements";
            Width = 1280; Height = 720; ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var frame = new Grid { Margin = new Thickness(20) };
            frame.Children.Add(new FilterViewport(layout));
            Content = frame;
            var heading = new StackPanel();
            createFilter.Margin = new Thickness(8, 0, 0, 0); createFilter.Height = BrowserControlHeight;
            heading.Children.Add(pageTitle);
            heading.Children.Add(instructions);
            var tools = new Grid { VerticalAlignment = VerticalAlignment.Center };
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ScopeLabelWidth) });
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tools.Children.Add(backToSaved);
            var scopeLabel = new TextBlock { Text = "Search in:", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(scopeLabel, 1); tools.Children.Add(scopeLabel);
            scope.Items.Add("Entire project"); scope.Items.Add("Current view"); scope.SelectedIndex = currentViewOnly ? 1 : 0;
            scope.ToolTip = "Current view uses the Revit view that was active when Elements opened.";
            Grid.SetColumn(scope, 2); tools.Children.Add(scope);
            saveFilter.Click += (s, e) => InRevit(() => {
                if (editingPresetName == null) ShowCreateFilterDialog();
                else if (SavePreset(editingPresetName)) ShowBrowser();
            });
            createFilter.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17)); createFilter.Foreground = Brushes.White;
            createFilter.Click += (s, e) => InRevit(BeginCreateFilter);
            backToSaved.ToolTip = "Back to Elements and saved filters.";
            backToSaved.Margin = new Thickness(0, 0, 12, 0);
            backToSaved.Click += (s, e) => ShowBrowser();
            SetEditorActionContent(resetButton, "Reset", "M3.5,6.5 A5,5 0 1 1 3.3,10.2 M3.5,2.5 L3.5,6.5 L7.5,6.5");
            resetButton.Click += (s, e) => ResetRows();
            tools.Margin = new Thickness(0);
            var toolLayout = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            toolLayout.ColumnDefinitions.Add(toolbarLeftColumn);
            toolLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            toolLayout.ColumnDefinitions.Add(toolbarRightColumn);
            toolLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolLayout.Children.Add(tools);
            savedFilterBar.Margin = new Thickness(0, 10, 0, 0);
            savedFilterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ScopeLabelWidth) });
            savedFilterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            savedFilterBar.Children.Add(new TextBlock { Text = "Saved filters:", VerticalAlignment = VerticalAlignment.Center });
            savedFilters.Margin = new Thickness(0); savedFilters.Height = BrowserControlHeight;
            savedFilters.ToolTip = "Saved filter lists for this model and Windows user.";
            savedFilters.SelectionChanged += (s, e) => {
                if (updatingSavedFilters) return;
                savedSearchTimer.Stop();
                var chosen = savedFilters.SelectedItem as SelectionPreset;
                loadFilter.IsEnabled = chosen != null;
                if (chosen != null) {
                    updatingSavedFilters = true;
                    try { savedFilters.Text = chosen.Name; }
                    finally { updatingSavedFilters = false; }
                }
                UpdateSavedActions();
                if (!editing) {
                    if (chosen != null) PreviewPreset(chosen);
                    else ClearBrowserResults();
                }
            };
            savedFilters.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((s, e) => {
                if (updatingSavedFilters) return;
                var chosen = savedFilters.SelectedItem as SelectionPreset;
                var input = e.OriginalSource as TextBox;
                if (chosen != null && (input == null ? savedFilters.Text : input.Text) == chosen.Name)
                { loadFilter.IsEnabled = true; return; }
                savedFilters.SetEditableForeground(savedFilters.Foreground);
                loadFilter.IsEnabled = false; editFilter.IsEnabled = false; deleteFilter.IsEnabled = false;
                if (!editing) ClearBrowserResults();
                savedSearchTimer.Stop(); savedSearchTimer.Start();
            }));
            savedSearchTimer.Tick += (s, e) => { savedSearchTimer.Stop(); FilterSavedPresets(); };
            savedFilters.PreviewKeyDown += (s, e) => {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                savedSearchTimer.Stop();
                var chosen = savedFilters.SelectedItem as SelectionPreset;
                if (chosen != null && savedFilters.Text == chosen.Name) InRevit(() => LoadPreset(chosen));
                e.Handled = true;
            };
            Grid.SetColumn(savedFilters, 1); savedFilterBar.Children.Add(savedFilters);
            SetActionIcon(loadFilter, "Run", "M7,4 L21,14 L7,24 Z");
            loadFilter.Click += (s, e) => {
                var chosen = savedFilters.SelectedItem as SelectionPreset;
                if (chosen != null && savedFilters.Text == chosen.Name) InRevit(() => LoadPreset(chosen));
            };
            savedActions.Children.Add(loadFilter);
            SetActionIcon(editFilter, "Edit", "M5,18 L17,6 L22,11 L10,23 L4,24 Z M15,8 L20,13 M4,24 L7,19 M18,5 L20,3 L25,8 L23,10");
            editFilter.Margin = new Thickness(4, 0, 0, 0);
            editFilter.Click += (s, e) => InRevit(EditChosenPreset);
            savedActions.Children.Add(editFilter);
            SetActionIcon(undoFilterDelete, "Undo", "M11,6 L4,13 L11,20 M4,13 H17 A6,6 0 0 1 23,19 V23");
            undoFilterDelete.Margin = new Thickness(4, 0, 0, 0);
            undoFilterDelete.ToolTip = "Restore the last deleted saved filter (Ctrl+Z).";
            undoFilterDelete.IsEnabled = false;
            undoFilterDelete.Click += (s, e) => UndoSavedFilterDelete();
            savedActions.Children.Add(undoFilterDelete);
            SetActionIcon(deleteFilter, "Delete", "M5,8 L23,8 M10,8 L10,4 L18,4 L18,8 M7,8 L8,25 L20,25 L21,8 M12,12 L12,21 M16,12 L16,21");
            deleteFilter.Margin = new Thickness(4, 0, 0, 0);
            deleteFilter.Click += (s, e) => ShowDeletePreset();
            savedActions.Children.Add(deleteFilter); savedActions.Children.Add(createFilter);
            Grid.SetRow(savedFilterBar, 1); toolLayout.Children.Add(savedFilterBar);
            savedActions.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(savedActions, 1); Grid.SetColumn(savedActions, 2); toolLayout.Children.Add(savedActions);
            var emptyIcon = new Image { Source = InfoIcon(), Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(emptyIcon, Dock.Left);
            emptySavedFiltersNotice.Children.Add(emptyIcon);
            emptySavedFiltersNotice.Children.Add(new TextBlock { Text = "No saved filters to load.", Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetRow(emptySavedFiltersNotice, 2); toolLayout.Children.Add(emptySavedFiltersNotice);
            Grid.SetRow(savedFilterChoiceHint, 2); toolLayout.Children.Add(savedFilterChoiceHint);
            heading.Children.Add(toolLayout);
            var errorStyle = new Style(typeof(TextBlock));
            errorStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            var errorTrigger = new Trigger { Property = TextBlock.ForegroundProperty, Value = Brushes.Firebrick };
            errorTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
            errorStyle.Triggers.Add(errorTrigger); status.Style = errorStyle;
            status.Margin = new Thickness(0, 0, 0, 8); heading.Children.Add(status);
            heading.Children.Add(trackingError);
            layout.Children.Add(heading);

            var body = new Grid();
            Grid.SetIsSharedSizeScope(body, true);
            body.ColumnDefinitions.Add(bodyLeftColumn);
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            body.ColumnDefinitions.Add(bodyRightColumn);
            const double resultsInset = 14;
            var filterLayout = editorView;
            filterLayout.Margin = new Thickness(0, resultsInset + 1, 0, 0);
            filterLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, SharedSizeGroup = "ResultsHeading" });
            filterLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var filterHeading = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            filterHeading.Children.Add(new TextBlock { Text = "Filters", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
            var columns = new Grid { Margin = new Thickness(10, 0, 30, 0) };
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FilterPropertyWidth) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            columns.Children.Add(new TextBlock { Text = "No.", FontSize = 11, Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center });
            var propertyLabel = new TextBlock { Text = "PROPERTY", FontSize = 11, Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center };
            var valueLabel = new TextBlock { Text = "VALUE / KEYWORD", FontSize = 11, Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(propertyLabel, 1); columns.Children.Add(propertyLabel);
            Grid.SetColumn(valueLabel, 2); columns.Children.Add(valueLabel); filterHeading.Children.Add(columns);
            filterLayout.Children.Add(filterHeading);
            var filterStack = new StackPanel(); filterStack.Children.Add(rowPanel);
            var addLine = new Grid { Margin = new Thickness(10, 2, 0, 10) };
            addLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            addLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            addRow.Foreground = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            addRow.Click += (s, e) => { AddRow(new SelectionRule()); Recalculate(); };
            addLine.Children.Add(addRow);
            addLine.Children.Add(noElementsIcon);
            Grid.SetColumn(addHint, 1); addLine.Children.Add(addHint); filterStack.Children.Add(addLine);
            var scroll = new ScrollViewer { Content = filterStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 8, 0) };
            Grid.SetRow(scroll, 1); filterLayout.Children.Add(scroll); body.Children.Add(filterLayout);
            previewView.Margin = new Thickness(0, resultsInset, 8, 0);
            previewView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, SharedSizeGroup = "ResultsHeading" });
            previewView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var previewHeading = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
            previewHeading.Children.Add(previewTitle); previewHeading.Children.Add(previewHint);
            previewView.Children.Add(previewHeading);
            previewRules.MinHeight = 58; previewRules.MaxHeight = 320;
            previewRules.Columns.Add(new DataGridTextColumn { Header = "No.", Binding = new Binding("Number"), Width = 36 });
            previewRules.Columns.Add(new DataGridTextColumn { Header = "Property", Binding = new Binding("Property"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 120 });
            var comparisonStyle = new Style(typeof(DataGridCell));
            var unavailableComparison = new DataTrigger { Binding = new Binding("HasComparison"), Value = false };
            unavailableComparison.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(233,236,239))));
            unavailableComparison.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Gray));
            unavailableComparison.Setters.Add(new Setter(UIElement.IsEnabledProperty, false));
            unavailableComparison.Setters.Add(new Setter(UIElement.FocusableProperty, false)); comparisonStyle.Triggers.Add(unavailableComparison);
            previewRules.Columns.Add(new DataGridTextColumn { Header = "Comparison", Binding = new Binding("Comparison"), Width = 110, CellStyle = comparisonStyle });
            previewRules.Columns.Add(new DataGridTextColumn { Header = "Value", Binding = new Binding("Value"), Width = new DataGridLength(1.2, DataGridLengthUnitType.Star), MinWidth = 100, CanUserResize = false });
            RevitTableLayout.Apply(previewRules, 140);
            RevitTableLayout.EnableClickAwaySelection(this, previewRules);
            comparisonStyle.BasedOn = previewRules.CellStyle;
            var previewFrame = new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(215,219,224)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = previewRules, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetRow(previewFrame, 1); previewView.Children.Add(previewFrame); body.Children.Add(previewView);
            previewRules.MouseDoubleClick += (s, e) => {
                var row = ItemsControl.ContainerFromElement(previewRules, e.OriginalSource as DependencyObject) as DataGridRow;
                if (row != null) InRevit(EditChosenPreset);
            };

            var resultLayout = new Grid { Margin = new Thickness(resultsInset) };
            resultLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, SharedSizeGroup = "ResultsHeading" });
            resultLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var resultsHeading = new StackPanel();
            resultsHeading.Children.Add(availableCount);
            resultsHeading.Children.Add(availableStep);
            resultLayout.Children.Add(resultsHeading);
            availableList.Columns.Add(new DataGridTextColumn { Header = "No.", Width = 42, Binding = new Binding("Number") });
            availableList.Columns.Add(new DataGridTextColumn { Header = "Element", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 150, Binding = new Binding("Content") });
            availableList.Columns.Add(new DataGridTextColumn { Header = "Element ID", Width = new DataGridLength(0.35, DataGridLengthUnitType.Star), MinWidth = 105, CanUserResize = false, Binding = new Binding("ElementId") });
            RevitTableLayout.Apply(availableList);
            RevitTableLayout.EnableClickAwaySelection(this, availableList, TrackAvailableSelection);
            VirtualizingPanel.SetIsVirtualizing(availableList, true);
            VirtualizingPanel.SetVirtualizationMode(availableList, VirtualizationMode.Recycling);
            ScrollViewer.SetCanContentScroll(availableList, true);
            availableList.ToolTip = "Choose a row to locate its element in Revit. Select applies all matches.";
            Grid.SetRow(availableList, 1); resultLayout.Children.Add(availableList);
            resultLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            propertyList.Columns.Add(new DataGridTextColumn { Header = "Property", Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            propertyList.Columns.Add(new DataGridTextColumn { Header = "Value", Binding = new Binding("Value"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            var groupTitle = new FrameworkElementFactory(typeof(TextBlock));
            groupTitle.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            groupTitle.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            groupTitle.SetValue(TextBlock.MarginProperty, new Thickness(4, 4, 0, 2));
            propertyList.GroupStyle.Add(new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = groupTitle } });
            RevitTableLayout.Apply(propertyList);
            RevitTableLayout.EnableClickAwaySelection(this, propertyList);
            propertyPanel.Content = propertyList;
            Grid.SetRow(propertyPanel, 2); resultLayout.Children.Add(propertyPanel);
            var resultPanel = new Border { Child = resultLayout, Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(215, 219, 224)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            Grid.SetColumn(resultPanel, 2); body.Children.Add(resultPanel);
            Grid.SetRow(body, 1); layout.Children.Add(body);
            var footer = new Grid { Margin = new Thickness(0, 15, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            editorActions.Children.Add(saveFilter); editorActions.Children.Add(resetButton); footer.Children.Add(editorActions);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            select.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17)); select.Foreground = Brushes.White;
            select.Padding = new Thickness(15, 8, 15, 8);
            select.Click += (s, e) => InRevit(() => {
                debounce.Stop(); Recalculate();
                if (ready && ApplyRequested != null) ApplyRequested(SelectedRecords);
            });
            actions.Children.Add(select);
            var cancel = RevitButtonLayout.Center(new Button { Content = "Cancel", MinWidth = 90, IsCancel = true,
                Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 8, 12, 8) });
            actions.Children.Add(cancel); Grid.SetColumn(actions, 1); footer.Children.Add(actions);
            cancel.Click += (s, e) => Close();
            Grid.SetRow(footer, 2); layout.Children.Add(footer);
            if (initialRules != null) foreach (var rule in initialRules) AddRow(rule);
            if (rows.Count == 0) AddRow(EmptyRule());
            RefreshPresets(null);
            SetMode(); ClearBrowserResults();
            debounce.Tick += (s, e) => { debounce.Stop(); Recalculate(); };
            Closed += (s, e) => { debounce.Stop(); savedSearchTimer.Stop(); };
            PreviewKeyDown += (s, e) => {
                if (HandleSavedFilterUndoShortcut(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement is TextBoxBase))
                    e.Handled = true;
            };
            scope.SelectionChanged += (s, e) => {
                if (updating) return;
                InRevit(() => {
                try
                {
                    var updatedRecords = collect(CurrentViewOnly);
                    this.records = updatedRecords;
                    activeScopeCurrentView = CurrentViewOnly;
                    if (editing) ResetRows();
                    else
                    {
                        var chosen = ChosenPreset();
                        if (chosen == null) ClearBrowserResults();
                        else LoadPresetForScope(chosen, hasRun, updatedRecords);
                    }
                }
                catch (Exception ex)
                {
                    updating = true; scope.SelectedIndex = activeScopeCurrentView ? 1 : 0; updating = false;
                    Fail("Unable to read this scope; the previous scope is retained. " + ex.Message);
                }
                });
            };
            Loaded += (s, e) => Recalculate();
        }

        static Button ToolButton(string name)
        { return RevitButtonLayout.Center(new Button { Content = name, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) }); }

        static ImageSource PlusIcon()
        {
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 12, 12))));
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(198, 90, 17)), 1.6) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M6,1 L6,11 M1,6 L11,6")));
            var image = new DrawingImage(drawing); image.Freeze(); return image;
        }

        static ImageSource InfoIcon()
        {
            var drawing = new DrawingGroup(); var orange = new SolidColorBrush(Color.FromRgb(198, 90, 17)); var pen = new Pen(orange, 1.4);
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0,0,16,16))));
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(8,8),6.5,6.5)));
            drawing.Children.Add(new GeometryDrawing(orange, null, new EllipseGeometry(new Point(8,5),0.8,0.8)));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M8,7.5 L8,11.5")));
            var image = new DrawingImage(drawing); image.Freeze(); return image;
        }

        SelectionPreset ChosenPreset()
        {
            var chosen = savedFilters.SelectedItem as SelectionPreset;
            return chosen != null && savedFilters.Text == chosen.Name ? chosen : null;
        }

        void UpdateSavedActions()
        {
            bool chosen = ChosenPreset() != null && String.IsNullOrEmpty(presetError);
            loadFilter.IsEnabled = editFilter.IsEnabled = deleteFilter.IsEnabled = chosen;
            savedFilters.SetEditableForeground(chosen ? filterNameBrush : savedFilters.Foreground);
            undoFilterDelete.IsEnabled = deletedPresets.Count > 0;
        }

        void SetMode()
        {
            bodyLeftColumn.Width = toolbarLeftColumn.Width = new GridLength(editing ? 54 : 1, GridUnitType.Star);
            bodyRightColumn.Width = toolbarRightColumn.Width = new GridLength(editing ? 46 : 1.65, GridUnitType.Star);
            scope.Width = editing ? EditorScopeWidth : Double.NaN;
            scope.HorizontalAlignment = editing ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            pageTitle.Text = !editing ? "Elements" : editingPresetName == null ? "New Filter" : "Edit Filter: ";
            if (editing && editingPresetName != null)
                pageTitle.Inlines.Add(new Run(editingPresetName) { Foreground = filterNameBrush });
            SetEditorActionContent(saveFilter, editingPresetName == null ? "Create Filter" : "Update Filter",
                editingPresetName == null ? CreateFilterGlyph : UpdateFilterGlyph);
            instructions.Text = editing ? "Choose a Category, then add Properties filters from top to bottom."
                : "Choose a saved filter to review or run, or create a new filter. Available shows the results before Select.";
            editorView.Visibility = editorActions.Visibility = saveFilter.Visibility = resetButton.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            previewView.Visibility = savedFilterBar.Visibility = savedActions.Visibility = createFilter.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
            backToSaved.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            ShowSavedFilterHints(false);
        }

        // Constrain only the scrollable form. Keep the results grid measured to a
        // finite viewport even when a filter matches thousands of model elements.
        sealed class FilterViewport : ScrollViewer
        {
            readonly Grid form;
            internal FilterViewport(Grid form)
            {
                this.form = form;
                Content = form;
                HorizontalScrollBarVisibility = VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                Focusable = false;
            }

            protected override Size MeasureOverride(Size available)
            {
                const double formWidth = 980, formHeight = 370;
                double width = double.IsInfinity(available.Width) ? formWidth : available.Width;
                double height = double.IsInfinity(available.Height) ? formHeight : available.Height;
                bool horizontal = width < formWidth;
                bool vertical = height - (horizontal ? SystemParameters.HorizontalScrollBarHeight : 0) < formHeight;
                if (vertical) width -= SystemParameters.VerticalScrollBarWidth;
                if (width < formWidth) height -= SystemParameters.HorizontalScrollBarHeight;
                form.Width = Math.Max(formWidth, width);
                form.Height = Math.Max(formHeight, height);
                return base.MeasureOverride(available);
            }
        }

        internal string SelectedPreviewId
        {
            get { var row = availableList.SelectedItem as AvailableRow; return row == null ? null : row.ElementId; }
        }

        internal void ShowProperties(string name, IList<InstanceProperty> properties)
        {
            propertyPanel.Visibility = properties == null ? Visibility.Collapsed : Visibility.Visible;
            propertyPanel.Header = name == null ? "" : "Properties · " + name;
            var view = properties == null ? null : new ListCollectionView(properties.ToList());
            if (view != null) view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            propertyList.ItemsSource = view;
        }

        internal void PreviewFailed(Exception error)
        {
            trackingError.Text = "Unable to show the selected element. " + error.Message;
            trackingError.Visibility = Visibility.Visible;
        }

        IList<SelectionField> AvailableFields(IList<SelectionRecord> current, FilterRow row, HashSet<string> used)
        {
            var candidates = getFields(current);
            var otherKeys = new HashSet<string>(rows.Where(other => other != row)
                .Select(other => other.Rule.FieldKey).Where(key => key != null), StringComparer.Ordinal);
            var reserved = new HashSet<string>(candidates.Where(field => otherKeys.Contains(field.Key))
                .Select(field => field.FilterKey), StringComparer.Ordinal);
            return candidates.Where(field => field.Key != "type" && !field.Key.StartsWith("type:", StringComparison.Ordinal)
                    && !used.Contains(field.FilterKey) && !(used.Contains("family") && field.Key == "category")
                    && (field.Key == row.Rule.FieldKey || !reserved.Contains(field.FilterKey)))
                .GroupBy(field => field.FilterKey, StringComparer.Ordinal)
                .Select(group => group.FirstOrDefault(field => field.Key == row.Rule.FieldKey) ?? group.First()).ToList();
        }

        void TrackAvailableSelection()
        {
            trackingError.Visibility = Visibility.Collapsed;
            var row = availableList.SelectedItem as AvailableRow;
            var focusElement = FocusElementRequested;
            if (updating || row == null || focusElement == null || String.IsNullOrEmpty(row.ElementId) ||
                row.ElementId.StartsWith("category:", StringComparison.Ordinal)) return;
            InRevit(() => {
                if (!ReferenceEquals(availableList.SelectedItem, row)) return;
                try { focusElement(row.ElementId); }
                catch (Exception ex) { PreviewFailed(ex); }
            });
        }

        internal void ShowEditor()
        {
            editing = true; hasRun = false; SetMode(); Recalculate();
        }

        void EditChosenPreset()
        {
            var chosen = ChosenPreset();
            if (chosen == null || !LoadPreset(chosen, false)) return;
            editingPresetName = chosen.Name;
            ShowEditor();
        }

        internal void BeginCreateFilter()
        {
            editingPresetName = null; editing = true; hasRun = false; SetMode(); ResetRows(SelectedCategory == null ? null : SelectedCategory());
        }

        internal void ShowBrowser()
        {
            editingPresetName = null; editing = false; hasRun = false; SetMode(); UpdateSavedActions();
            var chosen = ChosenPreset();
            if (chosen != null) PreviewPreset(chosen); else ClearBrowserResults();
        }

        void ClearBrowserResults()
        {
            if (editing) return;
            hasRun = false; ready = false; rulesComplete = false; SelectedRecords = null; select.IsEnabled = false;
            availableCount.Text = "Available: -"; availableStep.Text = "Click Run to find matching elements."; availableList.ItemsSource = null;
            previewTitle.Text = "Saved filters";
            previewTitle.ClearValue(TextBlock.ForegroundProperty);
            ShowSavedFilterHints(true);
            SetPreviewHint("");
            previewRules.ItemsSource = null;
            status.Text = presetError ?? "Choose a saved filter or click + New Filter.";
            status.Foreground = presetError == null ? Brushes.DimGray : Brushes.Firebrick;
        }

        void PreviewPreset(SelectionPreset preset)
        {
            InRevit(() => { if (ChosenPreset() == preset) LoadPreset(preset, false); });
        }

        void ShowSavedFilterHints(bool noSelection)
        {
            bool showHint = noSelection && presetStore != null && presetError == null;
            emptySavedFiltersNotice.Visibility = showHint && allPresets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            savedFilterChoiceHint.Visibility = showHint && allPresets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetPreviewHint(string text)
        {
            previewHint.Text = text;
            previewHint.Visibility = String.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        void UpdateSavedPreview(SelectionPreset preset)
        {
            previewTitle.Text = preset.Name;
            previewTitle.Foreground = filterNameBrush;
            ShowSavedFilterHints(false);
            string scopeName = CurrentViewOnly ? "Current view" : "Entire project";
            string runHint = hasRun ? "" : " Run to see results.";
            SetPreviewHint(scopeName + " | " + preset.Rules.Count + " conditions." + runHint + " Edit or double-click a condition to modify this filter.");
            previewRules.ItemsSource = preset.Rules.Select((rule, index) => {
                var row = index < rows.Count ? rows[index] : null;
                var displayValue = row != null && row.Field != null ? row.ValueText : null;
                return new PresetPreviewRow { Number = index + 1,
                    Property = row != null && row.Field != null ? row.Field.Label : rule.FieldLabel ?? rule.FieldKey + " (unavailable)",
                    Comparison = row != null && row.Field != null && row.Field.Kind == SelectionFieldKind.Choice ? "" : new ComparisonItem((SelectionComparison)rule.Comparison).ToString(),
                    HasComparison = row != null && row.Field != null ? row.Field.Kind != SelectionFieldKind.Choice : rule.ChoiceKey == null && rule.FieldKey != "category" && rule.FieldKey != "family" && rule.FieldKey != "class" && rule.FieldKey != "level",
                    Value = !String.IsNullOrEmpty(displayValue) ? displayValue : rule.ValueLabel ?? rule.Text ?? rule.ChoiceKey ?? (rule.Number.HasValue ? rule.Number.Value.ToString(System.Globalization.CultureInfo.CurrentCulture) : "") };
            }).ToList();
        }

        internal bool DeletePreset(SelectionPreset preset)
        {
            if (preset == null || presetStore == null || preset.ContextId != presetContext) return false;
            try
            {
                deletedPresets.Push(presetStore.Delete(presetContext, preset.Name));
                undoFilterDelete.IsEnabled = true;
                RefreshPresets(null); ClearBrowserResults();
                return true;
            }
            catch (Exception ex) { status.Text = "Unable to delete saved filter: " + ex.Message; status.Foreground = Brushes.Firebrick; return false; }
        }

        internal bool HandleSavedFilterUndoShortcut(Key key, ModifierKeys modifiers, bool textEditing)
        {
            if (editing || deletedPresets.Count == 0 || textEditing || key != Key.Z || modifiers != ModifierKeys.Control)
                return false;
            UndoSavedFilterDelete();
            return true;
        }

        void UndoSavedFilterDelete()
        {
            if (editing || deletedPresets.Count == 0) return;
            var preset = deletedPresets.Peek();
            try { presetStore.Save(preset); }
            catch (Exception ex)
            {
                status.Text = "Unable to restore saved filter \"" + preset.Name + "\". " + ex.Message;
                status.Foreground = Brushes.Firebrick;
                return;
            }
            deletedPresets.Pop();
            undoFilterDelete.IsEnabled = deletedPresets.Count > 0;
            RefreshPresets(preset.Name);
            ShowBrowser();
        }

        void ShowDeletePreset()
        {
            var chosen = ChosenPreset(); if (chosen == null) return;
            var dialog = new Window { Title = "bimTD - Elements", Owner = this, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, FontSize = FontSize, Background = Background };
            var body = new StackPanel { Margin = new Thickness(18) }; dialog.Content = body;
            body.Children.Add(new TextBlock { Text = "Delete saved filter?", FontSize = 17, FontWeight = FontWeights.SemiBold });
            body.Children.Add(new TextBlock { Text = chosen.Name, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 8) });
            body.Children.Add(new TextBlock { Text = "Only this saved filter is removed. Model elements are not changed.", TextWrapping = TextWrapping.Wrap });
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(0, 8, 0, 0) }; body.Children.Add(error);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var confirm = ToolButton("Delete"); confirm.Background = new SolidColorBrush(Color.FromRgb(242, 184, 141)); confirm.Foreground = Brushes.Black;
            confirm.Click += (s, e) => { if (DeletePreset(chosen)) dialog.DialogResult = true; else error.Text = status.Text; };
            var cancel = ToolButton("Cancel"); cancel.IsCancel = true; cancel.IsDefault = true;
            buttons.Children.Add(confirm); buttons.Children.Add(cancel); body.Children.Add(buttons);
            if (dialog.ShowDialog() == true) undoFilterDelete.Focus();
        }

        static void SetActionIcon(Button button, string label, string path)
        {
            var orange = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 28, 28))));
            drawing.Children.Add(new GeometryDrawing(label == "Run" ? orange : null,
                new Pen(orange, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(path)));
            var icon = new DrawingImage(drawing); icon.Freeze();
            var image = new Image { Source = icon, Width = 24, Height = 24 };
            var style = new Style(typeof(Image));
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(OpacityProperty, 0.35)); style.Triggers.Add(disabled); image.Style = style;
            button.Content = image; button.Width = button.MinWidth = 34; button.Height = BrowserControlHeight;
            button.Padding = new Thickness(3); button.Margin = new Thickness(0);
            button.ToolTip = label + " saved filter";
            ToolTipService.SetShowOnDisabled(button, true);
            System.Windows.Automation.AutomationProperties.SetName(button, label);
        }

        static void SetEditorActionContent(Button button, string label, string glyph)
        {
            var drawing = new DrawingGroup();
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(198, 90, 17)), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(glyph)));
            var icon = new DrawingImage(drawing); icon.Freeze();
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new Image { Source = icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            button.Content = content;
            System.Windows.Automation.AutomationProperties.SetName(button, label);
        }

        void RefreshPresets(string selectedName)
        {
            loadFilter.IsEnabled = false;
            if (presetStore == null || String.IsNullOrEmpty(presetContext))
            { saveFilter.IsEnabled = false; savedFilters.IsEnabled = false; editFilter.IsEnabled = deleteFilter.IsEnabled = false; return; }
            try
            {
                allPresets = presetStore.Load(presetContext);
                presetError = null;
                savedSearchTimer.Stop(); updatingSavedFilters = true;
                try {
                    savedFilters.SetSource((IList)allPresets); savedFilters.IsEnabled = allPresets.Count > 0;
                    var chosen = allPresets.FirstOrDefault(p => p.Name == selectedName);
                    savedFilters.SelectedItem = chosen; savedFilters.Text = chosen == null ? "" : chosen.Name;
                    loadFilter.IsEnabled = chosen != null;
                }
                finally { updatingSavedFilters = false; }
                UpdateSavedActions();
            }
            catch (Exception ex) { presetError = "Unable to read saved filters: " + ex.Message; status.Text = presetError; status.Foreground = Brushes.Firebrick; savedFilters.IsEnabled = false; loadFilter.IsEnabled = editFilter.IsEnabled = deleteFilter.IsEnabled = false; }
        }

        void FilterSavedPresets()
        {
            savedSearchTimer.Stop();
            var query = savedFilters.Text ?? "";
            var chosen = savedFilters.SelectedItem as SelectionPreset;
            if (chosen != null && query != chosen.Name) chosen = null;
            updatingSavedFilters = true;
            try {
                savedFilters.FilterItems(item => ((SelectionPreset)item).Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0, chosen);
                loadFilter.IsEnabled = chosen != null;
            }
            finally { updatingSavedFilters = false; }
            UpdateSavedActions();
        }

        void ClearSavedSearch()
        {
            savedSearchTimer.Stop(); updatingSavedFilters = true;
            try { savedFilters.FilterItems(null, null); savedFilters.SelectedItem = null; savedFilters.Text = ""; savedFilters.IsDropDownOpen = false; loadFilter.IsEnabled = false; }
            finally { updatingSavedFilters = false; }
            UpdateSavedActions();
        }

        internal bool SavePreset(string name)
        {
            Recalculate();
            if (!rulesComplete || presetStore == null || String.IsNullOrEmpty(presetContext)) return false;
            try
            {
                var preset = new SelectionPreset { Name = editingPresetName ?? name, ContextId = presetContext, CurrentViewOnly = CurrentViewOnly,
                    Rules = rows.Select(row => new SelectionPresetRule { FieldKey = row.Rule.FieldKey, ChoiceKey = row.Rule.ChoiceKey,
                        Text = row.Rule.Text, Number = row.Field != null && row.Field.Kind == SelectionFieldKind.Number ? row.Rule.Number : null,
                        Comparison = (int)row.Rule.Comparison, FieldLabel = row.Field == null ? null : row.Field.Label, ValueLabel = row.ValueText }).ToList() };
                if (editingPresetName == null) presetStore.Save(preset);
                else presetStore.Update(preset);
                RefreshPresets(preset.Name.Trim());
                return true;
            }
            catch (Exception ex) { status.Foreground = Brushes.Firebrick; status.Text = "Unable to save filter: " + ex.Message; return false; }
        }

        internal bool LoadPreset(SelectionPreset preset, bool run = true)
        {
            return LoadPresetForScope(preset, run, null);
        }

        bool LoadPresetForScope(SelectionPreset preset, bool run, IList<SelectionRecord> scopeRecords)
        {
            if (preset == null || preset.ContextId != presetContext) return false;
            try
            {
                var updatedRecords = scopeRecords ?? collect(CurrentViewOnly);
                var restored = preset.Rules.Select(item => new SelectionRule { FieldKey = item.FieldKey, ChoiceKey = item.ChoiceKey,
                    Comparison = (SelectionComparison)item.Comparison, Number = item.Number, Text = item.Text }).ToList();
                debounce.Stop(); updating = true;
                try
                {
                    records = updatedRecords;
                    rows.Clear(); rowPanel.Children.Clear();
                    foreach (var rule in restored)
                    {
                        AddRow(rule);
                        rows[rows.Count - 1].UseStoredNumber = rule.Number.HasValue;
                        rows[rows.Count - 1].NeedsSavedFormat = rule.Number.HasValue;
                    }
                }
                finally { updating = false; }
                hasRun = run; Recalculate();
                if (!editing) UpdateSavedPreview(preset);
                if (!rulesComplete) status.Text = "Loaded filter: " + preset.Name + ". Review unavailable or incomplete conditions. " + status.Text;
                else status.Text = !editing && !run ? "Review the saved conditions, then click Run for results." : "Loaded filter: " + preset.Name + ". Review the results, then click Select.";
                return true;
            }
            catch (Exception ex) {
                hasRun = false;
                if (!editing) { previewTitle.Text = preset.Name; previewTitle.Foreground = filterNameBrush; ShowSavedFilterHints(false); SetPreviewHint("Unable to preview this saved filter."); previewRules.ItemsSource = null; }
                Fail("Unable to load filter: " + ex.Message); return false;
            }
        }

        void ShowCreateFilterDialog()
        {
            Recalculate(); if (!rulesComplete || presetStore == null) return;
            var dialog = new Window { Title = "bimTD - Elements", Owner = this, Width = 420, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FontFamily = FontFamily, FontSize = FontSize, Background = Background };
            var body = new StackPanel { Margin = new Thickness(18) };
            body.Children.Add(new TextBlock { Text = "Filter name", Margin = new Thickness(0, 0, 0, 6) });
            var name = new TextBox { MinWidth = 300, Padding = new Thickness(5), MaxLength = 80 };
            body.Children.Add(name);
            var error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) }; body.Children.Add(error);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var save = ToolButton("Create Filter"); save.IsDefault = true;
            SetEditorActionContent(save, "Create Filter", CreateFilterGlyph);
            save.Click += (s, e) => { if (SavePreset(name.Text)) dialog.DialogResult = true; else error.Text = status.Text; };
            var cancel = ToolButton("Cancel"); cancel.IsCancel = true;
            actions.Children.Add(save); actions.Children.Add(cancel); body.Children.Add(actions); dialog.Content = body;
            dialog.Loaded += (s, e) => name.Focus();
            if (dialog.ShowDialog() == true) ShowBrowser();
        }

        void ResetRows(SelectionRule initial = null)
        {
            debounce.Stop(); hasRun = false; updating = true;
            try
            {
                rows.Clear(); rowPanel.Children.Clear(); AddRow(initial ?? EmptyRule());
                if (editingPresetName == null) ClearSavedSearch();
            }
            finally { updating = false; }
            Recalculate();
        }

        SelectionRule EmptyRule()
        { return new SelectionRule { FieldKey = collectCategory == null ? null : "category" }; }

        void AddRow(SelectionRule rule)
        {
            var row = new FilterRow(this, rule); rows.Add(row); rowPanel.Children.Add(row.Root);
        }

        void Changed(bool delayed)
        {
            if (updating) return;
            ready = false; select.IsEnabled = false; addRow.IsEnabled = false;
            rulesComplete = false; saveFilter.IsEnabled = false;
            SelectedRecords = null;
            availableCount.Text = "Available: ..."; availableStep.Text = "Updating filters..."; availableList.ItemsSource = null;
            debounce.Stop();
            if (delayed) { status.Text = "Updating filters..."; debounce.Start(); }
            else Recalculate();
        }

        internal void Fail(string error)
        {
            ready = false; SelectedRecords = null; select.IsEnabled = false;
            rulesComplete = false; saveFilter.IsEnabled = false;
            availableCount.Text = "Available: -"; availableStep.Text = "Results unavailable."; availableList.ItemsSource = null;
            addRow.IsEnabled = false;
            status.Text = error; status.Foreground = Brushes.Firebrick;
        }

        void Recalculate()
        {
            if (!updating) InRevit(Evaluate);
        }

        internal void RefreshModel()
        {
            records = collect(CurrentViewOnly);
            Recalculate();
        }

        void Evaluate()
        {
            if (updating) return;
            if (!editing && !hasRun && ChosenPreset() == null) { debounce.Stop(); ClearBrowserResults(); return; }
            debounce.Stop(); updating = true;
            try
            {
                IList<SelectionRecord> current = records;
                bool valid = true, invalidValue = false; string firstError = null; int completed = 0;
                var used = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i]; row.Number.Text = (i + 1).ToString();
                    if (i > 0 && completed > 0 && current.Count == 0)
                    {
                        row.Root.IsEnabled = false;
                        row.Refresh(current, new List<SelectionField>());
                        row.Hint.Text = "No matching elements. Change a filter above to continue.";
                        if (editing)
                        {
                            valid = false;
                            firstError = row.Hint.Text;
                        }
                        continue;
                    }
                    row.Root.IsEnabled = valid;
                    if (!valid)
                    {
                        row.Hint.Text = "Complete the row above first."; continue;
                    }
                    var fields = collectCategory != null && i == 0
                        ? new List<SelectionField> { new SelectionField { Key = "category", Label = "Category", Kind = SelectionFieldKind.Choice } }
                        : AvailableFields(current, row, used);
                    if (row.NeedsSavedFormat && row.Rule.Number.HasValue)
                    {
                        var savedField = fields.FirstOrDefault(field => field.Key == row.Rule.FieldKey);
                        if (savedField != null && savedField.Kind == SelectionFieldKind.Number && formatSavedNumber != null)
                            row.Rule.Text = formatSavedNumber(savedField, row.Rule.Number.Value);
                        row.NeedsSavedFormat = false;
                    }
                    row.Refresh(current, fields);
                    string error = null;
                    if (row.Field != null && row.Field.Kind == SelectionFieldKind.Number &&
                        !row.UseStoredNumber &&
                        row.Rule.Comparison != SelectionComparison.IsEmpty && row.Rule.Comparison != SelectionComparison.HasValue)
                    {
                        double number;
                        if (!parseNumber(row.Field, row.Rule.Text ?? "", out number, out error)) row.Rule.Number = null;
                        else row.Rule.Number = number;
                    }
                    error = error ?? SelectionFilter.Validate(row.Field, row.Rule);
                    if (error != null)
                    {
                        valid = false;
                        invalidValue = row.Field != null;
                        firstError = "Row " + (i + 1) + ": " + error;
                        row.Hint.Text = error; continue;
                    }
                    if (collectCategory != null && i == 0)
                    {
                        current = collectCategory(CurrentViewOnly, row.Rule.ChoiceKey);
                    }
                    else
                    {
                        current = SelectionFilter.Apply(current, row.Field, row.Rule);
                    }
                    used.Add(row.Field.FilterKey);
                    row.Hint.Text = row.Field.UnitHint ?? ""; completed++;
                }
                if (collectCategory != null && completed == 0) current = new List<SelectionRecord>();
                availableCount.Text = collectCategory != null && completed == 0 ? "Available: -" : "Available: " + current.Count.ToString("N0");
                bool noMatches = completed > 0 && current.Count == 0;
                addRow.IsEnabled = !noMatches && !invalidValue;
                addRow.Visibility = noMatches ? Visibility.Collapsed : Visibility.Visible;
                noElementsIcon.Visibility = noMatches ? Visibility.Visible : Visibility.Collapsed;
                addHint.Text = noMatches ? "Cannot add a filter because there are no matching elements." : "Add filter";
                availableStep.Text = completed == 0 ? (collectCategory == null ? "Complete the first filter." : "Choose a Category to read its elements.")
                    : "After filter " + completed + (valid ? "." : ". Complete the next filter to continue.");
                availableList.ItemsSource = current.Select((record, index) => new AvailableRow {
                    Number = index + 1, Content = record.Label, ElementId = record.Id }).ToList();
                ready = valid && rows.Count > 0 && current.Count > 0;
                rulesComplete = valid && rows.Count > 0;
                saveFilter.IsEnabled = editing && rulesComplete && presetStore != null && !String.IsNullOrEmpty(presetContext);
                SelectedRecords = valid ? current : null; select.IsEnabled = ready;
                status.Text = valid ? current.Count.ToString("N0") + " matching elements. All rows apply from top to bottom." : firstError ?? "";
                var warning = warnings == null ? null : warnings();
                if (!String.IsNullOrEmpty(warning)) status.Text = String.IsNullOrEmpty(status.Text) ? warning : status.Text + "\n" + warning;
                status.Foreground = !valid && !String.IsNullOrEmpty(status.Text) ? Brushes.Firebrick : Brushes.DarkSlateGray;
                if (!editing && !hasRun)
                {
                    ready = false; SelectedRecords = null; select.IsEnabled = false;
                    availableCount.Text = "Available: -"; availableStep.Text = "Click Run to find matching elements."; availableList.ItemsSource = null;
                    if (ChosenPreset() == null) { status.Text = presetError ?? "Choose a saved filter or click + New Filter."; status.Foreground = presetError == null ? Brushes.DimGray : Brushes.Firebrick; }
                }
            }
            catch (Exception ex) { Fail("Unable to evaluate filters: " + ex.Message); }
            finally { updating = false; }
        }

        // Filtering must not use ComboBox text/selection assignment as a refresh mechanism.
        // WPF also selects all editable text while opening a focused dropdown.
        sealed class SearchComboBox : ComboBox
        {
            ListCollectionView view;
            int editVersion;
            bool preserving;
            bool popupRestorePending;
            Brush editableForeground;

            public SearchComboBox()
            {
                IsEditable = true; IsTextSearchEnabled = false; StaysOpenOnEdit = true;
                IsSynchronizedWithCurrentItem = false;
                PreviewKeyDown += (s, e) => editVersion++;
                PreviewMouseDown += (s, e) => editVersion++;
                LostKeyboardFocus += (s, e) => editVersion++;
                SelectionChanged += (s, e) => { if (!preserving) editVersion++; };
                AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((s, e) => { if (!preserving) editVersion++; }));
            }

            TextBox Editable { get { return Template == null ? null : Template.FindName("PART_EditableTextBox", this) as TextBox; } }

            public override void OnApplyTemplate()
            {
                base.OnApplyTemplate();
                var input = Editable;
                if (input != null && ReadLocalValue(VerticalContentAlignmentProperty) != DependencyProperty.UnsetValue)
                    input.SetCurrentValue(VerticalContentAlignmentProperty, VerticalContentAlignment);
                if (editableForeground != null) SetEditableForeground(editableForeground);
            }

            public void SetEditableForeground(Brush foreground)
            {
                editableForeground = foreground;
                var input = Editable;
                if (input != null) input.Foreground = foreground;
            }

            protected override void OnSelectionChanged(SelectionChangedEventArgs e)
            {
                base.OnSelectionChanged(e);
                if (e.AddedItems.Count > 0) ClearAutomaticSelection();
            }

            protected override void OnDropDownClosed(EventArgs e)
            {
                base.OnDropDownClosed(e);
                // An already-selected item can be chosen again without a SelectionChanged event.
                if (SelectedItem != null) ClearAutomaticSelection();
            }

            void ClearAutomaticSelection()
            {
                if (preserving) return;
                var input = Editable;
                // WPF selects the entire editable text when it applies an item or restores focus.
                if (input != null && input.SelectionLength > 0 && input.SelectionLength == input.Text.Length)
                    input.Select(input.Text.Length, 0);
            }

            public void SetSource(IList source)
            {
                PreserveEdit(delegate { view = new ListCollectionView(source); ItemsSource = view; }, false);
            }

            public void FilterItems(Predicate<object> filter, object selected)
            {
                if (view == null) return;
                if (selected != null) {
                    editVersion++; popupRestorePending = false;
                    RefreshMatches(filter);
                    if (!object.ReferenceEquals(SelectedItem, selected)) SelectedItem = selected;
                    return;
                }
                PreserveEdit(delegate {
                    if (SelectedItem != null) SelectedItem = null;
                    RefreshMatches(filter);
                }, true);
            }

            void RefreshMatches(Predicate<object> filter)
            {
                // WPF resets editable selection on collection refresh, even with identical results.
                var matches = view.SourceCollection.Cast<object>().Where(item => filter == null || filter(item)).ToArray();
                if (!view.Cast<object>().SequenceEqual(matches)) view.Filter = filter;
            }

            void PreserveEdit(Action update, bool showMatches)
            {
                var input = Editable;
                string text = input == null ? Text : input.Text;
                int start = input == null ? 0 : input.SelectionStart;
                int length = input == null ? 0 : input.SelectionLength;
                int version = ++editVersion;
                bool opened = false;
                preserving = true;
                try {
                    update();
                    if (Text != text) Text = text;
                    if (showMatches && input != null && input.IsKeyboardFocused && IsVisible && PresentationSource.FromVisual(this) != null) {
                        bool open = !String.IsNullOrWhiteSpace(text) && Items.Count > 0;
                        opened = open && !IsDropDownOpen;
                        if (IsDropDownOpen != open) IsDropDownOpen = open;
                    }
                    RestoreSelection(input, start, length);
                }
                finally { preserving = false; }
                popupRestorePending = popupRestorePending || opened || (input != null && input.IsKeyboardFocused);
                if (!popupRestorePending) return;
                // Run after WPF's queued popup/focus work, but never over a newer user edit.
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                    if (version != editVersion) return;
                    popupRestorePending = false;
                    if (input == null || Editable != input || input.Text != text || !input.IsKeyboardFocused) return;
                    RestoreSelection(input, start, length);
                }));
            }

            static void RestoreSelection(TextBox input, int start, int length)
            {
                if (input == null) return;
                start = Math.Min(start, input.Text.Length);
                length = Math.Min(length, input.Text.Length - start);
                if (input.SelectionStart != start || input.SelectionLength != length) input.Select(start, length);
            }
        }

        sealed class FilterRow
        {
            public string ValueText { get { return Field != null && Field.Kind == SelectionFieldKind.Choice && choices != null ? choices.Text : Rule.Text ?? ""; } }
            readonly SelectionWindow window;
            readonly Grid grid = new Grid();
            readonly ComboBox property = new ComboBox { MinWidth = 180, IsTextSearchEnabled = true,
                VerticalContentAlignment = VerticalAlignment.Center };
            readonly ComboBox comparison = new ComboBox { MinWidth = 115, VerticalContentAlignment = VerticalAlignment.Center };
            readonly ContentControl editor = new ContentControl();
            SearchComboBox choices;
            IList<SelectionValue> choiceValues;
            TextBox input;
            string editorKey;
            public readonly SelectionRule Rule;
            public SelectionField Field;
            public bool UseStoredNumber;
            public bool NeedsSavedFormat;
            public readonly Border Root;
            public readonly TextBlock Number = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray };
            public readonly TextBlock Hint = new TextBlock { FontSize = 11, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

            public FilterRow(SelectionWindow window, SelectionRule rule)
            {
                this.window = window; Rule = rule;
                Root = new Border { Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(220, 223, 227)),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 8), Child = grid };
                foreach (var width in new[] { new GridLength(28), new GridLength(FilterPropertyWidth), GridLength.Auto,
                    new GridLength(1, GridUnitType.Star), new GridLength(30) })
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Put(Number, 0); Put(property, 1); Put(comparison, 2); Put(editor, 3);
                property.Margin = new Thickness(0, 0, 8, 0); editor.Margin = new Thickness(0, 0, 8, 0);
                var remove = RevitButtonLayout.Center(new Button { Content = "\u00d7", ToolTip = "Remove row", Margin = new Thickness(8, 0, 0, 0) });
                remove.Click += (s, e) => { window.rows.Remove(this); window.rowPanel.Children.Remove(Root); if (window.rows.Count == 0) window.AddRow(window.EmptyRule()); window.Recalculate(); };
                Put(remove, 4); Grid.SetColumn(Hint, 1); Grid.SetRow(Hint, 1); Grid.SetColumnSpan(Hint, 3); grid.Children.Add(Hint);
                property.SelectionChanged += (s, e) => {
                    if (window.updating) return;
                    Field = property.SelectedItem as SelectionField;
                    Rule.FieldKey = Field == null ? null : Field.Key;
                    Rule.ChoiceKey = null; Rule.Text = null; Rule.Number = null;
                    UseStoredNumber = false;
                    Rule.Comparison = Field != null && Field.Kind == SelectionFieldKind.Text ? SelectionComparison.Contains : SelectionComparison.Equal;
                    editorKey = null; window.Changed(false);
                };
                comparison.SelectionChanged += (s, e) => {
                    if (window.updating || comparison.SelectedItem == null) return;
                    Rule.Comparison = ((ComparisonItem)comparison.SelectedItem).Value;
                    editor.IsEnabled = Rule.Comparison != SelectionComparison.IsEmpty && Rule.Comparison != SelectionComparison.HasValue;
                    window.Changed(false);
                };
            }

            void Put(UIElement element, int column) { Grid.SetColumn(element, column); grid.Children.Add(element); }

            public void Refresh(IList<SelectionRecord> candidates, IList<SelectionField> fields)
            {
                Field = fields.FirstOrDefault(f => f.Key == Rule.FieldKey);
                property.ItemsSource = fields; property.SelectedItem = Field;
                property.ToolTip = Field == null ? "Choose any property" : Field.Label;
                if (Field == null)
                {
                    Rule.FieldKey = null; Rule.ChoiceKey = null; Rule.Number = null;
                    comparison.Visibility = Visibility.Collapsed; editor.Content = null; editorKey = null; return;
                }
                bool isChoice = Field.Kind == SelectionFieldKind.Choice;
                comparison.Visibility = isChoice ? Visibility.Collapsed : Visibility.Visible;
                comparison.Margin = isChoice ? new Thickness(0) : new Thickness(0, 0, 8, 0);
                if (editorKey != Field.Key)
                {
                    editorKey = Field.Key;
                    if (isChoice)
                    {
                        choiceValues = null;
                        choices = new SearchComboBox { MinWidth = 130,
                            VerticalContentAlignment = VerticalAlignment.Center,
                            MaxDropDownHeight = 300, ToolTip = "Type a keyword to search the available values, then choose a result." };
                        choices.SelectionChanged += (s, e) => {
                            if (window.updating) return;
                            var selected = choices.SelectedItem as SelectionValue;
                            Rule.ChoiceKey = selected == null ? null : selected.Key; window.Changed(true);
                        };
                        choices.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((s, e) => {
                            if (window.updating) return;
                            var selected = choices.SelectedItem as SelectionValue;
                            var editable = e.OriginalSource as TextBox;
                            var typedText = editable == null ? choices.Text : editable.Text;
                            if (selected == null || typedText != selected.Text) Rule.ChoiceKey = null;
                            window.Changed(true);
                        }));
                        editor.Content = choices;
                    }
                    else
                    {
                        input = new TextBox { Text = Rule.Text ?? "", MinWidth = 130, Padding = new Thickness(4, 2, 4, 2),
                            VerticalContentAlignment = VerticalAlignment.Center,
                            ToolTip = Field.Kind == SelectionFieldKind.Text ? (Field.Key == "element-id" ? "Enter digits." : "Enter text.")
                                : Field.IsInteger ? "Enter a whole number."
                                : String.IsNullOrEmpty(Field.UnitHint) ? "Enter a number." : "Enter a number in " + Field.UnitHint + " or a compatible unit." };
                        input.TextChanged += (s, e) => { if (Rule.Text != input.Text) UseStoredNumber = false; Rule.Text = input.Text; window.Changed(true); };
                        editor.Content = input;
                        var options = Field.Kind == SelectionFieldKind.Number
                            ? new[] { SelectionComparison.Equal, SelectionComparison.NotEqual, SelectionComparison.Greater, SelectionComparison.GreaterOrEqual, SelectionComparison.Less, SelectionComparison.LessOrEqual, SelectionComparison.IsEmpty, SelectionComparison.HasValue }
                            : new[] { SelectionComparison.Contains, SelectionComparison.Equal, SelectionComparison.NotEqual, SelectionComparison.DoesNotContain, SelectionComparison.StartsWith, SelectionComparison.EndsWith, SelectionComparison.IsEmpty, SelectionComparison.HasValue };
                        comparison.ItemsSource = options.Select(o => new ComparisonItem(o)).ToList();
                        comparison.SelectedItem = ((IEnumerable<ComparisonItem>)comparison.ItemsSource).FirstOrDefault(o => o.Value == Rule.Comparison);
                        if (comparison.SelectedItem == null) { comparison.SelectedIndex = 0; Rule.Comparison = options[0]; }
                    }
                }
                if (isChoice)
                {
                    Rule.Comparison = SelectionComparison.Equal;
                    var values = SelectionFilter.Choices(candidates, Field);
                    var typed = choices.Text;
                    if (choiceValues == null || !choiceValues.Select(v => v.Key + "\0" + v.Text).SequenceEqual(values.Select(v => v.Key + "\0" + v.Text))) {
                        choiceValues = values; choices.SetSource((IList)values);
                    }
                    var selected = choiceValues.FirstOrDefault(v => v.Key == Rule.ChoiceKey);
                    if (selected == null && !String.IsNullOrEmpty(Rule.ChoiceKey)) { typed = ""; choices.Text = ""; }
                    choices.FilterItems(item => selected != null || String.IsNullOrWhiteSpace(typed)
                        || (((SelectionValue)item).Text ?? "").IndexOf(typed, StringComparison.OrdinalIgnoreCase) >= 0, selected);
                    // A saved choice can be valid even when this scope contains no matching values.
                    if (selected == null && window.editing) Rule.ChoiceKey = null;
                }
                editor.IsEnabled = isChoice || (Rule.Comparison != SelectionComparison.IsEmpty && Rule.Comparison != SelectionComparison.HasValue);
            }
        }

        sealed class AvailableRow
        {
            public int Number { get; set; }
            public string Content { get; set; }
            public string ElementId { get; set; }
        }

        sealed class PresetPreviewRow
        {
            public int Number { get; set; }
            public string Property { get; set; }
            public string Comparison { get; set; }
            public bool HasComparison { get; set; }
            public string Value { get; set; }
        }

        sealed class ComparisonItem
        {
            public readonly SelectionComparison Value;
            public ComparisonItem(SelectionComparison value) { Value = value; }
            public override string ToString()
            {
                switch (Value)
                {
                    case SelectionComparison.Equal: return "Equals";
                    case SelectionComparison.NotEqual: return "Does Not Equal";
                    case SelectionComparison.DoesNotContain: return "Does Not Contain";
                    case SelectionComparison.StartsWith: return "Starts With";
                    case SelectionComparison.EndsWith: return "Ends With";
                    case SelectionComparison.Greater: return "Greater Than";
                    case SelectionComparison.GreaterOrEqual: return "At Least";
                    case SelectionComparison.Less: return "Less Than";
                    case SelectionComparison.LessOrEqual: return "At Most";
                    case SelectionComparison.IsEmpty: return "Is Empty";
                    case SelectionComparison.HasValue: return "Has Value";
                    default: return "Contains";
                }
            }
        }
    }
}

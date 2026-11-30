using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal sealed class ClashReviewWindow : RevitToolWindow
    {
        internal const string ScanLabel = "Scan";
        internal const string EntireProjectScope = "";
        const string ChooseScopeMessage = "Please choose a Scope Box or Entire Project.";
        const string FillPairColorLabel = "Fill Pair Color";
        const string FillAllLabel = "Fill All Pair";
        const string ClearAllLabel = "Clear All Colors";

        readonly DataGrid table = new DataGrid {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow, RowHeight = 28, ColumnHeaderHeight = 31,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0)
        };
        readonly TextBlock summary = new TextBlock {
            Text = "Ready to scan", FontWeight = FontWeights.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap
        };
        readonly TextBlock target = new TextBlock { Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        readonly ComboBox colors = new ComboBox { Width = 115, Height = 30, VerticalContentAlignment = VerticalAlignment.Center,
            SelectedValuePath = "Tag" };
        readonly TextBox tolerance = new TextBox { Text = "0", Width = 64, Height = 30,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0) };
        readonly Button scanButton = CreateScanButton();
        readonly Button clearPair = ActionButton(FillPairColorLabel);
        readonly Button allPairs = CreateAllPairsButton();
        readonly Button select = ActionButton("Show Pair");
        readonly Button createView = ActionButton("Create 3D View");
        readonly ComboBox scopeBoxes = new ComboBox { Width = 210, Height = 30, VerticalContentAlignment = VerticalAlignment.Center,
            DisplayMemberPath = "Caption", MaxDropDownHeight = 320 };
        readonly ObservableCollection<SheetViewSearchChoice<ElementId>> savedChoices = new ObservableCollection<SheetViewSearchChoice<ElementId>>();
        readonly SheetViewSearchCombo<ElementId> openView;
        readonly Action<ElementId> openScannedView;
        readonly Action scopeChanged;
        readonly HashSet<string> creatableScopes = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<ElementId> revitSelection = new HashSet<ElementId>();
        ISet<string> highlighted = new HashSet<string>();
        bool hasView;
        bool busy;
        bool settingColor;
        bool refreshingScopes;

        internal ClashReviewWindow(Action scan, Action<bool> setAllPairColors, Action<ClashPair, bool> setPairColor, Action<ClashPair> selectPair,
            Action createReviewView, Action<ElementId> openReviewView, Action changeScope, Action changeColor)
        {
            openScannedView = openReviewView;
            scopeChanged = changeScope;
            openView = new SheetViewSearchCombo<ElementId>(savedChoices) { Width = 246, Height = 31 };
            Title = "BIM TD - Model Clash";
            Width = 810;
            Height = 500;
            MinWidth = 665;
            MinHeight = 370;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var layout = new Grid { Margin = new Thickness(18) };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = layout;

            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var toolbar = new DockPanel { LastChildFill = true };
            var viewActions = new StackPanel { Orientation = Orientation.Horizontal };
            viewActions.Children.Add(createView);
            var viewPicker = new Grid { VerticalAlignment = VerticalAlignment.Center };
            viewPicker.Children.Add(openView);
            var placeholder = new TextBlock { Text = "Open 3D Scanned View", IsHitTestVisible = false, Foreground = Brushes.DimGray,
                Margin = new Thickness(6, 0, 21, 0), VerticalAlignment = VerticalAlignment.Center };
            var hintStyle = new Style(typeof(TextBlock));
            hintStyle.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            var emptyBox = new DataTrigger { Binding = new Binding("Text") { Source = openView }, Value = "" };
            emptyBox.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible));
            hintStyle.Triggers.Add(emptyBox);
            placeholder.Style = hintStyle;
            viewPicker.Children.Add(placeholder);
            viewActions.Children.Add(viewPicker);
            DockPanel.SetDock(viewActions, Dock.Right);
            toolbar.Children.Add(viewActions);
            summary.VerticalAlignment = VerticalAlignment.Center;
            toolbar.Children.Add(summary);
            heading.Children.Add(toolbar);
            heading.Children.Add(target);
            var colorPicker = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            colorPicker.Children.Add(new TextBlock { Text = "Clash color", Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center });
            AddColor("Red", ClashReviewGraphics.DefaultColor);
            AddColor("Orange", 0xE56A10);
            AddColor("Gold", 0xD4A106);
            AddColor("Green", 0x16A34A);
            AddColor("Cyan", 0x0891B2);
            AddColor("Blue", 0x2563EB);
            AddColor("Purple", 0x9333EA);
            AddColor("Pink", 0xDB2777);
            colors.SelectedIndex = 0;
            AutomationProperties.SetName(colors, "Clash color");
            colorPicker.Children.Add(colors);
            colorPicker.Children.Add(new TextBlock { Text = "Tolerance (mm)", Margin = new Thickness(16, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center });
            tolerance.ToolTip = "Ignore overlaps whose smallest dimension is at or below this value. Use 0 to report any measurable overlap.";
            AutomationProperties.SetName(tolerance, "Tolerance in millimeters");
            colorPicker.Children.Add(tolerance);
            colorPicker.Children.Add(new TextBlock { Text = "Scope Box", Margin = new Thickness(16, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center });
            AutomationProperties.SetName(scopeBoxes, "Scope Box");
            scopeBoxes.ToolTip = "Choose a Scope Box or Entire Project. Choose None to clear the selection.";
            colorPicker.Children.Add(scopeBoxes);
            heading.Children.Add(colorPicker);
            heading.Children.Add(new TextBlock {
                Text = "Checks model solids. Links, imports, joined and direct host pairs are excluded.",
                Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
            });
            heading.Children.Add(status);
            layout.Children.Add(heading);

            table.Columns.Add(new DataGridTextColumn { Header = "Element A", Binding = new Binding("First"), Width = 250 });
            table.Columns.Add(new DataGridTextColumn { Header = "Element B", Binding = new Binding("Second"), Width = 250 });
            table.Columns.Add(new DataGridTextColumn { Header = "Element ID (A / B)", Binding = new Binding("ElementIds"), Width = 128 });
            RevitTableLayout.Apply(table, allowLastColumnGrowth: true, measureCellContents: false);
            var trackedCell = new MultiDataTrigger();
            trackedCell.Conditions.Add(new System.Windows.Condition(new Binding("MatchesRevitSelection"), true));
            trackedCell.Conditions.Add(new System.Windows.Condition(new Binding("IsSelected") { RelativeSource = RelativeSource.Self }, false));
            trackedCell.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(234, 244, 255))));
            trackedCell.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
            table.CellStyle.Triggers.Add(trackedCell);
            var frame = new Border {
                Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(215, 219, 224)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Child = table
            };
            Grid.SetRow(frame, 1);
            layout.Children.Add(frame);

            var actions = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var close = ActionButton("Close");
            close.Margin = new Thickness(0);
            close.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(close, Dock.Right);
            actions.Children.Add(close);
            var reviewActions = new WrapPanel();
            foreach (var button in new[] { scanButton, select, clearPair, allPairs })
                reviewActions.Children.Add(button);
            actions.Children.Add(reviewActions);
            Grid.SetRow(actions, 2);
            layout.Children.Add(actions);

            scanButton.ToolTip = "Choose a Scope Box or Entire Project, then scan using the current tolerance.";
            select.ToolTip = "Focus the pair in the current scanned view or Revit's default 3D view.";
            ToolTipService.SetShowOnDisabled(createView, true);
            openView.ToolTip = "Type part of a view name, then choose the view to open.";
            AutomationProperties.SetName(openView, "Open 3D Scanned View");
            createView.Click += (sender, args) => createReviewView();
            scopeBoxes.SelectionChanged += (sender, args) => {
                if (refreshingScopes) return;
                if (scopeBoxes.SelectedItem != null && SelectedScopeBoxId == null)
                    SelectScopeBox(null);
                else
                    OnScopeChanged();
            };
            openView.DropDownClosed += (sender, args) => CommitSavedView();
            openView.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.Escape && openView.IsDropDownOpen)
                {
                    openView.SelectedItem = null;
                    openView.IsDropDownOpen = false;
                    openView.Text = "";
                    args.Handled = true;
                }
                else if (args.Key == Key.Enter && !openView.IsDropDownOpen && openView.Choice != null)
                {
                    CommitSavedView();
                    args.Handled = true;
                }
            };
            colors.SelectionChanged += (sender, args) => {
                if (!settingColor && (table.Items.Count > 0 || highlighted.Count > 0)) changeColor();
            };
            scanButton.Click += (sender, args) => scan();
            allPairs.Click += (sender, args) => { if (allPairs.IsEnabled) setAllPairColors(HasUncoloredPairs()); };
            clearPair.Click += (sender, args) => {
                var pair = table.SelectedItem as ClashPair;
                if (clearPair.IsEnabled && pair != null) setPairColor(pair, !highlighted.Contains(pair.Key));
            };
            select.Click += (sender, args) => {
                var pair = table.SelectedItem as ClashPair;
                if (pair != null) selectPair(pair);
            };
            close.Click += (sender, args) => Close();
            table.SelectionChanged += (sender, args) => UpdateActions();
            RevitTableLayout.EnableClickAwaySelection(this, table);
            table.PreviewKeyDown += (sender, args) => {
                if (args.Key != Key.Escape || table.SelectedItem == null) return;
                ClearPairSelection();
                args.Handled = true;
            };
            Deactivated += (sender, args) => { if (!IsCompact) ClearPairSelection(); };
            UpdateActions();
        }

        internal int HighlightColor
        {
            get { return colors.SelectedValue is int ? (int)colors.SelectedValue : ClashReviewGraphics.DefaultColor; }
        }

        internal void SetTarget(string name, bool saved)
        {
            target.Text = name == null ? "Open a 3D view to show clash colors."
                : (saved ? "3D review view  •  " : "Temporary preview  •  ") + name;
        }

        internal void SetColor(int rgb)
        {
            settingColor = true;
            colors.SelectedValue = rgb;
            if (colors.SelectedIndex < 0) colors.SelectedIndex = 0;
            settingColor = false;
        }

        internal bool TryGetTolerance(out double value)
        {
            string text = tolerance.Text.Trim();
            value = 0;
            if (text.Length == 0) return true;
            if ((double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                && value >= 0 && !Double.IsInfinity(value))
                return true;
            SetStatus("Enter a tolerance of 0 mm or greater.", true);
            return false;
        }

        void AddColor(string name, int rgb)
        {
            var display = new StackPanel { Orientation = Orientation.Horizontal };
            display.Children.Add(new Border {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 7, 0),
                Background = new SolidColorBrush(Color.FromArgb((byte)(255 * (100 - ClashReviewGraphics.HighlightTransparency) / 100),
                    (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
            });
            display.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var item = new ComboBoxItem { Content = display, Tag = rgb };
            AutomationProperties.SetName(item, name);
            colors.Items.Add(item);
        }

        internal void ShowResults(ClashScan scan, bool highlighted)
        {
            var previous = table.SelectedItem as ClashPair;
            table.ItemsSource = scan.Pairs;
            if (previous != null) table.SelectedItem = scan.Pairs.FirstOrDefault(pair => pair.Key == previous.Key);
            RefreshTrackedRows();
            summary.Text = scan.Pairs.Count == 0
                ? "No confirmed clashes"
                : scan.Pairs.Count + (scan.Pairs.Count == 1 ? " clash" : " clashes");
            var details = new List<string> { scan.ScreenedElements + " elements screened" };
            if (scan.MissingBounds > 0) details.Add(scan.MissingBounds + " without bounds");
            if (scan.NoSolid > 0) details.Add(scan.NoSolid + " without usable solids");
            if (scan.PartialGeometry > 0) details.Add(scan.PartialGeometry + " with partially checked geometry");
            if (scan.FailedPairs > 0) details.Add(scan.FailedPairs + " pairs could not be checked");
            if (highlighted) details.Add("Clashing elements highlighted");
            SetStatus(string.Join(" | ", details), false);
            UpdateActions();
        }

        internal void TrackRevitSelection(IEnumerable<ElementId> ids)
        {
            if (revitSelection.SetEquals(ids)) return;
            revitSelection.Clear();
            revitSelection.UnionWith(ids);
            RefreshTrackedRows();
        }

        void RefreshTrackedRows()
        {
            ClashPair firstMatch = null;
            ClashPair firstFullMatch = null;
            foreach (ClashPair pair in table.Items)
            {
                bool includesFirst = revitSelection.Contains(pair.FirstId);
                bool includesSecond = revitSelection.Contains(pair.SecondId);
                pair.MatchesRevitSelection = includesFirst || includesSecond;
                if (pair.MatchesRevitSelection && firstMatch == null) firstMatch = pair;
                if (includesFirst && includesSecond && firstFullMatch == null) firstFullMatch = pair;
            }
            // Keep a fully selected pair in view after the Show Pair command.
            var tracked = firstFullMatch ?? firstMatch;
            if (tracked != null) table.ScrollIntoView(tracked);
        }

        internal void SetStatus(string text, bool error)
        {
            status.Text = text;
            status.Foreground = error ? Brushes.Firebrick : Brushes.DimGray;
        }

        internal string SelectedScopeBoxId
        {
            get
            {
                var choice = scopeBoxes.SelectedItem as SheetViewSearchChoice<string>;
                return choice == null ? null : choice.Value;
            }
        }

        internal void SelectScopeBox(string id)
        {
            scopeBoxes.SelectedItem = id == null ? null :
                scopeBoxes.Items.Cast<SheetViewSearchChoice<string>>().FirstOrDefault(choice => choice.Value == id);
        }

        internal void SetScopeBoxes(IEnumerable<SheetViewSearchChoice<string>> boxes)
        {
            var previous = SelectedScopeBoxId;
            refreshingScopes = true;
            try
            {
                scopeBoxes.ItemsSource = new[] {
                    new SheetViewSearchChoice<string>(null, "None"),
                    new SheetViewSearchChoice<string>(EntireProjectScope, "Entire Project")
                }.Concat(boxes).ToArray();
                SelectScopeBox(previous);
            }
            finally { refreshingScopes = false; }
            if (previous != SelectedScopeBoxId) OnScopeChanged();
        }

        void OnScopeChanged()
        {
            if (status.Text == ChooseScopeMessage) SetStatus("", false);
            scopeChanged();
            UpdateActions();
        }

        internal void PromptForScope()
        {
            status.Text = ChooseScopeMessage;
            status.Foreground = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            scopeBoxes.Focus();
            scopeBoxes.IsDropDownOpen = true;
        }

        internal void SetCreatableScopes(IEnumerable<string> scopes)
        {
            creatableScopes.Clear();
            creatableScopes.UnionWith(scopes);
            UpdateActions();
        }

        internal void ClearResults()
        {
            table.ItemsSource = null;
            summary.Text = "Ready to scan";
            SetStatus("", false);
        }

        internal void SetSavedViews(IEnumerable<ClashSavedViewChoice> views)
        {
            var available = views.Where(view => view.CanOpen).ToArray();
            if (available.Length == savedChoices.Count && available
                .Select((view, index) => view.Id == savedChoices[index].Value && view.Name == savedChoices[index].Caption).All(match => match))
                return;
            savedChoices.Clear();
            foreach (var view in available)
                savedChoices.Add(new SheetViewSearchChoice<ElementId>(view.Id, view.Name));
            UpdateActions();
        }

        void CommitSavedView()
        {
            var choice = openView.Choice;
            if (busy || choice == null) return;
            openView.SelectedItem = null;
            openView.Text = "";
            openScannedView(choice.Value);
        }

        internal void SetState(bool working, bool viewAvailable, ISet<string> activeKeys)
        {
            busy = working;
            hasView = viewAvailable;
            highlighted = activeKeys;
            UpdateActions();
        }

        internal void ClearPairSelection(string key = null)
        {
            var selected = table.SelectedItem as ClashPair;
            if (key == null || (selected != null && selected.Key == key)) RevitTableLayout.ClearSelection(table);
        }

        void UpdateActions()
        {
            scanButton.IsEnabled = !busy;
            var pair = table.SelectedItem as ClashPair;
            select.IsEnabled = !busy && pair != null;
            clearPair.IsEnabled = select.IsEnabled && hasView;
            bool coloredPair = pair != null && highlighted.Contains(pair.Key);
            clearPair.Content = coloredPair ? "Clear Pair Color" : FillPairColorLabel;
            clearPair.ToolTip = coloredPair ? "Clear this pair's color while keeping other pairs highlighted."
                : "Select an uncolored pair to highlight its elements.";
            bool canFill = HasUncoloredPairs();
            bool canClear = highlighted.Count > 0;
            bool showFill = canFill || !canClear;
            allPairs.Content = showFill ? FillAllLabel : ClearAllLabel;
            allPairs.ToolTip = showFill ? "Highlight all listed clash pairs." : "Restore the original colors of all highlighted elements.";
            allPairs.IsEnabled = !busy && hasView && (canFill || canClear);
            colors.IsEnabled = !busy;
            tolerance.IsEnabled = !busy;
            var scopeId = SelectedScopeBoxId;
            bool canCreate = scopeId == null ? creatableScopes.Count > 0 : creatableScopes.Contains(scopeId);
            createView.IsEnabled = !busy && canCreate;
            createView.ToolTip = canCreate
                ? (scopeId == null ? ChooseScopeMessage : "Create a 3D review view for the selected scope.")
                : (scopeId == null ? "All scopes already have a 3D review view." : "This scope already has a 3D review view.");
            openView.IsEnabled = !busy && savedChoices.Count > 0;
            scopeBoxes.IsEnabled = !busy;
        }

        bool HasUncoloredPairs()
        {
            return table.Items.Cast<ClashPair>().Any(item => !highlighted.Contains(item.Key));
        }

        static Button CreateAllPairsButton()
        {
            var button = ActionButton(FillAllLabel);
            button.MinWidth = 116;

            // Keep both captions orange under the host theme, including the disabled state.
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var caption = new FrameworkElementFactory(typeof(ContentPresenter));
            caption.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            caption.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            caption.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            border.AppendChild(caption);
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };

            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(198, 90, 17))));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(165, 69, 12))));
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Black));
            style.Triggers.Add(focus);
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, .84));
            style.Triggers.Add(pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(235, 199, 172))));
            disabled.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(112, 63, 35))));
            style.Triggers.Add(disabled);
            button.Style = style;
            return button;
        }

        static Button CreateScanButton()
        {
            var button = ActionButton(ScanLabel);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new Path {
                Data = Geometry.Parse("M5,2 H2 V5 M11,2 H14 V5 M2,11 V14 H5 M11,14 H14 V11 M2,8 H14"),
                Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                Stroke = new SolidColorBrush(Color.FromRgb(198, 90, 17)), StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            });
            content.Children.Add(new TextBlock { Text = ScanLabel, VerticalAlignment = VerticalAlignment.Center });
            button.Content = content;
            AutomationProperties.SetName(button, ScanLabel);
            return button;
        }

        static Button ActionButton(string text)
        {
            return RevitButtonLayout.Center(new Button {
                Content = text, MinWidth = 86, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(11, 6, 11, 6)
            });
        }
    }
}

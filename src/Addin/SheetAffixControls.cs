using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BimTd.Revit
{
    internal static class SheetAffixControls
    {
        internal const double AffixInputWidth = 90;
        internal const double RowInputWidth = 38;
        internal const double AffixFieldGap = 9;
        internal const double AffixLabelGap = 5;
        internal const double UpdateNamePadding = 9;
        internal const string UpdateNameLabel = "Update Name";
        static readonly Brush PrefixForeground = new SolidColorBrush(Color.FromRgb(162, 70, 13));
        static readonly Brush SuffixForeground = new SolidColorBrush(Color.FromRgb(24, 91, 169));
        static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        static readonly Geometry EditAffixGlyph = Geometry.Parse("M2.5,9 L8.5,3 L11,5.5 L5,11.5 L2,12 Z M7.5,4 L10,6.5 M9,2.5 L10,1.5 L12.5,4 L11.5,5");

        internal static FrameworkElementFactory UpdateNameButton(RoutedEventHandler click)
        {
            var update = new FrameworkElementFactory(typeof(Button));
            update.SetValue(ContentControl.ContentProperty, UpdateNameLabel);
            update.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center);
            update.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            update.SetValue(Control.PaddingProperty, new Thickness(UpdateNamePadding, 0, UpdateNamePadding, 0));
            update.SetValue(FrameworkElement.HeightProperty, 26.0);
            update.SetValue(FrameworkElement.ToolTipProperty, "Apply the prefix and suffix to the selected row range.");
            update.AddHandler(Button.ClickEvent, click);
            return update;
        }

        internal static void AppendInputs(FrameworkElementFactory panel)
        {
            panel.AppendChild(InlineField("Prefix", "Prefix", "PrefixInput", AffixInputWidth));
            panel.AppendChild(InlineField("Suffix", "Suffix", "SuffixInput", AffixInputWidth));
            panel.AppendChild(InlineField("From row", "From", "FromRow", RowInputWidth));
            panel.AppendChild(InlineField("To row", "To", "ToRow", RowInputWidth));
        }

        static FrameworkElementFactory InlineField(string name, string label, string binding, double width)
        {
            var field = new FrameworkElementFactory(typeof(StackPanel));
            field.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            field.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, AffixFieldGap, 0));
            var caption = new FrameworkElementFactory(typeof(TextBlock));
            caption.SetValue(TextBlock.TextProperty, label);
            caption.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            caption.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, AffixLabelGap, 0));
            field.AppendChild(caption);
            var input = new FrameworkElementFactory(typeof(TextBox));
            input.SetValue(AutomationProperties.NameProperty, name);
            input.SetValue(FrameworkElement.WidthProperty, width);
            input.SetValue(FrameworkElement.HeightProperty, 26.0);
            input.SetValue(Control.PaddingProperty, new Thickness(5, 0, 5, 0));
            input.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            input.SetBinding(TextBox.TextProperty, new Binding(binding) {
                Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            field.AppendChild(input);
            return field;
        }

        internal static DataTemplate BandTemplate(string namePath, RoutedEventHandler editRange, RoutedEventHandler removeRange)
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(239, 241, 244)));
            border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(188, 196, 207)));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 1, 0, 1));
            var style = new Style(typeof(Border));
            var empty = new DataTrigger { Binding = new Binding(namePath + "HasAffixes"), Value = false };
            empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(empty);
            border.SetValue(FrameworkElement.StyleProperty, style);
            var headings = new FrameworkElementFactory(typeof(UniformGrid));
            headings.SetValue(UniformGrid.ColumnsProperty, 2);
            headings.SetValue(UniformGrid.RowsProperty, 1);
            headings.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            headings.SetValue(FrameworkElement.MaxWidthProperty, 600.0);
            headings.SetBinding(FrameworkElement.WidthProperty, new Binding("ActualWidth") {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ScrollContentPresenter), 1)
            });
            headings.AppendChild(BandItem(true, namePath, editRange, removeRange));
            headings.AppendChild(BandItem(false, namePath, editRange, removeRange));
            border.AppendChild(headings);
            return new DataTemplate { VisualTree = border };
        }

        static FrameworkElementFactory BandItem(bool isPrefix, string namePath, RoutedEventHandler editRange, RoutedEventHandler removeRange)
        {
            string kind = isPrefix ? "Prefix" : "Suffix";
            var item = new FrameworkElementFactory(typeof(DockPanel));
            item.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 3, 6, 3));
            item.SetBinding(FrameworkElement.DataContextProperty, new Binding(namePath + kind));
            var style = new Style(typeof(DockPanel));
            var missing = new DataTrigger { Binding = new Binding(), Value = null };
            // Keep the column when a range is absent so the neighboring actions stay aligned.
            missing.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Hidden));
            style.Triggers.Add(missing);
            item.SetValue(FrameworkElement.StyleProperty, style);

            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 9, 0));
            text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            var title = new FrameworkElementFactory(typeof(Run));
            title.SetValue(Run.TextProperty, kind + ": ");
            text.AppendChild(title);
            var value = new FrameworkElementFactory(typeof(Run));
            value.SetBinding(Run.TextProperty, new Binding("Value") { Mode = BindingMode.OneWay });
            value.SetValue(Run.ForegroundProperty, isPrefix ? PrefixForeground : SuffixForeground);
            text.AppendChild(value);
            var range = new FrameworkElementFactory(typeof(Run));
            range.SetBinding(Run.TextProperty, new Binding("Caption") { Mode = BindingMode.OneWay });
            text.AppendChild(range);
            var edit = AffixButton(EditAffixGlyph, "Edit " + kind, editRange);
            edit.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            var remove = AffixButton(RevitButtonLayout.DeleteGlyph, "Remove " + kind, removeRange);
            remove.SetValue(DockPanel.DockProperty, Dock.Right);
            edit.SetValue(DockPanel.DockProperty, Dock.Right);
            item.AppendChild(remove);
            item.AppendChild(edit);
            item.AppendChild(text);
            return item;
        }

        static FrameworkElementFactory AffixButton(Geometry geometry, string action, RoutedEventHandler click)
        {
            var button = new FrameworkElementFactory(typeof(Button));
            button.SetValue(AutomationProperties.NameProperty, action);
            button.SetValue(FrameworkElement.ToolTipProperty, action);
            button.SetValue(Control.PaddingProperty, new Thickness(5, 2, 5, 2));
            button.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center);
            button.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            button.SetValue(FrameworkElement.HeightProperty, 24.0);
            button.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            button.SetValue(ContentControl.ContentProperty, action);
            button.AddHandler(Button.ClickEvent, click);

            var icon = new FrameworkElementFactory(typeof(Path));
            icon.SetValue(Path.DataProperty, geometry);
            icon.SetValue(Path.StrokeProperty, Accent);
            icon.SetValue(Path.StrokeThicknessProperty, 1.65);
            icon.SetValue(Path.StrokeStartLineCapProperty, PenLineCap.Round);
            icon.SetValue(Path.StrokeEndLineCapProperty, PenLineCap.Round);
            icon.SetValue(FrameworkElement.WidthProperty, 14.0);
            icon.SetValue(FrameworkElement.HeightProperty, 14.0);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            button.SetValue(ContentControl.ContentTemplateProperty, new DataTemplate { VisualTree = icon });
            return button;
        }

        internal static string EditRange(Window owner, string description, bool isPrefix, string value, int first, int last,
            Func<string, string, string> validateRange)
        {
            string kind = isPrefix ? "Prefix" : "Suffix";
            var form = new StackPanel { Margin = new Thickness(16) };
            var dialog = new Window { Title = owner.Title, Owner = owner, Content = form, Width = 390,
                SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = owner.FontFamily, FontSize = owner.FontSize,
                Background = owner.Background };
            form.Children.Add(new TextBlock { Text = "Edit " + kind, FontSize = 17, FontWeight = FontWeights.SemiBold });
            form.Children.Add(new TextBlock { Text = description, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 7) });
            var from = EditField(form, "From row", first.ToString(CultureInfo.CurrentCulture));
            var to = EditField(form, "To row", last.ToString(CultureInfo.CurrentCulture));
            var input = EditField(form, kind, value);
            var error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
            form.Children.Add(error);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            var save = EditAction("Save");
            save.IsDefault = true;
            save.Margin = new Thickness(0, 0, 8, 0);
            save.Background = Accent;
            save.Foreground = Brushes.White;
            var cancel = EditAction("Cancel");
            cancel.IsCancel = true;
            actions.Children.Add(save);
            actions.Children.Add(cancel);
            form.Children.Add(actions);

            save.Click += (sender, args) =>
            {
                error.Text = validateRange(from.Text, to.Text);
                if (!String.IsNullOrEmpty(error.Text)) return;
                if (String.IsNullOrWhiteSpace(input.Text))
                    error.Text = "Enter a " + kind.ToLowerInvariant() + ".";
                else
                    dialog.DialogResult = true;
            };
            dialog.Loaded += (sender, args) => { input.Focus(); input.SelectAll(); };
            return dialog.ShowDialog() == true ? input.Text : null;
        }

        static Button EditAction(string label)
        {
            return RevitButtonLayout.Center(new Button { Content = label, Height = 32, MinWidth = 88, Padding = new Thickness(10, 0, 10, 0) });
        }

        static TextBox EditField(Panel form, string caption, string value)
        {
            var input = new TextBox { Text = value, Height = 30, Padding = new Thickness(6, 0, 6, 0),
                VerticalContentAlignment = VerticalAlignment.Center };
            form.Children.Add(new Label { Content = caption, Target = input, Padding = new Thickness(0, 7, 0, 4) });
            AutomationProperties.SetName(input, caption);
            form.Children.Add(input);
            return input;
        }
    }

    internal class SheetAffixInputs : INotifyPropertyChanged
    {
        string prefixInput = "";
        string suffixInput = "";
        string fromRow = "";
        string toRow = "";

        public string PrefixInput { get { return prefixInput; } set { Set(ref prefixInput, value); } }
        public string SuffixInput { get { return suffixInput; } set { Set(ref suffixInput, value); } }
        public string FromRow { get { return fromRow; } set { Set(ref fromRow, value); } }
        public string ToRow { get { return toRow; } set { Set(ref toRow, value); } }

        public event PropertyChangedEventHandler PropertyChanged;
        void Set(ref string field, string value, [System.Runtime.CompilerServices.CallerMemberName] string property = "")
        {
            if (field == value) return;
            field = value;
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(property));
        }
    }
}

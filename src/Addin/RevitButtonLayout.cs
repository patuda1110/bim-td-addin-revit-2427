using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BimTd.Revit
{
    internal static class RevitButtonLayout
    {
        internal static readonly Geometry AddGlyph = Geometry.Parse("M2,7 H12 M7,2 V12");
        internal static readonly Geometry DeleteGlyph = Geometry.Parse("M1,4 H13 M4,4 V2 H10 V4 M2.5,4 L3.5,13 H10.5 L11.5,4 M5.5,6.5 V10.5 M8.5,6.5 V10.5");

        internal static Button IconAction(Geometry glyph, string label, string name, string hint, bool primary = false)
        {
            var icon = new Path { Data = glyph, Width = 14, Height = 14,
                Stroke = primary ? Brushes.White : new SolidColorBrush(Color.FromRgb(198, 90, 17)), StrokeThickness = 1.65,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center };
            var style = new Style(typeof(Path));
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4));
            style.Triggers.Add(disabled);
            icon.Style = style;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(icon);
            if (!string.IsNullOrEmpty(label))
                content.Children.Add(new TextBlock { Text = label, Margin = new Thickness(5, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center });
            var button = Center(new Button { Content = content, ToolTip = hint,
                Padding = new Thickness(8, 0, 8, 0), Height = 32, Margin = new Thickness(0, 0, 8, 0) });
            if (primary) button.Background = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            AutomationProperties.SetName(button, name);
            ToolTipService.SetShowOnDisabled(button, true);
            return button;
        }

        internal static Button Center(Button button)
        {
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            return button;
        }
    }
}

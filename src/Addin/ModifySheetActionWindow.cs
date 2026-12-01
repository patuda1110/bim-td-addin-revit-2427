using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BimTd.Revit
{
    internal sealed class ModifySheetActionWindow : RevitToolWindow
    {
        internal bool ExportSelected { get; private set; }

        internal ModifySheetActionWindow()
        {
            Title = "bimTD - " + ModifySheetsCommand.ButtonName;
            Width = 550;
            MinWidth = 460;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var body = new StackPanel { Margin = new Thickness(18) };
            Content = body;
            body.Children.Add(new TextBlock { Text = "Choose a sheet action", FontSize = 20,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });
            var cards = new UniformGrid { Rows = 1, Columns = 2 };
            body.Children.Add(cards);
            var export = Card("Export Sheets to Excel", "Export sheet names, numbers and parameters to Excel.",
                "M3,3 H19 V11 M3,3 V21 H13 M3,8 H17 M8,8 V20 M3,14 H12 M15,16 H23 M19,12 L23,16 19,20");
            export.Margin = new Thickness(0, 0, 5, 0);
            var rename = Card("Rename & Renumber Sheets", "Rename or renumber sheets and review their viewports.",
                "M3,3 H18 V7 M3,3 V21 H12 M6,8 H13 M6,12 H10 M12,18 L13,14 20,7 23,10 16,17 Z M18,9 L21,12");
            rename.Margin = new Thickness(5, 0, 0, 0);
            cards.Children.Add(export);
            cards.Children.Add(rename);
            export.Click += (s, e) => { ExportSelected = true; DialogResult = true; };
            rename.Click += (s, e) => { ExportSelected = false; DialogResult = true; };

            var cancel = RevitButtonLayout.Center(new Button { Content = "Cancel", IsCancel = true,
                MinWidth = 72, Height = 29, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) });
            body.Children.Add(cancel);
        }

        static Button Card(string title, string description, string icon)
        {
            var ink = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var panel = new StackPanel { Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new Path { Data = Geometry.Parse(icon), Width = 26, Height = 26, Stretch = Stretch.Uniform,
                Stroke = ink, StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) });
            panel.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 16,
                FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black });
            panel.Children.Add(new TextBlock { Text = description, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(67, 76, 87)),
                Margin = new Thickness(0, 4, 0, 0) });

            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            foreach (var state in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty, ButtonBase.IsPressedProperty })
            {
                var trigger = new Trigger { Property = state, Value = true };
                trigger.Setters.Add(new Setter(Control.BorderBrushProperty, ink));
                trigger.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(
                    state == ButtonBase.IsPressedProperty ? Color.FromRgb(252, 227, 205) : Color.FromRgb(255, 247, 238))));
                template.Triggers.Add(trigger);
            }
            var button = new Button { Content = panel, Template = template, MinHeight = 115, Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(201, 208, 215)) };
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetHelpText(button, description);
            return button;
        }
    }
}


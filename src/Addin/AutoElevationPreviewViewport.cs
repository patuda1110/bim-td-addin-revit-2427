using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed class AutoElevationPreviewViewport : DockPanel
    {
        readonly Grid viewport = new Grid { Background = Brushes.White, ClipToBounds = true };
        readonly TextBlock message = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.DimGray, Margin = new Thickness(16), IsHitTestVisible = false };
        readonly Image image = new Image { Stretch = Stretch.Uniform, RenderTransformOrigin = new Point(0.5, 0.5) };
        readonly ScaleTransform scale = new ScaleTransform(1, 1);
        readonly TranslateTransform offset = new TranslateTransform();
        readonly StackPanel tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        Point? panStart;

        internal AutoElevationPreviewViewport(bool showToolbar = true)
        {
            var transform = new TransformGroup();
            transform.Children.Add(scale);
            transform.Children.Add(offset);
            image.RenderTransform = transform;
            viewport.Children.Add(image);
            viewport.Children.Add(message);
            viewport.ToolTip = "Scroll to zoom. Drag with the middle mouse button to pan.";
            viewport.PreviewMouseWheel += (sender, args) =>
            {
                if (image.Source == null) return;
                Zoom(Math.Pow(1.2, args.Delta / 120.0), args.GetPosition(viewport));
                args.Handled = true;
            };
            viewport.PreviewMouseDown += (sender, args) =>
            {
                if (args.ChangedButton != MouseButton.Middle || image.Source == null) return;
                if (!viewport.CaptureMouse()) return;
                panStart = args.GetPosition(viewport);
                viewport.Cursor = Cursors.SizeAll;
                args.Handled = true;
            };
            viewport.MouseMove += (sender, args) =>
            {
                if (!panStart.HasValue) return;
                var point = args.GetPosition(viewport);
                var delta = point - panStart.Value;
                offset.X += delta.X;
                offset.Y += delta.Y;
                panStart = point;
            };
            viewport.PreviewMouseUp += (sender, args) =>
            {
                if (args.ChangedButton == MouseButton.Middle && panStart.HasValue)
                {
                    viewport.ReleaseMouseCapture();
                    args.Handled = true;
                }
            };
            viewport.LostMouseCapture += (sender, args) =>
            {
                panStart = null;
                viewport.Cursor = null;
            };

            if (showToolbar)
            {
                AddTool("Fit", "Fit preview to window", Reset);
                tools.IsEnabled = false;
                SetDock(tools, Dock.Top);
                Children.Add(tools);
            }
            Children.Add(new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Child = viewport });
        }

        internal string Message
        {
            set { message.Text = value; }
        }

        internal ImageSource Source
        {
            get { return image.Source; }
            set
            {
                image.Source = value;
                if (value != null) message.Text = "";
                tools.IsEnabled = value != null;
                Reset();
            }
        }

        internal void AddTool(string text, string name, Action action)
        {
            var button = RevitButtonLayout.Center(new Button { Content = text, MinWidth = 27, Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 5, 0), ToolTip = name });
            AutomationProperties.SetName(button, name);
            button.Click += (sender, args) => action();
            tools.Children.Add(button);
        }

        Point Center()
        {
            return new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2);
        }

        void Zoom(double factor, Point anchor)
        {
            double zoom = Math.Max(1, Math.Min(12, scale.ScaleX * factor));
            if (zoom == scale.ScaleX) return;

            double ratio = zoom / scale.ScaleX;
            var delta = anchor - Center();
            offset.X = offset.X * ratio + delta.X * (1 - ratio);
            offset.Y = offset.Y * ratio + delta.Y * (1 - ratio);
            scale.ScaleX = scale.ScaleY = zoom;
        }

        void Reset()
        {
            if (viewport.IsMouseCaptured) viewport.ReleaseMouseCapture();
            scale.ScaleX = scale.ScaleY = 1;
            offset.X = offset.Y = 0;
        }
    }
}

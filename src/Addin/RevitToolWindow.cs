using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace BimTd.Revit
{
    internal abstract class RevitToolWindow : Window
    {
        const int WindowSystemCommand = 0x0112;
        const int SystemCommandMask = 0xFFF0;
        const int MinimizeCommand = 0xF020;
        const int MaximizeCommand = 0xF030;
        const int RestoreCommand = 0xF120;
        const int GetIconMessage = 0x007F;
        const int CaptionHeight = 30;
        const int MinimumCompactWidth = 186;
        const int CaptionButtonWidth = 42;
        const string TitlePrefix = "bimTD - ";
        const int CompactHeight = CaptionHeight + 2;
        static readonly Geometry MinimizeGlyph = Geometry.Parse("M1,6.5 H11");
        static readonly Geometry MaximizeGlyph = Geometry.Parse("M1.5,1.5 H10.5 V10.5 H1.5 Z");
        static readonly Geometry RestoreGlyph = Geometry.Parse("M1.5,4.5 H7.5 V10.5 H1.5 Z M4.5,4.5 V1.5 H10.5 V7.5 H7.5");
        static readonly Geometry CloseGlyph = Geometry.Parse("M2,2 L10,10 M10,2 L2,10");

        FrameworkElement body;
        Border captionFrame;
        DockPanel captionBar;
        TextBlock captionTitle;
        Image captionIcon;
        Button captionMinimize, captionMaximize, captionClose;
        WindowChrome chrome;
        Rect expandedBounds = Rect.Empty;
        PixelRect? compactBounds;
        Size expandedMinimum;

        protected bool IsCompact { get { return !expandedBounds.IsEmpty; } }

        string ToolName
        {
            get { return Title.StartsWith(TitlePrefix, StringComparison.Ordinal) ? Title.Substring(TitlePrefix.Length) : Title; }
        }

        internal bool IsCaptionSource(DependencyObject source)
        {
            return captionBar != null && source is Visual && (source == captionBar || captionBar.IsAncestorOf(source));
        }

        FrameworkElement WithCaption(FrameworkElement content)
        {
            body = content;
            chrome = new WindowChrome
            {
                CaptionHeight = CaptionHeight, GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(this, chrome);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CaptionHeight) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            captionBar = new DockPanel { Background = SystemColors.WindowBrush };

            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            captionMinimize = CaptionButton(MinimizeGlyph, "Minimize", MinimizeToCaption);
            captionMaximize = CaptionButton(MaximizeGlyph, "Maximize", () =>
            {
                if (IsCompact) RestoreWindow();
                else WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            });
            controls.Children.Add(captionMinimize);
            controls.Children.Add(captionMaximize);
            captionClose = CaptionButton(CloseGlyph, "Close", Close, close: true);
            controls.Children.Add(captionClose);
            DockPanel.SetDock(controls, Dock.Right);
            captionBar.Children.Add(controls);

            captionIcon = new Image { Width = 16, Height = 16, Margin = new Thickness(6, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(captionIcon, Dock.Left);
            captionBar.Children.Add(captionIcon);
            captionTitle = new TextBlock { Text = Title, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, Foreground = SystemColors.WindowTextBrush };
            captionBar.Children.Add(captionTitle);
            grid.Children.Add(captionBar);
            Grid.SetRow(body, 1);
            grid.Children.Add(body);
            captionFrame = new Border { BorderThickness = new Thickness(1), BorderBrush = SystemColors.ActiveBorderBrush, Child = grid };
            return captionFrame;
        }

        static Button CaptionButton(Geometry glyph, string label, Action action, bool close = false)
        {
            var shape = new Path { Width = 12, Height = 12, StrokeThickness = 1 };
            var button = RevitButtonLayout.Center(new Button { Width = CaptionButtonWidth, Height = CaptionHeight, Content = shape, IsTabStop = false });
            shape.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { Source = button });
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };

            button.Style = CaptionButtonStyle(close, compact: false);
            SetCaptionButton(button, glyph, label);
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            button.Click += (sender, args) => action();
            return button;
        }

        static Style CaptionButtonStyle(bool close, bool compact)
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(ForegroundProperty, compact ? new SolidColorBrush(Color.FromRgb(92, 42, 11)) : SystemColors.WindowTextBrush));
            var hoverFill = compact ? Color.FromRgb(252, 184, 128) : Color.FromRgb(232, 232, 232);
            var pressedFill = compact ? Color.FromRgb(247, 162, 96) : Color.FromRgb(213, 213, 213);
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(close ? Color.FromRgb(196, 43, 28) : hoverFill)));
            var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(close ? Color.FromRgb(157, 32, 20) : pressedFill)));
            if (close)
            {
                hover.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
                pressed.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
            }
            style.Triggers.Add(hover);
            style.Triggers.Add(pressed);
            return style;
        }

        static void SetCaptionButton(Button button, Geometry glyph, string label)
        {
            ((Path)button.Content).Data = glyph;
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
        }

        void SetCaptionAppearance(bool compact)
        {
            captionBar.Background = compact ? new SolidColorBrush(Color.FromRgb(255, 218, 185)) : SystemColors.WindowBrush;
            captionFrame.BorderBrush = compact ? new SolidColorBrush(Color.FromRgb(170, 111, 67)) : SystemColors.ActiveBorderBrush;
            captionTitle.Foreground = compact ? new SolidColorBrush(Color.FromRgb(92, 42, 11)) : SystemColors.WindowTextBrush;
            captionTitle.Text = compact ? ToolName : Title;
            captionMinimize.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            captionMaximize.Style = CaptionButtonStyle(close: false, compact: compact);
            captionClose.Style = CaptionButtonStyle(close: true, compact: compact);
            SetCaptionButton(captionMaximize, MaximizeGlyph, compact ? "Restore " + ToolName : "Maximize");
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            var content = Content as FrameworkElement;
            if (content != null)
            {
                Content = null;
                Content = WithCaption(content);
            }
            base.OnSourceInitialized(e);
            if (content == null) return;

            var window = new WindowInteropHelper(this);
            var source = HwndSource.FromHwnd(window.Handle);
            if (source != null) source.AddHook(OnWindowMessage);
            var owner = window.Owner == IntPtr.Zero ? window.Handle : window.Owner;
            var icon = SendMessage(owner, GetIconMessage, IntPtr.Zero, IntPtr.Zero);
            if (icon == IntPtr.Zero) icon = GetClassLongPtr(owner, -34);
            if (icon == IntPtr.Zero) icon = GetClassLongPtr(owner, -14);
            captionIcon.Source = Icon ?? (icon == IntPtr.Zero ? null : Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16)));
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (captionMaximize == null || IsCompact) return;
            bool maximized = WindowState == WindowState.Maximized;
            SetCaptionButton(captionMaximize, maximized ? RestoreGlyph : MaximizeGlyph, maximized ? "Restore" : "Maximize");
        }

        IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != WindowSystemCommand) return IntPtr.Zero;
            var command = wParam.ToInt64() & SystemCommandMask;
            if (command == MinimizeCommand)
            {
                handled = true;
                MinimizeToCaption();
            }
            else if ((IsCompact || WindowState == WindowState.Minimized) &&
                (command == MaximizeCommand || command == RestoreCommand))
            {
                handled = true;
                RestoreWindow();
            }
            return IntPtr.Zero;
        }

        void MinimizeToCaption()
        {
            if (IsCompact) return;
            expandedBounds = RestoreBounds;
            expandedMinimum = new Size(MinWidth, MinHeight);
            WindowState = WindowState.Normal;
            body.Visibility = Visibility.Collapsed;
            SetCaptionAppearance(compact: true);
            chrome.ResizeBorderThickness = new Thickness(0);
            MinWidth = 0;
            MinHeight = 0;
            captionTitle.Measure(new Size(double.PositiveInfinity, CaptionHeight));
            Width = Math.Max(MinimumCompactWidth, Math.Ceiling(captionTitle.DesiredSize.Width) + 2 * CaptionButtonWidth + 36);
            Height = CompactHeight;

            var window = new WindowInteropHelper(this);
            PositionCompactWindow(window.Handle, window.Owner);
            if (window.Owner != IntPtr.Zero && IsWindowEnabled(window.Owner)) SetForegroundWindow(window.Owner);
        }

        protected Rect WindowWorkArea()
        {
            var monitor = MonitorFromWindow(new WindowInteropHelper(this).Handle, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return SystemParameters.WorkArea;
            var scale = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            return new Rect(scale.Transform(new Point(info.Work.Left, info.Work.Top)),
                scale.Transform(new Point(info.Work.Right, info.Work.Bottom)));
        }

        void PositionCompactWindow(IntPtr handle, IntPtr owner)
        {
            if (compactBounds.HasValue)
            {
                var previous = compactBounds.Value;
                if (MonitorFromRect(ref previous, 0) != IntPtr.Zero &&
                    SetWindowPos(handle, IntPtr.Zero, previous.Left, previous.Top, 0, 0, 0x0015))
                    return;
            }

            var monitor = MonitorFromWindow(owner == IntPtr.Zero ? handle : owner, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                var scale = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
                int height = (int)Math.Round(CompactHeight * scale.M22);
                SetWindowPos(handle, IntPtr.Zero, info.Work.Left, info.Work.Bottom - height - 8, 0, 0, 0x0015);
            }
            else
            {
                var area = SystemParameters.WorkArea;
                Left = area.Left;
                Top = area.Bottom - CompactHeight - 8;
            }
        }

        internal void RestoreWindow()
        {
            if (IsCompact)
            {
                PixelRect current;
                if (GetWindowRect(new WindowInteropHelper(this).Handle, out current)) compactBounds = current;
                var bounds = expandedBounds;
                expandedBounds = Rect.Empty;
                body.Visibility = Visibility.Visible;
                SetCaptionAppearance(compact: false);
                chrome.ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness;
                MinWidth = expandedMinimum.Width;
                MinHeight = expandedMinimum.Height;
                Width = bounds.Width;
                Height = bounds.Height;
                Left = bounds.Left;
                Top = bounds.Top;
            }
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PixelRect { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { internal int Size; internal PixelRect Screen, Work; internal uint Flags; }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out PixelRect rect);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref PixelRect rect, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    }
}

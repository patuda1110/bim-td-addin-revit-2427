using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.UI;
using Color = System.Windows.Media.Color;

namespace BimTd.Loader
{
    internal static class ButtonDialog
    {
        static string Title(string buttonName) { return "BIM TD - " + buttonName; }

        internal static TaskDialogResult Show(string buttonName, string instruction)
        {
            return new TaskDialog(Title(buttonName))
            {
                TitleAutoPrefix = false,
                MainInstruction = instruction,
                CommonButtons = TaskDialogCommonButtons.Close
            }.Show();
        }

        internal static void ShowUpdated(IntPtr owner, string version, bool connected)
        {
            var dialog = CreateUpdated(version, connected);
            if (owner != IntPtr.Zero) new WindowInteropHelper(dialog).Owner = owner;
            else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowDialog();
        }

        internal static Window CreateLoading(bool verifiedLatest)
        {
            var body = new StackPanel { Margin = new Thickness(16) };
            body.Children.Add(new TextBlock { Text = verifiedLatest ? "Loading the latest version..." : "Loading the installed version...", FontSize = 15 });
            body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 12, 0, 0) });
            return new Window { Title = Title(App.UpdateButtonName), Width = 374, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = body, Background = SystemColors.WindowBrush };
        }

        internal static bool LoadWithProgress(IntPtr owner, bool verifiedLatest, Func<bool> load)
        {
            var dialog = CreateLoading(verifiedLatest);
            if (owner != IntPtr.Zero) new WindowInteropHelper(dialog).Owner = owner;
            else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Exception failure = null;
            bool loaded = false;
            bool finished = false;
            dialog.Closing += (sender, args) => { if (!finished) args.Cancel = true; };
            dialog.ContentRendered += delegate {
                try { loaded = load(); }
                catch (Exception ex) { failure = ex; }
                finally { finished = true; dialog.Close(); }
            };
            dialog.ShowDialog();
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return loaded;
        }

        internal static Window CreateUpdated(string version, bool connected)
        {
            var dialog = new Window {
                Title = Title(App.UpdateButtonName), Width = 374, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FontFamily = new FontFamily("Segoe UI"), FontSize = 13,
                Background = SystemColors.WindowBrush, Foreground = SystemColors.WindowTextBrush
            };

            var body = new StackPanel { Margin = new Thickness(16) };
            body.Children.Add(new TextBlock {
                Text = "Latest version loaded successfully.",
                TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeights.SemiBold
            });
            if (!String.IsNullOrEmpty(version))
                body.Children.Add(new TextBlock { Text = "Version: " + version, Margin = new Thickness(0, 8, 0, 0) });
            var connection = new TextBlock { Margin = new Thickness(0, 8, 0, 0) };
            connection.Inlines.Add(new Run("Connection: "));
            connection.Inlines.Add(new Run(connected ? "Connected" : "Disconnected") {
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(connected ? Color.FromRgb(22, 163, 74) : Color.FromRgb(220, 38, 38))
            });
            body.Children.Add(connection);
            body.Children.Add(new TextBlock {
                Text = "Read the active document again before sending model commands.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
            });

            var close = new Button {
                Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 72, MinHeight = 26,
                HorizontalAlignment = HorizontalAlignment.Right,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            var footer = new Border {
                Background = SystemColors.ControlBrush, Padding = new Thickness(16, 8, 16, 8), Child = close
            };
            var layout = new StackPanel { Background = SystemColors.WindowBrush };
            layout.Children.Add(body);
            layout.Children.Add(footer);
            dialog.Content = layout;
            return dialog;
        }
    }
}

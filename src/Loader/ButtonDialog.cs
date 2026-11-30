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
                Text = String.IsNullOrEmpty(version) ? "The BIM TD update is installed and running." : "BIM TD " + version + " is installed and running.",
                TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeights.SemiBold
            });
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

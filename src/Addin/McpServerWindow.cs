using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed class McpServerWindow : RevitToolWindow
    {
        readonly Func<string, Task<string>> inspect;
        readonly Func<string, Task> configure;
        readonly Func<bool> running;
        readonly Button toggle;
        readonly TextBlock message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        bool installing;

        internal McpServerWindow(Func<string, Task<string>> inspect, Func<string, Task> configure, Func<bool> running, Action toggleServer)
        {
            this.inspect = inspect;
            this.configure = configure;
            this.running = running;
            Title = "bimTD - MCP Server";
            Width = 420; MinWidth = 340;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = SystemColors.WindowBrush;
            var body = new StackPanel { Margin = new Thickness(18) };
            body.Children.Add(new TextBlock { Text = "Desktop setup", FontWeight = FontWeights.SemiBold, FontSize = 16 });
            AddClient(body, "Claude Desktop", "claude");
            AddClient(body, "Codex Desktop", "codex");
            body.Children.Add(message);
            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
            toggle = ActionButton();
            SetListenerLabel();
            toggle.Click += (s, e) => {
                try { toggleServer(); SetListenerLabel(); message.Visibility = Visibility.Collapsed; }
                catch (Exception ex) { ShowMessage(ex.Message, true); }
            };
            footer.Children.Add(toggle);
            var close = ActionButton();
            close.Content = "Close"; close.IsCancel = true;
            DockPanel.SetDock(close, Dock.Right); footer.Children.Add(close);
            body.Children.Add(footer);
            Content = body;
            Closing += (s, e) => { if (installing) e.Cancel = true; };
        }

        void AddClient(StackPanel body, string label, string key)
        {
            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var action = ActionButton();
            action.Content = "Set Up"; action.IsEnabled = false;
            System.Windows.Automation.AutomationProperties.SetName(action, label + " setup");
            DockPanel.SetDock(action, Dock.Right); row.Children.Add(action);
            var details = new StackPanel();
            details.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
            var status = new TextBlock { Text = "Checking…", Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };
            details.Children.Add(status); row.Children.Add(details); body.Children.Add(row);
            ContentRendered += async (s, e) => await Refresh(key, status, action);
            action.Click += async (s, e) => {
                if (installing || !action.IsEnabled) return;
                installing = true;
                body.IsEnabled = false;
                ShowMessage("Setting up " + label + "…", false);
                try
                {
                    string failure = null;
                    try { await configure(key); }
                    catch (Exception ex) { failure = ex.Message; }
                    await Refresh(key, status, action);
                    if (failure != null) ShowMessage(failure, true);
                    else if (status.Text == "Installed")
                        ShowMessage("Close this window, then quit and reopen " + label + " to connect.", false);
                    else ShowMessage("Setup ran, but the desktop configuration could not be confirmed.", true);
                }
                finally { installing = false; body.IsEnabled = true; SetListenerLabel(); }
            };
        }

        async Task Refresh(string key, TextBlock status, Button action)
        {
            try
            {
                string state = await inspect(key);
                status.Text = state;
                status.Foreground = state == "Installed" ? Brushes.ForestGreen : Brushes.DimGray;
                status.ToolTip = null;
                action.IsEnabled = state != "Installed";
                action.Content = state == "Needs update" ? "Update setup" : "Set Up";
            }
            catch (Exception ex)
            {
                status.Text = "Could not verify setup";
                status.Foreground = Brushes.Firebrick;
                status.ToolTip = ex.Message;
                action.IsEnabled = true;
            }
        }

        void SetListenerLabel() { toggle.Content = running() ? "Stop Server" : "Start Server"; }

        void ShowMessage(string text, bool error)
        {
            message.Text = text;
            message.Foreground = error ? Brushes.Firebrick : SystemColors.ControlTextBrush;
            message.Visibility = Visibility.Visible;
        }

        static Button ActionButton()
        {
            return RevitButtonLayout.Center(new Button { MinWidth = 80, Height = 30, Padding = new Thickness(8, 0, 8, 0) });
        }
    }
}


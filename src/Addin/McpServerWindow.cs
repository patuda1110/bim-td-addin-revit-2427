using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed class McpServerWindow : RevitToolWindow
    {
        readonly Func<string, Task<DesktopSetupInfo>> inspect;
        readonly Func<string, Task> configure;
        readonly Func<bool> running;
        readonly Button toggle;
        readonly TextBlock message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        readonly Func<string,bool> connected;
        readonly System.Windows.Threading.DispatcherTimer timer=new System.Windows.Threading.DispatcherTimer();
        readonly TextBlock listener=new TextBlock {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,0,0)};
        bool installing;

        internal McpServerWindow(Func<string, Task<DesktopSetupInfo>> inspect, Func<string, Task> configure, Func<bool> running, Action toggleServer, Func<string,bool> connected=null)
        {
            this.inspect = inspect;
            this.configure = configure;
            this.running = running;
            this.connected=connected ?? (id=>false);
            timer.Interval=TimeSpan.FromMilliseconds(750);
            Loaded+=(s,e)=>timer.Start();
            Closed+=(s,e)=>timer.Stop();
            Title = "bimTD - MCP Server";
            Width = 470; MinWidth = 425; MaxHeight=SystemParameters.WorkArea.Height*0.9;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = SystemColors.WindowBrush;
            var body = new StackPanel { Margin = new Thickness(18) };
            body.Children.Add(new TextBlock { Text = "MCP clients", FontWeight = FontWeights.SemiBold, FontSize = 16 });
            AddClient(body, "Claude", "claude");
            AddClient(body, "Codex", "codex");
            AddClient(body, "Antigravity", "antigravity");
            body.Children.Add(message);
            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
            toggle = ActionButton();
            toggle.Width = toggle.MinWidth = 32;
            toggle.Padding = new Thickness(0);
            SetListenerLabel();
            toggle.Click += (s, e) => {
                try { toggleServer(); SetListenerLabel(); message.Visibility = Visibility.Collapsed; }
                catch (Exception ex) { ShowMessage(ex.Message, true); }
            };
            footer.Children.Add(toggle);
            footer.Children.Add(listener);
            PreviewKeyDown += (s, e) => {
                if (e.Key == System.Windows.Input.Key.Escape && !installing) { e.Handled = true; Close(); }
            };
            body.Children.Add(footer);
            Content = new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            Closing += (s, e) => { if (installing) e.Cancel = true; };
        }

        internal void CloseForShutdown()
        {
            installing=false;
            Close();
        }

        void AddClient(StackPanel body, string label, string key)
        {
            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            string geometry=key=="claude" ? "M12,2 V22 M2,12 H22 M5,5 L19,19 M5,19 L19,5 M8,3 L16,21 M3,16 L21,8" :
                key=="codex" ? "M8,6 L2,12 L8,18 M16,6 L22,12 L16,18 M14,3 L10,21" :
                "M2,19 C9,15 8,4 12,4 C16,4 15,15 22,19 M8,15 Q12,20 16,15";
            var icon=new System.Windows.Shapes.Path {Data=Geometry.Parse(geometry),StrokeThickness=2,
                Stroke=new SolidColorBrush(Color.FromRgb(198,90,17)),Width=26,Height=26,VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(0,0,9,0),StrokeLineJoin=PenLineJoin.Round};
            row.Children.Add(icon);
            var action = ActionButton();
            action.Content = "Set Up"; action.IsEnabled = false;
            System.Windows.Automation.AutomationProperties.SetName(action, label + " setup");
            DockPanel.SetDock(action, Dock.Right); row.Children.Add(action);
            var live=new TextBlock { VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,
                FontWeight=FontWeights.SemiBold,MinWidth=102, Margin=new Thickness(4,0,8,0),
                ToolTip="Connected means this app has an active MCP session with this Revit process." };
            var clients=new TextBlock { FontSize=11, Foreground=Brushes.DimGray, TextAlignment=TextAlignment.Center,
                Margin=new Thickness(4,0,8,0) };
            var session=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            session.Children.Add(live); session.Children.Add(clients);
            DockPanel.SetDock(session,Dock.Right);
            row.Children.Add(session);
            Action refresh=()=>{
                var kinds=new System.Collections.Generic.List<string>();
                if (running())
                {
                    if (connected(key+"-desktop")) kinds.Add("Desktop");
                    if (connected(key+"-cli")) kinds.Add("CLI");
                    if (connected(key+"-vscode")) kinds.Add("VS Code");
                }
                bool online=kinds.Count>0;
                live.Text=online ? "Connected" : "Not connected";
                clients.Text=String.Join(" · ",kinds);
                clients.Visibility=online ? Visibility.Visible : Visibility.Collapsed;
                live.Foreground=online ? Brushes.ForestGreen : Brushes.DimGray;
            };
            timer.Tick+=(s,e)=>refresh();
            toggleRefresh+=refresh;
            refresh();
            var details = new StackPanel();
            details.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
            var status = new TextBlock { Text = "Checking…", Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };
            details.Children.Add(status); row.Children.Add(details); body.Children.Add(row);
            var paths = new TextBox { IsReadOnly = true, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 2, 0, 0) };
            var locations = new Expander { Header = "File locations", Content = paths, Visibility = Visibility.Collapsed };
            locations.Margin=new Thickness(32,0,0,4);
            body.Children.Add(locations);
            body.Children.Add(new Border { Height=1, Background=SystemColors.ControlLightBrush });
            ContentRendered += async (s, e) => await Refresh(key, status, action, locations, paths);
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
                    await Refresh(key, status, action, locations, paths);
                    locations.IsExpanded = locations.IsVisible;
                    if (failure != null) ShowMessage(failure, true);
                    else if (status.Text == "Installed")
                        ShowMessage("Close this window, then quit and reopen " + label + " to connect.", false);
                    else ShowMessage("Setup ran, but the desktop configuration could not be confirmed.", true);
                }
                finally { installing = false; body.IsEnabled = true; SetListenerLabel(); }
            };
        }

        async Task Refresh(string key, TextBlock status, Button action, Expander locations, TextBox paths)
        {
            try
            {
                var info = await inspect(key);
                string state = info.State;
                paths.Text = "MCP server\n" + info.ServerFile + "\n\nDesktop configuration\n" + info.ConfigFile;
                locations.Visibility = state == "Installed" ? Visibility.Visible : Visibility.Collapsed;
                status.Text = state;
                status.Foreground = state == "Installed" ? Brushes.ForestGreen : Brushes.DimGray;
                status.ToolTip = null;
                action.IsEnabled = state != "Installed";
                action.Content = state == "Needs update" ? "Update setup" : "Set Up";
            }
            catch (Exception ex)
            {
                locations.Visibility = Visibility.Collapsed;
                status.Text = "Could not verify setup";
                status.Foreground = Brushes.Firebrick;
                status.ToolTip = ex.Message;
                action.IsEnabled = true;
            }
        }

        Action toggleRefresh;
        void SetListenerLabel()
        {
            bool started = running();
            listener.Text=started ? "Server running" : "Server stopped";
            if (toggleRefresh!=null) toggleRefresh();
            string name = started ? "Stop Server" : "Start Server";
            toggle.Content = new Image { Source = McpServerIcon.ForListener(started), Width = 16, Height = 16 };
            toggle.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(toggle, name);
        }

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


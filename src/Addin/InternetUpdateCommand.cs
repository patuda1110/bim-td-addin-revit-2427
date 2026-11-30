using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using ElementSet = Autodesk.Revit.DB.ElementSet;
using TextBox = System.Windows.Controls.TextBox;

namespace BimTd.Revit
{
    internal sealed class InternetUpdateRibbon : ToolPanelRibbon
    {
        internal InternetUpdateRibbon(UIControlledApplication app) : base(app, "MCP")
        {
            try
            {
                AddButton("BimTd.CheckForUpdates", "Check for\nUpdates", typeof(InternetUpdateCommand),
                    typeof(EngineCommandAvailability), Icon(16), Icon(32),
                    "Check for an engine update for this version of Revit.",
                    "Enter the publisher's release source and click Check. Click Reload when the update is ready.");
                ShowPanel();
            }
            catch { Dispose(); throw; }
        }

        static ImageSource Icon(int size)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(198, 90, 17)), 1.7) {
                LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M8,2 V9 M5,6 L8,9 L11,6 M2,10 V13 H14 V10")));
            drawing.Transform = new ScaleTransform(size / 16.0, size / 16.0);
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class InternetUpdateCommand : IExternalCommand
    {
        internal const string ButtonName = "Check for Updates";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var app = data.Application;
                string build = FindBuildDirectory(typeof(InternetUpdateCommand).Assembly.Location, app.Application.VersionNumber);
                var window = new InternetUpdateWindow(build);
                new WindowInteropHelper(window).Owner = app.MainWindowHandle;
                window.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                ButtonDialog.Show(ButtonName, ex.Message);
                return Result.Cancelled;
            }
        }

        internal static string FindBuildDirectory(string assemblyPath, string year)
        {
            var engine = new FileInfo(assemblyPath);
            var hash = engine.Directory;
            var revisions = hash == null ? null : hash.Parent;
            var runtime = revisions == null ? null : revisions.Parent;
            var edition = runtime == null ? null : runtime.Parent;
            var bin = edition == null ? null : edition.Parent;
#if NETFRAMEWORK
            const string expectedRuntime = "net48";
#else
            string expectedRuntime = Environment.Version.Major >= 10 ? "net10.0-windows" : "net8.0-windows";
#endif
            if (bin == null || !String.Equals(bin.Name, "bin", StringComparison.OrdinalIgnoreCase)
                || edition.Name != year || runtime.Name != expectedRuntime || revisions.Name != "revisions"
                || !Regex.IsMatch(hash.Name, @"\A[A-Fa-f0-9]{64}\z")
                || !Regex.IsMatch(engine.Name, @"\ABimTd\.Revit\.R[a-f0-9]{32}\.dll\z")
                || !File.Exists(Path.Combine(runtime.FullName, "build-info.json")))
                throw new InvalidDataException("The running engine is outside the installed BIM TD build for this version of Revit.");
            return runtime.FullName;
        }
    }

    internal sealed class InternetUpdateWindow : RevitToolWindow
    {
        readonly string buildDirectory;
        readonly TextBox source = new TextBox { Padding = new Thickness(6, 4, 6, 4) };
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            Visibility = Visibility.Collapsed };
        readonly Button check = RevitButtonLayout.Center(new Button { Content = "Check", IsDefault = true, MinWidth = 78, Height = 30 });
        readonly Button close = RevitButtonLayout.Center(new Button { Content = "Close", MinWidth = 78, Height = 30,
            IsCancel = true, Margin = new Thickness(8, 0, 0, 0) });
        bool busy;

        internal InternetUpdateWindow(string build)
        {
            buildDirectory = build;
            Title = "BIM TD - " + InternetUpdateCommand.ButtonName;
            Width = 500;
            MinWidth = 360;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = SystemColors.WindowBrush;

            var body = new StackPanel { Margin = new Thickness(16) };
            body.Children.Add(new Label { Content = "_Release source (HTTPS)", Target = source, Padding = new Thickness(0, 0, 0, 4) });
            AutomationProperties.SetName(source, "Release source (HTTPS)");
            body.Children.Add(source);
            body.Children.Add(new TextBlock { Text = "Use the publisher's GitHub repository or release folder URL.",
                Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            body.Children.Add(status);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            actions.Children.Add(check);
            actions.Children.Add(close);
            body.Children.Add(actions);
            Content = body;
            check.Click += Check;
            Closing += (sender, args) => { if (busy) args.Cancel = true; };

            var package = Directory.GetParent(build).Parent.Parent;
            try
            {
                string path = File.Exists(SettingsPath) ? SettingsPath : Path.Combine(package.FullName, "update-source.txt");
                if (File.Exists(path)) source.Text = File.ReadAllText(path).Trim();
            }
            catch (IOException ex) { ShowStatus("Enter the release source. " + ex.Message); }
            catch (UnauthorizedAccessException ex) { ShowStatus("Enter the release source. " + ex.Message); }
            Loaded += (sender, args) => source.Focus();
        }

        static string SettingsPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIM TD", "Updates", "source.txt"); }
        }

        internal static string NormalizeSource(string text)
        {
            Uri uri;
            if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                String.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new ArgumentException("Enter an HTTPS release URL without credentials, a query string or a fragment.");
            string url = uri.AbsoluteUri.TrimEnd('/');
            if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(uri.AbsolutePath, @"\A/[a-zA-Z0-9_.-]+/[a-zA-Z0-9_.-]+/?\z"))
            {
                if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - 4);
                url += "/releases/latest/download";
            }
            return url + "/";
        }

        async void Check(object sender, RoutedEventArgs args)
        {
            if (busy) return;
            try
            {
                string url = NormalizeSource(source.Text);
                busy = true;
                source.IsEnabled = check.IsEnabled = close.IsEnabled = false;
                ShowStatus("Checking for a compatible engine update…");
                string result = await Task.Run(() => InternetEngineUpdate.Run(url, buildDirectory));
                source.Text = url;
                try { SaveSource(url); }
                catch (IOException ex) { result += "\nThe source could not be saved. " + ex.Message; }
                catch (UnauthorizedAccessException ex) { result += "\nThe source could not be saved. " + ex.Message; }
                ShowStatus(result);
            }
            catch (Exception ex) { ShowStatus(ex.Message); }
            finally
            {
                busy = false;
                source.IsEnabled = check.IsEnabled = close.IsEnabled = true;
            }
        }

        static void SaveSource(string url)
        {
            string path = SettingsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, url);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        void ShowStatus(string text)
        {
            status.Text = text;
            status.Visibility = Visibility.Visible;
        }
    }
}

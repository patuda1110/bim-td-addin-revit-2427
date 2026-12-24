using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using ElementSet = Autodesk.Revit.DB.ElementSet;

namespace BimTd.Revit
{
    internal sealed class InternetUpdateRibbon : ToolPanelRibbon
    {
        internal InternetUpdateRibbon(UIControlledApplication app, bool legacyReload) : base(app, "MCP")
        {
            try
            {
                // Preserve the loader panel name and command bindings across engine updates.
                SetPanelTitle("About");
                if (!legacyReload)
                {
                    HideButton("BimTd.CheckForUpdates");
                    return;
                }
                AddButton("BimTd.CheckForUpdates", "Update", typeof(InternetUpdateCommand),
                    typeof(EngineCommandAvailability), Icon(16), Icon(32),
                    "Check for an engine update for this version of Revit.",
                    "Checks the official bimTD release. When an update is ready, close the dialog and click Reload.");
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
        internal const string ButtonName = "Update";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                Engine.Current.CheckForLegacyUpdates(data.Application.MainWindowHandle);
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
                throw new InvalidDataException("The running engine is outside the installed bimTD build for this version of Revit.");
            return runtime.FullName;
        }
    }

    internal sealed class InternetUpdateWindow : RevitToolWindow
    {
        readonly InternetEngineUpdate updater;
        readonly bool applyInDialog;
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly Button retry = RevitButtonLayout.Center(new Button { Content = "Retry", MinWidth = 78, Height = 30, Visibility = Visibility.Collapsed });
        readonly ProgressBar progress = new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 10, 0, 0) };
        CancellationTokenSource checking;
        string pendingHash;

        internal static string ShowUpdates(InternetEngineUpdate updater, IntPtr owner, bool applyInDialog)
        {
            var window = new InternetUpdateWindow(updater, applyInDialog);
            new WindowInteropHelper(window).Owner = owner;
            return window.ShowDialog() == true ? window.pendingHash : null;
        }

        InternetUpdateWindow(InternetEngineUpdate updater, bool applyInDialog)
        {
            this.updater = updater;
            this.applyInDialog = applyInDialog;
            Title = "bimTD - " + InternetUpdateCommand.ButtonName;
            Width = 450;
            MinWidth = 320;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = SystemColors.WindowBrush;

            var body = new StackPanel { Margin = new Thickness(16) };
            status.Text = "Checking for the latest bimTD version...";
            body.Children.Add(status);
            body.Children.Add(progress);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            actions.Children.Add(retry);
            actions.Children.Add(RevitButtonLayout.Center(new Button { Content = "Close", MinWidth = 78, Height = 30,
                IsCancel = true, Margin = new Thickness(8, 0, 0, 0) }));
            body.Children.Add(actions);
            Content = body;
            retry.Click += (sender, args) => Check();
            ContentRendered += (sender, args) => Check();
            Closed += (sender, args) => { if (checking != null) checking.Cancel(); };
        }

        async void Check()
        {
            if (checking != null) return;
            var request = new CancellationTokenSource();
            checking = request;
            retry.Visibility = Visibility.Collapsed;
            progress.Visibility = Visibility.Visible;
            status.Text = "Checking for the latest bimTD version...";
            try
            {
                var result = await Task.Run(() => updater.Check(request.Token));
                if (request.IsCancellationRequested) return;
                status.Text = result.Message;
                if (!result.CanApply) return;
                if (!result.MatchesPublished) {
                    status.Text = "The installed update is newer than the published version.";
                    return;
                }
                var local = updater.InspectInstalled();
                if (local.PendingHash != result.PendingHash)
                    throw new InvalidDataException("The installed revision changed during the update check.");
                if (applyInDialog) {
                    pendingHash = result.PendingHash;
                    DialogResult = true;
                } else {
                    status.Text += " Close this dialog and click Reload.";
                }
            }
            catch (Exception ex)
            {
                if (request.IsCancellationRequested) return;
                status.Text = "Could not verify the latest bimTD version. " + ex.Message;
                retry.Visibility = Visibility.Visible;
            }
            finally
            {
                checking = null;
                request.Dispose();
                progress.Visibility = Visibility.Collapsed;
            }
        }

    }
}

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
                if (!legacyReload)
                {
                    HideButton("BimTd.CheckForUpdates");
                    return;
                }
                AddButton("BimTd.CheckForUpdates", "Check for\nUpdates", typeof(InternetUpdateCommand),
                    typeof(EngineCommandAvailability), Icon(16), Icon(32),
                    "Check for an engine update for this version of Revit.",
                    "Checks the official BIM TD release. When an update is ready, close the dialog and click Reload.");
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
                throw new InvalidDataException("The running engine is outside the installed BIM TD build for this version of Revit.");
            return runtime.FullName;
        }
    }

    internal sealed class InternetUpdateWindow : RevitToolWindow
    {
        readonly InternetEngineUpdate updater;
        readonly bool applyInDialog;
        readonly TextBlock status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly Button check = RevitButtonLayout.Center(new Button { Content = "Check", MinWidth = 78, Height = 30 });
        readonly Button apply = RevitButtonLayout.Center(new Button { Content = "Apply Update", MinWidth = 104, Height = 30,
            Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed });
        CancellationTokenSource checking;
        string pendingHash;

        internal static bool ShowUpdates(InternetEngineUpdate updater, IntPtr owner, bool applyInDialog)
        {
            var window = new InternetUpdateWindow(updater, applyInDialog);
            new WindowInteropHelper(window).Owner = owner;
            return window.ShowDialog() == true;
        }

        InternetUpdateWindow(InternetEngineUpdate updater, bool applyInDialog)
        {
            this.updater = updater;
            this.applyInDialog = applyInDialog;
            Title = "BIM TD - " + InternetUpdateCommand.ButtonName;
            Width = 450;
            MinWidth = 320;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = SystemColors.WindowBrush;

            var body = new StackPanel { Margin = new Thickness(16) };
            body.Children.Add(status);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            actions.Children.Add(check);
            actions.Children.Add(apply);
            actions.Children.Add(RevitButtonLayout.Center(new Button { Content = "Close", MinWidth = 78, Height = 30,
                IsCancel = true, Margin = new Thickness(8, 0, 0, 0) }));
            body.Children.Add(actions);
            Content = body;
            check.Click += (sender, args) => Check(false);
            apply.Click += Apply;
            ContentRendered += (sender, args) => Check(true);
            Closed += (sender, args) => { if (checking != null) checking.Cancel(); };
        }

        async void Check(bool opening)
        {
            if (checking != null) return;
            var request = new CancellationTokenSource();
            checking = request;
            check.IsEnabled = false;
            SetStatus("Checking for a compatible BIM TD update...");
            try
            {
                var result = await Task.Run(() => {
                    if (opening)
                    {
                        var local = updater.InspectInstalled();
                        if (local.CanApply) return local;
                    }
                    return updater.Check(request.Token);
                });
                if (!request.IsCancellationRequested) ShowResult(result);
            }
            catch (Exception ex)
            {
                if (request.IsCancellationRequested) return;
                string error = "Could not check for updates. " + ex.Message;
                try
                {
                    var local = updater.InspectInstalled();
                    if (local.CanApply) ShowResult(local, error + "\n");
                    else SetStatus(error);
                }
                catch (Exception validation) { SetStatus(error + "\n" + validation.Message); }
            }
            finally
            {
                checking = null;
                request.Dispose();
                check.IsEnabled = true;
            }
        }

        void Apply(object sender, RoutedEventArgs args)
        {
            try
            {
                var current = updater.InspectInstalled();
                if (current.CanApply && current.PendingHash == pendingHash) DialogResult = true;
                else ShowResult(current, "The installed revision changed. ");
            }
            catch (Exception ex) { SetStatus("Could not verify the update. " + ex.Message); }
        }

        void ShowResult(EngineUpdateStatus result, string prefix = "")
        {
            SetStatus(prefix + result.Message);
            pendingHash = result.PendingHash;
            if (!result.CanApply) return;
            if (applyInDialog) apply.Visibility = Visibility.Visible;
            else status.Text += " Close this dialog and click Reload.";
        }

        void SetStatus(string text)
        {
            pendingHash = null;
            apply.Visibility = Visibility.Collapsed;
            status.Text = text;
        }
    }
}

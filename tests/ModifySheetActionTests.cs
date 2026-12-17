using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BimTd.Revit;

class ModifySheetActionTests
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T) yield return (T)child;
            foreach (var value in Descendants<T>(child)) yield return value;
        }
    }

    static Button Card(Window window, string verb)
    {
        return Descendants<Button>(window).Single(button =>
            AutomationProperties.GetName(button).StartsWith(verb, StringComparison.OrdinalIgnoreCase) ||
            Convert.ToString(button.Content).StartsWith(verb, StringComparison.OrdinalIgnoreCase) ||
            Descendants<TextBlock>(button).Any(text => text.Text.StartsWith(verb, StringComparison.OrdinalIgnoreCase)));
    }

    static void Capture(Window window, string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var content = (FrameworkElement)window.Content;
        var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        var capture = new DrawingVisual();
        using (var context = capture.RenderOpen())
        {
            context.DrawRectangle(window.Background ?? Brushes.White, null, bounds);
            context.DrawRectangle(new VisualBrush(content), null, bounds);
        }
        var image = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), 96, 96, PixelFormats.Pbgra32);
        image.Render(capture);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(path)) encoder.Save(stream);
    }

    static void Press(Window window, Key key)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var code = new IntPtr(KeyInterop.VirtualKeyFromKey(key));
        Check(PostMessage(hwnd, 0x0100, code, new IntPtr(1)), "Could not send key down.");
        Check(PostMessage(hwnd, 0x0101, code, new IntPtr(unchecked((int)0xc0000001))), "Could not send key up.");
    }

    static void Invoke(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        var provider = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);
        provider.Invoke();
    }

    static void Inspect(Window window, string path)
    {
        window.UpdateLayout();
        Check(window.Title == "bimTD - Modify Sheets", "Unexpected dialog title.");
        var export = Card(window, "Export");
        var rename = Card(window, "Modify Sheet");
        var left = export.TranslatePoint(new Point(), window);
        var right = rename.TranslatePoint(new Point(), window);
        Check(Math.Abs(left.Y - right.Y) < 2 && left.X + export.ActualWidth <= right.X, "Cards are not side by side.");
        Check(export.ActualHeight > 40 && Math.Abs(export.ActualHeight - rename.ActualHeight) < 2, "Cards have inconsistent sizing.");
        Check(export.Focusable && rename.Focusable && export.IsTabStop && rename.IsTabStop, "Cards must be keyboard accessible.");
        Capture(window, path);
    }

    static void Scenario(string name, bool accepted, bool expectExport, Action<Window> act)
    {
        var window = new ModifySheetActionWindow { Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
        Exception fault = null;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        var dispatcher = Dispatcher.CurrentDispatcher;
        DispatcherUnhandledExceptionEventHandler failed = (s, e) =>
        {
            fault = e.Exception;
            e.Handled = true;
            window.Close();
        };
        timeout.Tick += (s, e) =>
        {
            timeout.Stop();
            fault = new Exception("The dialog did not respond.");
            window.Close();
        };
        window.ContentRendered += (s, e) => dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => act(window)));
        dispatcher.UnhandledException += failed;
        try
        {
            timeout.Start();
            var result = window.ShowDialog() == true;
            if (fault != null) throw new Exception(name, fault);
            Check(result == accepted, name + " returned the wrong modal result.");
            if (result) Check(window.ExportSelected == expectExport, name + " selected the wrong action.");
            Console.WriteLine("PASS " + name);
        }
        finally
        {
            timeout.Stop();
            dispatcher.UnhandledException -= failed;
            window.Close();
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Scenario("Export card", true, true, window =>
            {
                Inspect(window, args.FirstOrDefault());
                Invoke(Card(window, "Export"));
            });
            Scenario("Rename card at minimum width", true, false, window =>
            {
                window.Width = window.MinWidth;
                Inspect(window, null);
                Invoke(Card(window, "Modify Sheet"));
            });
            Scenario("Tab from Export to Rename and press Space", true, false, window =>
            {
                var left = Card(window, "Export");
                var right = Card(window, "Modify Sheet");
                Check(left.Focus(), "Could not focus Export.");
                Press(window, Key.Tab);
                window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    Check(right.IsKeyboardFocused, "Tab did not reach Rename.");
                    Press(window, Key.Space);
                }));
            });
            Scenario("Enter on Export", true, true, window =>
            {
                Check(Card(window, "Export").Focus(), "Could not focus Export.");
                Press(window, Key.Enter);
            });
            Scenario("Escape from Rename", false, false, window =>
            {
                Check(Card(window, "Modify Sheet").Focus(), "Could not focus Rename.");
                Press(window, Key.Escape);
            });
            Scenario("Cancel button", false, false, window => Invoke(Card(window, "Cancel")));
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}

#if STANDALONE_ACTION_QA
namespace BimTd.Revit
{
    internal static class ModifySheetsCommand { internal const string ButtonName = "Modify Sheets"; }
}
#endif

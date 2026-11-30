using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BimTd.Revit;

class InformationWindowTests
{
    static readonly Version Installed = new Version(0, 3, 1, 0);

    static void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    static void WaitFor(Func<bool> condition)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            if (timer.Elapsed > TimeSpan.FromSeconds(12)) throw new Exception("Timed out waiting for Information.");
            Thread.Sleep(5);
        }
    }

    static IEnumerable<TextBlock> VisibleText(DependencyObject parent)
    {
        var item = parent as TextBlock;
        if (item != null && item.IsVisible) yield return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            foreach (var child in VisibleText(VisualTreeHelper.GetChild(parent, i))) yield return child;
    }

    static bool HasText(Window window, string text)
    {
        return VisibleText(window).Any(item => item.Text.Contains(text));
    }

    static bool ProbeFinished(InformationWindow window)
    {
        return typeof(InformationWindow).GetField("request", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window) == null;
    }

    static InformationWindow Open(Func<CancellationToken, Version> lookup)
    {
        var window = new InformationWindow(Installed, lookup) {
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000
        };
        window.Show();
        return window;
    }

    static void Capture(Window window, string path)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(window.Background, null, bounds);
            dc.DrawRectangle(new VisualBrush(content), null, bounds);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
    }

    [STAThread]
    static void Main(string[] args)
    {
        var waiting = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var window = Open(token => {
            waiting.Set();
            release.Wait(token);
            return new Version(0, 3, 2, 0);
        });
        WaitFor(() => waiting.IsSet);
        Check(window.Title == "BIM TD - Information" && HasText(window, "Version: 0.3.1") && HasText(window, "Author: Tuan Dat Phan"),
            "Installed details stay visible and responsive while the index is pending");
        Check(!HasText(window, "To install it"), "No update notice before a verified result");
        release.Set();
        WaitFor(() => HasText(window, "BIM TD 0.3.2 is available."));
        Check(HasText(window, "BIM TD → MCP → Update") && HasText(window, "keep using this version"), "Notice gives the ribbon location and makes installation optional");
        if (args.Length > 0) Capture(window, args[0]);
        window.Close();

        var offline = new ManualResetEventSlim();
        window = Open(token => { offline.Set(); throw new IOException("Offline"); });
        WaitFor(() => offline.IsSet && ProbeFinished(window));
        Check(HasText(window, "Author:") && !HasText(window, "available.") && !HasText(window, "Offline"), "Offline leaves only installed information");
        window.Close();

        var started = new ManualResetEventSlim();
        var cancelled = new ManualResetEventSlim();
        window = Open(token => { started.Set(); token.WaitHandle.WaitOne(); cancelled.Set(); return null; });
        WaitFor(() => started.IsSet);
        window.Close();
        WaitFor(() => cancelled.IsSet);
        Check(!window.IsVisible, "Closing cancels the background check");

        var expired = new ManualResetEventSlim();
        window = Open(token => {
            token.WaitHandle.WaitOne();
            expired.Set();
            return new Version(99, 0, 0);
        });
        WaitFor(() => expired.IsSet && ProbeFinished(window));
        Check(HasText(window, "Version: 0.3.1") && !HasText(window, "available."), "A timed-out request leaves the dialog usable and discards a late result");
        window.Close();
    }
}

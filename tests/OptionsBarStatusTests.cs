using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BimTd.Revit;
class OptionsBarStatusTests
{
    static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); }
    [STAThread]
    static void Main()
    {
        Check(OptionsBarStatus.Notice("0.3.64","0.3.65",false)==" | bimTD 0.3.64  |  Version 0.3.65 available  →  About > Update","Versions and update path");
        Check(OptionsBarStatus.Notice("0.3.64",null,false)==" | bimTD 0.3.64","Offline version is not an update claim");
        Check(OptionsBarStatus.Text(true, "2023") == "MCP Status: Connected | Revit: 2023", "connected MCP status uses one line with a pipe separator");
        Check(OptionsBarStatus.Text(false, "2027") == "MCP Status: Disconnected | Revit: 2027", "disconnected MCP status uses the supplied host version");
        Check(OptionsBarStatus.Text(false, "2025", true) == "MCP Status: Waiting for client | Revit: 2025", "listening without a desktop");
        Check(OptionsBarStatus.HasSpace(1920, 26, 320, 0), "status fits at the far left edge");
        Check(!OptionsBarStatus.HasSpace(400, 26, 320, 300), "status hides instead of covering native controls");
        Check(!OptionsBarStatus.HasSpace(180, 26, 320, 0), "status hides in a narrow window");
        Check(!OptionsBarStatus.HasSpace(1920, 0, 320, 135), "status hides when Options Bar is collapsed");
        CheckOverlay();
    }

    static void CheckOverlay()
    {
        using (var parent = new HwndSource(new HwndSourceParameters("Options Bar QA", 340, 26)))
        using (var overlay = OptionsBarStatus.CreateOverlay(parent.Handle, "MCP Status: test"))
        {
            Check((GetWindowLong(overlay.Handle, -20) & 0x00080000) != 0, "status uses a layered native child");
            Check(overlay.CompositionTarget.BackgroundColor == Colors.Transparent, "the native child backing is transparent");
            var border = (Border)overlay.RootVisual;
            var label = (TextBlock)border.Child;
            OptionsBarStatus.SetStatusText(label, true, "2025", true);
            var state = label.Inlines.OfType<Run>().ElementAt(1);
            Check(((SolidColorBrush)label.Foreground).Color == Colors.WhiteSmoke &&
                ((SolidColorBrush)state.Foreground).Color == Color.FromRgb(22, 163, 74) &&
                state.FontWeight == FontWeights.Bold, "dark bar keeps white text and a bold green state");
            OptionsBarStatus.AppendNotice(label,OptionsBarStatus.Notice("0.3.67",null,false),true);
            Check(((SolidColorBrush)label.Inlines.LastInline.Foreground).Color==Color.FromRgb(255,176,88),"Dark background orange version");
            OptionsBarStatus.SetStatusText(label, false, "2025", false);
            OptionsBarStatus.AppendNotice(label,OptionsBarStatus.Notice("0.3.67",null,false),false);
            Check(((SolidColorBrush)label.Inlines.LastInline.Foreground).Color==Color.FromRgb(198,90,17) &&
                ((Run)label.Inlines.LastInline).Text=="bimTD 0.3.67","Light background orange version");
            OptionsBarStatus.SetStatusText(label, false, "2025", false);
            state = label.Inlines.OfType<Run>().ElementAt(1);
            Check(((SolidColorBrush)label.Foreground).Color == Colors.Black &&
                ((SolidColorBrush)state.Foreground).Color == Color.FromRgb(220, 38, 38),
                "light bar keeps black text and a red state");

            border.Measure(new Size(320, 24));
            border.Arrange(new Rect(0, 0, 320, 24));
            var bitmap = new RenderTargetBitmap(320, 24, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(border);
            var pixels = new byte[320 * 24 * 4];
            bitmap.CopyPixels(pixels, 320 * 4, 0);
            Check(pixels[3] == 0 && pixels[pixels.Length - 1] == 0 &&
                pixels.Where((value, index) => index % 4 == 3 && value > 0).Any(),
                "rendered glyphs have alpha and leave unpainted pixels transparent");
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(IntPtr hwnd, int index);
}

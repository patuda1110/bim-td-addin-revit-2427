using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;

namespace BimTd.Revit
{
    // Optional Windows presentation; never replace or resize Revit's native controls.
    internal sealed class OptionsBarStatus : IDisposable
    {
        readonly string tabName;
        internal OptionsBarStatus(string tabName) { this.tabName = tabName; }

        IntPtr host;
        HwndSource statusOverlay;
        TextBlock statusText;
        IntPtr label { get { return statusOverlay == null || statusOverlay.IsDisposed ? IntPtr.Zero : statusOverlay.Handle; } }
        bool? lastDarkBackground;
        DateTime lastRefresh;
        string lastText;
        const string Prefix = "MCP Status: ";
        object ribbon;
        object bimTab;
        EventInfo tabActivated, tabDeactivated;
        bool bimSelected;
        IntPtr mainWindow;
        bool lastConnected, lastWaiting;
        static string State(bool connected, bool waiting)
        { return connected ? "Connected" : waiting ? "Waiting for client" : "Disconnected"; }
        internal string Installed,Available;
        string lastYear;
        internal static string Notice(string installed,string available,bool compact)
        {
            if (String.IsNullOrEmpty(installed)) return "";
            string current=" | bimTD "+installed;
            if (String.IsNullOrEmpty(available)) return current;
            return current+"  |  "+(compact ? available : "Version "+available+" available")+"  →  About > Update";
        }
        internal static string Text(bool connected, string year, bool waiting = false)
        { return Prefix + State(connected, waiting) + " | Revit: " + year; }

        internal static bool HasSpace(int width, int height, int reservedWidth, int occupiedRight)
        { return height > 0 && 8 + reservedWidth <= width && occupiedRight <= 8; }

        internal void Update(IntPtr main, bool connected, string year, bool waiting = false)
        {
            mainWindow = main; lastConnected = connected; lastWaiting = waiting; lastYear = year;
            EnsureRibbonWatcher();
            if (!bimSelected)
            {
                if (IsWindow(label)) ShowWindow(label, 0);
                return;
            }
            if ((DateTime.UtcNow - lastRefresh).TotalMilliseconds < 300) return;
            lastRefresh = DateTime.UtcNow;
            if (main == IntPtr.Zero || !IsWindow(main)) return;
            if (!IsWindow(host))
            {
                Release();
                host = FindHost(main);
                if (host == IntPtr.Zero) return;
            }
            Rect client, screen;
            if (!GetClientRect(host, out client) || !GetWindowRect(host, out screen)) return;
            var scale=Math.Max(1, GetDpiForWindow(host) / 96.0);
            int availableWidth=(int)((client.Right-8)/scale);
            int reserve=(int)Math.Ceiling((availableWidth>=875 ? 875 : availableWidth>=720 ? 720 : availableWidth>=470 ? 470 : 320)*scale);
            int baseWidth=(int)Math.Ceiling(320*scale);
            int occupiedRight = 0;
            EnumChildWindows(host, (window, unused) =>
            {
                if (window == label || !IsWindowVisible(window)) return true;
                Rect bounds;
                var className = new StringBuilder(128);
                GetClassName(window, className, className.Capacity);
                if (className.ToString() == "#32770") return true;
                if (className.ToString().Equals("Static", StringComparison.OrdinalIgnoreCase))
                {
                    var caption = new StringBuilder(256);
                    GetWindowText(window, caption, caption.Capacity);
                    if (String.IsNullOrWhiteSpace(caption.ToString())) return true;
                }
                if (GetWindowRect(window, out bounds) && bounds.Right > screen.Left + 8 && bounds.Left < screen.Left + 8 + reserve)
                {
                    if (bounds.Left-screen.Left-8<baseWidth) occupiedRight=Math.Max(occupiedRight,bounds.Right-screen.Left);
                    else reserve=Math.Min(reserve,bounds.Left-screen.Left-8);
                }
                return true;
            }, IntPtr.Zero);
            var notice=Notice(reserve>=470*scale ? Installed : null,reserve>=720*scale ? Available : null,reserve<875*scale);
            var text=Text(connected,year,waiting)+notice;
            bool show = IsWindowVisible(host) && HasSpace(client.Right, client.Bottom, reserve, occupiedRight);
            if (!show)
            {
                if (IsWindow(label)) ShowWindow(label, 0);
                return;
            }
            if (!IsWindow(label))
            {
                if (statusOverlay != null) statusOverlay.Dispose();
                statusOverlay = CreateOverlay(host, text);
                statusText = (TextBlock)((Border)statusOverlay.RootVisual).Child;
                lastText = null;
            }
            bool? dark = BackgroundIsDark(host, client.Bottom / 2);
            if (text != lastText || dark != lastDarkBackground)
            {
                SetWindowText(label, text);
                SetStatusText(statusText, connected, year, dark, waiting);
                AppendNotice(statusText,notice,dark);
                lastText = text; lastDarkBackground = dark;
            }
            int lineHeight = (int)Math.Round(20 * Math.Max(1, GetDpiForWindow(host) / 96.0));
            SetWindowPos(label, IntPtr.Zero, 8, Math.Max(0, (client.Bottom - lineHeight) / 2),
                reserve, Math.Min(client.Bottom, lineHeight), 0x0054);
        }

        internal static HwndSource CreateOverlay(IntPtr parent, string caption)
        {
            // Use a child layered window so the native bar is visible through every pixel outside the text.
            var source = new HwndSource(new HwndSourceParameters(caption, 1, 1) {
                ParentWindow = parent, WindowStyle = 0x40000000,
                ExtendedWindowStyle = 0x08000020, UsesPerPixelTransparency = true
            });
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            source.RootVisual = new Border {
                IsHitTestVisible = false, Child = new TextBlock {
                    FontFamily = new FontFamily("Segoe UI"), FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap
                }
            };
            return source;
        }

        internal static void AppendNotice(TextBlock label, string notice, bool? dark)
        {
            if (String.IsNullOrEmpty(notice)) return;
            var parts=notice.Split(new[]{"  |  "},StringSplitOptions.None);
            var accent=new SolidColorBrush(dark==true ? Color.FromRgb(255,176,88) : Color.FromRgb(198,90,17));
            label.Inlines.Add(new Run(" | "));
            label.Inlines.Add(new Run(parts[0].Substring(3)) { FontWeight=FontWeights.SemiBold, Foreground=accent });
            if (parts.Length==2)
            {
                label.Inlines.Add(new Run("  |  "));
                label.Inlines.Add(new Run(parts[1]) { FontWeight=FontWeights.SemiBold, Foreground=accent });
            }
        }

        internal static void SetStatusText(TextBlock target, bool connected, string year, bool? darkBackground, bool waiting = false)
        {
            target.Foreground = darkBackground.HasValue
                ? (darkBackground.Value ? Brushes.WhiteSmoke : Brushes.Black)
                : SystemColors.WindowTextBrush;
            target.Inlines.Clear();
            target.Inlines.Add(new Run(Prefix));
            target.Inlines.Add(new Run(State(connected, waiting)) {
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(connected ? Color.FromRgb(22, 163, 74) : waiting ? Color.FromRgb(198, 90, 17) : Color.FromRgb(220, 38, 38))
            });
            target.Inlines.Add(new Run(" | Revit: " + year));
        }

        static bool? BackgroundIsDark(IntPtr window, int y)
        {
            IntPtr dc = GetDC(window);
            if (dc == IntPtr.Zero) return null;
            uint sample;
            try { sample = GetPixel(dc, 3, y); }
            finally { ReleaseDC(window, dc); }
            if (sample == UInt32.MaxValue) return null;
            int red = (int)(sample & 255), green = (int)((sample >> 8) & 255), blue = (int)((sample >> 16) & 255);
            return (red * 2126 + green * 7152 + blue * 722) < 128 * 10000;
        }

        static IntPtr FindHost(IntPtr main)
        {
            Rect mainBounds;
            if (!GetWindowRect(main, out mainBounds)) return IntPtr.Zero;
            double scale = Math.Max(1, GetDpiForWindow(main) / 96.0);
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(main, (window, unused) =>
            {
                Rect bounds;
                var name = new StringBuilder(128);
                GetClassName(window, name, name.Capacity);
                if (IsWindowVisible(window) && name.ToString().StartsWith("Afx:ControlBar:", StringComparison.Ordinal)
                    && GetWindowRect(window, out bounds)
                    && bounds.Right - bounds.Left >= (mainBounds.Right - mainBounds.Left) * .75
                    && bounds.Bottom - bounds.Top >= 18 * scale && bounds.Bottom - bounds.Top <= 60 * scale
                    && bounds.Top >= mainBounds.Top + 60 * scale && bounds.Bottom < mainBounds.Top + 450 * scale)
                { found = window; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        internal static IDisposable ShowPickNote(IntPtr main, string single, string multiple)
        {
            return new PickNote(main, single, multiple);
        }

        sealed class PickNote : IDisposable
        {
            const uint GetCheck = 0x00F0, SetCheck = 0x00F1, CommandMessage = 0x0111, GetFont = 0x0031, SetFont = 0x0030;
            readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 60 };
            readonly IntPtr main;
            readonly string single, multiple;
            IntPtr host, checkBox, note;
            Rect lastBounds;
            bool initialized;
            string lastNote;

            internal PickNote(IntPtr main, string single, string multiple)
            {
                this.main = main;
                this.single = single;
                this.multiple = multiple;
                timer.Tick += Refresh;
                timer.Start();
            }

            void Refresh(object sender, EventArgs args)
            {
                try { RefreshNote(); }
                catch (Exception error)
                {
                    System.Diagnostics.Debug.WriteLine("bimTD selection note: " + error.Message);
                    Dispose();
                }
            }

            void RefreshNote()
            {
                if (!IsWindowVisible(checkBox))
                {
                    if (!IsWindowVisible(host)) host = FindHost(main);
                    if (host == IntPtr.Zero) return;
                    EnumChildWindows(host, (window, unused) =>
                    {
                        if (!IsWindowVisible(window)) return true;
                        var type = new StringBuilder(64);
                        var text = new StringBuilder(256);
                        GetClassName(window, type, type.Capacity);
                        GetWindowText(window, text, text.Capacity);
                        string caption = text.ToString();
                        if (type.ToString().StartsWith("HwndWrapper[", StringComparison.Ordinal) &&
                            caption.StartsWith(Prefix, StringComparison.Ordinal))
                            ShowWindow(window, 0);
                        if (type.ToString() == "Button" && caption.Replace("&", "").Trim() == "Multiple")
                            checkBox = window;
                        return true;
                    }, IntPtr.Zero);
                }
                if (!IsWindowVisible(checkBox))
                {
                    if (IsWindowVisible(note)) ShowWindow(note, 0);
                    return;
                }
                if (!initialized)
                {
                    if (!IsWindowEnabled(checkBox)) return;
                    initialized = true;
                    if (IsChecked())
                    {
                        // Set the native check state without activating its dialog, then notify the Options Bar (BN_CLICKED).
                        SendMessage(checkBox, SetCheck, IntPtr.Zero, IntPtr.Zero);
                        SendMessage(GetParent(checkBox), CommandMessage, new IntPtr(GetDlgCtrlID(checkBox) & 0xFFFF), checkBox);
                    }
                }

                Rect hostBounds, client, checkBounds;
                if (!GetWindowRect(host, out hostBounds) || !GetClientRect(host, out client) ||
                    !GetWindowRect(checkBox, out checkBounds)) return;
                int right = checkBounds.Right;
                var parent = GetParent(checkBox);
                EnumChildWindows(parent, (window, unused) =>
                {
                    Rect bounds;
                    if (GetParent(window) == parent && IsWindowVisible(window) && GetWindowRect(window, out bounds) &&
                        bounds.Bottom > checkBounds.Top && bounds.Top < checkBounds.Bottom)
                        right = Math.Max(right, bounds.Right);
                    return true;
                }, IntPtr.Zero);
                double scale = Math.Max(1, GetDpiForWindow(host) / 96.0);
                int x = right - hostBounds.Left + (int)Math.Round(8 * scale);
                int width = (int)Math.Round(365 * scale);
                if (x + width > client.Right)
                {
                    if (IsWindowVisible(note)) ShowWindow(note, 0);
                    return;
                }
                if (!IsWindow(note))
                {
                    note = CreateWindowEx(0, "Static", "", 0x40000200, 0, 0, 0, 0,
                        host, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (note == IntPtr.Zero) return;
                    SendMessage(note, SetFont, SendMessage(checkBox, GetFont, IntPtr.Zero, IntPtr.Zero), new IntPtr(1));
                    lastNote = null;
                }
                string textToShow = IsChecked() ? multiple : single;
                if (textToShow != lastNote)
                {
                    SetWindowText(note, textToShow);
                    lastNote = textToShow;
                }
                int y = checkBounds.Top - hostBounds.Top;
                int height = checkBounds.Bottom - checkBounds.Top;
                if (!IsWindowVisible(note) || lastBounds.Left != x || lastBounds.Top != y ||
                    lastBounds.Right != width || lastBounds.Bottom != height)
                {
                    SetWindowPos(note, IntPtr.Zero, x, y, width, height, 0x0050);
                    lastBounds = new Rect { Left = x, Top = y, Right = width, Bottom = height };
                }
            }

            bool IsChecked()
            {
                return SendMessage(checkBox, GetCheck, IntPtr.Zero, IntPtr.Zero) == new IntPtr(1);
            }

            public void Dispose()
            {
                timer.Stop();
                timer.Tick -= Refresh;
                timer.Dispose();
                if (IsWindow(note)) DestroyWindow(note);
                note = IntPtr.Zero;
            }
        }

        void Release()
        {
            if (statusOverlay != null) { statusOverlay.Dispose(); statusOverlay = null; }
            statusText = null; host = IntPtr.Zero; lastText = null; lastDarkBackground = null;
        }
        void EnsureRibbonWatcher()
        {
            if (bimTab != null) return;
            var manager = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Autodesk.Windows.ComponentManager", false)).FirstOrDefault(t => t != null);
            if (manager == null) return;
            ribbon = manager.GetProperty("Ribbon", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
            if (ribbon == null) return;
            var tabs = (System.Collections.IEnumerable)ribbon.GetType().GetProperty("Tabs").GetValue(ribbon, null);
            bimTab = tabs.Cast<object>().FirstOrDefault(t => Equals(t.GetType().GetProperty("Title").GetValue(t, null), tabName));
            if (bimTab == null) return;
            bimSelected = (bool)bimTab.GetType().GetProperty("IsActive").GetValue(bimTab, null);
            tabActivated = bimTab.GetType().GetEvent("Activated");
            tabDeactivated = bimTab.GetType().GetEvent("Deactivated");
            if (tabActivated != null) tabActivated.AddEventHandler(bimTab, new EventHandler(OnTabActivated));
            if (tabDeactivated != null) tabDeactivated.AddEventHandler(bimTab, new EventHandler(OnTabDeactivated));
        }
        void OnTabActivated(object sender, EventArgs args)
        {
            bimSelected = true;
            lastRefresh = DateTime.MinValue;
            try { Update(mainWindow, lastConnected, lastYear, lastWaiting); }
            catch (Exception ex)
            {
                if (IsWindow(label)) ShowWindow(label, 0);
                System.Diagnostics.Debug.WriteLine("bimTD status visibility: " + ex.Message);
            }
        }
        void OnTabDeactivated(object sender, EventArgs args)
        {
            bimSelected = false;
            if (IsWindow(label)) ShowWindow(label, 0);
        }
        public void Dispose()
        {
            if (bimTab != null)
            {
                if (tabActivated != null) tabActivated.RemoveEventHandler(bimTab, new EventHandler(OnTabActivated));
                if (tabDeactivated != null) tabDeactivated.RemoveEventHandler(bimTab, new EventHandler(OnTabDeactivated));
            }
            tabActivated = null; tabDeactivated = null; bimTab = null; ribbon = null;
            Release();
        }
        delegate bool EnumProc(IntPtr window, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect bounds);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect bounds);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
        [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int extendedStyle, string className, string text, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowText(IntPtr window, string text);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    }
}

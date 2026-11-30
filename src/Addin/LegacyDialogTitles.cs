using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BimTd.Revit
{
    // Compatibility for already-loaded loader dialogs until a future Revit session.
    internal sealed class LegacyDialogTitles : IDisposable
    {
        readonly WinEvent callback;
        GCHandle callbackRoot;
        IntPtr hook;
        bool disposed;
        internal LegacyDialogTitles()
        {
            callback = OnShown;
            callbackRoot = GCHandle.Alloc(callback);
            hook = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, callback,
                (uint)System.Diagnostics.Process.GetCurrentProcess().Id, 0, 0);
            if (hook == IntPtr.Zero)
            {
                callbackRoot.Free();
                throw new System.ComponentModel.Win32Exception("Unable to initialize BIM TD legacy dialog title compatibility.");
            }
        }
        internal static string Normalize(string title)
        {
            const string prefix = "BIM TD - ";
            if (title == null || !title.StartsWith(prefix, StringComparison.Ordinal)) return title;
            string name = title.Substring(prefix.Length);
            while (name.StartsWith(prefix, StringComparison.Ordinal) || name.StartsWith("BIM TD — ", StringComparison.Ordinal))
                name = name.Substring(9);
            switch (name)
            {
                case "Reload": case "Information": case "Connect": case "Disconnect": case "Status":
                    return prefix + name;
                default: return title;
            }
        }
        void OnShown(IntPtr handle, uint eventId, IntPtr window, int objectId, int childId, uint threadId, uint time)
        {
            if (disposed || objectId != 0 || childId != 0 || window == IntPtr.Zero) return;
            try
            {
                var name = new StringBuilder(128);
                GetClassName(window, name, name.Capacity);
                if (name.ToString() != "#32770") return;
                var caption = new StringBuilder(512);
                GetWindowText(window, caption, caption.Capacity);
                var original = caption.ToString(); var normalized = Normalize(original);
                if (normalized != original) SetWindowText(window, normalized);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("BIM TD dialog title: " + ex.Message); }
        }
        public void Dispose()
        {
            disposed = true;
            if (hook != IntPtr.Zero && !UnhookWinEvent(hook))
                throw new System.ComponentModel.Win32Exception("Unable to release the BIM TD dialog title hook. Cleanup must be retried before loading another engine.");
            hook = IntPtr.Zero;
            if (callbackRoot.IsAllocated) callbackRoot.Free();
        }
        delegate void WinEvent(IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint threadId, uint time);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWinEventHook(uint firstEvent, uint lastEvent, IntPtr module, WinEvent callback, uint processId, uint threadId, uint flags);
        [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowText(IntPtr window, string text);
    }
}

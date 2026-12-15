using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;

internal static class CleanupWorker
{
    [STAThread]
    static int Main(string[] args)
    {
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        int year;
        if (args.Length != 2 || !int.TryParse(args[0], out year) || year < 2024 || year > 2027) return 2;
        try
        {
            string root = Path.GetFullPath(args[1]);
            var timeout = Stopwatch.StartNew();
            using (var user = WindowsIdentity.GetCurrent())
            using (var single = new Mutex(false, @"Local\bimTD.Cleanup." + user.User.Value + "." + year))
            using (var install = new Mutex(false, @"Global\bimTD.Setup." + user.User.Value))
            {
                if (!Acquire(single)) return 0;
                while (timeout.Elapsed < TimeSpan.FromHours(12))
                {
                    Thread.Sleep(TimeSpan.FromMinutes(1));
                    if (!Acquire(install)) continue;
                    try
                    {
                        if (!String.Equals(root, OldPackages.RegisteredPackage(year), StringComparison.OrdinalIgnoreCase)) return 0;
                        var pending = Path.Combine(Environment.GetEnvironmentVariable("APPDATA"), "bimTD", "Setup", "previous-" + year + ".txt");
                        var folders = File.Exists(pending) ? File.ReadAllLines(pending) : new string[0];
                        bool locked = false, complete = true;
                        foreach (var folder in folders.Length == 0 ? new string[] { null } : folders)
                        {
                            bool retry;
                            var warning = OldPackages.Clean(year, root, folder, out retry);
                            locked |= retry;
                            complete &= warning.Length == 0;
                        }
                        if (complete && File.Exists(pending)) File.Delete(pending);
                        if (!locked) return 0;
                    }
                    finally { install.ReleaseMutex(); }
                }
            }
        }
        catch (Exception e) { Trace.WriteLine(e.Message); return 1; }
        return 0;
    }

    static bool Acquire(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }
}

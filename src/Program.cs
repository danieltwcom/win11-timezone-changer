// Time Zone Changer - standalone Windows 11 tray app entry point.
// Compiles with the .NET Framework 4.x C# compiler (C# 5 syntax) - see build.ps1.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace TimeZoneChanger
{
    static class Program
    {
        const string MutexName = "Local\\TimeZoneChanger_SingleInstance";
        const string ShowEventName = "Local\\TimeZoneChanger_ShowWindow";

        [STAThread]
        static int Main(string[] args)
        {
            // Headless CLI automation modes: /set "<Zone ID>" or /home
            int? cliResult = TryHandleCli(args);
            if (cliResult.HasValue) return cliResult.Value;

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Already running: allow the existing instance to take foreground focus and show its window.
                    try
                    {
                        Native.AllowSetForegroundWindow(Native.ASFW_ANY);
                        using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName)) ev.Set();
                    }
                    catch { }
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                bool startHidden = args.Any(a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase));

                using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                {
                    MainForm form = new MainForm(startHidden);
                    RegisteredWaitHandle regWait = ThreadPool.RegisterWaitForSingleObject(showEvent, delegate
                    {
                        try
                        {
                            if (!form.IsDisposed && form.IsHandleCreated)
                                form.BeginInvoke(new Action(form.ShowFromTray));
                        }
                        catch { }
                    }, null, -1, false);

                    try
                    {
                        Application.Run(form);
                    }
                    finally
                    {
                        try { regWait.Unregister(null); } catch { }
                    }
                }
            }
            return 0;
        }

        // Supports:
        //   TimeZoneChanger.exe /set "Tokyo Standard Time"
        //   TimeZoneChanger.exe /set:"Tokyo Standard Time"
        //   TimeZoneChanger.exe /home
        static int? TryHandleCli(string[] args)
        {
            if (args == null || args.Length == 0) return null;

            string targetId = null;
            bool isHome = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a.Equals("/home", StringComparison.OrdinalIgnoreCase) ||
                    a.Equals("--home", StringComparison.OrdinalIgnoreCase))
                {
                    isHome = true;
                    break;
                }
                if ((a.Equals("/set", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("--set", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    targetId = args[i + 1];
                    break;
                }
                if (a.StartsWith("/set:", StringComparison.OrdinalIgnoreCase))
                {
                    targetId = a.Substring(5);
                    break;
                }
            }

            if (!isHome && targetId == null) return null;

            if (isHome)
            {
                Settings s = Settings.Load();
                if (string.IsNullOrWhiteSpace(s.HomeZone)) return 1;
                targetId = s.HomeZone;
            }

            // Validate against installed system time zones (case-insensitive ID lookup).
            IList<TimeZoneInfo> zones = TimeZoneInfo.GetSystemTimeZones();
            TimeZoneInfo match = zones.FirstOrDefault(
                z => string.Equals(z.Id, targetId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match == null) return 1;

            string error;
            bool cancelled;
            if (!TimeZoneHelper.ApplyTimeZone(match.Id, out error, out cancelled))
                return cancelled ? 2 : 1;

            // Update recent.txt so any running tray menu reflects the CLI switch.
            List<string> rec = Settings.LoadRecent(
                id => zones.Any(z => string.Equals(z.Id, id, StringComparison.OrdinalIgnoreCase)),
                null);
            rec.RemoveAll(x => string.Equals(x, match.Id, StringComparison.OrdinalIgnoreCase));
            rec.Insert(0, match.Id);
            Settings.SaveRecent(rec);
            return 0;
        }
    }
}

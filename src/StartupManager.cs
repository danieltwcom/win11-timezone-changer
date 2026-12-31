// Per-user Windows startup management (HKCU Run key) with migration from the legacy Task Scheduler entry.

using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TimeZoneChanger
{
    static class StartupManager
    {
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "TimeZoneChanger";
        const string LegacyTaskName = "TimeZoneChanger";

        static string ExpectedCommand()
        {
            return "\"" + Application.ExecutablePath + "\" /tray";
        }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key != null)
                    {
                        string val = key.GetValue(ValueName) as string;
                        if (!string.IsNullOrWhiteSpace(val)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        // Called once on launch:
        // 1. If launched elevated with a legacy v1.2 Task Scheduler entry, migrate it to HKCU\...\Run and remove the old task.
        // 2. If startup is already enabled and the exe path matches an older/moved copy, keep the path current only when
        //    the previous target no longer exists (so running a temporary download doesn't hijack an installed copy).
        public static void Initialize()
        {
            bool enabled = IsEnabled();

            if (TimeZoneHelper.IsElevated())
            {
                int code;
                string output;
                bool exists = TimeZoneHelper.RunProcessCapture(
                    Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                    "/query /tn \"" + LegacyTaskName + "\"", 8000, out code, out output) && code == 0;

                if (exists)
                {
                    // Migrate the old scheduled task to the standard per-user Run key.
                    string err;
                    if (!enabled) SetEnabled(true, out err);
                    TimeZoneHelper.RunProcessCapture(
                        Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                        "/delete /tn \"" + LegacyTaskName + "\" /f", 8000, out code, out output);
                    enabled = IsEnabled();
                }
            }

            if (enabled)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (key != null)
                        {
                            string currentVal = key.GetValue(ValueName) as string;
                            string expected = ExpectedCommand();
                            if (!string.Equals(currentVal, expected, StringComparison.OrdinalIgnoreCase))
                            {
                                string existingExe = ExtractExePath(currentVal);
                                if (string.IsNullOrEmpty(existingExe) || !File.Exists(existingExe))
                                    key.SetValue(ValueName, expected, RegistryValueKind.String);
                            }
                        }
                    }
                }
                catch { }
            }
        }

        public static bool SetEnabled(bool enable, out string error)
        {
            error = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null)
                    {
                        error = "Could not open the Windows Run registry key.";
                        return false;
                    }
                    if (enable)
                    {
                        key.SetValue(ValueName, ExpectedCommand(), RegistryValueKind.String);
                    }
                    else
                    {
                        if (key.GetValue(ValueName) != null)
                            key.DeleteValue(ValueName, false);

                        // Also clean up any legacy Task Scheduler entry if we have privileges.
                        if (TimeZoneHelper.IsElevated())
                        {
                            int code;
                            string output;
                            TimeZoneHelper.RunProcessCapture(
                                Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                                "/delete /tn \"" + LegacyTaskName + "\" /f", 8000, out code, out output);
                        }
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        static string ExtractExePath(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            string s = command.Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                return end > 1 ? s.Substring(1, end - 1) : null;
            }
            int sp = s.IndexOf(' ');
            return sp > 0 ? s.Substring(0, sp) : s;
        }
    }
}

// Time zone formatting, smart search, auto-timezone detection, and safe tzutil execution.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace TimeZoneChanger
{
    static class TimeZoneHelper
    {
        const int ProcessTimeoutMs = 15000;
        const string AutoTzRegPath = @"SYSTEM\CurrentControlSet\Services\tzautoupdate";

        // Common abbreviations, IANA names, and major cities that don't appear in Windows DisplayName.
        static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "UTC", "UTC GMT Zulu Coordinated Universal Time Etc/UTC" },
            { "GMT Standard Time", "GMT BST UK London Dublin Lisbon Europe/London" },
            { "W. Europe Standard Time", "CET CEST Berlin Zurich Amsterdam Rome Vienna Stockholm Europe/Berlin Europe/Zurich" },
            { "Romance Standard Time", "CET CEST Paris Brussels Madrid Copenhagen Europe/Paris Europe/Madrid" },
            { "Central European Standard Time", "CET CEST Warsaw Prague Budapest Europe/Warsaw" },
            { "GTB Standard Time", "EET EEST Athens Bucharest Europe/Athens" },
            { "FLE Standard Time", "EET EEST Helsinki Kyiv Kiev Riga Sofia Tallinn Europe/Helsinki" },
            { "Russian Standard Time", "MSK Moscow Russia Europe/Moscow" },
            { "Turkey Standard Time", "TRT Istanbul Turkey Europe/Istanbul" },
            { "Israel Standard Time", "IST IDT Jerusalem Tel Aviv Asia/Jerusalem" },
            { "Arabian Standard Time", "GST Dubai Abu Dhabi UAE Asia/Dubai" },
            { "India Standard Time", "IST India Mumbai Delhi Bangalore Bengaluru Kolkata Asia/Kolkata" },
            { "SE Asia Standard Time", "ICT WIB Bangkok Hanoi Jakarta Vietnam Thailand Ho Chi Minh Asia/Bangkok" },
            { "China Standard Time", "CST China Beijing Shanghai Shenzhen Guangzhou Hong Kong Asia/Shanghai Asia/Hong_Kong" },
            { "Taipei Standard Time", "CST Taiwan Taipei Asia/Taipei" },
            { "Singapore Standard Time", "SGT MYT PHT Singapore Kuala Lumpur Malaysia Manila Philippines Asia/Singapore" },
            { "W. Australia Standard Time", "AWST Perth Australia/Perth" },
            { "Tokyo Standard Time", "JST Japan Tokyo Osaka Kyoto Asia/Tokyo" },
            { "Korea Standard Time", "KST Korea Seoul Asia/Seoul" },
            { "AUS Eastern Standard Time", "AEST AEDT Sydney Melbourne Canberra Australia/Sydney" },
            { "E. Australia Standard Time", "AEST Brisbane Australia/Brisbane" },
            { "New Zealand Standard Time", "NZST NZDT Auckland Wellington Pacific/Auckland" },
            { "Hawaiian Standard Time", "HST Hawaii Honolulu Pacific/Honolulu" },
            { "Alaskan Standard Time", "AKST AKDT Alaska Anchorage America/Anchorage" },
            { "Pacific Standard Time", "PST PDT US West Coast San Francisco Los Angeles Seattle Vancouver Silicon Valley America/Los_Angeles" },
            { "US Mountain Standard Time", "MST Arizona Phoenix America/Phoenix" },
            { "Mountain Standard Time", "MST MDT Denver Salt Lake City Calgary America/Denver" },
            { "Central Standard Time", "CST CDT Chicago Dallas Houston Austin Mexico America/Chicago" },
            { "Eastern Standard Time", "EST EDT US East Coast New York NYC Boston Washington DC Miami Toronto America/New_York" },
            { "Atlantic Standard Time", "AST ADT Halifax America/Halifax" },
            { "E. South America Standard Time", "BRT Sao Paulo Rio Brazil America/Sao_Paulo" },
            { "Argentina Standard Time", "ART Buenos Aires Argentina America/Argentina/Buenos_Aires" }
        };

        public static string FormatOffset(TimeSpan offset)
        {
            return "UTC" + (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm");
        }

        public static string FormatTime(DateTime t, bool use12Hour, bool includeSeconds)
        {
            if (use12Hour)
                return t.ToString(includeSeconds ? "h:mm:ss tt" : "h:mm tt", CultureInfo.InvariantCulture);
            return t.ToString(includeSeconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
        }

        public static string TimeTemplate(bool use12Hour, bool includeSeconds)
        {
            if (use12Hour)
                return includeSeconds ? "00:00:00 PM" : "00:00 PM";
            return includeSeconds ? "00:00:00" : "00:00";
        }

        // "(UTC+08:00) Beijing, Chongqing, Hong Kong" -> "Beijing"
        // "(UTC-08:00) Pacific Time (US & Canada)"    -> "Pacific Time"
        // "(UTC) Coordinated Universal Time"         -> "UTC"
        public static string ShortName(TimeZoneInfo tz)
        {
            return ShortName(tz, 22);
        }

        public static string ShortName(TimeZoneInfo tz, int maxLen)
        {
            if (tz == null) return "";
            string n = tz.DisplayName ?? tz.Id ?? "";
            int p = n.IndexOf(") ");
            if (p >= 0) n = n.Substring(p + 2);
            n = n.Trim();

            if (n.Equals("Coordinated Universal Time", StringComparison.OrdinalIgnoreCase))
                n = "UTC";

            int comma = n.IndexOf(',');
            if (comma > 0) n = n.Substring(0, comma);

            // Strip trailing parenthetical qualifiers like "(US & Canada)" when text remains before it.
            int paren = n.IndexOf(" (");
            if (paren > 0) n = n.Substring(0, paren);

            n = n.Trim();
            if (maxLen >= 4 && n.Length > maxLen)
                n = n.Substring(0, maxLen - 1).TrimEnd() + "\u2026";
            return n;
        }

        // Fits cleanly within WinForms NotifyIcon.Text's 63-character maximum.
        public static string FormatTooltip(TimeZoneInfo currentTz, TimeZoneInfo homeTz, DateTime utcNow, bool use12Hour)
        {
            if (currentTz == null) return "Time Zone Changer";

            string sysTime = FormatTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, currentTz), use12Hour, false);
            if (homeTz == null)
            {
                string single = "System: " + sysTime + " " + ShortName(currentTz, 36);
                return single.Length > 63 ? single.Substring(0, 62) + "\u2026" : single;
            }

            string homeTime = FormatTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, homeTz), use12Hour, false);
            string sysPrefix = "System: " + sysTime + " ";
            string homePrefix = "Home: " + homeTime + " ";

            // 63 chars minus prefixes and 1 newline character, split evenly across both city names.
            int remaining = 63 - sysPrefix.Length - homePrefix.Length - 1;
            int perLineBudget = Math.Max(6, remaining / 2);

            string sysCity = ShortName(currentTz, perLineBudget);
            int homeBudget = Math.Max(6, remaining - sysCity.Length);
            string homeCity = ShortName(homeTz, homeBudget);

            string text = sysPrefix + sysCity + "\n" + homePrefix + homeCity;
            if (text.Length > 63) text = text.Substring(0, 62) + "\u2026";
            return text;
        }

        // Multi-token search across display name, ID, standard/daylight names, base & active offsets, and common aliases.
        public static bool MatchesFilter(TimeZoneInfo tz, string filter, DateTime utcNow)
        {
            if (tz == null) return false;
            if (string.IsNullOrWhiteSpace(filter)) return true;

            string[] tokens = filter.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return true;

            string alias;
            Aliases.TryGetValue(tz.Id, out alias);

            TimeSpan activeOff = tz.GetUtcOffset(utcNow);
            string offsetTokens = BuildOffsetSearchText(tz.BaseUtcOffset) + " " + BuildOffsetSearchText(activeOff);

            foreach (string token in tokens)
            {
                bool matched =
                    ContainsIgnoreCase(tz.DisplayName, token) ||
                    ContainsIgnoreCase(tz.Id, token) ||
                    ContainsIgnoreCase(tz.StandardName, token) ||
                    ContainsIgnoreCase(tz.DaylightName, token) ||
                    ContainsIgnoreCase(offsetTokens, token) ||
                    (alias != null && ContainsIgnoreCase(alias, token));

                if (!matched) return false;
            }
            return true;
        }

        static string BuildOffsetSearchText(TimeSpan off)
        {
            string sign = off < TimeSpan.Zero ? "-" : "+";
            TimeSpan d = off.Duration();
            int h = (int)d.TotalHours;
            int m = d.Minutes;

            // Support "+9", "+09", "+9:00", "+09:00", "UTC+9", "GMT+9", and half-hour offsets like "+5:30" / "+05:30".
            string hhmm = d.ToString(@"hh\:mm");
            string hmm = h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture);
            string hShort = m == 0
                ? sign + h.ToString(CultureInfo.InvariantCulture) + " " + sign + h.ToString("00", CultureInfo.InvariantCulture)
                : sign + hmm + " " + sign + hhmm;

            return string.Concat(
                "UTC", sign, hhmm, " ",
                "UTC", sign, hmm, " ",
                "UTC", sign, h.ToString(CultureInfo.InvariantCulture), " ",
                "GMT", sign, hhmm, " ",
                "GMT", sign, hmm, " ",
                "GMT", sign, h.ToString(CultureInfo.InvariantCulture), " ",
                hShort);
        }

        static bool ContainsIgnoreCase(string haystack, string needle)
        {
            return !string.IsNullOrEmpty(haystack) &&
                   haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        // Checks whether Windows "Set time zone automatically" service (tzautoupdate) is enabled.
        public static bool IsAutoTimeZoneEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(AutoTzRegPath, false))
                {
                    if (key == null) return false;
                    object start = key.GetValue("Start");
                    if (start is int)
                    {
                        // 4 = Disabled; 2 = Automatic, 3 = Manual (Windows Settings "On")
                        return ((int)start) != 4;
                    }
                }
            }
            catch { }
            return false;
        }

        // Disables Windows "Set time zone automatically" (tzautoupdate) so manual changes persist.
        public static bool DisableAutoTimeZone(out string error, out bool cancelled)
        {
            error = null;
            cancelled = false;
            try
            {
                if (IsElevated())
                {
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(AutoTzRegPath, true))
                    {
                        if (key != null) key.SetValue("Start", 4, RegistryValueKind.DWord);
                    }
                    int scCode;
                    string scOut;
                    RunProcessCapture(Path.Combine(Environment.SystemDirectory, "sc.exe"),
                        "stop tzautoupdate", ProcessTimeoutMs, out scCode, out scOut);
                    return true;
                }

                // Request one-time elevation via reg.exe to disable tzautoupdate.
                string regPath = Path.Combine(Environment.SystemDirectory, "reg.exe");
                string regArgs = @"add HKLM\" + AutoTzRegPath + " /v Start /t REG_DWORD /d 4 /f";
                int exitCode;
                if (!RunProcessElevated(regPath, regArgs, ProcessTimeoutMs, out exitCode, out error, out cancelled))
                    return false;
                if (exitCode != 0)
                {
                    error = "reg.exe exit code " + exitCode;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // Applies the time zone via tzutil.exe without elevation first, falling back to UAC elevation if restricted.
        public static bool ApplyTimeZone(string zoneId, out string error, out bool cancelled)
        {
            error = null;
            cancelled = false;

            if (string.IsNullOrWhiteSpace(zoneId) || zoneId.IndexOf('"') >= 0 || zoneId.IndexOf('\r') >= 0 || zoneId.IndexOf('\n') >= 0)
            {
                error = "Invalid time zone identifier.";
                return false;
            }

            string tzutil = Path.Combine(Environment.SystemDirectory, "tzutil.exe");
            string args = "/s \"" + zoneId + "\"";

            int exitCode;
            string output;
            bool ok = RunProcessCapture(tzutil, args, ProcessTimeoutMs, out exitCode, out output);
            if (ok && exitCode == 0) return true;

            string firstError = output.Trim().Length > 0 ? output.Trim() : "tzutil exit code " + exitCode;

            // If not already elevated, retry tzutil.exe with UAC elevation (e.g., when GPO restricts SeTimeZonePrivilege).
            if (!IsElevated())
            {
                int elevCode;
                string elevError;
                bool elevCancelled;
                if (RunProcessElevated(tzutil, args, ProcessTimeoutMs, out elevCode, out elevError, out elevCancelled))
                {
                    if (elevCode == 0) return true;
                    error = "Elevated tzutil exit code " + elevCode + " (" + firstError + ")";
                    return false;
                }
                cancelled = elevCancelled;
                error = elevCancelled ? null : (elevError ?? firstError);
                return false;
            }

            error = firstError;
            return false;
        }

        // Runs a process capturing stdout and stderr asynchronously to avoid both pipe deadlocks and ReadToEnd hangs.
        public static bool RunProcessCapture(string fileName, string arguments, int timeoutMs, out int exitCode, out string output)
        {
            exitCode = -1;
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(fileName, arguments);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                StringBuilder outBuf = new StringBuilder();
                StringBuilder errBuf = new StringBuilder();
                using (Process p = Process.Start(psi))
                {
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            lock (outBuf)
                            {
                                if (outBuf.Length > 0) outBuf.AppendLine();
                                outBuf.Append(e.Data);
                            }
                        }
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            lock (errBuf)
                            {
                                if (errBuf.Length > 0) errBuf.AppendLine();
                                errBuf.Append(e.Data);
                            }
                        }
                    };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(2000); } catch { }
                        output = Path.GetFileName(fileName) + " timed out.";
                        return false;
                    }
                    // Parameterless WaitForExit ensures both async stream handlers have flushed.
                    p.WaitForExit();
                    exitCode = p.ExitCode;
                    string stdOut, stdErr;
                    lock (outBuf) { stdOut = outBuf.ToString(); }
                    lock (errBuf) { stdErr = errBuf.ToString(); }
                    output = (stdOut + (stdOut.Length > 0 && stdErr.Length > 0 ? "\r\n" : "") + stdErr).Trim();
                    return true;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }

        static bool RunProcessElevated(string fileName, string arguments, int timeoutMs, out int exitCode, out string error, out bool cancelled)
        {
            exitCode = -1;
            error = null;
            cancelled = false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(fileName, arguments);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        error = "Could not start elevated process.";
                        return false;
                    }
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        error = Path.GetFileName(fileName) + " timed out.";
                        return false;
                    }
                    exitCode = p.ExitCode;
                    return true;
                }
            }
            catch (Win32Exception wex)
            {
                // 1223 = ERROR_CANCELLED (user declined UAC prompt)
                if (wex.NativeErrorCode == 1223)
                {
                    cancelled = true;
                    return false;
                }
                error = wex.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}

// Key=value settings and recent/pinned zone persistence with atomic file writes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TimeZoneChanger
{
    class Settings
    {
        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TimeZoneChanger");
        public static readonly string SettingsFilePath = Path.Combine(DataDir, "settings.ini");
        public static readonly string RecentFilePath = Path.Combine(DataDir, "recent.txt");

        public const int MaxRecent = 8;

        public string HomeZone = "";
        public bool HomeInTray = true;
        public bool FloatingClock = false;
        public int FloatX = int.MinValue;
        public int FloatY = int.MinValue;
        public int FloatW = 0;
        public int FloatH = 0;
        public bool FloatLocked = false;
        public int FloatOpacity = 93;       // 50..100 percent
        public string FloatTheme = "auto";  // "auto", "dark", "light"
        public bool Use12Hour = false;
        public bool ConfirmBeforeApply = false;
        public List<string> PinnedZones = new List<string>();

        public static Settings Load()
        {
            return LoadFromFile(SettingsFilePath);
        }

        public static Settings LoadFromFile(string path)
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(path)) return s;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    int n;
                    if (k == "HomeZone") s.HomeZone = v;
                    else if (k == "HomeInTray") s.HomeInTray = v == "1";
                    else if (k == "FloatingClock") s.FloatingClock = v == "1";
                    else if (k == "FloatX" && int.TryParse(v, out n)) s.FloatX = n;
                    else if (k == "FloatY" && int.TryParse(v, out n)) s.FloatY = n;
                    else if (k == "FloatW" && int.TryParse(v, out n)) s.FloatW = n;
                    else if (k == "FloatH" && int.TryParse(v, out n)) s.FloatH = n;
                    else if (k == "FloatLocked") s.FloatLocked = v == "1";
                    else if (k == "FloatOpacity" && int.TryParse(v, out n)) s.FloatOpacity = Clamp(n, 50, 100);
                    else if (k == "FloatTheme") s.FloatTheme = NormalizeTheme(v);
                    else if (k == "Use12Hour") s.Use12Hour = v == "1";
                    else if (k == "ConfirmBeforeApply") s.ConfirmBeforeApply = v == "1";
                    else if (k == "PinnedZones")
                    {
                        s.PinnedZones = v.Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => x.Trim())
                            .Where(x => x.Length > 0)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            SaveToFile(SettingsFilePath);
        }

        public void SaveToFile(string path)
        {
            string[] lines = new string[]
            {
                "HomeZone=" + (HomeZone ?? ""),
                "HomeInTray=" + (HomeInTray ? "1" : "0"),
                "FloatingClock=" + (FloatingClock ? "1" : "0"),
                "FloatX=" + FloatX,
                "FloatY=" + FloatY,
                "FloatW=" + FloatW,
                "FloatH=" + FloatH,
                "FloatLocked=" + (FloatLocked ? "1" : "0"),
                "FloatOpacity=" + Clamp(FloatOpacity, 50, 100),
                "FloatTheme=" + NormalizeTheme(FloatTheme),
                "Use12Hour=" + (Use12Hour ? "1" : "0"),
                "ConfirmBeforeApply=" + (ConfirmBeforeApply ? "1" : "0"),
                "PinnedZones=" + string.Join("|", (PinnedZones ?? new List<string>()).ToArray())
            };
            WriteAllLinesAtomic(path, lines);
        }

        public static List<string> LoadRecent(Func<string, bool> isValidZone, string fallbackZoneId)
        {
            return LoadRecentFromFile(RecentFilePath, isValidZone, fallbackZoneId);
        }

        public static List<string> LoadRecentFromFile(string path, Func<string, bool> isValidZone, string fallbackZoneId)
        {
            List<string> list = new List<string>();
            try
            {
                if (File.Exists(path))
                {
                    foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string id = raw.Trim();
                        if (id.Length == 0) continue;
                        if (isValidZone != null && !isValidZone(id)) continue;
                        if (!list.Contains(id)) list.Add(id);
                        if (list.Count >= MaxRecent) break;
                    }
                }
            }
            catch { list = new List<string>(); }

            if (list.Count == 0 && !string.IsNullOrEmpty(fallbackZoneId))
                list.Add(fallbackZoneId);
            return list;
        }

        public static void SaveRecent(List<string> recent)
        {
            SaveRecentToFile(RecentFilePath, recent);
        }

        public static void SaveRecentToFile(string path, List<string> recent)
        {
            WriteAllLinesAtomic(path, (recent ?? new List<string>()).Take(MaxRecent).ToArray());
        }

        public static void WriteAllLinesAtomic(string path, string[] lines)
        {
            string tmp = null;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, null, true);
                        tmp = null;
                        return;
                    }
                    catch
                    {
                        File.Delete(path);
                    }
                }
                File.Move(tmp, path);
                tmp = null;
            }
            catch { }
            finally
            {
                if (tmp != null)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
        }

        static string NormalizeTheme(string theme)
        {
            if (string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase)) return "dark";
            if (string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase)) return "light";
            return "auto";
        }

        static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}

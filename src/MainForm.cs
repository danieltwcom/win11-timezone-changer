// Main window, system tray icon, keyboard-first search, pinned zones, and system event sync.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TimeZoneChanger
{
    class MainForm : Form
    {
        bool allowVisible;
        bool reallyExit;
        bool trayHintShown;
        bool loading = true;
        bool updatingStartupCheck;

        int wmTaskbarCreated;
        int keepOnTopCounter;

        Label lblName, lblDetails, lblClock, lblPreview, lblStatus, lblHomeTime;
        Panel pnlAutoTz;
        Label lblAutoTz;
        LinkLabel lnkDisableAutoTz;
        TextBox txtSearch;
        ListBox lstZones;
        Button btnApply, btnSetHome, btnPin, btnRefresh, btnSettings;
        CheckBox chkStartup, chkHomeTray, chkFloating, chk12Hour;
        ComboBox cmbHome;

        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        System.Windows.Forms.Timer timer;
        System.Windows.Forms.Timer statusTimer;
        HomeClockWindow floatWin;

        Icon appWindowIcon;
        Icon appSmallIcon;
        Icon dynIcon;
        IntPtr dynIconHandle = IntPtr.Zero;
        string trayIconKey = "";
        string lastTooltipText = "";

        Font fontBase, fontTitle, fontClock, fontHomeTime, boldMenuFont;

        Settings settings;
        TimeZoneInfo currentTz, homeTz;
        List<TimeZoneInfo> allZones;
        List<string> recent = new List<string>();

        public MainForm(bool startHidden)
        {
            allowVisible = !startHidden;
            trayHintShown = startHidden;
            wmTaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

            allZones = TimeZoneInfo.GetSystemTimeZones()
                .OrderBy(z => z.BaseUtcOffset).ThenBy(z => z.DisplayName).ToList();

            settings = Settings.Load();
            TimeZoneInfo.ClearCachedData();
            homeTz = FindZone(settings.HomeZone);
            if (homeTz == null)
            {
                homeTz = FindZone(TimeZoneInfo.Local.Id) ?? TimeZoneInfo.Local;
                settings.HomeZone = homeTz.Id;
                settings.Save();
            }

            // Prune any invalid pinned IDs from settings.
            settings.PinnedZones = settings.PinnedZones
                .Where(id => FindZone(id) != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            StartupManager.Initialize();

            appWindowIcon = LoadAppIcon(new Size(32, 32));
            appSmallIcon = LoadAppIcon(SystemInformation.SmallIconSize);
            fontBase = new Font("Segoe UI", 10f);
            fontTitle = new Font("Segoe UI", 11f, FontStyle.Bold);
            fontClock = new Font("Segoe UI", 14f);
            fontHomeTime = new Font("Segoe UI", 10.5f, FontStyle.Bold);

            SuspendLayout();
            Text = "Time Zone Changer";
            StartPosition = FormStartPosition.CenterScreen;
            Font = fontBase;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Icon = appWindowIcon;

            BuildUi();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(604, 654);
            ResumeLayout(false);
            PerformLayout();

            BuildTray();
            BuildFloatingClock();
            recent = Settings.LoadRecent(id => FindZone(id) != null, TimeZoneInfo.Local.Id);

            statusTimer = new System.Windows.Forms.Timer();
            statusTimer.Interval = 5000;
            statusTimer.Tick += delegate
            {
                statusTimer.Stop();
                if (lblStatus != null)
                {
                    lblStatus.ForeColor = Color.Gray;
                    lblStatus.Text = "Tip: double-click a zone or press Enter to apply. Middle-click tray to toggle Home.";
                }
            };

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 250;
            timer.Tick += delegate { OnTimerTick(); };

            SystemEvents.TimeChanged += OnSystemTimeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            RefreshCurrent();
            UpdateZoneList();
            loading = false;
            UpdateClock(true);
            ScheduleNextTick();
            timer.Start();

            if (settings.FloatingClock) ShowFloatingClock();

            // Ensure a window handle exists so BeginInvoke and WndProc work even when started hidden.
            IntPtr h = Handle;
        }

        // ---------------- UI construction ----------------

        void BuildUi()
        {
            // --- Current system time zone ---
            GroupBox grpCurrent = new GroupBox();
            grpCurrent.Text = "Current System Time Zone";
            grpCurrent.Location = new Point(12, 8);
            grpCurrent.Size = new Size(580, 144);
            Controls.Add(grpCurrent);

            lblName = new Label();
            lblName.Location = new Point(12, 22);
            lblName.Size = new Size(556, 22);
            lblName.Font = fontTitle;
            grpCurrent.Controls.Add(lblName);

            lblDetails = new Label();
            lblDetails.Location = new Point(12, 46);
            lblDetails.Size = new Size(556, 38);
            grpCurrent.Controls.Add(lblDetails);

            lblClock = new Label();
            lblClock.Location = new Point(12, 86);
            lblClock.Size = new Size(556, 28);
            lblClock.Font = fontClock;
            lblClock.ForeColor = Color.DarkBlue;
            grpCurrent.Controls.Add(lblClock);

            pnlAutoTz = new Panel();
            pnlAutoTz.Location = new Point(12, 116);
            pnlAutoTz.Size = new Size(556, 22);
            pnlAutoTz.BackColor = Color.FromArgb(255, 244, 214);
            pnlAutoTz.Visible = false;
            grpCurrent.Controls.Add(pnlAutoTz);

            lblAutoTz = new Label();
            lblAutoTz.Text = "Windows 'Set time zone automatically' is ON and may revert changes.";
            lblAutoTz.ForeColor = Color.FromArgb(138, 83, 0);
            lblAutoTz.Location = new Point(6, 2);
            lblAutoTz.AutoSize = true;
            pnlAutoTz.Controls.Add(lblAutoTz);

            lnkDisableAutoTz = new LinkLabel();
            lnkDisableAutoTz.Text = "Turn off";
            lnkDisableAutoTz.Location = new Point(494, 2);
            lnkDisableAutoTz.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lnkDisableAutoTz.AutoSize = true;
            lnkDisableAutoTz.LinkClicked += delegate { DisableAutoTimeZoneClicked(); };
            pnlAutoTz.Controls.Add(lnkDisableAutoTz);

            // --- Change time zone ---
            GroupBox grpChange = new GroupBox();
            grpChange.Text = "Change Time Zone";
            grpChange.Location = new Point(12, 158);
            grpChange.Size = new Size(580, 338);
            Controls.Add(grpChange);

            Label lblSearch = new Label();
            lblSearch.Text = "Search:";
            lblSearch.Location = new Point(12, 26);
            lblSearch.AutoSize = true;
            grpChange.Controls.Add(lblSearch);

            txtSearch = new TextBox();
            txtSearch.Location = new Point(75, 23);
            txtSearch.Size = new Size(491, 25);
            txtSearch.HandleCreated += delegate
            {
                Native.SetCueBanner(txtSearch.Handle, "Search city, abbreviation, IANA, or offset (e.g. Tokyo, PST, +9)...");
            };
            txtSearch.TextChanged += delegate { UpdateZoneList(); };
            txtSearch.KeyDown += OnSearchKeyDown;
            grpChange.Controls.Add(txtSearch);

            lstZones = new ListBox();
            lstZones.Location = new Point(12, 54);
            lstZones.Size = new Size(554, 180);
            lstZones.DisplayMember = "DisplayName";
            lstZones.HorizontalScrollbar = true;
            lstZones.SelectedIndexChanged += delegate { OnSelectionChanged(); };
            lstZones.DoubleClick += delegate { if (btnApply.Enabled) ApplySelected(); };
            lstZones.KeyDown += OnZoneListKeyDown;
            grpChange.Controls.Add(lstZones);

            lblPreview = new Label();
            lblPreview.Location = new Point(12, 238);
            lblPreview.Size = new Size(554, 22);
            lblPreview.ForeColor = Color.DimGray;
            grpChange.Controls.Add(lblPreview);

            btnApply = new Button();
            btnApply.Text = "Apply Time Zone";
            btnApply.Location = new Point(12, 264);
            btnApply.Size = new Size(150, 32);
            btnApply.Enabled = false;
            btnApply.Click += delegate { ApplySelected(); };
            grpChange.Controls.Add(btnApply);

            btnSetHome = new Button();
            btnSetHome.Text = "Set as Home";
            btnSetHome.Location = new Point(168, 264);
            btnSetHome.Size = new Size(108, 32);
            btnSetHome.Enabled = false;
            btnSetHome.Click += delegate { SetSelectedAsHome(); };
            grpChange.Controls.Add(btnSetHome);

            btnPin = new Button();
            btnPin.Text = "Pin";
            btnPin.Location = new Point(282, 264);
            btnPin.Size = new Size(68, 32);
            btnPin.Enabled = false;
            btnPin.Click += delegate { TogglePinSelected(); };
            grpChange.Controls.Add(btnPin);

            btnRefresh = new Button();
            btnRefresh.Text = "Refresh";
            btnRefresh.Location = new Point(356, 264);
            btnRefresh.Size = new Size(74, 32);
            btnRefresh.Click += delegate
            {
                txtSearch.Text = "";
                ReloadSystemZones();
                RefreshCurrent();
                UpdateZoneList();
                UpdateClock(true);
                ShowInlineStatus("Refreshed system time zones.", false);
            };
            grpChange.Controls.Add(btnRefresh);

            btnSettings = new Button();
            btnSettings.Text = "Windows Settings";
            btnSettings.Location = new Point(436, 264);
            btnSettings.Size = new Size(130, 32);
            btnSettings.Click += delegate { OpenWindowsSettings(); };
            grpChange.Controls.Add(btnSettings);

            lblStatus = new Label();
            lblStatus.Location = new Point(12, 304);
            lblStatus.Size = new Size(554, 22);
            lblStatus.ForeColor = Color.Gray;
            lblStatus.Text = "Tip: double-click a zone or press Enter to apply. Middle-click tray to toggle Home.";
            grpChange.Controls.Add(lblStatus);

            // --- Home clock ---
            GroupBox grpHome = new GroupBox();
            grpHome.Text = "Home Clock  (stays on your home time when the system zone changes)";
            grpHome.Location = new Point(12, 502);
            grpHome.Size = new Size(580, 114);
            Controls.Add(grpHome);

            Label lblHome = new Label();
            lblHome.Text = "Home zone:";
            lblHome.Location = new Point(12, 26);
            lblHome.AutoSize = true;
            grpHome.Controls.Add(lblHome);

            cmbHome = new ComboBox();
            cmbHome.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbHome.Location = new Point(100, 23);
            cmbHome.Size = new Size(466, 25);
            cmbHome.DropDownWidth = 520;
            cmbHome.MaxDropDownItems = 20;
            cmbHome.DisplayMember = "DisplayName";
            PopulateHomeCombo();
            cmbHome.SelectedIndexChanged += delegate
            {
                if (loading) return;
                TimeZoneInfo sel = cmbHome.SelectedItem as TimeZoneInfo;
                if (sel == null) return;
                SetHomeZone(sel);
            };
            grpHome.Controls.Add(cmbHome);

            chkHomeTray = new CheckBox();
            chkHomeTray.Text = "Show home time in the tray icon";
            chkHomeTray.Location = new Point(14, 56);
            chkHomeTray.AutoSize = true;
            chkHomeTray.Checked = settings.HomeInTray;
            chkHomeTray.CheckedChanged += delegate
            {
                if (loading) return;
                settings.HomeInTray = chkHomeTray.Checked;
                settings.Save();
                trayIconKey = "";
                UpdateClock(true);
            };
            grpHome.Controls.Add(chkHomeTray);

            lblHomeTime = new Label();
            lblHomeTime.Location = new Point(300, 56);
            lblHomeTime.Size = new Size(266, 24);
            lblHomeTime.TextAlign = ContentAlignment.MiddleRight;
            lblHomeTime.Font = fontHomeTime;
            lblHomeTime.ForeColor = Color.FromArgb(0, 90, 190);
            grpHome.Controls.Add(lblHomeTime);

            chkFloating = new CheckBox();
            chkFloating.Text = "Show floating home clock (always on top)";
            chkFloating.Location = new Point(14, 84);
            chkFloating.AutoSize = true;
            chkFloating.Checked = settings.FloatingClock;
            chkFloating.CheckedChanged += delegate
            {
                if (loading) return;
                settings.FloatingClock = chkFloating.Checked;
                settings.Save();
                if (chkFloating.Checked) ShowFloatingClock(); else floatWin.Hide();
            };
            grpHome.Controls.Add(chkFloating);

            chk12Hour = new CheckBox();
            chk12Hour.Text = "12-hour clock format";
            chk12Hour.Location = new Point(395, 84);
            chk12Hour.AutoSize = true;
            chk12Hour.Checked = settings.Use12Hour;
            chk12Hour.CheckedChanged += delegate
            {
                if (loading) return;
                SetUse12Hour(chk12Hour.Checked);
            };
            grpHome.Controls.Add(chk12Hour);

            // --- Footer ---
            chkStartup = new CheckBox();
            chkStartup.Text = "Start with Windows (in system tray)";
            chkStartup.Location = new Point(14, 624);
            chkStartup.AutoSize = true;
            chkStartup.Checked = StartupManager.IsEnabled();
            chkStartup.CheckedChanged += delegate { OnStartupCheckedChanged(); };
            Controls.Add(chkStartup);

            Label lblHint = new Label();
            lblHint.Text = "Closing the window keeps it in the tray.";
            lblHint.ForeColor = Color.Gray;
            lblHint.AutoSize = true;
            lblHint.Location = new Point(332, 626);
            Controls.Add(lblHint);
        }

        void PopulateHomeCombo()
        {
            cmbHome.BeginUpdate();
            cmbHome.Items.Clear();
            foreach (TimeZoneInfo z in allZones) cmbHome.Items.Add(z);
            cmbHome.SelectedItem = allZones.FirstOrDefault(z => homeTz != null && z.Id == homeTz.Id);
            cmbHome.EndUpdate();
        }

        void BuildTray()
        {
            trayMenu = new ContextMenuStrip();
            boldMenuFont = new Font(trayMenu.Font, FontStyle.Bold);
            trayMenu.Opening += delegate { RebuildTrayMenu(); };

            tray = new NotifyIcon();
            tray.Icon = appSmallIcon;
            tray.ContextMenuStrip = trayMenu;
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowFromTray();
                else if (e.Button == MouseButtons.Middle) ToggleHomeAndLastZone();
            };
            RebuildTrayMenu();
        }

        void BuildFloatingClock()
        {
            floatWin = new HomeClockWindow();
            floatWin.ApplySettings(settings.FloatLocked, settings.Use12Hour, settings.FloatOpacity, settings.FloatTheme);
            floatWin.OpenRequested += delegate { ShowFromTray(); };
            floatWin.HideRequested += delegate { chkFloating.Checked = false; };
            floatWin.PositionSaved += delegate
            {
                settings.FloatX = floatWin.Left;
                settings.FloatY = floatWin.Top;
                settings.FloatW = floatWin.Width;
                settings.FloatH = floatWin.Height;
                settings.Save();
            };
            floatWin.SettingsChanged += delegate
            {
                settings.FloatLocked = floatWin.Locked;
                settings.FloatOpacity = floatWin.OpacityPercent;
                settings.FloatTheme = floatWin.ThemeMode;
                if (settings.Use12Hour != floatWin.Use12Hour)
                {
                    loading = true;
                    chk12Hour.Checked = floatWin.Use12Hour;
                    loading = false;
                    settings.Use12Hour = floatWin.Use12Hour;
                    trayIconKey = "";
                    lastTooltipText = "";
                    UpdateClock(true);
                }
                settings.Save();
            };
        }

        void ShowFloatingClock()
        {
            if (settings.FloatW >= floatWin.MinimumSize.Width && settings.FloatH >= floatWin.MinimumSize.Height)
                floatWin.Size = new Size(settings.FloatW, settings.FloatH);
            EnsureFloatingClockOnScreen(new Point(settings.FloatX, settings.FloatY));
            floatWin.UpdateTime(homeTz, DateTime.UtcNow, true);
            floatWin.Show();
            floatWin.KeepOnTop(true);
        }

        void EnsureFloatingClockOnScreen(Point candidate)
        {
            Rectangle r = new Rectangle(candidate, floatWin.Size);
            // Check Screen.Bounds (not WorkingArea) so placing the clock directly on the taskbar persists across restarts.
            bool onScreen = Screen.AllScreens.Any(s =>
            {
                Rectangle inter = Rectangle.Intersect(s.Bounds, r);
                return inter.Width >= Math.Min(32, r.Width) && inter.Height >= Math.Min(20, r.Height);
            });

            if (!onScreen)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                candidate = new Point(wa.Right - floatWin.Width - 12, wa.Bottom - floatWin.Height - 12);
            }
            floatWin.Location = candidate;
        }

        void ClearTrayMenuItems()
        {
            // Dispose old ToolStripItems before clearing to prevent handle/memory leaks.
            ToolStripItem[] oldItems = new ToolStripItem[trayMenu.Items.Count];
            trayMenu.Items.CopyTo(oldItems, 0);
            trayMenu.Items.Clear();
            foreach (ToolStripItem item in oldItems)
            {
                try { item.Dispose(); } catch { }
            }
        }

        void RebuildTrayMenu()
        {
            ClearTrayMenuItems();

            ToolStripMenuItem header = new ToolStripMenuItem(currentTz != null ? currentTz.DisplayName : "Time zone");
            header.Enabled = false;
            trayMenu.Items.Add(header);

            if (homeTz != null)
            {
                DateTime ht = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, homeTz);
                string homeStr = TimeZoneHelper.FormatTime(ht, settings.Use12Hour, false) + "  " + ht.ToString("ddd d MMM");
                ToolStripMenuItem homeItem = new ToolStripMenuItem(
                    "Home (" + TimeZoneHelper.ShortName(homeTz) + "): " + homeStr);
                homeItem.Enabled = false;
                trayMenu.Items.Add(homeItem);
            }
            trayMenu.Items.Add(new ToolStripSeparator());

            HashSet<string> shownIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Pinned zones
            if (settings.PinnedZones.Count > 0)
            {
                ToolStripLabel pinLabel = new ToolStripLabel("Pinned:");
                pinLabel.ForeColor = Color.Gray;
                trayMenu.Items.Add(pinLabel);

                foreach (string id in settings.PinnedZones)
                {
                    TimeZoneInfo tz = FindZone(id);
                    if (tz == null) continue;
                    shownIds.Add(tz.Id);
                    trayMenu.Items.Add(CreateZoneMenuItem(tz));
                }
                trayMenu.Items.Add(new ToolStripSeparator());
            }

            // Recent zones (excluding pinned duplicates)
            ToolStripLabel quickLabel = new ToolStripLabel("Quick switch (recent):");
            quickLabel.ForeColor = Color.Gray;
            trayMenu.Items.Add(quickLabel);

            bool anyRecent = false;
            foreach (string id in recent)
            {
                if (shownIds.Contains(id)) continue;
                TimeZoneInfo tz = FindZone(id);
                if (tz == null) continue;
                anyRecent = true;
                trayMenu.Items.Add(CreateZoneMenuItem(tz));
            }
            if (!anyRecent)
            {
                ToolStripMenuItem none = new ToolStripMenuItem(
                    shownIds.Count > 0 ? "(all recent zones are pinned above)" : "(none yet - change a zone from the window)");
                none.Enabled = false;
                trayMenu.Items.Add(none);
            }

            if (homeTz != null && currentTz != null && homeTz.Id != currentTz.Id)
            {
                ToolStripMenuItem back = new ToolStripMenuItem("Switch back to home zone (" + TimeZoneHelper.ShortName(homeTz) + ")");
                TimeZoneInfo h = homeTz;
                back.Click += delegate { ApplyZone(h, false); };
                trayMenu.Items.Add(back);
            }

            trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem homeTray = new ToolStripMenuItem("Show home time in tray icon");
            homeTray.Checked = settings.HomeInTray;
            homeTray.Click += delegate { chkHomeTray.Checked = !chkHomeTray.Checked; };
            trayMenu.Items.Add(homeTray);

            ToolStripMenuItem floating = new ToolStripMenuItem("Show floating home clock");
            floating.Checked = settings.FloatingClock;
            floating.Click += delegate { chkFloating.Checked = !chkFloating.Checked; };
            trayMenu.Items.Add(floating);

            ToolStripMenuItem fmt12 = new ToolStripMenuItem("Use 12-hour format");
            fmt12.Checked = settings.Use12Hour;
            fmt12.Click += delegate { chk12Hour.Checked = !chk12Hour.Checked; };
            trayMenu.Items.Add(fmt12);

            trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem open = new ToolStripMenuItem("Open Time Zone Changer");
            open.Font = boldMenuFont;
            open.Click += delegate { ShowFromTray(); };
            trayMenu.Items.Add(open);

            ToolStripMenuItem startup = new ToolStripMenuItem("Start with Windows");
            startup.Checked = StartupManager.IsEnabled();
            startup.Click += delegate { chkStartup.Checked = !chkStartup.Checked; };
            trayMenu.Items.Add(startup);

            ToolStripMenuItem winSettings = new ToolStripMenuItem("Windows Date && Time settings");
            winSettings.Click += delegate { OpenWindowsSettings(); };
            trayMenu.Items.Add(winSettings);

            trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exit = new ToolStripMenuItem("Exit");
            exit.Click += delegate { ExitApp(); };
            trayMenu.Items.Add(exit);
        }

        ToolStripMenuItem CreateZoneMenuItem(TimeZoneInfo tz)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(tz.DisplayName);
            item.Checked = currentTz != null && tz.Id == currentTz.Id;
            TimeZoneInfo captured = tz;
            item.Click += delegate
            {
                if (currentTz == null || captured.Id != currentTz.Id) ApplyZone(captured, false);
            };
            return item;
        }

        // ---------------- Keyboard handling ----------------

        void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                if (lstZones.Items.Count > 0)
                {
                    int idx = lstZones.SelectedIndex;
                    if (e.KeyCode == Keys.Down)
                        idx = idx < lstZones.Items.Count - 1 ? idx + 1 : 0;
                    else
                        idx = idx > 0 ? idx - 1 : lstZones.Items.Count - 1;
                    lstZones.SelectedIndex = idx;
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                if (btnApply.Enabled) ApplySelected();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                if (txtSearch.Text.Length > 0) txtSearch.Text = "";
                else Hide();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        void OnZoneListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                if (btnApply.Enabled) ApplySelected();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                Hide();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        // ---------------- Core logic ----------------

        TimeZoneInfo FindZone(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return allZones.FirstOrDefault(z => string.Equals(z.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        void ReloadSystemZones()
        {
            TimeZoneInfo.ClearCachedData();
            allZones = TimeZoneInfo.GetSystemTimeZones()
                .OrderBy(z => z.BaseUtcOffset).ThenBy(z => z.DisplayName).ToList();
            if (homeTz != null) homeTz = FindZone(homeTz.Id) ?? homeTz;
            bool wasLoading = loading;
            loading = true;
            PopulateHomeCombo();
            loading = wasLoading;
        }

        void SetHomeZone(TimeZoneInfo zone)
        {
            homeTz = zone;
            settings.HomeZone = zone.Id;
            settings.Save();
            trayIconKey = "";
            lastTooltipText = "";
            OnSelectionChanged();
            UpdateClock(true);
            if (floatWin != null && floatWin.Visible) floatWin.UpdateTime(homeTz, DateTime.UtcNow, true);
        }

        void SetSelectedAsHome()
        {
            TimeZoneInfo sel = lstZones.SelectedItem as TimeZoneInfo;
            if (sel == null) return;
            loading = true;
            cmbHome.SelectedItem = allZones.FirstOrDefault(z => z.Id == sel.Id);
            loading = false;
            SetHomeZone(sel);
            ShowInlineStatus("Home zone set to " + TimeZoneHelper.ShortName(sel) + ".", false);
        }

        void TogglePinSelected()
        {
            TimeZoneInfo sel = lstZones.SelectedItem as TimeZoneInfo;
            if (sel == null) return;
            int idx = settings.PinnedZones.FindIndex(id => string.Equals(id, sel.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                settings.PinnedZones.RemoveAt(idx);
                ShowInlineStatus("Unpinned " + TimeZoneHelper.ShortName(sel) + " from tray menu.", false);
            }
            else
            {
                settings.PinnedZones.Add(sel.Id);
                ShowInlineStatus("Pinned " + TimeZoneHelper.ShortName(sel) + " to tray menu.", false);
            }
            settings.Save();
            OnSelectionChanged();
        }

        void SetUse12Hour(bool use12)
        {
            settings.Use12Hour = use12;
            settings.Save();
            trayIconKey = "";
            lastTooltipText = "";
            if (floatWin != null) floatWin.SetUse12Hour(use12);
            UpdateClock(true);
        }

        void ToggleHomeAndLastZone()
        {
            if (homeTz == null || currentTz == null) return;
            if (currentTz.Id != homeTz.Id)
            {
                ApplyZone(homeTz, false);
                return;
            }
            // Currently at home: switch to most recent non-home zone (checking pinned then recent).
            string targetId = recent.FirstOrDefault(id => !string.Equals(id, homeTz.Id, StringComparison.OrdinalIgnoreCase))
                ?? settings.PinnedZones.FirstOrDefault(id => !string.Equals(id, homeTz.Id, StringComparison.OrdinalIgnoreCase));
            TimeZoneInfo target = FindZone(targetId);
            if (target != null) ApplyZone(target, false);
            else ShowFromTray();
        }

        void OnStartupCheckedChanged()
        {
            if (loading || updatingStartupCheck) return;
            bool desired = chkStartup.Checked;
            string error;
            if (!StartupManager.SetEnabled(desired, out error))
            {
                updatingStartupCheck = true;
                chkStartup.Checked = StartupManager.IsEnabled();
                updatingStartupCheck = false;
                MessageBox.Show(this,
                    "Could not update Windows startup setting.\r\n\r\n" + (error ?? "Unknown error"),
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void DisableAutoTimeZoneClicked()
        {
            string error;
            bool cancelled;
            if (TimeZoneHelper.DisableAutoTimeZone(out error, out cancelled))
            {
                RefreshCurrent();
                ShowInlineStatus("Disabled 'Set time zone automatically'.", false);
            }
            else if (!cancelled)
            {
                MessageBox.Show(this,
                    "Could not disable 'Set time zone automatically'.\r\n\r\n" + (error ?? "") +
                    "\r\n\r\nYou can also turn it off in Windows Date & Time settings.",
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void RefreshCurrent()
        {
            TimeZoneInfo.ClearCachedData();
            currentTz = TimeZoneInfo.Local;
            DateTime now = DateTime.Now;

            string dst;
            if (!currentTz.SupportsDaylightSavingTime) dst = "Not observed";
            else if (currentTz.IsDaylightSavingTime(now)) dst = "Yes (active)";
            else dst = "Supported (not active)";

            lblName.Text = currentTz.DisplayName;
            lblDetails.Text = "ID: " + currentTz.Id + "\r\n" +
                "Current offset: " + TimeZoneHelper.FormatOffset(currentTz.GetUtcOffset(now)) +
                "   |   Daylight saving: " + dst;

            if (pnlAutoTz != null) pnlAutoTz.Visible = TimeZoneHelper.IsAutoTimeZoneEnabled();

            trayIconKey = "";
            lastTooltipText = "";
            OnSelectionChanged();
            UpdateTrayText(DateTime.UtcNow);
        }

        void OnTimerTick()
        {
            UpdateClock(false);
            ScheduleNextTick();
        }

        void ScheduleNextTick()
        {
            // Align to wall-clock second boundary (+15ms cushion) so clocks stay in lockstep with the taskbar.
            int ms = DateTime.UtcNow.Millisecond;
            int delay = 1000 - ms + 15;
            if (delay < 50) delay += 1000;
            timer.Interval = delay;
        }

        void UpdateClock(bool forceAll)
        {
            if (loading) return;
            DateTime utc = DateTime.UtcNow;

            // Only update main-window labels while the window is actually visible.
            if (forceAll || Visible)
            {
                DateTime local = TimeZoneInfo.ConvertTimeFromUtc(utc, currentTz ?? TimeZoneInfo.Local);
                lblClock.Text = "Local time:  " + local.ToString("yyyy-MM-dd  ") +
                                TimeZoneHelper.FormatTime(local, settings.Use12Hour, true) +
                                local.ToString("  (dddd)");

                TimeZoneInfo sel = lstZones.SelectedItem as TimeZoneInfo;
                if (sel != null)
                {
                    DateTime t = TimeZoneInfo.ConvertTimeFromUtc(utc, sel);
                    lblPreview.Text = "Time in selected zone: " + t.ToString("yyyy-MM-dd ") +
                                      TimeZoneHelper.FormatTime(t, settings.Use12Hour, true) +
                                      "  (" + TimeZoneHelper.FormatOffset(sel.GetUtcOffset(utc)) + ")";
                }
                else lblPreview.Text = "";

                if (homeTz != null)
                {
                    DateTime ht = TimeZoneInfo.ConvertTimeFromUtc(utc, homeTz);
                    lblHomeTime.Text = "Home: " + TimeZoneHelper.FormatTime(ht, settings.Use12Hour, true) +
                                       "  " + ht.ToString("ddd d MMM");
                }
            }

            if (floatWin != null && floatWin.Visible)
            {
                floatWin.UpdateTime(homeTz, utc, forceAll);
                // Only gently re-assert z-order occasionally when not in fullscreen or open menus.
                keepOnTopCounter++;
                if (keepOnTopCounter >= 5)
                {
                    keepOnTopCounter = 0;
                    if (!trayMenu.Visible) floatWin.KeepOnTop(false);
                }
            }

            UpdateTrayIcon(utc);
            UpdateTrayText(utc);
        }

        void UpdateTrayText(DateTime utc)
        {
            if (tray == null || currentTz == null) return;
            string text = TimeZoneHelper.FormatTooltip(currentTz, homeTz, utc, settings.Use12Hour);
            if (text == lastTooltipText) return;
            lastTooltipText = text;
            tray.Text = text;
        }

        // Draws the home time ("HH" over "mm") directly at the current DPI's tray icon size.
        // Uses blue when system == home, and amber when the system zone differs from home.
        void UpdateTrayIcon(DateTime utc)
        {
            if (tray == null) return;
            if (!settings.HomeInTray || homeTz == null)
            {
                if (trayIconKey != "app")
                {
                    SetTrayIcon(appSmallIcon, IntPtr.Zero, false);
                    trayIconKey = "app";
                }
                return;
            }

            DateTime t = TimeZoneInfo.ConvertTimeFromUtc(utc, homeTz);
            bool isAway = currentTz != null && !string.Equals(currentTz.Id, homeTz.Id, StringComparison.OrdinalIgnoreCase);
            bool isPm = t.Hour >= 12;
            Size smallSize = SystemInformation.SmallIconSize;
            int iconPx = Math.Max(16, Math.Min(64, Math.Max(smallSize.Width, smallSize.Height)));

            string top = settings.Use12Hour
                ? t.ToString("hh", CultureInfo.InvariantCulture)
                : t.ToString("HH", CultureInfo.InvariantCulture);
            string bottom = t.ToString("mm", CultureInfo.InvariantCulture);

            string key = string.Concat(top, bottom, "|", iconPx, "|", isAway ? "A" : "H", "|",
                settings.Use12Hour ? (isPm ? "P" : "M") : "24");
            if (key == trayIconKey) return;
            trayIconKey = key;

            using (Bitmap bmp = RenderTimeIcon(top, bottom, iconPx, isAway, settings.Use12Hour && isPm))
            {
                IntPtr h = bmp.GetHicon();
                SetTrayIcon(Icon.FromHandle(h), h, true);
            }
        }

        void SetTrayIcon(Icon icon, IntPtr handle, bool ownsDynamic)
        {
            Icon prevDyn = dynIcon;
            IntPtr prevHandle = dynIconHandle;

            tray.Icon = icon;
            dynIcon = ownsDynamic ? icon : null;
            dynIconHandle = ownsDynamic ? handle : IntPtr.Zero;

            if (prevDyn != null)
            {
                try { prevDyn.Dispose(); } catch { }
            }
            if (prevHandle != IntPtr.Zero)
            {
                Native.DestroyIcon(prevHandle);
            }
        }

        public static Bitmap RenderTimeIcon(string top, string bottom, int size, bool isAway, bool showPmDot)
        {
            int s = Math.Max(16, Math.Min(64, size));
            Bitmap bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                Color bg = isAway
                    ? Color.FromArgb(255, 202, 98, 0)   // amber when system TZ != home TZ
                    : Color.FromArgb(255, 0, 90, 190);  // signature blue when at home

                using (GraphicsPath path = new GraphicsPath())
                {
                    int r = Math.Max(3, (int)Math.Round(s * 0.22f));
                    int d = r * 2;
                    path.AddArc(0, 0, d, d, 180, 90);
                    path.AddArc(s - 1 - d, 0, d, d, 270, 90);
                    path.AddArc(s - 1 - d, s - 1 - d, d, d, 0, 90);
                    path.AddArc(0, s - 1 - d, d, d, 90, 90);
                    path.CloseFigure();
                    using (Brush b = new SolidBrush(bg)) g.FillPath(b, path);
                }

                float fontPx = s <= 18 ? s * 0.56f : s * 0.53f;
                float overlap = Math.Max(0.5f, s / 32f);
                using (Font f = new Font("Segoe UI", fontPx, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(top, f, Brushes.White, new RectangleF(0, 0, s, s / 2f + overlap), sf);
                    g.DrawString(bottom, f, Brushes.White, new RectangleF(0, s / 2f - overlap, s, s / 2f + overlap), sf);
                }

                if (showPmDot)
                {
                    int dot = Math.Max(2, s / 10);
                    g.FillEllipse(Brushes.White, s - dot - 1, 1, dot, dot);
                }
            }
            return bmp;
        }

        void UpdateZoneList()
        {
            string filter = txtSearch.Text.Trim();
            TimeZoneInfo prevSelected = lstZones.SelectedItem as TimeZoneInfo;
            DateTime utcNow = DateTime.UtcNow;

            lstZones.BeginUpdate();
            lstZones.Items.Clear();

            TimeZoneInfo toSelect = null;
            foreach (TimeZoneInfo z in allZones)
            {
                if (TimeZoneHelper.MatchesFilter(z, filter, utcNow))
                {
                    lstZones.Items.Add(z);
                    if (prevSelected != null && z.Id == prevSelected.Id)
                        toSelect = z;
                    else if (filter.Length == 0 && currentTz != null && z.Id == currentTz.Id && toSelect == null)
                        toSelect = z;
                }
            }

            if (toSelect != null)
                lstZones.SelectedItem = toSelect;
            else if (filter.Length > 0 && lstZones.Items.Count > 0)
                lstZones.SelectedIndex = 0;

            lstZones.EndUpdate();
            OnSelectionChanged();
        }

        void OnSelectionChanged()
        {
            if (btnApply == null) return;
            TimeZoneInfo sel = lstZones.SelectedItem as TimeZoneInfo;
            btnApply.Enabled = sel != null && currentTz != null && sel.Id != currentTz.Id;
            if (btnSetHome != null)
                btnSetHome.Enabled = sel != null && (homeTz == null || sel.Id != homeTz.Id);
            if (btnPin != null)
            {
                btnPin.Enabled = sel != null;
                bool isPinned = sel != null && settings.PinnedZones.Any(
                    id => string.Equals(id, sel.Id, StringComparison.OrdinalIgnoreCase));
                btnPin.Text = isPinned ? "Unpin" : "Pin";
            }
            if (!loading) UpdateClock(false);
        }

        void ApplySelected()
        {
            TimeZoneInfo sel = lstZones.SelectedItem as TimeZoneInfo;
            if (sel == null) return;
            if (settings.ConfirmBeforeApply)
            {
                DialogResult r = MessageBox.Show(this,
                    "Change system time zone to:\r\n\r\n" + sel.DisplayName + "?",
                    "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }
            ApplyZone(sel, true);
        }

        void ApplyZone(TimeZoneInfo tz, bool fromWindow)
        {
            // Keep the previous zone in recents so switching back is always one click away.
            string prevZoneId = currentTz != null ? currentTz.Id : null;

            string error;
            bool cancelled;
            bool ok = TimeZoneHelper.ApplyTimeZone(tz.Id, out error, out cancelled);

            if (!ok)
            {
                if (cancelled)
                {
                    if (fromWindow) ShowInlineStatus("Time zone change cancelled.", true);
                    return;
                }
                if (fromWindow) ShowInlineStatus("Failed: " + error, true);
                MessageBox.Show(fromWindow ? this : null,
                    "Failed to change time zone.\r\n\r\n" + error,
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (!string.IsNullOrEmpty(prevZoneId) && !string.Equals(prevZoneId, tz.Id, StringComparison.OrdinalIgnoreCase))
                AddRecent(prevZoneId, false);
            AddRecent(tz.Id, true);

            RefreshCurrent();
            UpdateClock(true);

            if (fromWindow)
                ShowInlineStatus("Changed to " + currentTz.DisplayName, false);
            else
                tray.ShowBalloonTip(3000, "Time zone changed", currentTz.DisplayName, ToolTipIcon.Info);
        }

        void ShowInlineStatus(string message, bool isError)
        {
            if (lblStatus == null) return;
            lblStatus.ForeColor = isError ? Color.Firebrick : Color.FromArgb(16, 124, 16);
            lblStatus.Text = message;
            statusTimer.Stop();
            statusTimer.Start();
        }

        void AddRecent(string id, bool save)
        {
            recent.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
            recent.Insert(0, id);
            if (recent.Count > Settings.MaxRecent)
                recent = recent.Take(Settings.MaxRecent).ToList();
            if (save) Settings.SaveRecent(recent);
        }

        // ---------------- System event handlers ----------------

        void OnSystemTimeChanged(object sender, EventArgs e)
        {
            InvokeUiSafe(delegate
            {
                RefreshCurrent();
                recent = Settings.LoadRecent(id => FindZone(id) != null, currentTz != null ? currentTz.Id : null);
                UpdateClock(true);
            });
        }

        void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            InvokeUiSafe(delegate
            {
                trayIconKey = "";
                if (floatWin != null && floatWin.Visible)
                {
                    EnsureFloatingClockOnScreen(floatWin.Location);
                    floatWin.KeepOnTop(false);
                }
                UpdateClock(true);
            });
        }

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;
            InvokeUiSafe(delegate
            {
                RefreshCurrent();
                UpdateClock(true);
                ScheduleNextTick();
            });
        }

        void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            InvokeUiSafe(delegate
            {
                if (floatWin != null) floatWin.RefreshSystemTheme();
            });
        }

        void InvokeUiSafe(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(action); } catch { }
        }

        // ---------------- Window / tray lifecycle ----------------

        protected override void WndProc(ref Message m)
        {
            if (wmTaskbarCreated != 0 && m.Msg == wmTaskbarCreated)
            {
                if (floatWin != null && floatWin.Visible) floatWin.KeepOnTop(true);
            }
            base.WndProc(ref m);
        }

        static void OpenWindowsSettings()
        {
            try { Process.Start("ms-settings:dateandtime"); } catch { }
        }

        static Icon LoadAppIcon(Size size)
        {
            try
            {
                using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("TimeZoneChanger.app.ico"))
                    if (s != null) return new Icon(s, size);
            }
            catch { }
            return SystemIcons.Application;
        }

        public void ShowFromTray()
        {
            allowVisible = true;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            if (IsHandleCreated) Native.SetForegroundWindow(Handle);
            UpdateClock(true);
            txtSearch.Focus();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!allowVisible)
            {
                value = false;
                if (!IsHandleCreated) CreateHandle();
            }
            base.SetVisibleCore(value);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            txtSearch.Focus();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!trayHintShown)
                {
                    trayHintShown = true;
                    tray.ShowBalloonTip(3000, "Still running",
                        "Time Zone Changer is in the system tray. Right-click the icon to quick-switch or exit.",
                        ToolTipIcon.Info);
                }
                return;
            }
            base.OnFormClosing(e);
        }

        void ExitApp()
        {
            reallyExit = true;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.TimeChanged -= OnSystemTimeChanged;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

                if (timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
                if (statusTimer != null) { statusTimer.Stop(); statusTimer.Dispose(); statusTimer = null; }
                if (floatWin != null) { floatWin.Dispose(); floatWin = null; }
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
                if (trayMenu != null) { ClearTrayMenuItems(); trayMenu.Dispose(); trayMenu = null; }

                if (dynIcon != null) { dynIcon.Dispose(); dynIcon = null; }
                if (dynIconHandle != IntPtr.Zero) { Native.DestroyIcon(dynIconHandle); dynIconHandle = IntPtr.Zero; }
                if (appSmallIcon != null && appSmallIcon != SystemIcons.Application) { appSmallIcon.Dispose(); appSmallIcon = null; }
                if (appWindowIcon != null && appWindowIcon != SystemIcons.Application) { appWindowIcon.Dispose(); appWindowIcon = null; }

                if (boldMenuFont != null) { boldMenuFont.Dispose(); boldMenuFont = null; }
                if (fontBase != null) { fontBase.Dispose(); fontBase = null; }
                if (fontTitle != null) { fontTitle.Dispose(); fontTitle = null; }
                if (fontClock != null) { fontClock.Dispose(); fontClock = null; }
                if (fontHomeTime != null) { fontHomeTime.Dispose(); fontHomeTime = null; }
            }
            base.Dispose(disposing);
        }
    }
}

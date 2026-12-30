// Resizable always-on-top floating home clock with DPI awareness, themes, lock mode, and cached layout.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TimeZoneChanger
{
    class HomeClockWindow : Form
    {
        const int WM_NCHITTEST = 0x0084;
        const int WM_NCMOUSEMOVE = 0x00A0;
        const int WM_NCLBUTTONDBLCLK = 0x00A3;
        const int WM_NCRBUTTONUP = 0x00A5;
        const int WM_MOUSEMOVE = 0x0200;
        const int WM_EXITSIZEMOVE = 0x0232;
        const int WM_NCMOUSELEAVE = 0x02A2;
        const int WM_MOUSELEAVE = 0x02A3;
        const int WM_DPICHANGED = 0x02E0;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        TimeZoneInfo home;
        float dpiScale = 1f;
        bool locked;
        bool use12Hour;
        int opacityPercent = 93;
        string themeMode = "auto";
        bool isDark = true;
        bool isHovered;
        bool hasDwmBorder;

        Color bgColor, fgColor, dimColor, faintColor, borderColor, gripColor;

        // Paint & layout caching so compact HH:mm mode only repaints once a minute and ticks don't re-measure fonts.
        string lastDisplayKey = "";
        string cachedLayoutKey = "";
        int cachedMode; // 0=time-only, 1=short-wide, 2=two-line, 3=three-line
        RectangleF cachedR1, cachedR2, cachedR3;
        Font cachedFont1, cachedFont2, cachedFont3;
        string drawL1 = "", drawL2 = "", drawL3 = "";

        ToolStripMenuItem miLock, mi12Hour;
        ToolStripMenuItem miThemeAuto, miThemeDark, miThemeLight;
        ToolStripMenuItem[] miOpacities;
        static readonly int[] OpacityPresets = new int[] { 100, 93, 80, 65 };

        public event EventHandler OpenRequested;
        public event EventHandler HideRequested;
        public event EventHandler PositionSaved;
        public event EventHandler SettingsChanged;

        public bool Locked { get { return locked; } }
        public bool Use12Hour { get { return use12Hour; } }
        public int OpacityPercent { get { return opacityPercent; } }
        public string ThemeMode { get { return themeMode; } }

        public HomeClockWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Home Clock";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            ApplyDpiBounds(false);
            ClientSize = DefaultScaledSize();
            ApplyThemeColors();
            Opacity = opacityPercent / 100.0;
            BuildContextMenu();
        }

        public Size DefaultScaledSize()
        {
            return new Size((int)Math.Round(200f * dpiScale), (int)Math.Round(64f * dpiScale));
        }

        void ApplyDpiBounds(bool keepCurrentSize)
        {
            MinimumSize = new Size((int)Math.Round(64f * dpiScale), (int)Math.Round(26f * dpiScale));
            MaximumSize = new Size((int)Math.Round(1400f * dpiScale), (int)Math.Round(600f * dpiScale));
            if (!keepCurrentSize)
                ClientSize = DefaultScaledSize();
        }

        void BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            menu.Items.Add("Open Time Zone Changer", null, delegate
            {
                if (OpenRequested != null) OpenRequested(this, EventArgs.Empty);
            });
            menu.Items.Add(new ToolStripSeparator());

            miLock = new ToolStripMenuItem("Lock position && size");
            miLock.Click += delegate
            {
                locked = !locked;
                if (locked) isHovered = false;
                Invalidate();
                RaiseSettingsChanged();
            };
            menu.Items.Add(miLock);

            mi12Hour = new ToolStripMenuItem("Use 12-hour format");
            mi12Hour.Click += delegate
            {
                use12Hour = !use12Hour;
                InvalidateLayoutCache();
                if (home != null) UpdateTime(home, DateTime.UtcNow, true);
                RaiseSettingsChanged();
            };
            menu.Items.Add(mi12Hour);

            ToolStripMenuItem themeMenu = new ToolStripMenuItem("Theme");
            miThemeAuto = new ToolStripMenuItem("Auto (match taskbar)", null, delegate { SetThemeMode("auto", true); });
            miThemeDark = new ToolStripMenuItem("Dark", null, delegate { SetThemeMode("dark", true); });
            miThemeLight = new ToolStripMenuItem("Light", null, delegate { SetThemeMode("light", true); });
            themeMenu.DropDownItems.Add(miThemeAuto);
            themeMenu.DropDownItems.Add(miThemeDark);
            themeMenu.DropDownItems.Add(miThemeLight);
            menu.Items.Add(themeMenu);

            ToolStripMenuItem opMenu = new ToolStripMenuItem("Opacity");
            miOpacities = new ToolStripMenuItem[OpacityPresets.Length];
            for (int i = 0; i < OpacityPresets.Length; i++)
            {
                int pct = OpacityPresets[i];
                ToolStripMenuItem item = new ToolStripMenuItem(pct + "%", null, delegate
                {
                    SetOpacityPercent(pct, true);
                });
                miOpacities[i] = item;
                opMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(opMenu);

            menu.Items.Add("Reset size", null, delegate
            {
                ClientSize = DefaultScaledSize();
                InvalidateLayoutCache();
                UpdateDwmAttributes();
                if (home != null) UpdateTime(home, DateTime.UtcNow, true);
                if (PositionSaved != null) PositionSaved(this, EventArgs.Empty);
            });
            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add("Hide floating clock", null, delegate
            {
                if (HideRequested != null) HideRequested(this, EventArgs.Empty);
            });

            ContextMenuStrip = menu;
        }

        void UpdateMenuChecks()
        {
            if (miLock != null) miLock.Checked = locked;
            if (mi12Hour != null) mi12Hour.Checked = use12Hour;
            if (miThemeAuto != null) miThemeAuto.Checked = themeMode == "auto";
            if (miThemeDark != null) miThemeDark.Checked = themeMode == "dark";
            if (miThemeLight != null) miThemeLight.Checked = themeMode == "light";
            if (miOpacities != null)
            {
                for (int i = 0; i < OpacityPresets.Length; i++)
                    miOpacities[i].Checked = opacityPercent == OpacityPresets[i];
            }
        }

        void ShowContextMenu()
        {
            UpdateMenuChecks();
            ContextMenuStrip.Show(Cursor.Position);
            // Foreground the popup menu itself so clicking outside dismisses it reliably
            // even though HomeClockWindow uses WS_EX_NOACTIVATE.
            if (ContextMenuStrip.IsHandleCreated)
                Native.SetForegroundWindow(ContextMenuStrip.Handle);
        }

        void RaiseSettingsChanged()
        {
            if (SettingsChanged != null) SettingsChanged(this, EventArgs.Empty);
        }

        public void ApplySettings(bool isLocked, bool is12Hour, int opacityPct, string theme)
        {
            locked = isLocked;
            use12Hour = is12Hour;
            opacityPercent = opacityPct < 50 ? 50 : (opacityPct > 100 ? 100 : opacityPct);
            Opacity = opacityPercent / 100.0;
            themeMode = (theme == "dark" || theme == "light") ? theme : "auto";
            ApplyThemeColors();
            InvalidateLayoutCache();
            if (home != null) UpdateTime(home, DateTime.UtcNow, true);
        }

        public void SetUse12Hour(bool is12Hour)
        {
            if (use12Hour == is12Hour) return;
            use12Hour = is12Hour;
            InvalidateLayoutCache();
            if (home != null) UpdateTime(home, DateTime.UtcNow, true);
        }

        public void RefreshSystemTheme()
        {
            if (themeMode != "auto") return;
            bool wasDark = isDark;
            ApplyThemeColors();
            if (wasDark != isDark)
            {
                lastDisplayKey = "";
                Invalidate();
            }
        }

        void SetThemeMode(string mode, bool notify)
        {
            themeMode = mode;
            ApplyThemeColors();
            lastDisplayKey = "";
            Invalidate();
            if (notify) RaiseSettingsChanged();
        }

        void SetOpacityPercent(int pct, bool notify)
        {
            opacityPercent = pct < 50 ? 50 : (pct > 100 ? 100 : pct);
            Opacity = opacityPercent / 100.0;
            if (notify) RaiseSettingsChanged();
        }

        void ApplyThemeColors()
        {
            isDark = themeMode == "dark" || (themeMode == "auto" && Native.IsSystemDarkTheme());
            if (isDark)
            {
                bgColor = Color.FromArgb(32, 32, 32);
                fgColor = Color.White;
                dimColor = Color.FromArgb(228, 228, 228);
                faintColor = Color.FromArgb(155, 155, 155);
                borderColor = Color.FromArgb(74, 74, 74);
                gripColor = Color.FromArgb(95, 255, 255, 255);
            }
            else
            {
                bgColor = Color.FromArgb(245, 245, 245);
                fgColor = Color.FromArgb(24, 24, 24);
                dimColor = Color.FromArgb(64, 64, 64);
                faintColor = Color.FromArgb(115, 115, 115);
                borderColor = Color.FromArgb(196, 196, 196);
                gripColor = Color.FromArgb(95, 0, 0, 0);
            }
            BackColor = bgColor;
            UpdateDwmAttributes();
        }

        void UpdateDwmAttributes()
        {
            if (!IsHandleCreated) return;
            try
            {
                int corner = ClientSize.Height <= (int)(44f * dpiScale)
                    ? Native.DWMWCP_ROUNDSMALL
                    : Native.DWMWCP_ROUND;
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, 4);

                // Win11 subtle rounded border matching theme (COLORREF is 0x00BBGGRR).
                int colorRef = borderColor.R | (borderColor.G << 8) | (borderColor.B << 16);
                hasDwmBorder = Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref colorRef, 4) == 0;
            }
            catch { hasDwmBorder = false; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW: hide from Alt+Tab
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE: don't steal focus
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            dpiScale = Native.GetWindowDpi(Handle, 96f) / 96f;
            ApplyDpiBounds(true);
            UpdateDwmAttributes();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            InvalidateLayoutCache();
            UpdateDwmAttributes();
            if (home != null) UpdateTime(home, DateTime.UtcNow, true);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (OpenRequested != null) OpenRequested(this, EventArgs.Empty);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right) ShowContextMenu();
        }

        void BeginHoverTracking(bool nonClient)
        {
            Native.TRACKMOUSEEVENT tme = new Native.TRACKMOUSEEVENT();
            tme.cbSize = Marshal.SizeOf(typeof(Native.TRACKMOUSEEVENT));
            tme.dwFlags = Native.TME_LEAVE | (nonClient ? Native.TME_NONCLIENT : 0u);
            tme.hwndTrack = Handle;
            Native.TrackMouseEvent(ref tme);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED)
            {
                int newDpi = unchecked((int)(long)m.WParam) & 0xFFFF;
                if (newDpi >= 72 && newDpi <= 480)
                {
                    dpiScale = newDpi / 96f;
                    ApplyDpiBounds(true);
                    RECT rc = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                    Native.SetWindowPos(Handle, IntPtr.Zero,
                        rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top,
                        Native.SWP_NOACTIVATE);
                    InvalidateLayoutCache();
                    UpdateDwmAttributes();
                    if (home != null) UpdateTime(home, DateTime.UtcNow, true);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                if (locked)
                {
                    m.Result = new IntPtr(1); // HTCLIENT -> prevent dragging or resizing
                    return;
                }
                int grip = Math.Max(5, (int)Math.Round(7f * dpiScale));
                int lp = unchecked((int)(long)m.LParam);
                Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                bool l = p.X < grip, r = p.X >= ClientSize.Width - grip;
                bool t = p.Y < grip, b = p.Y >= ClientSize.Height - grip;
                int hit = 2; // HTCAPTION -> drag to move
                if (t && l) hit = 13; else if (t && r) hit = 14;
                else if (b && l) hit = 16; else if (b && r) hit = 17;
                else if (l) hit = 10; else if (r) hit = 11;
                else if (t) hit = 12; else if (b) hit = 15;
                m.Result = new IntPtr(hit);
                return;
            }
            if (m.Msg == WM_NCMOUSEMOVE || m.Msg == WM_MOUSEMOVE)
            {
                if (!locked && !isHovered)
                {
                    isHovered = true;
                    BeginHoverTracking(m.Msg == WM_NCMOUSEMOVE);
                    Invalidate();
                }
            }
            if (m.Msg == WM_NCMOUSELEAVE || m.Msg == WM_MOUSELEAVE)
            {
                if (isHovered)
                {
                    if (!Bounds.Contains(Cursor.Position))
                    {
                        isHovered = false;
                        Invalidate();
                    }
                    else
                    {
                        BeginHoverTracking(!locked);
                    }
                }
            }
            if (m.Msg == WM_NCLBUTTONDBLCLK)
            {
                if (OpenRequested != null) OpenRequested(this, EventArgs.Empty);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_NCRBUTTONUP)
            {
                ShowContextMenu();
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == WM_EXITSIZEMOVE && PositionSaved != null)
                PositionSaved(this, EventArgs.Empty);
        }

        public void UpdateTime(TimeZoneInfo homeZone, DateTime utcNow)
        {
            UpdateTime(homeZone, utcNow, false);
        }

        public void UpdateTime(TimeZoneInfo homeZone, DateTime utcNow, bool forceRepaint)
        {
            home = homeZone;
            if (home == null) return;

            DateTime t = TimeZoneInfo.ConvertTimeFromUtc(utcNow, home);
            string city = TimeZoneHelper.ShortName(home);
            string offset = TimeZoneHelper.FormatOffset(home.GetUtcOffset(utcNow));

            // Determine whether seconds are visible at the current logical size so compact HH:mm
            // mode avoids repainting 59 out of 60 seconds every minute.
            float logW = ClientSize.Width / dpiScale;
            float logH = ClientSize.Height / dpiScale;
            float pad = Math.Max(4f, Math.Min(ClientSize.Width, ClientSize.Height) / 12f);
            float areaW = Math.Max(1f, ClientSize.Width - 2f * pad);
            float areaH = Math.Max(1f, ClientSize.Height - 1.2f * pad);
            float aspect = areaW / areaH;

            bool showsSeconds =
                (logH >= 96f && logW >= 210f) ||
                (logH < 44f && aspect >= 5.5f) ||
                (logH >= 40f && logW >= 140f) ||
                (logH < 40f && aspect >= 3.2f);

            string timeKey = TimeZoneHelper.FormatTime(t, use12Hour, showsSeconds);
            string dateKey = t.ToString("yyyyMMdd");
            string key = string.Concat(
                timeKey, "|", dateKey, "|", city, "|", offset, "|",
                ClientSize.Width, "x", ClientSize.Height, "|", isDark ? "D" : "L", "|", use12Hour ? "12" : "24");

            if (!forceRepaint && key == lastDisplayKey) return;
            lastDisplayKey = key;
            Invalidate();
        }

        // Re-asserts topmost z-order without interfering with fullscreen apps or open context menus.
        public void KeepOnTop(bool force)
        {
            if (!Visible || !IsHandleCreated) return;
            if (!force)
            {
                if (Native.IsFullscreenAppActive()) return;
                if (ContextMenuStrip != null && ContextMenuStrip.Visible) return;
            }
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        // ---------- Adaptive layout with cached Font measurements ----------

        void InvalidateLayoutCache()
        {
            cachedLayoutKey = "";
            lastDisplayKey = "";
            DisposeCachedFonts();
        }

        void DisposeCachedFonts()
        {
            if (cachedFont1 != null) { cachedFont1.Dispose(); cachedFont1 = null; }
            if (cachedFont2 != null) { cachedFont2.Dispose(); cachedFont2 = null; }
            if (cachedFont3 != null) { cachedFont3.Dispose(); cachedFont3 = null; }
        }

        void EnsureLayout(Graphics g, DateTime t, string city, string offset)
        {
            float minInfoPx = 10f * dpiScale;
            int pad = Math.Max(4, Math.Min(ClientSize.Width, ClientSize.Height) / 12);
            RectangleF area = new RectangleF(pad, pad * 0.6f, ClientSize.Width - 2 * pad, ClientSize.Height - 1.2f * pad);
            float w = area.Width, h = area.Height, aspect = w / Math.Max(1f, h);
            float logW = w / dpiScale, logH = h / dpiScale;

            string dateLong = t.ToString("dddd, d MMMM yyyy");
            string dateShort = t.ToString("ddd d MMM");
            string dateTiny = t.ToString("ddd d");

            string layoutKey = string.Concat(
                ClientSize.Width, "x", ClientSize.Height, "|", dpiScale.ToString("F2"), "|",
                dateLong, "|", dateShort, "|", city, "|", offset, "|", use12Hour ? "12" : "24");

            if (layoutKey == cachedLayoutKey && cachedFont1 != null)
            {
                // Update only the live time strings; reuse all cached fonts and rectangles.
                UpdateDynamicLines(t, city, offset, dateLong, dateShort, dateTiny, logW, aspect);
                return;
            }

            DisposeCachedFonts();
            cachedLayoutKey = layoutKey;
            cachedMode = 0;
            drawL1 = ""; drawL2 = ""; drawL3 = "";

            // Large: three lines
            if (logH >= 96f && logW >= 210f)
            {
                RectangleF r1 = new RectangleF(area.X, area.Y, w, h * 0.44f);
                RectangleF r2 = new RectangleF(area.X, r1.Bottom, w, h * 0.34f);
                RectangleF r3 = new RectangleF(area.X, r2.Bottom, w, h * 0.22f);
                string footer = "Home \u00B7 " + city + " \u00B7 " + offset;
                float f2 = FitSize(g, dateLong, r2, false);
                float f3 = FitSize(g, footer, r3, false);
                if (f2 >= minInfoPx && f3 >= minInfoPx)
                {
                    string tmpl = TimeZoneHelper.TimeTemplate(use12Hour, true);
                    cachedMode = 3;
                    cachedR1 = r1; cachedR2 = r2; cachedR3 = r3;
                    cachedFont1 = MakeFont(FitSize(g, tmpl, r1, true), true);
                    cachedFont2 = MakeFont(Math.Min(f2, f3 * 1.25f), false);
                    cachedFont3 = MakeFont(Math.Min(f3, f2), false);
                    drawL1 = TimeZoneHelper.FormatTime(t, use12Hour, true);
                    drawL2 = dateLong;
                    drawL3 = footer;
                    return;
                }
            }

            // Short & wide: single line with date (fit both template and actual localized text so non-English never clips)
            if (logH < 44f && aspect >= 5.5f)
            {
                string line = TimeZoneHelper.FormatTime(t, use12Hour, true) + "  \u00B7  " + dateShort;
                string tmpl = TimeZoneHelper.TimeTemplate(use12Hour, true) + "  \u00B7  Wed 30 Sep";
                float px = Math.Min(FitSize(g, tmpl, area, true), FitSize(g, line, area, true));
                cachedMode = 1;
                cachedR1 = area;
                cachedFont1 = MakeFont(px, true);
                drawL1 = line;
                return;
            }

            // Two lines: time + most detailed readable info
            if (logH >= 40f)
            {
                bool secs = logW >= 140f;
                RectangleF r1 = new RectangleF(area.X, area.Y, w, h * 0.54f);
                RectangleF r2 = new RectangleF(area.X, r1.Bottom, w, h * 0.46f);
                string[] infos = new string[]
                {
                    "Home \u00B7 " + city + " \u00B7 " + dateShort,
                    city + " \u00B7 " + dateShort,
                    dateShort,
                    dateTiny
                };
                string tmpl = TimeZoneHelper.TimeTemplate(use12Hour, secs);
                float timePx = FitSize(g, tmpl, r1, true);
                foreach (string info in infos)
                {
                    float f = Math.Min(FitSize(g, info, r2, false), timePx * 0.85f);
                    if (f >= minInfoPx)
                    {
                        cachedMode = 2;
                        cachedR1 = r1; cachedR2 = r2;
                        cachedFont1 = MakeFont(timePx, true);
                        cachedFont2 = MakeFont(f, false);
                        drawL1 = TimeZoneHelper.FormatTime(t, use12Hour, secs);
                        drawL2 = info;
                        return;
                    }
                }
            }

            // Fallback: time only
            bool fallbackSecs = aspect >= 3.2f;
            string fbTmpl = TimeZoneHelper.TimeTemplate(use12Hour, fallbackSecs);
            cachedMode = 0;
            cachedR1 = area;
            cachedFont1 = MakeFont(FitSize(g, fbTmpl, area, true), true);
            drawL1 = TimeZoneHelper.FormatTime(t, use12Hour, fallbackSecs);
        }

        void UpdateDynamicLines(DateTime t, string city, string offset, string dateLong, string dateShort, string dateTiny, float logW, float aspect)
        {
            if (cachedMode == 3)
            {
                drawL1 = TimeZoneHelper.FormatTime(t, use12Hour, true);
                drawL2 = dateLong;
                drawL3 = "Home \u00B7 " + city + " \u00B7 " + offset;
            }
            else if (cachedMode == 1)
            {
                drawL1 = TimeZoneHelper.FormatTime(t, use12Hour, true) + "  \u00B7  " + dateShort;
            }
            else if (cachedMode == 2)
            {
                drawL1 = TimeZoneHelper.FormatTime(t, use12Hour, logW >= 140f);
                // drawL2 is date/city text cached for this layoutKey
            }
            else
            {
                drawL1 = TimeZoneHelper.FormatTime(t, use12Hour, aspect >= 3.2f);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(bgColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            if (home != null)
            {
                DateTime utc = DateTime.UtcNow;
                DateTime t = TimeZoneInfo.ConvertTimeFromUtc(utc, home);
                string city = TimeZoneHelper.ShortName(home);
                string offset = TimeZoneHelper.FormatOffset(home.GetUtcOffset(utc));

                EnsureLayout(g, t, city, offset);

                if (cachedFont1 != null) DrawText(g, drawL1, cachedR1, cachedFont1, fgColor);
                if (cachedMode >= 2 && cachedFont2 != null) DrawText(g, drawL2, cachedR2, cachedFont2, dimColor);
                if (cachedMode == 3 && cachedFont3 != null) DrawText(g, drawL3, cachedR3, cachedFont3, faintColor);
            }

            // Fallback 1px border on Windows 10 where DWMWA_BORDER_COLOR is unsupported.
            if (!hasDwmBorder)
            {
                using (Pen borderPen = new Pen(borderColor, 1f))
                {
                    g.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                }
            }

            // Hover-only resize grip (hidden when locked or at very small sizes so it never overlaps digits).
            if (isHovered && !locked &&
                ClientSize.Width >= (int)(85f * dpiScale) &&
                ClientSize.Height >= (int)(34f * dpiScale))
            {
                int dot = Math.Max(2, (int)Math.Round(2f * dpiScale));
                int step = Math.Max(3, (int)Math.Round(3f * dpiScale));
                int margin = Math.Max(4, (int)Math.Round(4f * dpiScale));
                using (Brush gb = new SolidBrush(gripColor))
                {
                    int cw = ClientSize.Width, ch = ClientSize.Height;
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j <= i; j++)
                            g.FillRectangle(gb, cw - margin - (i - j) * step - dot, ch - margin - j * step - dot, dot, dot);
                }
            }
        }

        static Font MakeFont(float px, bool bold)
        {
            return new Font(bold ? "Segoe UI Semibold" : "Segoe UI", Math.Max(1f, px), FontStyle.Regular, GraphicsUnit.Pixel);
        }

        static float FitSize(Graphics g, string text, RectangleF r, bool bold)
        {
            const float refPx = 100f;
            using (Font f = MakeFont(refPx, bold))
            {
                SizeF sz = g.MeasureString(text, f, PointF.Empty, StringFormat.GenericTypographic);
                if (sz.Width <= 0 || sz.Height <= 0) return refPx;
                float byW = refPx * r.Width * 0.9f / sz.Width;
                float byH = refPx * r.Height / (f.GetHeight(g) * 0.92f);
                return Math.Max(1f, Math.Min(byW, byH));
            }
        }

        static void DrawText(Graphics g, string text, RectangleF r, Font f, Color c)
        {
            using (Brush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                float lh = f.GetHeight(g);
                float cy = r.Y + r.Height / 2f;
                RectangleF box = new RectangleF(r.X - r.Width, cy - lh, r.Width * 3f, lh * 2f);
                g.DrawString(text, f, b, box, sf);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeCachedFonts();
                if (ContextMenuStrip != null)
                {
                    ContextMenuStrip.Dispose();
                    ContextMenuStrip = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}

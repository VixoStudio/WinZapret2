using System.Diagnostics;
using System.Drawing;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace WinZapret2;

public class BufferedPanel : Panel
{
    public BufferedPanel() { DoubleBuffered = true; }
}

public class MainForm : Form
{
    readonly string[] _args;
    bool _hiddenStart, _exiting, _balloonShown, _initialized;

    // sidebar
    BufferedPanel _side, _brandMark;
    NavButton _navHome, _navChecks, _navSettings, _navLogs;
    Panel _footDot; Label _footState, _footVer, _exitLink;
    Color _footColor = Ui.Text3;

    // content
    Panel _content;
    BufferedPanel _pgHome, _pgChecks, _pgSettings, _pgLogs;
    string _page = "home";

    // home
    Label _hTitle, _hSub, _hLog;
    PowerButton _power;
    PingChip _pingD, _pingY;

    // checks
    readonly CheckRow[] _rows = new CheckRow[4];
    Button _btnCheck;
    Label _checksHint;

    // settings
    Toggle _tgAutostart;
    Toggle _tgDiscord, _tgYouTube;
    int _yTgDiscord, _yTgYoutube;
    TextBox _tbTcp, _tbUdp;
    Button _btnPorts;
    ListBox _lbLists;
    TextBox _tbList;
    Button _btnListSave, _btnListCancel;
    Label _lblListInfo, _lblListMsg;
    Button _btnUpdates;
    Label _lblUpdates;
    string _listFile;

    // logs
    TextBox _tbLog;
    int _logCountShown = -1;

    // tray / runtime
    NotifyIcon _tray;
    ContextMenuStrip _trayMenu;
    ToolStripMenuItem _trayStatus, _trayToggle;
    string _trayTipShown = "";
    System.Windows.Forms.Timer _timer;
    EventWaitHandle _showEvent;
    Thread _showThread;
    DateTime _lastPing = DateTime.MinValue, _lastTick = DateTime.MinValue;
    bool _pingBusy, _tickBusy, _checksBusy;
    ProbeResult _pD, _pY;
    DateTime _checksAt;

    AppState St => Flow.St;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr hProcess);

    void ApplyDarkTitle()
    {
        try
        {
            int one = 1;
            // Win10 2004+ / Win11: 20 = DWMWA_USE_IMMERSIVE_DARK_MODE; older 1809: 19
            if (DwmSetWindowAttribute(Handle, 20, ref one, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref one, sizeof(int));
        }
        catch { }
    }

    // drop the pagefile-eligible pages when hidden to tray
    void TrimMemory()
    {
        try
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
        }
        catch { }
    }

    public MainForm(string[] args)
    {
        _args = args ?? Array.Empty<string>();
        Text = "WinZapret 2";
        ClientSize = new Size(960, 620);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Ui.Bg;
        ForeColor = Ui.Text;
        Font = Ui.Base;
        DoubleBuffered = true;
        try { Icon = new Icon(AppPaths.IconFile); } catch { }

        BuildSidebar();
        _content = new Panel { BackColor = Ui.Bg };
        Controls.Add(_content);
        BuildHome();
        BuildChecks();
        BuildSettings();
        BuildLogs();
        ShowPage("home");

        InitTray();

        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ExitEventName);
            var toggleEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ToggleEventName);
            _showThread = new Thread(() =>
            {
                var waits = new WaitHandle[] { _showEvent, exitEvent, toggleEvent };
                while (true)
                {
                    int idx;
                    try { idx = WaitHandle.WaitAny(waits); } catch { break; }
                    if (idx == 1)
                    {
                        try { BeginInvoke((Action)(() => ExitApp())); } catch { }
                        break;
                    }
                    if (idx == 2)
                    {
                        try { BeginInvoke((Action)(() => { _ = OnPowerClick(); })); } catch { }
                        continue;
                    }
                    try { BeginInvoke((Action)ShowFromTray); } catch { break; }
                }
            }) { IsBackground = true };
            _showThread.Start();
        }
        catch { }

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += OnTick;

        Load += (s, e) => OnLoadInit();
        Resize += (s, e) =>
        {
            if (WindowState == FormWindowState.Minimized && _initialized && !_exiting) { HideToTray(true); return; }
            LayoutAll();
        };
        FormClosing += OnFormClosingHandler;
        VisibleChanged += (s, e) =>
        {
            if (!Visible || !_initialized) return;
            _lastPing = DateTime.MinValue;   // ping right away after showing from tray
            RefreshUi();
        };
    }

    // ============================ layout ============================

    void LayoutAll()
    {
        if (_side == null || _content == null) return;
        int W = ClientSize.Width, H = ClientSize.Height;
        _side.Bounds = new Rectangle(0, 0, 232, H);
        _content.Bounds = new Rectangle(232, 0, W - 232, H);
        _pgHome.Bounds = new Rectangle(0, 0, _content.Width, _content.Height);
        _pgChecks.Bounds = new Rectangle(0, 0, _content.Width, _content.Height);
        _pgSettings.Bounds = new Rectangle(0, 0, _content.Width, _content.Height);
        _pgLogs.Bounds = new Rectangle(0, 0, _content.Width, _content.Height);
        PositionFooter();
        LayoutHome();
        LayoutChecks();
        LayoutSettings();
        LayoutLogs();
    }

    void PositionFooter()
    {
        int h = _side.Height;
        _footDot.Location = new Point(18, h - 56);
        _footState.Location = new Point(36, h - 59);
        _footVer.Location = new Point(18, h - 30);
        _exitLink.Location = new Point(176, h - 29);
    }

    // ============================ sidebar ============================

    void BuildSidebar()
    {
        _side = new BufferedPanel { BackColor = Ui.Side };
        Controls.Add(_side);
        _side.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Line, 1f);
            e.Graphics.DrawLine(pen, _side.Width - 1, 0, _side.Width - 1, _side.Height);
        };

        _brandMark = new BufferedPanel { Location = new Point(18, 20), Size = new Size(34, 34), BackColor = Color.Transparent };
        _brandMark.Paint += (s, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = Ui.Round(new RectangleF(0, 0, 33, 33), 10);
            using var b = new SolidBrush(Ui.AccentSoft);
            g.FillPath(b, path);
            using var pen = new Pen(Ui.Accent, 2f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            g.DrawArc(pen, 9, 9, 15, 15, -55, 290);
            g.DrawLine(pen, 16.5f, 7, 16.5f, 16.5f);
        };
        _side.Controls.Add(_brandMark);

        _side.Controls.Add(new Label { Text = "WinZapret 2", Font = Ui.Brand, ForeColor = Ui.Text, AutoSize = true, Location = new Point(62, 18), BackColor = Color.Transparent });
        _side.Controls.Add(new Label { Text = "обход DPI · Windows", Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Location = new Point(62, 40), BackColor = Color.Transparent });

        _navHome = new NavButton { Kind = "home", Title = "Главная", Location = new Point(12, 84), Width = 208 };
        _navChecks = new NavButton { Kind = "checks", Title = "Диагностика", Location = new Point(12, 126), Width = 208 };
        _navSettings = new NavButton { Kind = "settings", Title = "Настройки", Location = new Point(12, 168), Width = 208 };
        _navLogs = new NavButton { Kind = "logs", Title = "Журнал", Location = new Point(12, 210), Width = 208 };
        _navHome.Click += (s, e) => ShowPage("home");
        _navChecks.Click += (s, e) => ShowPage("checks");
        _navSettings.Click += (s, e) => ShowPage("settings");
        _navLogs.Click += (s, e) => ShowPage("logs");
        _side.Controls.AddRange(new Control[] { _navHome, _navChecks, _navSettings, _navLogs });

        _footDot = new Panel { Size = new Size(10, 10), BackColor = Color.Transparent };
        _footDot.Paint += (s, e) =>
        {
            using var b = new SolidBrush(_footColor);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillEllipse(b, 1, 1, 8, 8);
        };
        _footState = new Label { Text = "Защита выключена", Font = Ui.Small, ForeColor = Ui.Text2, AutoSize = true, BackColor = Color.Transparent };
        _footVer = new Label { Text = "v" + AppPaths.AppVersion, Font = Ui.Mono, ForeColor = Ui.Text3, AutoSize = true, BackColor = Color.Transparent };
        _exitLink = new Label { Text = "Выход", Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Cursor = Cursors.Hand, BackColor = Color.Transparent };
        _exitLink.Click += (s, e) => ExitApp("кнопка «Выход»");
        _side.Controls.AddRange(new Control[] { _footDot, _footState, _footVer, _exitLink });
    }

    // ============================ pages ============================

    static void AddPageHead(Panel pg, string title, string sub)
    {
        pg.Controls.Add(new Label { Text = title, Font = Ui.H1, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, 26), BackColor = Color.Transparent });
        pg.Controls.Add(new Label { Text = sub, Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Location = new Point(40, 60), BackColor = Color.Transparent });
    }

    void BuildHome()
    {
        _pgHome = new BufferedPanel { BackColor = Ui.Bg, Visible = false };
        _content.Controls.Add(_pgHome);

        _hTitle = new Label { AutoSize = false, Font = Ui.Title, ForeColor = Ui.Text, BackColor = Color.Transparent, Text = "Защита выключена", TextAlign = ContentAlignment.MiddleCenter };
        _hSub = new Label { AutoSize = false, Font = Ui.Base, ForeColor = Ui.Text3, BackColor = Color.Transparent, Text = "", TextAlign = ContentAlignment.MiddleCenter };
        _power = new PowerButton();
        _power.Click += async (s, e) => await OnPowerClick();
        _pingD = new PingChip("Discord");
        _pingY = new PingChip("YouTube");
        _pingD.Location = new Point(0, 0);
        _pingY.Location = new Point(_pingD.Width + 10, 0);
        _hLog = new Label { AutoSize = false, Font = Ui.Mono, ForeColor = Ui.Text3, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter };

        _pgHome.Controls.AddRange(new Control[] { _hTitle, _hSub, _power, _pingD, _pingY, _hLog });
        _pgHome.Resize += (s, e) => LayoutHome();
    }

    void LayoutHome()
    {
        if (_pgHome == null || _pgHome.Width < 100) return;
        int W = _pgHome.Width, H = _pgHome.Height;
        int cx = W / 2;
        int totalH = 38 + 6 + 20 + 22 + 206 + 20 + 34 + 16 + 66;
        int top = Math.Max(16, (H - totalH) / 2);
        _hTitle.Bounds = new Rectangle(cx - 300, top, 600, 38);
        _hSub.Bounds = new Rectangle(cx - 300, top + 42, 600, 20);
        _power.Location = new Point(cx - _power.Width / 2, top + 90);
        int pingsW = (_pingD.Visible ? _pingD.Width : 0) + ((_pingD.Visible && _pingY.Visible) ? 10 : 0) + (_pingY.Visible ? _pingY.Width : 0);
        int py = top + 90 + 206 + 22;
        int px = cx - pingsW / 2;
        _pingD.Location = new Point(px, py);
        _pingY.Location = new Point(px + (_pingD.Visible ? _pingD.Width + ((_pingD.Visible && _pingY.Visible) ? 10 : 0) : 0), py);
        _hLog.Bounds = new Rectangle(cx - 260, py + 34 + 16, 520, 80);
    }

    void BuildChecks()
    {
        _pgChecks = new BufferedPanel { BackColor = Ui.Bg, Visible = false };
        _content.Controls.Add(_pgChecks);
        AddPageHead(_pgChecks, "Диагностика", "Проверка реальной доступности сервисов при включённой защите");

        _btnCheck = Ui.Btn("Проверить сейчас", false, 170);
        _btnCheck.Location = new Point(40, 96);
        _btnCheck.Click += async (s, e) => await RunChecksAsync();
        _pgChecks.Controls.Add(_btnCheck);

        for (int i = 0; i < 4; i++)
        {
            _rows[i] = new CheckRow();
            _pgChecks.Controls.Add(_rows[i]);
        }
        _checksHint = new Label { AutoSize = true, Font = Ui.Small, ForeColor = Ui.Text3, BackColor = Color.Transparent, Text = "Проверок ещё не было" };
        _pgChecks.Controls.Add(_checksHint);
        _pgChecks.Resize += (s, e) => LayoutChecks();
    }

    void LayoutChecks()
    {
        if (_pgChecks == null || _pgChecks.Width < 100) return;
        int W = _pgChecks.Width;
        for (int i = 0; i < 4; i++) _rows[i].Bounds = new Rectangle(40, 148 + i * 54, W - 80, 46);
        _checksHint.Location = new Point(40, 148 + 4 * 54 + 8);
    }

    void BuildSettings()
    {
        _pgSettings = new BufferedPanel { BackColor = Ui.Bg, Visible = false, AutoScroll = true };
        _content.Controls.Add(_pgSettings);
        AddPageHead(_pgSettings, "Настройки", "Запуск, порты игр, списки хостов, обновления");

        int y = 100;
        _pgSettings.Controls.Add(new Label { Text = "Запуск", Font = Ui.Brand, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        y += 30;
        _pgSettings.Controls.Add(new Label { Text = "Автозапуск при входе в Windows", Font = Ui.Base, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        _pgSettings.Controls.Add(new Label { Text = "Задача планировщика с максимальными правами — без окна UAC", Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Location = new Point(40, y + 22), BackColor = Color.Transparent });
        _tgAutostart = new Toggle();
        _tgAutostart.Changed += () =>
        {
            if (St == null) return;
            St.Autostart = _tgAutostart.On;
            StateStore.Save(St);
            if (_tgAutostart.On)
            {
                bool ok = AutoStart.Ensure();
                Log.Write(ok ? "автозапуск включён" : "автозапуск: не удалось создать задачу");
            }
            else
            {
                AutoStart.Remove();
                Log.Write("автозапуск выключен");
            }
        };
        _pgSettings.Controls.Add(_tgAutostart);
        y += 62;

        _pgSettings.Controls.Add(new Label { Text = "Что проверять", Font = Ui.Brand, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        y += 30;
        _pgSettings.Controls.Add(new Label { Text = "Discord (включая голосовой чат)", Font = Ui.Base, ForeColor = Ui.Text2, AutoSize = true, Location = new Point(40, y + 3), BackColor = Color.Transparent });
        _pgSettings.Controls.Add(new Label { Text = "YouTube", Font = Ui.Base, ForeColor = Ui.Text2, AutoSize = true, Location = new Point(40, y + 43), BackColor = Color.Transparent });
        _yTgDiscord = y + 1;
        _yTgYoutube = y + 41;
        _tgDiscord = new Toggle();
        _tgYouTube = new Toggle();
        _tgDiscord.Changed += () =>
        {
            if (St == null) return;
            if (!_tgDiscord.On && !_tgYouTube.On) { _tgDiscord.Set(true); return; }
            ApplyTargets();
        };
        _tgYouTube.Changed += () =>
        {
            if (St == null) return;
            if (!_tgYouTube.On && !_tgDiscord.On) { _tgYouTube.Set(true); return; }
            ApplyTargets();
        };
        _pgSettings.Controls.Add(_tgDiscord);
        _pgSettings.Controls.Add(_tgYouTube);
        y += 84;

        _pgSettings.Controls.Add(new Label { Text = "Игровые порты", Font = Ui.Brand, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        y += 30;
        _pgSettings.Controls.Add(new Label { Text = "TCP", Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        _pgSettings.Controls.Add(new Label { Text = "UDP", Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Location = new Point(210, y), BackColor = Color.Transparent });
        _tbTcp = MakeInput(40, y + 18, 150);
        _tbUdp = MakeInput(210, y + 18, 150);
        _btnPorts = Ui.Btn("Сохранить", false, 120);
        _btnPorts.Location = new Point(378, y + 16);
        _btnPorts.Click += (s, e) =>
        {
            if (St == null) return;
            St.GameFilter.Tcp = Regex.Replace(_tbTcp.Text, @"[^\d,\-]", "");
            St.GameFilter.Udp = Regex.Replace(_tbUdp.Text, @"[^\d,\-]", "");
            _tbTcp.Text = St.GameFilter.Tcp;
            _tbUdp.Text = St.GameFilter.Udp;
            StateStore.Save(St);
            Log.Write("игровые порты сохранены");
        };
        _pgSettings.Controls.AddRange(new Control[] { _tbTcp, _tbUdp, _btnPorts });
        y += 62;

        _pgSettings.Controls.Add(new Label { Text = "Списки хостов", Font = Ui.Brand, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        _pgSettings.Controls.Add(new Label { Text = "Домены и IP-подсети; изменения применятся при перезапуске движка", Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Location = new Point(200, y + 4), BackColor = Color.Transparent });
        y += 30;

        _lbLists = new ListBox
        {
            Location = new Point(40, y + 2), Size = new Size(210, 150),
            BackColor = Ui.Surface, ForeColor = Ui.Text, BorderStyle = BorderStyle.None, Font = Ui.Base, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26,
        };
        _lbLists.DrawItem += (s, e) =>
        {
            if (e.Index < 0) return;
            e.DrawBackground();
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using var b = new SolidBrush(sel ? Ui.Surface3 : Ui.Surface);
            e.Graphics.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(e.Graphics, _lbLists.Items[e.Index].ToString(), Ui.Small, e.Bounds, sel ? Ui.Text : Ui.Text2, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
        _lbLists.SelectedIndexChanged += (s, e) => OpenList(_lbLists.SelectedIndex);

        _tbList = new TextBox
        {
            Location = new Point(264, y), Size = new Size(400, 152), Multiline = true, ScrollBars = ScrollBars.Vertical,
            BackColor = Ui.Surface, ForeColor = Ui.Text, BorderStyle = BorderStyle.None, Font = Ui.Mono, AcceptsReturn = true, WordWrap = false,
        };
        _lblListInfo = new Label { Font = Ui.Mono, ForeColor = Ui.Text3, AutoSize = true, BackColor = Color.Transparent };
        _btnListSave = Ui.Btn("Сохранить", true, 110); _btnListSave.Height = 32;
        _btnListSave.Click += (s, e) => SaveList();
        _btnListCancel = Ui.Btn("Отменить", false, 100); _btnListCancel.Height = 32;
        _btnListCancel.Click += (s, e) => OpenList(_lbLists.SelectedIndex);
        _lblListMsg = new Label { Font = Ui.Small, ForeColor = Ui.Warn, AutoSize = true, BackColor = Color.Transparent };
        _pgSettings.Controls.AddRange(new Control[] { _lbLists, _tbList, _lblListInfo, _btnListSave, _btnListCancel, _lblListMsg });
        y += 168;

        _pgSettings.Controls.Add(new Label { Text = "Обновления", Font = Ui.Brand, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        y += 28;
        _btnUpdates = Ui.Btn("Проверить", false, 120);
        _btnUpdates.Location = new Point(40, y);
        _btnUpdates.Click += async (s, e) => await CheckUpdatesAsync();
        _lblUpdates = new Label { Font = Ui.Mono, ForeColor = Ui.Text2, AutoSize = true, BackColor = Color.Transparent, Location = new Point(176, y + 10) };
        _pgSettings.Controls.AddRange(new Control[] { _btnUpdates, _lblUpdates });
        y += 54;

        _pgSettings.Controls.Add(new Label { Text = "О приложении", Font = Ui.Brand, ForeColor = Ui.Text, AutoSize = true, Location = new Point(40, y), BackColor = Color.Transparent });
        _pgSettings.Controls.Add(new Label
        {
            Text = $"WinZapret 2 v{AppPaths.AppVersion} — WinForms-версия (минимум памяти)\r\nЯдра: bol-van zapret {Catalog.Data.VerBolvan} (winws) · Flowseal {Catalog.Data.VerFlowseal} (winws2 + Lua)\r\nЗакрытие окна сворачивает панель в трей — защита продолжает работать",
            Font = Ui.Small, ForeColor = Ui.Text3, AutoSize = true, Location = new Point(40, y + 26), BackColor = Color.Transparent,
        });
        _pgSettings.Resize += (s, e) => LayoutSettings();
    }

    TextBox MakeInput(int x, int y, int w) => new TextBox
    {
        Location = new Point(x, y), Width = w, Height = 32,
        BackColor = Ui.Surface2, ForeColor = Ui.Text, BorderStyle = BorderStyle.FixedSingle, Font = Ui.Mono,
    };

    void PinToggle() { }

    void ApplyTargets()
    {
        if (St == null) return;
        St.Targets.Discord = _tgDiscord.On;
        St.Targets.YouTube = _tgYouTube.On;
        StateStore.Save(St);
        Log.Write($"цели проверки: Discord={_tgDiscord.On}, YouTube={_tgYouTube.On}");
        RefreshUi();
    }

    void LayoutSettings()
    {
        if (_pgSettings == null || _tgAutostart == null) return;
        int W = _pgSettings.ClientSize.Width;
        _tgAutostart.Location = new Point(W - 40 - 42, 130);
        _tgDiscord.Location = new Point(W - 40 - 42, _yTgDiscord);
        _tgYouTube.Location = new Point(W - 40 - 42, _yTgYoutube);
        _tbList.Width = Math.Max(200, W - 264 - 40 - 16);
        int bx = _tbList.Right - 110;
        _btnListSave.Location = new Point(bx, _tbList.Bottom + 8);
        _btnListCancel.Location = new Point(bx - 116, _tbList.Bottom + 8);
        _lblListInfo.Location = new Point(264, _tbList.Bottom + 14);
        _lblListMsg.Location = new Point(264, _tbList.Bottom + 38);
    }

    void BuildLogs()
    {
        _pgLogs = new BufferedPanel { BackColor = Ui.Bg, Visible = false };
        _content.Controls.Add(_pgLogs);
        AddPageHead(_pgLogs, "Журнал", "Консоль движка и события панели");
        var btn = Ui.Btn("Очистить", false, 120);
        btn.Location = new Point(40, 96);
        btn.Click += (s, e) => { Log.Clear(); _logCountShown = -1; RefreshLogs(true); };
        _pgLogs.Controls.Add(btn);
        _tbLog = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = false,
            BackColor = Ui.Surface, ForeColor = Ui.Text2, BorderStyle = BorderStyle.None, Font = Ui.Mono,
        };
        _pgLogs.Controls.Add(_tbLog);
        _pgLogs.Resize += (s, e) => LayoutLogs();
    }

    void LayoutLogs()
    {
        if (_pgLogs == null || _tbLog == null || _pgLogs.Width < 100) return;
        _tbLog.Bounds = new Rectangle(40, 148, _pgLogs.Width - 80, Math.Max(120, _pgLogs.Height - 190));
    }

    // ============================ pages switch ============================

    void ShowPage(string name)
    {
        _page = name;
        _navHome.Active = name == "home"; _navHome.Invalidate();
        _navChecks.Active = name == "checks"; _navChecks.Invalidate();
        _navSettings.Active = name == "settings"; _navSettings.Invalidate();
        _navLogs.Active = name == "logs"; _navLogs.Invalidate();
        _pgHome.Visible = name == "home";
        _pgChecks.Visible = name == "checks";
        _pgSettings.Visible = name == "settings";
        _pgLogs.Visible = name == "logs";
        if (name == "logs") RefreshLogs(true);
        if (name == "checks" && _initialized && !_checksBusy) _ = RunChecksAsync();
    }

    // ============================ init / lifecycle ============================

    void OnLoadInit()
    {
        ApplyDarkTitle();
        LayoutAll();
        try
        {
            Flow.St = StateStore.Load();
            if (Flow.St.Autostart)
            {
                _ = Task.Run(() =>
                {
                    bool ok = AutoStart.Ensure();
                    Log.Write("задача автозапуска " + (ok ? "обновлена" : "не обновилась"));
                });
            }
            Engine.CleanupOrphans(Flow.St);
            Engine.AdoptFromState(Flow.St, true);
            if (Engine.Running)
            {
                Flow.Phase = "connected";
                Flow.ActivePreset = Flow.St.Engine.Preset ?? Flow.St.Autopilot.LastWorking;
                Log.Write($"движок уже работает (pid {Engine.Pid}) — защита активна");
            }
            _tgAutostart.Set(Flow.St.Autostart);
            _tgDiscord.Set(Flow.St.Targets?.Discord ?? true);
            _tgYouTube.Set(Flow.St.Targets?.YouTube ?? true);
            _tbTcp.Text = Flow.St.GameFilter.Tcp;
            _tbUdp.Text = Flow.St.GameFilter.Udp;
            for (int i = 0; i < 4 && i < Catalog.Data.Targets.Count; i++)
                _rows[i].Set(Catalog.Data.Targets[i].Title, 0, "не проверялось", "—");
            LoadListMeta();
            RefreshUi();
            _initialized = true;
            _timer.Start();
        }
        catch (Exception ex) { Log.Write("init error: " + ex.Message); }

        if (_args.Contains("--hidden")) BeginInvoke((Action)(() => HideToTray(false)));
        if (_args.Contains("--connect=1")) _ = Flow.ConnectAsync(null, false);
    }

    void OnFormClosingHandler(object s, FormClosingEventArgs e)
    {
        Log.Write($"закрытие окна: reason={e.CloseReason}, exiting={_exiting}");
        if (_exiting) return;
        // WinForms reports external WM_CLOSE / Task Manager "End task" as
        // TaskManagerClosing; both mean "close the window" -> keep running in tray.
        if (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.TaskManagerClosing)
        {
            e.Cancel = true;
            HideToTray(true);
        }
    }

    // ============================ tray ============================

    void InitTray()
    {
        _tray = new NotifyIcon { Text = "WinZapret 2", Visible = true };
        try { _tray.Icon = new Icon(AppPaths.IconFile); } catch { _tray.Icon = SystemIcons.Application; }
        var menu = new ContextMenuStrip { BackColor = Ui.Surface2, ForeColor = Ui.Text, ShowImageMargin = false, Font = Ui.Base };
        var renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()) { RoundedEdges = false };
        menu.Renderer = renderer;
        _trayStatus = new ToolStripMenuItem("—") { Enabled = false };
        _trayToggle = new ToolStripMenuItem("Подключить защиту", null, (s, e) => { _ = OnPowerClick(); });
        var mOpen = new ToolStripMenuItem("Открыть окно", null, (s, e) => ShowFromTray()) { Font = new Font(Ui.Base, FontStyle.Bold) };
        var mExit = new ToolStripMenuItem("Выход", null, (s, e) => ExitApp("меню трея"));
        // safe order: first item opens the window (a quick click on the tray menu is harmless),
        // the destructive "Выход" sits alone at the bottom behind a separator
        menu.Items.Add(mOpen);
        menu.Items.Add(_trayToggle);
        menu.Items.Add(_trayStatus);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(mExit);
        menu.Opening += (s, e) =>
        {
            bool on = Flow.Phase == "connected" && Engine.Running && !Flow.VpnPaused;
            bool busy = Flow.Busy || Flow.Phase == "connecting";
            if (Flow.VpnPaused) { _trayStatus.Text = "● VPN активен — пауза"; _trayStatus.ForeColor = Ui.Warn; }
            else if (on) { _trayStatus.Text = "● Защита активна"; _trayStatus.ForeColor = Ui.Good; }
            else if (busy) { _trayStatus.Text = "● Подключение…"; _trayStatus.ForeColor = Ui.Accent; }
            else { _trayStatus.Text = "● Защита выключена"; _trayStatus.ForeColor = Ui.Text3; }
            _trayToggle.Text = on ? "Отключить защиту" : "Подключить защиту";
            _trayToggle.Enabled = !busy;
        };
        _tray.ContextMenuStrip = menu;
        // single left-click on the tray icon shows the panel; right-click = menu
        _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        _tray.DoubleClick += (s, e) => ShowFromTray();
        _trayMenu = menu;
    }

    void HideToTray(bool balloon)
    {
        Hide();
        ShowInTaskbar = false;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        TrimMemory();
        Log.Write("окно свернуто в трей — защита продолжает работать", persist: false);
        if (balloon && !_balloonShown)
        {
            _balloonShown = true;
            try { _tray.ShowBalloonTip(2500, "WinZapret 2", "Панель свернута в трей — защита продолжает работать", ToolTipIcon.Info); } catch { }
        }
    }

    void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        Log.Write("окно показано из трея", persist: false);
    }

    void ExitApp(string reason = "")
    {
        if (_exiting) return;
        if (reason.Length > 0)
        {
            Log.Write($"выход запрошен: {reason}");
            var r = MessageBox.Show(
                "Остановить защиту и выйти из WinZapret 2?\r\n\r\nЧтобы просто скрыть окно — нажмите крестик: защита продолжит работать в трее.",
                "WinZapret 2", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) { Log.Write("выход отменён"); return; }
        }
        _exiting = true;
        Log.Write("выход: " + (reason.Length > 0 ? reason : "событие --exit"));
        try { _timer.Stop(); } catch { }
        try { Engine.Stop(Flow.St); } catch { }
        try { _tray.Visible = false; _tray.Dispose(); } catch { }
        Application.Exit();
    }

    // ============================ runtime loop ============================

    void OnTick(object s, EventArgs e)
    {
        if (!_initialized) return;
        try
        {
            var now = DateTime.Now;
            bool visible = Visible && WindowState != FormWindowState.Minimized;
            // hidden to tray: probe pings rarely and skip UI repaint work
            double pingEvery = visible ? ((Flow.Busy || Flow.Phase == "connecting") ? 1.0 : 2.0) : 20.0;
            double tickEvery = visible ? 3.0 : 6.0;

            if ((now - _lastPing).TotalSeconds >= pingEvery && !_pingBusy)
            {
                _lastPing = now;
                _pingBusy = true;
                _ = Task.Run(async () =>
                {
                    var d = await Net.HttpGetAsync("https://discord.com/api/v10/gateway", new[] { 200 });
                    var y = await Net.HttpGetAsync("https://www.youtube.com/generate_204", new[] { 200, 204 });
                    try { BeginInvoke((Action)(() => { _pD = d; _pY = y; _pingBusy = false; RefreshPings(); })); }
                    catch { _pingBusy = false; }
                });
            }
            if ((now - _lastTick).TotalSeconds >= tickEvery && !_tickBusy)
            {
                _lastTick = now;
                _tickBusy = true;
                _ = Flow.TickAsync().ContinueWith(t =>
                {
                    try { BeginInvoke((Action)(() => _tickBusy = false)); } catch { _tickBusy = false; }
                });
            }
            if (visible)
            {
                RefreshUi();
                if (_page == "logs") RefreshLogs(false);
            }
        }
        catch { }
    }

    static string Uptime(long sinceMs)
    {
        var s = (long)Math.Max(0, (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - sinceMs) / 1000);
        long h = s / 3600, m = (s % 3600) / 60, ss = s % 60;
        if (h > 0) return $"{h} ч {m} мин";
        if (m > 0) return $"{m} мин {ss} с";
        return $"{ss} с";
    }

    void RefreshUi()
    {
        if (Flow.St == null) return;
        bool wantD = Flow.St.Targets?.Discord ?? true;
        bool wantY = Flow.St.Targets?.YouTube ?? true;
        if (_pingD.Visible != wantD || _pingY.Visible != wantY)
        {
            _pingD.Visible = wantD;
            _pingY.Visible = wantY;
            LayoutHome();
        }
        bool vpnPaused = Flow.VpnPaused;
        bool on = Flow.Phase == "connected" && Engine.Running && !vpnPaused;
        bool busy = Flow.Busy || Flow.Phase == "connecting";
        bool fault = Flow.Phase == "failed" && !busy;

        _power.SetState(on, busy, fault);

        string title, sub;
        if (busy)
        {
            var log = Flow.LogSnapshot();
            title = "Подключение…";
            sub = log.Length > 0 ? log[^1] : "подбираю рабочую стратегию";
        }
        else if (vpnPaused) { title = "VPN активен"; sub = "обход на паузе — включится сам после отключения VPN"; }
        else if (fault) { title = "Не удалось подключиться"; sub = "ни одна стратегия не прошла проверку — нажмите кнопку ещё раз"; }
        else if (on)
        {
            title = "Защита активна";
            var dur = Flow.St.Engine.StartedAt != null ? Uptime(Flow.St.Engine.StartedAt.Value) : "";
            sub = dur.Length > 0 ? dur : "обход работает";
        }
        else { title = "Защита выключена"; sub = "нажмите на кнопку — панель сама подберёт рабочую стратегию"; }

        if (_hTitle.Text != title) _hTitle.Text = title;
        if (_hSub.Text != sub) _hSub.Text = sub;

        string logText = "";
        if (busy || fault)
        {
            var log = Flow.LogSnapshot();
            logText = string.Join("\n", log.Skip(Math.Max(0, log.Length - 5)));
        }
        if (_hLog.Text != logText) _hLog.Text = logText;

        _footColor = on ? Ui.Good : busy ? Ui.Accent : vpnPaused ? Ui.Warn : fault ? Ui.Bad : Ui.Text3;
        _footDot.Invalidate();
        var ft = on ? "Защита активна" : busy ? "Подключение…" : vpnPaused ? "VPN активен — пауза" : fault ? "Ошибка подключения" : "Защита выключена";
        if (_footState.Text != ft) _footState.Text = ft;

        string tip = on ? "WinZapret 2 — защита активна" : busy ? "WinZapret 2 — подключение…" : vpnPaused ? "WinZapret 2 — VPN активен, пауза" : fault ? "WinZapret 2 — ошибка подключения" : "WinZapret 2 — защита выключена";
        if (tip != _trayTipShown)
        {
            _trayTipShown = tip;
            try { _tray.Text = tip; } catch { }
        }

        RefreshPings();
    }

    void RefreshPings()
    {
        void Apply(PingChip chip, ProbeResult r)
        {
            if (r == null) { chip.Set(0, "—"); return; }
            if (r.Ok) chip.Set(r.Ms <= 300 ? 1 : 3, r.Ms + " мс");
            else chip.Set(2, r.Error == "timeout" ? "таймаут" : "—");
        }
        Apply(_pingD, _pD);
        Apply(_pingY, _pY);
    }

    async Task OnPowerClick()
    {
        if (Flow.St == null || Flow.Busy) return;
        if (Flow.Phase == "connected" && Engine.Running) await Flow.DisconnectAsync();
        else await Flow.ConnectAsync(null, false);
        RefreshUi();
    }

    // ============================ checks ============================

    async Task RunChecksAsync()
    {
        if (_checksBusy) return;
        _checksBusy = true;
        _btnCheck.Enabled = false;
        _checksHint.Text = "Проверяю…";
        try
        {
            var targets = Catalog.Data.Targets.Take(4).ToList();
            var tasks = targets.Select(t => Net.HttpGetAsync(t.Url, t.Expect)).ToList();
            await Task.WhenAll(tasks);
            _checksAt = DateTime.Now;
            for (int i = 0; i < 4 && i < targets.Count; i++)
            {
                var t = targets[i];
                var r = tasks[i].Result;
                string state = r.Ok ? "доступен" : (r.Error == "timeout" ? "таймаут" : "заблокирован");
                _rows[i].Set(t.Title, r.Ok ? 1 : 2, state, r.Ok ? r.Ms + " мс" : "—");
            }
            _checksHint.Text = "Проверено в " + _checksAt.ToString("HH:mm:ss") + (Engine.Running ? "" : " (защита выключена)");
        }
        finally
        {
            _checksBusy = false;
            _btnCheck.Enabled = true;
        }
    }

    // ============================ lists ============================

    void LoadListMeta()
    {
        _lbLists.Items.Clear();
        foreach (var l in Catalog.Data.EditableLists) _lbLists.Items.Add(l.Title);
        if (_lbLists.Items.Count > 0) _lbLists.SelectedIndex = 0;
    }

    void OpenList(int idx)
    {
        if (idx < 0 || idx >= Catalog.Data.EditableLists.Count) return;
        _listFile = Catalog.Data.EditableLists[idx].File;
        try { _tbList.Text = File.ReadAllText(Path.Combine(AppPaths.ListsDir, _listFile)); }
        catch { _tbList.Text = ""; }
        _lblListMsg.Text = "";
        UpdateListInfo();
    }

    void UpdateListInfo()
    {
        int n = 0;
        foreach (var raw in _tbList.Text.Split('\n'))
        {
            var s = raw.Trim();
            if (s.Length > 0 && !s.StartsWith("#")) n++;
        }
        _lblListInfo.Text = $"{n} записей · {_listFile}";
    }

    static readonly Regex IpRx = new(@"^(\d{1,3}\.){3}\d{1,3}(/\d{1,2})?$", RegexOptions.Compiled);
    static readonly Regex DomRx = new(@"^(\^)?(\*\.)?[a-z0-9]([a-z0-9\-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9\-]*[a-z0-9])?)+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    void SaveList()
    {
        if (string.IsNullOrEmpty(_listFile)) return;
        bool isIp = _listFile.StartsWith("ipset-");
        var lines = _tbList.Text.Replace("\r\n", "\n").Split('\n');
        var bad = new List<int>();
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            bool ok = isIp ? IpRx.IsMatch(line) : DomRx.IsMatch(line);
            if (!ok) bad.Add(i + 1);
        }
        if (bad.Count > 0)
        {
            _lblListMsg.ForeColor = Ui.Warn;
            _lblListMsg.Text = "Ошибки в строках: " + string.Join(", ", bad.Take(8)) + (bad.Count > 8 ? "…" : "");
            _lblListMsg.Visible = true;
            return;
        }
        try
        {
            var text = _tbList.Text.Replace("\r\n", "\n");
            if (!text.EndsWith("\n")) text += "\n";
            File.WriteAllText(Path.Combine(AppPaths.ListsDir, _listFile), text, new UTF8Encoding(false));
            _lblListMsg.ForeColor = Ui.Good;
            _lblListMsg.Text = "Сохранено. Применится при перезапуске движка.";
            UpdateListInfo();
        }
        catch (Exception ex)
        {
            _lblListMsg.ForeColor = Ui.Warn;
            _lblListMsg.Text = "Ошибка записи: " + ex.Message;
        }
    }

    // ============================ updates ============================

    static async Task<(string ver, string url, string err)> LatestRelease(string repo)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
            req.Headers.UserAgent.ParseAdd("WinZapret2");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Net.HttpGetRawAsync(req);
            if (resp == null) return ("", "", "сеть");
            var txt = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(txt);
            var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var url = doc.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
            return (tag, url, tag.Length == 0 ? "нет релиза" : "");
        }
        catch { return ("", "", "ошибка"); }
    }

    static string NormVer(string s) => (s ?? "").Trim().TrimStart('v', 'V');

    async Task CheckUpdatesAsync()
    {
        _btnUpdates.Enabled = false;
        _lblUpdates.Text = "Проверяю…";
        try
        {
            var f = LatestRelease("Flowseal/zapret-discord-youtube");
            var b = LatestRelease("bol-van/zapret");
            await Task.WhenAll(f, b);
            string fmt(string name, string local, (string ver, string url, string err) r)
            {
                if (r.err != "") return $"{name}: локально {local}, GitHub — {r.err}";
                bool same = NormVer(local) == NormVer(r.ver);
                return $"{name}: локально {local} → GitHub {r.ver} {(same ? "✓" : "• есть обновление")}";
            }
            _lblUpdates.Text = fmt("bol-van", Catalog.Data.VerBolvan, b.Result) + "\n" + fmt("Flowseal", Catalog.Data.VerFlowseal, f.Result);
        }
        finally { _btnUpdates.Enabled = true; }
    }

    // ============================ logs ============================

    void RefreshLogs(bool force)
    {
        if (_tbLog == null) return;
        var snap = Log.Snapshot();
        if (!force && snap.Length == _logCountShown) return;
        _logCountShown = snap.Length;
        _tbLog.Text = string.Join("\r\n", snap);
        try { _tbLog.SelectionStart = _tbLog.TextLength; _tbLog.ScrollToCaret(); } catch { }
    }
}

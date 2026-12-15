using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ZwSoft.ZwCAD.ApplicationServices;
using Application = ZwSoft.ZwCAD.ApplicationServices.Application;

namespace ASH.Plugin.Ui;

/// <summary>
/// "작업 중" window for every ASH command: the command's name, the step it is in (each PluginLog.Time label) and the seconds so far. It shows only while
/// ZWCAD's main thread is busy: a timer on that thread beats whenever it pumps messages, so a command waiting at a prompt or in a dialog shows nothing,
/// and a command that works for a moment (reading Excel, a big drawing) shows the window after 0.25 s, so every click answers within 0.3 s (user rule
/// 2026-12-16, on a 200 MB drawing). Main-thread work outside a command (the palette's list refresh) shows it too, through <see cref="Work"/>.
/// The window lives on its own thread, because the main thread cannot paint while it works. Each command's longest stall of the main thread goes to
/// plugin.log ("반응 멈춤") when it passed 0.3 s, so a slow spot on a real drawing can be found. Never throws.
/// </summary>
internal static class BusyPopup
{
    const int ShowAfterMs = 250, BeatMs = 50, CheckMs = 50, LogStallMs = 300;

    static volatile string _title = "", _step = "";
    static volatile bool _active;
    static long _beat = Environment.TickCount, _start;
    static Rectangle _host;
    static System.Windows.Forms.Timer? _heart;
    static Thread? _thread;
    static int _depth;
    // longest gap of the heartbeat while the current command (or Work) ran, and the step it was in; written by the popup thread
    static long _maxGap;
    static volatile string _maxStep = "";

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>Plugin start (main thread): watches every drawing's commands.</summary>
    public static void Hook()
    {
        try
        {
            var dm = Application.DocumentManager;
            foreach (Document d in dm) Watch(d);
            dm.DocumentCreated += (s, e) => { try { Watch(e.Document); } catch (Exception ex) { PluginLog.Write("busy popup watch", ex); } };
            _heart = new System.Windows.Forms.Timer { Interval = BeatMs };
            _heart.Tick += (s, e) => Interlocked.Exchange(ref _beat, Environment.TickCount);
            _heart.Start();
        }
        catch (Exception ex) { PluginLog.Write("busy popup hook", ex); }
    }

    static void Watch(Document d)
    {
        d.CommandWillStart += (s, e) =>
        {
            Cad.DrawingReader.ForgetLast(); // every command: what it changes needs a fresh selection
            if (!Ours(e.GlobalCommandName)) return;
            var cmd = e.GlobalCommandName.ToUpperInvariant();
            if (_depth == 0) Diagnostics.SessionWatch.CommandStarted(cmd, DrawingName(d)); // what was running if ZWCAD has to be killed
            PluginLog.Write("명령 시작 " + cmd);
            if (_depth == 0) PaletteStatus.Started(cmd); // typed commands too
            Begin(PaletteStatus.NameOf(cmd));
        };
        CommandEventHandler Ended(string how, string status) => (s, e) =>
        {
            if (!Ours(e.GlobalCommandName)) return;
            PluginLog.Write("명령 " + how + " " + e.GlobalCommandName.ToUpperInvariant());
            End();
            if (_depth == 0) PaletteStatus.Ended(e.GlobalCommandName, status);
            if (_depth == 0) Diagnostics.SessionWatch.CommandEnded();
        };
        d.CommandEnded += Ended("끝", "완료");
        d.CommandCancelled += Ended("취소", "취소");
        d.CommandFailed += Ended("실패", "실패");
    }

    static string DrawingName(Document d)
    {
        try { return System.IO.Path.GetFileName(d.Name); } catch (Exception) { return ""; }
    }

    static bool Ours(string? cmd) => cmd != null && (cmd.StartsWith("AGV", StringComparison.OrdinalIgnoreCase) || cmd.StartsWith("LSH", StringComparison.OrdinalIgnoreCase));

    /// <summary>A command starts (main thread). Nested ones (a command run inside another) keep the outer title.</summary>
    public static void Begin(string title)
    {
        try
        {
            if (_depth++ > 0) return;
            _title = title;
            _step = "";
            _maxStep = "";
            Interlocked.Exchange(ref _maxGap, 0);
            Interlocked.Exchange(ref _start, Environment.TickCount);
            Interlocked.Exchange(ref _beat, Environment.TickCount);
            try { if (GetWindowRect(Application.MainWindow.Handle, out var r)) _host = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); } catch (Exception) { }
            _active = true;
            EnsureThread();
        }
        catch (Exception ex) { PluginLog.Write("busy popup begin", ex); }
    }

    public static void End()
    {
        if (_depth == 0) return;
        if (--_depth > 0) return;
        _active = false;
        // the popup thread measures in 50 ms ticks: the last stall (this one, if the work ended with it) is the time since the last beat
        long gap = Math.Max(Interlocked.Read(ref _maxGap), unchecked(Environment.TickCount - (int)Interlocked.Read(ref _beat)));
        if (gap > LogStallMs) PluginLog.Write($"반응 멈춤 {_title}: 최대 {gap} ms" + (_maxStep.Length > 0 ? " (" + _maxStep + ")" : "") + $", 전체 {unchecked(Environment.TickCount - (int)Interlocked.Read(ref _start))} ms");
    }

    /// <summary>`using (BusyPopup.Work("목록 갱신"))` around main-thread work that is not a command (the palette's refresh on idle): the same window after 0.25 s.</summary>
    public static IDisposable Work(string title)
    {
        Begin(title);
        return new Ender();
    }

    sealed class Ender : IDisposable
    {
        bool _done;
        public void Dispose() { if (!_done) { _done = true; End(); } }
    }

    /// <summary>What the command is doing now, e.g. "엑셀로 읽기" (every PluginLog.Time label passes through here).</summary>
    public static void Step(string text)
    {
        if (_active) _step = text;
        Diagnostics.SessionWatch.Step(text);
    }

    static void EnsureThread()
    {
        if (_thread != null) return;
        _thread = new Thread(() =>
        {
            try { System.Windows.Forms.Application.Run(new Popup()); }
            catch (Exception ex) { PluginLog.Write("busy popup thread", ex); }
        }) { IsBackground = true, Name = "ASH busy popup" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    sealed class Popup : Form
    {
        readonly Label _what = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI", 10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        readonly Label _detail = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 20, Font = new Font("Segoe UI", 9f), ForeColor = Color.FromArgb(0x5B, 0x63, 0x70), TextAlign = ContentAlignment.MiddleLeft };
        readonly ProgressBar _bar = new ProgressBar { Dock = DockStyle.Top, Height = 6, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30 };
        readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer { Interval = CheckMs };
        bool _shown;

        public Popup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;
            Size = new Size(340, 78);
            Padding = new Padding(14, 10, 14, 10);
            Controls.Add(_bar);
            Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
            Controls.Add(_detail);
            Controls.Add(_what);
            _tick.Tick += (s, e) => Update();
            _tick.Start();
        }

        // created hidden: Application.Run would show it otherwise
        protected override void SetVisibleCore(bool value) => base.SetVisibleCore(_shown && value);
        protected override bool ShowWithoutActivation => true; // the drawing keeps the keyboard

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(Color.FromArgb(0xD9, 0xDD, 0xE3));
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        new void Update()
        {
            try
            {
                int now = Environment.TickCount;
                int gap = unchecked(now - (int)Interlocked.Read(ref _beat));
                if (_active && gap > Interlocked.Read(ref _maxGap)) { Interlocked.Exchange(ref _maxGap, gap); _maxStep = _step; }
                bool want = _active && gap > ShowAfterMs;
                if (want)
                {
                    _what.Text = "작업 중: " + _title;
                    var secs = unchecked(now - (int)Interlocked.Read(ref _start)) / 1000;
                    var step = _step;
                    _detail.Text = (step.Length > 0 ? step + " · " : "") + secs + "초";
                    if (!_shown)
                    {
                        var h = _host.Width > 0 ? _host : Screen.PrimaryScreen.WorkingArea;
                        Location = new Point(h.Left + (h.Width - Width) / 2, h.Top + (h.Height - Height) / 2);
                        _shown = true;
                        Visible = true;
                    }
                }
                else if (_shown)
                {
                    _shown = false;
                    Visible = false;
                }
            }
            catch (Exception ex) { PluginLog.Write("busy popup", ex); }
        }
    }
}

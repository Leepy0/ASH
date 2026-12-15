using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ASH.Core.Diagnostics;

namespace ASH.Plugin.Diagnostics;

/// <summary>
/// This ZWCAD's <see cref="SessionMarker"/>: written at plugin start, on every ASH command start/end and step, on every logged exception and every 30 s
/// from a thread-pool timer (it keeps beating while ZWCAD's main thread hangs); deleted when ZWCAD closes normally. At the next start a marker whose
/// ZWCAD is gone means that run was killed or crashed (<see cref="Leftover"/>). Never throws.
/// </summary>
internal static class SessionWatch
{
    static readonly object Gate = new object();
    static SessionMarker? _m;
    static string _path = "";
    static Timer? _beat;
    static bool _stopped;

    /// <summary>The marker of a recent run that did not close normally, found at <see cref="Start"/>; null when there is none. <see cref="TakeLeftover"/> clears it.</summary>
    public static SessionMarker? Leftover { get; private set; }

    static string Dir => SessionMarker.DirIn(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>Plugin start: looks at markers other runs left (an older run's is remembered in <see cref="Leftover"/> and deleted), then writes this run's.</summary>
    public static void Start(string version)
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            var now = DateTime.UtcNow;
            foreach (var (file, m) in SessionMarker.ReadOthers(Dir, self.Id))
            {
                if (IsRunning(m)) continue; // another ZWCAD that is still open
                if (Leftover == null && m.ShouldOffer(now, false)) Leftover = m; // newest first
                try { File.Delete(file); } catch (Exception) { }
                PluginLog.Write("지난 실행 비정상 종료 감지: pid " + m.Pid + ", 마지막 신호 " + ASH.Core.SeoulTime.Text(m.Alive) + (m.Command.Length > 0 ? ", 실행 중이던 명령 " + m.Command + " " + m.Step : ""));
            }
            DateTime ps;
            try { ps = self.StartTime.ToUniversalTime(); } catch (Exception) { ps = now; }
            lock (Gate)
            {
                _m = new SessionMarker(self.Id, ps, now, now, version);
                _path = SessionMarker.PathFor(Dir, self.Id);
                Save();
            }
            _beat = new Timer(_ => Change(m => m), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Stop();
        }
        catch (Exception ex) { PluginLog.Write("session marker start: " + ex.Message); }
    }

    /// <summary>ZWCAD closes normally: the marker goes, so the next start asks nothing.</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            if (_stopped) return;
            _stopped = true;
            try { _beat?.Dispose(); } catch (Exception) { }
            try { if (_path.Length > 0) File.Delete(_path); } catch (Exception) { }
        }
    }

    public static SessionMarker? TakeLeftover()
    {
        var m = Leftover;
        Leftover = null;
        return m;
    }

    public static void CommandStarted(string cmd, string drawing) => Change(m => m.Command.Length > 0 ? m : m with { Command = cmd, Drawing = drawing, Step = "", StepSince = DateTime.UtcNow });

    public static void CommandEnded() => Change(m => m with { Command = "", Step = "", StepSince = null });

    public static void Step(string step) => Change(m => m.Command.Length == 0 ? m : m with { Step = step, StepSince = DateTime.UtcNow });

    public static void Error() => Change(m => m with { Errors = m.Errors + 1 });

    static void Change(Func<SessionMarker, SessionMarker> f)
    {
        try
        {
            lock (Gate)
            {
                if (_m == null || _stopped) return;
                _m = f(_m) with { Alive = DateTime.UtcNow };
                Save();
            }
        }
        catch (Exception) { /* diagnostics must never break a command */ }
    }

    static void Save()
    {
        if (_m == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, _m.ToText());
        if (File.Exists(_path)) File.Delete(_path);
        File.Move(tmp, _path);
    }

    /// <summary>A process with the marker's pid that started when the marker says (a reused pid is another program).</summary>
    static bool IsRunning(SessionMarker m)
    {
        try
        {
            using var p = Process.GetProcessById(m.Pid);
            if (p.HasExited) return false;
            return m.ProcessStart == DateTime.MinValue || Math.Abs((p.StartTime.ToUniversalTime() - m.ProcessStart).TotalSeconds) < 3;
        }
        catch (ArgumentException) { return false; } // no such process
        catch (Exception) { return true; } // cannot tell (access denied): leave it alone
    }
}

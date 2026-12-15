using System;
using System.IO;

namespace ASH.Plugin;

/// <summary>Field diagnostics: %APPDATA%\ASH\plugin.log (kept under 256 KB; the full file moves to plugin.log.1, so the lines before a problem survive).
/// Never throws, so it is safe in every UI handler. "이슈 보내기" (AGVISSUE) reads it back.</summary>
internal static class PluginLog
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new object();

    public static string Path { get; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ASH", "plugin.log");

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var fi = new FileInfo(Path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    var old = Path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(Path, old);
                }
                File.AppendAllText(Path, ASH.Core.SeoulTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + text + Environment.NewLine);
            }
        }
        catch (Exception) { /* logging must never break the plugin */ }
    }

    public static void Write(string what, Exception ex)
    {
        Write(what + ": " + ex);
        Diagnostics.SessionWatch.Error();
    }

    /// <summary>plugin.log.1 then plugin.log, as one text; "" when neither can be read.</summary>
    public static string ReadAll()
    {
        var sb = new System.Text.StringBuilder();
        lock (Gate)
        {
            foreach (var f in new[] { Path + ".1", Path })
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); // another ZWCAD may be writing
                    using var r = new StreamReader(s, System.Text.Encoding.UTF8);
                    sb.Append(r.ReadToEnd());
                    if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                }
                catch (Exception) { /* a locked or vanished file: the other half still helps */ }
            }
        }
        return sb.ToString();
    }

    /// <summary>`using (PluginLog.Time("…"))`: "시간 … 123 ms" when disposed, to find where a slow command spends its time.</summary>
    public static IDisposable Time(string label) => new Timing(label);

    private sealed class Timing : IDisposable
    {
        private readonly string _label;
        private readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();
        private bool _done;
        public Timing(string label) { _label = label; Ui.BusyPopup.Step(System.Text.RegularExpressions.Regex.Replace(label, @"^(AGV|LSH)[A-Z0-9]*\s+", "")); } // the "작업 중" window shows the step
        public void Dispose() { if (_done) return; _done = true; Write($"시간 {_label}: {_sw.ElapsedMilliseconds} ms"); }
    }
}

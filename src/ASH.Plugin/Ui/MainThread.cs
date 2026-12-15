using System;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ASH.Plugin.Ui;

/// <summary>Work that needs no drawing (the layout check, the finder's index, files beside the drawing) runs off ZWCAD's main thread, so a click
/// after a command is not kept waiting (0.3 s rule); its result comes back to the main thread here. Never throws.</summary>
internal static class MainThread
{
    static Control? _post;

    /// <summary>Plugin start, on the main thread.</summary>
    public static void Hook()
    {
        try
        {
            var c = new Control();
            _ = c.Handle; // the window that receives the posts: created now, on this thread
            _post = c;
        }
        catch (Exception ex) { PluginLog.Write("main thread post hook", ex); }
    }

    /// <summary>Runs <paramref name="work"/> on the main thread when it next pumps messages (at once when there is no posting window).</summary>
    public static void Post(Action work)
    {
        void Safe()
        {
            try { work(); }
            catch (Exception ex) { PluginLog.Write("main thread post", ex); }
        }
        var c = _post;
        try
        {
            if (c != null && c.IsHandleCreated) { c.BeginInvoke((Action)Safe); return; }
        }
        catch (Exception ex) { PluginLog.Write("main thread post", ex); }
        Safe();
    }

    /// <summary>Runs <paramref name="compute"/> on a worker thread, then <paramref name="done"/> with its result on the main thread. Without a posting
    /// window (the plugin's start failed to make one) both run here, as before.</summary>
    public static void Background<T>(Func<T> compute, Action<T> done, string what)
    {
        if (_post == null)
        {
            try { done(compute()); }
            catch (Exception ex) { PluginLog.Write(what, ex); }
            return;
        }
        Task.Run(() =>
        {
            try
            {
                var r = compute();
                Post(() => done(r));
            }
            catch (Exception ex) { PluginLog.Write(what, ex); }
        });
    }
}

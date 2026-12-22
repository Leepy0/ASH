using System.Diagnostics;
using System.Runtime.CompilerServices;
using ASH.Plugin.Ui;
using ZwSoft.Windows;
using ZwSoft.ZwCAD.Runtime;
using ZwApp = ZwSoft.ZwCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(ASH.Plugin.PluginEntry))]

namespace ASH.Plugin;

public sealed class PluginEntry : IExtensionApplication
{
    // Initialize only hooks events: on demand-load the ribbon may not exist yet, ItemInitialized retries later.
    public void Initialize()
    {
        BundledAssemblies.Hook(); // first: nothing else may load a dependency before this
        LegacyCleanup.Run(); // before the first log line: plugin.log lives in the folder it may copy
        PluginLog.Write("Initialize " + typeof(PluginEntry).Assembly.Location + " (LSH " + Commands.IssueCommands.Version() + ")");
        try { Diagnostics.SessionWatch.Start(Commands.IssueCommands.Version()); HookQuit(); }
        catch (System.Exception ex) { PluginLog.Write("session watch failed", ex); }
        try { HookRibbon(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH ribbon: " + ex); PluginLog.Write("ribbon hook failed", ex); } // never throw from Initialize
        try { Ui.MainThread.Hook(); }
        catch (System.Exception ex) { PluginLog.Write("main thread hook failed", ex); }
        try { Ui.BusyPopup.Hook(); }
        catch (System.Exception ex) { PluginLog.Write("busy popup hook failed", ex); }
        try { SaveCheck.Hook(); }
        catch (System.Exception ex) { PluginLog.Write("save check hook failed", ex); }
        try { Commands.PathCommands.HookDocuments(); }
        catch (System.Exception ex) { PluginLog.Write("document hook failed", ex); }
        try { StartUpdateCheck(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH update: " + ex); }
        try { StartWarmup(); }
        catch (System.Exception ex) { PluginLog.Write("warmup start failed", ex); }
    }

    // a few seconds after start, on a low-priority worker: the check, generators and Excel code compiled and loaded before the first command needs them
    // (0.3 s rule: the first AGVCHECK or AGVEXCEL of a session took 0.3 to 0.9 s longer), then the server's lists AGVEXCEL asks for
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StartWarmup()
    {
        var url = ASH.Core.Settings.UserSettings.Load().ServerUrl;
        var t = new System.Threading.Thread(() =>
        {
            try
            {
                System.Threading.Thread.Sleep(3000);
                ASH.Core.Warmup.Run(System.IO.Path.GetTempPath(), m => PluginLog.Write(m));
                Commands.ServerLists.Prefetch(url);
            }
            catch (System.Exception ex) { PluginLog.Write("warmup", ex); }
        }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "LSH warmup" };
        t.Start();
    }

    public void Terminate()
    {
        try { Diagnostics.SessionWatch.Stop(); } // a normal close: the next start asks nothing
        catch (System.Exception ex) { Debug.WriteLine("ASH session: " + ex); }
        try { SaveCheck.Unhook(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH save check: " + ex); }
        try { Commands.PathCommands.UnhookDocuments(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH documents: " + ex); }
        try { UnhookRibbon(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH ribbon: " + ex); }
        try { StopUpdateCheck(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH update: " + ex); }
    }

    // the first idle after start asks about a killed last run (a normal close removes the marker in Terminate or at process exit)
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void HookQuit()
    {
        if (Diagnostics.SessionWatch.Leftover != null) ZwApp.Idle += OnFirstIdle;
    }

    private static void OnFirstIdle(object sender, System.EventArgs e)
    {
        ZwApp.Idle -= OnFirstIdle;
        Commands.IssueCommands.OfferLeftover();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StartUpdateCheck() => Update.UpdateNotifier.Start();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StopUpdateCheck() => Update.UpdateNotifier.Stop();

    // NoInlining: a missing ZdWindows.dll then fails inside the try above instead of when Initialize is JIT-compiled
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void HookRibbon()
    {
        ComponentManager.ItemInitialized += OnItemInitialized;
        ZwApp.SystemVariableChanged += OnSysVarChanged;
        if (ComponentManager.Ribbon != null) AgvRibbon.EnsureBuilt();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnhookRibbon()
    {
        ComponentManager.ItemInitialized -= OnItemInitialized;
        ZwApp.SystemVariableChanged -= OnSysVarChanged;
        AgvRibbon.Remove();
    }

    // fires as ribbon items are created (incl. a recreated ribbon); EnsureBuilt is idempotent
    private static void OnItemInitialized(object sender, RibbonItemEventArgs e)
    {
        try { AgvRibbon.EnsureBuilt(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH ribbon: " + ex); }
    }

    // workspace switch may rebuild the ribbon without an ItemInitialized we can rely on
    private static void OnSysVarChanged(object sender, ZwSoft.ZwCAD.ApplicationServices.SystemVariableChangedEventArgs e)
    {
        if (string.Equals(e.Name, "COLORTHEME", System.StringComparison.OrdinalIgnoreCase)) { AgvRibbon.OnThemeChanged(); return; }
        if (!string.Equals(e.Name, "WSCURRENT", System.StringComparison.OrdinalIgnoreCase)) return;
        try { AgvRibbon.EnsureBuilt(); }
        catch (System.Exception ex) { Debug.WriteLine("ASH ribbon: " + ex); }
    }
}

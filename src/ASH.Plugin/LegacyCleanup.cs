using System;
using Microsoft.Win32;

namespace ASH.Plugin;

/// <summary>
/// v0.40 moved the plugin from "ASH" to "LSH" names (install folder, ZWCAD Applications key, %APPDATA% folder). The Setup removes the old
/// key, but a key it could not reach (another profile language, a failed delete) would make ZWCAD load the old ASH.Plugin.dll next to this one.
/// At start: copy %APPDATA%\ASH to %APPDATA%\LSH once, and remove this user's ZWCAD Applications\ASH keys that load an ASH.Plugin.dll. Best effort.
/// </summary>
internal static class LegacyCleanup
{
    public static void Run()
    {
        try
        {
            if (ASH.Core.Settings.AppFolders.Migrate(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)))
                PluginLog.Write("설정 폴더 이전: %APPDATA%\\ASH -> %APPDATA%\\LSH");
        }
        catch (Exception ex) { PluginLog.Write("settings folder move failed", ex); }
        try { RemoveOldKeys(); }
        catch (Exception ex) { PluginLog.Write("old ZWCAD registration cleanup failed", ex); }
    }

    // HKCU\Software\ZWSoft\<ZWCAD|ZWCADM>\<version>\<language>\Applications\ASH
    static void RemoveOldKeys()
    {
        using var zw = Registry.CurrentUser.OpenSubKey(@"Software\ZWSoft");
        if (zw == null) return;
        foreach (var product in zw.GetSubKeyNames())
            using (var p = zw.OpenSubKey(product))
                foreach (var ver in p?.GetSubKeyNames() ?? new string[0])
                    using (var v = p!.OpenSubKey(ver))
                        foreach (var lang in v?.GetSubKeyNames() ?? new string[0])
                        {
                            var apps = $@"Software\ZWSoft\{product}\{ver}\{lang}\Applications";
                            using var old = Registry.CurrentUser.OpenSubKey(apps + @"\ASH");
                            var loader = old?.GetValue("LOADER") as string;
                            if (loader == null || !loader.EndsWith("ASH.Plugin.dll", StringComparison.OrdinalIgnoreCase)) continue;
                            old!.Dispose();
                            Registry.CurrentUser.DeleteSubKeyTree(apps + @"\ASH", false);
                            PluginLog.Write("예전 ZWCAD 등록 삭제: HKCU\\" + apps + "\\ASH (" + loader + ")");
                        }
    }
}

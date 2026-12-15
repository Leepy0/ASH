using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace ASH.Plugin;

/// <summary>
/// ZWCAD loads the plugin into its own process, which has no binding redirects for the plugin's private dependencies. ClosedXML, SixLabors.Fonts and the System.*
/// packages ask for exact versions (System.Buffers 4.0.2.0, System.Numerics.Vectors 4.1.3.0 ...) while the folder holds the newer ones that NuGet picked, so the
/// first use threw FileNotFoundException, e.g. as a TypeInitializationException in SixLabors.Fonts.Tables.TableLoader when AGVEXCEL made a workbook.
/// Test hosts add the redirects themselves, which is why this never showed in tests. Here every dll that sits next to ASH.Plugin.dll is answered with that file,
/// whatever version was asked for.
/// </summary>
internal static class BundledAssemblies
{
    private static bool _hooked;
    private static readonly object _lock = new object();
    private static readonly Dictionary<string, Assembly> _loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The low-level packages ClosedXML, OpenXml and SixLabors.Fonts share. Loaded once at start on ZWCAD's main thread: the first AGVEXCEL after a
    /// start failed with "System.Memory, Version=4.0.1.1 … 또는 여기에 종속되어 있는 파일" and the second worked, i.e. the first load of this chain (two threads
    /// at once: the server list read runs beside the workbook) did not go through.</summary>
    private static readonly string[] Preload = { "System.Runtime.CompilerServices.Unsafe", "System.Buffers", "System.Numerics.Vectors", "System.Memory" };

    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        var dir = Path.GetDirectoryName(typeof(BundledAssemblies).Assembly.Location);
        if (string.IsNullOrEmpty(dir)) return;
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) => Resolve(dir!, args.Name);
        foreach (var name in Preload)
            for (int attempt = 1; attempt <= 2; attempt++)
                try { Resolve(dir!, name, throwOnError: true); break; }
                catch (Exception ex) { PluginLog.Write($"preload {name} (attempt {attempt}) failed" + Fusion(ex), ex); }
    }

    // one at a time, and the same Assembly for the same simple name whoever asks: a second LoadFrom of a file that is being loaded, or a second copy, is
    // what can fail a first use when two threads need the chain together
    static Assembly? Resolve(string dir, string requested, bool throwOnError = false)
    {
        lock (_lock)
        {
            try
            {
                var name = new AssemblyName(requested).Name;
                if (string.IsNullOrEmpty(name)) return null;
                if (_loaded.TryGetValue(name, out var have)) return have;
                var path = Path.Combine(dir, name + ".dll");
                if (!File.Exists(path)) return null;
                var a = Assembly.LoadFrom(path);
                _loaded[name] = a;
                PluginLog.Write("assembly " + requested + " -> " + path + " (" + a.GetName().Version + ")");
                return a;
            }
            catch (Exception ex) when (!throwOnError)
            {
                PluginLog.Write("assembly resolve failed for " + requested + Fusion(ex), ex);
                return null;
            }
        }
    }

    static string Fusion(Exception ex) => ex is FileNotFoundException f && !string.IsNullOrEmpty(f.FusionLog) ? "\n" + f.FusionLog : ex is FileLoadException l && !string.IsNullOrEmpty(l.FusionLog) ? "\n" + l.FusionLog : "";
}

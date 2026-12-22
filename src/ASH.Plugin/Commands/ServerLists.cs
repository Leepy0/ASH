using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ASH.Core.Catalog;

namespace ASH.Plugin.Commands;

/// <summary>The server's AGV catalog and 3D asset names for AGVEXCEL, fetched ahead (at plugin start and after each use) so the command does not wait for the
/// network: a server that is down cost every AGVEXCEL up to 3 s (0.3 s rule, 2026-12-22). A fetched answer is used for 2 minutes, "server down" for 1 minute;
/// older, or for another server address, the command fetches as before. Every use starts a fresh fetch in the background for the next one. Thread-safe.</summary>
internal static class ServerLists
{
    static readonly TimeSpan KeepFound = TimeSpan.FromMinutes(2), KeepDown = TimeSpan.FromMinutes(1);
    static readonly object Gate = new object();
    static (string Url, DateTime At, IReadOnlyList<CatalogType>? Catalog, IReadOnlyList<string>? Assets)? _last;
    static Task? _fetching;

    /// <summary>Tests: every user starts without an earlier answer.</summary>
    internal static void Forget() { lock (Gate) _last = null; }

    /// <summary>Fetch now on a worker thread (no-op without an address or while one runs).</summary>
    public static void Prefetch(string url)
    {
        if (url.Length == 0) return;
        lock (Gate)
        {
            if (_fetching != null && !_fetching.IsCompleted) return;
            _fetching = Task.Run(() =>
            {
                try { Fetch(url); }
                catch (Exception ex) { PluginLog.Write("server lists prefetch", ex); }
            });
        }
    }

    /// <summary>What AGVEXCEL needs: a recent answer at once, else fetched here (both reads at once, 3 s cap each, null = unset or down).</summary>
    public static (IReadOnlyList<CatalogType>? Catalog, IReadOnlyList<string>? Assets, bool Kept) Get(string url)
    {
        if (url.Length == 0) return (null, null, false);
        (string Url, DateTime At, IReadOnlyList<CatalogType>? Catalog, IReadOnlyList<string>? Assets)? last;
        lock (Gate) last = _last;
        if (last is { } l && l.Url == url && DateTime.UtcNow - l.At < (l.Catalog != null || l.Assets != null ? KeepFound : KeepDown))
        {
            Prefetch(url); // fresh for the next time
            return (l.Catalog, l.Assets, true);
        }
        var r = Fetch(url);
        return (r.Catalog, r.Assets, false);
    }

    static (IReadOnlyList<CatalogType>? Catalog, IReadOnlyList<string>? Assets) Fetch(string url)
    {
        // both reads run at once, so a server that is down stalls once (≈3 s), not once per read
        var names = Task.Run(() => AssetClient.AssetNames(url));
        var catalog = CatalogFetch.TryGet(url);
        var assets = names.GetAwaiter().GetResult();
        lock (Gate) _last = (url, DateTime.UtcNow, catalog, assets);
        return (catalog, assets);
    }
}

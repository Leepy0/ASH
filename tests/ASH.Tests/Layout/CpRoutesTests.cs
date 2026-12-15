using System.Linq;
using ASH.Core.Layout;

namespace ASH.Tests.Layout;

/// <summary>AGVCPROUTE sequences read back in placement (handle) order, whatever order the drawing reader lists the CPs in.</summary>
public class CpRoutesTests
{
    [Fact]
    public void Steps_follow_handle_order_not_list_order()
    {
        var l = new ASH.Core.Layout.Layout();
        // ZWCAD's selection lists the newest first: L4 (handle 2F) .. L1 (handle 2A), and the unloads likewise
        string[] loads = { "L4", "L3", "L2", "L1" }, unloads = { "U4", "U3", "U2", "U1" };
        string[] lh = { "2F", "2D", "2B", "29" }, uh = { "30", "2E", "2C", "2A" };
        for (int i = 0; i < 4; i++)
        {
            l.Cps.Add(new LayoutCp { Name = loads[i], Type = "load", Group = "G1", Id = lh[i], RouteId = "R1" });
            l.Cps.Add(new LayoutCp { Name = unloads[i], Type = "unload", Group = "G1", Id = uh[i], RouteId = "R1" });
        }
        var r = CpRoutes.From(l).Single();
        Assert.Equal(new[] { "L1", "L2", "L3", "L4" }, r.Load);
        Assert.Equal(new[] { "U1", "U2", "U3", "U4" }, r.Unload);
    }
}

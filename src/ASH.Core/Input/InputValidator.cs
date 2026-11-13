using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ASH.Core.Catalog;
using ASH.Core.Geometry;
using ASH.Core.Layout;

namespace ASH.Core.Input;

public static class InputValidator
{
    /// <summary>Type and Group must be AM identifiers (the group is the AGVS vehicle type: agv.&lt;Group&gt; procedures, nl_&lt;Group&gt; lists): ASCII letter or _, then letters, digits, _.</summary>
    public static bool IsAmIdentifier(string s) =>
        s.Length > 0 && (IsAsciiLetter(s[0]) || s[0] == '_') && s.All(c => IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '_');

    /// <summary>Material names go into AM string literals and comments: printable ASCII, no whitespace, quote or backslash.</summary>
    public static bool IsAmText(string s) => LayoutChecker.IsValidName(s) && s.All(c => c > ' ' && c < 127 && c != '"' && c != '\\');

    static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    /// <summary>Two kinds of warning on the shortest loaded supply cycle (SupplyFrom -> [Buffer] -> SupplyTo route length / SpeedLoaded + LoadTime +
    /// UnloadTime + ExtraTime) against the time one container lasts (TaktTime × UnitsPerContainer / UnitsPerCycle). Per material, "호출 임계 부족":
    /// the cycle uses more containers than CallThreshold, whatever the vehicle count. Per group, "대수 부족": the sum over its materials of
    /// cycle / (lasts × Capacity) vehicles, rounded up, is above MaxCount (loaded leg only). A Cycle group is skipped. supplyLength = route length per
    /// material in meters, like SpeedLoaded (see GroupClusters.SupplyLength); materials without a length are skipped.</summary>
    public static List<Finding> SupplyCapacity(ProjectInput input, IReadOnlyDictionary<string, double> supplyLength)
    {
        var f = new List<Finding>();
        string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        var need = new Dictionary<string, double>();
        for (int i = 0; i < input.Materials.Count; i++)
        {
            var m = input.Materials[i];
            var g = input.Groups.FirstOrDefault(x => x.Group == m.Group);
            if (g == null || g.IsCycle) continue;
            var t = input.AgvTypes.FirstOrDefault(x => x.Type == g.Type);
            var r = input.Routes.FirstOrDefault(x => x.Material == m.Material);
            if (t == null || r == null || !(t.SpeedLoaded > 0) || !(m.UnitsPerCycle > 0) || !(m.TaktTime * m.UnitsPerContainer > 0) || !supplyLength.TryGetValue(m.Material, out var len)) continue;
            double cycle = len / t.SpeedLoaded + t.LoadTime + t.UnloadTime + r.ExtraTime, lasts = m.TaktTime * m.UnitsPerContainer / m.UnitsPerCycle;
            need[g.Group] = (need.TryGetValue(g.Group, out var acc) ? acc : 0) + cycle / (lasts * Math.Max(1, t.Capacity));
            if (cycle / lasts > m.CallThreshold)
                f.Add(new Finding(FindingCode.InputWarning, $"자재 {m.Material}: 호출 임계 부족 — 대수와 무관 (공급 사이클 {N(cycle)}초 동안 {N(cycle / lasts)}용기 소비 > 호출 임계 {N(m.CallThreshold)}용기)",
                    default(Point2), $"Materials!{(m.Row > 0 ? m.Row : i + 3)}"));
        }
        for (int i = 0; i < input.Groups.Count; i++)
        {
            var g = input.Groups[i];
            if (!need.TryGetValue(g.Group, out var v)) continue;
            int min = (int)Math.Ceiling(v - 1e-9);
            if (min > g.MaxCount)
                f.Add(new Finding(FindingCode.InputWarning, $"그룹 {g.Group}: 대수 부족 — 최소 {min}대 필요 > 최대 {g.MaxCount}대 (적재 구간만 계산)",
                    default(Point2), $"AGV_Groups!{(g.Row > 0 ? g.Row : i + 3)}"));
        }
        return f;
    }

    /// <summary>One warning per AGV_Types row whose numeric columns differ from the catalog type of the same name (unknown names are skipped).</summary>
    public static List<Finding> CatalogDiff(ProjectInput input, IReadOnlyList<CatalogType> catalog, IReadOnlyCollection<string>? assetNames = null)
    {
        var f = new List<Finding>();
        for (int i = 0; i < input.AgvTypes.Count; i++)
        {
            var t = input.AgvTypes[i];
            if (assetNames != null && t.Asset.Length > 0 && !assetNames.Contains(t.Asset, StringComparer.OrdinalIgnoreCase))
                f.Add(new Finding(FindingCode.InputWarning, $"에셋 '{t.Asset}'은(는) 카탈로그에 없습니다(직접 만든 에셋이면 무시)", default(Point2), $"AGV_Types!{(t.Row > 0 ? t.Row : i + 3)}"));
            var c = catalog.FirstOrDefault(x => x.Name == t.Type);
            if (c == null) continue;
            var d = c.Defaults;
            // blank/0 curve = straight speed, 0 empty speed = loaded speed: compare what the simulation would use
            double Eff(double? v, double straight) => v is > 0 ? v.Value : straight;
            double eL = t.SpeedLoaded, eE = t.SpeedEmpty > 0 ? t.SpeedEmpty : t.SpeedLoaded;
            double cE = d.SpeedEmptyStraight > 0 ? d.SpeedEmptyStraight : d.SpeedLoadedStraight;
            var diffs = new List<string>();
            void Cmp(string col, double mine, double cat) { if (Math.Abs(mine - cat) > 1e-9) diffs.Add($"{col} {CatalogType.N(mine)} ≠ 카탈로그 {CatalogType.N(cat)}"); }
            Cmp("SpeedLoaded", eL, d.SpeedLoadedStraight); Cmp("SpeedLoadedCurve", Eff(t.SpeedLoadedCurve, eL), Eff(d.SpeedLoadedCurve, d.SpeedLoadedStraight));
            Cmp("SpeedEmpty", eE, cE); Cmp("SpeedEmptyCurve", Eff(t.SpeedEmptyCurve, eE), Eff(d.SpeedEmptyCurve, cE));
            Cmp("Accel", t.Accel, d.Accel); Cmp("Decel", t.Decel, d.Decel); Cmp("Capacity", t.Capacity, d.Capacity);
            Cmp("LoadTime", t.LoadTime, d.LoadTime); Cmp("UnloadTime", t.UnloadTime, d.UnloadTime);
            Cmp("MTBF", t.MTBF, d.MTBF); Cmp("MTTR", t.MTTR, d.MTTR); Cmp("Length", t.Length, d.Length); Cmp("Width", t.Width, d.Width);
            if (diffs.Count > 0)
                f.Add(new Finding(FindingCode.InputWarning, $"타입 '{t.Type}': {string.Join(", ", diffs)} (의도한 값이면 무시)", default(Point2), $"AGV_Types!{(t.Row > 0 ? t.Row : i + 3)}"));
        }
        return f;
    }

    static string F(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>supplyLength (optional) enables the SupplyCapacity warnings.</summary>
    public static List<Finding> Validate(ProjectInput input, IReadOnlyCollection<string>? layoutCpNames, IReadOnlyDictionary<string, double>? supplyLength = null)
    {
        var f = new List<Finding>();
        // row = source row recorded by the reader; 0 (built in code) falls back to list index + 3.
        void Add(FindingCode code, string sheet, int row, int i, string msg) =>
            f.Add(new Finding(code, msg, default(Point2), sheet == "Settings" ? "Settings" : $"{sheet}!{(row > 0 ? row : i + 3)}"));
        void Err(string sheet, int row, int i, string msg) => Add(FindingCode.InputError, sheet, row, i, msg);
        void Blank(string sheet, int row, int i, string col, string? v) { if (string.IsNullOrWhiteSpace(v)) Err(sheet, row, i, $"{col}이(가) 비어 있습니다."); }
        void OneOf(string sheet, int row, int i, string col, string v, params string[] ok)
        {
            if (!ok.Contains(v, StringComparer.OrdinalIgnoreCase)) Err(sheet, row, i, $"{col} '{v}'은(는) {string.Join(" / ", ok)} 중 하나여야 합니다.");
        }
        void Dups<T>(string sheet, List<T> items, Func<T, string> key, Func<T, int> rowOf, string label)
        {
            var seen = new HashSet<string>();
            for (int i = 0; i < items.Count; i++)
            {
                var k = key(items[i]);
                if (k.Length > 0 && !seen.Add(k)) Err(sheet, rowOf(items[i]), i, $"{label} 이름이 중복되었습니다: {k}");
            }
        }
        var s = input.Settings;
        OneOf("Settings", 0, -2, "InitStockMode", s.InitStockMode, "Fixed", "Uniform", "Staggered");
        OneOf("Settings", 0, -2, "TrafficMode", s.TrafficMode, "Block", "CPOnly");
        OneOf("Settings", 0, -2, "WorkDefinition", s.WorkDefinition, "LoadToUnload", "CallToReturn");
        if (s.Replications < 1) Err("Settings", 0, -3, "Replications는 1 이상이어야 합니다.");
        if (!(s.WarmupSec < s.SimLengthSec)) Err("Settings", 0, -3, "Warmup은 SimLength보다 작아야 합니다.");
        if (!(s.DeadlockSec > 0)) Err("Settings", 0, -3, "DeadlockSec은 0보다 커야 합니다.");
        // inputs read but not yet modelled: warn so a changed value is not mistaken for a modelled one
        const string Ignored = "v2 미반영(값을 바꿔도 결과에 영향 없음)";
        void Warn(string sheet, int row, int i, string msg) => Add(FindingCode.InputWarning, sheet, row, i, msg);
        if (string.Equals(s.WorkDefinition, "CallToReturn", StringComparison.OrdinalIgnoreCase)) Warn("Settings", 0, -3, $"WorkDefinition {s.WorkDefinition}: {Ignored}");
        if (string.Equals(s.TrafficMode, "CPOnly", StringComparison.OrdinalIgnoreCase)) Warn("Settings", 0, -3, $"TrafficMode {s.TrafficMode}: {Ignored}");

        var types = new HashSet<string>(input.AgvTypes.Select(t => t.Type));
        var groups = new HashSet<string>(input.Groups.Select(g => g.Group));
        var mats = new HashSet<string>(input.Materials.Select(m => m.Material));
        var sources = new HashSet<string>(input.Materials.Select(m => m.SourceName)); // a conveyor row names the Materials row, not its station materials (M001@U001)
        // a Materials row with several unload CPs is several station materials: say what is about the row once
        bool FirstOfRow(int k) => input.Materials.FindIndex(x => x.SourceName == input.Materials[k].SourceName) == k;
        var cps = layoutCpNames == null ? null : new HashSet<string>(layoutCpNames);

        Dups("AGV_Types", input.AgvTypes, t => t.Type, t => t.Row, "AGV 타입");
        Dups("AGV_Groups", input.Groups, g => g.Group, g => g.Row, "그룹");
        Dups("Materials", input.Materials, m => m.Material, m => m.Row, "자재");
        Dups("Stations", input.Stations, x => x.Station, x => x.Row, "공정");
        Dups("Conveyors", input.Conveyors, c => c.Conveyor, c => c.Row, "컨베이어");

        if (input.DisabledMaterials.Count > 0)
        {
            Warn("Materials", 0, -2, $"미사용 자재 {input.DisabledMaterials.Count}개 제외: {string.Join(", ", input.DisabledMaterials)}"); // information, not a problem
            if (input.Materials.Count == 0) Err("Materials", 0, -2, "모든 자재의 Use가 N입니다. 사용할 자재가 하나는 있어야 합니다.");
        }

        for (int i = 0; i < input.AgvTypes.Count; i++)
        {
            var t = input.AgvTypes[i];
            Blank("AGV_Types", t.Row, i, "Type", t.Type);
            if (t.Type.Length > 0 && !IsAmIdentifier(t.Type)) Err("AGV_Types", t.Row, i, $"타입 이름 '{t.Type}'은(는) AutoMod에서 쓸 수 없습니다(영문·숫자·_만, 한글 불가, 영문 또는 _로 시작).");
            if (t.Capacity < 1) Err("AGV_Types", t.Row, i, $"타입 '{t.Type}'의 Capacity(용기 수)는 1 이상이어야 합니다.");
            if (t.SpeedEmpty < 0 || t.MTBF < 0 || t.MTTR < 0) Err("AGV_Types", t.Row, i, $"타입 '{t.Type}'의 SpeedEmpty/MTBF/MTTR은 0 이상이어야 합니다(SpeedEmpty 0 = 적재 속도, MTBF 0 = 고장 없음).");
            if ((t.MTBF > 0) != (t.MTTR > 0)) Warn("AGV_Types", t.Row, i, $"타입 '{t.Type}': MTBF와 MTTR을 둘 다 넣어야 고장이 반영됩니다(지금은 고장 없음).");
            if (t.SpeedLoadedCurve < 0 || t.SpeedEmptyCurve < 0) Err("AGV_Types", t.Row, i, $"타입 '{t.Type}'의 곡선 속도(SpeedLoadedCurve/SpeedEmptyCurve)는 0 이상이어야 합니다.");
            if (t.SpeedLoadedCurve > t.SpeedLoaded) Warn("AGV_Types", t.Row, i, $"타입 '{t.Type}': 적재 곡선 속도가 직선 속도보다 큽니다.");
            if (t.SpeedEmptyCurve > (t.SpeedEmpty > 0 ? t.SpeedEmpty : t.SpeedLoaded)) Warn("AGV_Types", t.Row, i, $"타입 '{t.Type}': 공차 곡선 속도가 직선 속도보다 큽니다.");
            if (t.Accel < 0 || t.Decel < 0) Err("AGV_Types", t.Row, i, $"타입 '{t.Type}'의 Accel/Decel은 0 이상이어야 합니다(0 = AutoMod 기본값).");
            if (VehicleKinds.Find(t.Kind) == null) Err("AGV_Types", t.Row, i, $"타입 '{t.Type}'의 Kind '{t.Kind}'은(는) 알 수 없습니다. ({VehicleKinds.Names})");
        }
        for (int i = 0; i < input.Groups.Count; i++)
        {
            var g = input.Groups[i];
            Blank("AGV_Groups", g.Row, i, "Group", g.Group);
            Blank("AGV_Groups", g.Row, i, "Type", g.Type);
            if (g.Group.Length > 0 && !IsAmIdentifier(g.Group)) Err("AGV_Groups", g.Row, i, $"그룹 이름 '{g.Group}'은(는) AutoMod에서 쓸 수 없습니다(영문·숫자·_만, 한글 불가, 영문 또는 _로 시작).");
            if (string.Equals(g.Dispatch, "FIFO", StringComparison.OrdinalIgnoreCase)) Warn("AGV_Groups", g.Row, i, $"그룹 '{g.Group}' Dispatch {g.Dispatch}: {Ignored}");
            if (cps != null && !string.IsNullOrEmpty(g.FinishCP) && !cps.Contains(g.FinishCP!)) Err("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'의 FinishCP '{g.FinishCP}'이(가) 레이아웃에 없습니다.");
            if (g.Type.Length > 0 && !types.Contains(g.Type)) Err("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'의 Type '{g.Type}'이(가) AGV_Types에 없습니다.");
            if (g.MinCount < 1) Err("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'의 MinCount는 1 이상이어야 합니다.");
            if (g.MaxCount < g.MinCount) Err("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'의 MaxCount가 MinCount보다 작습니다.");
            OneOf("AGV_Groups", g.Row, i, "Dispatch", g.Dispatch, "Nearest", "FIFO");
            if (cps != null)
                foreach (var cp in g.StandbyCPs.Where(c => !cps.Contains(c))) Err("AGV_Groups", g.Row, i, $"StandbyCP '{cp}'이(가) 레이아웃에 없습니다.");
            var mode = g.SupplyMode.Trim();
            if (mode.Length > 0 && !new[] { "호출", "순환", "Call", "Cycle" }.Contains(mode, StringComparer.OrdinalIgnoreCase)) Err("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'의 공급 방식 '{mode}'은(는) 호출 또는 순환입니다.");
            if (!g.IsCycle) continue; // keep this the last statement of the loop body
            // a Cycle group circles one material's route (all its station materials) without being called: no standby, no finish
            int n = input.Materials.Where(m => m.Group == g.Group).Select(m => m.SourceName).Distinct().Count();
            if (n != 1) Err("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'은(는) 순환인데 자재가 {n}개입니다. 순환 그룹에는 자재 하나만 둡니다.");
            if (g.StandbyCPs.Count > 0) Warn("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'은(는) 순환이라 대기 CP를 쓰지 않습니다.");
            if (!string.IsNullOrEmpty(g.FinishCP)) Warn("AGV_Groups", g.Row, i, $"그룹 '{g.Group}'은(는) 순환이라 완료 CP를 쓰지 않습니다.");
        }
        for (int i = 0; i < input.Materials.Count; i++)
        {
            var m = input.Materials[i];
            Blank("Materials", m.Row, i, "Material", m.Material);
            Blank("Materials", m.Row, i, "Group", m.Group);
            if (m.Source.Length > 0 && input.Materials.Where((x, k) => k != i && x.Material == m.Material).Any()) Err("Materials", m.Row, i, $"공정 자재 이름 '{m.Material}'이(가) 다른 자재 이름과 같습니다.");
            // a conveyor or an 출하 (Output) flow serves one place: the Materials row may not list several unload CPs
            if ((m.ConveyorFed || m.IsOutput) && m.Source.Length > 0 && FirstOfRow(i) && input.Materials.Count(x => x.SourceName == m.SourceName) > 1)
                Err("Materials", m.Row, i, $"자재 '{m.SourceName}'은(는) 컨베이어/출하 자재라 하차 CP를 하나만 씁니다.");
            if (m.Material.Length > 0 && !IsAmText(m.Material)) Err("Materials", m.Row, i, $"자재 이름 '{m.Material}'은(는) AutoMod에서 쓸 수 없습니다(영문·숫자·기호만, 한글·공백·따옴표·역슬래시 불가).");
            if (m.Material.Length > 0 && !input.Routes.Any(r => r.Material == m.Material)) Err("Materials", m.Row, i, $"자재 '{m.Material}'의 Routes 행이 없습니다.");
            if (m.Group.Length > 0 && !groups.Contains(m.Group)) Err("Materials", m.Row, i, $"자재 '{m.Material}'의 Group '{m.Group}'이(가) AGV_Groups에 없습니다.");
            foreach (var (col, v) in new[] { ("LoadLength", m.LoadLength), ("LoadWidth", m.LoadWidth), ("LoadHeight", m.LoadHeight) })
                if (v.HasValue && !(v.Value > 0)) Err("Materials", m.Row, i, $"자재 '{m.Material}'의 {col}은(는) 0보다 커야 합니다(비우면 형태별 기본값).");
            if (MaterialFlows.Normalize(m.Flow) == null) Err("Materials", m.Row, i, $"자재 '{m.Material}'의 Flow '{m.Flow}'은(는) 알 수 없습니다. (공급 / 출하)");
            var form = MaterialForms.Normalize(m.Form);
            if (form == null) Err("Materials", m.Row, i, $"자재 '{m.Material}'의 Form '{m.Form}'은(는) 알 수 없습니다. ({string.Join(" / ", MaterialForms.All)})");
            else
            {
                // the group's vehicle type has to be able to take this form (a trolley does not go on a belt-conveyor AGV)
                var gr = input.Groups.FirstOrDefault(x => x.Group == m.Group);
                var ty = gr == null ? null : input.AgvTypes.FirstOrDefault(x => x.Type == gr.Type);
                var kind = ty == null ? null : VehicleKinds.Find(ty.Kind);
                if (kind != null && !kind.Carries.Contains(form))
                    Warn("Materials", m.Row, i, $"자재 '{m.Material}'의 Form {form}은(는) 그룹 '{m.Group}'의 AGV 형상 {kind.Name}({kind.Label})이(가) 싣지 못합니다. 싣는 형태: {string.Join(", ", kind.Carries)}.");
            }
            if (!(m.TaktTime > 0)) Err("Materials", m.Row, i, $"자재 '{m.Material}'의 TaktTime은 0보다 커야 합니다.");
            if (!(m.UnitsPerContainer >= 1)) Err("Materials", m.Row, i, $"자재 '{m.Material}'의 UnitsPerContainer는 1 이상이어야 합니다.");
            else if (m.CallThreshold < m.UnitsPerCycle / m.UnitsPerContainer)
                Add(FindingCode.InputWarning, "Materials", m.Row, i, $"자재 '{m.Material}': 호출 임계값이 1회 소비량보다 작습니다(CallThreshold {m.CallThreshold} < {m.UnitsPerCycle / m.UnitsPerContainer} 용기).");
            // a call at or below the safety stock lets min stock dip under it on every cycle (the delivery is still on its way)
            var safety = m.SafetyStock ?? s.SafetyStock;
            if (m.CallThreshold <= safety)
                Warn("Materials", m.Row, i, $"자재 '{m.Material}': 호출 임계값이 안전재고 이하 — 대수와 무관하게 재고 판정 실패(CallThreshold {m.CallThreshold} <= SafetyStock {safety}).");
        }
        // route cells on the material's own row (RouteSheet Materials): the material checks above already cover a blank or repeated name
        var rs = input.RouteSheet; bool own = rs != "Materials";
        // the column leads, as in the other cell messages: the Excel mark finds the cell by it
        foreach (var (sheet, row, col, token) in input.CpListErrors) Err(sheet, row, 0, $"{col} '{token}': 범위가 잘못됐습니다(시작이 끝보다 크거나 1000개 초과).");
        for (int i = 0; i < input.Routes.Count; i++)
        {
            var r = input.Routes[i];
            if (own) Blank(rs, r.Row, i, "Material", r.Material);
            Blank(rs, r.Row, i, "SupplyFromCP", r.SupplyFromCP);
            Blank(rs, r.Row, i, "SupplyToCP", r.SupplyToCP);
            // merged, only a model build's material overrides can leave a route without its material
            if (r.Material.Length > 0 && !mats.Contains(r.Material)) Err(rs, r.Row, i, $"Material '{r.Material}'이(가) Materials에 없습니다.");
            if (own && r.Material.Length > 0 && input.Routes.Take(i).Any(x => x.Material == r.Material)) Err(rs, r.Row, i, $"자재 '{r.Material}'의 Routes 행이 중복되었습니다(자재당 1행).");
            if (!(r.BufferWaitSec >= 0)) Err(rs, r.Row, i, $"자재 '{r.Material}'의 BufferWaitSec(버퍼 대기 허용)은 0 이상이어야 합니다(비우면 0).");
            if (cps == null) continue;
            // every load CP of a list is checked like the single one
            foreach (var (col, cp) in r.FromCps.Select(c => ("SupplyFromCP", (string?)c)).Concat(new (string, string?)[] { ("SupplyToCP", r.SupplyToCP), ("BufferCP", r.BufferCP), ("ReturnFromCP", r.ReturnFromCP), ("ReturnToCP", r.ReturnToCP) }))
                if (!string.IsNullOrWhiteSpace(cp) && !cps.Contains(cp!)) Err(rs, r.Row, i, $"{col} '{cp}'이(가) 레이아웃에 없습니다.");
        }
        for (int i = 0; i < input.Conveyors.Count; i++)
        {
            var c = input.Conveyors[i];
            Blank("Conveyors", c.Row, i, "Conveyor", c.Conveyor);
            Blank("Conveyors", c.Row, i, "Material", c.Material);
            if (c.Material.Length > 0 && !sources.Contains(c.Material)) Err("Conveyors", c.Row, i, $"컨베이어 '{c.Conveyor}'의 Material '{c.Material}'이(가) Materials에 없습니다(Use가 N인 자재는 제외됨).");
            var first = c.Material.Length == 0 ? -1 : input.Conveyors.FindIndex(x => x.Material == c.Material);
            if (first >= 0 && first < i) Err("Conveyors", c.Row, i, $"자재 '{c.Material}'을(를) 컨베이어 '{input.Conveyors[first].Conveyor}'과(와) '{c.Conveyor}'이(가) 함께 소비합니다(자재당 컨베이어 1개).");
            if (!(c.ProductTakt > 0)) Err("Conveyors", c.Row, i, $"컨베이어 '{c.Conveyor}'의 ProductTakt는 0보다 커야 합니다(비우면 60).");
            if (!(c.UnitsPerProduct > 0)) Err("Conveyors", c.Row, i, $"컨베이어 '{c.Conveyor}'가 소비하는 자재의 소요 원수(UnitsPerCycle)는 0보다 커야 합니다.");
            if (!(c.SpeedMps > 0)) Err("Conveyors", c.Row, i, $"컨베이어 '{c.Conveyor}'의 Speed는 0보다 커야 합니다(비우면 0.3).");
            if (c.Capacity.HasValue && c.Capacity.Value < 1) Err("Conveyors", c.Row, i, $"컨베이어 '{c.Conveyor}'의 Capacity는 1 이상이어야 합니다(비우면 길이로 자동).");
            if (c.ConsumeAtM.HasValue && !(c.ConsumeAtM.Value >= 0)) Err("Conveyors", c.Row, i, $"컨베이어 '{c.Conveyor}'의 ConsumeAt은 0 이상이어야 합니다(비우면 끝).");
        }
        foreach (var m in input.Materials.Where(m => m.ConveyorFed))
        {
            var mi = input.Materials.IndexOf(m);
            var c = input.Conveyors.FirstOrDefault(x => x.Material == m.SourceName);
            if (c == null || !FirstOfRow(mi)) continue;
            Warn("Materials", m.Row, mi, $"자재 '{m.SourceName}': 컨베이어 '{c.Conveyor}'가 소비하므로 Materials의 T/T는 무시하고 Conveyors의 ProductTakt {F(c.ProductTakt)}초를 씁니다. 제품 1개당 자재 수량 = 소요 원수 {F(c.UnitsPerProduct)}.");
        }
        for (int i = 0; i < input.Stations.Count; i++)
        {
            var x = input.Stations[i];
            Blank("Stations", x.Row, i, "Station", x.Station);
            Blank("Stations", x.Row, i, "CPName", x.CPName);
            if (cps != null && x.CPName.Length > 0 && !cps.Contains(x.CPName)) Err("Stations", x.Row, i, $"CPName '{x.CPName}'이(가) 레이아웃에 없습니다.");
            if (x.BufferCapacity > 0) Warn("Stations", x.Row, i, $"공정 '{x.Station}' BufferCapacity: {Ignored}");
        }
        for (int i = 0; i < input.Ext.Count; i++)
            if (input.Ext[i].Enabled) Warn("Ext", input.Ext[i].Row, i, $"Ext '{input.Ext[i].Name}' Enabled: {Ignored} — 훅은 <Model>.arc/user_ext.m을 직접 고치세요.");
        if (supplyLength != null) f.AddRange(SupplyCapacity(input, supplyLength));
        return f;
    }
}

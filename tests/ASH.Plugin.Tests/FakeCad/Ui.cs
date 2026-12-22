// The few Windows Forms types the commands touch, and stand-ins for the plugin's windows: same members as the real ones, filled in by the test.
using System;
using System.Collections.Generic;
using System.Linq;

namespace System.Windows.Forms
{
    public enum DialogResult { None, OK, Cancel, Abort, Retry, Ignore, Yes, No }
    public enum MessageBoxButtons { OK, YesNo, YesNoCancel }
    public enum MessageBoxIcon { None, Question, Warning, Information }
    public class Form : IDisposable { public void Dispose() { } }
    public sealed class Timer : IDisposable { public int Interval { get; set; } public event EventHandler? Tick; public void Start() { } public void Stop() { } public void Dispose() { } internal void Fire() => Tick?.Invoke(this, EventArgs.Empty); }
    public static class Clipboard { public static string Text = ""; public static void SetText(string t) => Text = t; }
    public static class MessageBox { public static DialogResult Answer = DialogResult.Yes; public static DialogResult Show(string t, string c, MessageBoxButtons b, MessageBoxIcon i) => Answer; }
}

namespace ASH.Plugin.Diagnostics { internal static class SessionWatch { public static int Errors; public static void Error() => Errors++; } }

namespace ASH.Plugin.Cad { internal static class FlowPreview { public static int Shown; public static void Start(ZwSoft.ZwCAD.ApplicationServices.Document d, IReadOnlyList<ASH.Core.Layout.LayoutPath> p, double size) => Shown = p.Count; } }

namespace ASH.Plugin.Commands
{
    internal static class IssueCommands { public static readonly List<string> Offered = new List<string>(); public static void OfferError(string cmd, Exception ex) => Offered.Add(cmd + ": " + ex); }
}

namespace ASH.Plugin.Ui
{
    using System.Windows.Forms;

    public enum GlyphKind { Array,ArrowSize,Block,BlockDraw,BlockNum,Brush,Cause,CauseJob,Check,Connect,ConvName,ConvUse,Convert,Cp,CpEdit,CpMove,CpRoute,Cube,Detail,Erase,Excel,ExcelDiff,Fillet,Flow,Input,Issue,Job,Join,LayerColor,List,Lite,LiteAdjust,Model,Notice,NoticeNew,Offset,Palette,Path,PathType,Renumber,ResultUp,Reverse,Ribbon,Run,Send,Server,Settings,Split,Template,Tidy,Traffic,TrafficCp,Update,Wall }
    public static class AgvPalette { public static readonly List<string> Sent = new List<string>(); public static bool Send(string cmd) { Sent.Add(cmd); return true; } public static bool OpenList(int index) => true; }
    internal static class BusyPopup { sealed class N : IDisposable { public void Dispose() { } } public static void Step(string s) { } public static IDisposable Work(string s) => new N(); }
    internal static class Theme { public static void ReloadLayerColors() { } }
    internal static class MainThread
    {
        public static void Background<T>(Func<T> compute, Action<T> done, string what) => done(compute());
    }

    public sealed class ConfirmDialog : Form
    {
        public string Title = "", Target = "", Effect = "";
        public static bool Ask(string title, string target, string effect, string undo) =>
            ZwSoft.ZwCAD.ApplicationServices.Application.ShowModalDialog(new ConfirmDialog { Title = title, Target = target, Effect = effect }) == DialogResult.OK;
        public override string ToString() => $"확인 창 {Title} ({Target}, {Effect})";
    }

    public sealed class CpEditDialog : Form
    {
        public int Count; public string? Group; public int? Cap; public string? Type; public bool Rename;
        public string? SharedGroup, SharedType; public int? SharedCap;
        public CpEditDialog(int count, string? g, int? cap, string? type) { Count = count; SharedGroup = g; SharedCap = cap; SharedType = type; }
    }

    public sealed class LayerColorDialog : Form
    {
        public IReadOnlyDictionary<string, short> Overrides { get; set; }
        public LayerColorDialog(IReadOnlyDictionary<string, short> current) { Overrides = current; }
    }

    public sealed class SettingsDialog : Form { public string Path; public SettingsDialog(string path, ASH.Core.Settings.ProjectSettings s, string url) { Path = path; } }

    public sealed class InputDialog : Form
    {
        readonly Action<IReadOnlyList<ASH.Core.Input.CellEdit>> _apply;
        public ClosedXML.Excel.XLWorkbook Book; public IReadOnlyDictionary<string, List<string>> CpsByType; public int SavedCells { get; private set; }
        public InputDialog(string path, ClosedXML.Excel.XLWorkbook wb, IReadOnlyDictionary<string, List<string>> cpsByType, IReadOnlyCollection<string> cpNames,
            Action<IReadOnlyList<ASH.Core.Input.CellEdit>> apply, Func<ClosedXML.Excel.XLWorkbook> read, Func<string, ClosedXML.Excel.XLWorkbook> readOther, string note = "") { Book = wb; CpsByType = cpsByType; _apply = apply; }
        public void Save(params ASH.Core.Input.CellEdit[] edits) { _apply(edits); SavedCells += edits.Length; }
    }

    public sealed class CauseRow
    {
        public CauseRow(ASH.Core.Runner.CauseInfo item, int number, double x, double y, double width) { Item = item; Number = number; X = x; Y = y; Width = width; }
        public ASH.Core.Runner.CauseInfo Item { get; } public int Number { get; } public double X { get; } public double Y { get; } public double Width { get; }
        public bool HasLocation => Number > 0;
    }
    internal static class CausePanel
    {
        public static IReadOnlyList<CauseRow> Rows = new List<CauseRow>(); public static string Caption = ""; public static CauseRow? Pending;
        public static void Set(IReadOnlyList<CauseRow> rows, string caption) { Rows = rows; Caption = caption; }
    }
    internal sealed class JobPickDialog : Form
    {
        public string JobId = ""; public bool HasJobs;
        public JobPickDialog(IReadOnlyList<ASH.Core.Runner.AnalysisSummary> a) { HasJobs = a.Count > 0; }
    }

    public sealed class SendDialog : Form
    {
        public ASH.Core.Analysis.SendChoice Choice { get; set; }
        public string Note { get; set; } = ""; public string Corp { get; set; } = ""; public string ProductLine { get; set; } = ""; public string Line { get; set; } = "";
        public string Info { get; }
        public SendDialog(string title, string info, string ok, IReadOnlyList<ASH.Core.Runner.AnalysisSummary>? a, ASH.Core.Analysis.SendChoice initial) { Info = info; Choice = initial; }
    }
}

namespace ASH.Plugin
{
    using ASH.Core.Input;
    using ClosedXML.Excel;

    /// <summary>A PC without Excel: plain workbooks go through ClosedXML, as they do in the plugin before it turns to Excel.</summary>
    internal static class ExcelCom
    {
        sealed class N : IDisposable { public void Dispose() { } }
        public static bool DeferSave;
        public static bool Encrypted(string path) => false;
        public static void Begin() { }
        public static void End() { }
        public static IDisposable Session() => new N();
        public static void SaveKept() { }
        public static XLWorkbook Read(string path, out string note) => throw new InvalidOperationException("Excel이 없습니다");
        public static void Apply(string path, IReadOnlyList<ExcelEdit> edits) => throw new InvalidOperationException("Excel이 없습니다");
    }
}

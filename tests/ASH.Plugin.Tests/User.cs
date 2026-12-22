using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ASH.Core.Layout;
using ASH.Core.Settings;
using ASH.Plugin.Cad;
using ASH.Plugin.Commands;
using ASH.Plugin.Diagnostics;
using ASH.Plugin.Ui;
using Xunit;
using ZwSoft.ZwCAD.ApplicationServices;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.EditorInput;
using ZwSoft.ZwCAD.Geometry;
using ZwSoft.ZwCAD.Runtime;
using Application = ZwSoft.ZwCAD.ApplicationServices.Application;
using Form = System.Windows.Forms.Form;
using DialogResult = System.Windows.Forms.DialogResult;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // one ZWCAD: the plugin's state is static

namespace ASH.Plugin.Tests;

/// <summary>Someone at ZWCAD with a drawing open: runs commands with the answers they would give, edits with ZWCAD's own tools, and looks at the result.</summary>
public sealed class User : IDisposable
{
    static readonly Dictionary<string, MethodInfo> Commands = typeof(PathCommands).Assembly.GetTypes().SelectMany(t => t.GetMethods())
        .SelectMany(m => m.GetCustomAttributes<CommandMethodAttribute>().Select(a => (a.GlobalName, m))).ToDictionary(x => x.GlobalName, x => x.m);

    public static readonly object Enter = Editor.Enter, Esc = Editor.Esc;

    public string Dir { get; }
    public Document Doc { get; private set; }
    public Database Db => Doc.Database;
    /// <summary>Command line text of the last command.</summary>
    public List<string> Said { get; private set; } = new List<string>();
    /// <summary>The palette's status line, problem table and object list.</summary>
    public string Status { get; private set; } = "";
    public List<FindingRow> Problems { get; private set; } = new List<FindingRow>();
    public (int Errors, int Warnings)? Chip { get; private set; }
    public List<FoundObject> Objects { get; private set; } = new List<FoundObject>();
    public List<string> Dialogs { get; } = new List<string>();
    readonly Queue<Func<Form, DialogResult>> _dialogs = new Queue<Func<Form, DialogResult>>();
    readonly Stack<Dictionary<DBObject, List<(FieldInfo, object?)>>> _undo = new Stack<Dictionary<DBObject, List<(FieldInfo, object?)>>>();

    /// <param name="saved">False: a new drawing not saved yet (Drawing1.dwg).</param>
    public User(UnitsValue units = UnitsValue.Millimeters, bool saved = true)
    {
        Dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "lsh-user-" + Guid.NewGuid().ToString("N"))).FullName;
        Application.Reset();
        (CpViewRequest.Pending, RouteRequest.Pending, Navigator.Pending, Line3dSettings.Pending) = (null, null, null, null);
        CpSettings.Current.Type = "traffic"; CpSettings.Current.Group = "G1"; CpSettings.Current.DetailedMode = false;
        AgvPalette.Sent.Clear();
        IssueCommands.Offered.Clear();
        ServerLists.Forget();
        PaletteStatus.Line = s => Status = s;
        PaletteStatus.Check = (e, w) => Chip = (e, w);
        PaletteStatus.Findings = f => Problems = f.ToList();
        PaletteStatus.Objects = o => Objects = o.ToList();
        Application.Dialog = f => { Dialogs.Add(f.ToString()!); return _dialogs.Count > 0 ? _dialogs.Dequeue()(f) : throw new ScriptException("예상하지 못한 창: " + f); };
        Doc = new Document(saved ? Path.Combine(Dir, "공장.dwg") : "Drawing1.dwg", units);
        Application.DocumentManager.Open(Doc);
    }

    public void Dispose()
    {
        PaletteStatus.Line = null; PaletteStatus.Check = null; PaletteStatus.Findings = null; PaletteStatus.Objects = null;
        try { Directory.Delete(Dir, true); } catch (IOException) { }
    }

    // ---------- commands ----------

    /// <summary>Types the command and answers its questions in order: (x, y) a point, text a keyword or string, numbers, Enter, Esc, a picked entity or a selection.
    /// Every answer must be used, no question may be left, and the command must not end in an error.</summary>
    public User Run(string cmd, params object[] answers)
    {
        Try(cmd, answers);
        Assert.True(IssueCommands.Offered.Count == 0, cmd + " 오류: " + string.Join("\n", IssueCommands.Offered));
        return this;
    }

    /// <summary>As Run, for a command that is expected to end in an error message; returns whether it did.</summary>
    public bool Try(string cmd, params object[] answers)
    {
        var ed = Doc.Editor;
        IssueCommands.Offered.Clear();
        Assert.Empty(ed.Answers);
        foreach (var a in answers) ed.Answers.Enqueue(a);
        ed.Messages.Clear();
        _undo.Push(Db.Snapshot());
        Db.Undrawn.Clear();
        DrawingReader.ForgetLast(); // BusyPopup does it at every command start
        Application.Running = cmd;
        Doc.Raise("start", cmd);
        var m = Commands[cmd];
        try { m.Invoke(m.IsStatic ? null : Activator.CreateInstance(m.DeclaringType!), null); }
        catch (TargetInvocationException ex) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException!).Throw(); }
        finally { Application.Running = ""; Doc.Raise("end", cmd); }
        var undrawn = Db.Undrawn.Where(i => !i.IsErased && Db.All.Contains(i.Object!)).Select(i => (Entity)i.Object!).ToList();
        Application.RaiseIdle();
        Said = ed.Messages.SelectMany(s => s.Split('\n')).ToList();
        foreach (var e in IssueCommands.Offered) if (e.Contains(nameof(ScriptException))) Assert.Fail(e);
        Assert.True(ed.Answers.Count == 0, $"{cmd}: 쓰이지 않은 답 {ed.Answers.Count}개 ({string.Join(", ", ed.Answers)})\n질문:\n{string.Join("\n", ed.Prompts.TakeLast(6))}\n명령줄:\n{string.Join("\n", Said)}");
        Assert.True(_dialogs.Count == 0, cmd + ": 창이 뜨지 않음");
        Assert.True(undrawn.Count == 0, $"{cmd}: 만들었지만 화면에 안 나타날 객체 {string.Join(", ", undrawn.Select(e => e.GetType().Name + " " + e.Layer).Distinct())}");
        Assert.True(Db.Depth == 0, cmd + ": 트랜잭션이 열려 있음");
        return IssueCommands.Offered.Count > 0;
    }

    /// <summary>The answer to the next window (in order).</summary>
    public User OnDialog(DialogResult answer) => OnDialog<Form>(_ => { }, answer);
    public User OnDialog<T>(Action<T> fill, DialogResult answer = DialogResult.OK) where T : Form
    {
        _dialogs.Enqueue(f => { fill(Assert.IsAssignableFrom<T>(f)); return answer; });
        return this;
    }

    /// <summary>A line of the last command's output holding the text.</summary>
    public User Says(string text) { Assert.True(Said.Any(l => l.Contains(text)), $"'{text}' 없음:\n" + string.Join("\n", Said)); return this; }
    public User SaysNot(string text) { Assert.DoesNotContain(Said, l => l.Contains(text)); return this; }

    public User OpenAnother(Document d) { Application.DocumentManager.Open(d); Doc = d; return this; }

    // ---------- answers ----------

    internal static object Pline(params (double X, double Y)[] v) => new Editor.Pline { V = v.Select(p => (p.X, p.Y, 0.0)).ToArray() };
    internal static object PlineArc(params (double X, double Y, double Bulge)[] v) => new Editor.Pline { V = v };
    /// <summary>An answer worked out when the question comes (what is on the screen by then).</summary>
    public static object Later(Func<object> answer) => answer;
    /// <summary>A click on an entity (at its first point unless told where).</summary>
    public object Click(ObjectId id, (double X, double Y)? at = null)
    {
        var p = at is { } a ? new Point3d(a.X, a.Y, 0) : ((Entity)id.Object!).Points().First();
        return new Editor.Pick { Id = id, At = p };
    }
    public object Click(string name, (double X, double Y)? at = null) => Click(Id(name), at);
    /// <summary>A selection by names of paths, CPs and conveyors.</summary>
    public object Pick(params string[] names) => names.Select(Id).ToArray();
    /// <summary>Selected before the command (PICKFIRST).</summary>
    public User Selected(params string[] names) { Doc.Editor.Implied = names.Select(Id).ToArray(); return this; }
    /// <summary>A window or crossing over everything.</summary>
    public object Everything() => Alive().Select(e => e.ObjectId).ToArray();

    // ---------- the drawing ----------

    internal IEnumerable<Entity> Alive() => Db.Model.Ids.Where(i => !i.IsErased).Select(i => (Entity)i.Object!);
    internal List<Entity> On(string layer) => Alive().Where(e => e.Layer == layer).ToList();

    public Layout Read()
    {
        DrawingUnits.PerMeter = UnitScale.FromSettings(ExportCommands.SavedSettings());
        try { using var tr = Db.TransactionManager.StartTransaction(); return DrawingReader.Read(Db, tr); }
        finally { DrawingUnits.PerMeter = 1; }
    }

    public LayoutPath Path_(string name) => Assert.Single(Read().Paths, p => p.Name == name);
    public LayoutCp Cp(string name) => Assert.Single(Read().Cps, c => c.Name == name);
    public string[] PathNames => Read().Paths.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    public string[] CpNames => Read().Cps.Select(c => c.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    public ObjectId Id(string name)
    {
        var l = Read();
        var h = l.Paths.FirstOrDefault(p => p.Name == name)?.Id ?? l.Cps.FirstOrDefault(c => c.Name == name)?.Id
            ?? l.Blocks.FirstOrDefault(b => b.Name == name)?.Id ?? l.Conveyors.FirstOrDefault(c => c.Name == name)?.Id
            ?? throw new ScriptException("도면에 없음: " + name);
        return DrawingWriter.FromHandle(Db, h);
    }

    // ---------- ZWCAD's own tools ----------

    T Edit<T>(Func<Transaction, T> work)
    {
        _undo.Push(Db.Snapshot());
        DrawingReader.ForgetLast();
        using var tr = Db.TransactionManager.StartTransaction();
        var r = work(tr);
        tr.Commit();
        return r;
    }
    void Edit(Action<Transaction> work) => Edit(tr => { work(tr); return 0; });

    ObjectId Add(Entity e, string layer) => Edit(tr =>
    {
        EnsureLayer(layer);
        e.Layer = layer;
        return ((BlockTableRecord)tr.GetObject(Db.Model.ObjectId, OpenMode.ForWrite)).AppendEntity(e);
    });
    void EnsureLayer(string layer) { if (!Db.Layers.Has(layer)) { Db.Layers.Writable = true; Db.Layers.Add(new LayerTableRecord { Name = layer }); } }

    public ObjectId Line((double X, double Y) a, (double X, double Y) b, string layer = "0") => Add(new Line(new Point3d(a.X, a.Y, 0), new Point3d(b.X, b.Y, 0)), layer);
    public ObjectId Polyline(string layer, bool closed, params (double X, double Y)[] v)
    {
        var p = new Polyline { Closed = closed };
        for (int i = 0; i < v.Length; i++) p.AddVertexAt(i, new Point2d(v[i].X, v[i].Y), 0, 0, 0);
        return Add(p, layer);
    }
    internal ObjectId Add(object entity, string layer, bool _ = true) => Add((Entity)entity, layer);

    /// <summary>COPY: XData and attributes come along; returns the copies.</summary>
    public ObjectId[] Copy(double dx, double dy, params ObjectId[] ids) => Edit(tr => ids.Select(id =>
    {
        var c = (Entity)id.Object!.Clone();
        var atts = (c as BlockReference)?.AttIds.Select(a => (AttributeReference)a.Object!.Clone()).ToList();
        c.Db = null; c.Writable = true;
        var br = c as BlockReference;
        if (br != null) br.AttIds.Clear();
        c.Shift(new Vector3d(dx, dy, 0));
        ((BlockTableRecord)tr.GetObject(Db.Model.ObjectId, OpenMode.ForWrite)).AppendEntity(c);
        foreach (var a in atts ?? new List<AttributeReference>()) { a.Db = null; a.Writable = true; a.Shift(new Vector3d(dx, dy, 0)); br!.AttributeCollection.AppendAttribute(a); }
        return c.ObjectId;
    }).ToArray());

    public User Move(double dx, double dy, params ObjectId[] ids) { Edit(tr => { foreach (var id in ids) { var e = (Entity)tr.GetObject(id, OpenMode.ForWrite); e.TransformBy(Matrix3d.Displacement(new Vector3d(dx, dy, 0))); } }); return this; }
    public User Move(double dx, double dy, params string[] names) => Move(dx, dy, names.Select(Id).ToArray());
    public User Erase(params ObjectId[] ids) { Edit(tr => { foreach (var id in ids) tr.GetObject(id, OpenMode.ForWrite).Erase(); }); return this; }
    public User Erase(params string[] names) => Erase(names.Select(Id).ToArray());
    /// <summary>The layer box of the properties panel.</summary>
    public User ToLayer(string layer, params ObjectId[] ids) { Edit(tr => { EnsureLayer(layer); foreach (var id in ids) ((Entity)tr.GetObject(id, OpenMode.ForWrite)).Layer = layer; }); return this; }
    /// <summary>An attribute typed in the properties panel or ATTEDIT.</summary>
    public User SetAttribute(ObjectId block, string tag, string value) { Edit(tr => { Assert.True(DrawingWriter.SetAttribute(tr, block, tag, value)); }); return this; }
    public User Layer(string name, bool? off = null, bool? frozen = null, bool? locked = null)
    {
        Edit(tr => { EnsureLayer(name); var l = (LayerTableRecord)tr.GetObject(Db.Layers[name], OpenMode.ForWrite); l.IsOff = off ?? l.IsOff; l.IsFrozen = frozen ?? l.IsFrozen; l.IsLocked = locked ?? l.IsLocked; });
        return this;
    }
    /// <summary>Ctrl+Z: back to before the last command or edit.</summary>
    public User Undo() { DrawingReader.ForgetLast(); Db.Restore(_undo.Pop()); return this; }

    // ---------- common steps ----------

    public User Paths(params (double, double)[][] each) { foreach (var p in each) Run("AGVPATH", Enter, Pline(p)); return this; }

    /// <summary>A CP type cell of the palette, then the points, then Enter.</summary>
    public User Cps(string type, params (double, double)[] at)
    {
        AgvPalette.Sent.Clear();
        Assert.True(CpSettings.Current.Place(type));
        Assert.Equal(new[] { "AGVCP" }, AgvPalette.Sent);
        return Run("AGVCP", at.Cast<object>().Append(Enter).ToArray());
    }

    /// <summary>A number or text typed into the workbook: the row whose first column is key.</summary>
    public User Excel(string sheet, string key, string col, object? value)
    {
        var path = Path.Combine(Dir, "input.xlsx");
        using (var wb = ASH.Core.Input.ExcelReader.Open(path))
        {
            var ws = wb.Worksheet(sheet);
            int c = ws.Row(1).CellsUsed().First(x => x.GetString() == col).Address.ColumnNumber;
            int r = ws.Column(1).CellsUsed().FirstOrDefault(x => x.GetString() == key)?.Address.RowNumber ?? ws.Column(1).LastCellUsed()!.Address.RowNumber + 1;
            ws.Cell(r, 1).Value = key;
            ws.Cell(r, c).Value = value is null ? ClosedXML.Excel.Blank.Value : value is string t ? t : Convert.ToDouble(value);
            wb.Save();
        }
        return this;
    }
    public ASH.Core.Input.ProjectInput Input => ASH.Core.Input.ExcelReader.Read(Path.Combine(Dir, "input.xlsx"));
    /// <summary>Ctrl+S.</summary>
    public User Save() { Db.SaveAs(Doc.Name, Db.OriginalFileVersion); return this; }

    public string FileText(string name) => File.ReadAllText(Path.Combine(Dir, name));
}

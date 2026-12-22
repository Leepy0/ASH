using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.Geometry;
using ZwSoft.ZwCAD.GraphicsInterface;
using ZwSoft.ZwCAD.Runtime;

namespace ZwSoft.ZwCAD.EditorInput
{
    public enum PromptStatus { OK, None, Cancel, Error, Keyword, Other }
    public enum SamplerStatus { OK, NoChange, Cancel }

    public sealed class KeywordCollection : IEnumerable<string>
    {
        readonly List<string> _k = new List<string>();
        public string Default { get; set; } = "";
        public void Add(string k) => _k.Add(k);
        public void Add(string global, string local, string display) => _k.Add(global);
        public IEnumerator<string> GetEnumerator() => _k.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class PromptOptions
    {
        public string Message { get; set; } = "";
        public KeywordCollection Keywords { get; } = new KeywordCollection();
        public bool AppendKeywordsToMessage { get; set; }
        public bool AllowNone { get; set; }
        public bool AllowArbitraryInput { get; set; }
        public bool AllowNegative { get; set; } = true;
        public bool AllowZero { get; set; } = true;
        public bool UseBasePoint { get; set; }
        public Point3d BasePoint { get; set; }
        public bool UseDefaultValue { get; set; }
    }
    public sealed class PromptPointOptions : PromptOptions { public PromptPointOptions(string m) { Message = m; } }
    public sealed class JigPromptPointOptions : PromptOptions { public JigPromptPointOptions(string m) { Message = m; } }
    public sealed class PromptCornerOptions : PromptOptions { public PromptCornerOptions(string m, Point3d b) { Message = m; BasePoint = b; } }
    public sealed class PromptKeywordOptions : PromptOptions { public PromptKeywordOptions(string m) { Message = m; } }
    public sealed class PromptStringOptions : PromptOptions { public PromptStringOptions(string m) { Message = m; } public string DefaultValue { get; set; } = ""; public bool AllowSpaces { get; set; } }
    public sealed class PromptDoubleOptions : PromptOptions { public PromptDoubleOptions(string m) { Message = m; } public double DefaultValue { get; set; } }
    public sealed class PromptDistanceOptions : PromptOptions { public PromptDistanceOptions(string m) { Message = m; } public double DefaultValue { get; set; } }
    public sealed class PromptAngleOptions : PromptOptions { public PromptAngleOptions(string m) { Message = m; } public double DefaultValue { get; set; } }
    public sealed class PromptIntegerOptions : PromptOptions { public PromptIntegerOptions(string m) { Message = m; } public int DefaultValue { get; set; } public int LowerLimit { get; set; } public int UpperLimit { get; set; } }
    public sealed class PromptEntityOptions : PromptOptions
    {
        public PromptEntityOptions(string m) { Message = m; }
        internal Type? Allowed; internal string Reject = "";
        public void SetRejectMessage(string m) => Reject = m;
        public void AddAllowedClass(Type t, bool exact) => Allowed = t;
    }
    public sealed class PromptSelectionOptions { public string MessageForAdding { get; set; } = ""; public bool SingleOnly { get; set; } public bool RejectObjectsOnLockedLayers { get; set; } }

    public class PromptResult { public PromptStatus Status { get; internal set; } public string StringResult { get; internal set; } = ""; }
    public sealed class PromptPointResult : PromptResult { public Point3d Value { get; internal set; } }
    public sealed class PromptDoubleResult : PromptResult { public double Value { get; internal set; } }
    public sealed class PromptIntegerResult : PromptResult { public int Value { get; internal set; } }
    public sealed class PromptEntityResult : PromptResult { public ObjectId ObjectId { get; internal set; } public Point3d PickedPoint { get; internal set; } }
    public sealed class SelectionSet { readonly ObjectId[] _i; internal SelectionSet(ObjectId[] i) { _i = i; } public int Count => _i.Length; public ObjectId[] GetObjectIds() => _i.ToArray(); }
    public sealed class PromptSelectionResult { public PromptStatus Status { get; internal set; } public SelectionSet Value { get; internal set; } = null!; }
    public sealed class SelectionFilter { internal readonly TypedValue[] V; public SelectionFilter(TypedValue[] v) { V = v; } }

    public sealed class ViewTableRecord : IDisposable
    {
        public Point2d CenterPoint { get; set; } public double Width { get; set; } = 100; public double Height { get; set; } = 50;
        public Vector3d ViewDirection => Vector3d.ZAxis; public Point3d Target => Point3d.Origin; public double ViewTwist => 0;
        public void Dispose() { }
    }

    public sealed class JigPrompts { readonly Editor _e; internal JigPrompts(Editor e) { _e = e; } public PromptPointResult AcquirePoint(JigPromptPointOptions o) => _e.Point(o); }
    public abstract class DrawJig
    {
        protected abstract SamplerStatus Sampler(JigPrompts prompts);
        protected abstract bool WorldDraw(WorldDraw draw);
        internal SamplerStatus Sample(JigPrompts p) { var s = Sampler(p); WorldDraw(new WorldDraw()); return s; }
    }

    /// <summary>Answers prompts from a list the test gives, in order. An answer that does not fit the prompt fails the test, as does one left over
    /// (checked by the test's session) or a prompt nobody expected.</summary>
    public sealed class Editor
    {
        readonly Database _db;
        internal readonly Queue<object> Answers = new Queue<object>();
        internal readonly List<string> Messages = new List<string>(), Prompts = new List<string>();
        internal ObjectId[] Implied = new ObjectId[0];
        internal ViewTableRecord View = new ViewTableRecord();
        internal Editor(Database db) { _db = db; }

        internal static readonly object Enter = new Key("Enter"), Esc = new Key("Esc");
        internal sealed class Key { readonly string _n; public Key(string n) { _n = n; } public override string ToString() => _n; }
        internal sealed class Pick { public ObjectId Id; public Point3d At; }
        internal sealed class Pline { public (double X, double Y, double Bulge)[] V = null!; public bool Closed; }

        public void WriteMessage(string m) => Messages.Add(m.TrimStart('\n'));
        public void UpdateScreen() { }
        public ViewTableRecord GetCurrentView() => new ViewTableRecord { CenterPoint = View.CenterPoint, Width = View.Width, Height = View.Height };
        public void SetCurrentView(ViewTableRecord v) => View = v;

        object Next(string message)
        {
            Prompts.Add(message.Trim());
            if (Answers.Count == 0) throw new ScriptException("답이 없는 질문: " + message.Trim());
            var a = Answers.Dequeue();
            return a is Func<object> later ? later() : a;
        }
        static ScriptException Wrong(string message, object a) => new ScriptException($"질문 '{message.Trim()}'에 맞지 않는 답: {a}");

        // what every prompt has in common: Enter, Esc and keywords
        bool Common(PromptOptions o, object a, PromptResult r, bool hasDefault)
        {
            if (ReferenceEquals(a, Esc)) { r.Status = PromptStatus.Cancel; return true; }
            if (ReferenceEquals(a, Enter)) { r.Status = hasDefault ? PromptStatus.OK : o.AllowNone ? PromptStatus.None : throw new ScriptException("Enter를 받지 않는 질문: " + o.Message.Trim()); return true; }
            if (a is string s)
            {
                var k = o.Keywords.FirstOrDefault(q => string.Equals(q, s, StringComparison.OrdinalIgnoreCase));
                if (k != null) { r.Status = PromptStatus.Keyword; r.StringResult = k; return true; }
                if (o.AllowArbitraryInput) { r.Status = PromptStatus.Keyword; r.StringResult = s; return true; }
            }
            return false;
        }

        internal PromptPointResult Point(PromptOptions o)
        {
            var a = Next(o.Message); var r = new PromptPointResult();
            if (Common(o, a, r, false)) return r;
            if (!(a is ValueTuple<double, double> p)) throw Wrong(o.Message, a);
            r.Value = new Point3d(p.Item1, p.Item2, 0);
            return r;
        }
        public PromptPointResult GetPoint(string m) => Point(new PromptPointOptions(m));
        public PromptPointResult GetPoint(PromptPointOptions o) => Point(o);
        public PromptPointResult GetCorner(PromptCornerOptions o) => Point(o);

        public PromptResult GetKeywords(PromptKeywordOptions o)
        {
            // [A/B] in the message must be what the prompt takes: ZWCAD offers those as clickable choices
            var a = Next(o.Message); var r = new PromptResult();
            if (Common(o, a, r, o.Keywords.Default.Length > 0)) { if (r.Status == PromptStatus.Keyword) r.Status = PromptStatus.OK; if (ReferenceEquals(a, Enter)) r.StringResult = o.Keywords.Default; return r; }
            throw Wrong(o.Message, a);
        }
        public PromptResult GetString(PromptStringOptions o)
        {
            var a = Next(o.Message); var r = new PromptResult();
            if (Common(o, a, r, o.UseDefaultValue)) { if (ReferenceEquals(a, Enter)) r.StringResult = o.DefaultValue; return r; }
            r.StringResult = a as string ?? throw Wrong(o.Message, a);
            return r;
        }
        double Number(PromptOptions o, PromptResult r, double def)
        {
            var a = Next(o.Message);
            if (Common(o, a, r, o.UseDefaultValue)) return def;
            double v = a is double d ? d : a is int i ? i : throw Wrong(o.Message, a);
            if (v < 0 && !o.AllowNegative || v == 0 && !o.AllowZero) throw new ScriptException("ZWCAD가 거절하는 값: " + v);
            return v;
        }
        public PromptDoubleResult GetDouble(PromptDoubleOptions o) { var r = new PromptDoubleResult(); r.Value = Number(o, r, o.DefaultValue); return r; }
        public PromptDoubleResult GetDistance(PromptDistanceOptions o) { var r = new PromptDoubleResult(); r.Value = Number(o, r, o.DefaultValue); return r; }
        public PromptDoubleResult GetAngle(PromptAngleOptions o) { var r = new PromptDoubleResult(); r.Value = Number(o, r, o.DefaultValue); return r; }
        public PromptIntegerResult GetInteger(PromptIntegerOptions o) { var r = new PromptIntegerResult(); r.Value = (int)Number(o, r, o.DefaultValue); return r; }

        public PromptEntityResult GetEntity(string m) => GetEntity(new PromptEntityOptions(m));
        public PromptEntityResult GetEntity(PromptEntityOptions o)
        {
            while (true)
            {
                var a = Next(o.Message); var r = new PromptEntityResult();
                if (Common(o, a, r, false)) return r;
                var p = a as Pick ?? throw Wrong(o.Message, a);
                if (o.Allowed != null && !o.Allowed.IsInstanceOfType(p.Id.Object)) { WriteMessage(o.Reject); continue; }
                r.ObjectId = p.Id; r.PickedPoint = p.At;
                return r;
            }
        }

        public PromptSelectionResult GetSelection(PromptSelectionOptions o, SelectionFilter? f = null)
        {
            var a = Next(o.MessageForAdding);
            if (ReferenceEquals(a, Esc)) return new PromptSelectionResult { Status = PromptStatus.Cancel };
            if (ReferenceEquals(a, Enter)) return new PromptSelectionResult { Status = PromptStatus.Error };
            var ids = a is ObjectId[] i ? i : a is Pick p ? new[] { p.Id } : throw Wrong(o.MessageForAdding, a);
            return Set(ids.Where(x => (f == null || Matches(f.V, x)) && !(o.RejectObjectsOnLockedLayers && Locked(x))).ToArray());
        }
        bool Locked(ObjectId i) => ((LayerTableRecord)_db.Layers[((Entity)i.Object!).Layer].Object!).IsLocked;
        static PromptSelectionResult Set(ObjectId[] ids) => ids.Length == 0 ? new PromptSelectionResult { Status = PromptStatus.Error } : new PromptSelectionResult { Status = PromptStatus.OK, Value = new SelectionSet(ids) };
        public PromptSelectionResult SelectImplied() => Set(Implied.Where(i => !i.IsErased).ToArray());
        public void SetImpliedSelection(ObjectId[] ids) => Implied = ids;
        /// <summary>Newest first, as ZWCAD does.</summary>
        public PromptSelectionResult SelectAll(SelectionFilter f)
        {
            var ids = _db.Model.Ids.Where(i => !i.IsErased && Matches(f.V, i)).Reverse().ToArray();
            _db.Undrawn.ExceptWith(ids);
            return Set(ids);
        }

        bool Matches(TypedValue[] v, ObjectId id) { int k = 0; bool all = true; while (k < v.Length) all &= Term(v, ref k, (Entity)id.Object!); return all; }
        bool Term(TypedValue[] v, ref int k, Entity e)
        {
            var t = v[k++];
            var s = (string)t.Value;
            switch (t.TypeCode)
            {
                case (short)DxfCode.Operator:
                    bool and = s == "<AND", res = and;
                    if (!and && s != "<OR") throw new ScriptException("선택 필터 연산자 " + s);
                    while (v[k].TypeCode != (short)DxfCode.Operator || !((string)v[k].Value).EndsWith(">")) { bool m = Term(v, ref k, e); res = and ? res & m : res | m; }
                    k++;
                    return res;
                case (short)DxfCode.LayoutName: return e.OwnerId == _db.Model.ObjectId;
                case (short)DxfCode.LayerName: return Wild(s, e.Layer);
                case (short)DxfCode.Start: return Wild(s, e.DxfName);
                case (short)DxfCode.BlockName: return e is BlockReference br && Wild(s, ((BlockTableRecord)br.BlockTableRecord.Object!).Name);
                default: throw new ScriptException("선택 필터 코드 " + t.TypeCode);
            }
        }
        // wildcards of a selection filter: , separates patterns, * any text, ? one character, # a digit, ` takes the next character as it is
        static bool Wild(string patterns, string text)
        {
            var one = new System.Text.StringBuilder(); var all = new List<string>();
            for (int i = 0; i < patterns.Length; i++)
                switch (patterns[i])
                {
                    case '`': one.Append(Regex.Escape(patterns[++i].ToString())); break;
                    case ',': all.Add(one.ToString()); one.Clear(); break;
                    case '*': one.Append(".*"); break;
                    case '?': one.Append('.'); break;
                    case '#': one.Append("[0-9]"); break;
                    default: one.Append(Regex.Escape(patterns[i].ToString())); break;
                }
            all.Add(one.ToString());
            return all.Any(p => Regex.IsMatch(text, "^(?:" + p + ")$", RegexOptions.IgnoreCase));
        }

        public PromptResult Drag(DrawJig j)
        {
            var s = j.Sample(new JigPrompts(this));
            return new PromptResult { Status = s == SamplerStatus.Cancel ? PromptStatus.Cancel : PromptStatus.OK };
        }

        /// <summary>Only PLINE is run from inside a command.</summary>
        public void Command(params object[] a)
        {
            if (!Equals(a[0], "_.PLINE")) throw new ScriptException("ed.Command " + a[0]);
            var n = Next("PLINE");
            if (ReferenceEquals(n, Esc)) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.UserBreak);
            var p = n as Pline ?? throw Wrong("PLINE", n);
            using var tr = _db.TransactionManager.StartTransaction();
            var pl = new Polyline { Closed = p.Closed, Layer = ((LayerTableRecord)_db.Clayer.Object!).Name };
            for (int i = 0; i < p.V.Length; i++) pl.AddVertexAt(i, new Point2d(p.V[i].X, p.V[i].Y), p.V[i].Bulge, 0, 0);
            ((BlockTableRecord)tr.GetObject(_db.Model.ObjectId, OpenMode.ForWrite)).AppendEntity(pl);
            tr.Commit();
        }
    }

    /// <summary>The test's script and the command's prompts do not go together.</summary>
    public sealed class ScriptException : System.Exception { public ScriptException(string m) : base(m) { } }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ZwSoft.ZwCAD.Colors;
using ZwSoft.ZwCAD.Geometry;
using ZwSoft.ZwCAD.Runtime;

namespace ZwSoft.ZwCAD.DatabaseServices
{
    public enum OpenMode { ForRead, ForWrite }
    public enum Poly2dType { SimplePoly, FitCurvePoly, QuadSplinePoly, CubicSplinePoly }
    public enum TextHorizontalMode { TextLeft, TextCenter, TextRight }
    public enum TextVerticalMode { TextBase, TextBottom, TextVerticalMid, TextTop }
    public enum UnitsValue { Undefined = 0, Inches = 1, Millimeters = 4, Centimeters = 5, Meters = 6 }
    public enum DwgVersion { Current }
    public enum DxfCode
    {
        Operator = -4, Start = 0, BlockName = 2, LayerName = 8, LayoutName = 410,
        ExtendedDataAsciiString = 1000, ExtendedDataRegAppName = 1001, ExtendedDataInteger16 = 1070,
    }

    public struct Handle
    {
        public long Value { get; }
        public Handle(long v) { Value = v; }
        public override string ToString() => Value.ToString("X");
    }

    public struct ObjectId : IEquatable<ObjectId>
    {
        internal readonly DBObject? Object;
        internal ObjectId(DBObject o) { Object = o; }
        public static ObjectId Null => default;
        public bool IsNull => Object == null;
        public bool IsErased => Object!.IsErased;
        public Handle Handle => Object!.Handle;
        public bool Equals(ObjectId o) => ReferenceEquals(Object, o.Object);
        public override bool Equals(object? o) => o is ObjectId i && Equals(i);
        public override int GetHashCode() => Object == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Object);
        public static bool operator ==(ObjectId a, ObjectId b) => a.Equals(b);
        public static bool operator !=(ObjectId a, ObjectId b) => !a.Equals(b);
    }

    public struct TypedValue
    {
        public short TypeCode { get; }
        public object Value { get; }
        public TypedValue(int code, object v) { TypeCode = (short)code; Value = v; }
    }

    public sealed class ResultBuffer : IDisposable
    {
        readonly TypedValue[] _v;
        public ResultBuffer(params TypedValue[] v) { _v = v; }
        public TypedValue[] AsArray() => _v;
        public void Dispose() { }
    }

    public abstract class DBObject : IDisposable
    {
        internal Database? Db;
        internal bool Writable = true; // a new object is open for write until its transaction ends
        internal Handle H;
        internal DBObject? Owner;
        bool _erased;
        internal Dictionary<string, TypedValue[]> X = new Dictionary<string, TypedValue[]>();

        public Database Database => Db!;
        public Handle Handle => H;
        public ObjectId ObjectId => Db == null ? default : new ObjectId(this);
        public ObjectId OwnerId => Owner == null ? default : new ObjectId(Owner);
        public bool IsErased => _erased;
        public bool IsWriteEnabled => Writable;

        internal void W() { if (Db != null && !Writable) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.NotOpenForWrite, GetType().Name); }
        protected void Put<T>(ref T field, T value) { W(); field = value; }

        public void UpgradeOpen() { Db!.CheckLock(this); Writable = true; }
        public void Erase() { W(); _erased = true; }

        public ResultBuffer? XData
        {
            get => null;
            set
            {
                W();
                var v = value!.AsArray();
                var app = (string)v[0].Value;
                if (!Db!.RegApps.Has(app)) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.KeyNotFound, "regapp " + app);
                if (v.Length == 1) X.Remove(app); else X[app] = v;
            }
        }
        public ResultBuffer? GetXDataForApplication(string app) => X.TryGetValue(app, out var v) ? new ResultBuffer(v) : null;
        public RXClass GetRXClass() => new RXClass { DxfName = DxfName };
        internal virtual string DxfName => GetType().Name.ToUpperInvariant();
        public void Dispose() { }

        /// <summary>COPY: every field, lists and XData as copies.</summary>
        internal DBObject Clone()
        {
            var c = (DBObject)MemberwiseClone();
            foreach (var (f, v) in Fields(this)) f.SetValue(c, Detached(v));
            return c;
        }

        internal static IEnumerable<(FieldInfo Field, object? Value)> Fields(DBObject o)
        {
            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) yield return (f, f.GetValue(o));
        }

        internal static object? Detached(object? v) => v switch
        {
            Dictionary<string, TypedValue[]> d => new Dictionary<string, TypedValue[]>(d),
            List<Vertex> l => new List<Vertex>(l),
            List<ObjectId> l => new List<ObjectId>(l),
            _ => v,
        };
    }

    public struct Extents3d { public Point3d MinPoint { get; } public Point3d MaxPoint { get; } public Extents3d(Point3d a, Point3d b) { MinPoint = a; MaxPoint = b; } }

    public abstract class Entity : DBObject
    {
        string _layer = "0"; int _color = 256; bool _visible = true;
        public string Layer
        {
            get => _layer;
            set
            {
                W();
                if (Db != null && !Db.Layers.Has(value)) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.KeyNotFound, "layer " + value);
                _layer = value;
            }
        }
        public ObjectId LayerId => Db!.Layers[Layer];
        public int ColorIndex { get => _color; set => Put(ref _color, value); }
        public bool Visible { get => _visible; set => Put(ref _visible, value); }
        public void RecordGraphicsModified(bool on) => W();
        public virtual Extents3d GeometricExtents
        {
            get
            {
                var p = Points().ToList();
                if (p.Count == 0) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.InvalidInput);
                return new Extents3d(new Point3d(p.Min(q => q.X), p.Min(q => q.Y), 0), new Point3d(p.Max(q => q.X), p.Max(q => q.Y), 0));
            }
        }
        internal abstract IEnumerable<Point3d> Points();
        internal abstract void Shift(Vector3d v);
        public void TransformBy(Matrix3d m) { W(); Shift(m.Move); }
    }

    public sealed class Line : Entity
    {
        Point3d _a, _b;
        public Line(Point3d a, Point3d b) { _a = a; _b = b; }
        public Point3d StartPoint { get => _a; set => Put(ref _a, value); }
        public Point3d EndPoint { get => _b; set => Put(ref _b, value); }
        internal override IEnumerable<Point3d> Points() => new[] { _a, _b };
        internal override void Shift(Vector3d v) { _a += v; _b += v; }
    }

    public sealed class Circle : Entity
    {
        Point3d _c; public double Radius { get; }
        public Circle(Point3d c, Vector3d n, double r) { _c = c; Radius = r; }
        public Point3d Center => _c;
        internal override IEnumerable<Point3d> Points() => new[] { _c + new Vector3d(-Radius, -Radius, 0), _c + new Vector3d(Radius, Radius, 0) };
        internal override void Shift(Vector3d v) => _c += v;
    }

    public sealed class Arc : Entity
    {
        Point3d _c;
        public Arc(Point3d c, double r, double a, double b) { _c = c; Radius = r; StartAngle = a; EndAngle = b; }
        public Point3d Center => _c;
        public double Radius { get; } public double StartAngle { get; } public double EndAngle { get; }
        public Vector3d Normal => Vector3d.ZAxis;
        public Point3d StartPoint => At(StartAngle);
        public Point3d EndPoint => At(EndAngle);
        Point3d At(double t) => new Point3d(_c.X + Radius * Math.Cos(t), _c.Y + Radius * Math.Sin(t), 0);
        internal override IEnumerable<Point3d> Points() => new[] { StartPoint, EndPoint };
        internal override void Shift(Vector3d v) => _c += v;
    }

    internal struct Vertex { public double X, Y, Bulge, W0, W1; }

    public sealed class Polyline : Entity
    {
        readonly List<Vertex> _v = new List<Vertex>(); bool _closed;
        internal override string DxfName => "LWPOLYLINE";
        public bool Closed { get => _closed; set => Put(ref _closed, value); }
        public Vector3d Normal => Vector3d.ZAxis;
        public int NumberOfVertices => _v.Count;
        public void AddVertexAt(int i, Point2d p, double bulge, double w0, double w1) { W(); _v.Insert(i, new Vertex { X = p.X, Y = p.Y, Bulge = bulge, W0 = w0, W1 = w1 }); }
        public void RemoveVertexAt(int i) { W(); _v.RemoveAt(i); }
        public void SetPointAt(int i, Point2d p) { W(); var v = _v[i]; v.X = p.X; v.Y = p.Y; _v[i] = v; }
        public Point3d GetPoint3dAt(int i) => new Point3d(_v[i].X, _v[i].Y, 0);
        public Point2d GetPoint2dAt(int i) => new Point2d(_v[i].X, _v[i].Y);
        public double GetBulgeAt(int i) => _v[i].Bulge;
        public double GetStartWidthAt(int i) => _v[i].W0;
        public Point3d StartPoint => GetPoint3dAt(0);
        public Point3d EndPoint => GetPoint3dAt(_v.Count - 1);
        public double ConstantWidth { set { W(); for (int i = 0; i < _v.Count; i++) { var v = _v[i]; v.W0 = v.W1 = value; _v[i] = v; } } }
        internal override IEnumerable<Point3d> Points() => _v.Select(v => new Point3d(v.X, v.Y, 0));
        internal override void Shift(Vector3d d) { for (int i = 0; i < _v.Count; i++) { var v = _v[i]; v.X += d.X; v.Y += d.Y; _v[i] = v; } }
    }

    /// <summary>Old-style polylines, fitted curves and other objects the plugin must pass over: only there to be skipped.</summary>
    public sealed class Vertex2d : DBObject { public double Bulge => 0; }
    public sealed class Polyline2d : Entity, IEnumerable
    {
        public Poly2dType PolyType { get; internal set; } public bool Closed => false; public Vector3d Normal => Vector3d.ZAxis;
        public Point3d GetPointAtParameter(double t) => default;
        public IEnumerator GetEnumerator() => new ObjectId[0].GetEnumerator();
        internal override IEnumerable<Point3d> Points() => new[] { Point3d.Origin };
        internal override void Shift(Vector3d v) { }
    }
    public sealed class Polyline3d : Entity { internal override IEnumerable<Point3d> Points() => new[] { Point3d.Origin }; internal override void Shift(Vector3d v) { } }
    public sealed class Spline : Entity { internal override IEnumerable<Point3d> Points() => new[] { Point3d.Origin }; internal override void Shift(Vector3d v) { } }

    public class DBText : Entity
    {
        string _s = ""; double _h, _r; Point3d _p, _al; TextHorizontalMode _hm; TextVerticalMode _vm; ObjectId _st;
        internal override string DxfName => "TEXT";
        public string TextString { get => _s; set => Put(ref _s, value ?? throw new ArgumentNullException(nameof(value))); }
        public double Height { get => _h; set => Put(ref _h, value); }
        public double Rotation { get => _r; set => Put(ref _r, value); }
        public Point3d Position { get => _p; set => Put(ref _p, value); }
        public Point3d AlignmentPoint { get => _al; set { Put(ref _al, value); _p = value; } }
        public TextHorizontalMode HorizontalMode { get => _hm; set => Put(ref _hm, value); }
        public TextVerticalMode VerticalMode { get => _vm; set => Put(ref _vm, value); }
        public ObjectId TextStyleId { get => _st; set => Put(ref _st, value); }
        public void AdjustAlignment(Database db) => W();
        internal override IEnumerable<Point3d> Points() => new[] { _p };
        internal override void Shift(Vector3d v) { _p += v; _al += v; }
    }

    public sealed class AttributeDefinition : DBText
    {
        public AttributeDefinition(Point3d p, string value, string tag, string prompt, ObjectId style) { Position = p; TextString = value; Tag = tag; }
        public string Tag { get; }
        public bool Constant => false;
        public bool Invisible { get; set; }
        internal override string DxfName => "ATTDEF";
    }

    public sealed class AttributeReference : DBText
    {
        public string Tag { get; private set; } = "";
        public void SetAttributeFromBlock(AttributeDefinition ad, Matrix3d m) { Tag = ad.Tag; TextString = ad.TextString; Position = ad.Position + m.Move; Height = ad.Height; }
        internal override string DxfName => "ATTRIB";
    }

    public sealed class AttributeCollection : IEnumerable
    {
        readonly BlockReference _br;
        internal AttributeCollection(BlockReference br) { _br = br; }
        public ObjectId AppendAttribute(AttributeReference ar) { _br.W(); _br.Db!.Add(ar, _br); _br.AttIds.Add(ar.ObjectId); return ar.ObjectId; }
        public int Count => _br.AttIds.Count;
        public IEnumerator GetEnumerator() => _br.AttIds.Cast<object>().ToList().GetEnumerator();
    }

    public sealed class BlockReference : Entity
    {
        Point3d _p; double _r; Scale3d _s = new Scale3d(1); internal List<ObjectId> AttIds = new List<ObjectId>();
        public BlockReference(Point3d p, ObjectId def) { _p = p; BlockTableRecord = def; }
        internal override string DxfName => "INSERT";
        public ObjectId BlockTableRecord { get; }
        public ObjectId DynamicBlockTableRecord => BlockTableRecord;
        public Point3d Position { get => _p; set => Put(ref _p, value); }
        public double Rotation { get => _r; set => Put(ref _r, value); }
        public Scale3d ScaleFactors { get => _s; set => Put(ref _s, value); }
        public Matrix3d BlockTransform => Matrix3d.Displacement(_p - Point3d.Origin);
        public AttributeCollection AttributeCollection => new AttributeCollection(this);
        internal override IEnumerable<Point3d> Points() => new[] { _p };
        internal override void Shift(Vector3d v) { _p += v; foreach (var i in AttIds) ((AttributeReference)i.Object!).Shift(v); }
    }

    public abstract class SymbolTableRecord : DBObject { string _n = ""; public string Name { get => _n; set => Put(ref _n, value); } }
    public sealed class LayerTableRecord : SymbolTableRecord
    {
        Color _c = Color.FromColorIndex(ColorMethod.ByAci, 7); bool _off, _frozen, _locked;
        public Color Color { get => _c; set => Put(ref _c, value); }
        public bool IsOff { get => _off; set => Put(ref _off, value); }
        public bool IsFrozen { get => _frozen; set => Put(ref _frozen, value); }
        public bool IsLocked { get => _locked; set => Put(ref _locked, value); }
    }
    public sealed class RegAppTableRecord : SymbolTableRecord { }
    public sealed class TextStyleTableRecord : SymbolTableRecord { public string FileName { get; set; } = ""; }
    public sealed class BlockTableRecord : SymbolTableRecord, IEnumerable
    {
        public const string ModelSpace = "*Model_Space", PaperSpace = "*Paper_Space";
        internal List<ObjectId> Ids = new List<ObjectId>();
        public Point3d Origin { get; set; }
        public ObjectId AppendEntity(Entity e)
        {
            W();
            if (!Db!.Layers.Has(e.Layer)) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.KeyNotFound, "layer " + e.Layer);
            Db.Add(e, this);
            Ids.Add(e.ObjectId);
            if (this == Db.Model) Db.Undrawn.Add(e.ObjectId);
            Db.RaiseAppended(e);
            return e.ObjectId;
        }
        public IEnumerator GetEnumerator() => Ids.Where(i => !i.IsErased).Cast<object>().ToList().GetEnumerator();
    }

    public abstract class SymbolTable : DBObject, IEnumerable
    {
        internal List<ObjectId> Recs = new List<ObjectId>();
        ObjectId Find(string n) => Recs.FirstOrDefault(i => !i.IsErased && string.Equals(((SymbolTableRecord)i.Object!).Name, n, StringComparison.OrdinalIgnoreCase));
        public bool Has(string n) => !Find(n).IsNull;
        public ObjectId this[string n] { get { var i = Find(n); return i.IsNull ? throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.KeyNotFound, n) : i; } }
        public ObjectId Add(SymbolTableRecord r)
        {
            W();
            if (Has(r.Name)) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.DuplicateKey, r.Name);
            Db!.Add(r, this);
            Recs.Add(r.ObjectId);
            return r.ObjectId;
        }
        public IEnumerator GetEnumerator() => Recs.Where(i => !i.IsErased).Cast<object>().ToList().GetEnumerator();
    }
    public sealed class LayerTable : SymbolTable { }
    public sealed class BlockTable : SymbolTable { }
    public sealed class RegAppTable : SymbolTable { }
    public sealed class TextStyleTable : SymbolTable { }

    public class ObjectEventArgs : EventArgs { public DBObject DBObject { get; } internal ObjectEventArgs(DBObject o) { DBObject = o; } }
    public delegate void ObjectEventHandler(object sender, ObjectEventArgs e);
    public class DatabaseIOEventArgs : EventArgs { public string FileName { get; } internal DatabaseIOEventArgs(string f) { FileName = f; } }
    public delegate void DatabaseIOEventHandler(object sender, DatabaseIOEventArgs e);

    public class Transaction : IDisposable
    {
        internal readonly Database Db; readonly Dictionary<DBObject, List<(FieldInfo, object?)>> _before; bool _done;
        internal Transaction(Database db) { Db = db; _before = db.Snapshot(); db.Depth++; }
        public TransactionManager TransactionManager => Db.TransactionManager;

        public DBObject GetObject(ObjectId id, OpenMode mode, bool openErased = false)
        {
            if (id.IsNull) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.NullObjectId);
            var o = id.Object!;
            if (o.IsErased && !openErased) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.WasErased, o.GetType().Name + " " + o.Handle);
            if (mode == OpenMode.ForWrite) { Db.CheckLock(o); o.Writable = true; }
            return o;
        }
        public void AddNewlyCreatedDBObject(DBObject o, bool add) { if (o.Db == null) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.NotInDatabase); }
        public void Commit() { if (_done) return; _done = true; End(); }
        public void Dispose() { if (_done) return; _done = true; Db.Restore(_before); End(); }
        void End() { Db.Depth--; if (Db.Depth == 0) foreach (var o in Db.All) o.Writable = false; }
    }
    public sealed class OpenCloseTransaction : Transaction { internal OpenCloseTransaction(Database db) : base(db) { } }

    public sealed class TransactionManager
    {
        readonly Database _db;
        internal TransactionManager(Database db) { _db = db; }
        public Transaction StartTransaction() => new Transaction(_db);
        public OpenCloseTransaction StartOpenCloseTransaction() => new OpenCloseTransaction(_db);
        public void QueueForGraphicsFlush() { }
        public void FlushGraphics() { }
    }

    public sealed class Database
    {
        internal readonly List<DBObject> All = new List<DBObject>();
        internal int Depth;
        /// <summary>Added to model space and not selected since. ZWCAD never draws such an object once the command commits (the v0.38.2 "lines vanish" reports).</summary>
        internal readonly HashSet<ObjectId> Undrawn = new HashSet<ObjectId>();
        long _next = 0x20;
        internal readonly LayerTable Layers = new LayerTable();
        internal readonly BlockTable Blocks = new BlockTable();
        internal readonly RegAppTable RegApps = new RegAppTable();
        internal readonly TextStyleTable Styles = new TextStyleTable();
        internal readonly BlockTableRecord Model = new BlockTableRecord { Name = BlockTableRecord.ModelSpace }, Paper = new BlockTableRecord { Name = BlockTableRecord.PaperSpace };

        public Database(UnitsValue units)
        {
            Insunits = units;
            foreach (var t in new DBObject[] { Layers, Blocks, RegApps, Styles }) Add(t, null);
            Layers.Add(new LayerTableRecord { Name = "0" });
            Clayer = Layers["0"];
            Blocks.Add(Model); Blocks.Add(Paper);
            Textstyle = Styles.Add(new TextStyleTableRecord { Name = "Standard" });
            CurrentSpaceId = Model.ObjectId;
            TransactionManager = new TransactionManager(this);
            foreach (var o in All) o.Writable = false;
        }

        public TransactionManager TransactionManager { get; }
        public ObjectId LayerTableId => Layers.ObjectId;
        public ObjectId BlockTableId => Blocks.ObjectId;
        public ObjectId RegAppTableId => RegApps.ObjectId;
        public ObjectId TextStyleTableId => Styles.ObjectId;
        public ObjectId Textstyle { get; }
        public ObjectId Clayer { get; set; }
        public ObjectId CurrentSpaceId { get; set; }
        public UnitsValue Insunits { get; set; }
        public DwgVersion OriginalFileVersion => DwgVersion.Current;
        public event ObjectEventHandler? ObjectAppended;
        public event DatabaseIOEventHandler? SaveComplete;
        internal void RaiseAppended(DBObject o) => ObjectAppended?.Invoke(this, new ObjectEventArgs(o));

        public void SaveAs(string path, DwgVersion v) { System.IO.File.WriteAllText(path, "AC1032 fake"); SaveComplete?.Invoke(this, new DatabaseIOEventArgs(path)); }
        /// <summary>R12-style lines of the model space, enough for the server's drawing reader.</summary>
        public void DxfOut(string path, int precision, DwgVersion v)
        {
            var s = new System.Text.StringBuilder("0\nSECTION\n2\nENTITIES\n");
            foreach (var l in Model.Ids.Where(i => !i.IsErased).Select(i => i.Object).OfType<Line>())
                s.Append(FormattableString.Invariant($"0\nLINE\n8\n{l.Layer}\n10\n{l.StartPoint.X}\n20\n{l.StartPoint.Y}\n11\n{l.EndPoint.X}\n21\n{l.EndPoint.Y}\n"));
            System.IO.File.WriteAllText(path, s.Append("0\nENDSEC\n0\nEOF\n").ToString());
        }

        public bool TryGetObjectId(Handle h, out ObjectId id) { var o = All.FirstOrDefault(x => x.Handle.Value == h.Value); id = o == null ? default : new ObjectId(o); return o != null; }

        internal void Add(DBObject o, DBObject? owner) { o.Db = this; o.H = new Handle(_next++); o.Owner = owner; o.Writable = true; All.Add(o); }

        internal void CheckLock(DBObject o)
        {
            if (o is Entity e && ((LayerTableRecord)Layers[e.Layer].Object!).IsLocked) throw new ZwSoft.ZwCAD.Runtime.Exception(ErrorStatus.OnLockedLayer, e.Layer);
        }

        internal Dictionary<DBObject, List<(FieldInfo, object?)>> Snapshot() =>
            All.ToDictionary(o => o, o => DBObject.Fields(o).Select(f => (f.Field, DBObject.Detached(f.Value))).ToList());

        internal void Restore(Dictionary<DBObject, List<(FieldInfo, object?)>> s)
        {
            All.RemoveAll(o => !s.ContainsKey(o));
            foreach (var o in s) foreach (var (f, v) in o.Value) f.SetValue(o.Key, DBObject.Detached(v));
        }
    }
}

// A stand-in for the part of the ZWCAD .NET API the plugin uses, kept in memory. The plugin's own command sources are compiled against it, so a test can
// run AGV* commands with the answers a user would give. It is strict where ZWCAD is: writing without opening for write, opening an erased object or an
// object on a locked layer throws, and an uncommitted transaction leaves the drawing as it was.
using System;

namespace ZwSoft.ZwCAD.Runtime
{
    public enum ErrorStatus { OK, NotOpenForWrite, WasErased, OnLockedLayer, KeyNotFound, InvalidInput, UserBreak, NullObjectId, InvalidLayer, NotInDatabase, DuplicateKey }

    public class Exception : System.Exception
    {
        public ErrorStatus ErrorStatus { get; }
        public Exception(ErrorStatus s, string? what = null) : base("e" + s + (what == null ? "" : ": " + what)) { ErrorStatus = s; }
    }

    [Flags] public enum CommandFlags { Modal = 0, UsePickSet = 2, Session = 4 }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class CommandMethodAttribute : Attribute
    {
        public string GlobalName { get; }
        public CommandFlags Flags { get; }
        public CommandMethodAttribute(string name, CommandFlags flags = CommandFlags.Modal) { GlobalName = name; Flags = flags; }
    }

    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class CommandClassAttribute : Attribute { public CommandClassAttribute(Type t) { } }

    public sealed class RXClass { public string DxfName { get; internal set; } = ""; public string Name => DxfName; }
}

namespace ZwSoft.ZwCAD.Colors
{
    public enum ColorMethod { ByAci, ByLayer, ByColor }
    public sealed class Color
    {
        public short ColorIndex { get; private set; }
        public bool IsByAci { get; private set; }
        public static Color FromColorIndex(ColorMethod m, short i) => new Color { ColorIndex = i, IsByAci = m == ColorMethod.ByAci };
    }
}

namespace ZwSoft.ZwCAD.Geometry
{
    public struct Point2d { public double X { get; } public double Y { get; } public Point2d(double x, double y) { X = x; Y = y; } }

    public struct Point3d
    {
        public double X { get; } public double Y { get; } public double Z { get; }
        public Point3d(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Point3d Origin => new Point3d(0, 0, 0);
        public double DistanceTo(Point3d o) => Math.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y) + (Z - o.Z) * (Z - o.Z));
        public static Vector3d operator -(Point3d a, Point3d b) => new Vector3d(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point3d operator +(Point3d a, Vector3d b) => new Point3d(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public Point3d TransformBy(Matrix3d m) => this + m.Move;
    }

    public struct Vector3d
    {
        public double X { get; } public double Y { get; } public double Z { get; }
        public Vector3d(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Vector3d ZAxis => new Vector3d(0, 0, 1);
    }

    public struct Scale3d
    {
        public double X { get; } public double Y { get; } public double Z { get; }
        public Scale3d(double s) { X = Y = Z = s; }
        public Scale3d(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    /// <summary>Displacements only: the tests look at the drawing in an unrotated plan view.</summary>
    public struct Matrix3d
    {
        internal Vector3d Move;
        public static Matrix3d Displacement(Vector3d v) => new Matrix3d { Move = v };
        public static Matrix3d PlaneToWorld(Vector3d n) => default;
        public static Matrix3d Rotation(double a, Vector3d axis, Point3d at) => default;
        public Matrix3d Inverse() => new Matrix3d { Move = new Vector3d(-Move.X, -Move.Y, -Move.Z) };
        public static Matrix3d operator *(Matrix3d a, Matrix3d b) => new Matrix3d { Move = new Vector3d(a.Move.X + b.Move.X, a.Move.Y + b.Move.Y, a.Move.Z + b.Move.Z) };
    }
}

namespace ZwSoft.ZwCAD.GraphicsInterface
{
    using ZwSoft.ZwCAD.Geometry;
    public sealed class SubEntityTraits { public short Color { get; set; } }
    public sealed class WorldGeometry { public void Circle(Point3d c, double r, Vector3d n) { } }
    public sealed class WorldDraw { public SubEntityTraits SubEntityTraits { get; } = new SubEntityTraits(); public WorldGeometry Geometry { get; } = new WorldGeometry(); }
}

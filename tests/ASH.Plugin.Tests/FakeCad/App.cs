using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.EditorInput;

namespace ZwSoft.ZwCAD.ApplicationServices
{
    public class CommandEventArgs : EventArgs { public string GlobalCommandName { get; } internal CommandEventArgs(string n) { GlobalCommandName = n; } }
    public delegate void CommandEventHandler(object sender, CommandEventArgs e);
    public class DocumentCollectionEventArgs : EventArgs { public Document Document { get; } internal DocumentCollectionEventArgs(Document d) { Document = d; } }
    public delegate void DocumentCollectionEventHandler(object sender, DocumentCollectionEventArgs e);
    public class DocumentDestroyedEventArgs : EventArgs { }
    public delegate void DocumentDestroyedEventHandler(object sender, DocumentDestroyedEventArgs e);
    public sealed class DocumentLock : IDisposable { public void Dispose() { } }

    public sealed class Document
    {
        internal Document(string name, UnitsValue units) { Name = name; Database = new Database(units); Editor = new Editor(Database); }
        public string Name { get; internal set; }
        public Database Database { get; }
        public Editor Editor { get; }
        public TransactionManager TransactionManager => Database.TransactionManager;
        public DocumentLock LockDocument() => new DocumentLock();
        public void SendStringToExecute(string s, bool a, bool b, bool c) => throw new NotSupportedException("SendStringToExecute " + s);
        public event CommandEventHandler? CommandEnded, CommandCancelled, CommandFailed, CommandWillStart;
        internal void Raise(string what, string cmd) => (what switch { "start" => CommandWillStart, "end" => CommandEnded, "cancel" => CommandCancelled, _ => CommandFailed })?.Invoke(this, new CommandEventArgs(cmd));
    }

    public sealed class DocumentCollection : IEnumerable
    {
        internal readonly List<Document> Docs = new List<Document>();
        public Document? MdiActiveDocumentOrNull;
        public Document MdiActiveDocument { get => MdiActiveDocumentOrNull!; set => MdiActiveDocumentOrNull = value; }
        public IEnumerator GetEnumerator() => Docs.ToList().GetEnumerator();
        public event DocumentCollectionEventHandler? DocumentCreated, DocumentActivated, DocumentToBeDestroyed;
        public event DocumentDestroyedEventHandler? DocumentDestroyed;
        internal void Open(Document d) { Docs.Add(d); DocumentCreated?.Invoke(this, new DocumentCollectionEventArgs(d)); Activate(d); }
        internal void Activate(Document d) { MdiActiveDocument = d; DocumentActivated?.Invoke(this, new DocumentCollectionEventArgs(d)); }
        internal void Close(Document d)
        {
            DocumentToBeDestroyed?.Invoke(this, new DocumentCollectionEventArgs(d));
            Docs.Remove(d);
            if (MdiActiveDocumentOrNull == d) MdiActiveDocumentOrNull = Docs.LastOrDefault();
            DocumentDestroyed?.Invoke(this, new DocumentDestroyedEventArgs());
        }
    }

    public static class Application
    {
        public static DocumentCollection DocumentManager { get; private set; } = new DocumentCollection();
        public static event EventHandler? Idle;
        internal static string Running = "";
        /// <summary>The test's answer to a dialog the plugin shows; null = none expected.</summary>
        internal static Func<System.Windows.Forms.Form, System.Windows.Forms.DialogResult>? Dialog;
        internal static void Reset() { DocumentManager = new DocumentCollection(); Idle = null; Running = ""; Dialog = null; }
        internal static void RaiseIdle() => Idle?.Invoke(null!, EventArgs.Empty);

        public static System.Windows.Forms.DialogResult ShowModalDialog(System.Windows.Forms.Form f) =>
            Dialog?.Invoke(f) ?? throw new ScriptException("예상하지 못한 창: " + f);

        public static object GetSystemVariable(string name)
        {
            var d = DocumentManager.MdiActiveDocument;
            bool titled = Path.IsPathRooted(d.Name);
            return name switch
            {
                "CMDNAMES" => Running,
                "DWGTITLED" => (short)(titled ? 1 : 0),
                "DWGPREFIX" => titled ? Path.GetDirectoryName(d.Name) + Path.DirectorySeparatorChar : "",
                "DWGNAME" => Path.GetFileName(d.Name),
                "INSUNITS" => (short)d.Database.Insunits,
                "DBMOD" => (short)0,
                _ => throw new NotSupportedException("시스템 변수 " + name),
            };
        }
    }
}

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using ASH.Core.Input;
using ClosedXML.Excel;

namespace ASH.Plugin;

/// <summary>
/// Reads input.xlsx through Excel itself. Company document encryption (NASCA) encrypts the file when the user saves it, and only Excel is let through to
/// decrypt it, so ClosedXML sees noise. The cells are copied into an in-memory workbook that the normal reader parses, so the checks and error messages
/// are the same as for a plain file. Late bound (dynamic): no Office assemblies to ship, any installed Excel version works.
/// </summary>
internal static class ExcelCom
{
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    // Begin..End (one command): a hidden Excel and the files it opened stay up between Read and Apply, so a command that reads, edits, reads again and marks
    // starts Excel and decrypts the file once instead of every time. Commands run on ZWCAD's main thread only.
    static int _depth;
    static dynamic? _app;
    static int _appPid;
    static readonly System.Collections.Generic.Dictionary<string, object> _books = new(StringComparer.OrdinalIgnoreCase);
    static readonly System.Collections.Generic.Dictionary<string, Snapshot> _snaps = new(StringComparer.OrdinalIgnoreCase);
    static readonly System.Collections.Generic.HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the file is not a zip (an .xlsx starts with "PK\x03\x04"): company document encryption, which only Excel opens. A file that
    /// cannot be read here is left to the direct path (false), which reports the real error.</summary>
    public static bool Encrypted(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var b = new byte[4];
            return f.Read(b, 0, 4) == 4 && !(b[0] == 0x50 && b[1] == 0x4B && b[2] == 3 && b[3] == 4);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    /// <summary>Keeps the hidden Excel of the following Read/Apply calls until the matching <see cref="End"/>. Nested pairs share the outer one.</summary>
    public static void Begin() => _depth++;

    /// <summary><see cref="Begin"/> now, <see cref="End"/> on Dispose (`using var`).</summary>
    public static IDisposable Session() { Begin(); return new Ender(); }

    sealed class Ender : IDisposable { bool done; public void Dispose() { if (!done) { done = true; End(); } } }

    /// <summary>Saves (SaveKept) and closes what <see cref="Begin"/> kept once the outermost pair ends. Must run before anything else opens the file
    /// (AGVEXCEL hands it to the user's Excel next). Never throws.</summary>
    public static void End()
    {
        if (_depth == 0 || --_depth > 0) return;
        DeferSave = false; // also when this command never started Excel: the next command (AGVINPUT's save button) must save at once
        if (_app == null && _books.Count == 0) return; // this command never started Excel (a plain file): nothing to close, and no finalizer wait (see Settle)
        try { SaveKept(); } catch (Exception ex) { PluginLog.Write("ExcelCom: saving the kept workbook failed", ex); }
        _dirty.Clear();
        foreach (var b in _books.Values) try { ((dynamic)b).Close(false); } catch (COMException) { }
        try { _app?.Quit(); } catch (COMException) { }
        foreach (var o in new System.Collections.Generic.List<object?>(_books.Values) { _app })
            try { if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); } catch (ArgumentException) { }
        _books.Clear(); _snaps.Clear(); _app = null;
        Settle();
        if (_appPid != 0) KillIfStillThere(_appPid);
        _appPid = 0;
    }

    /// <summary>Cell values of every sheet. If Excel already has the file open (the usual case: the user is still editing it) that copy is read, unsaved edits
    /// included, and <paramref name="note"/> says so; otherwise the file is opened read-only in a hidden Excel that is closed afterwards.</summary>
    public static XLWorkbook Read(string path, out string note)
    {
        string said = "";
        var full = Path.GetFullPath(path);
        // inside Begin..End, a second read of the kept file with no Apply in between (AGVEXCEL's catalog check, then its marks) reuses the first one's values
        if (_depth > 0 && _snaps.TryGetValue(full, out var kept)) { note = ""; return Build(kept); }
        var snap = With(path, readOnly: true, (wb, open) =>
        {
            if (open && !(bool)wb.Saved) said = "Excel에서 저장하지 않은 변경까지 포함해 읽었습니다.";
            return Take(wb);
        });
        if (_depth > 0 && _books.ContainsKey(full)) _snaps[full] = snap; // only the hidden copy this command keeps: the user's own Excel may change meanwhile
        note = said;
        return Build(snap);
    }

    /// <summary>Makes <paramref name="edits"/> (ExcelTemplate.Update's log, made on what <see cref="Read"/> returned) to the file through Excel and saves it,
    /// so the document encryption stays on. A copy the user has open in Excel is edited and saved in place (they see the changes); otherwise a hidden Excel does it.</summary>
    public static void Apply(string path, System.Collections.Generic.IReadOnlyList<ExcelEdit> edits) => With(path, readOnly: false, (wb, open) =>
    {
        _snaps.Remove(Path.GetFullPath(path)); // the file changes: the next read asks Excel again
        // every call crosses into Excel's process: no repaint, events or recalculation per edit (the user's open window repaints once at the end)
        dynamic app = wb.Application;
        bool screen = true, events = true; object? calc = null;
        try { screen = app.ScreenUpdating; events = app.EnableEvents; calc = app.Calculation; app.ScreenUpdating = false; app.EnableEvents = false; app.Calculation = -4135; } // xlCalculationManual
        catch (COMException) { }
        try { Edit(wb, edits); }
        finally
        {
            try { if (calc != null) app.Calculation = calc; app.EnableEvents = events; app.ScreenUpdating = screen; } catch (COMException) { }
        }
        // the copy this command keeps (Begin..End) is saved once, by SaveKept or End: AGVEXCEL's update and its marks each saved the encrypted file (seconds each)
        if (DeferSave && _depth > 0 && _books.ContainsKey(Path.GetFullPath(path))) _dirty.Add(Path.GetFullPath(path));
        else wb.Save();
        return 0;
    });

    /// <summary>AGVEXCEL only, between its Begin and End: Apply on the kept copy does not save; the command calls SaveKept once at the end. Every other
    /// caller (AGVINPUT's save button, AGVMODEL's marks) saves at once, so what the window or the message says was saved is on disk.</summary>
    public static bool DeferSave;

    /// <summary>Saves what Apply changed in the copies this command keeps. Throws like a save does; End also saves what is left, without throwing.</summary>
    public static void SaveKept()
    {
        foreach (var f in new System.Collections.Generic.List<string>(_dirty))
            if (_books.TryGetValue(f, out var b)) { using (PluginLog.Time("Excel 저장")) ((dynamic)b).Save(); _dirty.Remove(f); }
    }

    static object Cell(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var num) ? num : (object)v;

    static void Edit(dynamic wb, System.Collections.Generic.IReadOnlyList<ExcelEdit> edits)
    {
        for (int i = 0; i < edits.Count; i++)
        {
            var e = edits[i];
            if (e is AddSheetEdit ase) { dynamic last = wb.Worksheets[wb.Worksheets.Count]; dynamic ws = wb.Worksheets.Add(Type.Missing, last); ws.Name = e.Sheet; if (ase.Hidden) ws.Visible = 0; continue; }
            dynamic sheet = wb.Worksheets[e.Sheet];
            switch (e)
            {
                case DeleteColumnEdit d: sheet.Columns[d.Col].Delete(); break;
                case DeleteSheetEdit:
                    // no "delete this sheet?" prompt: the user's own Excel may be the one doing it
                    dynamic xl = wb.Application; bool alerts = xl.DisplayAlerts;
                    xl.DisplayAlerts = false;
                    try { sheet.Delete(); } finally { xl.DisplayAlerts = alerts; }
                    break;
                case GroupColumnsEdit g:
                    // OutlineLevel 1 = not grouped: a run grouped already (an earlier update) would only get another level
                    bool grouped = false;
                    for (int k = g.FirstCol; k <= g.LastCol && !grouped; k++) grouped = (int)sheet.Columns[k].OutlineLevel > 1;
                    if (grouped) break;
                    dynamic cols = sheet.Range[sheet.Columns[g.FirstCol], sheet.Columns[g.LastCol]];
                    cols.EntireColumn.Group();
                    // collapsed: the summary column is the one right of the group (Excel's default)
                    try { sheet.Columns[g.LastCol + 1].ShowDetail = false; } catch (COMException) { cols.EntireColumn.Hidden = true; }
                    break;
                case CellEdit c:
                    // a run of edits on the next cells of the same row (an appended row) goes in one Range.Value2
                    int n = 1;
                    while (i + n < edits.Count && edits[i + n] is CellEdit x && x.Sheet == c.Sheet && x.Row == c.Row && x.Col == c.Col + n) n++;
                    if (n == 1) { sheet.Cells[c.Row, c.Col].Value2 = Cell(c.Value); break; }
                    var row = new object[1, n];
                    for (int k = 0; k < n; k++) row[0, k] = Cell(((CellEdit)edits[i + k]).Value);
                    sheet.Range[sheet.Cells[c.Row, c.Col], sheet.Cells[c.Row, c.Col + n - 1]].Value2 = row;
                    i += n - 1;
                    break;
                case FormulaEdit f: sheet.Range[sheet.Cells[f.FirstRow, f.Col], sheet.Cells[f.LastRow, f.Col]].FormulaR1C1 = f.FormulaR1C1; break;
                case FillEdit fe: // Interior.Color is BGR
                    sheet.Range[sheet.Cells[fe.FirstRow, fe.Col], sheet.Cells[fe.LastRow, fe.Col]].Interior.Color = ((fe.Rgb & 0xFF) << 16) | (fe.Rgb & 0xFF00) | (fe.Rgb >> 16);
                    break;
                case AlignEdit a: sheet.Range[sheet.Columns[a.FirstCol], sheet.Columns[a.LastCol]].HorizontalAlignment = -4108; break; // xlCenter
                case ListEdit l:
                    dynamic v = sheet.Range[sheet.Cells[l.FirstRow, l.Col], sheet.Cells[l.LastRow, l.Col]].Validation;
                    v.Delete();
                    if (l.Formula.Length == 0) break; // no drop-down
                    v.Add(3, l.Warn ? 2 : 1, 1, l.Formula); // xlValidateList, xlValidAlertWarning/Stop, xlBetween
                    v.IgnoreBlank = true; v.InCellDropdown = true; v.ShowError = true; v.ErrorTitle = l.Title; v.ErrorMessage = l.Message;
                    break;
                case ClearMarksEdit:
                    // Excel does its own search: a copy read through Excel carries no comments. Newest first, as deleting shifts the index.
                    for (int k = (int)sheet.Comments.Count; k >= 1; k--)
                    {
                        dynamic cm = sheet.Comments.Item(k);
                        if (ExcelMarks.IsOwn((string)cm.Text())) { cm.Parent.Interior.ColorIndex = -4142; cm.Delete(); } // xlColorIndexNone
                    }
                    break;
                case MarkEdit m:
                    dynamic cell = sheet.Cells[m.Row, m.Col];
                    cell.Interior.Color = ((m.Rgb & 0xFF) << 16) | (m.Rgb & 0xFF00) | (m.Rgb >> 16);
                    if (cell.Comment == null) cell.AddComment(m.Text); // the user's own comment stays
                    break;
            }
        }
    }

    /// <summary>Runs <paramref name="work"/> on the workbook: the copy a running Excel has open (open = true), else the file opened in a hidden Excel that is
    /// closed afterwards, unsaved.</summary>
    static T With<T>(string path, bool readOnly, Func<dynamic, bool, T> work)
    {
        var full = Path.GetFullPath(path);
        dynamic? running = null, app = null, wb = null;
        bool ownApp = false, ownBook = false;
        int pid = 0;
        try
        {
            // the file this command already opened in the kept hidden Excel: straight to it (asking the running Excel below could hand back that same Excel)
            if (_depth > 0 && _books.TryGetValue(full, out var already)) return work((dynamic)already, false);
            try { running = Marshal.GetActiveObject("Excel.Application"); } catch (COMException) { running = null; }
            // the kept hidden Excel may be the one the system lists as running: it is not the user's, and releasing it below would cut it off for the rest of the command
            if (running != null && _app != null && ReferenceEquals((object)running, (object)_app)) running = null;
            if (running != null)
                foreach (dynamic b in running.Workbooks)
                {
                    string name = b.FullName;
                    if (string.Equals(name, full, StringComparison.OrdinalIgnoreCase)) { wb = b; app = running; break; }
                }
            if (wb == null && _depth > 0)
            {
                // inside Begin..End: the kept hidden Excel and its copy of the file (opened for writing, so Read and Apply share it); End closes them
                var sw = Stopwatch.StartNew();
                if (!_books.TryGetValue(full, out var kept))
                {
                    if (_app == null) _app = NewHidden(out _appPid);
                    _books[full] = kept = _app!.Workbooks.Open(full, 0, false);
                    PluginLog.Write($"ExcelCom: {Path.GetFileName(full)} opened in {sw.ElapsedMilliseconds} ms (kept for this command)");
                }
                return work((dynamic)kept, false);
            }
            if (wb == null)
            {
                app = NewHidden(out pid); ownApp = true;
                wb = app.Workbooks.Open(full, 0, readOnly); ownBook = true; // UpdateLinks 0
            }
            return work(wb, !ownBook);
        }
        finally
        {
            try { if (ownBook && wb != null) wb.Close(false); } catch (COMException) { }
            try { if (ownApp && app != null) app.Quit(); } catch (COMException) { }
            foreach (object? o in new object?[] { wb, app, running })
                try { if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); } catch (ArgumentException) { }
            wb = null; app = null; running = null;
            Settle(); // the sheet and range wrappers made while working still hold Excel
            // a read leaves nothing to wait for: the hidden Excel is ended in the background, the command goes on
            if (pid != 0) { if (readOnly) { var p = pid; System.Threading.Tasks.Task.Run(() => KillIfStillThere(p)); } else KillIfStillThere(pid); }
        }
    }

    /// <summary>Queues the COM wrappers still holding Excel for the finalizer, without waiting for it. Waiting does not work in ZWCAD: the wrappers belong to
    /// this (main) thread, so their release waits for it. GC.WaitForPendingFinalizers here hung AGVEXCEL for good (v0.38.6), and a 3 s capped wait on another
    /// thread always used up its 3 s (v0.38.7, "finalizer wait gave up after 3005 ms" on every Excel read). Excel left running is ended by KillIfStillThere.</summary>
    static void Settle() => GC.Collect();

    static dynamic NewHidden(out int pid)
    {
        var type = Type.GetTypeFromProgID("Excel.Application") ?? throw new InvalidOperationException("Excel이 설치되어 있지 않습니다(Excel.Application을 찾을 수 없음).");
        dynamic app = Activator.CreateInstance(type)!;
        app.Visible = false; app.DisplayAlerts = false; app.AskToUpdateLinks = false;
        try { GetWindowThreadProcessId(new IntPtr((int)app.Hwnd), out var p); pid = (int)p; } catch (Exception e) { pid = 0; PluginLog.Write("ExcelCom: no Excel process id", e); } // to make sure it is gone afterwards
        return app;
    }

    // what one read took from Excel: each sheet's name, the top-left of its used range and its values (one COM call per sheet)
    sealed class Snapshot
    {
        public readonly System.Collections.Generic.List<(string Name, int Top, int Left, object? Values)> Sheets = new();
    }

    static Snapshot Take(dynamic wb)
    {
        var snap = new Snapshot();
        foreach (dynamic sheet in wb.Worksheets)
        {
            dynamic used = sheet.UsedRange;
            snap.Sheets.Add(((string)sheet.Name, (int)used.Row, (int)used.Column, (object?)used.Value2));
        }
        return snap;
    }

    static XLWorkbook Build(Snapshot snap)
    {
        var result = ExcelReader.NewWorkbook();
        foreach (var (name, top, left, values) in snap.Sheets)
        {
            var ws = result.AddWorksheet(name);
            if (values is object[,] cells)
            {
                int r0 = cells.GetLowerBound(0), c0 = cells.GetLowerBound(1);
                for (int r = 0; r < cells.GetLength(0); r++)
                    for (int c = 0; c < cells.GetLength(1); c++)
                    {
                        var v = cells[r0 + r, c0 + c];
                        // an empty cell is not made at all: a used range stretched by formatting held thousands, and making each cost seconds per read
                        if (v == null || v is string e && e.Length == 0) continue;
                        Put(ws.Cell(top + r, left + c), v);
                    }
            }
            else if (values != null) Put(ws.Cell(top, left), values);
        }
        return result;
    }

    // Excel that was started here must not stay behind as an invisible process, whatever state Quit left it in
    static void KillIfStillThere(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            if (!proc.WaitForExit(3000) && string.Equals(proc.ProcessName, "EXCEL", StringComparison.OrdinalIgnoreCase))
            {
                proc.Kill();
                PluginLog.Write("ExcelCom: Excel (pid " + pid + ") did not exit after Quit, ended it");
            }
        }
        catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
    }

    static void Put(IXLCell cell, object? v)
    {
        switch (v)
        {
            case null: return;
            case double d: cell.Value = d; return;
            case bool b: cell.Value = b ? "TRUE" : "FALSE"; return;
            case string s: if (s.Length > 0) cell.Value = s; return;
            case int e: cell.Value = ErrorText(e); return; // Value2 gives a cell error as its numeric code
            default: cell.Value = Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""; return;
        }
    }

    static string ErrorText(int code)
    {
        switch (code)
        {
            case -2146826281: return "#DIV/0!";
            case -2146826246: return "#N/A";
            case -2146826259: return "#NAME?";
            case -2146826288: return "#NULL!";
            case -2146826252: return "#NUM!";
            case -2146826265: return "#REF!";
            case -2146826273: return "#VALUE!";
            default: return "#ERROR(" + code.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }
}

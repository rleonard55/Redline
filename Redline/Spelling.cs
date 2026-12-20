using System.Runtime.InteropServices.ComTypes;
namespace Redline;

sealed class Spelling : IDisposable
{
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Factory
    {
        IEnumString Languages { get; }
        [return: MarshalAs(UnmanagedType.Bool)] bool Supports([MarshalAs(UnmanagedType.LPWStr)] string tag);
        Checker Open([MarshalAs(UnmanagedType.LPWStr)] string tag);
    }
    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Checker
    {
        string Tag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
        Errors Check([MarshalAs(UnmanagedType.LPWStr)] string value);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string value);
    }
    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Errors { [PreserveSig] int Next(out Mistake? error); }
    [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Mistake
    {
        uint Offset { get; }
        uint Count { get; }
        int Action { get; }
        string Correction { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
    }
    static Factory Create() => (Factory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"), true)!)!;
    static string[] Strings(IEnumString values, int limit)
    {
        try
        {
            var a = new string[1];
            List<string> items = [];
            while (items.Count < limit && values.Next(1, a, 0) == 0) items.Add(a[0]);
            return items.ToArray();
        }
        finally { Marshal.ReleaseComObject(values); }
    }
    public static string[] Languages()
    {
        var f = Create();
        try { return Strings(f.Languages, 256); }
        finally { Marshal.ReleaseComObject(f); }
    }
    readonly object sync = new();
    Checker? checker;
    string? tag;
    bool disposed;

    void Release()
    {
        if (checker != null) Marshal.ReleaseComObject(checker);
        checker = null;
        tag = null;
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            Release();
        }
    }

    public Finding[] Check(string text, string language, CancellationToken ct = default)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ct.ThrowIfCancellationRequested();
            if (tag != language || checker == null)
            {
                Release();
                var factory = Create();
                try
                {
                    if (!factory.Supports(language)) throw new NotSupportedException();
                    checker = factory.Open(language);
                    tag = language;
                }
                finally { Marshal.ReleaseComObject(factory); }
            }
            try { return Evaluate(checker, text, ct); }
            catch (COMException) { Release(); throw; }
        }
    }

    static Finding[] Evaluate(Checker checker, string text, CancellationToken ct)
    {
        Errors? errors = null;
        try
        {
            errors = checker.Check(text);
            List<Finding> result = [];
            for (int i = 0; i < 64; i++)
            {
                ct.ThrowIfCancellationRequested();
                int code = errors.Next(out var e);
                Marshal.ThrowExceptionForHR(code);
                if (e == null) break;
                try
                {
                    int start = checked((int)e.Offset), length = checked((int)e.Count);
                    if (start < 0 || length < 1 || length > text.Length - start) continue;
                    var word = text.Substring(start, length);
                    if (Safety.Protected(word)) continue;
                    string[] choices = e.Action switch { 3 => [""], 2 => [e.Correction], _ => Strings(checker.Suggest(word), 6) };
                    if (e.Action == 3 && start > 0 && text[start - 1] == ' ') { start--; length++; }
                    result.Add(new(start, length, Kind.Spelling, e.Action == 3 ? "Spelling:RepeatedWord" : "Spelling:Misspelling",
                        e.Action == 3 ? "Repeated word" : "Check spelling", choices));
                }
                finally { Marshal.ReleaseComObject(e); }
            }
            return result.ToArray();
        }
        finally
        {
            if (errors != null) Marshal.ReleaseComObject(errors);
        }
    }
}


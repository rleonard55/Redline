using System.Security.Cryptography;
namespace Redline;

static class Bundles
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    public static string Folder() => Path.Combine(Profile.Home, "models", "gector-v1");
    public static string Active()
    {
        string path = Folder();
        string embedded = Path.Combine(AppContext.BaseDirectory, "gector-v1");
        return !File.Exists(Path.Combine(path, "model.int8.onnx")) && Directory.Exists(embedded) ? embedded : path;
    }
    public static bool Available() => File.Exists(Path.Combine(Active(), "model.int8.onnx"));
    static IEnumerable<(string File, string Hash)> Files()
    {
        using var reader = new StreamReader(typeof(Bundles).Assembly.GetManifestResourceStream("Redline.bundle.txt")!);
        while (reader.ReadLine() is string line) if (line.Length > 66) yield return (line[66..], line[..64]);
    }
    public static void Check(string folder)
    {
        foreach (var (file, hash) in Files())
        {
            using var stream = File.OpenRead(Path.Combine(folder, file));
            if (file == "model.int8.onnx" && stream.Length != 109339023 ||
               Convert.ToHexStringLower(SHA256.HashData(stream)) != hash) throw new InvalidDataException();
        }
    }
    public static void Remove()
    {
        foreach (var (file, _) in Files()) File.Delete(Path.Combine(Folder(), file));
    }
    public static async Task Download(CancellationToken ct)
    {
        string repo = "zazzn/og-gector-bert-en/resolve/fbf135d47616fa5063d59b50040d3928aa841646";
        string dir = Directory.CreateDirectory(Folder()).FullName;
        foreach (var (file, hash) in Files().Reverse())
            await Fetch(new Uri($"https://huggingface.co/{repo}/{file}"), Path.Combine(dir, file), hash,
                file == "model.int8.onnx" ? 109339023 : 5000000, ct).ConfigureAwait(false);
    }
    internal static async Task Fetch(Uri uri, string path, string hash, long limit, CancellationToken ct)
    {
        string tmp = path + "." + Guid.NewGuid() + ".part";
        try
        {
            using var source = await Http.GetStreamAsync(uri, ct);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var bytes = new byte[65536];
                while (await source.ReadAsync(bytes, ct) is int n && n != 0)
                {
                    if (output.Length + n > limit) throw new InvalidDataException();
                    sha.AppendData(bytes, 0, n);
                    await output.WriteAsync(bytes.AsMemory(0, n), ct);
                }
            }
            if (!string.Equals(Convert.ToHexString(sha.GetHashAndReset()), hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            File.Move(tmp, path, true);
        }
        finally { File.Delete(tmp); }
    }
}

sealed class Worker(string mode, string folder = "", int idleMs = 120000, int awayMs = 30000) : IDisposable
{
    readonly SemaphoreSlim gate = new(1, 1);
    System.Threading.Timer? idle;
    Process? child;
    readonly object sync = new();
    bool disposed;
    long? awaySince;
    long lastReply;
    internal int? Pid { get { lock (sync) return child?.Id; } }
    internal string Memory()
    {
        lock (sync)
        {
            if (child == null) return "off";
            try
            {
                child.Refresh();
                return child.HasExited ? "off" : $"{child.WorkingSet64 >> 20} MiB";
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            { return "unavailable"; }
        }
    }
    internal void SetEditorPresent(bool present)
    {
        lock (sync)
        {
            if (present == (awaySince == null)) return;
            awaySince = present ? null : Environment.TickCount64;
            // A null timer means no worker or a request in flight. Never interrupt a reply.
            if (idle != null) ScheduleExit();
        }
    }
    void ScheduleExit()
    {
        long deadline = lastReply + idleMs;
        if (awaySince is long left) deadline = Math.Min(deadline, left + awayMs);
        idle?.Dispose();
        System.Threading.Timer? handle = null;
        handle = new(_ => { lock (sync) if (handle == idle) Stop(); }, null,
            (int)Math.Clamp(deadline - Environment.TickCount64, 0, idleMs), Timeout.Infinite);
        idle = handle;
    }
    public async Task<string> Ask(string text, CancellationToken token)
    {
        if (text.Length > Snapshot.Limit) throw new InvalidDataException();
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Process p;
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                idle?.Dispose(); idle = null;
                token.ThrowIfCancellationRequested();
                if (child is null || child.HasExited)
                {
                    child?.Dispose();
                    string exe = Path.Combine(AppContext.BaseDirectory, mode == "rules" ? "redline-rules.exe" : "Redline.exe");
                    var start = new ProcessStartInfo(exe)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        StandardInputEncoding = new UTF8Encoding(false),
                        StandardOutputEncoding = Encoding.UTF8
                    };
                    if (mode != "rules") { start.ArgumentList.Add("--" + mode); start.ArgumentList.Add(folder.Length == 0 ? Bundles.Active() : folder); }
                    child = Process.Start(start) ?? throw new IOException();
                }
                p = child;
            }
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(text).AsMemory(), deadline.Token).ConfigureAwait(false);
            string reply = await p.StandardOutput.ReadLineAsync(deadline.Token).ConfigureAwait(false) ?? throw new IOException();
            if (reply.Length > 128000) throw new InvalidDataException();
            lock (sync)
            {
                if (!disposed && child == p)
                {
                    lastReply = Environment.TickCount64;
                    ScheduleExit();
                }
            }
            return reply;
        }
        catch { Stop(); throw; }
        finally { gate.Release(); }
    }
    public void Stop()
    {
        lock (sync)
        {
            idle?.Dispose(); idle = null;
            if (child == null) return;
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { child.StandardInput.Close(); }
            finally { child.Dispose(); child = null; }
        }
    }
    public void Dispose() { lock (sync) { disposed = true; Stop(); } }

    public static async Task<int> Serve(string mode, string root)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        using var engine = new Gector(root);
        while (await input.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(3)) is string line)
        {
            if (line.Length > 20000 || JsonSerializer.Deserialize<string>(line) is not { Length: > 0 and <= Snapshot.Limit } text) return 1;
            await output.WriteLineAsync(JsonSerializer.Serialize(engine.Check(text)));
        }
        return 0;
    }
}

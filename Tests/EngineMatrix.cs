using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Redline;

internal static class EngineMatrix
{
    private record Case(string Id, string Category, string Length, bool Targeted, string Text, Expectation[] Expected, string[]? Protected);
    private record Expectation(string Find, string[] Replacements, string? Note);
    private record Metric(double HostPrivateMiB, double HostWorkingMiB, double HostCpuMs, int HostHandles, int Workers,
        double WorkerPrivateMiB, double WorkerWorkingMiB, double WorkerCpuMs);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly FieldInfo Rules = typeof(Analysis).GetField("rules", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo Grammar = typeof(Analysis).GetField("grammar", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static double MiB(long bytes) => Math.Round(bytes / 1048576d, 2);
    private static Metric Sample(Analysis analysis)
    {
        using var self = Process.GetCurrentProcess();
        int count = 0;
        long priv = 0, resident = 0;
        double cpu = 0;
        foreach (var field in new[] { Rules, Grammar })
        {
            if (((Worker)field.GetValue(analysis)!).Pid is not int pid) continue;
            try
            {
                using var worker = Process.GetProcessById(pid);
                if (worker.HasExited) continue;
                priv += worker.PrivateMemorySize64;
                resident += worker.WorkingSet64;
                cpu += worker.TotalProcessorTime.TotalMilliseconds;
                count++;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }
        return new(MiB(self.PrivateMemorySize64), MiB(self.WorkingSet64), self.TotalProcessorTime.TotalMilliseconds,
            self.HandleCount, count, MiB(priv), MiB(resident), cpu);
    }

    internal static async Task<int> Run(string corpus, string output, int mode, int count, int cooldown)
    {
        if (mode is < 0 or > 7 || count is < 1 or > 100 || cooldown is < 0 or > 140) return 2;
        var rows = JsonSerializer.Deserialize<Case[]>(await File.ReadAllTextAsync(corpus), Json);
        if (rows?.Length != 100 || rows.Select(c => c.Id).Distinct().Count() != 100 ||
            rows.Count(c => c.Targeted) != 30 ||
            rows.Count(c => c.Category == "routine") != 40 || rows.Count(c => c.Category == "contextual") != 30 ||
            rows.Count(c => c.Category == "clean") != 30) throw new InvalidDataException("Corpus counts do not match spec");
        foreach (var c in rows)
        {
            if (c.Text.Length == 0 || c.Text.Length > Snapshot.Limit || c.Text.IndexOfAny(['\r','\n']) >= 0 ||
                (c.Category == "clean") != (c.Expected.Length == 0) ||
                c.Expected.Any(x => x.Find.Length == 0 || x.Replacements.Length == 0 ||
                    c.Text.IndexOf(x.Find, StringComparison.Ordinal) < 0 ||
                    c.Text.IndexOf(x.Find, StringComparison.Ordinal) != c.Text.LastIndexOf(x.Find, StringComparison.Ordinal)) ||
                (c.Protected ?? []).Any(t => t.Length == 0 || !c.Text.Contains(t, StringComparison.Ordinal)))
                throw new InvalidDataException($"Invalid fixture {c.Id}");
        }
        var preferences = new Preferences { Writing = new()
        {
            Spelling = (mode & 1) != 0, Grammar = (mode & 2) != 0, AiGrammar = (mode & 4) != 0,
            StyleSuggestions = true
        }};
        if (preferences.Writing.AiGrammar) Bundles.Check(Bundles.Active());
        using var analysis = new Analysis();
        using var writer = new StreamWriter(output) { AutoFlush = true };
        void Write(object o) => writer.WriteLine(JsonSerializer.Serialize(o, Json));
        int errors = 0;
        Write(new { phase = "start", mode, expectedCount = count, version = typeof(Analysis).Assembly.GetName().Version?.ToString(),
            baseline = Sample(analysis), modeNote = "Live Analysis pipeline; no foreground WPF overlay or user text" });
        // Fixed seed makes the matched passage order identical across configurations.
        var rand = new Random(2719);
        foreach (var c in rows.OrderBy(c => c.Id, StringComparer.Ordinal).OrderBy(_ => rand.Next()).Take(count))
        {
            Finding[] findings = [];
            string warning = "";
            long? firstUs = null;
            int publishes = 0;
            double peak = 0;
            var clock = Stopwatch.StartNew();
            using var token = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var run = analysis.Run(new Snapshot(c.Id, 0, "Synthetic", c.Text, c.Text.Length, 0),
                preferences, [], [], [], (items, status) =>
                {
                    publishes++;
                    if (items.Length != 0) firstUs ??= clock.ElapsedTicks * 1000000 / Stopwatch.Frequency;
                    findings = items;
                    warning = status;
                }, false, token.Token);
            while (!run.IsCompleted)
            {
                var m = Sample(analysis);
                peak = Math.Max(peak, m.HostPrivateMiB + m.WorkerPrivateMiB);
                await Task.WhenAny(run, Task.Delay(35));
            }
            try { await run; }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException)
            { warning = e.GetType().Name; }
            var elapsed = clock.Elapsed.TotalMilliseconds;
            var end = Sample(analysis);
            peak = Math.Max(peak, end.HostPrivateMiB + end.WorkerPrivateMiB);
            if (warning.Length != 0 || mode == 0 && (findings.Length != 0 || end.Workers != 0)) errors++;
            var scored = c.Expected.Select(x => {
                int at = c.Text.IndexOf(x.Find, StringComparison.Ordinal);
                var variants = x.Replacements.Select(v => c.Text[..at] + v + c.Text[(at + x.Find.Length)..]).ToHashSet(StringComparer.Ordinal);
                bool Correct(Finding f, string replacement) => variants.Contains(c.Text[..f.Start] + replacement + c.Text[f.End..]);
                return new { find = x.Find,
                    top1 = findings.Any(f => f.Choices.Length > 0 && Correct(f, f.Choices[0])),
                    any = findings.Any(f => f.Choices.Any(v => Correct(f, v))) };
            }).ToArray();
            var protectedTouches = (c.Protected ?? []).SelectMany(t => {
                var spans = new List<object>();
                for (int start = 0, at; (at = c.Text.IndexOf(t, start, StringComparison.Ordinal)) >= 0; start = at + t.Length)
                    if (findings.Any(f => f.Start < at + t.Length && at < f.End)) spans.Add(new { token = t, at });
                return spans;
            }).ToArray();
            Write(new { phase = "case", mode, c.Id, c.Category, c.Length, c.Targeted, elapsedMs = elapsed,
                firstSuggestionMs = firstUs / 1000d, publishes, warning, protectedTouches,
                expected = scored, suggestions = findings, metrics = end, sampledPeakTotalPrivateMiB = peak });
        }
        Write(new { phase = "active-end", mode, errors, metrics = Sample(analysis) });
        if (cooldown > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(cooldown));
            var end = Sample(analysis);
            Write(new { phase = "cooldown", mode, cooldownSeconds = cooldown, metrics = end });
            if (cooldown >= 125 && end.Workers > 0) errors++;
        }
        Console.WriteLine($"Matrix mode {mode}: {count} passages; errors={errors}");
        return errors == 0 ? 0 : 1;
    }
}

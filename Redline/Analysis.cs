namespace Redline;

sealed class Analysis : IDisposable
{
    readonly Spelling spelling = new();
    readonly Worker rules = new("rules");
    readonly Worker grammar = new("grammar");
    readonly SemaphoreSlim serial = new(1);
    readonly Dictionary<string, Finding[]> cache = new();
    string last = "";
    int epoch;
    public int Cached => cache.Count;
    public string WorkerMemory() => $"Harper {rules.Memory()} · AI grammar {grammar.Memory()}";
    public void SetEditorPresent(bool present)
    {
        rules.SetEditorPresent(present);
        grammar.SetEditorPresent(present);
    }
    public void Clear()
    {
        Interlocked.Increment(ref epoch);
        lock (cache) cache.Clear();
    }
    public void Stop() { Clear(); rules.Stop(); grammar.Stop(); }
    public void Dispose() { rules.Dispose(); grammar.Dispose(); spelling.Dispose(); }
    internal static Finding[] Harper(string json)
    {
        List<Finding> list = [];
        foreach (var row in JsonSerializer.Deserialize<JsonElement>(json).EnumerateArray())
        {
            string type = row[2].GetString()!, message = row[3].GetString()!;
            Kind kind = type switch
            {
                "Typo" => Kind.Spelling,
                "Punctuation" or "Formatting" => Kind.Punctuation,
                "Style" or "Readability" or "Enhancement" or "WordChoice" or "Redundancy" or "Regionalism" => Kind.Style,
                _ => Kind.Grammar
            };
            list.Add(new(row[0].GetInt32(), row[1].GetInt32() - row[0].GetInt32(), kind, $"Harper:{type}:{message}", message, row[4].Deserialize<string[]>()!));
        }
        return list.ToArray();
    }
    internal static bool Show(Finding f, string text, Preferences p, HashSet<string> words, HashSet<string> ignored, HashSet<(string, string)> once)
    {
        if (f.Start < 0 || f.Length <= 0 || f.Length > text.Length - f.Start || f.Choices.Any(c => !Safety.Plain(c))) return false;
        string original = text.Substring(f.Start, f.Length);
        if (f.Kind == Kind.Spelling && (!p.Writing.Spelling || words.Contains(original.Trim()))) return false;
        if (f.Kind == Kind.Style && !p.Writing.StyleSuggestions) return false;
        return !ignored.Contains(f.Rule) && !once.Contains((f.Rule, original));
    }

    public async Task Run(Snapshot s, Preferences p, HashSet<string> words, HashSet<string> ignored,
        HashSet<(string, string)> once, Action<Finding[], string> publish, bool full, CancellationToken ct)
    {
        await serial.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (last != s.Id) { Clear(); last = s.Id; }
            int generation = epoch;
            var result = new List<Finding>();
            var warnings = new HashSet<string>();
            var pending = s.Plan().ToList();
            bool english = p.General.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            bool ai = p.Writing.AiGrammar && english;
            if (ai && !Bundles.Available()) { warnings.Add("Install the grammar bundle"); ai = false; }
            if (!english && (p.Writing.Grammar || p.Writing.AiGrammar)) warnings.Add("Grammar supports English only");
            void Report()
            {
                ct.ThrowIfCancellationRequested();
                if (epoch != generation) throw new OperationCanceledException();
                publish(result.OrderBy(f => f.Start).ToArray(), string.Join(" · ", warnings));
            }
            async Task Inspect(Slice slice, string engine)
            {
                ct.ThrowIfCancellationRequested();
                var key = engine + "\n" + p.General.Language + "\n" + slice.Text;
                Finding[]? items;
                lock (cache) cache.TryGetValue(key, out items);
                if (items == null)
                {
                    try
                    {
                        items = engine switch
                        {
                            "Windows spelling" => spelling.Check(slice.Text, p.General.Language, ct),
                            "Harper" => Harper(await rules.Ask(slice.Text, ct).ConfigureAwait(false)),
                            _ => JsonSerializer.Deserialize<Finding[]>(await grammar.Ask(slice.Text, ct).ConfigureAwait(false))!
                        };
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
                    {
                        warnings.Add(engine + (ex is NotSupportedException ? " unsupported language" : " unavailable")); return;
                    }
                    ct.ThrowIfCancellationRequested();
                    lock (cache)
                    {
                        if (epoch != generation) throw new OperationCanceledException();
                        if (cache.Count >= 64) cache.Remove(cache.Keys.First());
                        cache[key] = items;
                    }
                }
                foreach (var item in items)
                {
                    var f = item with { Start = item.Start + slice.At };
                    if (result.Count >= 80 || !Show(f, s.Text, p, words, ignored, once) || result.Any(f.Overlaps)) continue;
                    if (!full && f.End == s.Caret && f.End > 0 && char.IsLetter(s.Text[f.End - 1]) &&
                        (f.End == s.Text.Length ? f.Kind != Kind.Spelling : char.IsLetter(s.Text[f.End]))) continue;
                    result.Add(f);
                }
            }
            if (p.Writing.Spelling)
            {
                var prefix = s.Text[..s.Caret];
                var recent = Regex.Match(prefix, @"[\p{L}’']+(?=[^\p{L}’']+$)", RegexOptions.RightToLeft);
                if (recent.Success) await Inspect(new(recent.Index, recent.Value), "Windows spelling");
                Report();
            }
            if (!full)
            {
                // A pause can end the last word without a delimiter. Keep the immediate
                // completed-word pass above, but give a word still being typed more time.
                bool atWordEnd = p.Writing.Spelling && s.Caret == s.Text.Length && s.Caret > 0 && char.IsLetter(s.Text[^1]);
                int delay = atWordEnd ? Math.Max(450, p.General.AnalysisDelayMs) : p.General.AnalysisDelayMs;
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            int n = 0;
            foreach (var part in pending)
            {
                if (n++ == 1 && !full) await Task.Delay(480, ct).ConfigureAwait(false);
                if (p.Writing.Spelling) await Inspect(part, "Windows spelling");
                if (n == 1) Report();
                if (english && p.Writing.Grammar) await Inspect(part, "Harper");
                if (n == 1) Report();
                if (ai && part.Text.Any(char.IsWhiteSpace) && !Safety.Protected(part.Text)) await Inspect(part, "AI grammar");
                if (n == 1) Report();
            }
            Report();
        }
        finally { serial.Release(); }
    }
}


using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
namespace Redline;

sealed class Gector : IDisposable
{
    readonly InferenceSession model;
    readonly Dictionary<string, int> pieces = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> verbs = new();
    readonly string[] labels;
    readonly HashSet<string> collective;
    static readonly Regex Words = new(@"\w+(?:'\w+)?|[^\s\w]", RegexOptions.Compiled);

    public Gector(string folder, bool spin = false)
    {
        Bundles.Check(folder);
        string FileAt(string name) => Path.Combine(folder, name);
        JsonElement Read(string name) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(FileAt(name)));
        var cfg = Read("config.json");
        labels = Read("labels.json").GetProperty("labels").Deserialize<string[]>()!;
        var meta = Read("gector-meta.json").GetProperty("defaults");
        if (labels.Length != 990 || labels.Where((x, i) => cfg.GetProperty("id2label").GetProperty(i.ToString()).GetString() != x).Any()
           || cfg.GetProperty("d_id2label").GetProperty("1").GetString() != "$INCORRECT"
           || meta.GetProperty("min_error_prob").GetDouble() != 0.7 || meta.GetProperty("n_iteration").GetInt32() != 5
           || !Read("language-rules.json").GetProperty("stripTrailingTerminator").GetBoolean()) throw new InvalidDataException();
        collective = new(Read("gector-guards.json").GetProperty("guards").EnumerateArray().First(g => g.TryGetProperty("whenPrevIs", out _)).GetProperty("whenPrevIs").GetString()!.Split('|'), StringComparer.OrdinalIgnoreCase);
        foreach (string token in File.ReadLines(FileAt("vocab.txt"))) pieces.Add(token, pieces.Count);
        foreach (string line in File.ReadLines(FileAt("verb-form-vocab.txt")))
        {
            var split = line.Split(['_', ':'], 3);
            if (split.Length == 3) verbs[split[0] + "_" + split[2]] = split[1];
        }
        OrtEnv.Instance().DisableTelemetryEvents();
        using var options = new SessionOptions { IntraOpNumThreads = 4, InterOpNumThreads = 1, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL, EnableCpuMemArena = false };
        if (!spin) options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        model = new(FileAt("model.int8.onnx"), options);
        if (model.OutputMetadata["logits_labels"].Dimensions[^1] != 990 || model.OutputMetadata["logits_d"].Dimensions[^1] != 2)
            throw new InvalidDataException();
    }

    void Encode(string word, List<long> ids)
    {
        int initial = ids.Count;
        for (int i = 0; i < word.Length;)
        {
            int end = word.Length, token = 0;
            while (end > i && !pieces.TryGetValue((i == 0 ? "" : "##") + word[i..end], out token)) end--;
            if (end == i || word.Length > 100) { ids.RemoveRange(initial, ids.Count - initial); ids.Add(100); return; }
            ids.Add(token);
            i = end;
        }
    }

    string[]? Predict(string[] words)
    {
        List<long> ids = [101];
        List<int> positions = [0];
        foreach (var word in words)
        {
            positions.Add(ids.Count);
            foreach (Match m in Regex.Matches(word, @"[\p{L}\p{N}]+|[^\p{L}\p{N}]")) Encode(m.Value, ids);
            if (ids.Count >= 512) return null;
        }
        ids.Add(102);
        int[] shape = [1, ids.Count];
        using var output = model.Run(new[]{
            NamedOnnxValue.CreateFromTensor("input_ids",new DenseTensor<long>(ids.ToArray(),shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask",new DenseTensor<long>(Enumerable.Repeat(1L,ids.Count).ToArray(),shape))});
        var scores = ((DenseTensor<float>)output.First(x => x.Name == "logits_labels").AsTensor<float>()).Buffer.Span;
        var detection = output.First(x => x.Name == "logits_d").AsTensor<float>();
        if (!positions.Any(i => detection[0, i, 1] - detection[0, i, 0] >= Math.Log(7.0 / 3))) return null;
        string[] tags = new string[positions.Count];
        for (int w = 0; w < tags.Length; w++)
        {
            var row = scores.Slice(positions[w] * 990, 990);
            int best = 0;
            for (int i = 1; i < 990; i++) if (row[i] > row[best]) best = i;
            tags[w] = "$KEEP";
            if (labels[best] == "$KEEP") continue;
            double sum = 0;
            foreach (float x in row) sum += Math.Exp(x - row[best]);
            if (1 / sum >= .7) tags[w] = labels[best];
        }
        return tags;
    }

    string Transform(string w, string tag)
    {
        if (tag.StartsWith("$APPEND_")) return w + (w.Length == 0 || ".,;:!?".Contains(tag[8]) ? "" : " ") + tag[8..];
        if (w.Length == 0) return w;
        if (tag.StartsWith("$REPLACE_")) return tag[9..];
        if (tag.StartsWith("$TRANSFORM_VERB_")) return verbs.GetValueOrDefault(w + "_" + tag[16..], w);
        if (tag.StartsWith("$TRANSFORM_SUF_"))
        {
            var pair = tag[15..].Split('_', 2);
            if (pair.Length == 2 && w.EndsWith(pair[0], StringComparison.Ordinal)) return w[..^pair[0].Length] + pair[1];
        }
        return tag switch
        {
            "$DELETE" => "",
            "$TRANSFORM_CASE_CAPITAL" => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant(),
            "$TRANSFORM_CASE_LOWER" => w.ToLowerInvariant(),
            "$TRANSFORM_CASE_UPPER" => w.ToUpperInvariant(),
            "$TRANSFORM_AGREEMENT_PLURAL" => w + "s",
            "$TRANSFORM_AGREEMENT_SINGULAR" when w.EndsWith('s') => w[..^1],
            _ => w
        };
    }

    internal bool Allowed(string prev, string w, string next, string change)
    {
        var key = w.ToLowerInvariant();
        if (key is "too" or "then" && (next == "" || char.IsPunctuation(next[0]))) return false;
        if (key == "persons" && change.Equals("people", StringComparison.OrdinalIgnoreCase)) return false;
        if (change == "" && (prev != w && next != w || key is "that" or "had")) return false;
        if (collective.Contains(prev) && (key, change) is ("are", "is") or ("have", "has") or ("were", "was") or ("do", "does")) return false;
        return !w.Any(char.IsDigit) && !(prev != "" && char.IsUpper(w[0]) && w != "I" && !change.StartsWith(w + " "));
    }

    // Keep offsets tied to the original tokens even when later passes refine an insertion.
    public Finding[] Check(string text)
    {
        if (text.Length is 0 or > 1500 || Safety.Protected(text) || !Safety.Plain(text)) return [];
        var original = Words.Matches(text.TrimEnd('.', '?', '!').Replace('’', '\u0027')).ToArray();
        if (original.Length is < 2 or > 300) return [];
        var values = original.Select(x => x.Value).ToArray();
        var seen = new HashSet<string>();
        for (int iteration = 0; iteration < 5; iteration++)
        {
            if (!seen.Add(string.Join('\n', values))) break;
            var map = values.SelectMany((v, i) => Words.Matches(v).Select(m => (Owner: i, Token: m.Value))).ToArray();
            if (map.Length == 0 || Predict(map.Select(x => x.Token).ToArray()) is not { } tags) break;
            bool changed = false;
            for (int j = 0; j < map.Length; j++)
            {
                var (index, w) = map[j];
                if (values[index] != w) continue;
                string replacement = Transform(w, tags[j + 1]);
                if (replacement == w || !Allowed(j == 0 ? "" : map[j - 1].Token, w, j + 1 == map.Length ? "" : map[j + 1].Token, replacement)) continue;
                values[index] = replacement;
                changed = true;
            }
            if (tags[0].StartsWith("$APPEND_") && !values[0].Contains(' ') && !char.IsUpper(original[0].Value[0]))
            { values[0] = tags[0][8..] + " " + values[0]; changed = true; }
            if (!changed) break;
        }
        List<Finding> result = [];
        for (int i = 0; i < values.Length; i++)
        {
            var token = original[i];
            if (token.Value == values[i]) continue;
            int at = token.Index, len = token.Length;
            if (values[i] == "" && at > 0 && text[at - 1] == ' ') { at--; len++; }
            result.Add(new(at, len, Kind.Grammar, "GECToR", "Local grammar suggestion", [values[i]]));
        }
        return result.Count > Math.Max(3, original.Length / 3) ? [] : result.ToArray();
    }
    public void Dispose() => model.Dispose();
}


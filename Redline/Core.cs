global using System.IO;
global using System.Diagnostics;
global using System.Text;
global using System.Text.Json;
global using System.Text.RegularExpressions;
global using System.Runtime.InteropServices;

namespace Redline;

enum Kind { Spelling, Grammar, Punctuation, Style }
record Finding(int Start, int Length, Kind Kind, string Rule, string Message, string[] Choices)
{
    public int End => Start + Length;
    public bool Overlaps(Finding other) => Start < other.End && other.Start < End;
}
record Slice(int At, string Text)
{
    public int End => At + Text.Length;
}
record Snapshot(string Id, nint Window, string App, string Text, int Caret, int Selected, bool Partial = false)
{
    public const int Limit = 3000;
    public IEnumerable<Slice> Plan()
    {
        if (Text.Length > Limit || Caret < 0 || Caret > Text.Length || Text.IndexOfAny(['\r', '\n']) >= 0) yield break;
        var parts = Regex.Matches(Text, @"\S.*?(?:[.!?]+(?=\s|$)|(?=\s*$))")
            .Select(m => new Slice(m.Index, m.Value)).ToList();
        var active = parts.LastOrDefault(s => s.At <= Caret);
        if (active == null && parts.Count > 0) active = parts[0];
        if (active == null) yield break;
        bool unfinished = !"!?.".Contains(active.Text[^1]);
        Slice? first = active;
        if (unfinished && active.Text.Length < 140 && active.At > 0)
            first = parts.LastOrDefault(s => s.End <= active.At) ?? active;
        if (unfinished && active.Text.Length >= 140)
        {
            int end = Math.Clamp(Caret - active.At, 0, active.Text.Length);
            var words = Regex.Matches(active.Text[..end], @"\S+").TakeLast(24).ToArray();
            if (words.Length > 0 && end - words[0].Index <= 400)
                first = new(active.At + words[0].Index, active.Text[words[0].Index..end]);
        }
        yield return first;
        foreach (var s in parts.Where(x => x != first).OrderBy(x => x.At <= Caret ? 0 : 1).ThenBy(x => Math.Abs(x.At - Caret)).Take(19))
            yield return s;
    }
}

static class Safety
{
    static readonly HashSet<string> Denied = new(("keepass keepassxc 1password bitwarden lastpass dashlane enpass roboform nordpass credentialuibroker consent logonui lockapp windowsterminal openconsole conhost putty mintty cmd powershell pwsh mstsc redline").Split(' '), StringComparer.OrdinalIgnoreCase);
    public static string ProcessKey(string path) => Regex.Replace(Path.GetFileName(path.Trim()), @"\.exe$", "", RegexOptions.IgnoreCase);
    public static bool Block(string app, IEnumerable<string> excluded)
    {
        var key = ProcessKey(app);
        return key.Length == 0 || Denied.Contains(key) || excluded.Any(e => key.Equals(ProcessKey(e), StringComparison.OrdinalIgnoreCase));
    }
    public static bool Sensitive(string id, string name, string type) => Regex.IsMatch(type, @"xterm|termcontrol|consolewindow|omnibox|netui|password|terminal", RegexOptions.IgnoreCase)
        || Regex.IsMatch(id + " " + name, @"pass(word|phrase|code)|pwd|secret|otp|cvv|cvc|security.?code|one.?time|verification.?code|(?:^|[^a-z])pin(?:$|[^a-z])", RegexOptions.IgnoreCase);
    public static bool Protected(string text) => Regex.IsMatch(text, @"https?://|www\.|@|[<>_\\\x60{}]|[\p{L}]\d|\d[\p{L}]|[\p{Ll}][\p{Lu}]|\b[A-Z]{2,}\b|\b\d{4,}\b");
    public static bool Plain(string value) => value.Length <= Snapshot.Limit && !value.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
    public static string Merge(string source, IEnumerable<Finding> findings)
    {
        int bound = source.Length;
        foreach (var f in findings.Where(x => x.Choices.Length > 0).OrderByDescending(x => x.Start))
        {
            if (f.Length <= 0 || f.Start < 0 || f.End > bound || !Plain(f.Choices[0])) throw new InvalidDataException();
            source = source[..f.Start] + f.Choices[0] + source[f.End..];
            bound = f.Start;
        }
        return source;
    }
    public static bool OwnedPartial(string old, int start, int count, string insert, string actual)
    {
        int size = actual.Length - (old.Length - count);
        return actual != old && size >= 0 && size < insert.Length && actual == old[..start] + insert[..size] + old[(start + count)..];
    }
}

sealed class Preferences
{
    public GeneralOptions General { get; set; } = new();
    public WritingOptions Writing { get; set; } = new();
    public AppOptions Applications { get; set; } = new();
    public int Revision { get; set; }
    [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; set; }
    public class GeneralOptions
    {
        public bool StartWithWindows { get; set; }
        public bool Enabled { get; set; } = true;
        public string Language { get; set; } = "en-US";
        public int AnalysisDelayMs { get; set; } = 150;
        public string Hotkey { get; set; } = "Ctrl+Alt+.";
        public bool HoverSuggestions { get; set; } = true;
        public bool ParagraphGutter { get; set; } = true;
        public bool CheckForUpdates { get; set; } = true;
        public bool WelcomeShown { get; set; }
        public bool DiagnosticsMode { get; set; }
        [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; set; }
    }
    public class WritingOptions
    {
        public bool Spelling { get; set; } = true;
        public bool Grammar { get; set; }
        public bool StyleSuggestions { get; set; }
        public bool AiGrammar { get; set; } = true;
        [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; set; }
    }
    public class AppOptions
    {
        public string[] Excluded { get; set; } = [];
        [System.Text.Json.Serialization.JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; set; }
    }
}
sealed class Profile(string folder)
{
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Redline");
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip };
    public string PathFor(string file) => Path.Combine(folder, file);
    public const string Words = "personal_dictionary.txt", Rules = "ignored_rules.txt", Config = "settings.json";
    public string[] Lines(string file) => File.Exists(PathFor(file)) ? File.ReadAllLines(PathFor(file)) : [];
    public Preferences Load()
    {
        if (!File.Exists(PathFor(Config))) return new() { Revision = 2 };
        var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(PathFor(Config)), Json) ?? throw new InvalidDataException();
        if (p.Applications?.Excluded == null || p.Applications.Excluded.Any(string.IsNullOrWhiteSpace) || p.General == null || p.Writing == null || p.Revision > 2) throw new InvalidDataException();
        p.General.AnalysisDelayMs = Math.Clamp(p.Revision < 1 && p.General.AnalysisDelayMs == 300 ? 150 : p.General.AnalysisDelayMs, 100, 2000);
        p.General.Language ??= "en-US";
        p.General.Hotkey ??= "Ctrl+Alt+.";
        return p;
    }
    public void Save(string name, string data)
    {
        Directory.CreateDirectory(folder);
        string target = PathFor(name), tmp = target + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(tmp, data);
            if (File.Exists(target) && !File.Exists(target + ".pre2")) File.Copy(target, target + ".pre2");
            File.Move(tmp, target, true);
        }
        finally { File.Delete(tmp); }
    }
}




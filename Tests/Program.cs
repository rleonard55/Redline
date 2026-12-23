using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows.Automation;
using Redline;

if (args is ["engine-matrix", var corpus, var output, var flags, var count, var cooldown] && int.TryParse(flags, out int modeBits) && int.TryParse(count, out int caseCount) && int.TryParse(cooldown, out int coolSeconds)) return await EngineMatrix.Run(corpus, output, modeBits, caseCount, coolSeconds);
if (args is ["worker-idle"] or ["worker-away"])
{
    bool away = args[0] == "worker-away";
    async Task<bool> TimeoutCheck(string mode)
    {
        using var worker=new Worker(mode, Path.GetFullPath("artifacts/gector-v1"));
        await worker.Ask("She have two copies.",default);
        using var process=Process.GetProcessById(worker.Pid!.Value);
        await Task.Delay(mode=="grammar"?5400:2800);
        await worker.Ask("The files is ready.",default);
        if(worker.Pid!=process.Id)return false;
        var idle=Stopwatch.StartNew();
        if (away)
        {
            worker.SetEditorPresent(false);
            await Task.Delay(5000);
            worker.SetEditorPresent(false);
        }
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(130));
        Console.WriteLine($"{mode} {args[0]} exit after second reply {idle.Elapsed.TotalSeconds:F2} s");
        return away ? idle.Elapsed.TotalSeconds is >29 and <34 : idle.Elapsed.TotalSeconds is >119 and <130;
    }
    return (await Task.WhenAll(TimeoutCheck("rules"),TimeoutCheck("grammar"))).All(x=>x)?0:1;
}
if (args is ["installed-popups",var host] && int.TryParse(host,out int target)) return await LiveProbe.InstalledPopups(target);
if (args is [var mode,var tray] && mode is "npp" or "notepad" && int.TryParse(tray,out int trayId)) return LiveProbe.Start(trayId==0 ? Environment.ProcessId : trayId,mode);
if (args is ["gutter-preview"] or ["gutter"] or ["gutter-editor"]) return ThemeProbe.Run(gutter:args[0]);
if (args is ["popups"]) return ThemeProbe.Run(true);
if (args is ["themes"]) return ThemeProbe.Run();
if (args is ["soak"] or ["soak-editor"]) return ResourceProbe.Start(args[0]=="soak-editor");
if (args is ["large-editor"]) return ResourceProbe.Start(true, large:true);
if (args is ["large"]) return await ResourceProbe.Large();
if (args is ["editor"] or ["ui"] or ["idle"]) return DesktopProbe.Run(args[0]);
if (args is ["apply"]) return await DesktopProbe.VerifyEditor();
if (args is ["browser-apply"]) return await BrowserProbe.Run();
int fail = 0;
void Test(bool passed, string name)
{
    Console.WriteLine((passed ? "PASS " : "FAIL ") + name);
    if (!passed) fail++;
}
var fixtureParagraph=new Snapshot("fixture",1,"synthetic","mispelled sentnce ",18,0);
Test(Surface.Editable(null, false) && Surface.Editable(false, AutomationElement.NotSupported),
    "one affirmative editability signal when the other is unavailable");
Test(!Surface.Editable(true, false) && !Surface.Editable(false, true) &&
    !Surface.Editable(false, TextPattern.MixedAttributeValue) && !Surface.Editable(null, AutomationElement.NotSupported) &&
    !Surface.Editable(null, null!), "reject conflicting, mixed and unknown editability");
string limit = new('a', Snapshot.Limit);
Test(!Surface.OversizedLine(limit) && !Surface.OversizedLine(limit + "\r\n") &&
    Surface.OversizedLine(limit + "a\n") && Surface.OversizedLine(new string('a', 52000)) &&
    !Surface.OversizedLine("Short.\n" + limit), "line limit permits terminators and promoted multiline documents");
var issue=new Finding(0,9,Kind.Spelling,"synthetic","",["misspelled"]);
Finding[] pair=[issue,issue with {Start=10,Length=7,Choices=["sentence"]}];
Test(ParagraphMarker.Eligible(fixtureParagraph,pair) && !ParagraphMarker.Eligible(fixtureParagraph with {Partial=true},pair)
    && !ParagraphMarker.Eligible(fixtureParagraph,[issue,issue]) && !ParagraphMarker.Eligible(fixtureParagraph,[issue, pair[1] with {Choices=[]}]), "marker requires two actionable locations and a complete paragraph");
var field=new System.Windows.Rect(5,20,400,80);
var viewport=new System.Windows.Rect(0,0,600,800);
Test(ParagraphMarker.Place(new(40,10,200,200),field,viewport,1.5)==new System.Windows.Rect(19,20,18,80),"gutter clips wrapped text and scales left of content");
Test(ParagraphMarker.Place(new(5,22,200,30),field,viewport,1)==null &&
    ParagraphMarker.Place(new(40,110,200,30),field,viewport,1)==null,"hide off-screen marker and never cover text");
Test(Scintilla.Offset("é😀 word",4)==7 && Scintilla.Offset("é😀 word",8)==11,"Scintilla UTF-8 offsets");
Test(Safety.Block("notepad++.exe",["Notepad++"]) && Safety.Block("Notepad.exe",["notepad"]),"editor exclusions take priority");
EventHandler? events = null;
bool dark = false;
List<bool> changes = [];
using (var listener = new ThemeEvents(() => changes.Add(dark), e => events += e, e => events -= e))
{
    dark = true; events?.Invoke(null, EventArgs.Empty);
    dark = false; events?.Invoke(null, EventArgs.Empty);
}
Test(events == null && changes.SequenceEqual([true, false]), "theme dark/light and unsubscribe");
Test(ThemeEvents.Palette(Kind.Spelling, false, false) != ThemeEvents.Palette(Kind.Grammar, false, false)
    && ThemeEvents.Palette(Kind.Spelling, false, false) != ThemeEvents.Palette(Kind.Spelling, true, false)
    && ThemeEvents.Palette(Kind.Spelling, false, true) == System.Windows.SystemColors.WindowTextBrush, "theme palette and contrast");
Test(Signals.Parse("Ctrl+Alt+.") == (3u, 190u), "shortcut");
string updateJson = """{"draft":false,"prerelease":false,"tag_name":"v2.0.1","assets":[{"name":"Redline-2.0.1-x64.msi","digest":"sha256:HEX"}]}""";
Test(Upgrade.Parse(updateJson, new Version(2, 0, 0)) == null && Upgrade.Parse(updateJson.Replace("HEX", new string('a', 64)), new Version(2, 0, 0)) != null, "updates require digest");
var root = Path.GetFullPath(args.FirstOrDefault() ?? "artifacts/gector-v1");
Test(new Snapshot("fixture", 1, "synthetic", "   unfinished ", 14, 0).Plan().Single().Text=="unfinished","leading whitespace");
using var provider=new Spelling();
using (var process=Process.GetCurrentProcess())
{
    await Task.Run(()=>{
        var watch=Stopwatch.StartNew();for(int i=0;i<=250;i++){
            provider.Check("A mispelled sentnce.", "en-US");
            if(i%125==0){
                process.Refresh();
                Console.WriteLine($"Spelling {i} elapsed {watch.ElapsedMilliseconds}ms handles {process.HandleCount} private {process.PrivateMemorySize64>>20} MiB");
            }
        }
    });
}
var tmp = Directory.CreateTempSubdirectory();
try
{
    var profile = new Profile(tmp.FullName);
    var defaults = profile.Load().Writing;
    Test(defaults.Spelling && defaults.AiGrammar && !defaults.Grammar, "default engines: Windows and GECToR, no Harper");
    File.WriteAllText(profile.PathFor(Profile.Config), """{"general":{"enabled":false,"analysisDelayMs":300},"writing":{"aiGrammarDevice":2},"applications":{"excluded":["VAULT"]},"extra":true}""");
    var prefs = profile.Load();
    Test(!prefs.General.Enabled && prefs.General.AnalysisDelayMs == 150 && Safety.Block("Vault.exe", prefs.Applications.Excluded), "legacy pause, delay, exclusions");
    profile.Save(Profile.Config, JsonSerializer.Serialize(prefs, Profile.Json));
    Test(File.Exists(profile.PathFor(Profile.Config) + ".pre2") && profile.Load().Writing.Other!["aiGrammarDevice"].GetInt32() == 2, "backup and unknown fields");
    var legacy = new Profile(Path.Combine(tmp.FullName, "legacy"));
    Directory.CreateDirectory(legacy.PathFor(""));
    const string legacyJson = """{"revision":2,"general":{"hotkey":"Ctrl+Alt+F9","analysisDelayMs":425,"checkForUpdates":false,"welcomeShown":true},"writing":{"aiGrammar":false,"spelling":false,"grammar":true,"styleSuggestions":true,"aiGrammarDevice":2},"applications":{"excluded":["Synthetic.exe"]},"futureFlag":true}""";
    File.WriteAllText(legacy.PathFor(Profile.Config), legacyJson);
    File.WriteAllText(legacy.PathFor(Profile.Words), "Exampleword\r\n");
    File.WriteAllText(legacy.PathFor(Profile.Rules), "Harper:Test:Synthetic\r\n");
    var settings = legacy.Load();
    Test(settings.General.Hotkey == "Ctrl+Alt+F9" && !settings.General.CheckForUpdates
        && settings.General.AnalysisDelayMs == 425 && settings.General.WelcomeShown
        && !settings.Writing.AiGrammar && !settings.Writing.Spelling && settings.Writing.Grammar && settings.Writing.StyleSuggestions
        && Safety.Block("synthetic", settings.Applications.Excluded), "revision 2 preferences and privacy");
    Test(File.ReadAllText(legacy.PathFor(Profile.Config)) == legacyJson
        && !File.Exists(legacy.PathFor(Profile.Config) + ".pre2")
        && legacy.Lines(Profile.Words).SequenceEqual(["Exampleword"])
        && legacy.Lines(Profile.Rules).SequenceEqual(["Harper:Test:Synthetic"]), "read legacy files without writing");
    legacy.Save(Profile.Config, JsonSerializer.Serialize(settings, Profile.Json));
    legacy.Save(Profile.Config, JsonSerializer.Serialize(legacy.Load(), Profile.Json));
    Test(File.ReadAllText(legacy.PathFor(Profile.Config) + ".pre2") == legacyJson
        && legacy.Load().Other!["futureFlag"].GetBoolean()
        && legacy.Load().Writing.Other!["aiGrammarDevice"].GetInt32() == 2, "first backup preserved after second save");
    legacy.Save(Profile.Words, "Newword");
    legacy.Save(Profile.Rules, "");
    Test(File.ReadAllText(legacy.PathFor(Profile.Words) + ".pre2") == "Exampleword\r\n"
        && File.ReadAllText(legacy.PathFor(Profile.Rules) + ".pre2") == "Harper:Test:Synthetic\r\n", "word and rule backup contents");
    profile.Save(Profile.Config, "{");
    try { profile.Load(); Test(false, "invalid profile"); } catch (JsonException) { Test(true, "reject malformed profile"); }
    Test(Safety.Block("KeePassXC.exe", []) && Safety.Sensitive("otp_input", "", "") && Safety.Sensitive("", "", "xterm-helper-textarea"), "sensitive");
    Test(Safety.OwnedPartial("Good noon", 5, 4, "day", "Good da") && !Safety.OwnedPartial("Good noon", 5, 4, "day", "Good bye"), "rollback guard");
    Snapshot S(string text, int caret) => new("one", 1, "synthetic", text, caret, 0);
    Test(S("One. Two. Th", 12).Plan().First().Text == "Two.", "finished first");
    Test(S("One. Two. Three. Four.", 9).Plan().Select(x => x.Text).SequenceEqual(["Two.", "One.", "Three.", "Four."]), "middle caret and earlier priority");
    Test(S(new string('a', 3001), 4).Plan().Count() == 0 && !S("A.\nB.", 4).Plan().Any(), "one paragraph only");
    var many = string.Concat(Enumerable.Repeat("A. ", 100));
    Test(S(many, 150).Plan().Count() == 20, "20 sentence limit");
    var longText = string.Concat(Enumerable.Repeat("word ", 80));
    Test(S(longText, 250).Plan().First().At == 130, "recent 24 words");
    try
    {
        var spelling = await Task.Run(() => provider.Check("A mispelled sentnce.", "en-US"));
        Test(spelling.Length >= 2 && spelling.All(f => f.Kind == Kind.Spelling) && spelling.Any(f => f.Choices.Length > 0), "Windows spelling with suggestions, no AI");
        if (spelling.Length > 0)
        {
            var f = spelling[0]; string word = "A mispelled sentnce.".Substring(f.Start, f.Length);
            Test(!Analysis.Show(f, "A mispelled sentnce.", new(), [word], [], []) && !Analysis.Show(f, "A mispelled sentnce.", new(), [], [], [(f.Rule, word)]), "dictionary and ignore");
        }
        try { provider.Check("test", "zz-ZZ"); Test(false, "unsupported"); } catch (NotSupportedException) { Test(true, "unsupported language"); }
    }
    catch (Exception e) { Test(false, "Windows spelling " + e.GetType().Name + " " + e.HResult); }
    using (var a = new Analysis())
    {
        using var cts = new CancellationTokenSource();
        int publications = 0;
        // Use the packaged worker so a clean profile and a profile with a downloaded model test the same cache.
        var rulesOnly = new Preferences { Writing = new() { Spelling = false, Grammar = true, AiGrammar = false } };
        var task = Task.Run(() => a.Run(S("Test. ", 6), rulesOnly, [], [], [], (_, _) => publications++, false, cts.Token));
        await Task.Delay(40); cts.Cancel();
        try { await task; } catch (OperationCanceledException) { }
        Test(publications == 0, "cancel during debounce");
        for (int i = 0; i < 75; i++)
        {
            await a.Run(S($"A test {i}.", 4), rulesOnly, [], [], [], (_, warning) =>
            {
                if (warning.Length > 0) throw new InvalidOperationException(warning);
            }, true, default);
            if (a.Cached != Math.Min(i + 1, 64)) throw new InvalidOperationException($"Unexpected cache size after {i + 1} sentences");
        }
        Test(a.Cached == 64, "bounded sentence cache");
        a.Clear(); Test(a.Cached == 0, "focus clear");
    }
    using (var isolated = new Analysis())
    {
        var p = new Preferences { Writing = new() { Grammar = false, AiGrammar = false } };
        var snapshot = S("mispelled ", 10);
        var frames = new List<Finding[]>();
        await isolated.Run(snapshot, p, [], [], [], (items, _) => frames.Add(items), false, default);
        Test(frames.First().Any(x => x.Kind == Kind.Spelling), "completed word in first live frame");
        var entries = isolated.Cached;
        await isolated.Run(snapshot, p, [], [], [], (_, _) => { }, true, default);
        Test(entries > 0 && isolated.Cached == entries, "unchanged slices reuse cache");
        frames.Clear();
        await isolated.Run(S("mispelled",9), p, [], [], [], (items,_) => frames.Add(items), false, default);
        Test(frames[0].Length==0 && frames[^1].Any(f=>f.Kind==Kind.Spelling && f.End==9), "idle caret without delimiter receives spelling");
        using(var stop = new CancellationTokenSource(100))
        {
            bool canceled=false, painted=false;
            try { await isolated.Run(S("mispelled",9),p,[],[],[],(items,_)=>painted|=items.Length!=0,false,stop.Token); }
            catch(OperationCanceledException) { canceled=true; }
            Test(canceled && !painted, "typing cancels pending last word");
        }
        p.General.Language = "zz-ZZ";
        string status = "";
        await isolated.Run(snapshot, p, [], [], [], (_, warning) => status = warning, true, default);
        Test(status.Contains("unsupported language"), "unsupported Windows language reported to user");
    }
    var original = "She have copies.  The files is ready.";
    var edits = new Finding[] {
        new(4,4,Kind.Grammar,"test","",["has"]),
        new(original.IndexOf("is",StringComparison.Ordinal),2,Kind.Grammar,"test","",["are"])
    };
    Test(Safety.Merge(original,edits)=="She has copies.  The files are ready.", "review preserves paragraph spacing");
    try { Safety.Merge(original,[edits[0],edits[0]]); Test(false,"overlap rejected"); }
    catch (InvalidDataException) { Test(true,"overlap rejected"); }
    using (var w = new Worker("rules", "", 500))
    {
        var findings = Analysis.Harper(await w.Ask("This is is the the example.", default));
        Test(findings.Any(f => f.Choices.Length > 0), "Harper rule engine");
    }
    using (var w = new Worker("rules", idleMs: 4000, awayMs: 500))
    {
        Test(w.Memory() == "off", "diagnostics never start an idle worker");
        await w.Ask("This is is an example.", default);
        using var child = Process.GetProcessById(w.Pid!.Value);
        w.SetEditorPresent(false);
        w.SetEditorPresent(true);
        await Task.Delay(800);
        Test(!child.HasExited && w.Memory().EndsWith("MiB"), "return to editor cancels early exit");
        w.SetEditorPresent(false);
        Test(child.WaitForExit(2000) && w.Memory() == "off", "leave editor unloads worker");
        await w.Ask("The example is ready.", default);
        Test(w.Pid != null, "worker restarts on demand");
    }
    string[] samples = ["She have two copies of the report.", "Did you sent the email?", "The files is ready for review.", "Please reply by Friday."];
    using var current = Process.GetCurrentProcess();
    foreach (bool spin in new[] { false, true })
    {
        var watch = Stopwatch.StartNew();
        using var engine = new Gector(root, spin);
        Console.WriteLine($"spin={spin} load {watch.ElapsedMilliseconds} ms");
        Test(!engine.Allowed("team", "are", "ready", "is") && !engine.Allowed("", "persons", "", "people") && !engine.Allowed("", "too", ".", "to") && engine.Check("Visit https://example.org.").Length == 0, "guards");
        foreach (var sample in samples)
        {
            string value = Safety.Merge(sample, engine.Check(sample));
            Console.WriteLine(value);
            string[] expected = ["She has two copies of the report.", "Did you send the email?", "The files are ready for review.", samples[3]];
            Test(value == expected[Array.IndexOf(samples,sample)], "exact synthetic grammar");
        }
        var cpu = current.TotalProcessorTime;
        List<double> times = [], paragraph = [];
        for (int i = 0; i < 20; i++)
        {
            double total = 0;
            foreach (string sample in samples)
            {
                watch.Restart(); engine.Check(sample);
                times.Add(watch.Elapsed.TotalMilliseconds); total += times.Last();
            }
            paragraph.Add(total);
            await Task.Delay(30);
        }
        Console.WriteLine($"median {times.Order().ElementAt(40):F1} ms p95 {times.Order().ElementAt(75):F1} ms paragraph {paragraph.Order().ElementAt(10):F1} ms CPU {(current.TotalProcessorTime - cpu).TotalMilliseconds:F0} ms");
    }
    using (var w = new Worker("grammar", root, 2000))
    {
        await w.Ask(samples[0], default);
        using var child = Process.GetProcessById(w.Pid!.Value);
        for (int i = 0; i <= 240; i++)
        {
            var answer = await w.Ask(samples[i % 4], default);
            if (i % 80 == 0) { child.Refresh(); Console.WriteLine($"after {i} requests WS {child.WorkingSet64 >> 20} MiB private {child.PrivateMemorySize64 >> 20} MiB handles {child.HandleCount}"); }
        }
        var cpu = child.TotalProcessorTime;
        await Task.Delay(1300);
        Console.WriteLine($"idle 1300ms CPU {(child.TotalProcessorTime - cpu).TotalMilliseconds} ms");
        Test(child.WaitForExit(3000), "worker idle exit");
    }
}
finally { tmp.Delete(true); }
return fail;




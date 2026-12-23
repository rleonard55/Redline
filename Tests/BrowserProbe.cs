using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using Redline;

// Opt-in. A new browser process and profile host only this local fixture.
static class BrowserProbe
{
    const string Page = """
        <!doctype html><meta charset=utf-8><title>Redline fixture</title>
        <div id="composer" contenteditable="true" style="padding:80px;font-size:24px"><p>The files is ready.</p></div>
        <div id="other" contenteditable="true">The files is ready.</div>
        <script>
        const editor = document.querySelector('#composer'), selection = getSelection();
        function focusEditor() {
          editor.focus();
          selection.collapse(editor.firstChild.firstChild, 19);
          document.title = 'Redline fixture ready';
        }
        if (document.hasFocus()) focusEditor();
        else addEventListener('focus', focusEditor, {once:true});
        let started = false;
        document.addEventListener('selectionchange', () => {
          if (started || selection.toString() !== 'is') return;
          started = true;
          const range = selection.getRangeAt(0).cloneRange();
          selection.removeAllRanges();
          document.title = 'Redline fixture pending';
          if (location.hash === '#missing') return;
          if (location.hash === '#switched') {
            const other = document.querySelector('#other');
            other.focus();
            selection.setBaseAndExtent(other.firstChild, 10, other.firstChild, 12);
            return;
          }
          setTimeout(() => {
            if (location.hash === '#changed') editor.firstChild.firstChild.appendData('!');
            selection.removeAllRanges();
            selection.addRange(range);
          }, 185);
        });
        document.addEventListener('input', () => document.title = 'Redline fixture input');
        </script>
        """;

    public static async Task<int> Run()
    {
        var chrome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Google", "Chrome", "Application", "chrome.exe");
        foreach (string mode in new[] { "restored", "missing", "changed", "switched" })
        {
            var folder = Directory.CreateTempSubdirectory("Redline-Browser-");
            try
            {
                string file = Path.Combine(folder.FullName, "editor.html");
                File.WriteAllText(file, Page);
                var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
                foreach (var flag in new[] { "--user-data-dir=" + folder.FullName, "--no-first-run",
                    "--no-default-browser-check", "--disable-sync", "--disable-background-networking",
                    "--disable-default-apps", "--disable-extensions", "--force-renderer-accessibility",
                    "--app=" + new Uri(file).AbsoluteUri + "#" + mode }) start.ArgumentList.Add(flag);
                using var child = Process.Start(start)!;
                try
                {
                    for (int i = 0; i < 100 && !child.MainWindowTitle.Contains("Redline fixture ready"); i++)
                    {
                        await Task.Delay(100);
                        child.Refresh();
                    }
                    var h = child.MainWindowHandle;
                    if (h == 0 || !child.MainWindowTitle.Contains("Redline fixture ready") ||
                        Surface.GetForegroundWindow() != h) throw new InvalidOperationException("Fixture not foreground");
                    // The page title can update before the accessibility tree is available.
                    for (int poll = 0; ; poll++)
                    {
                        if (Surface.GetForegroundWindow() != h || poll == 30)
                            throw new InvalidOperationException("Unexpected browser field");
                        var element = AutomationElement.FocusedElement;
                        if (element != null && element.Current.ProcessId == child.Id &&
                            element.Current.AutomationId == "composer" && element.Current.HasKeyboardFocus) break;
                        await Task.Delay(100);
                    }
                    var surface = new Surface(h);
                    var snap = surface.Capture([]);
                    if (snap?.Text != "The files is ready." || snap.Selected != 0)
                        throw new InvalidOperationException("Unexpected fixture content");
                    var status = await surface.Apply(snap, 10, 2, "are", []);
                    await Task.Delay(200);
                    child.Refresh();
                    var after = surface.Capture([]);
                    bool pending = child.MainWindowTitle.Contains("Redline fixture pending");
                    bool pass = mode switch
                    {
                        "restored" => status == "Verified" && after?.Text == "The files are ready.",
                        "missing" => pending && status.Contains("confirm the selection") && after == null,
                        "changed" => pending && status.Contains("text changed") && after?.Text == "The files is ready.!",
                        _ => pending && status.Contains("original field") && after?.Text == snap.Text &&
                            after.Id != snap.Id && after.Caret == 10 && after.Selected == 2
                    };
                    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} browser {mode} · {status}");
                    if (!pass) return 1;
                }
                finally
                {
                    if (!child.HasExited)
                    {
                        child.CloseMainWindow();
                        if (!child.WaitForExit(3500))
                        {
                            child.Kill(true);
                            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                        }
                    }
                }
            }
            finally
            {
                // Chromium helpers can hold profile files briefly after the window closes.
                for (int attempt = 0; ; attempt++)
                {
                    try { folder.Delete(true); break; }
                    catch (IOException) when (attempt < 8) { await Task.Delay(250); }
                }
            }
        }
        return 0;
    }
}

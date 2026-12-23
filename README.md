# Redline 2.0 for Windows x64

[Download the latest release](https://github.com/rleonard55/Redline/releases/latest). Choose the regular MSI for a smaller download or the offline MSI for the bundled English grammar model. Both installers are unsigned.

Upgrading from 0.9.x? Back up `%LOCALAPPDATA%\Redline` before installing. Check startup, exclusions and writing preferences after the upgrade. The previous GRMR model cannot be used by the new engine. The in-app updater uses the regular MSI. For a disconnected installation, download the offline MSI directly. See [upgrade and recovery](VALIDATION.md#upgrade-and-recovery).

Local C# desktop assistant built with .NET 10 and WPF. The per-user **offline MSI** includes the INT8 English grammar model. Enable it in **Settings → Writing**. The smaller regular MSI offers a verified download. Both include Harper, ONNX Runtime, Visual C++ runtime files and .NET. Windows provides spelling and requires an installed language pack. No Python, external inference service or account is needed.

## Use

- Hold the pointer over an underlined word. Click the proposed text in the small pill to apply it, or **⋯** to see all suggestions. Red indicates spelling, blue grammar, purple punctuation and amber optional style advice. The card also names the category.
- If the editor temporarily reports no selection, Redline waits briefly for the same focused field to confirm the exact range. If it cannot confirm the selection, it sends no replacement. Click in the original field to clear any highlight, wait for fresh suggestions and try again.
- In the suggestions card use **↑/↓** and **Enter**, click a row or press **1–9**. Italic **(remove)** deletes the flagged span. **←/→** moves between issues. The footer **⋯** shows sentence, paragraph and issue navigation. Click away or press **Esc** to dismiss.
- **Ctrl+Alt+.** opens suggestions near the caret. Select text within one paragraph for selection review. Use **D** to add a spelling, **I** to ignore in session, **R** to disable a Harper rule, **S** for sentence, **P** or **F** for paragraph and **Esc** to cancel.
- With the paragraph gutter enabled, a blue bar appears just left of the visible lines of the active paragraph when it has at least two actionable corrections at distinct positions. Hover leaves the editor active. Click the bar to recheck the paragraph and open review with keyboard focus on the first suggested change. **Space** toggles it, **Enter** applies the reviewed changes and **Esc** cancels. Use the shortcut if the editor provides insufficient margin or no reliable geometry.
- Paragraph review combines corrections and retains unchanged text. Predictions can be wrong. Read the proposed text before applying it. Rich text formatting can change when replacing a span.
- Left-click the tray icon for settings. Right-click for pause, exclude the last checked app, updates or exit. The interface follows Windows app mode. The Compatibility page shows recent app names and check counts. Enable diagnostics and reopen Settings to see the most recent and slowest capture by app, tray private memory and handles, and the working set of the tray and each grammar worker. Capture timings stay in memory for the session.
- In Settings, choose a page in the sidebar. Narrow windows show icons with tooltips. Use **Space** to change a focused switch. **Save changes** applies preferences across all pages and focuses any entry that needs correction. **Cancel** or **Esc** discards unsaved preferences. Model downloads, model removal and manual update checks take effect immediately.
- Under **Apps**, enter an executable name, browse for an app or choose **Exclude** beside a recently checked app. Browsing adds the filename without running the file. Exclusions match the executable name across folders. **Remove** clears a custom exclusion. Built-in protections still apply.
- Under **Dictionary**, add accepted spellings or **Restore** a rule to see its suggestions again. On either page, **Edit list** supports pasting one entry per line. Search and paging appear above five entries. **Save changes** includes pending entries and edits across pages.
- For unresolved edits, inspect the target before retrying. The application never retries an ambiguous write. It attempts one undo for a recognizable partial insertion, then checks the result. Arbitrary concurrent edits cannot be safely undone.

## Build and test

Use an x64 Windows build host with .NET 10 SDK, MSVC Build Tools and x64 CRT redistributables, Rust MSVC and cargo-about. The native helper is a small separate process for Harper 2.11.0. The installer uses WiX SDK 6.0.2. From the project root, in PowerShell 7, run the following commands.

```powershell
cargo build --manifest-path native/Cargo.toml --release --locked
dotnet restore Redline --locked-mode
dotnet build Redline -c Release --no-restore
./installer/Build.ps1
```

To stage the optional model on a build host, download the files named by the pinned manifest. The installer checks each digest before packaging. The second command group includes the tests and both installer variants.

```powershell
./installer/Get-Model.ps1
dotnet run --project Tests -c Release
dotnet run --project Tests -c Release -- ui
dotnet run --project Tests -c Release -- themes
dotnet run --project Tests -c Release -- apply
dotnet run --project Tests -c Release -- popups
dotnet run --project Tests -c Release -- worker-idle
dotnet run --project Tests -c Release -- worker-away
dotnet run --project Tests -c Release -- large
dotnet run --project Tests -c Release -- gutter-preview
dotnet run --project Tests -c Release -- gutter
./installer/Build.ps1 -Bundle (Resolve-Path artifacts/gector-v1).Path
./installer/Verify.ps1
./installer/Smoke.ps1
./installer/ComparePayload.ps1
```

The desktop tests temporarily open synthetic windows. The apply harness restricts writes to its own child window. The worker tests take just over two minutes in an editor and about 35 seconds when leaving it. The large-text test opens a disposable WPF editor and measures capture latency and allocations. Use an idle desktop without another tray checking the same editor. The gutter preview uses only synthetic WPF visuals. The live gutter test needs an unlocked, idle desktop and moves the pointer to click its own verified marker, then checks focus, Space and Escape. Build outputs and model files stay under ignored directories. See [validation and upgrade notes](VALIDATION.md).

For the optional browser correction test, run `dotnet run --project Tests -c Release -- browser-apply` on an idle Windows desktop with Chrome installed under Program Files. It opens a local synthetic editor in fresh temporary profiles, briefly takes focus and checks selection recovery, timeout, changed text and a switch to an identical second field. No ChatGPT sign-in is needed.

## Publishing a release

Use PowerShell 7.3 or later and an authenticated GitHub CLI. Update the project, manifest and installer versions together. Run the tests above, push the approved commit to main and check CI. From the repository root, run `./installer/release.ps1 -WithOffline -Draft -NotesFile artifacts/notes.md` with the prepared release notes. This pushes a version tag and creates a draft with both installers and the notices. Confirm the asset hashes and upgrade checks before publishing the draft as latest. Existing clients look for the regular MSI by its exact versioned name.

## Data and limits

The focused editor is filtered by process and field metadata before TextPattern reads. Password managers, terminals, credential-like fields and user exclusions are denied. Redline rejects unsupported control types and read-only value fields before requesting the accessible name. Generic controls require an explicit non-password flag and evidence of editability from the selection or value pattern. Mixed or contradictory read-only signals and accessible names or automation IDs longer than 4,096 UTF-16 units are rejected. UI Automation relies on accurate provider metadata. Exclude applications with sensitive or unreliable fields. A provider can expand a paragraph to a whole document, in which case a bounded prefix may include adjacent lines in memory. Only the active line is submitted for checks.

Notepad++ exposes its Scintilla document pane without a UI Automation text pattern or password attribute. Redline recognizes only the focused, enabled, editable, direct Scintilla child of the matching Notepad++ process and top-level class. The native path rejects positive password flags, sensitive metadata, multiple or rectangular selections, non-UTF-8 encodings and selections spanning lines. It uses [Scintilla scalar messages](https://www.scintilla.org/ScintillaDoc.html) to read up to 3,000 bytes of the active line and locate visible words. A marked word crossing a soft wrap may be omitted. Native corrections check the current buffer, selection and text again. An editor may split Unicode input across undo steps.

The live pass waits 75 ms for input to settle. It checks completed words immediately. A word ending at the caret receives a spelling check after at least 450 ms of additional quiet, even without a trailing space. It checks the most recent sentence or a 24-word window for long unfinished input. After a further 480 ms pause it expands to earlier nearby sentences and remaining sentences within the same paragraph. Limits are 3,000 UTF-16 units, 20 slices and 80 findings. Oversized lines are skipped, including Notepad++ lines over 3,000 UTF-8 bytes. If a provider expands a paragraph to a large document, Redline requests the active line and verifies both boundaries before checking it. A soft wrap, oversized initial line or ambiguous range may prevent capture. Each AI slice is capped at 1,500 units, 300 tokens before WordPiece, 512 encoded pieces and five iterations. The cased English decoder uses a 0.7 confidence threshold and protects common code, URL, identifier and name patterns. Some uncommon transforms and ambiguous edits are suppressed. The decoder is conservative and has no claim of exact parity with upstream.

The focus-scoped cache retains at most 64 entries. Focus changes invalidate it. Only one analysis pass executes at a time. Superseded work drops its result, allowing an in-flight native request to finish within a 12-second deadline. The ONNX model and Harper run in separate local processes over redirected streams with bounded JSON. While editing, each worker exits about 120 seconds after its own last completed request. Leaving a supported editor shortens the remaining time to at most 30 seconds. Returning before exit restores the original deadline without extending it. A new request suspends that worker’s timer until the reply. Windows spelling, pointer movement and cache hits alone do not extend it. Pausing, saving settings or exiting stops the workers. The next uncached check starts the required worker on demand. Text and suggestions are never included in diagnostic output. The local dictionary and explicitly ignored rules can contain words or rule messages. Session ignores retain up to 128 rule and text pairs in memory.

Optional network traffic consists of the pinned model download and GitHub release checks and installer downloads. No editor text is included. The model is [Apache 2.0 with upstream attribution](https://huggingface.co/zazzn/og-gector-bert-en). Its LICENSE and NOTICE accompany the offline files. Review dependency notices and applicable runtime redistribution terms before distribution. Updates use the GitHub asset SHA-256 digest and require a click. A release-host digest does not authenticate a publisher. The local candidates are unsigned.



# Redline 2.0 validation and recovery

The local test builds and checksums below document development history. Use the [GitHub release](https://github.com/rleonard55/Redline/releases/latest) for distributed installers and checksums. The previous public baseline is [v0.9.3](https://github.com/rleonard55/Redline/releases/tag/v0.9.3).

## 2.0.6 · hover correction

- A local Chrome contenteditable fixture removed the selection for 185 ms after Redline selected the correction. Windows UI Automation returned zero ranges despite the original field retaining focus. The previous code stopped on the first read. The updated code checks again only for a missing range in the original focused field, up to four additional checks before selecting and within the existing ten checks after selecting. Checks are spaced 35 ms apart plus provider time. No replacement is retried.
- The Release build and 57 regression checks passed. The `browser-apply` probe verified the correction after selection recovery and rejected a persistent missing selection, an intervening text change and a switch to a second field with identical content and selection. The `apply` and `popups` probes passed in synthetic WPF windows, including stale caret, exclusion, hover focus and one-click correction.
- The browser test simulates a selection refresh. It does not establish the cause of every warning in ChatGPT or other editors. No profile migration is needed. The change is outside the v2.0.5 tag.

## 2.0.5 · memory and large controls

- The local Release build and 57 synthetic regression checks passed. The new cases cover unknown, mixed and conflicting editability, the line length boundary, diagnostic reads without starting a worker, early exit, returning to an editor and restarting on demand. The Rust test target compiled and contains no unit tests. The real Harper worker was exercised from the regression harness and packaged smoke test.
- The `large` probe used a separate WPF child. Static and explicitly read-only controls with 520,000 characters were rejected with 10 and 11 KiB allocated on the capture thread. The multiline document returned its 24-character active line, and the editor beside the static block returned only its own text. The 52,000-character unbroken line was skipped in 54 ms. These are individual observations, not latency guarantees. An earlier long-line trial stalled while the installed 2.0.4 tray was also monitoring the synthetic window. Stopping the child interrupted UI Automation. Use a disposable desktop with one tray for performance comparisons.
- With an editor present, Harper and AI grammar exited 120.02 and 120.04 seconds after their second replies. With the editor gone, the same test measured 30.01 and 30.03 seconds. A separate disposable tray test moved from editing to a read-only field. The cache cleared, both workers were off after 31.28 seconds and the tray reported 111 MiB working set and 56 MiB private. These tests do not establish long-term memory stability.
- Synthetic settings, verified correction, stale input rejection, exclusions and light/dark gutter previews passed. The standard theme probe twice captured a blank client area. The same theme and contrast checks passed in a separate test process with software rendering. Default-renderer screenshots, live pointer activation, real browser and Office providers, and a live Notepad++ upgrade remain unverified. Providers that omit editability signals or expose only a soft-wrapped fragment may lose coverage.
- The local regular and offline packages passed version, upgrade order, icon and executable component checks against 2.0.4. All 482 regular and 495 offline files matched staging by SHA-256. Both packaged workers returned suggestions with a restricted PATH. No profile migration is required from 2.0.4. A live upgrade and rollback were not exercised. Follow the recovery steps below with the previous 2.0.4 MSI.

## 2.0.4

The first public 2.x build supersedes local 2.0.3 and file revision 2.0.3.1. The Windows regression harness passed 50 checks, including legacy settings, dictionary and rule backups, update digest handling, Windows spelling, Harper and local ONNX inference. A live upgrade from 0.9.3 in a clean Windows profile remains unverified.

## Apps and Dictionary · local file revision 2.0.3.1

- Built with `dotnet build Tests -c Release --no-restore -p:FileVersion=2.0.3.1`. This local override gives Windows Installer newer app files while leaving ProductVersion at 2.0.3. The project defaults still target file revision 2.0.3.0. Use a higher revision or product version for a subsequent update.
- Installed `artifacts/settings-lists-2.0.3.1/artifacts/Redline-2.0.3-x64.msi` (SHA-256 `623C89E25ECBB8E8B81BD314A96309FE310EF36629F3201CF2370AA2E600D198`). All 482 packaged files matched staging. The MSI returned 0, the tray restarted on 2.0.3.1, and the installed Redline.dll matched the test build. The same newer System.Numerics.Tensors.dll described below remained in place. Startup and the profile, dictionary, rules and model file checks were unchanged. The previous MSI is under `artifacts/settings-2.0.3/artifacts/`. Rolling back to the older file revision requires uninstalling the newer revision first.
- The regular suite passed 50 checks. The `ui` and `themes` probes passed, including synthetic app exclusions, duplicate detection, built-in protections, word search and paging, restoring a rule, applying edits across pages, and discarding changes on Cancel. Both pages passed light and dark contrast checks. Narrow previews use 385 DIPs. The native file picker, screen reader output, OS high contrast and mixed DPI were not manually tested.
- List editing uses the existing app exclusion array and the same two line-based profile files. Search results are a view of the pending entries. The Save and Cancel tests used a disposable directory. The existing multi-file save is still not transactional.

## Settings refresh · local 2.0.3 upgrade

The regular MSI at `artifacts/settings-2.0.3/artifacts/Redline-2.0.3-x64.msi` includes the sidebar and grouped pages. Its SHA-256 is `1AC2654DED5666F803081961087AEC53D38B3263FAE34D78019A46EAD7FE6E68`. The earlier regular and offline 2.0.3 installers directly under `artifacts/` predate the redesign. No setting names, defaults, storage paths or profile revisions changed.

- WiX validation required the signed-in Windows session and completed without warnings or errors. All 482 extracted files matched staging. The per-user upgrade from 2.0.2 returned code 0. Windows registered 2.0.3 and the tray restarted. The installed Redline.dll matched the UI-tested assembly. The startup value and profile file checks against the local pre-upgrade backup passed.
- 481 installed files matched staging. The installed System.Numerics.Tensors.dll remained at 9.0.8 while the package contained 9.0.0. Both installed workers returned corrections on synthetic input with the existing downloaded model. The UI probes below used the test build. The installed Settings window was not manually exercised.

- `dotnet build Tests -c Release --no-restore` passed without warnings or errors. The `ui` probe cycled through the settings pages, opened review and verified window cleanup.
- `dotnet run --project Tests -c Release --no-build -- themes` passed with disposable data. The same window rendered all six pages in light, dark and light again. The probe checks switch position and contrast, hover, selected text, disabled actions, compact navigation at 385 DIPs, switch automation, invalid delay, shortcut and language entries, focus and Cancel. See `artifacts/themes/` for previews. The earlier horizontal tab captures described below have been superseded.
- The lowest sampled text-region ratios across the six default pages were 5.67 in light mode and 8.12 in dark mode. The lowest across interaction states was 4.78 on the light Save button hover preview. These are pixel regression checks. Windows high contrast, screen reader announcements, mixed DPI and physical keyboard and pointer use still need manual testing.
- The regular regression run in the sandbox failed the bounded sentence cache check. The default model was unavailable there. That check uses the application's active model path, even when the standalone inference tests use the staged model. The signed-in Windows run of `dotnet run --project Tests -c Release --no-build` passed all 50 checks.
- The probes did not change the installed application, save a real profile, modify Windows startup, download or remove a model, or install an update.

## 2.0.3 paragraph marker and review

The installed 2.0.2 Redline.dll and the 2.0.2 release DLL used for the timing probe matched by SHA-256 (`BBD152EC6808E0BFAF2657A67C19CF0A205DE7F625D1ECBCECF049EFD039461E`). The `worker-idle` test sent two requests to each real worker, checked process reuse and timed exit from the second reply. ONNX exited after 120.02 s and Harper after 120.03 s (`artifacts/idle-202.txt`). Each request suspends that worker's idle timer until a completed reply restarts the two minutes. Windows spelling and cache hits do not reset it. The ONNX child also has a separate three-minute stdin guard. No timeout changed. Timing reflects a local synthetic run, not monitoring of personal documents.

The previous bar was attached to the leftmost issue and destroyed with the underline windows. The new non-activating marker has its own lifetime. It uses the visible paragraph range, or native Scintilla line geometry and [horizontal scroll offset](https://github.com/notepad-plus-plus/notepad-plus-plus/blob/master/scintilla/include/Scintilla.h) for Notepad++. The default four-DIP stripe is centered in a twelve-DIP click area. The bar requires two actionable positions, complete paragraph data and usable geometry. It clips to the editor and monitor. A superseding pass retains the marker while refreshing the same paragraph, with a three-second expiry after the last refresh if checking stalls. A click requests fresh analysis and checks the paragraph identity and focus again. The review targets its first correction checkbox. Existing hotkeys and verified write paths remain in place.

- The Release build completed without warnings. The 49 checks in `artifacts/regression-2.0.3.txt` include independent Windows spelling, cache and cancellation, real inference, marker eligibility, scaled layout, clipping and insufficient space.
- `gutter-preview` rendered actual WPF editor and overlay visuals at their measured relative screen positions and captured the synthetic review HWND only. In both in-process themes the marker HWND spanned 48 pixels beside the two wrapped lines and survived an overlay clear and repaint. The marker returned MA_NOACTIVATE. The first target was the first checkbox, and routed Escape closed review. Windows UI Automation toggling initially changed the box without updating the proposed text. Listening to Checked and Unchecked fixed it. Toggle off and on now updates the proposal in both themes. See `artifacts/gutter/{Light,Dark}-{Paragraph,Review}.png`. The overlay accent follows the machine palette during in-process WPF overrides. No system theme change was made.
- The live `gutter` probe could not acquire the test editor foreground while the session was locked. It stopped before clicking. Real pointer activation, foreground transfer, Space, editor focus restoration, typing and live scrolling still require an unlocked session. The updated `notepad 0` and `npp 0` probes include marker placement checks for use on that desktop. Mixed-DPI transitions and OS high contrast remain manual checks. Previous live results below apply to their own versions.

Both 2.0.3 MSI builds completed without warnings. `installer/Verify.ps1` confirmed per-user identity, removal order, original icon references, file revision 2.0.3.0 and stable executable component against the 2.0.2 regular package. `Smoke.ps1` passed both packaged workers with restricted PATH and no configured .NET root. `ComparePayload.ps1` matched the 482 regular and 495 offline extracted files to staging by SHA-256. The tested and staged Redline.dll hash was `343FE706BF76E64284985EFAFE8AF6BB411E72EE115ED312C9E32B1504F760C0`. No installation or downgrade ran. Both 2.0.2 MSIs and their verified checksums are retained in `artifacts/recovery-2.0.2`. Before any future upgrade, preserve the current profile and startup state. Use the prior regular MSI after removing the newer version if rollback is necessary.

| Candidate under artifacts | Bytes | SHA-256 |
| --- | ---: | --- |
| Redline-2.0.3-x64.msi | 74620581 | E8A7A975B5598FE25737EB32DAF6DA075D81165DD8BF81A56FBF0E591A9BDA77 |
| Redline-2.0.3-x64-offline.msi | 142435204 | 97BA8A9A1716E458AA32CBD9235B403F99C5837F6B227A96C62CD6FFAADBC2EE |

## 2.0.2 popup validation

The 0.9.3 reference [quick fix](https://github.com/rleonard55/Redline/blob/59e9b7e084705c49063ba3a4f0eec37c11c382c3/docs/images/quick-fix.png) and [all suggestions](https://github.com/rleonard55/Redline/blob/59e9b7e084705c49063ba3a4f0eec37c11c382c3/docs/images/suggestions.png) guided the new WPF controls. The quick fix stays non-activating. The card owns keyboard focus and dismisses on Escape or deactivation. An initial close test exposed a second Close call from a nested activation event. The window now guards Closing and defers dismissal until the native notification returns. Paragraph review is a separate dialog.

- Release compilation passed without warnings. The 46 regression checks passed in `artifacts/regression-2.0.2.txt`. The `themes` test exercised all six settings tabs and both popup themes in process. Preview files under `artifacts/popups/` render the real popup and synthetic editor WPF visual trees at their measured relative positions. No desktop or document image is captured.
- The `popups` test covered two accessible quick-fix hit targets, keyboard focus, live light/dark switching, numbered and arrow-key selection, dictionary, ignore, rule, scope and navigation shortcuts, empty replacement spans, deactivation, dismissal, bottom-right positioning, long content scrolling, pointer movement between the mark and pill, teardown and a verified correction in a separate disposable editor. The harness uses WPF input events and button automation for these checks. The `ui` and `apply` probes also passed.
- New synthetic Notepad and Notepad++ windows passed the isolated tray tests. Both showed one terminal misspelling, cleared it after correction, then displayed red spelling and blue grammar marks. Both denied excluded targets and stale changes. The isolated Notepad++ correction was verified. The earlier long resource run predates these controls. OS high contrast, mixed-DPI monitor transitions and physical keyboard operation remain manual checks.

### Package and in-place upgrade

Both 2.0.2 MSI builds had zero WiX errors or warnings. The 2.0.1 regular MSI and both new installers share the upgrade and Redline.exe component IDs. Icon streams matched the original. The extracted regular and offline file sets matched all 482 and 495 staged files by SHA-256. Both worker smoke checks passed.

| Package | Bytes | SHA-256 |
|---|---:|---|
| Redline-2.0.2-x64.msi | 74608293 | C821EB9243305CA370ABF4635682EE3D4ED22DBD6AE6A8CC3A382FBF8A2B70EE |
| Redline-2.0.2-x64-offline.msi | 142422916 | 6B2E3309F7A35F2CF61904859D2F1616F9814AEF01820942276C5903B17566AA |

The regular per-user upgrade from 2.0.1 returned MSI code 0. A single 2.0.2 registration remained. Redline.exe and Redline.dll report 2.0.2.0 and matched the tested publish build. The profile, startup and model checks passed before and after launch. Of 482 files, 481 matched staging and the higher-version Microsoft Tensors library recorded below was retained. The prior regular MSI is in `artifacts/recovery-2.0.1`. Follow the 2.0.1 rollback procedure below with 2.0.2 as the version to remove and the current-user DPAPI backup folder `%LOCALAPPDATA%\Redline-Recovery\before-2.0.2-20261219`. Offline installation and rollback were not run.

### Live installed popup checks

- Live checking was temporarily blocked while a separate paragraph review was open. It resumed when that review closed. The ordinary ellipsis path requests individual fixes. A selected range opens selection review and the gutter requests paragraph review.
- The non-activating pill's automation-only Invoke path did not consistently activate the card in the cross-process test. WPF in-process invocation succeeded. A real pointer click on the installed pill successfully activated the anchored suggestions card twice. Escape dismissed the first card without changing text and restored the editor focus. Invoking the first suggestion in the second card produced the expected replacement. Clicking the remaining quick fix produced the exact expected final text with focus back in the test editor.
- The installed 2.0.2 tray was also tested on separate Notepad and Notepad++ fields. Each showed a red mark on the terminal misspelling, no marks after correction and three marks with red and blue pixels for the combined sample. The Notepad++ terminal-word mark needed a second sample.
- For interactive retest use `Tests.exe installed-popups <tray-pid>` on a disposable desktop. It creates a short-lived child editor, moves the pointer to actual marks and verifies the exact Redline button, owning PID and foreground editor before issuing a mouse click. Do not use the pointer during this check. It restores the initial position if untouched. Do not run two trays over the same editor. The probe does not use the clipboard.

## 2.0.1 field fix and installed verification

**Known.** The regular 2.0.0 installation was running the expected 2.0.0.1 executable and assembly with live English spelling and both grammar engines enabled. A disposable Windows 11 Notepad RichEditD2DPT field displayed red and blue marks on a complete sample. A final word ending at the caret had been filtered even after a pause. The original live Notepad++ test showed zero marks. Its focused Scintilla pane had no UI Automation TextPattern, ValuePattern or explicit password attribute.

The new build defers the terminal spelling check until a typing pause. It recognizes the native Notepad++ document using the focused process, top-level and direct child classes, editability and document identity. It uses the [Scintilla message definitions](https://github.com/notepad-plus-plus/notepad-plus-plus/blob/master/scintilla/include/Scintilla.h) and [Notepad++ current buffer ID](https://github.com/notepad-plus-plus/notepad-plus-plus/blob/master/PowerEditor/src/MISC/PluginsManager/Notepad_plus_msgs.h). See README for exclusions and byte limits.

- Release build and 46 checks passed including Windows spelling without a delimiter, cancellation, UTF-8 offset conversion and app exclusions. The regression log is in `artifacts/regression-2.0.1.txt`. Both WiX builds finished with zero warnings or errors. Scripted MSI and worker checks passed. SHA-256 comparison of extracted payloads matched all 482 regular and 495 offline files. Both contained the original icon.
- Before installation the two-editor test ran against a temporary copy of the self-contained regular publish layout, with Tests.exe and Tests.dll added and the published runtime configuration and dependency manifest reused. It passed real typing, clearing, stale and excluded target rejection, and a verified Scintilla correction. Scintilla can split an edit into multiple undo units. The test groups synthetic correction input for cleanup. A single Ctrl+Z undo is not guaranteed.
- The per-user regular 2.0.0 → 2.0.1 upgrade returned Windows Installer code 0. One Redline MSI registration remained, 2.0.1 regular. Redline.exe and Redline.dll report file version 2.0.1.0. Their hashes and the Harper binary matched staging. 481 of 482 installed files matched. Windows retained the higher Microsoft-signed System.Numerics.Tensors.dll 9.0.8 from the earlier 0.9.3 package instead of the bundled 9.0.0. The local NuGet 9.0.8 binary matched by hash. The installed app remained responsive. The existing profile files, model bundle and enabled startup path were verified unchanged.
- The installed tray alone passed the following checks. Each row used a newly opened synthetic field. The probe sampled on-screen colors only within visible short windows owned by that tray PID inside the focused test editor. Values below are sampled color counts, independent of the editors' built-in spell checkers. The test generated no screen capture or clipboard data.

| Editor | Terminal misspelling | After correction | Mixed spelling and grammar |
|---|---|---|---|
| Windows 11 Notepad 11.2609.11.0 | 1 underline, 20 red samples | 0 underlines | 3 underlines, 39 red and 23 blue samples |
| Notepad++ 8.9.8, UTF-8 | 1 underline, 19 red samples | 0 underlines | 3 underlines, 36 red and 23 blue samples |

For an interactive retest on a disposable desktop, run `Tests.exe notepad <tray-pid>` or `Tests.exe npp <tray-pid>` from the Release test output. Use 0 for an isolated tray. The probes open a new window and require it to stay focused. The Notepad++ probe uses a separate instance with temporary settings, no session and no plug-ins. Other encodings, editor plug-ins, wider compatibility, mixed DPI, and the offline installer upgrade remain unverified. The earlier long soak predates this fix.

| Package | Bytes | SHA-256 |
|---|---:|---|
| Redline-2.0.1-x64.msi | 74596005 | E567FD3A0DE3B3CEEE106B3BB8CC8EA64BA1909E41190836B4C9DB4726BE571D |
| Redline-2.0.1-x64-offline.msi | 142410628 | 8E35CF38AA0F882BD7258310CD9E39D95151F8A41A6D0B5FE71BE3EB580CEE1F |

Rollback requires exiting Redline, removing 2.0.1 and reinstalling the prior regular MSI from `artifacts/recovery-2.0.0` after verifying its checksum. The pre-upgrade profile backup is in `%LOCALAPPDATA%\Redline-Recovery\before-2.0.1-20261219`, protected by Windows DPAPI for the original user. Only restore a changed file if needed after saving current preferences. Use ProtectedData.Unprotect with CurrentUser scope and no optional entropy. Check startup and model presence. Rollback was not executed.

## Earlier 2.0.0 coverage

| Area | Implemented and checked | Remaining acceptance |
|---|---|---|
| Windows spelling | Actual en-US engine, suggestions, first live frame, unsupported locale, dictionary and ignore filters | More installed languages and user dictionary import on a disposable profile |
| English grammar | Native Harper subprocess and four-thread CPU ONNX worker. Four exact synthetic outputs, guard checks, SHA-256 validation, preserved spacing | Broader language quality evaluation, long/complex sentences, unusual tokenizer and morphology cases |
| Live analysis | Caret-first and recent-word priorities, earlier neighbors, debounce cancellation, cache invalidation, 64-entry bound, one-paragraph limit | Long typing sessions, rapid focus churn and adversarial UIA providers |
| WPF | Opened all six Fluent settings tabs, paragraph preview, overlay and isolated tray. Simulated dark/light notifications, unsubscribe and high-contrast palette test | Visual OS theme switching, actual high contrast, keyboard-only review, hover, tray menus, mixed DPI and multi-monitor tests |
| Editing | Separate synthetic WPF editor. Middle paragraph, exclusion, stale caret refusal, one mapped rectangle, verified selection and Unicode correction, seven UIA notifications. Rollback predicate and overlap rejection tested separately | No induced live partial-write rollback. Validate Word, Notepad, Teams, browsers, rich formatting, placeholders and embedded objects before rollout |
| Servicing | Read-only MSI table checks, detached hashes, executable component GUID, version, x64 per-user layout, rollback sequencing, digest-required update parser, temporary legacy profile migration | Clean Windows VM, running upgrade, cancel/failure rollback, uninstall, actual update, network model download, signing |

The prior compatibility matrix is historical. The 2.0.0 candidates used generic UI Automation. See the 2.0.1 checks below for Notepad++. A mismatch in text units, partial paragraph or unsupported editor can refuse a write. Geometry is limited to the first 32 visible marks. Compatibility reporting currently stores up to 64 local process names and counts, with optional last-pass timing and memory. It does not reproduce the earlier detailed field-type reports, log exports or per-strategy history. The inference device is CPU only. Legacy model files and unknown JSON properties are left in place.

## Resource evidence

After the overlay fix, the synthetic executable in Tests performed **42 passing checks**. The short baseline table below records the earlier 38-check run. The test uses a disposable profile, Windows COM spelling and real model inference. Sampled on this host, release configuration. Times vary with concurrent compilation and package compression. They exclude desktop debounce and UIA work.

| Measurement | Observation |
|---|---|
| Tray with synthetic profile and all real windows blocked | 15.625 ms CPU over 10 seconds, 100 MiB working set, 55 MiB private, 462 handles |
| Windows spelling | 251 checks in 4.204 seconds, 294 handles at start, midpoint and end |
| ONNX non-spinning vs spinning, concurrent installer build | 19.5 vs 14.3 ms median per sentence, 71.4 vs 50.7 ms median per four-sentence paragraph, 3,203 vs 6,141 ms process CPU over 80 requests |
| Earlier lighter run | Non-spinning 10.2 ms median sentence, 38.6 ms paragraph, 806 ms cold load. Under build load, cold load reached 1,784 ms |
| Separate ONNX process | At 0/80/160/240 requests working set measured 227/230/233/233 MiB and private memory 189/190/192/192 MiB, with 316 handles throughout. Idle sample measured 0 ms CPU in 1.3 seconds. Worker exited under the shortened two-second test deadline |

Thread spin is disabled to reduce CPU use between requests. Worker startup includes verifying model files. Memory samples exclude the separate Harper process. Run the isolated idle probe with `dotnet run --project Tests -c Release -- idle`.

**Leak investigation.** The old static process-name map and per-process version map retain entries over the process lifetime. Old model cache residency, UIA provider lifetimes and native allocator high-water marks are other possible contributors. No original-process heap trace established causation. The short runs above cannot exclude slow growth. Follow up with a multi-hour synthetic soak across focus, pause, editor restarts and model load/unload. Track private bytes, handles and GDI objects separately for the host and both workers.

## Focus and overlay resource test

Run `dotnet run --project Tests -c Release -- soak` with the verified offline bundle staged under artifacts/gector-v1. Allow about five minutes on an interactive desktop. The probe creates a temporary profile, disables updates and restricts surface access to the HWND of a child editor. The editor alternates between two synthetic WPF fields, changes text and moves the caret every 335 ms or more. It requests foreground once. Switching away can lower coverage. A minimum of 300 distinct transitions and 300 visible overlay observations is required. There is no global keyboard injection in this test.

**Confirmed defect.** The first attempt crashed in Overlay.Clear before cycle 30. A WinEvent callback entered Tray.Change while WPF was already closing a window. The second Close on that window raised InvalidOperationException. Signals now coalesces notifications on the dispatcher while preserving focus changes. Overlay releases its window references before closing them. The separate UI regression test triggered another Clear inside Window.Closing exactly once and ended with zero WPF windows. The synthetic cross-process correction also passed again.

**Retest.** The tray observed all 360 edits and 360 field transitions across 128.7 seconds. Transparent overlays were visible at 352 sample points. Eight samples did not show a visible overlay at that instant. There were no overlay windows after the final field was cleared. The host ran the real tray, UIA, spelling, Harper and WPF overlays. The same harness drove GECToR through the production Worker class on synthetic sentences with an explicit isolated bundle path. The tray AI toggle was off to avoid resolving any user model. This exercises the worker lifecycle independently of AI results being merged into the live overlay. The same worker PIDs survived the active phase. Background build and regression activity could affect timing.

| Host sample | Working set MiB | Private MiB | Handles | GDI / USER | Managed heap MiB |
|---|---:|---:|---:|---:|---:|
| Before edits | 109.7 | 57.1 | 530 | 4 / 27 | 3.8 |
| 30 | 153.3 | 78.9 | 615 | 22 / 44 | 4.9 |
| 60 | 146.0 | 72.0 | 666 | 22 / 44 | 8.9 |
| 180 | 151.0 | 75.0 | 644 | 22 / 44 | 6.4 |
| 300 | 154.3 | 78.1 | 676 | 22 / 44 | 8.8 |
| 360 | 155.5 | 78.9 | 649 | 22 / 45 | 7.6 |
| Idle start | 155.5 | 78.9 | 645 | 22 / 37 | 7.7 |
| Idle 60 s | 161.8 | 85.2 | 648 | 22 / 33 | 7.7 |
| Idle 115 s | 157.0 | 80.4 | 657 | 22 / 33 | 7.8 |
| Idle 123 s | 157.1 | 80.6 | 663 | 22 / 34 | 7.8 |
| After diagnostic collection | 157.3 | 80.8 | 573 | 22 / 34 | 2.9 |

The full run lasted 253.9 seconds. Figures include the tray and probe in one process. The idle interval used the normal worker timeout after one final synthetic request to each worker. The tray host used 454 ms CPU over the 123-second idle interval (about 0.37% of one core, including sampling). The UI adapter was still attached to an empty synthetic field. Neither worker accrued measurable CPU through idle second 115. The probe forced a managed collection only after both exits. Production does not force collection.

| Worker | Private MiB at 30 / 180 / 360 | Working set MiB at idle 115 s | Handles at 30 / 180 / 360 | Observed exit after final request |
|---|---|---:|---|---:|
| Harper | 100.3 / 100.3 / 100.3 | 107.3 | 70 / 70 / 70 | 119.98 s |
| ONNX | 188.1 / 183.2 / 183.7 | 223.7 | 321 / 320 / 315 | 120.00 s |

**Interpretation.** Handles fluctuated during active work and fell after collection. GDI objects stayed at 22 after warm-up. Private memory rose from 72.0 MiB at cycle 60 to 78.9 MiB at cycle 360, equal to cycle 30. It remained near 81 MiB after collection. Managed heap size fell but the process did not return all its private memory to Windows. This confirms worker exit and shows no continuous per-cycle growth in overlay window count or GDI objects. It does not rule out slow retention in the tray, UIA or native allocations, identify the original application's leak, or establish multi-hour stability. The first crash was a reentrancy failure, not evidence of the reported leak. The next useful comparison is repeated active/idle phases over several hours using the same process. Local raw samples are in `artifacts/resource-probe.txt`. The updated regression log is `artifacts/regression.txt`.

## Scope of migration and theme verification

- The temporary legacy profile without a revision preserved pause and a custom app exclusion. Its 300 ms default migrated in memory to 150 ms. Malformed JSON was rejected. A separate revision 2 fixture retained a 425 ms delay, nondefault shortcut, disabled update checks, welcome flag, AI and style preferences, disabled spelling and an executable exclusion. Tests checked a read caused no settings write, round-tripped unknown root and device fields and confirmed a second save preserved the first settings backup contents. Synthetic personal_dictionary.txt and ignored_rules.txt lines loaded unchanged, and their .pre2 backups retained the original CRLF content. No installed profile, startup Run key, actual upgrade, mixed file permissions or user-specific model storage was exercised.
- The ThemeEvents unit test raised an in-process event with a simulated dark flag set to true then false, and asserted that disposal removed the delegate. Separate palette checks covered red versus blue, light versus dark spelling brushes and the high-contrast system brush. WPF uses ThemeMode="System". The tray subscribes to Windows preference and high-contrast events and explicitly detaches both on disposal, verified by code inspection. The simulation did not change Windows preferences, exercise real OS notifications or verify every surface repainted.
- Compared with 0.9.3, the dictionary has editable lines without a file-import picker. Compatibility lacks detailed app and field status, report/clear controls and the issue-report workflow. There is no separate diagnostics/log viewer. The current local CPU model replaces GPU selection. Corrections have no clipboard fallback or automatic strategy escalation. Long or unmappable paragraphs and cross-paragraph selections may be refused. Rollback is limited to a recognizable partial insertion. Original rich editor, DPI and application compatibility are unproven in this build.

## Settings readability and original icon

- Application-wide implicit styles for checkboxes and buttons displaced Fluent's theme-dependent styles. Layout now lives on the controls. Captions wrap, selected tabs have an underline and the disabled action caption follows the live primary brush outside high contrast. Windows high contrast retains the system styling.
- Run `dotnet run --project Tests -c Release -- themes` from the repository root on an interactive Windows desktop. The probe uses the actual WPF settings and review dialogs, a disposable synthetic profile and application-only theme overrides. It captures only its own windows and popup. The same settings window passed light → dark → light across General, Writing, Apps, Dictionary, Compatibility and About. See `artifacts/themes/` and `artifacts/theme-results.txt`. The probe waits for the review window's first render after a fixed delay once captured an empty frame.
- The probe samples relative luminance extrema within each visible label or filled input region and checks the window bounds. Thresholds are 4.5 for text regions and 3 for checked glyphs. These pixel checks can include antialiased edges or other pixels. They are regression indicators, not an accessibility certification. The captured General previews show all four labels and check marks, field captions and both footer actions. The narrow Writing capture shows wrapped tabs. The review dropdown displayed two readable items with a selected row in both modes.

| Lowest sampled text-region ratio | Light | Dark |
|---|---:|---:|
| Six tabs at default size | 11.75 | 13.71 |
| General with focused, selected text | 8.65 | 9.45 |
| General with simulated checkbox, Save or field hover | 11.75 | 12.75 |
| Writing with disabled download action | 5.77 | 8.97 |

- Hover tests set WPF's internal IsMouseOver dependency property in the test process. This exercises template triggers and depends on .NET 10 implementation details. Physical pointer input, real Windows theme changes, OS high contrast, large text, mixed DPI and shell cache refresh remain manual checks. Windows settings were unchanged.
- The source icon is `src/Redline.App/Redline.ico` from the 0.9.3 project, used by its executable, Start shortcut and Installed Apps entry. The embedded application resource and both extracted MSI Icon streams matched SHA-256 `DD514ACA4DB5903C1FC39DE30E6A5711576E7258583B3E74D1AF267F6B79ABE0`. The published executable's extracted 32 × 32 icon matched every source pixel. Active tray color and the paused grayscale glyph's alpha mask passed. Both MSIs reference the original icon from the shortcut and ARPPRODUCTICON.
- The Release build and 42 regression checks passed (`artifacts/ui-regression.txt`). Separate `ui`, `apply` and `idle` runs passed for the synthetic dialogs, overlay cleanup, verified editor change and isolated tray. The longer 360-cycle resource test above predates these appearance changes.

## Upgrade and recovery

1. In a disposable Windows x64 profile, record the old startup state and copy the entire local Redline data folder to protected backup storage. Use synthetic content only. Confirm the original installer and checksum are available.
2. Both installers target the current user's LocalAppData Programs Redline directory. They share upgrade code `28A90438-1D75-4474-8643-69FBD4944DE3` and Redline.exe component `9D7DF7A6-49C3-5FCC-AF53-CA43FE33C9BA` with 0.9.3. Installer properties LAUNCHAPP and STARTWITHWINDOWS default to 1. Existing disabled startup survives upgrade. The exit event and mutex retain their old names. Removal follows InstallExecute and precedes InstallFinalize.
3. The data folder is `%LOCALAPPDATA%\Redline`. Existing settings.json, personal_dictionary.txt and ignored_rules.txt are read in place. The first explicit write creates a .pre2 sibling for existing data. A malformed profile stops startup. Review enabled, exclusions, dictionary, hotkey and grammar status. The regular build needs a new model download even when an older model exists. Offline model files are managed under the program directory. The application never deletes previous model directories.
4. Test both variants with networking blocked, then separately test approved downloads, bad digests, updates and cancellation. Verify password and excluded fields produce no overlays. Confirm the active editor still has the expected text after applying, then test undo. Compare the startup registry value, shortcut and file versions with baseline.
5. For deployment rollback after a successful install, exit, uninstall 2.0, reinstall the previous MSI and restore the protected profile backup and startup choice. Check that no 2.0 worker is running. MSI transaction rollback only covers failures inside the install transaction. Profile edits made after startup are independent.


## Earlier 2.0.0 packages

Both packages were rebuilt after the settings and icon corrections with zero WiX errors or warnings. ProductVersion remains 2.0.0. The Upgrade rows include version 2.0.0 (attributes 513) and the Redline.exe and Redline.dll file revisions increased from 2.0.0.0 to 2.0.0.1. The update checker requires a newer release tag. Replacing a previous local 2.0.0 build requires launching the new MSI directly. An actual same-version upgrade and shell shortcut refresh remain untested. Use a new product version for a public update. These hashes supersede the previous local builds with the same filenames. The tested Redline.dll and the staged application assembly matched by SHA-256. The extracted SHA-256 file sets matched all 482 staged files for the regular installer and all 495 for the offline installer. Both packaged workers returned suggestions with PATH restricted to the system directory and DOTNET_ROOT pointing to a nonexistent directory. This host already has development tools and shared Windows components installed. A clean-machine install remains unverified.

| Package | Bytes | SHA-256 |
|---|---:|---|
| Redline-2.0.0-x64-offline.msi | 142431108 | 2D7491A72C9907B9F958F394F0FF8DAC9A4457F9E6866E549CF7E65C38DCC082 |
| Redline-2.0.0-x64.msi | 74616485 | 67C8E38FDA818FD162B6D9BD042E5AFE788BF8A6DC9A013D6945EA450109E82D |

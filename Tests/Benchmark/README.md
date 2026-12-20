# Redline engine benchmark

Run from PowerShell on Windows:
```powershell
pwsh -NoProfile -File Tests/Benchmark/run.ps1 -Results "$env:TEMP/RedlineMatrix-01"
```

Uses the same 100 synthetic passages in the same seeded order. Each configuration runs in a fresh test process, with environment and user settings left alone. Bits: 1 = Windows spelling, 2 = Harper, 4 = GECToR. Default order is 0, 1, 2, 4, 3, 5, 6, 7; then repeat 5 and 7. Four model-bearing cooldowns add about eight minutes. For a smoke test, use `-Count 5 -Cooldown 0 -Modes 0,7`.

The test calls the production `Analysis.Run(..., full:false)` path with synthetic snapshots. It includes live delays, sentence planning, protected-text checks, filters and overlap suppression. This is not a foreground-app, WPF-window, keystroke-hook, or battery benchmark. All-off gives **analysis-path** floor and a negative control: any suggestion or grammar worker is a failure. The runtime is serial across engines but their worker processes can be simultaneously resident. In this implementation, the Windows spelling toggle also suppresses suggestions categorized as spelling, including matching Harper categories; report this as a feature interaction rather than claiming pristine engine isolation.

Score exact expected top-1 and any-choice edits by comparing applied text, allowing equivalent spans. A non-match is unadjudicated, not automatically wrong. Review unmatched suggestions on clean and error-bearing cases, protected-token edits, and alternate valid fixes. Blind review by stripping engine identities from results and shuffling candidate lists; restore labels only after scoring. Report paired per-passage wins/losses and keep the 30 targeted cases separate. Do not extrapolate rates to all personal writing.

`summary.csv` shows first complete pass (includes first worker launch), p50/p95 end-to-end live analysis, CPU, sampled peak aggregate private memory, warm memory and cooldown. JSONL records time to first nonempty suggestion separately (no-suggestion is null), warnings, candidates and resource counts. Peak is sampled, not an OS high-water mark; CPU excludes any Windows-owned external service, and statistics can be affected by other machine workload. Pair with live disposable-editor smoke tests for focus and rendering behavior. No installation, relaunch, telemetry export, or changes to the installed app.

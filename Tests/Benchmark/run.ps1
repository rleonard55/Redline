param(
    [Parameter(Mandatory)][string]$Results,
    [ValidateRange(1,100)][int]$Count=100,
    [ValidateRange(0,140)][int]$Cooldown=125,
    [int[]]$Modes=@(0,1,2,4,3,5,6,7,5,7)
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$fixtures=Join-Path $PSScriptRoot 'corpus.json'
if(-not (Test-Path -LiteralPath $fixtures -PathType Leaf)){throw 'Missing benchmark corpus'}
if(Test-Path -LiteralPath $Results){throw 'Choose a new results directory to avoid overwriting evidence'}
$run=New-Item -ItemType Directory -Path $Results
$bin=Join-Path $run.FullName 'bin'
& dotnet build (Join-Path $repo 'Tests') -c Release --no-restore -o $bin
if($LASTEXITCODE -ne 0){throw "Build failed ($LASTEXITCODE)"}
$exe=Join-Path $bin 'Tests.exe'
$i=0
$failed=$false
foreach ($mode in $Modes){
    if($mode -notin 0..7){throw "Invalid configuration: $mode"}
    $i++
    $file=Join-Path $run.FullName ('{0:d2}-mode-{1}.jsonl' -f $i,$mode)
    # Cool down both matched live-spelling alternatives and combined-on runs.
    $wait=if($mode -in 5,7){$Cooldown}else{0}
    $sw=[Diagnostics.Stopwatch]::StartNew()
    & $exe engine-matrix $fixtures $file $mode $Count $wait
    $exitCode=$LASTEXITCODE
    $sw.Stop()
    $failed=$failed -or ($exitCode -ne 0)
    [pscustomobject]@{run=$i;mode=$mode;exit=$exitCode;wallSeconds=$sw.Elapsed.TotalSeconds;expectedCases=$Count} | ConvertTo-Json -Compress | Add-Content -LiteralPath (Join-Path $run.FullName 'runs.jsonl') -Encoding utf8
}
$summary=foreach($file in (Get-ChildItem -LiteralPath $run.FullName -File -Filter '*-mode-*.jsonl' | Sort-Object Name)){
    $records=@(Get-Content -LiteralPath $file.FullName | ConvertFrom-Json)
    $cases=@($records | Where-Object phase -eq 'case')
    $latency=@($cases.elapsedMs|Sort-Object)
    $expected=@($cases.expected|Where-Object {$_})
    $start=$records | Where-Object phase -eq 'start' | Select-Object -First 1
    $active=$records | Where-Object phase -eq 'active-end' | Select-Object -Last 1
    $cool=$records | Where-Object phase -eq 'cooldown' | Select-Object -Last 1
    [pscustomobject]@{Run=$file.BaseName;Mode=$start.mode;Cases=$cases.Count;Expected=$expected.Count;Top1=@($expected|Where-Object top1).Count;Any=@($expected|Where-Object any).Count;CleanFlagged=@($cases|Where-Object {$_.category -eq 'clean' -and $_.suggestions.Count -gt 0}).Count;ProtectedTouched=@($cases|Where-Object { $_.protectedTouches.Count -gt 0 }).Count;Warnings=@($cases|Where-Object warning).Count;FirstPassMs=$cases[0].elapsedMs;P50ms=if($latency.Count){$latency[[Math]::Ceiling($latency.Count*.50)-1]};P95ms=if($latency.Count){$latency[[Math]::Ceiling($latency.Count*.95)-1]};SampledPeakTotalPrivateMiB=($cases.sampledPeakTotalPrivateMiB|Measure-Object -Maximum).Maximum;HostActivePrivateMiB=$active.metrics.hostPrivateMiB;WorkerActivePrivateMiB=$active.metrics.workerPrivateMiB;HostCpuMs=$active.metrics.hostCpuMs-$start.baseline.hostCpuMs;WorkersCpuMs=$active.metrics.workerCpuMs;HostCooldownPrivateMiB=$cool.metrics.hostPrivateMiB;CooldownWorkers=$cool.metrics.workers}
}
$summary | Export-Csv -LiteralPath (Join-Path $run.FullName 'summary.csv') -NoTypeInformation
$summary | Format-Table Run,Cases,Expected,Top1,Any,CleanFlagged,Warnings,P95ms,SampledPeakTotalPrivateMiB,HostCooldownPrivateMiB,CooldownWorkers -AutoSize
if($failed){exit 1}


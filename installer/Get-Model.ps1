$ErrorActionPreference='Stop'
$base='https://huggingface.co/zazzn/og-gector-bert-en/resolve/fbf135d47616fa5063d59b50040d3928aa841646'
$root=Split-Path -Parent $PSScriptRoot
$bundle=New-Item -ItemType Directory -Force (Join-Path $root 'artifacts/gector-v1')
foreach($line in Get-Content (Join-Path $root 'Redline/bundle.txt')) {
    if($line -notmatch '^([a-f0-9]{64})  ([a-z0-9][a-z0-9_.-]*)$'){throw 'Invalid model manifest entry'}
    $hash,$file=$Matches[1],$Matches[2]
    $path=Join-Path $bundle.FullName $file
    if((Test-Path -LiteralPath $path) -and (Get-FileHash -LiteralPath $path).Hash -eq $hash){continue}
    Invoke-WebRequest "$base/$file" -OutFile "$path.partial" -TimeoutSec 180 -MaximumRetryCount 2
    if((Get-FileHash -LiteralPath "$path.partial").Hash -ne $hash){throw "Mismatch in $file"}
    Move-Item -LiteralPath "$path.partial" -Destination $path -Force
}

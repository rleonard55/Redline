param([string]$Wix=(Join-Path $HOME '.nuget/packages/wixtoolset.sdk/6.0.2/tools/net472/x64/wix.exe'))
$ErrorActionPreference='Stop'
function Get-PayloadDigests([string]$folder){
    Get-ChildItem -LiteralPath $folder -Recurse -File|Get-FileHash|ForEach-Object Hash|Sort-Object
}
foreach($variant in '','-offline'){
    $dir=Join-Path 'artifacts' ('inspect'+$variant+'-'+[guid]::NewGuid().ToString('N'))
    $msi="artifacts/Redline-2.0.6-x64$variant.msi"
    & $Wix msi decompile $msi -x $dir -o "$dir.wxs"
    if($LASTEXITCODE){throw 'Unable to extract installer'}
    $source=Get-PayloadDigests "artifacts/publish$variant"
    $payload=Get-PayloadDigests "$dir/File"
    if($source.Count -ne $payload.Count -or (Compare-Object $source $payload)){throw 'Installer content differs from staging'}
    Write-Host "Matched $($source.Count) files from $msi by SHA-256"
}

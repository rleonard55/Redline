param([string]$Bundle,[string]$Crt,[string]$Source,[switch]$OfflineOnly)
$ErrorActionPreference='Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$root=(Get-Location).Path
$dir=Join-Path $root 'artifacts'
[void](New-Item -ItemType Directory -Force $dir)
$cache=if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path $HOME '.nuget/packages'}
if(!$Crt){
    $Crt=Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\x64\Microsoft.VC143.CRT' -Directory|Sort-Object FullName -Descending|Select-Object -First 1 -ExpandProperty FullName
}
if(!$Crt){throw 'Specify the Visual Studio x64 CRT redistributable directory.'}
$extra=@()
if($Source){$extra+=("-p:RestoreSources="+$Source)}
function Confirm-Result {if($LASTEXITCODE){throw "Tool failed ($LASTEXITCODE)"}}
Push-Location native
try {
    cargo build --release --locked
    Confirm-Result
    cargo about generate --offline about.hbs -o ../artifacts/harper.txt
    Confirm-Result
}finally{Pop-Location}
$publish=Join-Path $dir 'publish'
function Reset-Staging([string]$folder) {
    if(Test-Path -LiteralPath $folder){
        $absolute=(Resolve-Path -LiteralPath $folder).Path
        if($absolute -notin @((Join-Path $dir 'publish'),(Join-Path $dir 'publish-offline')) -or (Get-Item -LiteralPath $absolute).LinkType){throw "Unexpected staging directory"}
        Remove-Item -LiteralPath $absolute -Force -Recurse
    }
}
Reset-Staging $publish
dotnet publish Redline/Redline.csproj -c Release --self-contained true -r win-x64 -p:RestoreLockedMode=true -p:DebugType=none -o $publish @extra
Confirm-Result
Get-ChildItem $publish -Filter '*.lib' | Remove-Item -Force
foreach($name in 'msvcp140.dll','msvcp140_1.dll','vcruntime140.dll','vcruntime140_1.dll'){
    Copy-Item -LiteralPath (Join-Path $Crt $name) -Destination $publish
}
$notices=Join-Path $publish 'THIRD-PARTY-NOTICES.txt'
"Redline 2.0 includes Harper 2.11.0, Microsoft ONNX Runtime 1.24.4, Microsoft Visual C++ Redistributable and .NET 10. The optional OGrammar model is provided with its own Apache 2.0 LICENSE and NOTICE."|Set-Content $notices -Encoding utf8
Get-Content -Raw LICENSE | Add-Content $notices -Encoding utf8
$libraries=(Get-Content -Raw (Join-Path $publish 'Redline.deps.json') | ConvertFrom-Json).libraries.PSObject.Properties.Name
function Get-PackagePath([string]$name) {
    $matchesFound=@($libraries | Where-Object { $_ -like "$name/*" })
    if($matchesFound.Count -ne 1){throw "Expected one $name in Redline.deps.json"}
    return ($matchesFound[0] -replace '^runtimepack\.','')
}
$onnx=Get-PackagePath 'Microsoft.ML.OnnxRuntime'
$core=Get-PackagePath 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64'
$desktop=Get-PackagePath 'runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64'
foreach($file in "$onnx/LICENSE","$onnx/ThirdPartyNotices.txt","$core/LICENSE.TXT","$core/THIRD-PARTY-NOTICES.TXT","$desktop/LICENSE"){
    Get-Content -Raw (Join-Path $cache $file)|Add-Content $notices -Encoding utf8
}
Get-Content -Raw artifacts/harper.txt|Add-Content $notices -Encoding utf8
function New-Package([string]$variant){
    dotnet build installer/Redline.wixproj -c Release --no-incremental "-p:IntermediateOutputPath=obj/Release$variant/" "-p:Variant=$variant" -o $dir @extra
    Confirm-Result
    $msi=Join-Path $dir "Redline-2.0.4-x64$variant.msi"
    (Get-FileHash $msi).Hash|Set-Content "$msi.sha256" -Encoding ascii
}
if(!$OfflineOnly){New-Package ''}
if($Bundle){
    Reset-Staging "$publish-offline"
    Copy-Item -LiteralPath $publish -Destination "$publish-offline" -Recurse
    $dest=New-Item -ItemType Directory -Path "$publish-offline/gector-v1"
    foreach($line in Get-Content Redline/bundle.txt){
        $hash,$file=$line -split '  '
        $item=Join-Path $Bundle $file
        if((Get-FileHash -LiteralPath $item).Hash -ne $hash){throw "Invalid model file $file"}
        Copy-Item -LiteralPath $item -Destination $dest.FullName
    }
    New-Package '-offline'
}

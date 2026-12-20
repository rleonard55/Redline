param([Parameter(Mandatory)][string]$Destination, [string]$Crt)
$ErrorActionPreference='Stop'
if(!$Crt){
    $Crt=Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\x64\Microsoft.VC14*.CRT' -Directory |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if(!$Crt){throw 'Specify the Visual Studio x64 CRT redistributable directory.'}
foreach($name in 'msvcp140.dll','msvcp140_1.dll','vcruntime140.dll','vcruntime140_1.dll'){
    Copy-Item -LiteralPath (Join-Path $Crt $name) -Destination $Destination
}

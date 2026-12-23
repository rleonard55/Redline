param([string]$Previous)
$ErrorActionPreference='Stop'
$msi=New-Object -ComObject WindowsInstaller.Installer
function Get-Rows($db,[string]$sql,[int]$columns){
    $view=$db.OpenView($sql)
    [void]$view.Execute()
    while($record=$view.Fetch()){
        $row=@();for($i=1;$i -le $columns;$i++){$row+=$record.StringData($i)}
        Write-Output -NoEnumerate $row
    }
    [void]$view.Close()
}
function Inspect-Package([string]$file, [switch]$IsPrevious) {
    $db=$msi.OpenDatabase((Resolve-Path -LiteralPath $file).Path,0)
    $properties=@{}
    Get-Rows $db 'SELECT `Property`, `Value` FROM `Property`' 2|ForEach-Object {$properties[$_[0]]=$_[1]}
    if($properties.UpgradeCode -ne '{28A90438-1D75-4474-8643-69FBD4944DE3}' -or $properties.ALLUSERS -eq '1'){throw 'Wrong MSI identity or scope'}
    if(!$IsPrevious){
        if($properties.ProductVersion -ne '2.0.6'){throw 'Unexpected MSI product version'}
        if($properties.ARPPRODUCTICON -ne 'RedlineIcon'){throw 'Missing installed apps icon reference'}
        $icons=@(Get-Rows $db 'SELECT `Name` FROM `Icon`' 1)
        if($icons.Count -ne 1 -or $icons[0][0] -ne 'RedlineIcon'){throw 'Missing original MSI icon'}
        $links=@(Get-Rows $db 'SELECT `Icon_` FROM `Shortcut`' 1)
        if($links.Count -ne 1 -or $links[0][0] -ne 'RedlineIcon'){throw 'Missing shortcut icon'}
        $versions=@{}
        Get-Rows $db 'SELECT `FileName`, `Version` FROM `File`' 2|ForEach-Object {$versions[($_[0] -split '\|')[-1]]=$_[1]}
        foreach($name in 'Redline.exe','Redline.dll'){
            if($versions[$name] -ne '2.0.6.0'){throw "Unexpected version for $name"}
        }
        Write-Host 'Verified shortcut and ARP icon references and file revision 2.0.6.0'
    }
    $steps=@{}
    Get-Rows $db 'SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`' 2|ForEach-Object {$steps[$_[0]]=[int]$_[1]}
    if($steps.RemoveExistingProducts -le $steps.InstallExecute -or $steps.RemoveExistingProducts -ge $steps.InstallFinalize){throw 'Wrong removal order'}
    $ids=@{}
    Get-Rows $db 'SELECT `Component`,`ComponentId` FROM `Component`' 2 |ForEach-Object {$ids[$_[0]]=$_[1]}
    $files=@{}
    Get-Rows $db 'SELECT `FileName`,`Component_` FROM `File`' 2|ForEach-Object {$files[($_[0] -split '\|')[-1]]=$ids[$_[1]]}
    Write-Host "$file version $($properties.ProductVersion) Redline.exe $($files['Redline.exe'])"
    return $files
}
if($Previous){$old=Inspect-Package $Previous -IsPrevious}
foreach($variant in '','-offline'){
    $path="artifacts/Redline-2.0.6-x64$variant.msi"
    $files=Inspect-Package $path
    if($Previous -and $old['Redline.exe'] -ne $files['Redline.exe']){throw 'Different executable component'}
    foreach($name in 'Redline.exe','coreclr.dll','PresentationFramework.dll','onnxruntime.dll','vcruntime140.dll','msvcp140.dll','redline-rules.exe','THIRD-PARTY-NOTICES.txt'){
        if(!$files.ContainsKey($name)){throw "Missing $name"}
    }
    if($variant){
        Get-Content Redline/bundle.txt|ForEach-Object {if(!$files.ContainsKey($_.Substring(66))){throw 'Missing offline assets'}}
    }elseif($files.ContainsKey('model.int8.onnx')){throw 'Unexpected bundled model'}
    if((Get-FileHash $path).Hash -ne (Get-Content "$path.sha256")){throw 'Checksum failure'}
    Write-Host "Verified $($files.Count) distinct file names and upgrade order"
}

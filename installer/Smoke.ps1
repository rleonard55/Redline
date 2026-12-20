param([string]$Path='artifacts/publish-offline')
$ErrorActionPreference='Stop'
$path=(Resolve-Path $Path).Path
foreach($f in 'coreclr.dll','hostfxr.dll','hostpolicy.dll','PresentationFramework.dll','msvcp140_1.dll','vcruntime140_1.dll','onnxruntime.dll','redline-rules.exe'){
    if(!(Test-Path (Join-Path $path $f))){throw "Missing $f"}
}
function Invoke-LocalCheck([string]$exe,[string]$arguments,[string]$inputLine){
    $config=New-Object Diagnostics.ProcessStartInfo
    $config.FileName=Join-Path $path $exe
    $config.WorkingDirectory=$path
    $config.Arguments=$arguments
    $config.UseShellExecute=$false
    $config.CreateNoWindow=$true
    $config.RedirectStandardInput=$true
    $config.RedirectStandardOutput=$true
    $config.EnvironmentVariables['PATH']="$env:WINDIR\System32"
    $config.EnvironmentVariables['DOTNET_ROOT']=Join-Path $path 'no-runtime'
    $config.EnvironmentVariables['DOTNET_MULTILEVEL_LOOKUP']='0'
    $p=[Diagnostics.Process]::Start($config)
    try{
        $p.StandardInput.WriteLine($inputLine)
        $p.StandardInput.Close()
        if(!$p.WaitForExit(20000)){throw 'Worker timed out'}
        if($p.ExitCode){throw "Worker exit $($p.ExitCode)"}
        return $p.StandardOutput.ReadToEnd()
    }finally{if(!$p.HasExited){$p.Kill()};$p.Dispose()}
}
$grammar=Invoke-LocalCheck 'Redline.exe' '--grammar gector-v1' '"The files is ready."'
if($grammar -notmatch '"are"'){throw 'ONNX response failed'}
$harper=Invoke-LocalCheck 'redline-rules.exe' '' '"This is is the the example."'
if($harper.Length -lt 8){throw 'Harper response failed'}
Write-Host 'Both packaged workers produced suggestions with a restricted PATH and no configured .NET root.'

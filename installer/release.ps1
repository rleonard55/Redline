# Run with PowerShell 7 from a clean, pushed main after release approval.
param([switch]$Draft, [string]$Notes, [string]$NotesFile, [switch]$WithOffline)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$repo='rleonard55/Redline'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if($Notes -and $NotesFile){throw 'Choose either Notes or NotesFile'}
    if($NotesFile){$NotesFile=(Resolve-Path -LiteralPath $NotesFile).Path}
    $version=([xml](Get-Content -Raw Redline/Redline.csproj)).Project.PropertyGroup.Version
    if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid version'}
    $tag="v$version"
    if((git branch --show-current) -ne 'main' -or (git status --porcelain)){throw 'Use a clean main checkout'}
    $commit=git rev-parse HEAD
    if((gh api "repos/$repo/commits/main" --jq .sha) -ne $commit){throw 'Push main first'}
    if(git tag --list $tag){throw "Tag $tag already exists"}
    $options=@{}
    if($WithOffline){
        & ./installer/Get-Model.ps1
        $options.Bundle=(Resolve-Path artifacts/gector-v1).Path
    }
    & ./installer/Build.ps1 @options
    $assets=@("artifacts/Redline-$version-x64.msi",'artifacts/publish/THIRD-PARTY-NOTICES.txt')
    if($WithOffline){
        & ./installer/Verify.ps1
        & ./installer/Smoke.ps1
        & ./installer/ComparePayload.ps1
        $assets+="artifacts/Redline-$version-x64-offline.msi"
    }
    if((git status --porcelain) -or (git rev-parse HEAD) -ne $commit){throw 'Source changed during packaging'}
    $argsList=@('--repo',$repo,'--title',"Redline $version",'--draft','--verify-tag')
    if($NotesFile){$argsList+=@('--notes-file',$NotesFile)}
    elseif($Notes){$argsList+=@('--notes',$Notes)}
    else{$argsList+='--generate-notes'}
    git tag -a $tag $commit -m "Redline $version"
    git push "https://github.com/$repo.git" "refs/tags/$tag"
    gh release create $tag @assets @argsList
    $uploaded=(gh release view $tag --repo $repo --json assets | ConvertFrom-Json).assets
    foreach($path in $assets){
        $name=Split-Path $path -Leaf
        $digest=($uploaded | Where-Object name -eq $name).digest
        if($digest -ne "sha256:$((Get-FileHash $path).Hash)"){throw "Check draft asset $name"}
    }
    if(!$Draft){gh release edit $tag --repo $repo --draft=false --latest}
} finally { Pop-Location }

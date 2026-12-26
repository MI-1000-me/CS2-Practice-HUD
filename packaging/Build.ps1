#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$DotNet9='dotnet',
    [string]$DotNet10='dotnet',
    [string]$Kit=$env:HUD_WIDGET_KIT,
    [string]$CS2ApiDir=$env:CS2ApiDir,
    [version]$Version,
    [switch]$IncludeDiagnostics
)
$ErrorActionPreference='Stop'
if(!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64'){
    throw 'Use x64 PowerShell on Windows.'
}
$repo=Split-Path $PSScriptRoot
if(!$Kit -or !$CS2ApiDir){ throw 'Supply -Kit and -CS2ApiDir. See docs/packaging.md.' }
$Kit=(Resolve-Path -LiteralPath $Kit).Path
$CS2ApiDir=(Resolve-Path -LiteralPath $CS2ApiDir).Path
$api=[Reflection.AssemblyName]::GetAssemblyName("$CS2ApiDir\CounterStrikeSharp.API.dll").Version.ToString()
if(!(Test-Path -LiteralPath "$Kit\Projection\Microsoft.Gaming.XboxGameBar.Private.cs")){throw 'Generate the WinRT projection first.'}
. "$PSScriptRoot\Release.ps1"
$live=Join-Path (Split-Path $repo) 'CS2 Practice HUD 发布版'
$build=Join-Path $repo '.local\build'
if($live -eq $repo){ throw 'The source folder cannot be the release folder.' }
foreach($path in @((Split-Path $repo),$repo,"$repo\.local",$build)){
    if(Test-Path -LiteralPath $path){ Assert-HudDirectory $path }
}
$last=if(Test-Path -LiteralPath $live){ Test-HudInventory $live }
# Continue numbering when migrating an existing checkout to the new layout.
if(!$last -and (Test-Path -LiteralPath "$repo\outputs\releases")){
    $last=Get-ChildItem -Directory -LiteralPath "$repo\outputs\releases" |
        Where-Object Name -Match '^\d+\.\d+\.\d+\.\d+$' |
        ForEach-Object { [version]$_.Name } | Sort-Object -Descending | Select-Object -First 1
}
if(!$Version){
    $today=[version](Get-Date -Format 'yyyy.M.d.1')
    $Version=if($last -and $last -ge $today){ [version]($last.ToString(3)+'.'+($last.Revision+1)) }else{ $today }
}
if($Version.Revision -lt 0 -or $Version.Major -lt 1 -or ($Version.ToString().Split('.') | Where-Object {[int]$_ -ge 65535})){
    throw 'Use a four-part Windows version with components below 65535.'
}
if($last -and $Version -le $last){throw "Version must be higher than $last"}
$stage=Join-Path $build ("pack-"+[guid]::NewGuid().ToString('N'))
$next="$stage\next"
$bundle="$next\组件"
$result="$next\安装包"
[void][IO.Directory]::CreateDirectory($result)
[void][IO.Directory]::CreateDirectory($bundle)
function Publish-HudProject([string]$sdk,[string]$project,[string]$number,[string]$destination,[string[]]$names,[string[]]$options=@()){
    $raw=Join-Path $stage ("publish-"+(Split-Path $project -Leaf))
    $params=@('publish',(Join-Path $repo $project),'-c','Release','-o',$raw,'--artifacts-path',"$raw-artifacts",'--self-contained','false',
        "-p:Version=$number",'-p:UseSharedCompilation=false','-p:DebugType=None','-p:NuGetAudit=false',
        "-p:RestoreSources=$Kit",'-p:PlatformTarget=x64','-v:q')+$options
    & $sdk @params
    if($LASTEXITCODE){ throw "Publish failed: $project" }
    [void][IO.Directory]::CreateDirectory($destination)
    foreach($name in $names){ Copy-Item -LiteralPath "$raw\$name" -Destination $destination }
}
function Get-HudFiles([string]$path){
    $files=[ordered]@{}
    foreach($file in Get-ChildItem -LiteralPath $path -File | Sort-Object Name){
        $files[$file.Name]=(Get-FileHash -LiteralPath $file.FullName).Hash
    }
    return $files
}
function Compress-HudFolder([string]$dir,[string]$zip){
    [IO.Compression.ZipFile]::CreateFromDirectory($dir,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
}
function Get-HudModuleVersion([string]$file){
    $match=[regex]::Match((Get-Content -Raw -LiteralPath "$repo\$file"),'ModuleVersion\s*=>\s*"(\d+\.\d+\.\d+)"')
    if(!$match.Success){throw "Missing ModuleVersion in $file"}
    return $match.Groups[1].Value
}
function Get-HudProtocol([string]$file,[string]$prefix){
    $code=Get-Content -LiteralPath "$repo\src\Transport\$file.cs" -Raw
    $match=[regex]::Match($code,[regex]::Escape($prefix)+'\.v([0-9]+)"')
    if(!$match.Success){ throw "Missing pipe version in $file" }
    return [int]$match.Groups[1].Value
}
$desktop="$bundle\Desktop"
$training="$bundle\Training\PracticeHud.ServerPlugin"
$plugin=Get-HudModuleVersion 'src\ServerPlugin\PracticeHudPlugin.cs'
$apiOpt=@("-p:CS2ApiDir=$CS2ApiDir")
$previousHome=$env:DOTNET_CLI_HOME
try {
    $env:DOTNET_CLI_HOME=Join-Path $build 'cli'
    $sdk9=& $DotNet9 --version
    $sdk10=& $DotNet10 --version
    Write-Host "Desktop SDK $sdk9 / widget & plugin SDK $sdk10 / CounterStrikeSharp API $api"
    Publish-HudProject $DotNet9 'src\Desktop' $Version $desktop @(
        'PracticeHud.Desktop.exe','PracticeHud.Desktop.dll','PracticeHud.Desktop.deps.json',
        'PracticeHud.Desktop.runtimeconfig.json','PracticeHud.Core.dll','PracticeHud.Transport.dll','PracticeHud.GameEnvironment.dll')
    Publish-HudProject $DotNet10 'src\ServerPlugin' $plugin $training @(
        'PracticeHud.ServerPlugin.dll','PracticeHud.ServerPlugin.deps.json') $apiOpt
    $catalog=[ordered]@{
        Desktop=@{Version=$Version.ToString();Files=Get-HudFiles $desktop}
        Training=@{Version=$plugin;Files=Get-HudFiles $training}
        Api=$api; GameWire=Get-HudProtocol 'Wire' 'CS2PracticeHud'; WidgetWire=Get-HudProtocol 'WidgetWire' 'CS2PracticeHud.Widget'
    }
    $catalog | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$result\release.json" -Encoding utf8NoBOM
    Publish-HudProject $DotNet9 'packaging\Setup' $Version $bundle @(
        'Setup.exe','Setup.dll','Setup.deps.json','Setup.runtimeconfig.json','PracticeHud.GameEnvironment.dll') @("-p:CatalogPath=$result\release.json")
    Copy-Item -LiteralPath "$PSScriptRoot\使用说明.txt" -Destination $bundle
    Compress-HudFolder $bundle "$result\CS2PracticeHUD-$Version-win-x64.zip"
    Compress-HudFolder $desktop "$result\Desktop-$Version-win-x64.zip"
    Compress-HudFolder "$bundle\Training" "$result\PracticeHud.ServerPlugin-$plugin.zip"

    $widget="$stage\Widget"
    Publish-HudProject $DotNet10 'src\GameBarWidget' $Version $widget @(
        'PracticeHud.Widget.exe','PracticeHud.Widget.dll','PracticeHud.Widget.deps.json','PracticeHud.Widget.runtimeconfig.json',
        'Microsoft.Gaming.XboxGameBar.dll','Microsoft.Gaming.XboxGameBar.pri','Microsoft.Windows.SDK.NET.dll',
        'Microsoft.Windows.UI.Xaml.dll','WinRT.Runtime.dll') @("-p:Kit=$Kit")
    & "$PSScriptRoot\Widget.ps1" -Kit $Kit -Stage $widget -Desktop $desktop -Version $Version -Destination "$result\GameBar-$Version-unsigned.msix"

    if($IncludeDiagnostics){
        $diag=Get-HudModuleVersion 'src\Diagnostics\AccuracyProbe.cs'
        $dev="$stage\Development"
        Publish-HudProject $DotNet10 'src\Diagnostics' $diag "$stage\dev\PracticeHud.Diagnostics" @(
            'PracticeHud.Diagnostics.dll','PracticeHud.Diagnostics.deps.json') $apiOpt
        [void][IO.Directory]::CreateDirectory($dev)
        Compress-HudFolder "$stage\dev" "$dev\PracticeHud.Diagnostics-$diag.zip"
    }
    $files=Get-HudFiles $result
    $files.GetEnumerator() | ForEach-Object { "$($_.Value)  $($_.Key)" } | Set-Content -LiteralPath "$result\SHA256SUMS.txt" -Encoding ascii
    # Direct all build intermediates into this run's private scratch directory.
    $tests="$stage\tests"
    & $DotNet9 build "$repo\tests\PackagingChecks" -c Release -o $tests --artifacts-path "$stage\test-artifacts" -p:UseSharedCompilation=false -p:NuGetAudit=false "-p:RestoreSources=$Kit" -v:q
    if($LASTEXITCODE){throw 'Packaging checks did not build'}
    & "$tests\PackagingChecks.exe" "$result"
    if($LASTEXITCODE){throw 'Isolated release checks failed'}
    & "$repo\tests\PackagingChecks\ReleaseChecks.ps1"
    New-HudEntries $next
    Publish-HudRelease $repo $stage $Version
    Write-Host "发布目录：$live"

    if($IncludeDiagnostics){
        $developer=Join-Path $repo '.local\development'
        [void][IO.Directory]::CreateDirectory($developer)
        Assert-HudDirectory $developer
        [IO.File]::Move("$dev\PracticeHud.Diagnostics-$diag.zip","$developer\PracticeHud.Diagnostics.zip",$true)
    }
} finally {
    $env:DOTNET_CLI_HOME=$previousHome
    # A failed restoration must never discard the previous release.
    if(Test-Path -LiteralPath "$stage\previous"){
        Write-Warning "保留上次发布目录，需手动核对：$stage\previous"
    } elseif(Test-Path -LiteralPath $stage){
        $scratch=Get-Item -LiteralPath $stage -Force
        if($scratch.Parent.FullName -eq $build -and $scratch.Name -match '^pack-[0-9a-f]{32}$' -and
           !($scratch.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
           !(Get-ChildItem -LiteralPath $stage -Recurse -Force -Attributes ReparsePoint)){
            Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
        }
    }
}

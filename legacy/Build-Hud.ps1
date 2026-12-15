# Offline build in the original workspace, using PowerShell 7.
param([switch]$WidgetOnly)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$kit=(Resolve-Path work\widget-kit).Path
$gb="$kit\microsoft.gaming.xboxgamebar.7.3.2607010"
$sdk=(Resolve-Path work\dotnet10).Path
$env:DOTNET_CLI_HOME=(Resolve-Path work\dotnet-home).Path
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1'
$env:MSBUILDDISABLENODEREUSE='1'
$env:NUGET_CERT_REVOCATION_MODE='offline'
& "$kit\microsoft.windows.cswinrt.2.2.0\cswinrt.exe" -input "$env:windir\System32\WinMetadata" "$gb\lib\uap10.0" "$gb\private" -include Microsoft.Gaming.XboxGameBar -output "$kit\Projection" -target net8.0
if($LASTEXITCODE){throw 'Projection failed'}
$projects=if($WidgetOnly){'src\DesktopHost','src\GameBarWidget'}else{'src\ServerPlugin','src\DesktopHost','src\GameBarWidget','tests\CoreChecks'}
foreach($project in $projects){
    Write-Output $project
    & "$sdk\dotnet.exe" build $project -c Release -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false "-p:RestoreSources=$kit" -v:q
    if($LASTEXITCODE){throw "Compilation failed in $project"}
}
if(!$WidgetOnly){
    & "$env:ProgramFiles\dotnet\dotnet.exe" tests\CoreChecks\bin\Release\net8.0\CoreChecks.dll
    if($LASTEXITCODE){throw 'Checks failed'}
}
$stage=(New-Item -ItemType Directory -Force -Path "work\hud-stage-$([Guid]::NewGuid().ToString('N').Substring(0,8))").FullName
Write-Output $stage
$companion=(New-Item -ItemType Directory -Path "$stage\DesktopHost").FullName
Get-ChildItem src\DesktopHost\bin\Release\net8.0-windows -File | Where-Object Extension -in '.dll','.exe','.json' | Copy-Item -Destination $companion
Get-ChildItem src\GameBarWidget\bin\Release\net10.0 -File | Where-Object Extension -in '.dll','.exe','.json','.pri' | Copy-Item -Destination $stage
Copy-Item "$gb\lib\uap10.0\*.winmd","$gb\private\*.winmd" -Destination $stage
Copy-Item "$gb\license.txt" "$stage\GameBarLicense.txt"
Copy-Item "$kit\microsoft.windows.cswinrt.2.2.0\LICENSE" "$stage\CsWinRTLicense.txt"
Copy-Item "$sdk\LICENSE.txt","$sdk\ThirdPartyNotices.txt" -Destination $stage
# Bundle the existing SDK's x64 runtime, without downloading another runtime pack.
$runtime="$sdk\shared\Microsoft.NETCore.App\10.0.16"
Copy-Item "$runtime\*.dll","$sdk\host\fxr\10.0.16\hostfxr.dll" -Destination $stage
$cfgFile="$stage\PracticeHud.Widget.runtimeconfig.json"
$cfg=Get-Content $cfgFile -Raw | ConvertFrom-Json -AsHashtable
$cfg.runtimeOptions.Remove('framework')
$cfg.runtimeOptions.includedFrameworks=@(@{name='Microsoft.NETCore.App';version='10.0.16'})
$cfg | ConvertTo-Json -Depth 12 | Set-Content $cfgFile -Encoding utf8NoBOM
$depsFile="$stage\PracticeHud.Widget.deps.json"
$deps=Get-Content $depsFile -Raw | ConvertFrom-Json -AsHashtable
$core=Get-Content "$runtime\Microsoft.NETCore.App.deps.json" -Raw | ConvertFrom-Json -AsHashtable
$rid=$core.runtimeTarget.name
foreach($entry in $deps.targets[$deps.runtimeTarget.name].GetEnumerator()){$core.targets[$rid][$entry.Key]=$entry.Value}
foreach($entry in $deps.libraries.GetEnumerator()){$core.libraries[$entry.Key]=$entry.Value}
$core | ConvertTo-Json -Depth 18 | Set-Content $depsFile -Encoding utf8NoBOM
# Use the IIDs from the installed WinMD, including revisions newer than the SDK example.
$projection=Get-Content -Raw "$kit\Projection\Microsoft.Gaming.XboxGameBar.Private.cs"
$interfaces=[regex]::Matches($projection,'\[Guid\("([0-9A-Fa-f-]{36})"\)\][^\r\n]*\r?\n\s+public interface (IXbox\w+)')
if($interfaces.Count -lt 20){throw 'Game Bar interface metadata missing'}
$proxies=foreach($m in $interfaces){
    '<Interface Name="Microsoft.Gaming.XboxGameBar.Private.'+$m.Groups[2].Value+'" InterfaceId="'+$m.Groups[1].Value+'"/>'
}
$stream=[IO.File]::OpenRead("$stage\Microsoft.Gaming.XboxGameBar.winmd")
$pe=[Reflection.PortableExecutable.PEReader]::new($stream)
try {
    $r=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $classes=foreach ($h in $r.TypeDefinitions){
        $t=$r.GetTypeDefinition($h)
        if($t.Attributes -band [Reflection.TypeAttributes]::Interface){continue}
        $names=foreach($v in $t.GetCustomAttributes()){
            $ca=$r.GetCustomAttribute($v)
            $cr=$r.GetMemberReference([Reflection.Metadata.MemberReferenceHandle]$ca.Constructor)
            $r.GetString($r.GetTypeReference([Reflection.Metadata.TypeReferenceHandle]$cr.Parent).Name)
        }
        if($names -match 'Activatable|Static|Composable'){
            '<ActivatableClass ActivatableClassId="'+$r.GetString($t.Namespace)+'.'+$r.GetString($t.Name)+'" ThreadingModel="both"/>'
        }
    }
} finally {$pe.Dispose(); $stream.Dispose()}
$template=Get-Content src\GameBarWidget\Package.template.xml -Raw
$template.Replace('<!--CLASSES-->',($classes -join " ")).Replace('<!--PROXIES-->',($proxies -join " ")) | Set-Content "$stage\AppxManifest.xml" -Encoding utf8NoBOM
Add-Type -AssemblyName System.Drawing
foreach($size in 44,50,150){
    $bmp=[Drawing.Bitmap]::new($size,$size)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.Clear([Drawing.Color]::FromArgb(255,17,23,34))
    $g.ScaleTransform($size/100,$size/100)
    $g.FillRectangle([Drawing.Brushes]::Turquoise,38,22,24,25)
    foreach($x in 10,38,66){$g.FillRectangle([Drawing.Brushes]::WhiteSmoke,$x,52,24,25)}
    $bmp.Save("$stage\Logo$size.png",[Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose()
    $bmp.Dispose()
}
$null=New-Item -ItemType Directory -Force "$stage\GameBar"
Copy-Item "$stage\Logo44.png" "$stage\GameBar\Logo.png"
$test=Start-Process -FilePath "$stage\PracticeHud.Widget.exe" -ArgumentList '--check-build' -WindowStyle Hidden -PassThru
if(!$test.WaitForExit(12000) -or $test.ExitCode -ne 0){throw "Widget startup test failed $($test.ExitCode)"}
Write-Output 'Widget runtime check OK'
$nonce=[Guid]::NewGuid().ToString("N")
$hostTest=Start-Process -FilePath "$companion\PracticeHud.DesktopHost.exe" -ArgumentList '--check-bridge',$nonce -WindowStyle Hidden -PassThru
$widgetTest=Start-Process -FilePath "$stage\PracticeHud.Widget.exe" -ArgumentList '--check-bridge',$nonce -WindowStyle Hidden -PassThru
if (!$hostTest.WaitForExit(12000) -or !$widgetTest.WaitForExit(12000) -or $hostTest.ExitCode -ne 0 -or $widgetTest.ExitCode -ne 0){throw "IPC check failed, host $($hostTest.ExitCode) widget $($widgetTest.ExitCode)"}
Write-Output 'Widget/desktop pipe check OK'
if(-not ('LocalMsix' -as [type])){Add-Type -Path "$kit\Pack.cs"}
$outDir=(New-Item -ItemType Directory -Force outputs\CS2PracticeHUD-x64).FullName
$msix="$outDir\PracticeHud.Widget.msix"
[LocalMsix]::Pack($stage,$msix)
$archive=[IO.Compression.ZipFile]::OpenRead($msix)
try{
    foreach($entry in 'AppxBlockMap.xml','AppxManifest.xml','PracticeHud.Widget.exe','Microsoft.Gaming.XboxGameBar.dll','Microsoft.Windows.UI.Xaml.dll','coreclr.dll','hostfxr.dll','DesktopHost/PracticeHud.DesktopHost.exe','DesktopHost/PracticeHud.DesktopHost.dll','DesktopHost/PracticeHud.DesktopHost.deps.json','DesktopHost/PracticeHud.DesktopHost.runtimeconfig.json','DesktopHost/PracticeHud.Shared.dll'){
        if(!$archive.GetEntry($entry)){throw "Missing $entry"}
    }
    Write-Output "Unsigned MSIX OK ($($archive.Entries.Count) entries)"
} finally {$archive.Dispose()}
if(!$WidgetOnly){
$pluginDir=New-Item -ItemType Directory -Force "$outDir\PracticeHud.ServerPlugin"
Copy-Item src\ServerPlugin\bin\Release\net10.0\*.dll,src\ServerPlugin\bin\Release\net10.0\*.deps.json -Destination $pluginDir
$desktopDir=New-Item -ItemType Directory -Force "$outDir\DesktopHost"
Get-ChildItem src\DesktopHost\bin\Release\net8.0-windows -File | Where-Object Extension -in '.dll','.exe','.json' | Copy-Item -Destination $desktopDir
}
Copy-Item README.md "$outDir\README.md"
Compress-Archive -LiteralPath $outDir -DestinationPath outputs\CS2PracticeHUD-x64.zip -Force -CompressionLevel Fastest

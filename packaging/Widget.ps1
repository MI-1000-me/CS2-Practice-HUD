# Assemble a developer MSIX using the Windows Appx packaging API.
param([string]$Kit,[string]$Stage,[string]$Desktop,[string]$Destination,[string]$Version)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$gb=Join-Path $Kit 'microsoft.gaming.xboxgamebar.7.3.2607010'
Copy-Item -LiteralPath $Desktop -Destination "$stage\Desktop" -Recurse
Copy-Item "$gb\lib\uap10.0\*.winmd","$gb\private\*.winmd" -Destination $stage
Copy-Item "$gb\license.txt" "$stage\GameBarLicense.txt"
Copy-Item "$Kit\microsoft.windows.cswinrt.2.2.0\LICENSE" "$stage\CsWinRTLicense.txt"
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
if (!$classes -or !$proxies) { throw 'Missing Game Bar registration metadata' }
$template=Get-Content -LiteralPath "$repo\src\GameBarWidget\Package.template.xml" -Raw
[xml]$manifest=$template.Replace('<!--CLASSES-->',($classes -join " ")).Replace('<!--PROXIES-->',($proxies -join " "))
$manifest.Package.Identity.Version=$Version
$manifest.Save("$stage\AppxManifest.xml")
Add-Type -AssemblyName System.Drawing
foreach($size in 44,50,150){
    $icon=[Drawing.Icon]::new("$repo\src\Desktop\Resources\PracticeHud.ico",$size,$size)
    $bitmap=$icon.ToBitmap()
    $resized=[Drawing.Bitmap]::new($bitmap,$size,$size)
    try { $resized.Save("$stage\Logo$size.png",[Drawing.Imaging.ImageFormat]::Png) }
    finally { $resized.Dispose(); $bitmap.Dispose(); $icon.Dispose() }
}
$null=New-Item -ItemType Directory "$stage\GameBar"
Copy-Item "$stage\Logo44.png" "$stage\GameBar\Logo.png"
if(-not ('LocalMsix' -as [type])){ Add-Type -Path "$repo\legacy\work\widget-kit\Pack.cs" }
[LocalMsix]::Pack($stage,$Destination)
$archive=[IO.Compression.ZipFile]::OpenRead($Destination)
try {
    $entry=$archive.GetEntry("AppxManifest.xml")
    $reader=[IO.StreamReader]::new($entry.Open())
    try { [xml]$written=$reader.ReadToEnd() } finally { $reader.Dispose() }
    $group=$written.SelectSingleNode("//*[local-name()='ParameterGroup' and @GroupId='WidgetHost']")
    if($written.Package.Identity.Version -ne $Version -or $group.Parameters -ne '--gamebar-host' -or
       $group.ParentNode.ParentNode.Executable -ne 'Desktop\PracticeHud.Desktop.exe'){ throw 'Desktop registration mismatch' }
    foreach($file in Get-ChildItem -LiteralPath $stage -File -Recurse){
        $name=[IO.Path]::GetRelativePath($stage,$file.FullName).Replace('\','/')
        $entry=$archive.GetEntry($name)
        if(!$entry){ throw "Missing MSIX entry $name" }
        if($name -eq 'AppxManifest.xml'){continue}
        $stream=$entry.Open()
        try { $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if($hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash){ throw "MSIX mismatch $name" }
    }
    if(!$archive.GetEntry('AppxBlockMap.xml')){ throw 'Missing MSIX block map' }
    Write-Host "PASS MSIX ($($archive.Entries.Count) entries), WidgetHost and embedded desktop"
} finally { $archive.Dispose() }

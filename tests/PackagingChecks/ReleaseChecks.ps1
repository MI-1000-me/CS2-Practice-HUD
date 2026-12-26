#requires -Version 7.2
# Exercise file replacement in a private fixture. Real entry points run in the build.
$ErrorActionPreference='Stop'
. "$PSScriptRoot\..\..\packaging\Release.ps1"
# PowerShell 7.2 runs on .NET 6, before Directory.CreateTempSubdirectory.
$root=Join-Path ([IO.Path]::GetTempPath()) ('PracticeHud-Release-'+[guid]::NewGuid().ToString('N'))
$root=(New-Item -ItemType Directory -Path $root -ErrorAction Stop).FullName
$source=Join-Path $root 'project'
$dest=Join-Path $root 'CS2 Practice HUD 发布版'
$temp=Join-Path $source ('.local\build\pack-'+[guid]::NewGuid().ToString('N'))
$pending=Join-Path $temp 'next'
$oldVersion=[version]'2026.1.1.1'
$newVersion=[version]'2026.1.1.2'

function New-TestLayout([string]$Path,[version]$Number) {
    [void][IO.Directory]::CreateDirectory("$Path\安装包")
    [void][IO.Directory]::CreateDirectory("$Path\组件")
    Set-Content -LiteralPath "$Path\启动应用.exe" -Value $Number.ToString()
    Set-Content -LiteralPath "$Path\安装包\$Number.zip" -Value 'fixture'
    @{Desktop=@{Version=$Number.ToString()}} | ConvertTo-Json | Set-Content -LiteralPath "$Path\安装包\release.json"
    @{Format='CS2PracticeHUD/release-1';Entries=@(Get-HudInventory $Path)} |
        ConvertTo-Json | Set-Content -LiteralPath "$Path\组件\目录清单.json"
}

# A controlled post-move failure verifies restoration without running a real application.
function Test-HudEntries([string]$Path) {
    if ($script:failInstalled -and $Path -eq $dest){throw 'simulated launch failure'}
}
function Assert-Blocked([string]$Case,[string]$Reason) {
    try { Publish-HudRelease $source $temp $newVersion }
    catch {
        if ($_.Exception.Message -notlike "*$Reason*") { throw }
        if ((Get-Content -LiteralPath "$dest\启动应用.exe") -ne $oldVersion.ToString()) { throw 'Current release changed' }
        Write-Host "PASS $Case"
        return
    }
    throw "Unexpected replacement: $Case"
}
try {
    New-TestLayout $pending $newVersion
    [void][IO.Directory]::CreateDirectory($dest)
    Set-Content -LiteralPath "$dest\启动应用.exe" -Value $oldVersion.ToString()
    Assert-Blocked 'existing unmanaged folder protected' '未确认由本项目生成'
    New-TestLayout $dest $oldVersion
    Set-Content -LiteralPath "$dest\个人文件.txt" -Value 'keep'
    Assert-Blocked 'personal files protected' '额外文件'
    if ((Get-Content -LiteralPath "$dest\个人文件.txt") -ne 'keep') {throw 'Personal file overwritten'}
    Remove-Item -LiteralPath "$dest\个人文件.txt"
    $lock=[IO.File]::Open("$dest\启动应用.exe",'Open','Read','Read')
    try { Assert-Blocked 'busy release retained' '正在使用' } finally { $lock.Dispose() }
    $script:failInstalled=$true
    Assert-Blocked 'failed activation restores current files' 'simulated launch failure'
    if ((Test-HudInventory $dest) -ne $oldVersion) { throw 'Restoration failed' }
    $script:failInstalled=$false
    Publish-HudRelease $source $temp $newVersion
    if ((Test-HudInventory $dest) -ne $newVersion -or (Test-Path -LiteralPath "$temp\previous") -or
        (Test-Path -LiteralPath "$dest\安装包\$oldVersion.zip")) { throw 'Old release retained' }
    Write-Host 'PASS latest version only'
} finally {
    $fixture=Get-Item -LiteralPath $root -Force
    if ($fixture.Name -like 'PracticeHud-Release-*' -and $fixture.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        !($fixture.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        !(Get-ChildItem -LiteralPath $root -Force -Recurse -Attributes ReparsePoint)) {
        Remove-Item -LiteralPath $fixture.FullName -Recurse -Force
    }
}

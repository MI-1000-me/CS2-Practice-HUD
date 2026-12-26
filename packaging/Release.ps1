# A release owns only the files recorded inside its own inventory.
function Assert-HudDirectory([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "不支持目录链接或非目录路径：$Path"
    }
}

function Get-HudInventory([string]$Path) {
    Assert-HudDirectory $Path
    foreach ($item in (Get-ChildItem -LiteralPath $Path -Force -Recurse | Sort-Object FullName)) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "发布目录中含有链接，已停止：$($item.FullName)"
        }
        $name = [IO.Path]::GetRelativePath($Path,$item.FullName)
        if ($name -eq '组件\目录清单.json') { continue }
        if ($item.PSIsContainer) { "dir $name"; continue }
        $hash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        "$hash $name"
    }
}

function Test-HudInventory([string]$Path) {
    $actual = @(Get-HudInventory $Path)
    $marker = Join-Path $Path '组件\目录清单.json'
    if (!(Test-Path -LiteralPath $marker -PathType Leaf)) {
        throw "已存在同名目录，未确认由本项目生成，已保留：$Path"
    }
    $saved = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
    if ($saved.Format -ne 'CS2PracticeHUD/release-1' -or !$saved.Entries -or
        (Compare-Object $saved.Entries $actual -CaseSensitive)) {
        throw "发布目录有额外文件或内容发生变化，请先核对并移出个人文件：$Path"
    }
    $catalog = Get-Content -LiteralPath "$Path\安装包\release.json" -Raw | ConvertFrom-Json
    return [version]$catalog.Desktop.Version
}

function Test-HudEntries([string]$Path) {
    foreach ($name in '启动应用.exe','安装管理器.exe') {
        $process = Start-Process -FilePath (Join-Path $Path $name) -ArgumentList '--verify' -WindowStyle Hidden -PassThru
        try {
            if (!$process.WaitForExit(30000)) { throw "入口自检超时：$name" }
            if ($process.ExitCode -ne 0) {
                throw "入口自检失败：$name ($($process.ExitCode))"
            }
        } finally { $process.Dispose() }
        Write-Host "PASS $name"
    }
}

function New-HudEntries([string]$Path) {
    $compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $icon = Join-Path $PSScriptRoot '..\src\Desktop\Resources\PracticeHud.ico'
    foreach ($name in '启动应用.exe','安装管理器.exe') {
        $kind = if ($name -eq '启动应用.exe') { 'PANEL' } else { 'SETUP' }
        & $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/define:$kind" "/win32icon:$icon" "/out:$Path\$name" "$PSScriptRoot\Entry.cs"
        if ($LASTEXITCODE) { throw "入口编译失败：$name" }
    }
    $record = [ordered]@{ Format='CS2PracticeHUD/release-1'; Entries=@(Get-HudInventory $Path) }
    $record | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$Path\组件\目录清单.json" -Encoding utf8NoBOM
}

function Publish-HudRelease([string]$Repo,[string]$Stage,[version]$Version) {
    $build = Join-Path $Repo '.local\build'
    $live = Join-Path (Split-Path $Repo) 'CS2 Practice HUD 发布版'
    $next = Join-Path $Stage 'next'
    $old = Join-Path $Stage 'previous'
    $scratch = Get-Item -LiteralPath $Stage -Force
    if ($scratch.Parent.FullName -ne $build -or $scratch.Name -notmatch '^pack-[0-9a-f]{32}$' -or
        $live -eq $Repo -or (Test-Path -LiteralPath $old)) { throw 'Unexpected release path' }
    foreach ($folder in @((Split-Path $Repo),$Repo,"$Repo\.local",$build,$Stage)) { Assert-HudDirectory $folder }
    if ((Test-HudInventory $next) -ne $Version) { throw 'Staged version mismatch' }
    Test-HudEntries $next

    # Only switch after the staged build works. Refuse unowned files and open executables.
    $existing = Test-Path -LiteralPath $live
    if ($existing) {
        if ((Test-HudInventory $live) -ge $Version) { throw 'A current or newer release already exists' }
        $running = Get-Process -Name 'PracticeHud.Desktop','Setup','启动应用','安装管理器' -ErrorAction SilentlyContinue
        foreach ($process in $running) {
            if ($process.Path -and $process.Path.StartsWith("$live\",[StringComparison]::OrdinalIgnoreCase)) {
                throw "发布版正在运行，请先退出：$($process.ProcessName)"
            }
        }
        foreach ($file in Get-ChildItem -LiteralPath $live -Recurse -File -Force) {
            try { [IO.File]::Open($file.FullName,'Open','Read','None').Dispose() }
            catch { throw "发布版文件正在使用，请退出应用后重试：$($file.Name)" }
        }
        [IO.Directory]::Move($live,$old)
    }
    try {
        [IO.Directory]::Move($next,$live)
        try {
            if ((Test-HudInventory $live) -ne $Version) { throw 'Published version mismatch' }
            Test-HudEntries $live
        } catch {
            [IO.Directory]::Move($live,$next)
            throw
        }
    } catch {
        if ($existing -and !(Test-Path -LiteralPath $live)) { [IO.Directory]::Move($old,$live) }
        throw
    }
    if ($existing) {
        # If something changed in the old tree during the swap, leave it for inspection.
        $null = Test-HudInventory $old
        if ((Resolve-Path -LiteralPath $old).Path -ne "$($scratch.FullName)\previous") { throw 'Unexpected backup path' }
        Remove-Item -LiteralPath $old -Recurse -Force
    }
}

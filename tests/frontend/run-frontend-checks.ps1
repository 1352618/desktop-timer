# 前端非交互自测 + GUI 冒烟脚本（C# 5 csc.exe 编译，PowerShell 5.1 / 7 通用，无嵌套 shell）。
# 用法：& .\tests\frontend\run-frontend-checks.ps1
# 退出码：0 = 全部断言与冒烟 PASS 且无残留进程；非 0 = 失败。

[CmdletBinding()]
param(
    [switch]$SkipGuiSmoke
)

$ErrorActionPreference = 'Stop'
if (Get-Variable PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$worktreeRoot = (Resolve-Path -LiteralPath (Join-Path $scriptDir '..\..')).Path
$buildDir = Join-Path $scriptDir '.build'
$mainExe = Join-Path $worktreeRoot '桌面计时器.exe'
$buildScript = Join-Path $worktreeRoot 'build.ps1'

# 路径安全校验：所有临时文件只允许位于本 worktree 的 tests/frontend/.build 内。
$buildDirFull = [System.IO.Path]::GetFullPath($buildDir)
$rootFull = [System.IO.Path]::GetFullPath($worktreeRoot)
if (-not $buildDirFull.StartsWith($rootFull + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "安全中止：自测临时目录不在本工作树内：$buildDirFull"
}
if ($buildDirFull -eq $rootFull -or (Split-Path -Leaf $buildDirFull) -ne '.build') {
    throw "安全中止：自测临时目录名异常：$buildDirFull"
}

function Find-Csc {
    $candidates = @(
        (Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
        (Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    throw '找不到 .NET Framework v4.0.30319 csc.exe'
}

function Get-TimerProcesses {
    param([string]$ExePath)
    $list = @()
    foreach ($p in (Get-Process -Name '桌面计时器' -ErrorAction SilentlyContinue)) {
        try {
            if ($p.Path -and ([System.IO.Path]::GetFullPath($p.Path) -eq [System.IO.Path]::GetFullPath($ExePath))) {
                $list += $p
            }
        } catch { }
    }
    return $list
}

function Remove-BuildDirSafely {
    if (Test-Path -LiteralPath $buildDirFull) {
        $resolved = (Resolve-Path -LiteralPath $buildDirFull).Path
        if ($resolved -ne $buildDirFull -or -not $resolved.StartsWith($rootFull + '\tests\frontend', [StringComparison]::OrdinalIgnoreCase)) {
            throw "清理前路径核验失败，拒绝删除：$resolved"
        }
        Remove-Item -LiteralPath $buildDirFull -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# 记录用户真实 settings.ini 状态，验证自测与冒烟完全不触碰真实配置。
$realIni = Join-Path $env:APPDATA 'DesktopTimer\settings.ini'
$realIniBefore = $null
if (Test-Path -LiteralPath $realIni) {
    $realIniBefore = (Get-Item -LiteralPath $realIni).LastWriteTimeUtc.Ticks
}

$exitCode = 0
$p1 = $null
$p2 = $null
$prevEnvSettings = $env:DESKTOPTIMER_SETTINGS_FILE

try {
    Write-Host "=== [1/3] build.ps1 编译主程序 ==="
    Push-Location -LiteralPath $worktreeRoot
    try {
        & $buildScript
        if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) {
            throw "build.ps1 返回非零退出码 $LASTEXITCODE"
        }
    } finally {
        Pop-Location
    }
    if (-not (Test-Path -LiteralPath $mainExe)) {
        throw "主程序未生成：$mainExe"
    }

    Write-Host "=== [2/3] csc /target:exe 非交互断言自测 ==="
    Remove-BuildDirSafely
    New-Item -ItemType Directory -Path $buildDirFull -Force | Out-Null

    $csc = Find-Csc
    $testExe = Join-Path $buildDirFull 'frontend-checks.exe'
    $relativeSources = @(
        'ITimerEngine.cs',
        'SettingsStore.cs',
        'SingleInstance.cs',
        'TimingCore.cs',
        'ThemePalette.cs',
        'MainForm.Layout.cs',
        'MainForm.Events.cs',
        'NotificationForm.cs',
        'UsageGuideForm.cs',
        'Program.cs'
    )
    $sources = @()
    foreach ($rel in $relativeSources) {
        $full = Join-Path $worktreeRoot $rel
        if (-not (Test-Path -LiteralPath $full)) { throw "缺少源文件：$full" }
        $sources += $full
    }
    $sources += (Join-Path $scriptDir 'FrontendChecks.cs')

    $cscArgs = @(
        '/nologo',
        '/target:exe',
        '/codepage:65001',
        '/main:FrontendChecks',
        '/optimize+',
        '/reference:System.dll',
        '/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll',
        ('/out:' + $testExe)
    )

    $compileOut = & $csc @cscArgs @sources 2>&1
    $compileExit = $LASTEXITCODE
    if ($compileOut) { $compileOut | ForEach-Object { Write-Host $_.ToString() } }
    if ($compileExit -ne 0 -or -not (Test-Path -LiteralPath $testExe)) {
        throw "自测程序编译失败，csc 退出码 $compileExit"
    }

    & $testExe $buildDirFull
    $testExit = $LASTEXITCODE
    if ($testExit -ne 0) {
        throw "前端非交互自测失败，退出码 $testExit"
    }

    if (-not $SkipGuiSmoke) {
        Write-Host "=== [3/3] 非交互 GUI 冒烟（含单实例、自动关闭、关闭到托盘与进程清理）==="
        $env:DESKTOPTIMER_SETTINGS_FILE = Join-Path $buildDirFull 'smoke-a-settings.ini'

        # 3.1 首实例启动并出现主窗口
        $p1 = Start-Process -FilePath $mainExe -WorkingDirectory $worktreeRoot -PassThru
        $deadline = (Get-Date).AddSeconds(6)
        $titleOk = $false
        while ((Get-Date) -lt $deadline) {
            $p1.Refresh()
            if ($p1.HasExited) { throw 'GUI 冒烟首实例意外提前退出' }
            if ($p1.MainWindowHandle -ne [IntPtr]::Zero -and $p1.MainWindowTitle) {
                if ($p1.MainWindowTitle -eq '桌面计时器') { $titleOk = $true; break }
            }
            Start-Sleep -Milliseconds 150
        }
        if (-not $titleOk) { throw ('GUI 冒烟首实例窗口未在预期时间出现或标题不符，当前标题=' + $p1.MainWindowTitle) }
        Write-Host ("  PASS 首实例主窗口已出现，PID=" + $p1.Id + "，标题=" + $p1.MainWindowTitle)

        # 3.2 第二实例触发单实例激活后自行退出，不新开窗口
        $p2 = Start-Process -FilePath $mainExe -WorkingDirectory $worktreeRoot -PassThru
        $p2Exited = $p2.WaitForExit(8000)
        if (-not $p2Exited) {
            throw 'GUI 冒烟第二实例 8 秒内未自行退出（单实例逻辑异常）'
        }
        if ($p2.ExitCode -ne 0) {
            throw ('GUI 冒烟第二实例退出码非 0：' + $p2.ExitCode)
        }
        Start-Sleep -Milliseconds 400
        $runningNow = @(Get-TimerProcesses -ExePath $mainExe)
        if ($runningNow.Count -ne 1 -or $runningNow[0].Id -ne $p1.Id) {
            throw ('GUI 冒烟实例数异常：期望仅剩 PID ' + $p1.Id + '，实际数量=' + $runningNow.Count)
        }
        Write-Host '  PASS 第二实例已发激活信号并退出，系统内本 exe 仅保留 1 个实例'

        # 3.3 非交互自动关闭（3~5 秒内 CloseMainWindow 关闭并确认退出，无确认弹窗卡死）
        $closeOk = $p1.CloseMainWindow()
        if (-not $closeOk) { throw 'GUI 冒烟 CloseMainWindow() 返回 false' }
        $p1Exited = $p1.WaitForExit(5000)
        if (-not $p1Exited) { throw 'GUI 冒烟主窗 5 秒内未退出' }
        Write-Host '  PASS 首实例 5 秒内非交互关闭成功（默认 closeToTray=false 无确认弹窗）'
        $p1 = $null

        # 3.4 关闭到托盘冒烟：预置 closeToTray=true，CloseMainWindow 后应收进托盘而非退出或弹窗卡死
        $smokeBIni = Join-Path $buildDirFull 'smoke-b-settings.ini'
        [System.IO.File]::WriteAllText($smokeBIni, "ui.closeToTray=true`nui.soundEnabled=false`n", (New-Object System.Text.UTF8Encoding($false)))
        $env:DESKTOPTIMER_SETTINGS_FILE = $smokeBIni
        $p1 = Start-Process -FilePath $mainExe -WorkingDirectory $worktreeRoot -PassThru
        $deadline = (Get-Date).AddSeconds(6)
        $shown = $false
        while ((Get-Date) -lt $deadline) {
            $p1.Refresh()
            if ($p1.HasExited) { throw '关闭到托盘冒烟实例启动即退出' }
            if ($p1.MainWindowHandle -ne [IntPtr]::Zero -and $p1.MainWindowTitle -eq '桌面计时器') { $shown = $true; break }
            Start-Sleep -Milliseconds 150
        }
        if (-not $shown) { throw '关闭到托盘冒烟窗口未正常显示' }
        $trayCloseSent = $p1.CloseMainWindow()
        if (-not $trayCloseSent) { throw '关闭到托盘冒烟 CloseMainWindow 返回 false' }
        Start-Sleep -Milliseconds 1500
        $p1.Refresh()
        if ($p1.HasExited) { throw '勾选关闭到托盘后进程却退出了' }
        if ($p1.MainWindowHandle -ne [IntPtr]::Zero) { throw '勾选关闭到托盘后主窗口句柄未隐藏（可能弹出了阻塞确认框）' }
        Write-Host '  PASS 关闭到托盘后台驻留正确（进程仍在、主窗已隐藏、未弹阻塞确认框）'
        # 后台测试实例清理：非交互终止并确认退出
        Stop-Process -Id $p1.Id -Force -ErrorAction SilentlyContinue
        $p1.WaitForExit(5000) | Out-Null
        $p1 = $null

        Start-Sleep -Milliseconds 300
        $leftOver = @(Get-TimerProcesses -ExePath $mainExe)
        if ($leftOver.Count -gt 0) {
            throw ('冒烟结束后存在残留计时器进程数量：' + $leftOver.Count)
        }
        Write-Host '  GUI SMOKE PASSED（无残留计时器进程、无残留置顶提醒窗）'
    }
    else {
        Write-Host '=== [3/3] 已按参数跳过 GUI 冒烟 ==='
    }

    # 验证真实用户 settings.ini 未被测试修改
    $realIniAfter = $null
    if (Test-Path -LiteralPath $realIni) {
        $realIniAfter = (Get-Item -LiteralPath $realIni).LastWriteTimeUtc.Ticks
    }
    if ($realIniBefore -ne $realIniAfter) {
        throw '自测过程中用户真实 settings.ini 的修改时间发生变化（配置隔离失效）'
    }
    Write-Host '  PASS 用户真实 settings.ini 未被读写改动'
}
catch {
    Write-Host ("SELF-CHECK FAILED: " + $_.Exception.Message)
    $exitCode = 1
}
finally {
    # 无论成功失败都确保没有测试拉起的计时器进程残留。
    foreach ($p in @($p2, $p1)) {
        if ($null -ne $p) {
            try {
                if (-not $p.HasExited) {
                    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
                    $p.WaitForExit(3000) | Out-Null
                }
            } catch { }
        }
    }
    Start-Sleep -Milliseconds 200
    $stillLeft = @(Get-TimerProcesses -ExePath $mainExe)
    foreach ($lp in $stillLeft) {
        try { Stop-Process -Id $lp.Id -Force -ErrorAction SilentlyContinue } catch { }
    }
    if ($stillLeft.Count -gt 0) {
        Write-Host ('CLEANUP WARNING: 强制清理了 ' + $stillLeft.Count + ' 个测试残留进程')
        $exitCode = 1
    }

    if ($null -ne $prevEnvSettings) {
        $env:DESKTOPTIMER_SETTINGS_FILE = $prevEnvSettings
    } else {
        Remove-Item Env:DESKTOPTIMER_SETTINGS_FILE -ErrorAction SilentlyContinue
    }

    Remove-BuildDirSafely
    if (Test-Path -LiteralPath $buildDirFull) {
        Write-Host 'CLEANUP WARNING: 临时目录未能完全清理'
        $exitCode = 1
    } else {
        Write-Host '临时目录 tests/frontend/.build 已清理，无残留进程'
    }
}

exit $exitCode

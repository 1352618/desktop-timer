# 桌面计时器 GUI 非交互冒烟测试脚本（QA / 分支 C 所有）
# 严格按 SPEC-qa §3.2：
#   启动 GUI 记录 PID -> 等待 3 秒确认未崩溃退出 -> 验证 MainWindowHandle -ne 0 ->
#   调用 CloseMainWindow() -> 5 秒内确认退出；未退出则 Kill() 并在结果记 WARN（附托盘驻留/弹窗逻辑诊断）。
# 全程不注入鼠标键盘，不点击「开始」，不触发长响铃；绝不杀死测试启动之前就存在的计时器进程。
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ExePath,
    [string]$JsonOut = '',
    [int]$StartupWaitSeconds = 3,
    [int]$CloseTimeoutSeconds = 5,
    [switch]$ExpectCloseToTray
)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)

$report = [ordered]@{
    timestamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
    exePath = $ExePath
    pid = 0
    preExistingPids = @()
    launched = $false
    aliveAfterStartupWait = $false
    mainWindowHandle = 0
    mainWindowHandleHex = '0x0'
    mainWindowTitle = ''
    closeMainWindowReturned = $false
    exitedWithinTimeout = $false
    timeToExitAfterCloseMs = -1
    killed = $false
    stillAliveAfterKill = $false
    mainWindowHandleBeforeKill = 0
    warnings = @()
    errors = @()
    trayLogicNote = '托盘逻辑说明：若程序开启「关闭到托盘」（SettingKeys.CloseToTray = ui.closeToTray）或存在活动计时/提醒导致关闭确认弹窗（YesNo 默认 No）拦截，CloseMainWindow()（WinForms 上报 CloseReason.TaskManagerClosing）可能不会直接退出进程——勾选关到托盘时主窗隐藏驻留托盘（MainWindowHandle 归零但进程存活，属预期行为，需用托盘右键「退出」或 RequestRealExit 真正退出）；无活动计时且未勾关到托盘时应 5 秒内正常退出。默认冒烟通过隔离环境变量 DESKTOPTIMER_SETTINGS_FILE 指向临时 ini 并预置 ui.closeToTray=false 以避免用户真实配置影响判定。'
    settingsIsolated = $false
    tempDirCleanedUp = $false
    result = 'FAIL'   # PASS / WARN / FAIL
    exitCode = 1
}

$proc = $null
$targetPid = 0
$prevEnv = [Environment]::GetEnvironmentVariable('DESKTOPTIMER_SETTINGS_FILE', 'Process')
$smokeTmp = Join-Path $env:TEMP ("dt-qa-smoke-" + [guid]::NewGuid().ToString("N").Substring(0, 10))

function Invoke-SmokeBody {
try {
    $resolved = [System.IO.Path]::GetFullPath($ExePath)
    $report.exePath = $resolved
    if (-not (Test-Path -LiteralPath $resolved)) {
        $report.errors += ("ExePath 不存在: " + $resolved)
        throw $report.errors[0]
    }

    # Pre-existing process guard: never disturb user/previous processes; also avoid SingleInstance early-exit false failure
    $exeStem = [System.IO.Path]::GetFileNameWithoutExtension($resolved)
    $pre = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ProcessName -eq '桌面计时器' -or $_.ProcessName -eq $exeStem
    })
    if ($pre.Count -gt 0) {
        $preIds = @($pre | ForEach-Object { $_.Id })
        $report.preExistingPids = $preIds
        $msg = "检测到测试启动前已有运行中的计时器进程（PID=" + ($preIds -join ',') + "）。为避免误杀用户进程或触发单实例提前退出误判，本次冒烟未启动测试进程。请先关闭已有计时器后重试。"
        $report.errors += $msg
        Write-Output ("SMOKE|FAIL|" + $msg)
        $report.result = 'FAIL'
        $report.exitCode = 1
        return
    }

    New-Item -ItemType Directory -Path $smokeTmp -Force | Out-Null
    $iniPath = Join-Path $smokeTmp 'settings.ini'
    $cttVal = 'false'
    if ($ExpectCloseToTray) { $cttVal = 'true' }
    $iniContent = "# QA smoke isolated ini`nui.closeToTray=$cttVal`nui.soundEnabled=false`nui.topMost=false`n"
    [System.IO.File]::WriteAllText($iniPath, $iniContent, $utf8)
    [Environment]::SetEnvironmentVariable('DESKTOPTIMER_SETTINGS_FILE', $iniPath, 'Process')
    $report.settingsIsolated = $true

    # Start GUI normally (no WindowStyle Hidden so MainWindowHandle is real). Never clicks or types.
    $exeDir = Split-Path -Parent $resolved
    $proc = Start-Process -FilePath $resolved -WorkingDirectory $exeDir -PassThru
    $targetPid = $proc.Id
    $report.pid = $targetPid
    $report.launched = $true
    Write-Output ("SMOKE|INFO|已启动 GUI 进程 PID=" + $targetPid + " Exe=" + $resolved)

    # Wait startup seconds, aborting wait early if process exits prematurely
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $startupMs = [Math]::Max(1, $StartupWaitSeconds) * 1000
    while ($sw.ElapsedMilliseconds -lt $startupMs) {
        $proc.Refresh()
        if ($proc.HasExited) { break }
        Start-Sleep -Milliseconds 150
    }
    $proc.Refresh()
    $report.aliveAfterStartupWait = (-not $proc.HasExited)

    if ($proc.HasExited) {
        $exitC = $null
        try { $exitC = $proc.ExitCode } catch { }
        $msg = "GUI 进程在 ${StartupWaitSeconds}s 启动观察期内提前退出/崩溃（退出码=$exitC），MainWindowHandle 不可用。"
        $report.errors += $msg
        Write-Output ("SMOKE|FAIL|" + $msg)
        $report.result = 'FAIL'
        $report.exitCode = 1
        return
    }
    Write-Output ("SMOKE|INFO|等待 ${StartupWaitSeconds}s 后进程未退出，确认未崩溃")

    # Verify MainWindowHandle != 0 (allow brief handle creation grace up to 3s)
    $handleSw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($handleSw.ElapsedMilliseconds -lt 3000) {
        $proc.Refresh()
        if ($proc.HasExited -or $proc.MainWindowHandle -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 200
    }
    $proc.Refresh()
    $h = $proc.MainWindowHandle
    if (-not $proc.HasExited) {
        $report.mainWindowTitle = $proc.MainWindowTitle
    }
    $report.mainWindowHandle = [int64]$h
    $report.mainWindowHandleHex = ('0x' + $h.ToString('X'))

    if ($h -eq [IntPtr]::Zero -or $proc.HasExited) {
        $msg = "主窗口句柄校验失败：MainWindowHandle=$($report.mainWindowHandleHex) HasExited=$($proc.HasExited)。"
        $report.errors += $msg
        Write-Output ("SMOKE|FAIL|" + $msg)
        $report.result = 'FAIL'
        $report.exitCode = 1
        return
    }
    Write-Output ("SMOKE|INFO|MainWindowHandle=" + $report.mainWindowHandleHex + " 非零，标题='" + $report.mainWindowTitle + "'")

    # CloseMainWindow and verify exit within CloseTimeoutSeconds (default 5s)
    $report.closeMainWindowReturned = $proc.CloseMainWindow()
    $closeSw = [System.Diagnostics.Stopwatch]::StartNew()
    $closeLimitMs = [Math]::Max(1, $CloseTimeoutSeconds) * 1000
    while ($closeSw.ElapsedMilliseconds -lt $closeLimitMs) {
        $proc.Refresh()
        if ($proc.HasExited) { break }
        Start-Sleep -Milliseconds 150
    }
    $proc.Refresh()
    $report.exitedWithinTimeout = $proc.HasExited

    if ($proc.HasExited) {
        $report.timeToExitAfterCloseMs = [int]$closeSw.ElapsedMilliseconds
        $report.result = 'PASS'
        $report.exitCode = 0
        Write-Output ("SMOKE|PASS|CloseMainWindow() 返回 " + $report.closeMainWindowReturned + "，进程在 " + $report.timeToExitAfterCloseMs + "ms 内自行退出（<=" + $closeLimitMs + "ms）")
    } else {
        # Record diagnostic state before Kill
        try { $report.mainWindowHandleBeforeKill = [int64]$proc.MainWindowHandle } catch { }
        $warnMsg = "CloseMainWindow() 后 " + $CloseTimeoutSeconds + "s 内进程未退出（调用返回=" + $report.closeMainWindowReturned + "，关闭尝试后 MainWindowHandle=0x" + $report.mainWindowHandleBeforeKill.ToString('X') + "）。已按 SPEC 对本次测试 PID=" + $targetPid + " 执行 Kill() 并记 WARN。若句柄已归零（窗口隐藏），高度符合「关闭到托盘」或程序驻留逻辑；若句柄非零，需排查是否有模态确认框或后台线程阻塞。"
        $report.warnings += $warnMsg
        Write-Output ("SMOKE|WARN|" + $warnMsg)

        try {
            $proc.Kill()
            $report.killed = $true
            $null = $proc.WaitForExit(3000)
            $proc.Refresh()
            $report.stillAliveAfterKill = (-not $proc.HasExited)
        } catch {
            $report.stillAliveAfterKill = $true
            $report.warnings += ("Kill 异常: " + $_.Exception.Message)
        }
        if ($report.stillAliveAfterKill) {
            $report.errors += "Kill() 后测试进程仍存活，属严重异常。"
            $report.result = 'FAIL'
            $report.exitCode = 1
        } else {
            $report.result = 'WARN'
            $report.exitCode = 0
        }
    }
} catch {
    $report.errors += $_.Exception.Message
    $report.result = 'FAIL'
    $report.exitCode = 1
} finally {
    # Kill ONLY the exact process we started, never any pre-existing process
    if ($proc -ne $null -and $targetPid -ne 0) {
        try {
            $proc.Refresh()
            if (-not $proc.HasExited) {
                $proc.Kill()
                $null = $proc.WaitForExit(3000)
                $report.killed = $true
            }
        } catch { }
        try {
            $leftover = Get-Process -Id $targetPid -ErrorAction SilentlyContinue
            if ($leftover -ne $null) {
                $report.stillAliveAfterKill = $true
                if ($report.result -ne 'FAIL') {
                    $report.errors += ("清理阶段发现本次测试 PID=" + $targetPid + " 仍存在，强制结束并判 FAIL")
                    try { Stop-Process -Id $targetPid -Force -ErrorAction SilentlyContinue } catch { }
                }
            }
        } catch { }
    }

    # Restore environment variable for this process only
    [Environment]::SetEnvironmentVariable('DESKTOPTIMER_SETTINGS_FILE', $prevEnv, 'Process')

    try {
        if (Test-Path -LiteralPath $smokeTmp) {
            Remove-Item -LiteralPath $smokeTmp -Recurse -Force -ErrorAction SilentlyContinue
        }
    } catch { }
    $report.tempDirCleanedUp = (-not (Test-Path -LiteralPath $smokeTmp))

    if ($JsonOut) {
        try {
            $fullJson = [System.IO.Path]::GetFullPath($JsonOut)
            $pDir = Split-Path -Parent $fullJson
            if ($pDir -and -not (Test-Path -LiteralPath $pDir)) { New-Item -ItemType Directory -Path $pDir -Force | Out-Null }
            [System.IO.File]::WriteAllText($fullJson, ($report | ConvertTo-Json -Depth 6), $utf8)
        } catch { }
    }

    if ($report.result -eq 'FAIL') { $report.exitCode = 1 } else { $report.exitCode = 0 }
    Write-Output ("SMOKE|RESULT|" + $report.result + " exitCode=" + $report.exitCode + " tempCleaned=" + $report.tempDirCleanedUp + " WARN数=" + $report.warnings.Count + " ERROR数=" + $report.errors.Count)
    if ($report.warnings.Count -gt 0) {
        Write-Output ("SMOKE|TRAY-NOTE|" + $report.trayLogicNote)
    }
}
}

Invoke-SmokeBody
exit $report.exitCode

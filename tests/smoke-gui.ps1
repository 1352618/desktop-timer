# 桌面计时器 GUI 非交互冒烟测试脚本（QA / 分支 C 所有）
# 严格按 SPEC-qa §3.2 与 Issue #13 检验裁决规则（检验评论 issuecomment-8261337657）：
#   启动 GUI 记录 PID -> 等待 3 秒确认未崩溃退出 -> 验证 MainWindowHandle -ne 0 ->
#   调用 CloseMainWindow() -> CloseTimeoutSeconds（默认 5）秒内确认退出。
# 全程不注入鼠标键盘，不点击「开始」，不触发长响铃；绝不杀死测试启动之前就存在或非本次启动的进程。
#
# 【关闭超时（CloseMainWindow 后超时未退出）A–D 判读规则（QA 检验 agent 裁决）】
#   场景 A：未指定 -ExpectCloseToTray，超时后 MainWindowHandle == 0（主窗已隐藏，符合托盘/后台驻留特征）
#           -> 记 WARN（不加 errors），仍 Kill 本测试实例并清理；Kill 成功且 errors 为空时 result=WARN、exitCode=0。
#   场景 B：未指定 -ExpectCloseToTray，超时后 MainWindowHandle <> 0（主窗既未关闭也未隐藏到托盘）
#           -> 判 FAIL：加入 errors（疑似模态确认框阻塞/关闭失败/UI 卡死），仍尽力 Kill 清理；result=FAIL、exitCode=1。
#   场景 C：显式指定 -ExpectCloseToTray（隔离 ini ui.closeToTray=true），超时未退出（无论句柄归零或非零）
#           -> 记 WARN（不是 PASS，除非自行正常退出才为 PASS），加 warnings 与托盘逻辑说明；Kill 成功且 errors 为空时 exitCode=0。
#   场景 D：无论 A/B/C，只要 Kill 失败或清理后仍存活（stillAliveAfterKill=true）、或 finally 清理后目标仍存活/无法确认已退出
#           -> 一律判 FAIL：加入 errors，result=FAIL，exitCode=1。
#
# 【最终裁决不变量（防假绿）】
#   1. 只要 $report.errors 非空或最终目标仍存活，强制 result='FAIL'、exitCode=1；
#      result='PASS' 必须满足 errors.Count=0、stillAliveAfterKill=false、leftoverDetectedInFinally=false 且超时内自行退出。
#   2. 正常路径中间输出只打 SMOKE|INFO|，最终结论以唯一的 SMOKE|RESULT| 行、JSON 和进程退出码三者一致为准。
#   3. 顺序固定：主体与 finally 清理完成 -> Update-SmokeFinalStatus 归一化 -> 原子写 JSON -> 输出 SMOKE|RESULT| -> exit。
#   4. 进程清理只通过持有的 $proc 句柄对象操作与判活（句柄绑定原进程，不按数字 PID 操作，避免 PID 复用误杀非目标进程）。
#   5. 预存同名目标进程保护（ProcessName == $exeStem）：测桌面计时器.exe 时仍拦截全部同名计时器进程；自测另附真实 WinForms 测试窗体验证正常路径 PASS。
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
    leftoverDetectedInFinally = $false
    mainWindowHandleBeforeKill = 0
    verdictReason = ''
    warnings = @()
    errors = @()
    trayLogicNote = '托盘逻辑说明：若程序开启「关闭到托盘」（SettingKeys.CloseToTray = ui.closeToTray）或存在活动计时/提醒导致关闭确认弹窗（YesNo 默认 No）拦截，CloseMainWindow()（WinForms 上报 CloseReason.TaskManagerClosing）可能不会直接退出进程——勾选关到托盘时主窗隐藏驻留托盘（MainWindowHandle 归零但进程存活，属预期行为，需用托盘右键「退出」或 RequestRealExit 真正退出）；无活动计时且未勾关到托盘时应 5 秒内正常退出。默认冒烟通过隔离环境变量 DESKTOPTIMER_SETTINGS_FILE 指向临时 ini 并预置 ui.closeToTray=false 以避免用户真实配置影响判定。'
    settingsIsolated = $false
    tempDirCleanedUp = $false
    result = 'FAIL'   # PASS / WARN / FAIL（最终结果由 Update-SmokeFinalStatus 统一收口）
    exitCode = 1
}

$proc = $null
$targetPid = 0
$prevEnv = [Environment]::GetEnvironmentVariable('DESKTOPTIMER_SETTINGS_FILE', 'Process')
$smokeTmp = Join-Path $env:TEMP ("dt-qa-smoke-" + [guid]::NewGuid().ToString("N").Substring(0, 10))

function Update-SmokeFinalStatus {
    # 幂等最终一致性兜底：可安全多次调用，保证 result / exitCode / errors / stillAliveAfterKill 一致。
    $errCount = @($script:report.errors).Count
    if ($errCount -gt 0 -or $script:report.stillAliveAfterKill) {
        if ($script:report.result -ne 'FAIL') {
            $script:report.verdictReason = ("最终一致性兜底由 " + $script:report.result + " 纠正为 FAIL：errors 非空（" + $errCount + " 条）或目标仍存活")
        } elseif ([string]::IsNullOrEmpty($script:report.verdictReason)) {
            $script:report.verdictReason = "result 已为 FAIL 或 errors 非空"
        }
        $script:report.result = 'FAIL'
    }
    if ($script:report.result -eq 'FAIL') {
        $script:report.exitCode = 1
    } else {
        # 能走到这里说明 errors 为空且目标已确认退出
        $script:report.exitCode = 0
    }
}

function Write-SmokeJsonAtomic {
    param([string]$Path)
    $fullJson = [System.IO.Path]::GetFullPath($Path)
    $pDir = Split-Path -Parent $fullJson
    if ($pDir -and -not (Test-Path -LiteralPath $pDir)) {
        New-Item -ItemType Directory -Path $pDir -Force | Out-Null
    }
    $tmpJson = Join-Path $pDir ('.' + [System.IO.Path]::GetFileName($fullJson) + '.tmp-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    try {
        $jsonText = $script:report | ConvertTo-Json -Depth 8
        [System.IO.File]::WriteAllText($tmpJson, $jsonText, $utf8)
        Move-Item -LiteralPath $tmpJson -Destination $fullJson -Force -ErrorAction Stop
    } finally {
        if (Test-Path -LiteralPath $tmpJson) {
            Remove-Item -LiteralPath $tmpJson -Force -ErrorAction SilentlyContinue
        }
    }
}

function Invoke-SmokeBody {
try {
    $resolved = [System.IO.Path]::GetFullPath($ExePath)
    $report.exePath = $resolved
    if (-not (Test-Path -LiteralPath $resolved)) {
        $report.errors += ("ExePath 不存在: " + $resolved)
        $report.verdictReason = 'ExePath 不存在'
        throw $report.errors[0]
    }

    # Pre-existing process guard: never disturb user/previous processes; also avoid SingleInstance early-exit false failure.
    # 仅拦截与被测目标同名（ProcessName == $exeStem）的已运行实例——测真实桌面计时器.exe 时 $exeStem 即 '桌面计时器'，保护范围不变；
    # 若显式指定其他独立 GUI 目标测试，不因用户桌面上无关的计时器窗口而误拦（finally 也只通过本次 $proc 句柄操作本测试启动的实例）。
    $exeStem = [System.IO.Path]::GetFileNameWithoutExtension($resolved)
    $pre = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
        $_.ProcessName -eq $exeStem
    })
    if ($pre.Count -gt 0) {
        $preIds = @($pre | ForEach-Object { $_.Id })
        $report.preExistingPids = $preIds
        $msg = "检测到测试启动前已有运行中的同名目标进程（PID=" + ($preIds -join ',') + "）。为避免误杀用户进程或触发单实例提前退出误判，本次冒烟未启动测试进程。请先关闭已有同名目标后重试。"
        $report.errors += $msg
        Write-Output ("SMOKE|FAIL|" + $msg)
        $report.result = 'FAIL'
        $report.exitCode = 1
        $report.verdictReason = '启动前已存在计时器进程，拒绝启动测试'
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
        $report.verdictReason = '启动观察期内提前退出/崩溃'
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
        $report.verdictReason = '主窗口句柄校验失败'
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
        $report.verdictReason = 'CloseMainWindow 后在超时内自行正常退出'
        # 注意：此处仅输出 INFO，最终结论以 finally 清理后统一输出的 SMOKE|RESULT| 为准（防 finally 改判）
        Write-Output ("SMOKE|INFO|CloseMainWindow() 返回 " + $report.closeMainWindowReturned + "，进程在 " + $report.timeToExitAfterCloseMs + "ms 内自行退出（<=" + $closeLimitMs + "ms）")
    } else {
        # 超时分支：先刷新并记录关闭尝试后的主窗句柄，再按检验 agent 裁决的 A/B/C 规则定语义，随后无论 A/B/C 均尽力 Kill（D 覆盖）
        try { $proc.Refresh() } catch { }
        try { $report.mainWindowHandleBeforeKill = [int64]$proc.MainWindowHandle } catch { }
        $handleBeforeKill = $report.mainWindowHandleBeforeKill

        $semanticFail = $false
        if ($ExpectCloseToTray) {
            # 场景 C：显式指定 -ExpectCloseToTray（隔离 ini ui.closeToTray=true），超时未退出记 WARN（不是 PASS）
            $warnMsg = "已指定 -ExpectCloseToTray（隔离 ini ui.closeToTray=true）：CloseMainWindow() 后 " + $CloseTimeoutSeconds + "s 内进程未退出（调用返回=" + $report.closeMainWindowReturned + "，关闭尝试后 MainWindowHandle=0x" + $handleBeforeKill.ToString('X') + "），按托盘/驻留语义记 WARN（场景 C）。"
            $report.warnings += $warnMsg
            $report.verdictReason = '场景C：显式 ExpectCloseToTray 超时未退出，记 WARN'
            Write-Output ("SMOKE|WARN|" + $warnMsg)
        } elseif ($handleBeforeKill -eq 0) {
            # 场景 A：默认预期正常退出，但句柄已归零（窗口已隐藏）符合托盘/隐藏驻留 -> 记 WARN
            $warnMsg = "CloseMainWindow() 后 " + $CloseTimeoutSeconds + "s 内进程未退出（调用返回=" + $report.closeMainWindowReturned + "），但关闭尝试后主窗句柄已归零（0x0），符合隐藏到托盘/后台驻留特征，记 WARN（场景 A）。"
            $report.warnings += $warnMsg
            $report.verdictReason = '场景A：默认参数超时但主窗句柄归零（隐藏驻留），记 WARN'
            Write-Output ("SMOKE|WARN|" + $warnMsg)
        } else {
            # 场景 B：默认预期正常退出且隔离 ini ui.closeToTray=false，但主窗句柄仍非零 -> 判 FAIL
            $semanticFail = $true
            $errCloseMsg = "默认预期正常关闭（未指定 -ExpectCloseToTray 且隔离 ini ui.closeToTray=false），但 CloseMainWindow() 后 " + $CloseTimeoutSeconds + "s 超时且主窗句柄仍非零（0x" + $handleBeforeKill.ToString('X') + "，调用返回=" + $report.closeMainWindowReturned + "），疑似模态确认框阻塞/关闭失败/UI 卡死，判 FAIL（场景 B）。"
            $report.errors += $errCloseMsg
            $report.verdictReason = '场景B：默认预期正常关闭超时且主窗句柄未归零，判 FAIL'
            Write-Output ("SMOKE|FAIL|" + $errCloseMsg)
        }

        # 无论 A/B/C 均尽力 Kill 本次测试实例（只对持有的 $proc 句柄操作）并确认退出
        try {
            $proc.Kill()
            $report.killed = $true
            $null = $proc.WaitForExit(3000)
        } catch {
            $report.warnings += ("Kill/WaitForExit 异常: " + $_.Exception.Message)
        }
        $aliveAfterKill = $true
        try { $proc.Refresh(); $aliveAfterKill = (-not $proc.HasExited) } catch { $aliveAfterKill = $true }
        $report.stillAliveAfterKill = $aliveAfterKill

        # 场景 D：Kill 失败或 Kill 后仍存活，一律加入 errors 判 FAIL（覆盖 A/B/C）
        if ($aliveAfterKill) {
            $report.errors += "Kill() 后测试进程仍存活或 Kill 未能确认终止目标（stillAliveAfterKill=true，场景 D），属严重异常，判 FAIL。"
            $report.result = 'FAIL'
            $report.exitCode = 1
            $report.verdictReason = '场景D：Kill 后目标仍存活/未能确认终止，覆盖原判定判 FAIL'
        } elseif ($semanticFail -or @($report.errors).Count -gt 0) {
            # 场景 B（或主体已产生其他 errors）：即使 Kill 清理成功，也必须保持 FAIL/1
            $report.result = 'FAIL'
            $report.exitCode = 1
        } else {
            # 场景 A / C 且 Kill 成功、目标已消失、errors 为空：result=WARN, exitCode=0
            $report.result = 'WARN'
            $report.exitCode = 0
        }
    }
} catch {
    $report.errors += $_.Exception.Message
    $report.result = 'FAIL'
    $report.exitCode = 1
} finally {
    # 1) 只通过已持有的 $proc 对象句柄清理与判活（句柄绑定原进程，不按数字 PID 做 Get-Process/Stop-Process，杜绝 PID 复用误杀）
    if ($proc -ne $null -and $targetPid -ne 0) {
        $aliveAtFinallyEntry = $false
        try {
            $proc.Refresh()
            $aliveAtFinallyEntry = (-not $proc.HasExited)
        } catch {
            $report.errors += ("finally 首次读取本次测试进程（PID=" + $targetPid + "）状态异常，无法确认已退出: " + $_.Exception.Message)
            $report.result = 'FAIL'
            $report.exitCode = 1
        }

        if ($aliveAtFinallyEntry) {
            # 若主路径曾判 PASS（exitedWithinTimeout=true）却在 finally 仍发现目标存活 -> Issue #13 假绿典型场景，必记 error 判 FAIL
            if ($report.exitedWithinTimeout -and $report.result -eq 'PASS') {
                $report.leftoverDetectedInFinally = $true
                $msg = "清理阶段发现本应已自行退出的本次测试 PID=" + $targetPid + " 仍存在，强制结束并判 FAIL"
                $report.errors += $msg
                $report.result = 'FAIL'
                $report.exitCode = 1
                $report.verdictReason = 'finally 在 PASS 之后发现清理残留，判 FAIL'
                Write-Output ("SMOKE|FAIL|" + $msg)
            }
            try {
                $proc.Kill()
                $report.killed = $true
                $null = $proc.WaitForExit(3000)
            } catch {
                $report.warnings += ("finally Kill 异常（将继续复查目标存活状态）: " + $_.Exception.Message)
            }
        }

        # 最终存活复查（仍只用同一 $proc 句柄，绝不对其他复用 PID 的进程操作）
        $aliveFinal = $true
        $aliveChecked = $true
        try {
            $proc.Refresh()
            $aliveFinal = (-not $proc.HasExited)
        } catch {
            try {
                $aliveFinal = (-not $proc.HasExited)
            } catch {
                $aliveChecked = $false
            }
        }
        if (-not $aliveChecked) {
            $report.stillAliveAfterKill = $true
            $report.errors += ("清理后无法确认本次测试进程（PID=" + $targetPid + "）是否已退出，判 FAIL。")
            $report.result = 'FAIL'
            $report.exitCode = 1
        } elseif ($aliveFinal) {
            $report.stillAliveAfterKill = $true
            $report.errors += ("清理阶段结束本次测试进程（PID=" + $targetPid + "）仍存活未退出，判 FAIL。")
            $report.result = 'FAIL'
            $report.exitCode = 1
        } else {
            $report.stillAliveAfterKill = $false
        }
    }

    # 2) 恢复本进程环境变量
    try {
        [Environment]::SetEnvironmentVariable('DESKTOPTIMER_SETTINGS_FILE', $prevEnv, 'Process')
    } catch {
        $report.warnings += ("恢复 DESKTOPTIMER_SETTINGS_FILE 异常: " + $_.Exception.Message)
    }

    # 3) 清理冒烟临时目录（严格路径前缀校验后才递归删除；清理失败记 errors 判 FAIL，保证 QA 临时目录零残留承诺）
    try {
        $fullSmokeTmp = [System.IO.Path]::GetFullPath($smokeTmp)
        $expectedPrefix = [System.IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\dt-qa-smoke-'
        if (Test-Path -LiteralPath $fullSmokeTmp) {
            if ($fullSmokeTmp.StartsWith($expectedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                Remove-Item -LiteralPath $fullSmokeTmp -Recurse -Force -ErrorAction Stop
            } else {
                throw ("临时目录路径不在预期前缀内，拒绝删除: " + $fullSmokeTmp)
            }
        }
    } catch {
        $report.errors += ("清理冒烟临时目录异常: " + $_.Exception.Message)
        $report.result = 'FAIL'
        $report.exitCode = 1
    }
    $report.tempDirCleanedUp = (-not (Test-Path -LiteralPath $smokeTmp))
    if (-not $report.tempDirCleanedUp) {
        $report.errors += ("冒烟临时目录未能清理干净（仍存在）: " + $smokeTmp)
        $report.result = 'FAIL'
        $report.exitCode = 1
    }

    # 4) 先执行最终一致性归一化，再写 JSON、再输出 SMOKE|RESULT|、最后 exit —— 三者严格同源一致
    Update-SmokeFinalStatus

    if ($JsonOut) {
        try {
            Write-SmokeJsonAtomic -Path $JsonOut
        } catch {
            $jsonErr = $_.Exception.Message
            $report.errors += ("写入 JsonOut 失败: " + $jsonErr)
            $report.result = 'FAIL'
            $report.exitCode = 1
            Write-Output ("SMOKE|FAIL|写入 JsonOut 失败: " + $jsonErr)
            Update-SmokeFinalStatus
            try {
                # 尽力补写一份 FAIL 状态 JSON，避免外部读到上次旧 PASS 结果
                Write-SmokeJsonAtomic -Path $JsonOut
            } catch { }
        }
    }

    Update-SmokeFinalStatus
    Write-Output ("SMOKE|RESULT|" + $report.result + " exitCode=" + $report.exitCode + " tempCleaned=" + $report.tempDirCleanedUp + " WARN数=" + @($report.warnings).Count + " ERROR数=" + @($report.errors).Count)
    if ($report.warnings.Count -gt 0) {
        Write-Output ("SMOKE|TRAY-NOTE|" + $report.trayLogicNote)
    }
}
}

Invoke-SmokeBody
exit $report.exitCode

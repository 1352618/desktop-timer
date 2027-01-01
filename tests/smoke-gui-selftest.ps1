# tests/smoke-gui-selftest.ps1
# GUI 冒烟脚本 smoke-gui.ps1 的「防假绿 + 退出码一致性 + A-D 裁决规则」非交互自测（QA / 分支 C 所有）
# 对应 Issue #13 修复要求第 3 条：
#   1) 真实独立 powershell.exe (WinPS 5.1) 子进程运行【原样未修改】的 tests/smoke-gui.ps1，通过 mock 外部命令确定性注入
#      「主路径先 PASS、随后 finally 发现目标残留」、A/B/C/D 各关闭超时分支、预存进程拦截等场景，不依赖碰运气撞竞态；
#   2) 每个用例同时核验三层一致：子进程真实 OS 退出码、stdout 唯一 SMOKE|RESULT| 裁决行、JSON 文件的 result/exitCode/errors；
#   3) 另在 WinPS 5.1 下对真实 exe 连跑正常 GUI 冒烟（默认 3 次）确认正常路径 PASS 退出码 0 且无 ERROR、无残留进程；
#   4) 全程验证一个独立的非目标哨兵进程不被误杀，所有临时 wrapper / 假 exe / JSON 在外层 finally 中清理并断言 0 残留。
# 本脚本 UTF-8 with BOM，兼容 powershell.exe (5.1) 直接执行。
[CmdletBinding()]
param(
    [string]$ExePath = '',
    [int]$RealGuiRuns = 3,
    [int]$RealGuiWaitSeconds = 90,
    [switch]$SkipRealGui,
    [string]$JsonOut = ''
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$utf8Bom = New-Object System.Text.UTF8Encoding($true)

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$smokeScript = Join-Path $scriptDir 'smoke-gui.ps1'
if (-not (Test-Path -LiteralPath $smokeScript)) { throw ("找不到被测脚本: " + $smokeScript) }
if (-not $ExePath) { $ExePath = Join-Path $repoRoot '桌面计时器.exe' }
$ExePath = [System.IO.Path]::GetFullPath($ExePath)

# 0. 校验被测脚本带 UTF-8 BOM（WinPS 5.1 解析中文脚本的前提）且语法零错误
$bytes = [System.IO.File]::ReadAllBytes($smokeScript)
if ($bytes.Length -lt 3 -or $bytes[0] -ne 0xEF -or $bytes[1] -ne 0xBB -or $bytes[2] -ne 0xBF) {
    throw 'smoke-gui.ps1 缺少 UTF-8 BOM（EF BB BF），WinPS 5.1 可能乱码误解析中文'
}
$tokens = $null
$parseErrors = $null
$null = [System.Management.Automation.Language.Parser]::ParseFile($smokeScript, [ref]$tokens, [ref]$parseErrors)
if (@($parseErrors).Count -gt 0) { throw ("smoke-gui.ps1 存在 PowerShell 语法错误: " + $parseErrors[0].Message) }

$winPsExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
if (-not (Test-Path -LiteralPath $winPsExe)) { throw ("找不到 WinPS 5.1 powershell.exe: " + $winPsExe) }

$selfRoot = Join-Path $env:TEMP ('dt-qa-smoke-selftest-' + [guid]::NewGuid().ToString('N').Substring(0, 10))
$sentinel = $null
$fixtureHolder = $null
$realTimerExeRan = 0
$realTimerExeSkipped = 0
$results = New-Object System.Collections.ArrayList
$failures = New-Object System.Collections.ArrayList
$tempCleaned = $false
$sentinelSurvived = $false

function Invoke-WinPsChild {
    param(
        [string]$TargetScript,
        [string[]]$ExtraArgs
    )
    $allArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $TargetScript) + $ExtraArgs
    $quoted = @($allArgs | ForEach-Object { '"' + ([string]$_).Replace('"', '\"') + '"' }) -join ' '
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $winPsExe
    $psi.Arguments = $quoted
    $psi.WorkingDirectory = $scriptDir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::Default
    $psi.StandardErrorEncoding = [System.Text.Encoding]::Default
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    try {
        $null = $p.Start()
        $outText = $p.StandardOutput.ReadToEnd()
        $errText = $p.StandardError.ReadToEnd()
        $p.WaitForExit(60000) | Out-Null
        if (-not $p.HasExited) {
            try { $p.Kill() } catch { }
            throw ("子进程超时未退出: " + $TargetScript)
        }
        return [pscustomobject]@{
            ExitCode = [int]$p.ExitCode
            StdOut = $outText
            StdErr = $errText
        }
    } finally {
        $p.Dispose()
    }
}

function Test-SmokeCaseResult {
    param(
        [string]$CaseName,
        [pscustomobject]$Run,
        [string]$JsonFile,
        [string]$ExpectedResult,
        [int]$ExpectedExitCode,
        [hashtable]$ExtraChecks
    )
    $errsLocal = New-Object System.Collections.ArrayList
    $actualResult = '<NO_JSON>'
    $actualExitInJson = -999
    $jsonObj = $null

    # 1) stdout 必须恰好 1 条 SMOKE|RESULT| 最终裁决行
    $resultLines = @($Run.StdOut -split "`r?`n" | Where-Object { $_ -match '^SMOKE\|RESULT\|' })
    if ($resultLines.Count -ne 1) {
        $null = $errsLocal.Add(("SMOKE|RESULT| 行数=" + $resultLines.Count + "（应为 1）"))
    }
    $resultLine = ''
    if ($resultLines.Count -ge 1) { $resultLine = $resultLines[-1] }

    # 2) OS 真实退出码
    if ($Run.ExitCode -ne $ExpectedExitCode) {
        $null = $errsLocal.Add(("OS退出码=" + $Run.ExitCode + "，预期=" + $ExpectedExitCode))
    }

    # 3) JSON 与 result/exitCode 一致性
    if (-not (Test-Path -LiteralPath $JsonFile)) {
        $null = $errsLocal.Add("JSON 文件不存在")
    } else {
        try {
            $jsonObj = Get-Content -LiteralPath $JsonFile -Raw -Encoding UTF8 | ConvertFrom-Json
            $actualResult = [string]$jsonObj.result
            $actualExitInJson = [int]$jsonObj.exitCode
            if ($actualResult -ne $ExpectedResult) {
                $null = $errsLocal.Add(("JSON result=" + $actualResult + "，预期=" + $ExpectedResult))
            }
            if ($actualExitInJson -ne $ExpectedExitCode) {
                $null = $errsLocal.Add(("JSON exitCode=" + $actualExitInJson + "，预期=" + $ExpectedExitCode))
            }
            $errCnt = @($jsonObj.errors).Count
            $warnCnt = @($jsonObj.warnings).Count
            if ($ExpectedResult -eq 'FAIL') {
                if ($resultLine -notlike 'SMOKE|RESULT|FAIL exitCode=1*') { $null = $errsLocal.Add(("RESULT 行非 FAIL/1: " + $resultLine)) }
                if ($errCnt -lt 1) { $null = $errsLocal.Add('FAIL 用例 JSON errors 为空（不应为空）') }
            } elseif ($ExpectedResult -eq 'PASS') {
                if ($resultLine -notlike 'SMOKE|RESULT|PASS exitCode=0*') { $null = $errsLocal.Add(("RESULT 行非 PASS/0: " + $resultLine)) }
                if ($errCnt -ne 0) { $null = $errsLocal.Add(("PASS 用例 ERROR 数=" + $errCnt)) }
                if ($jsonObj.stillAliveAfterKill) { $null = $errsLocal.Add('PASS 用例 stillAliveAfterKill=true') }
            } elseif ($ExpectedResult -eq 'WARN') {
                if ($resultLine -notlike 'SMOKE|RESULT|WARN exitCode=0*') { $null = $errsLocal.Add(("RESULT 行非 WARN/0: " + $resultLine)) }
                if ($errCnt -ne 0) { $null = $errsLocal.Add(("WARN 用例 ERROR 数=" + $errCnt + "（WARN 不应带 errors）")) }
                if ($warnCnt -lt 1) { $null = $errsLocal.Add('WARN 用例 warnings 为空') }
                if ($Run.StdOut -notmatch 'SMOKE\|TRAY-NOTE\|') { $null = $errsLocal.Add('WARN 用例未输出托盘逻辑说明 TRAY-NOTE') }
            }
            # 通用防假绿不变量：不得出现 PASS 字样 RESULT 与 FAIL 并存，或 OS 退出码与 JSON/RESULT 不一致
            if ($Run.StdOut -match 'SMOKE\|RESULT\|PASS' -and $ExpectedResult -ne 'PASS') {
                $null = $errsLocal.Add('非 PASS 预期却输出了 SMOKE|RESULT|PASS 假绿行')
            }
        } catch {
            $null = $errsLocal.Add(("解析 JSON 失败: " + $_.Exception.Message))
        }
    }

    # 4) 用例额外字段断言
    if ($ExtraChecks -ne $null -and $ExtraChecks.Count -gt 0) {
        if ($jsonObj -ne $null) {
            foreach ($k in $ExtraChecks.Keys) {
                if ($k -eq 'mainWindowHandleNonZero') {
                    if (-not ($jsonObj.mainWindowHandle -and [int64]$jsonObj.mainWindowHandle -ne 0)) { $null = $errsLocal.Add("mainWindowHandle=0，预期非零主窗句柄") }
                    continue
                }
                $expectedVal = $ExtraChecks[$k]
                $actualProp = $jsonObj.$k
                if ($actualProp -ne $expectedVal) {
                    $null = $errsLocal.Add(("字段 " + $k + "=" + $actualProp + "，预期=" + $expectedVal))
                }
            }
        }
    }

    $passed = ($errsLocal.Count -eq 0)
    $detail = ''
    if (-not $passed) { $detail = ($errsLocal -join '；') }
    $rec = [pscustomobject]@{
        name = $CaseName
        expectedResult = $ExpectedResult
        actualResult = $actualResult
        expectedExit = $ExpectedExitCode
        osExit = $Run.ExitCode
        jsonExit = $actualExitInJson
        pass = $passed
        detail = $detail
    }
    $null = $results.Add($rec)
    if ($passed) {
        Write-Output ("SELFTEST|" + $CaseName + "|PASS expected=" + $ExpectedResult + " actual=" + $actualResult + " osExit=" + $Run.ExitCode + " jsonExit=" + $actualExitInJson)
    } else {
        Write-Output ("SELFTEST|" + $CaseName + "|FAIL " + $detail)
        $null = $failures.Add(($CaseName + ": " + $detail))
    }
}

try {
    New-Item -ItemType Directory -Path $selfRoot -Force | Out-Null

    # 启动独立无害哨兵进程（仅 sleep，不弹 GUI，不占用 桌面计时器 名称），全程验证不被误杀
    $sentinel = Start-Process -FilePath $winPsExe -ArgumentList '-NoProfile', '-WindowStyle', 'Hidden', '-Command', 'Start-Sleep -Seconds 120' -PassThru -WindowStyle Hidden
    Start-Sleep -Milliseconds 300

    # 写入通用 mock wrapper（原样调用被测 smoke-gui.ps1，被测脚本自己的 exit 直接决定子进程退出码）
    $wrapperPath = Join-Path $selfRoot 'mock-wrapper.ps1'
    $wrapperContent = @'
param(
    [Parameter(Mandatory=$true)][string]$SmokeScript,
    [Parameter(Mandatory=$true)][string]$FakeExe,
    [Parameter(Mandatory=$true)][string]$Scenario,
    [string]$JsonOut = '',
    [switch]$ExpectTray
)
$ErrorActionPreference = 'Stop'
$global:MockScenario = $Scenario
$global:MockStartMarker = Join-Path (Split-Path -Parent $FakeExe) 'start-called.marker'
$global:MockStopLog = Join-Path (Split-Path -Parent $FakeExe) 'stop-called.log'

function global:New-FakeProcObj {
    $o = New-Object PSObject -Property @{
        Id = 900123
        HasExited = $false
        MainWindowHandle = [IntPtr]24680
        MainWindowTitle = '桌面计时器'
        ExitCode = 0
        CfgCloseExits = $false
        CfgHandleZero = $false
        CfgKillWorks = $true
        CfgResurrect = $false
        CfgStartupCrash = $false
        RefreshSeq = 0
        ResurrectConsumed = $false
    }
    $o | Add-Member -MemberType ScriptMethod -Name Refresh -Value {
        $this.RefreshSeq = [int]$this.RefreshSeq + 1
        if ($this.CfgStartupCrash) {
            $this.HasExited = $true
            $this.ExitCode = 3
        }
        if ($this.CfgResurrect -and -not $this.ResurrectConsumed -and $this.RefreshSeq -ge 3) {
            $this.HasExited = $false
            $this.ResurrectConsumed = $true
        }
    }
    $o | Add-Member -MemberType ScriptMethod -Name CloseMainWindow -Value {
        $global:MockCloseCalled = $true
        if ($this.CfgCloseExits) {
            $this.HasExited = $true
            $this.MainWindowHandle = [IntPtr]::Zero
            $this.RefreshSeq = 0
            $this.ResurrectConsumed = $false
        } elseif ($this.CfgHandleZero) {
            $this.MainWindowHandle = [IntPtr]::Zero
        }
        return $true
    }
    $o | Add-Member -MemberType ScriptMethod -Name Kill -Value {
        if ($this.CfgKillWorks) {
            $this.HasExited = $true
            $this.MainWindowHandle = [IntPtr]::Zero
        }
    }
    $o | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value {
        param([int]$Milliseconds)
        return $this.HasExited
    }
    return $o
}

$global:FakeProc = global:New-FakeProcObj
$global:MockPreExisting = $false
$global:MockCloseCalled = $false

switch ($Scenario) {
    'resurrect-after-pass' { $global:FakeProc.CfgCloseExits = $true; $global:FakeProc.CfgResurrect = $true; $global:FakeProc.CfgKillWorks = $true }
    'resurrect-unkillable' { $global:FakeProc.CfgCloseExits = $true; $global:FakeProc.CfgResurrect = $true; $global:FakeProc.CfgKillWorks = $false }
    'scenario-a-hidden-warn' { $global:FakeProc.CfgCloseExits = $false; $global:FakeProc.CfgHandleZero = $true; $global:FakeProc.CfgKillWorks = $true }
    'scenario-b-visible-handle-fail' { $global:FakeProc.CfgCloseExits = $false; $global:FakeProc.CfgHandleZero = $false; $global:FakeProc.CfgKillWorks = $true }
    'scenario-c-explicit-tray-warn-zero' { $global:FakeProc.CfgCloseExits = $false; $global:FakeProc.CfgHandleZero = $true; $global:FakeProc.CfgKillWorks = $true }
    'scenario-c-explicit-tray-warn-nonzero' { $global:FakeProc.CfgCloseExits = $false; $global:FakeProc.CfgHandleZero = $false; $global:FakeProc.CfgKillWorks = $true }
    'scenario-d-kill-fails-handle-zero' { $global:FakeProc.CfgCloseExits = $false; $global:FakeProc.CfgHandleZero = $true; $global:FakeProc.CfgKillWorks = $false }
    'scenario-d-kill-fails-expect-tray' { $global:FakeProc.CfgCloseExits = $false; $global:FakeProc.CfgHandleZero = $true; $global:FakeProc.CfgKillWorks = $false }
    'preexisting-process-guard' { $global:MockPreExisting = $true }
    'early-startup-crash' { $global:FakeProc.CfgStartupCrash = $true }
    default { throw ("未知 Scenario: " + $Scenario) }
}

function global:Get-Process {
    [CmdletBinding()]
    param([int]$Id = 0)
    if ($global:MockPreExisting) {
        return @([pscustomobject]@{ ProcessName = '桌面计时器'; Id = 555555 })
    }
    if ($Id -gt 0) {
        # 供旧版脚本 finally 的 Get-Process -Id 路径对照复现（新版脚本只走持有的 $proc 句柄不会调用）
        if (($global:MockScenario -eq 'resurrect-after-pass' -or $global:MockScenario -eq 'resurrect-unkillable') -and $global:MockCloseCalled) {
            return @($global:FakeProc)
        }
        if (-not $global:FakeProc.HasExited) { return @($global:FakeProc) }
    }
    return @()
}

function global:Start-Process {
    [CmdletBinding()]
    param([string]$FilePath, [string]$WorkingDirectory, [switch]$PassThru)
    [System.IO.File]::WriteAllText($global:MockStartMarker, 'START_CALLED', (New-Object System.Text.UTF8Encoding($false)))
    Write-Output $global:FakeProc -NoEnumerate
}

function global:Stop-Process {
    [CmdletBinding()]
    param([int]$Id, [switch]$Force)
    [System.IO.File]::AppendAllText($global:MockStopLog, ("Stop-Process Id=" + $Id + "`n"), (New-Object System.Text.UTF8Encoding($false)))
}

function global:Start-Sleep {
    [CmdletBinding()]
    param([int]$Milliseconds = 0, [int]$Seconds = 0)
    Microsoft.PowerShell.Utility\Start-Sleep -Milliseconds 15
}

if ($ExpectTray) {
    & $SmokeScript -ExePath $FakeExe -JsonOut $JsonOut -StartupWaitSeconds 1 -CloseTimeoutSeconds 1 -ExpectCloseToTray
} else {
    & $SmokeScript -ExePath $FakeExe -JsonOut $JsonOut -StartupWaitSeconds 1 -CloseTimeoutSeconds 1
}
$rcInner = $LASTEXITCODE
if ($null -eq $rcInner) { $rcInner = 0 }
exit [int]$rcInner
'@
    # wrapper 也写 UTF-8 BOM（保证 WinPS 5.1 中文无乱码）
    [System.IO.File]::WriteAllText($wrapperPath, $wrapperContent, $utf8Bom)

    # 预放一个临时假 exe 文件（mock 场景不会真的启动它，仅过 Test-Path 检查）
    $fakeExePath = Join-Path $selfRoot '桌面计时器.exe'
    [System.IO.File]::WriteAllText($fakeExePath, 'FAKE_PLACEHOLDER_FOR_MOCK_ONLY', $utf8NoBom)

    $mockCases = @(
        @{ name = '注入:主路径PASS后finally复活残留(可强杀)'; scenario = 'resurrect-after-pass'; tray = $false; expected = 'FAIL'; exit = 1; checks = @{ leftoverDetectedInFinally = $true; stillAliveAfterKill = $false; tempDirCleanedUp = $true } },
        @{ name = '注入:主路径PASS后finally复活残留(Kill无效)'; scenario = 'resurrect-unkillable'; tray = $false; expected = 'FAIL'; exit = 1; checks = @{ leftoverDetectedInFinally = $true; stillAliveAfterKill = $true; tempDirCleanedUp = $true } },
        @{ name = '场景A:默认参数超时但句柄归零(Kill成功)'; scenario = 'scenario-a-hidden-warn'; tray = $false; expected = 'WARN'; exit = 0; checks = @{ tempDirCleanedUp = $true; killed = $true } },
        @{ name = '场景B:默认参数超时且句柄非零(即使Kill成功)'; scenario = 'scenario-b-visible-handle-fail'; tray = $false; expected = 'FAIL'; exit = 1; checks = @{ stillAliveAfterKill = $false; killed = $true; tempDirCleanedUp = $true } },
        @{ name = '场景C:显式ExpectTray超时句柄归零'; scenario = 'scenario-c-explicit-tray-warn-zero'; tray = $true; expected = 'WARN'; exit = 0; checks = @{ tempDirCleanedUp = $true } },
        @{ name = '场景C:显式ExpectTray超时句柄非零'; scenario = 'scenario-c-explicit-tray-warn-nonzero'; tray = $true; expected = 'WARN'; exit = 0; checks = @{ tempDirCleanedUp = $true } },
        @{ name = '场景D:覆盖A-Kill失败句柄归零也判FAIL'; scenario = 'scenario-d-kill-fails-handle-zero'; tray = $false; expected = 'FAIL'; exit = 1; checks = @{ stillAliveAfterKill = $true; tempDirCleanedUp = $true } },
        @{ name = '场景D:覆盖C-ExpectTray下Kill失败仍判FAIL'; scenario = 'scenario-d-kill-fails-expect-tray'; tray = $true; expected = 'FAIL'; exit = 1; checks = @{ stillAliveAfterKill = $true; tempDirCleanedUp = $true } },
        @{ name = '保护:预存进程拦截不启动不杀进程'; scenario = 'preexisting-process-guard'; tray = $false; expected = 'FAIL'; exit = 1; checks = @{ launched = $false; tempDirCleanedUp = $true } },
        @{ name = '回归:启动观察期提前崩溃仍判FAIL'; scenario = 'early-startup-crash'; tray = $false; expected = 'FAIL'; exit = 1; checks = @{ tempDirCleanedUp = $true } }
    )

    $caseIdx = 0
    foreach ($mc in $mockCases) {
        $caseIdx++
        $jFile = Join-Path $selfRoot ('mock-' + $caseIdx + '.json')
        # 清理上一轮可能遗留的标记文件（每轮用独立子目录隔离更严谨）
        $caseDir = Join-Path $selfRoot ('case-' + $caseIdx)
        New-Item -ItemType Directory -Path $caseDir -Force | Out-Null
        $caseFakeExe = Join-Path $caseDir '桌面计时器.exe'
        [System.IO.File]::WriteAllText($caseFakeExe, 'FAKE', $utf8NoBom)
        $jFile = Join-Path $caseDir 'result.json'
        $wArgs = @('-SmokeScript', $smokeScript, '-FakeExe', $caseFakeExe, '-Scenario', $mc.scenario, '-JsonOut', $jFile)
        if ($mc.tray) { $wArgs += '-ExpectTray' }
        $run = Invoke-WinPsChild -TargetScript $wrapperPath -ExtraArgs $wArgs
        Test-SmokeCaseResult -CaseName $mc.name -Run $run -JsonFile $jFile -ExpectedResult $mc.expected -ExpectedExitCode $mc.exit -ExtraChecks $mc.checks

        # 专项安全断言：预存进程保护用例绝不能调用 Start-Process 或 Stop-Process
        if ($mc.scenario -eq 'preexisting-process-guard') {
            $startMarker = Join-Path $caseDir 'start-called.marker'
            $stopLog = Join-Path $caseDir 'stop-called.log'
            $safetyOk = ((-not (Test-Path -LiteralPath $startMarker)) -and (-not (Test-Path -LiteralPath $stopLog)))
            $safetyDetail = 'StartProcess未调用且无StopProcess'
            if (-not $safetyOk) { $safetyDetail = '检测到预存进程保护下仍调用了 Start-Process 或 Stop-Process！' }
            $null = $results.Add([pscustomobject]@{
                name = '安全断言:预存进程下零StartProcess/零StopProcess'
                expectedResult = 'NO_CALL'; actualResult = $(if ($safetyOk) { 'NO_CALL' } else { 'CALLED' })
                expectedExit = 0; osExit = 0; jsonExit = 0; pass = $safetyOk; detail = $safetyDetail
            })
            if ($safetyOk) {
                Write-Output 'SELFTEST|安全断言:预存进程下零StartProcess/零StopProcess|PASS'
            } else {
                Write-Output ('SELFTEST|安全断言:预存进程下零StartProcess/零StopProcess|FAIL ' + $safetyDetail)
                $null = $failures.Add($safetyDetail)
            }
        }

        # 哨兵存活核验
        $sentinel.Refresh()
        if ($sentinel.HasExited) {
            throw '严重安全异常：非目标哨兵进程在自测过程中退出（被误伤）！'
        }
    }

    # 直接对原样 smoke-gui.ps1 测试「ExePath 不存在」错误路径（无需任何 mock）
    $missingExe = Join-Path $selfRoot 'not-exist-dir-xyz\definitely-missing.exe'
    $missJson = Join-Path $selfRoot 'missing-exe.json'
    $missRun = Invoke-WinPsChild -TargetScript $smokeScript -ExtraArgs @('-ExePath', $missingExe, '-JsonOut', $missJson)
    Test-SmokeCaseResult -CaseName '错误路径:ExePath不存在仍exit 1' -Run $missRun -JsonFile $missJson -ExpectedResult 'FAIL' -ExpectedExitCode 1 -ExtraChecks @{ tempDirCleanedUp = $true }

    $sentinel.Refresh()
    if ($sentinel.HasExited) { throw '严重安全异常：哨兵进程在错误路径用例后退出！' }

    # 真实 GUI 正常路径测试：现场 C# 编译真实 WinForms 测试窗体（独立临时目录、非单实例、响应 CloseMainWindow 正常关闭）
    # 不碰任何桌面计时器互斥锁，因此即便用户桌面上开着计时器窗口，也能用真实独立 WinPS 5.1 子进程 + 真实 Win32 窗口验证被测脚本正常路径 PASS。
    if (-not $SkipRealGui) {
        $cscCandidates = @(
            (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
            (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
        )
        $csc = $null
        foreach ($c in $cscCandidates) { if (Test-Path -LiteralPath $c) { $csc = $c; break } }
        if ($null -eq $csc) { throw '未找到 .NET Framework csc.exe，无法编译真实 WinForms 测试窗体' }

        $fixtureDir = Join-Path $selfRoot 'fixture'
        New-Item -ItemType Directory -Path $fixtureDir -Force | Out-Null
        $fixtureSrc = Join-Path $fixtureDir 'Fixture.cs'
        $fixtureExe = Join-Path $fixtureDir 'qa-gui-fixture.exe'
        $csCode = @"
using System;
using System.Windows.Forms;
namespace QaSmokeFixture {
    public static class Program {
        [STAThread]
        public static void Main() {
            Application.EnableVisualStyles();
            Form f = new Form();
            f.Text = "QA Smoke GUI Fixture";
            f.StartPosition = FormStartPosition.CenterScreen;
            f.ClientSize = new System.Drawing.Size(380, 180);
            Application.Run(f);
        }
    }
}
"@
        [System.IO.File]::WriteAllText($fixtureSrc, $csCode, $utf8Bom)
        $oldEap2 = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $cscOut = & $csc -nologo -target:winexe -out:"$fixtureExe" -r:System.Windows.Forms.dll -r:System.Drawing.dll "$fixtureSrc" 2>&1 | Out-String
        $cscExit = $LASTEXITCODE
        $ErrorActionPreference = $oldEap2
        if ($cscExit -ne 0 -or -not (Test-Path -LiteralPath $fixtureExe)) {
            throw ("测试用 WinForms 窗体编译失败 exit=" + $cscExit + ": " + $cscOut)
        }

        # (a) 用真实运行中的 fixture 进程验证「预存同名目标进程拦截 + 零误杀」安全保护
        $fixtureHolder = Start-Process -FilePath $fixtureExe -WorkingDirectory $fixtureDir -PassThru
        $preGuardOk = $false
        $preGuardDetail = ''
        try {
            $swWait = [System.Diagnostics.Stopwatch]::StartNew()
            while ($swWait.Elapsed.TotalSeconds -lt 5) {
                $fixtureHolder.Refresh()
                if ($fixtureHolder.MainWindowHandle -ne [IntPtr]::Zero) { break }
                Start-Sleep -Milliseconds 50
            }
            $realGuardJson = Join-Path $selfRoot 'fixture-preexisting-guard.json'
            $guardRun = Invoke-WinPsChild -TargetScript $smokeScript -ExtraArgs @('-ExePath', $fixtureExe, '-JsonOut', $realGuardJson)
            $gj = $null
            if (Test-Path -LiteralPath $realGuardJson) { $gj = Get-Content -LiteralPath $realGuardJson -Raw -Encoding UTF8 | ConvertFrom-Json }
            $fixtureHolder.Refresh()
            $holderStillAlive = (-not $fixtureHolder.HasExited)
            $holderIdMatched = ($gj -ne $null -and (@($gj.preExistingPids) -contains [int]$fixtureHolder.Id))
            $preGuardOk = ($guardRun.ExitCode -eq 1 -and $gj -ne $null -and $gj.result -eq 'FAIL' -and $gj.exitCode -eq 1 -and $holderStillAlive -and $holderIdMatched -and $gj.launched -eq $false)
            $preGuardDetail = "osExit=" + $guardRun.ExitCode + " result=" + $(if ($gj) { $gj.result } else { 'NONE' }) + " holderAlive=" + $holderStillAlive + " pidMatched=" + $holderIdMatched + " launched=" + $(if ($gj) { $gj.launched } else { 'NONE' })
        } finally {
            if ($fixtureHolder -ne $null) {
                try { $fixtureHolder.Refresh(); if (-not $fixtureHolder.HasExited) { $fixtureHolder.CloseMainWindow() | Out-Null; $fixtureHolder.WaitForExit(3000) | Out-Null } } catch {}
                try { $fixtureHolder.Refresh(); if (-not $fixtureHolder.HasExited) { $fixtureHolder.Kill(); $fixtureHolder.WaitForExit(3000) | Out-Null } } catch {}
            }
            $fixtureHolder = $null
        }
        $null = $results.Add([pscustomobject]@{
            name = '真实进程保护:已有同名GUI运行时拦截启动且不误杀'; expectedResult = 'FAIL'; actualResult = $(if ($preGuardOk) { 'FAIL(保护正确)' } else { 'OTHER' })
            expectedExit = 1; osExit = 1; jsonExit = 1; pass = $preGuardOk; detail = $preGuardDetail
        })
        Write-Output ("SELFTEST|真实进程保护:已有同名GUI运行时拦截启动且不误杀|" + $(if ($preGuardOk) { 'PASS ' } else { 'FAIL ' }) + $preGuardDetail)

        # (b) 真实 WinForms GUI 正常路径 PASS（WinPS 5.1 真实子进程连跑 RealGuiRuns 次）
        for ($k = 1; $k -le $RealGuiRuns; $k++) {
            $realJson = Join-Path $selfRoot ('fixture-pass-' + $k + '.json')
            $realRun = Invoke-WinPsChild -TargetScript $smokeScript -ExtraArgs @('-ExePath', $fixtureExe, '-JsonOut', $realJson)
            Test-SmokeCaseResult -CaseName ("真实WinForms GUI正常路径PASS(第" + $k + "/" + $RealGuiRuns + "次)") -Run $realRun -JsonFile $realJson -ExpectedResult 'PASS' -ExpectedExitCode 0 -ExtraChecks @{ tempDirCleanedUp = $true; settingsIsolated = $true; aliveAfterStartupWait = $true; exitedWithinTimeout = $true; mainWindowHandleNonZero = $true }
            $leftFixture = @(Get-Process -Name 'qa-gui-fixture' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($selfRoot, [System.StringComparison]::OrdinalIgnoreCase) })
            if ($leftFixture.Count -gt 0) {
                $null = $failures.Add(("第 " + $k + " 次真实 fixture GUI 冒烟后仍有 " + $leftFixture.Count + " 个本自测 fixture 进程残留"))
            }
            $sentinel.Refresh()
            if ($sentinel.HasExited) { throw '严重安全异常：哨兵进程在真实 GUI 冒烟后退出！' }
        }

        # (c) 真实 fixture 指定 -ExpectCloseToTray 时亦正常 PASS/0、errors=0
        $trayFxJson = Join-Path $selfRoot 'fixture-tray.json'
        $trayFxRun = Invoke-WinPsChild -TargetScript $smokeScript -ExtraArgs @('-ExePath', $fixtureExe, '-JsonOut', $trayFxJson, '-ExpectCloseToTray')
        Test-SmokeCaseResult -CaseName '真实WinForms GUI指定ExpectTray无错误收口' -Run $trayFxRun -JsonFile $trayFxJson -ExpectedResult 'PASS' -ExpectedExitCode 0 -ExtraChecks @{ tempDirCleanedUp = $true; aliveAfterStartupWait = $true }

        # (d) 真实 桌面计时器.exe 机会性补测：仅当系统当前 0 个桌面计时器进程时启动（绝不强关/抢占用户窗口）
        $realTimerExeRan = 0
        $realTimerExeSkipped = 0
        if (Test-Path -LiteralPath $ExePath) {
            for ($k = 1; $k -le $RealGuiRuns; $k++) {
                $preT = @(Get-Process -Name '桌面计时器' -ErrorAction SilentlyContinue)
                if ($preT.Count -gt 0) {
                    $realTimerExeSkipped++
                    Write-Output ("SELFTEST|真实桌面计时器exe第" + $k + "次|SKIP_BUSY 当前系统已有 " + $preT.Count + " 个外部 桌面计时器 进程（PID=" + ($preT.Id -join ',') + "）正在运行，为避免干扰不强杀、不抢占单实例锁。")
                    continue
                }
                $rtJsonPath = Join-Path $selfRoot ('real-timer-pass-' + $k + '.json')
                $rtRun = Invoke-WinPsChild -TargetScript $smokeScript -ExtraArgs @('-ExePath', $ExePath, '-JsonOut', $rtJsonPath)
                if (Test-Path -LiteralPath $rtJsonPath) {
                    $rtObj = Get-Content -LiteralPath $rtJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
                    if (@($rtObj.preExistingPids).Count -gt 0 -and $rtObj.result -eq 'FAIL') {
                        $realTimerExeSkipped++
                        Write-Output ("SELFTEST|真实桌面计时器exe第" + $k + "次|SKIP_BUSY 启动瞬间被外部计时器进程占用预检拦截（PID=" + ($rtObj.preExistingPids -join ',') + "）")
                        continue
                    }
                }
                $realTimerExeRan++
                Test-SmokeCaseResult -CaseName ("真实桌面计时器exe正常路径PASS(第" + $k + "次)") -Run $rtRun -JsonFile $rtJsonPath -ExpectedResult 'PASS' -ExpectedExitCode 0 -ExtraChecks @{ tempDirCleanedUp = $true; settingsIsolated = $true; aliveAfterStartupWait = $true; exitedWithinTimeout = $true; mainWindowHandleNonZero = $true }
            }
        }
    }
    $sentinel.Refresh()
    $sentinelSurvived = (-not $sentinel.HasExited)
} catch {
    $null = $failures.Add(("自测外层异常: " + $_.Exception.Message))
    Write-Output ("SELFTEST|OUTER|EXCEPTION " + $_.Exception.Message)
} finally {
    # 精确关闭本自测自己启动的哨兵进程
    if ($sentinel -ne $null) {
        try {
            $sentinel.Refresh()
            if (-not $sentinel.HasExited) {
                Stop-Process -Id $sentinel.Id -Force -ErrorAction SilentlyContinue
            }
        } catch { }
    }
    # 兜底清理仅位于本自测 $selfRoot 路径下的 qa-gui-fixture 进程（绝不触碰任何 桌面计时器 进程）
    try {
        $fullRootForClean = [System.IO.Path]::GetFullPath($selfRoot)
        foreach ($fp in @(Get-Process -Name 'qa-gui-fixture' -ErrorAction SilentlyContinue)) {
            try {
                if ($fp.Path -and $fp.Path.StartsWith($fullRootForClean, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $fp.Refresh()
                    if (-not $fp.HasExited) { Stop-Process -Id $fp.Id -Force -ErrorAction SilentlyContinue }
                }
            } catch {}
        }
    } catch {}
    # 清理自测临时根目录（严格路径前缀校验）
    try {
        $fullSelfRoot = [System.IO.Path]::GetFullPath($selfRoot)
        $expectedPrefix = [System.IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\dt-qa-smoke-selftest-'
        if ((Test-Path -LiteralPath $fullSelfRoot) -and $fullSelfRoot.StartsWith($expectedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $fullSelfRoot -Recurse -Force -ErrorAction Stop
        }
    } catch {
        Write-Output ("SELFTEST|CLEANUP|WARN " + $_.Exception.Message)
    }
    $tempCleaned = (-not (Test-Path -LiteralPath $selfRoot))
}

$total = @($results).Count
$passedCount = @($results | Where-Object { $_.pass }).Count
$failedCount = @($failures).Count

if ($JsonOut) {
    try {
        $summary = [ordered]@{
            timestamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
            powershellVersion = $PSVersionTable.PSVersion.ToString()
            smokeScript = $smokeScript
            realExePath = $ExePath
            realTimerExeRan = $realTimerExeRan
            realTimerExeSkipped = $realTimerExeSkipped
            totalCases = $total
            passedCases = $passedCount
            failedChecks = $failedCount
            sentinelSurvivedDuringRun = $sentinelSurvived
            tempDirCleanedUp = $tempCleaned
            cases = @($results)
            overallPass = ($failedCount -eq 0 -and $tempCleaned)
        }
        [System.IO.File]::WriteAllText([System.IO.Path]::GetFullPath($JsonOut), ($summary | ConvertTo-Json -Depth 8), $utf8NoBom)
    } catch {
        Write-Output ("SELFTEST|JSONOUT|FAIL " + $_.Exception.Message)
        $failedCount++
    }
}

$overallOk = ($failedCount -eq 0 -and $tempCleaned)
Write-Output ("SELFTEST-SUMMARY|total=" + $total + " passed=" + $passedCount + " failedChecks=" + $failedCount + " tempCleaned=" + $tempCleaned + " OverallPass=" + $overallOk)
if ($overallOk) { exit 0 } else { exit 1 }

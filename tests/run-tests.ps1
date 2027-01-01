# 桌面计时器无界面核心契约测试运行器（QA / 分支 C 所有）
# 兼容 Windows PowerShell 5.1 (powershell.exe) 与 PowerShell 7 (pwsh)。
# 仅编译目标 TargetDir 的 TimingCore.cs、SettingsStore.cs、SingleInstance.cs + ITimerEngine.cs + 本套件的 LogicTests.cs；
# 若 TargetDir 存在 ThemePalette.cs（前端分支）自动追加 ThemePaletteChecks.cs 配色检查（可用 -SkipThemePalette 关闭）。
# 临时源码副本与 exe 全部放在 %TEMP%\dt-qa-runtests-*，测试后强制清理，绝不向 TargetDir 写入任何文件。
[CmdletBinding()]
param(
    [string]$TargetDir = '',
    [switch]$SkipThemePalette,
    [string]$JsonOut = ''
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path

if (-not $TargetDir) {
    $cwd = (Get-Location).Path
    if (Test-Path -LiteralPath (Join-Path $cwd 'TimingCore.cs')) {
        $TargetDir = $cwd
    } else {
        $TargetDir = Split-Path -Parent $scriptDir
    }
}
$targetFull = [System.IO.Path]::GetFullPath($TargetDir)

function Find-CscExe {
    $c1 = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $c2 = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    if (Test-Path -LiteralPath $c1) { return $c1 }
    if (Test-Path -LiteralPath $c2) { return $c2 }
    throw 'csc.exe not found under .NET Framework v4.0.30319'
}

$tmpDir = Join-Path $env:TEMP ("dt-qa-runtests-" + [guid]::NewGuid().ToString("N").Substring(0, 10))
New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null

$savedOutEnc = [Console]::OutputEncoding
$utf8 = New-Object System.Text.UTF8Encoding($false)

$report = [ordered]@{
    timestamp = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
    targetDir = $targetFull
    coreCompileExit = -1
    coreRunExit = -1
    coreTotal = 0
    corePassed = 0
    coreFailed = 0
    coreFailures = @()
    themePalettePresent = $false
    themeCompileExit = $null
    themeRunExit = $null
    themeTotal = 0
    themePassed = 0
    themeFailed = 0
    themeFailures = @()
    themeSkippedReason = ''
    tempCleanedUp = $false
    overallPass = $false
    exitCode = 1
}

function Parse-SuiteOutput {
    param([string[]]$Lines, [string]$Prefix)
    $total = 0; $pass = 0; $fail = 0; $summaryFound = $false
    $fails = New-Object System.Collections.Generic.List[string]
    foreach ($ln in $Lines) {
        $s = [string]$ln
        if ($s.StartsWith('PASS|') -or $s.StartsWith('INFO|') -or $s.StartsWith('FAIL|')) {
            [Console]::WriteLine($s)
        }
        if ($s.StartsWith('FAIL|')) {
            $fails.Add($s.Substring(5))
        }
        if ($s.StartsWith('SUMMARY|')) {
            $parts = $s.Substring(8) -split '\|'
            if ($parts.Count -eq 3) {
                $total = [int]$parts[0]; $pass = [int]$parts[1]; $fail = [int]$parts[2]
                $summaryFound = $true
            }
        }
    }
    [Console]::WriteLine($Prefix + ' SUMMARY -> total=' + $total + ' passed=' + $pass + ' failed=' + $fail + ' summaryFound=' + $summaryFound)
    return [pscustomobject]@{
        total = $total
        passed = $pass
        failed = $fail
        summaryFound = $summaryFound
        failures = $fails.ToArray()
    }
}

$exitCode = 1
try {
    if (-not (Test-Path -LiteralPath $targetFull)) {
        Write-Error "TargetDir 不存在: $targetFull"
        throw ("TargetDir not found: " + $targetFull)
    }
    $coreNames = @('TimingCore.cs', 'SettingsStore.cs', 'SingleInstance.cs', 'ITimerEngine.cs')
    $sourcesToCopy = New-Object System.Collections.Generic.List[string]
    foreach ($fn in $coreNames) {
        $p = Join-Path $targetFull $fn
        if (-not (Test-Path -LiteralPath $p)) {
            throw ("TargetDir 缺少必需核心文件: " + $p)
        }
        $dst = Join-Path $tmpDir $fn
        Copy-Item -LiteralPath $p -Destination $dst -Force
        $sourcesToCopy.Add($dst)
    }

    $logicTestCs = Join-Path $scriptDir 'LogicTests.cs'
    if (-not (Test-Path -LiteralPath $logicTestCs)) { throw ("缺少 LogicTests.cs: " + $logicTestCs) }

    $csc = Find-CscExe
    Write-Output ("[run-tests] csc=" + $csc)
    Write-Output ("[run-tests] TargetDir=" + $targetFull)
    Write-Output ("[run-tests] TempBuildDir=" + $tmpDir + " (测完自动清理，不写 TargetDir)")

    # ---- Compile & run core LogicTests ----
    $coreExe = Join-Path $tmpDir 'LogicTests.exe'
    $refs = @('/reference:System.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll')
    $cscArgs = @('/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/codepage:65001', ('/out:' + $coreExe)) + $refs + $sourcesToCopy.ToArray() + @($logicTestCs)

    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    [Console]::OutputEncoding = $utf8
    try {
        $compileOut = & $csc $cscArgs 2>&1 | Out-String
        $coreCompileExit = $LASTEXITCODE
        if ($compileOut.Trim()) { Write-Output $compileOut.Trim() }
        $report.coreCompileExit = $coreCompileExit

        $coreRunExit = -1
        $coreLines = @()
        if ($coreCompileExit -eq 0) {
            $rawLines = @(& $coreExe 2>&1 | ForEach-Object { $_.ToString() })
            $coreRunExit = $LASTEXITCODE
            $coreLines = $rawLines
        }
        $ErrorActionPreference = $oldEap
        [Console]::OutputEncoding = $savedOutEnc

        $report.coreRunExit = $coreRunExit
        if ($coreCompileExit -eq 0) {
            $parsedCore = Parse-SuiteOutput -Lines $coreLines -Prefix '[LogicTests]'
            $report.coreTotal = $parsedCore.total
            $report.corePassed = $parsedCore.passed
            $report.coreFailed = $parsedCore.failed
            $report.coreFailures = $parsedCore.failures
            Write-Output ("[LogicTests] exe exit=" + $coreRunExit + " | PASS=" + $parsedCore.passed + " FAIL=" + $parsedCore.failed + " TOTAL=" + $parsedCore.total)
        } else {
            Write-Output ("[LogicTests] COMPILE FAILED exit=" + $coreCompileExit)
        }

        # ---- Optional ThemePalette check (auto-enabled if ThemePalette.cs exists in TargetDir) ----
        $tpPath = Join-Path $targetFull 'ThemePalette.cs'
        $doTheme = (-not $SkipThemePalette) -and (Test-Path -LiteralPath $tpPath)
        if ($doTheme) {
            $report.themePalettePresent = $true
            $tpCopy = Join-Path $tmpDir 'ThemePalette.cs'
            Copy-Item -LiteralPath $tpPath -Destination $tpCopy -Force
            $tpTestSrc = Join-Path $scriptDir 'ThemePaletteChecks.cs'
            $tpExe = Join-Path $tmpDir 'ThemePaletteChecks.exe'
            $tpCscArgs = @('/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/codepage:65001', ('/out:' + $tpExe)) + $refs + @($tpCopy, $tpTestSrc)

            $ErrorActionPreference = 'Continue'
            [Console]::OutputEncoding = $utf8
            $tpCompileOut = & $csc $tpCscArgs 2>&1 | Out-String
            $tpCompileExit = $LASTEXITCODE
            $report.themeCompileExit = $tpCompileExit
            if ($tpCompileOut.Trim()) { Write-Output $tpCompileOut.Trim() }

            $tpRunExit = -1
            $tpLines = @()
            if ($tpCompileExit -eq 0 -and (Test-Path -LiteralPath $tpTestSrc)) {
                $tpLines = @(& $tpExe 2>&1 | ForEach-Object { $_.ToString() })
                $tpRunExit = $LASTEXITCODE
            }
            $ErrorActionPreference = $oldEap
            [Console]::OutputEncoding = $savedOutEnc

            $report.themeRunExit = $tpRunExit
            if ($tpCompileExit -eq 0) {
                $parsedTp = Parse-SuiteOutput -Lines $tpLines -Prefix '[ThemePalette]'
                $report.themeTotal = $parsedTp.total
                $report.themePassed = $parsedTp.passed
                $report.themeFailed = $parsedTp.failed
                $report.themeFailures = $parsedTp.failures
                Write-Output ("[ThemePalette] exe exit=" + $tpRunExit + " | PASS=" + $parsedTp.passed + " FAIL=" + $parsedTp.failed + " TOTAL=" + $parsedTp.total)
            } else {
                Write-Output ("[ThemePalette] COMPILE FAILED exit=" + $tpCompileExit)
            }
        } else {
            if ($SkipThemePalette) {
                $report.themeSkippedReason = 'Skipped by -SkipThemePalette switch'
            } else {
                $report.themeSkippedReason = 'TargetDir has no ThemePalette.cs (core-only target; ThemePalette check auto-enables on frontend branch)'
            }
            Write-Output ("[ThemePalette] INFO|skipped|" + $report.themeSkippedReason)
        }

        $coreOk = ($report.coreCompileExit -eq 0 -and $report.coreRunExit -eq 0 -and $report.coreTotal -gt 0 -and $report.coreFailed -eq 0)
        $themeOk = $true
        if ($doTheme) {
            $themeOk = ($report.themeCompileExit -eq 0 -and $report.themeRunExit -eq 0 -and $report.themeTotal -gt 0 -and $report.themeFailed -eq 0)
        }
        $overall = ($coreOk -and $themeOk)
        $report.overallPass = $overall
        $report.exitCode = $(if ($overall) { 0 } else { 1 })
    } finally {
        $ErrorActionPreference = $oldEap
        [Console]::OutputEncoding = $savedOutEnc
    }
} catch {
    Write-Output ("[run-tests] FATAL: " + $_.Exception.Message)
    $report.overallPass = $false
    $report.exitCode = 1
} finally {
    try {
        if (Test-Path -LiteralPath $tmpDir) {
            Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    } catch { }
    $report.tempCleanedUp = (-not (Test-Path -LiteralPath $tmpDir))
    if ($JsonOut) {
        try {
            $parentDir = Split-Path -Parent ([System.IO.Path]::GetFullPath($JsonOut))
            if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) {
                New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
            }
            $jsonText = $report | ConvertTo-Json -Depth 6
            [System.IO.File]::WriteAllText([System.IO.Path]::GetFullPath($JsonOut), $jsonText, $utf8)
        } catch {
            Write-Output ("[run-tests] WARN writing JsonOut: " + $_.Exception.Message)
        }
    }
    $exitCode = $report.exitCode
    Write-Output ("[run-tests] OverallPass=" + $report.overallPass + " TempCleanedUp=" + $report.tempCleanedUp + " ExitCode=" + $exitCode)
}

exit $exitCode

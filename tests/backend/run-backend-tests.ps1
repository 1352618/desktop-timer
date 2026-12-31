# 后端无界面自测脚本（feat/timing-core）
# 仅使用系统 csc.exe（C# 5）编译 ITimerEngine.cs + TimingCore.cs + SettingsStore.cs + SingleInstance.cs + 测试入口，
# 不包含 Program.cs / MainForm.* 以避免重复入口或拉起 GUI。退出码：全部通过 0，编译失败或测试失败 1。
$ErrorActionPreference = 'Stop'

$backendDir = Split-Path -Parent $PSScriptRoot
$worktreeRoot = Split-Path -Parent $backendDir

if (-not (Test-Path -LiteralPath (Join-Path $worktreeRoot 'TimingCore.cs'))) {
    Write-Host "未找到后端源码，工作目录异常：$worktreeRoot" -ForegroundColor Red
    exit 1
}

$compiler = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = "$env:SystemRoot\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path -LiteralPath $compiler)) {
    Write-Host "找不到系统 csc.exe" -ForegroundColor Red
    exit 1
}

# 所有临时编译/测试产物都放在本 worktree 的 tests/backend 下，跑完 finally 彻底删除
$buildDir = Join-Path $PSScriptRoot ('.tmp-build-' + [Guid]::NewGuid().ToString('N'))
$dataDir = Join-Path $PSScriptRoot ('.tmp-data-' + [Guid]::NewGuid().ToString('N'))
$exePath = Join-Path $buildDir 'BackendTests.exe'

$exitCode = 1
try {
    New-Item -ItemType Directory -Path $buildDir -Force | Out-Null
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

    $sources = @(
        (Join-Path $worktreeRoot 'ITimerEngine.cs'),
        (Join-Path $worktreeRoot 'TimingCore.cs'),
        (Join-Path $worktreeRoot 'SettingsStore.cs'),
        (Join-Path $worktreeRoot 'SingleInstance.cs'),
        (Join-Path $PSScriptRoot 'BackendTests.cs')
    )
    foreach ($src in $sources) {
        if (-not (Test-Path -LiteralPath $src)) {
            throw "缺少编译源文件：$src"
        }
    }

    $compilerArgs = @(
        '/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/codepage:65001',
        "/out:$exePath",
        '/reference:System.dll',
        '/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll'
    ) + $sources

    Write-Host "== 编译后端无界面测试 ==" -ForegroundColor Cyan
    & $compiler $compilerArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Host "测试编译失败，csc 退出码：$LASTEXITCODE" -ForegroundColor Red
        $exitCode = 1
    } else {
        Write-Host "== 运行后端无界面测试 ==" -ForegroundColor Cyan
        & $exePath $dataDir
        $testExit = $LASTEXITCODE
        $exitCode = $testExit
    }
}
catch {
    Write-Host ("自测脚本异常：" + $_.Exception.Message) -ForegroundColor Red
    $exitCode = 1
}
finally {
    foreach ($dir in @($buildDir, $dataDir)) {
        if (Test-Path -LiteralPath $dir) {
            try {
                Get-ChildItem -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object {
                    try { $_.Attributes = 'Normal' } catch {}
                }
            } catch {}
            Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    $leftover = Get-ChildItem -LiteralPath $PSScriptRoot -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like '.tmp-*' }
    if ($leftover) {
        Write-Host ("警告：存在未清理的临时目录 " + ($leftover.Name -join ', ')) -ForegroundColor Yellow
    }
}

if ($exitCode -eq 0) {
    Write-Host "后端自测脚本结果：PASS（退出码 0）" -ForegroundColor Green
} else {
    Write-Host ("后端自测脚本结果：FAIL（退出码 " + $exitCode + "）") -ForegroundColor Red
}
exit $exitCode

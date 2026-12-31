# 一键编译桌面计时器（使用 Windows 自带的 .NET Framework C# 编译器）
$ErrorActionPreference = 'Stop'
$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = "$env:SystemRoot\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}

$sources = @(
    'Program.cs',
    'ITimerEngine.cs',
    'TimingCore.cs',
    'SettingsStore.cs',
    'SingleInstance.cs',
    'MainForm.Layout.cs',
    'MainForm.Events.cs',
    'NotificationForm.cs',
    'ThemePalette.cs',
    'UsageGuideForm.cs'
) | Where-Object { Test-Path -LiteralPath (Join-Path $projectDir $_) } | ForEach-Object { Join-Path $projectDir $_ }

$argsList = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    "/out:$projectDir\桌面计时器.exe",
    "/win32icon:$projectDir\桌面计时器.ico",
    '/reference:System.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll'
) + $sources

& $compiler $argsList

if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码：$LASTEXITCODE"
}
Write-Host "编译成功：$projectDir\桌面计时器.exe" -ForegroundColor Green

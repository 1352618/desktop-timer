# Phase 1 feasibility runner (C# 5 / .NET 4.0 environment, non-interactive).
# Compatible with Windows PowerShell 5.1 and PowerShell 7+.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tests\phase1\run-feasibility.ps1 [-DrillRef origin/feat/ui-shell]
[CmdletBinding()]
param(
    [string]$DrillRef = 'origin/feat/ui-shell'
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent (Split-Path -Parent $scriptDir)
$outDir = Join-Path $repoRoot 'docs\qa'
if (-not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

$runId = [guid]::NewGuid().ToString('N').Substring(0, 8)
$workTemp = Join-Path $env:TEMP ("dt-qa-p1-" + $runId)
New-Item -ItemType Directory -Path $workTemp -Force | Out-Null

function Find-Csc {
    $candidates = @(
        (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
        (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    throw 'csc.exe not found in Framework64 or Framework v4.0.30319'
}

$csc = Find-Csc
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$results = New-Object System.Collections.Generic.List[object]

function Get-GitText {
    param([string]$RepoPath, [string[]]$GitArgs)
    $oldEap = $ErrorActionPreference
    $oldLocks = $env:GIT_OPTIONAL_LOCKS
    $ErrorActionPreference = 'Continue'
    $env:GIT_OPTIONAL_LOCKS = '0'
    try {
        $raw = & git -C $RepoPath @GitArgs 2>&1
        $code = $LASTEXITCODE
        $text = (($raw | ForEach-Object { $_.ToString() }) -join "`n").Trim()
        return [pscustomobject]@{ exitCode = $code; text = $text }
    } finally {
        $ErrorActionPreference = $oldEap
        $env:GIT_OPTIONAL_LOCKS = $oldLocks
    }
}

function Add-SyntaxResult {
    param([string]$Name, [string]$Expected, [string]$Actual, [string]$Pass, [string]$Codes, [string]$FirstError, [string]$Note)
    $script:results.Add([pscustomobject]@{
        name = $Name
        expected = $Expected
        actual = $Actual
        pass = [bool]::Parse($Pass)
        codes = $Codes
        firstError = $FirstError
        note = $Note
    })
}

function Invoke-CscCompile {
    param([string]$WorkDir, [string[]]$SourceFiles, [string]$OutName, [string[]]$ExtraRefs, [string[]]$ExtraArgs)
    $outExe = Join-Path $WorkDir $OutName
    $refs = @('/reference:System.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll')
    if ($ExtraRefs) { $refs += $ExtraRefs }
    $cscArgs = @('/nologo', '/target:exe', '/platform:anycpu', '/codepage:65001', ('/out:' + $outExe))
    if ($ExtraArgs) { $cscArgs += $ExtraArgs }
    $cscArgs += ($refs + $SourceFiles)
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $csc $cscArgs 2>&1 | Out-String
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $oldEap
    }
    $matchesErr = [regex]::Matches($output, 'error\s+(CS\d+)')
    $codes = @()
    foreach ($m in $matchesErr) { if ($codes -notcontains $m.Groups[1].Value) { $codes += $m.Groups[1].Value } }
    $firstLine = ($output -split "`r?`n" | Where-Object { $_ -match 'error\s+CS\d+' } | Select-Object -First 1)
    if (-not $firstLine) { $firstLine = (($output -split "`r?`n") -join ' ').Trim() }
    if ($firstLine.Length -gt 260) { $firstLine = $firstLine.Substring(0, 260) }
    return [pscustomobject]@{
        exitCode = $code
        codes = ($codes -join ',')
        firstError = $firstLine
        raw = $output
        outExe = $outExe
    }
}

$allOk = $true
$tempWt = $null
try {
    # ---- 1. Environment info: csc / gh ----
    $cscHelp = & $csc '/help' 2>&1 | Out-String
    $nonEmptyLines = @($cscHelp -split "`r?`n" | Where-Object { $_.Trim().Length -gt 0 })
    $cscVerLine = if ($nonEmptyLines.Count -ge 2) { ($nonEmptyLines[0..1] -join ' ') } else { ($nonEmptyLines -join ' ') }
    $cscHelpLang = ($cscHelp -match 'langversion')
    $ghPath = (Get-Command gh.exe -ErrorAction SilentlyContinue).Source
    if (-not $ghPath) { $ghPath = (Get-Command gh -ErrorAction SilentlyContinue).Source }
    $ghVer = ''
    $ghAuthSummary = ''
    $ghAuthOk = $false
    if ($ghPath) {
        $ghVer = (& $ghPath '--version' 2>&1 | Select-Object -First 1) -join ' '
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        $authRaw = & $ghPath 'auth' 'status' 2>&1 | Out-String
        $authExit = $LASTEXITCODE
        $ErrorActionPreference = $oldEap
        $ghAuthOk = ($authExit -eq 0)
        # Do not persist token lines; extract login/scopes/protocol lines only.
        $safeLines = $authRaw -split "`r?`n" | Where-Object {
            $_ -notmatch 'Token:' -and $_ -notmatch 'Refresh token' -and $_ -match 'Logged in to|account |Token scopes|Git operations protocol'
        }
        $ghAuthSummary = ($safeLines -join ' | ')
        if (-not $ghAuthSummary) { $ghAuthSummary = "gh auth status exit=$authExit" }
    } else {
        $ghAuthSummary = 'gh CLI not found on PATH'
    }

    # ---- 2. C# 5 syntax whitelist & blacklist matrix ----
    $synRoot = Join-Path $workTemp 'syntax'
    New-Item -ItemType Directory -Path $synRoot -Force | Out-Null

    # Positive multi-file test (3 files, partial class, generics, ??, delegate, lambdas, LINQ, default/named args, Nullable, P/Invoke, async-free)
    $posDir = Join-Path $synRoot 'positive'
    New-Item -ItemType Directory -Path $posDir -Force | Out-Null
    $p1 = Join-Path $posDir 'PartA.cs'
    $p2 = Join-Path $posDir 'PartB.cs'
    $p3 = Join-Path $posDir 'Main.cs'
    [System.IO.File]::WriteAllText($p1, @'
using System;
using System.Collections.Generic;
namespace PosNs {
    public partial class Widget {
        private int _v;
        public int Value { get { return _v; } private set { _v = value; } }
        public string Name { get; private set; }
        public DateTime? When { get; private set; }
        public void Init(int v = 7, string name = "默认") { Value = v; Name = name ?? "x"; When = null; }
        public int Calc(int a, int b) { Func<int,int> f = delegate(int x) { return x * 2; }; Func<int,int> g = (x) => x + 1; List<int> l = new List<int>(); for (int i=0;i<b;i++) l.Add(f(i)); return a + l.Count + g(a); }
    }
}
'@, (New-Object System.Text.UTF8Encoding($true)))
    [System.IO.File]::WriteAllText($p2, @'
using System.Runtime.InteropServices;
namespace PosNs {
    public partial class Widget {
        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
        public ulong NowMs() { return GetTickCount64(); }
        public string Fmt(string s, int n) { return string.Format("{0}:{1}", s, n); }
    }
}
'@, (New-Object System.Text.UTF8Encoding($true)))
    [System.IO.File]::WriteAllText($p3, @'
using System;
namespace PosNs {
    internal static class Entry {
        [STAThread] private static int Main() { Widget w = new Widget(); w.Init(name: "计时"); return (w.Calc(1, b: 3) == 6 && w.Fmt("a", 2) == "a:2" && w.NowMs() > 0) ? 0 : 2; }
    }
}
'@, (New-Object System.Text.UTF8Encoding($true)))
    $posRes = Invoke-CscCompile -WorkDir $posDir -SourceFiles @($p1, $p2, $p3) -OutName 'pos.exe' -ExtraRefs @()
    $posRunExit = -1
    if ($posRes.exitCode -eq 0) {
        & $posRes.outExe | Out-Null
        $posRunExit = $LASTEXITCODE
    }
    Add-SyntaxResult -Name 'multi-file-basic-csharp5' -Expected 'compile-and-run(0)' -Actual ("compileExit={0}, runExit={1}" -f $posRes.exitCode, $posRunExit) -Pass (($posRes.exitCode -eq 0 -and $posRunExit -eq 0).ToString()) -Codes $posRes.codes -FirstError $posRes.firstError -Note 'partial class across 3 files, private set, ??, delegate, lambda, default/named args, Nullable, DllImport, string.Format, LINQ(List), Chinese literal'

    # Negative syntax cases: name -> code snippet body inside class C / top-level statements
    $cases = New-Object System.Collections.Generic.List[object]
    $cases.Add([pscustomobject]@{ name = 'string-interpolation-$()'; member = 'public string M(string x) { return $"hi {x}"; }'; expectFail = $true; note = 'C# 6' })
    $cases.Add([pscustomobject]@{ name = 'nameof-operator'; member = 'public string M(string x) { return nameof(x); }'; expectFail = $true; note = 'C# 6' })
    $cases.Add([pscustomobject]@{ name = 'null-conditional-?.'; member = 'public int M(string x) { return x?.Length ?? 0; }'; expectFail = $true; note = 'C# 6' })
    $cases.Add([pscustomobject]@{ name = 'null-conditional-element-?[]'; member = 'public int M(int[] a) { return a?[0] ?? 0; }'; expectFail = $true; note = 'C# 6' })
    $cases.Add([pscustomobject]@{ name = 'null-coalescing-assign-??='; member = 'public void M(string x) { string y = null; y ??= "a"; }'; expectFail = $true; note = 'C# 8' })
    $cases.Add([pscustomobject]@{ name = 'expression-bodied-method-=>'; member = 'public int M(int x) => x + 1;'; expectFail = $true; note = 'C# 6 method body (distinct from lambda =>)' })
    $cases.Add([pscustomobject]@{ name = 'expression-bodied-property-=>'; member = 'public int P => 42;'; expectFail = $true; note = 'C# 6 property body' })
    $cases.Add([pscustomobject]@{ name = 'auto-property-initializer'; member = 'public int P { get; set; } = 5;'; expectFail = $true; note = 'C# 6' })
    $cases.Add([pscustomobject]@{ name = 'getter-only-auto-property'; member = 'public int P { get; }'; expectFail = $true; note = 'C# 6' })
    $cases.Add([pscustomobject]@{ name = 'out-var-inline-declaration'; member = 'public bool M(string s) { return int.TryParse(s, out var n); }'; expectFail = $true; note = 'C# 7' })
    $cases.Add([pscustomobject]@{ name = 'tuple-literal-and-deconstruction'; member = 'public int M() { var t = (1, 2); int a, b; (a, b) = t; return a; }'; expectFail = $true; note = 'C# 7 tuple syntax' })
    $cases.Add([pscustomobject]@{ name = 'is-type-pattern-matching'; member = 'public bool M(object o) { return o is string s && s.Length > 0; }'; expectFail = $true; note = 'C# 7 pattern matching' })
    $cases.Add([pscustomobject]@{ name = 'switch-pattern-case-type'; member = 'public int M(object o) { switch (o) { case string s: return 1; default: return 0; } }'; expectFail = $true; note = 'C# 7 switch pattern' })
    $cases.Add([pscustomobject]@{ name = 'local-function'; member = 'public int M() { int Local(int z) { return z; } return Local(1); }'; expectFail = $true; note = 'C# 7 local function' })
    $cases.Add([pscustomobject]@{ name = 'using-static-directive'; member = 'public double M(double x) { return System.Math.Abs(x); }'; extraTop = 'using static System.Math;'; expectFail = $true; note = 'C# 6 using static (negative control via top-level directive)' })
    $cases.Add([pscustomobject]@{ name = 'throw-expression'; member = 'public string M(string s) { return s ?? throw new System.ArgumentNullException("s"); }'; expectFail = $true; note = 'C# 7 throw expression' })
    $cases.Add([pscustomobject]@{ name = 'default-literal'; member = 'public int M(int x = default) { return x; }'; expectFail = $true; note = 'C# 7.1 default literal' })
    $cases.Add([pscustomobject]@{ name = 'dynamic-noconfig-only-3-contract-refs'; member = 'public int M() { dynamic d = 1; return d + 1; }'; extraArgs = @('/noconfig'); expectFail = $true; note = 'C# 4 syntax: compiles under default csc.rsp (which secretly references Microsoft.CSharp.dll!), but REJECTED with /noconfig + 3 contract refs -> blacklist dynamic' })
    $cases.Add([pscustomobject]@{ name = 'linq-noconfig-without-system-core'; member = 'public int M() { var list = new System.Collections.Generic.List<int> { 1, 2, 3 }; return System.Linq.Enumerable.Count(list); }'; extraArgs = @('/noconfig'); expectFail = $true; note = 'System.Linq.Enumerable lives in System.Core.dll (not in contract 3 explicit refs, but auto-included by default csc.rsp under current build.ps1). Pure List<T>.Count needs no LINQ.' })
    $cases.Add([pscustomobject]@{ name = 'getter-only-ok-control-null-coalesce-??'; member = 'public string M(string x) { return x ?? "ok"; }'; expectFail = $false; note = 'positive control: ?? IS C# 2, allowed' })
    $cases.Add([pscustomobject]@{ name = 'object-collection-initializer-linq'; member = 'public int M() { var list = new System.Collections.Generic.List<int> { 1, 2, 3 }; int q = System.Linq.Enumerable.Count(list); return q; }'; expectFail = $false; note = 'positive control: C# 3 initializers + LINQ allowed' })

    foreach ($c in $cases) {
        $d = Join-Path $synRoot ($c.name -replace '[^A-Za-z0-9]', '_')
        New-Item -ItemType Directory -Path $d -Force | Out-Null
        $topExtra = ''
        if ($c.PSObject.Properties['extraTop']) { $topExtra = [string]$c.extraTop }
        $src = @"
$topExtra
using System;
namespace SynProbe { public sealed class C { public static void Main() { } $($c.member) } }
"@
        if ($c.name -eq 'using-static-directive') {
            $src = "using System;`nusing static System.Math;`nnamespace SynProbe { public sealed class C { public static void Main() { } public double M(double x) { return Abs(x); } } }"
        }
        $f = Join-Path $d 'Case.cs'
        [System.IO.File]::WriteAllText($f, $src, (New-Object System.Text.UTF8Encoding($true)))
        $exArgs = @()
        if ($c.PSObject.Properties['extraArgs'] -and $c.extraArgs) { $exArgs = @($c.extraArgs) }
        $r = Invoke-CscCompile -WorkDir $d -SourceFiles @($f) -OutName 'case.exe' -ExtraRefs @() -ExtraArgs $exArgs
        $isOk = if ($c.expectFail) { ($r.exitCode -ne 0) } else { ($r.exitCode -eq 0) }
        $actual = if ($r.exitCode -ne 0) { 'REJECTED' } else { 'COMPILED' }
        Add-SyntaxResult -Name $c.name -Expected $(if ($c.expectFail) { 'REJECTED' } else { 'COMPILED' }) -Actual $actual -Pass $isOk.ToString() -Codes $r.codes -FirstError $r.firstError -Note $c.note
    }

    # Special runtime-compat probe: async/await is C# 5 syntax, but relies on .NET 4.5+ AsyncTaskMethodBuilder BCL types
    $asyncDir = Join-Path $synRoot 'async_check'
    New-Item -ItemType Directory -Path $asyncDir -Force | Out-Null
    $asyncFile = Join-Path $asyncDir 'Async.cs'
    [System.IO.File]::WriteAllText($asyncFile, @'
using System.Threading.Tasks;
namespace SynProbe { public sealed class C { public static void Main() { } public async Task<int> M() { await Task.Delay(10); return 1; } } }
'@, (New-Object System.Text.UTF8Encoding($true)))
    $asyncRes = Invoke-CscCompile -WorkDir $asyncDir -SourceFiles @($asyncFile) -OutName 'async.exe' -ExtraRefs @()
    # Compile tiny RefDump.exe so Assembly.LoadFrom runs in a short-lived child process (never locks exes in orchestrator)
    $refDumpDir = Join-Path $workTemp 'refdump'
    New-Item -ItemType Directory -Path $refDumpDir -Force | Out-Null
    $refDumpSrc = Join-Path $refDumpDir 'RefDump.cs'
    [System.IO.File]::WriteAllText($refDumpSrc, @'
using System;
using System.Reflection;
internal static class RefDump {
    private static void Main(string[] args) {
        Assembly a = Assembly.LoadFrom(args[0]);
        string[] parts = new string[a.GetReferencedAssemblies().Length];
        AssemblyName[] names = a.GetReferencedAssemblies();
        for (int i = 0; i < names.Length; i++) parts[i] = names[i].Name + "=" + names[i].Version.ToString();
        Console.WriteLine(string.Join(", ", parts));
    }
}
'@, (New-Object System.Text.UTF8Encoding($true)))
    $refDumpExe = Join-Path $refDumpDir 'RefDump.exe'
    $oldEapR = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & $csc '/nologo' '/target:exe' ('/out:' + $refDumpExe) $refDumpSrc 2>&1 | Out-Null
    $ErrorActionPreference = $oldEapR

    $asyncAsmRefs = ''
    if ($asyncRes.exitCode -eq 0) {
        $asyncAsmRefs = ((& $refDumpExe $asyncRes.outExe) -join ' ').Trim()
    }
    Add-SyntaxResult -Name 'async-await-on-net40-refassemblies' -Expected 'INFO (C#5 syntax; avoid on pure .NET 4.0 target)' -Actual $(if ($asyncRes.exitCode -eq 0) { 'COMPILED on local csc (machine has .NET 4.8 in-place BCL)' } else { 'REJECTED' }) -Pass 'True' -Codes $asyncRes.codes -FirstError $asyncRes.firstError -Note ("referenced assemblies: " + $asyncAsmRefs + " || Task.Delay & AsyncTaskMethodBuilder are .NET 4.5+ BCL APIs (absent on clean .NET 4.0 runtime). Engine must not use async/await anyway per contract no-background-thread rule.")

    # Probe referenced assembly versions for positive exe (verify System=4.0.0.0 etc.) via child RefDump.exe
    $posRefs = if (Test-Path -LiteralPath $posRes.outExe) { @(((& $refDumpExe $posRes.outExe) -join ' ') -split ', ') } else { @() }

    # ---- 3. Compile & run non-interactive FeasProbe.exe against target SettingsStore/SingleInstance ----
    $probeDir = Join-Path $workTemp 'probe'
    New-Item -ItemType Directory -Path $probeDir -Force | Out-Null
    $probeFiles = @()
    foreach ($fn in @('FeasProbe.cs', 'SettingsStore.cs', 'SingleInstance.cs', 'ITimerEngine.cs')) {
        $srcPath = if ($fn -eq 'FeasProbe.cs') { Join-Path $scriptDir $fn } else { Join-Path $repoRoot $fn }
        $dstPath = Join-Path $probeDir $fn
        Copy-Item -LiteralPath $srcPath -Destination $dstPath -Force
        $probeFiles += $dstPath
    }
    $probeCompile = Invoke-CscCompile -WorkDir $probeDir -SourceFiles $probeFiles -OutName 'probe.exe' -ExtraRefs @()
    $probeResults = New-Object System.Collections.Generic.List[object]
    $probeExit = -999
    if ($probeCompile.exitCode -eq 0) {
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        $probeOut = & $probeCompile.outExe 2>&1 | Out-String
        $probeExit = $LASTEXITCODE
        $ErrorActionPreference = $oldEap
        foreach ($line in ($probeOut -split "`r?`n")) {
            if ($line.StartsWith('EV|')) {
                $parts = $line.Substring(3) -split '\|', 4
                if ($parts.Count -eq 4) {
                    $probeResults.Add([pscustomobject]@{
                        section = $parts[0]
                        name = $parts[1]
                        status = $parts[2]
                        detail = $parts[3]
                    })
                }
            }
        }
        if ($probeResults.Count -eq 0) {
            $probeResults.Add([pscustomobject]@{ section = 'probe'; name = 'raw-output'; status = 'FAIL'; detail = $probeOut })
        }
    } else {
        $allOk = $false
        $probeResults.Add([pscustomobject]@{ section = 'probe'; name = 'compile'; status = 'FAIL'; detail = $probeCompile.firstError })
    }

    # Also verify reference assemblies of probe.exe (System.Drawing / System.Windows.Forms 4.0.0.0)
    $probeRefInfo = ''
    if ($probeCompile.exitCode -eq 0) {
        $probeRefInfo = ((& $refDumpExe $probeCompile.outExe) -join ' ').Trim()
    }

    # ---- 4. Git worktree isolation drill (temporary detached worktree under %TEMP%\dt-qa-*) ----
    $oldGitLocks = $env:GIT_OPTIONAL_LOCKS
    $env:GIT_OPTIONAL_LOCKS = '0'
    $wtReport = [ordered]@{}
    try {
        $qaHeadBefore = (Get-GitText $repoRoot @('rev-parse', 'HEAD')).text
        $qaBranchBefore = (Get-GitText $repoRoot @('rev-parse', '--abbrev-ref', 'HEAD')).text
        $qaTrackedDiffBefore = ((Get-GitText $repoRoot @('diff', '--name-only')).text -split "`n" | Where-Object { $_ }) -join ';'
        $qaBranchHashBefore = (Get-GitText $repoRoot @('rev-parse', 'feat/qa-harness')).text
        $wtPorcelainBefore = (Get-GitText $repoRoot @('worktree', 'list', '--porcelain')).text
        $mainWtPath = $null
        foreach ($ln in ($wtPorcelainBefore -split "`n")) {
            if ($ln -like 'worktree *') { $mainWtPath = $ln.Substring(9); break }
        }
        $mainHeadBefore = ''
        if ($mainWtPath) { $mainHeadBefore = (Get-GitText $mainWtPath @('rev-parse', 'HEAD')).text }

        # Best-effort fetch (transient network reset must not abort probe; fall back to already-fetched remote refs)
        $fetchNote = 'ok'
        $oldEapF = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $fetchRaw = (& git -C $repoRoot fetch origin --prune 2>&1 | ForEach-Object { $_.ToString() }) -join "`n"
            $fetchExit = $LASTEXITCODE
            if ($fetchExit -ne 0) { $fetchNote = "exit=$fetchExit (using local cached origin refs): " + $fetchRaw }
        } finally {
            $ErrorActionPreference = $oldEapF
        }

        $refRes = Get-GitText $repoRoot @('rev-parse', '--verify', ($DrillRef + '^{commit}'))
        if ($refRes.exitCode -ne 0 -or -not $refRes.text) {
            $DrillRef = 'origin/main'
            $refRes = Get-GitText $repoRoot @('rev-parse', '--verify', ($DrillRef + '^{commit}'))
        }
        $refSha = $refRes.text

        $tempWt = Join-Path $env:TEMP ("dt-qa-wt-" + $runId)
        $tempWtPath = $tempWt
        $oldEap2 = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            $wtAddOut = (& git -C $repoRoot worktree add --detach $tempWt $DrillRef 2>&1) -join "`n"
            $wtAddExit = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $oldEap2
            $env:GIT_OPTIONAL_LOCKS = $oldGitLocks
        }

        $detachedBranch = ''
        $wtHead = ''
        $buildExit = -999
        $buildTail = ''
        $exeBuiltInTemp = $false
        $buildPs1HasBom = $false
        $directBuildExit = 0
        $directBuildNote = ''
        if ($wtAddExit -eq 0 -and (Test-Path -LiteralPath $tempWt)) {
            $detachedBranch = (Get-GitText $tempWt @('branch', '--show-current')).text
            $wtHead = (Get-GitText $tempWt @('rev-parse', 'HEAD')).text

            $bpPath = Join-Path $tempWt 'build.ps1'
            $bpBytes = [System.IO.File]::ReadAllBytes($bpPath)
            $buildPs1HasBom = ($bpBytes.Length -ge 3 -and $bpBytes[0] -eq 0xEF -and $bpBytes[1] -eq 0xBB -and $bpBytes[2] -eq 0xBF)

            $oldEap = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            Push-Location -LiteralPath $tempWt
            try {
                if (-not $buildPs1HasBom) {
                    # Evidence run: unmodified build.ps1 under Windows PowerShell 5.1 on ACP=936
                    $directOut = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $bpPath 2>&1 | Out-String
                    $directBuildExit = $LASTEXITCODE
                    $dl = @($directOut -split "`r?`n" | Where-Object { $_ -match 'CS\d+|error|LastWrite|编译|build' -or $_.Trim().Length -gt 0 })
                    $csLines = @($directOut -split "`r?`n" | Where-Object { $_ -match 'CS\d+' } | Select-Object -First 3)
                    $directBuildNote = ("direct build.ps1 (no BOM) under powershell.exe 5.1 exit={0}; first CS lines: {1}" -f $directBuildExit, ($csLines -join ' || '))

                    # BOM-normalized temp copy (proves failure is purely PS 5.1 script encoding, not C# sources)
                    $bomCopy = Join-Path $tempWt '_qa_build_bom.ps1'
                    $utf8NoBomRead = New-Object System.Text.UTF8Encoding($false)
                    $bpText = [System.IO.File]::ReadAllText($bpPath, $utf8NoBomRead)
                    [System.IO.File]::WriteAllText($bomCopy, $bpText, (New-Object System.Text.UTF8Encoding($true)))
                    $buildOut = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $bomCopy 2>&1 | Out-String
                    $buildExit = $LASTEXITCODE
                } else {
                    $buildOut = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $bpPath 2>&1 | Out-String
                    $buildExit = $LASTEXITCODE
                    $directBuildExit = $buildExit
                    $directBuildNote = 'build.ps1 already has UTF-8 BOM; ran directly'
                }
            } finally {
                Pop-Location
                $ErrorActionPreference = $oldEap
            }
            $btLines = @($buildOut -split "`r?`n" | Where-Object { $_.Trim().Length -gt 0 })
            if ($btLines.Count -gt 0) {
                $take = [Math]::Min(3, $btLines.Count)
                $buildTail = ($btLines[($btLines.Count - $take)..($btLines.Count - 1)] -join ' | ')
            }
            $exeBuiltInTemp = Test-Path -LiteralPath (Join-Path $tempWt '桌面计时器.exe')
        }

        # Remove temp worktree
        $wtRemoveExit = -1
        $wtRemoveErr = ''
        if ($tempWtPath -and (Test-Path -LiteralPath $tempWtPath)) {
            $env:GIT_OPTIONAL_LOCKS = '0'
            $oldEap3 = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                $rmOut = (& git -C $repoRoot worktree remove --force $tempWtPath 2>&1) -join "`n"
                $wtRemoveExit = $LASTEXITCODE
            } finally {
                $ErrorActionPreference = $oldEap3
            }
            $wtRemoveErr = $rmOut
            $env:GIT_OPTIONAL_LOCKS = $oldGitLocks
            if ($wtRemoveExit -ne 0 -and (Test-Path -LiteralPath $tempWtPath)) {
                Remove-Item -LiteralPath $tempWtPath -Recurse -Force -ErrorAction SilentlyContinue
                & git -C $repoRoot worktree prune | Out-Null
            }
        }
        $tempWt = $null

        $qaHeadAfter = (Get-GitText $repoRoot @('rev-parse', 'HEAD')).text
        $qaBranchAfter = (Get-GitText $repoRoot @('rev-parse', '--abbrev-ref', 'HEAD')).text
        $qaTrackedDiffAfter = ((Get-GitText $repoRoot @('diff', '--name-only')).text -split "`n" | Where-Object { $_ }) -join ';'
        $qaBranchHashAfter = (Get-GitText $repoRoot @('rev-parse', 'feat/qa-harness')).text
        $worktreeListAfter = (Get-GitText $repoRoot @('worktree', 'list', '--porcelain')).text
        $mainHeadAfter = ''
        if ($mainWtPath) { $mainHeadAfter = (Get-GitText $mainWtPath @('rev-parse', 'HEAD')).text }
        $tempWtDeleted = -not (Test-Path -LiteralPath $tempWtPath)
        $tempWtStillListed = ($worktreeListAfter -like ("*" + $tempWtPath + "*"))

        $wtReport = [ordered]@{
            drillRef = $DrillRef
            drillRefSha = $refSha
            fetchNote = $fetchNote
            worktreeAddExit = $wtAddExit
            worktreeAddMessage = $wtAddOut
            detachedBranchName = $detachedBranch
            detachedHeadSha = $wtHead
            buildExitCode = $buildExit
            buildOutputTail = $buildTail
            exeBuiltInTempWorktree = $exeBuiltInTemp
            buildPs1HasBom = $buildPs1HasBom
            directBuildExit = $directBuildExit
            directBuildNote = $directBuildNote
            worktreeRemoveExit = $wtRemoveExit
            worktreeRemoveError = $wtRemoveErr
            tempWorktreeDirDeleted = $tempWtDeleted
            tempWorktreeStillListed = $tempWtStillListed
            qaHeadBefore = $qaHeadBefore
            qaHeadAfter = $qaHeadAfter
            qaBranchBefore = $qaBranchBefore
            qaBranchAfter = $qaBranchAfter
            qaTrackedDiffBefore = $qaTrackedDiffBefore
            qaTrackedDiffAfter = $qaTrackedDiffAfter
            mainWorktreeHeadBefore = $mainHeadBefore
            mainWorktreeHeadAfter = $mainHeadAfter
            pass = ($wtAddExit -eq 0 -and $wtHead -eq $refSha -and $detachedBranch -eq '' -and $buildExit -eq 0 -and $exeBuiltInTemp -and
                    $qaHeadBefore -eq $qaHeadAfter -and $qaBranchAfter -eq 'feat/qa-harness' -and
                    $qaTrackedDiffBefore -eq $qaTrackedDiffAfter -and $qaBranchHashBefore -eq $qaBranchHashAfter -and
                    $mainHeadBefore -eq $mainHeadAfter -and $wtRemoveExit -eq 0 -and $tempWtDeleted -and -not $tempWtStillListed)
        }
        if (-not $wtReport.pass) { $allOk = $false }
    } finally {
        $env:GIT_OPTIONAL_LOCKS = $oldGitLocks
        if ($tempWt -and (Test-Path -LiteralPath $tempWt)) {
            & git -C $repoRoot worktree remove --force $tempWt 2>&1 | Out-Null
        }
    }

    # ---- 5. Aggregate and write JSON ----
    $synFailCount = @($results | Where-Object { -not $_.pass }).Count
    if ($synFailCount -gt 0 -or $probeCompile.exitCode -ne 0) { $allOk = $false }

    $summary = [ordered]@{
        generatedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss zzz')
        osVersion = [System.Environment]::OSVersion.VersionString
        os64Bit = [Environment]::Is64BitOperatingSystem
        process64Bit = [Environment]::Is64BitProcess
        powershellVersion = $PSVersionTable.PSVersion.ToString()
        cscPath = $csc
        cscVersionLine = $cscVerLine.Trim()
        cscSupportsLangVersionFlag = $cscHelpLang
        ghPath = $ghPath
        ghVersion = $ghVer
        ghAuthOk = $ghAuthOk
        ghAuthSummary = $ghAuthSummary
        positiveAssemblyReferences = ($posRefs -join ', ')
        probeAssemblyReferences = $probeRefInfo
        probeExitCode = $probeExit
        syntaxMatrix = $results.ToArray()
        probeResults = $probeResults.ToArray()
        worktreeDrill = $wtReport
        overallAllAssertionsPass = $allOk
    }

    $jsonPath = Join-Path $outDir 'feasibility-results.json'
    $jsonText = $summary | ConvertTo-Json -Depth 8
    [System.IO.File]::WriteAllText($jsonPath, $jsonText, $utf8NoBom)

    Write-Output ("JSON written: " + $jsonPath)
    Write-Output ("Syntax checks: " + $results.Count + " total, unexpected=" + $synFailCount)
    Write-Output ("Probe compile exit: " + $probeCompile.exitCode + ", probe run exit: " + $probeExit)
    foreach ($pr in $probeResults) {
        Write-Output ("  [{0}] {1}/{2}: {3}" -f $pr.status, $pr.section, $pr.name, $pr.detail)
    }
    Write-Output ("Worktree drill pass: " + $wtReport.pass + " (ref=" + $wtReport.drillRef + ", buildExit=" + $wtReport.buildExitCode + ", removeExit=" + $wtReport.worktreeRemoveExit + ")")
    Write-Output ("csc: " + $cscVerLine)
    Write-Output ("gh auth ok: " + $ghAuthOk + " | " + $ghAuthSummary)
    Write-Output ("Overall assertions pass: " + $allOk)
    if ($allOk) { exit 0 } else { exit 1 }
}
finally {
    if (Test-Path -LiteralPath $workTemp) {
        Remove-Item -LiteralPath $workTemp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

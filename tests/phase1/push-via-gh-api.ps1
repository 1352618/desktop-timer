# Fallback fast-forward-only branch push via GitHub Git Data API (api.github.com) when direct git push to github.com:443 fails.
# Preserves exact commit SHA (verifies returned SHA == local git commit SHA) and never force-pushes.
# Compatible with Windows PowerShell 5.1 and PowerShell 7+.
[CmdletBinding()]
param(
    [string]$Branch = '',
    [string]$Repo = '1352618/desktop-timer',
    [string]$RepoRoot = ''
)

$ErrorActionPreference = 'Stop'
if (-not $RepoRoot) {
    # Script is under tests/phase1 -> repo root is two levels above
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
    $RepoRoot = Split-Path -Parent (Split-Path -Parent $scriptDir)
}
if (-not $Branch) {
    $Branch = ((@(& git -C $RepoRoot 'rev-parse' '--abbrev-ref' 'HEAD')) -join "`n").Trim()
}
if ($Branch -eq 'main' -or $Branch -eq 'master') {
    throw ("Refusing to push protected main/master branch via helper: " + $Branch)
}

function Invoke-GitRawBytes {
    param([string]$RepoDir, [string[]]$GitArgs)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $allArgs = @('-C', $RepoDir) + $GitArgs
    # Build quoted argument string safely for ProcessStartInfo.Arguments
    $quoted = foreach ($a in $allArgs) {
        if ($a -match '[\s"]') { '"' + ($a -replace '"', '\"') + '"' } else { $a }
    }
    $psi.Arguments = ($quoted -join ' ')
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $ms = New-Object System.IO.MemoryStream
    $p.StandardOutput.BaseStream.CopyTo($ms)
    $errText = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    $code = $p.ExitCode
    $bytes = $ms.ToArray()
    $ms.Dispose()
    $p.Dispose()
    if ($code -ne 0) {
        throw ("git " + ($GitArgs -join ' ') + " failed (exit " + $code + "): " + $errText)
    }
    return ,$bytes
}

function Invoke-GitTextSafe {
    param([string]$RepoDir, [string[]]$GitArgs)
    $bytes = Invoke-GitRawBytes $RepoDir $GitArgs
    return [System.Text.Encoding]::UTF8.GetString($bytes).Trim()
}

function Invoke-GhApiJson {
    param([string]$Method, [string]$Endpoint, $BodyObject)
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $tmpIn = $null
    try {
        if ($null -ne $BodyObject) {
            $tmpIn = Join-Path $env:TEMP ("dt-qa-ghapi-" + [guid]::NewGuid().ToString('N').Substring(0, 8) + ".json")
            $json = $BodyObject | ConvertTo-Json -Depth 12 -Compress
            [System.IO.File]::WriteAllText($tmpIn, $json, (New-Object System.Text.UTF8Encoding($false)))
            $raw = & gh.exe 'api' -X $Method $Endpoint --input $tmpIn 2>&1
        } else {
            $raw = & gh.exe 'api' -X $Method $Endpoint 2>&1
        }
        $code = $LASTEXITCODE
        $text = (($raw | ForEach-Object { $_.ToString() }) -join "`n")
    } finally {
        $ErrorActionPreference = $oldEap
        if ($tmpIn -and (Test-Path -LiteralPath $tmpIn)) { Remove-Item -LiteralPath $tmpIn -Force -ErrorAction SilentlyContinue }
    }
    if ($code -ne 0) {
        throw ("gh api " + $Method + " " + $Endpoint + " failed (exit " + $code + "): " + $text)
    }
    if (-not $text.Trim()) { return $null }
    return ($text | ConvertFrom-Json)
}

# 1. Read current remote branch ref
$remoteRefObj = $null
$oldEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$remoteShaRaw = (& gh.exe 'api' ("repos/" + $Repo + "/git/ref/heads/" + $Branch) --jq '.object.sha' 2>$null)
$remoteRefExit = $LASTEXITCODE
$ErrorActionPreference = $oldEap

$branchSha = Invoke-GitTextSafe $RepoRoot @('rev-parse', $Branch)
$remoteSha = ''
if ($remoteRefExit -eq 0 -and $remoteShaRaw) { $remoteSha = (($remoteShaRaw -join "`n").Trim()) }

if (-not $remoteSha) {
    # Branch does not exist remotely yet: must already exist locally, base can be its first parent if single new commit; otherwise throw
    throw ("Remote branch refs/heads/$Branch not found or API error; create it via normal push or pass existing remote branch.")
}

# 2. Verify fast-forward (remote SHA must be ancestor of local branch tip)
$isAncestorExit = 0
$oldEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& git -C $RepoRoot 'merge-base' '--is-ancestor' $remoteSha $branchSha 2>$null
$isAncestorExit = $LASTEXITCODE
$ErrorActionPreference = $oldEap
if ($isAncestorExit -ne 0) {
    throw ("Remote $Branch ($remoteSha) is NOT an ancestor of local tip ($branchSha). Refuse non-fast-forward push.")
}

if ($remoteSha -eq $branchSha) {
    & git -C $RepoRoot 'update-ref' ("refs/remotes/origin/" + $Branch) $branchSha
    & git -C $RepoRoot 'branch' ("--set-upstream-to=origin/" + $Branch) $Branch | Out-Null
    Write-Output ("Already up to date on remote: " + $branchSha)
    exit 0
}

$commitsToPush = @((Invoke-GitTextSafe $RepoRoot @('rev-list', '--reverse', ($remoteSha + '..' + $branchSha))) -split "`n" | Where-Object { $_.Trim() } | ForEach-Object { $_.Trim() })
Write-Output ("Uploading " + $commitsToPush.Count + " commit(s) from " + $remoteSha.Substring(0,7) + " to " + $branchSha.Substring(0,7) + " via Git Data API...")

$parentSha = $remoteSha
foreach ($c in $commitsToPush) {
    $localParent = Invoke-GitTextSafe $RepoRoot @('rev-parse', ($c + '^'))
    if ($localParent -ne $parentSha) {
        throw ("Commit chain mismatch at $c: parent=$localParent expected=$parentSha")
    }

    # Parse full recursive file list of this commit and its parent
    $curRaw = [System.Text.Encoding]::UTF8.GetString((Invoke-GitRawBytes $RepoRoot @('ls-tree', '-r', '-z', $c)))
    $parRaw = [System.Text.Encoding]::UTF8.GetString((Invoke-GitRawBytes $RepoRoot @('ls-tree', '-r', '-z', $parentSha)))

    $parMap = @{}
    foreach ($line in ($parRaw -split "`0")) {
        if (-not $line.Trim()) { continue }
        $idx = $line.IndexOf("`t")
        $meta = $line.Substring(0, $idx) -split ' '
        $pPath = $line.Substring($idx + 1)
        $parMap[$pPath] = @{ mode = $meta[0]; type = $meta[1]; sha = $meta[2] }
    }

    $treeItems = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($line in ($curRaw -split "`0")) {
        if (-not $line.Trim()) { continue }
        $idx = $line.IndexOf("`t")
        $meta = $line.Substring(0, $idx) -split ' '
        $mode = $meta[0]; $type = $meta[1]; $sha = $meta[2]
        $path = $line.Substring($idx + 1)
        $seen[$path] = $true
        $changed = $true
        if ($parMap.ContainsKey($path)) {
            $p = $parMap[$path]
            if ($p.sha -eq $sha -and $p.mode -eq $mode) { $changed = $false }
        }
        if ($changed) {
            if ($type -ne 'blob') { throw ("Unexpected non-blob entry in ls-tree -r: " + $path + " type=" + $type) }
            $blobBytes = Invoke-GitRawBytes $RepoRoot @('cat-file', 'blob', $sha)
            $b64 = [Convert]::ToBase64String($blobBytes)
            $blobResp = Invoke-GhApiJson 'POST' ("repos/" + $Repo + "/git/blobs") @{ content = $b64; encoding = 'base64' }
            if ($blobResp.sha -ne $sha) {
                throw ("Blob SHA mismatch for $path: local=$sha remote=$($blobResp.sha)")
            }
            $treeItems.Add(@{ path = $path; mode = $mode; type = 'blob'; sha = $sha })
        }
    }
    foreach ($oldPath in $parMap.Keys) {
        if (-not $seen.ContainsKey($oldPath)) {
            $treeItems.Add(@{ path = $oldPath; mode = '100644'; type = 'blob'; sha = $null })
        }
    }

    $expectedTreeSha = Invoke-GitTextSafe $RepoRoot @('rev-parse', ($c + '^{tree}'))
    $parentTreeSha = Invoke-GitTextSafe $RepoRoot @('rev-parse', ($parentSha + '^{tree}'))
    $treeBody = @{ base_tree = $parentTreeSha; tree = $treeItems.ToArray() }
    $treeResp = Invoke-GhApiJson 'POST' ("repos/" + $Repo + "/git/trees") $treeBody
    if ($treeResp.sha -ne $expectedTreeSha) {
        throw ("Tree SHA mismatch for commit $c: local=$expectedTreeSha api=$($treeResp.sha)")
    }

    # Exact commit metadata from raw commit header + message
    $commitRawBytes = Invoke-GitRawBytes $RepoRoot @('cat-file', 'commit', $c)
    $commitText = [System.Text.Encoding]::UTF8.GetString($commitRawBytes)
    $sepIdx = $commitText.IndexOf("`n`n")
    if ($sepIdx -lt 0) { throw ("Malformed commit object $c") }
    $message = $commitText.Substring($sepIdx + 2)
    # git stores messages with trailing LF; PowerShell string Substring preserves exact characters.

    $authorName = Invoke-GitTextSafe $RepoRoot @('log', '-1', '--format=%an', $c)
    $authorEmail = Invoke-GitTextSafe $RepoRoot @('log', '-1', '--format=%ae', $c)
    $authorDate = Invoke-GitTextSafe $RepoRoot @('log', '-1', '--format=%aI', $c)
    $committerName = Invoke-GitTextSafe $RepoRoot @('log', '-1', '--format=%cn', $c)
    $committerEmail = Invoke-GitTextSafe $RepoRoot @('log', '-1', '--format=%ce', $c)
    $committerDate = Invoke-GitTextSafe $RepoRoot @('log', '-1', '--format=%cI', $c)

    $commitBody = @{
        message = $message
        tree = $expectedTreeSha
        parents = @($parentSha)
        author = @{ name = $authorName; email = $authorEmail; date = $authorDate }
        committer = @{ name = $committerName; email = $committerEmail; date = $committerDate }
    }
    $commitResp = Invoke-GhApiJson 'POST' ("repos/" + $Repo + "/git/commits") $commitBody
    if ($commitResp.sha -ne $c) {
        throw ("Commit SHA mismatch for $c: api created $($commitResp.sha) (would break local SHA equality; aborting before ref update)")
    }
    Write-Output ("  Verified commit object on GitHub: $c (exact SHA match)")
    $parentSha = $c
}

# 3. Fast-forward remote branch ref (force = false)
$patchResp = Invoke-GhApiJson 'PATCH' ("repos/" + $Repo + "/git/refs/heads/" + $Branch) @{ sha = $branchSha; force = $false }
$verifiedSha = (Invoke-GhApiJson 'GET' ("repos/" + $Repo + "/branches/" + $Branch) $null).commit.sha
if ($verifiedSha -ne $branchSha) {
    throw ("Remote branch verification failed: expected $branchSha got $verifiedSha")
}

& git -C $RepoRoot 'update-ref' ("refs/remotes/origin/" + $Branch) $branchSha
& git -C $RepoRoot 'branch' ("--set-upstream-to=origin/" + $Branch) $Branch | Out-Null
Write-Output ("PUSH_OK branch=$Branch sha=$branchSha (verified on GitHub via api.github.com, fast-forward only)")
exit 0

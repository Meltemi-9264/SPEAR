param(
    [Parameter(Mandatory = $true)]
    [string]$TaskName,

    [ValidateSet('RCS', 'IR', 'CEC', 'EW', 'Radar', 'Seeker', 'Guns', 'CIC', 'Sonar', 'Custom')]
    [string]$Pillar = 'Custom',

    [string]$BriefFile,
    [string[]]$ExtraAllowedPaths = @(),
    [string]$BaseRef = 'HEAD',
    [string]$Model = 'gpt-6.3-astra',
    [ValidateSet('low', 'medium', 'high')]
    [string]$ReasoningEffort = 'high',
    [ValidateSet('read-only', 'workspace-write', 'danger-full-access')]
    [string]$Sandbox = 'workspace-write',
    [string]$CodexExe,
    [switch]$ReuseWorktree,
    [switch]$SkipOfflineTests,
    [switch]$DryRun,
    [switch]$Cleanup,
    [switch]$DeleteBranch
)

$ErrorActionPreference = 'Stop'

if ($TaskName -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$') {
    throw "Invalid TaskName '$TaskName'. Use letters, digits, '-' or '_'."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$parentDir = Split-Path -Parent $repoRoot
$branchName = "codex/$TaskName"
$worktreeDir = Join-Path $parentDir "SPEAR-wt-$TaskName"

function Resolve-StandaloneCodex {
    param([string]$Override)
    if ($Override) {
        if (-not (Test-Path -LiteralPath $Override)) {
            throw "Specified Codex CLI not found at: $Override"
        }
        return (Resolve-Path -LiteralPath $Override).Path
    }

    $onPath = Get-Command codex -ErrorAction SilentlyContinue
    if ($onPath -and $onPath.Source -and $onPath.Source -notmatch '\\\.vscode\\') {
        return $onPath.Source
    }

    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\OpenAI\Codex\bin\codex.exe'),
        (Join-Path $env:USERPROFILE '.local\bin\codex.exe'),
        (Join-Path $env:APPDATA 'npm\codex.cmd')
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return $candidate
        }
    }

    throw 'Standalone Codex CLI not found. Pass -CodexExe or ensure %LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe exists.'
}

function Get-AllowedPrefixes {
    param([string]$SelectedPillar, [string[]]$Extra)
    $list = New-Object System.Collections.Generic.List[string]
    if ($SelectedPillar -ne 'Custom') {
        $lower = $SelectedPillar.ToLowerInvariant()
        $list.Add("src/SPEAR.$SelectedPillar/")
        $list.Add("data/${lower}_tables/")
        $list.Add("tests/SPEAR.$SelectedPillar.Tests/")
        $list.Add("docs/internal/$SelectedPillar/")
    }
    foreach ($item in $Extra) {
        if (-not [string]::IsNullOrWhiteSpace($item)) {
            $norm = $item.Trim().Replace('\', '/')
            $list.Add($norm)
        }
    }
    return $list.ToArray()
}

function Test-InLane {
    param([string]$RelPath, [string[]]$Allowed)
    if ($Allowed.Count -eq 0) { return $true }
    $norm = $RelPath.Replace('\', '/')
    foreach ($prefix in $Allowed) {
        if ($prefix.EndsWith('/')) {
            if ($norm.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
        } else {
            if ($norm.Equals($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
        }
    }
    return $false
}

function Format-WinArg {
    param([string]$Value)
    if ($Value -match '[\s"]') {
        return '"' + ($Value -replace '"', '\"') + '"'
    }
    return $Value
}

if ($Cleanup) {
    if (Test-Path -LiteralPath $worktreeDir) {
        Write-Output "Removing worktree $worktreeDir"
        & git -C $repoRoot worktree remove $worktreeDir --force
        if ($LASTEXITCODE -ne 0) { throw "Failed to remove worktree $worktreeDir" }
    } else {
        Write-Output "Worktree not present: $worktreeDir"
    }
    if ($DeleteBranch) {
        $exists = & git -C $repoRoot branch --list $branchName
        if ($exists) {
            & git -C $repoRoot branch -d $branchName
            if ($LASTEXITCODE -ne 0) {
                throw "Branch $branchName is not fully merged. Merge first or delete manually."
            }
        }
    }
    exit 0
}

$codexPath = Resolve-StandaloneCodex -Override $CodexExe
$allowedPrefixes = Get-AllowedPrefixes -SelectedPillar $Pillar -Extra $ExtraAllowedPaths

if ($Pillar -eq 'Custom' -and $allowedPrefixes.Count -eq 0) {
    throw 'Specify a -Pillar or pass -ExtraAllowedPaths so lane ownership is explicit.'
}

if (-not $DryRun -or $BriefFile) {
    if ([string]::IsNullOrWhiteSpace($BriefFile) -or -not (Test-Path -LiteralPath $BriefFile)) {
        throw "BriefFile is required and must exist. Got: '$BriefFile'"
    }
}

$guide = [IO.File]::ReadAllText((Join-Path $repoRoot 'AGENTS.md'))
$context = [regex]::Match($guide, '(?ms)^## Sea Power realism mod\r?\n(.+?)(?=^## |\z)').Groups[1].Value.Trim()
if (-not $context) { throw 'Missing "Sea Power realism mod" section in AGENTS.md.' }
$schemaPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'codex-completion.schema.json')).Path
$briefText = if ($BriefFile) { [IO.File]::ReadAllText((Resolve-Path -LiteralPath $BriefFile).Path) } else { '' }
if ($BriefFile -and [string]::IsNullOrWhiteSpace($briefText)) { throw 'The task brief is empty.' }
$requiredIds = @([regex]::Matches($briefText, '(?m)^[ \t]*- (R[0-9]+):') | ForEach-Object { $_.Groups[1].Value })
if (($requiredIds | Sort-Object -Unique | Measure-Object).Count -ne $requiredIds.Count) {
    throw 'Use a unique R-number for each requirement in the task brief.'
}
$laneBullets = ($allowedPrefixes | ForEach-Object { "- $_" }) -join "`n"
$guardrails = @"
# SPEAR - Sea Power realism mod

$context

Work only in the assigned worktree ($worktreeDir) on branch ``$branchName`` for $Pillar.

## Strict Ownership Lane (Allowed Paths ONLY)
$laneBullets

## Dispatch rules
1. Edit only the allowed paths above. Leave other pillars, shared files and unrelated changes untouched.
2. Target Unity 2022.3 Mono / .NET Standard 2.1. Keep hot simulation loops on the main thread and allocation-free.
3. Offline checks only. Never launch Sea Power, run live QA scripts or call seapower-qa.
4. Run lightweight checks and record their results. The dispatcher runs scripts/test-offline.ps1 afterwards unless skipped. Do not work around sandbox restrictions or claim pending checks passed.
5. Leave changes ready for integrator review. Do not push or merge.

## Completion report
Return the requested JSON. List every requirement once, using the brief's R-numbers. For older unnumbered briefs, assign R1, R2, etc. in order.
For DONE cite the change and evidence. For OPEN explain the specific constraint and remaining work.
Use COMPLETE only when all requirements are done, PARTIAL for unfinished work, BLOCKED if implementation could not proceed, or VERIFICATION_FAILED if implementation finished but checks failed.
In verification, distinguish checks you ran from dispatcher tests and in-game checks still pending.

## Antigravity task brief
$briefText
"@

$codexVersion = (& $codexPath --version 2>&1) -join ' '
$argList = @(
    'exec',
    '-C', $worktreeDir,
    '-m', $Model,
    '-c', "model_reasoning_effort=`"$ReasoningEffort`"",
    '-s', $Sandbox,
    '--output-schema', $schemaPath
)

if ($DryRun) {
    Write-Output "Codex CLI    : $codexPath ($codexVersion)"
    Write-Output "Model        : $Model (reasoning=$ReasoningEffort)"
    Write-Output "Sandbox      : $Sandbox"
    Write-Output "Branch       : $branchName (base=$BaseRef)"
    Write-Output "Worktree     : $worktreeDir"
    Write-Output "Allowed lane : $($allowedPrefixes -join ', ')"
    Write-Output $guardrails
    Write-Output "Dry run complete. No worktree created and no task dispatched."
    exit 0
}

# Resolve HEAD in the dispatcher's checkout before changing to the worker's branch.
$baseCommit = & git -C $repoRoot rev-parse --verify "$BaseRef^{commit}"
if ($LASTEXITCODE -ne 0) { throw "Cannot resolve base ref $BaseRef" }

# Prepare isolated worktree silently
if (Test-Path -LiteralPath $worktreeDir) {
    if (-not $ReuseWorktree) {
        throw "Worktree already exists at $worktreeDir. Pass -ReuseWorktree or -Cleanup first."
    }
} else {
    $branchExists = & git -C $repoRoot branch --list $branchName
    if ($branchExists) {
        & git -C $repoRoot worktree add --quiet $worktreeDir $branchName 2>&1 | Out-Null
    } else {
        & git -C $repoRoot worktree add --quiet -b $branchName $worktreeDir $baseCommit 2>&1 | Out-Null
    }
    if ($LASTEXITCODE -ne 0) { throw "Failed to create worktree $worktreeDir" }
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$runDir = Join-Path $repoRoot "dist\codex-runs\$TaskName-$stamp"
New-Item -ItemType Directory -Path $runDir -Force | Out-Null

$promptPath = Join-Path $runDir 'prompt.md'
$reportPath = Join-Path $runDir 'completion.json'
$lastMsgPath = Join-Path $runDir 'codex-last-message.md'
$stdoutPath = Join-Path $runDir 'codex-output.log'
$diffPath = Join-Path $runDir 'diff.patch'
$summaryPath = Join-Path $runDir 'summary.json'

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText($promptPath, $guardrails, $utf8NoBom)

$fullArgs = $argList + @('-o', $reportPath, '-')
$escapedArgs = ($fullArgs | ForEach-Object { Format-WinArg $_ }) -join ' '

# Keep stdout completely silent during Codex execution so verbose logs do not bloat caller context.
Push-Location -LiteralPath $worktreeDir
try {
    & cmd.exe /d /c "`"$codexPath`" $escapedArgs < `"$promptPath`" > `"$stdoutPath`" 2>&1"
    $codexExit = $LASTEXITCODE
}
finally {
    Pop-Location
}

$logContent = if (Test-Path -LiteralPath $stdoutPath) { [IO.File]::ReadAllText($stdoutPath) } else { '' }
$quotaExceeded = $logContent -match "You['’]ve hit your usage limit|usage_limit_reached|rate_limit_exceeded|insufficient_quota"
$report = $null
$reportError = $null
$missingIds = $requiredIds
try {
    if (-not (Test-Path -LiteralPath $reportPath)) { throw 'Missing completion report.' }
    $candidate = [IO.File]::ReadAllText($reportPath) | ConvertFrom-Json
    if ($candidate -isnot [pscustomobject] -or $candidate.status -isnot [string] -or
        $candidate.status -cnotin @('COMPLETE', 'PARTIAL', 'BLOCKED', 'VERIFICATION_FAILED') -or
        $candidate.requirements -isnot [array] -or $candidate.requirements.Count -eq 0 -or
        $candidate.verification -isnot [string] -or [string]::IsNullOrWhiteSpace($candidate.verification)) {
        throw 'Invalid report status, requirements or verification.'
    }
    $seen = @{}
    foreach ($item in $candidate.requirements) {
        if ($item.id -isnot [string] -or $item.id -cnotmatch '^R[0-9]+$' -or $seen.ContainsKey($item.id) -or
            $item.result -isnot [string] -or $item.result -cnotin @('DONE', 'OPEN') -or $item.detail -isnot [string] -or
            [string]::IsNullOrWhiteSpace($item.detail)) {
            throw 'Invalid or duplicate requirement in completion report.'
        }
        $seen[$item.id] = $item.result
    }
    $missingIds = @($requiredIds | Where-Object { -not $seen.ContainsKey($_) })
    $report = $candidate
} catch {
    $reportError = $_.Exception.Message
}

# Collect changed and untracked files in worktree
$statusLines = @(& git -C $worktreeDir status --porcelain --untracked-files=all)
$changedFiles = New-Object System.Collections.Generic.List[string]
$outOfLane = New-Object System.Collections.Generic.List[string]

foreach ($line in $statusLines) {
    if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4) { continue }
    $filePart = $line.Substring(3).Trim()
    if ($filePart -match ' -> (.+)$') { $filePart = $Matches[1].Trim() }
    $filePart = $filePart.Trim('"')
    $changedFiles.Add($filePart)
    if (-not (Test-InLane -RelPath $filePart -Allowed $allowedPrefixes)) {
        $outOfLane.Add($filePart)
    }
}

# Also check commits Codex may have made ahead of BaseRef
$auditBase = & git -C $worktreeDir merge-base $baseCommit HEAD
if ($LASTEXITCODE -ne 0) { throw "No shared history with $BaseRef" }
$committedFiles = @(& git -C $worktreeDir diff --name-only "$auditBase..HEAD")
foreach ($cf in $committedFiles) {
    if ([string]::IsNullOrWhiteSpace($cf)) { continue }
    if (-not $changedFiles.Contains($cf)) { $changedFiles.Add($cf) }
    if (-not (Test-InLane -RelPath $cf -Allowed $allowedPrefixes) -and -not $outOfLane.Contains($cf)) {
        $outOfLane.Add($cf)
    }
}

# Include both commits and local changes since the worktree diverged.
$diffText = (& git -C $worktreeDir diff $auditBase) -join "`n"
[IO.File]::WriteAllText($diffPath, $diffText, $utf8NoBom)

$offlinePassed = $null
$offlineLogPath = Join-Path $runDir 'offline-tests.log'
if (-not $SkipOfflineTests -and -not $quotaExceeded) {
    $testScript = Join-Path $worktreeDir 'scripts\test-offline.ps1'
    $testProc = Start-Process -FilePath 'powershell.exe' `
        -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$testScript`"" `
        -WorkingDirectory $worktreeDir `
        -RedirectStandardOutput $offlineLogPath `
        -RedirectStandardError (Join-Path $runDir 'offline-tests.err.log') `
        -NoNewWindow -Wait -PassThru
    $offlinePassed = ($testProc.ExitCode -eq 0)
}

# Keep the agent's assessment separate from the dispatcher's acceptance checks.
$statusLabel = if ($quotaExceeded) { 'quota_exceeded' }
    elseif ($codexExit -ne 0 -or $reportError) { 'BLOCKED' }
    elseif ($report.status -ne 'COMPLETE') { $report.status }
    elseif ($missingIds.Count -gt 0 -or $seen.ContainsValue('OPEN')) { 'PARTIAL' }
    elseif ($offlinePassed -eq $false -or $outOfLane.Count -gt 0) { 'VERIFICATION_FAILED' }
    else { 'COMPLETE' }

$message = @(
    "# Dispatch result: $statusLabel"
    "CLI exit: $codexExit. Offline tests: $(if ($null -eq $offlinePassed) { 'not run' } elseif ($offlinePassed) { 'passed' } else { 'failed' })."
    if ($reportError) { "Report error: $reportError" }
    if ($outOfLane.Count) { "Out of lane: $($outOfLane -join ', ')" }
    if ($report) {
        "## Codex report: $($report.status)"
        foreach ($item in $report.requirements) { "- $($item.id) [$($item.result)] $($item.detail)" }
        foreach ($id in $missingIds) { "- $id [OPEN] Missing from report." }
        "## Verification"
        $report.verification
    }
)
[IO.File]::WriteAllLines($lastMsgPath, [string[]]$message, $utf8NoBom)

$summary = [ordered]@{
    status             = $statusLabel
    reportedStatus     = $report.status
    reportError        = $reportError
    requirements       = $report.requirements
    missingRequirements = $missingIds
    verification       = $report.verification
    quotaExceeded      = $quotaExceeded
    taskName           = $TaskName
    pillar             = $Pillar
    branch             = $branchName
    worktree           = $worktreeDir
    baseRef            = $BaseRef
    codexExe           = $codexPath
    codexVersion       = $codexVersion
    model              = $Model
    reasoningEffort    = $ReasoningEffort
    codexExitCode      = $codexExit
    allowedLane        = $allowedPrefixes
    changedFiles       = $changedFiles.ToArray()
    outOfLaneFiles     = $outOfLane.ToArray()
    offlineTestsPassed = $offlinePassed
    artifacts          = [ordered]@{
        runDir      = $runDir
        prompt      = $promptPath
        outputLog   = $stdoutPath
        lastMessage = $lastMsgPath
        completion  = $reportPath
        diff        = $diffPath
        offlineLog  = $offlineLogPath
    }
}
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 5), $utf8NoBom)

# Compact single-block summary to minimize caller context usage.
Write-Output "status=$statusLabel exit=$codexExit changed=$($changedFiles.Count) outOfLane=$($outOfLane.Count) offlineTests=$offlinePassed"
Write-Output "summary=$summaryPath"
if ($outOfLane.Count -gt 0) {
    Write-Output "outOfLane=$($outOfLane -join ',')"
}

if ($quotaExceeded) {
    exit 42
}
if ($statusLabel -ne 'COMPLETE') {
    exit 1
}
exit 0

# Windows integration checks using a disposable repository, fake CLI and fake offline suite.
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ("spear dispatch " + [guid]::NewGuid().ToString('N'))
$repo = Join-Path $root 'repo'
$scripts = Join-Path $repo 'scripts'
$stub = Join-Path $root 'codex.cmd'
$brief = Join-Path $root 'brief.md'
$fixture = Join-Path $root 'response.json'
$testScript = Join-Path $scripts 'test-offline.ps1'
$dispatch = Join-Path $scripts 'codex-dispatch.ps1'
$done = '{"id":"R1","result":"DONE","detail":"Checked game UI"}'
$open = '{"id":"R2","result":"OPEN","detail":"Missing fixture"}'

function Test-DispatchResult {
    param([string]$Name, [string]$Expected, [string]$Status = 'COMPLETE',
          [string]$Items = $done, [int]$OfflineExit = 0, [switch]$Skip)
    Set-Content -LiteralPath (Join-Path $root 'offline-exit.txt') -Value $OfflineExit -Encoding Ascii
    $json = '{"status":"' + $Status + '","requirements":[' + $Items + '],"verification":"Fixture check"}'
    if ($Name -eq 'malformed') { $json = 'invalid' }
    Set-Content -LiteralPath $fixture -Value $json -Encoding Ascii
    Set-Content -LiteralPath (Join-Path $root 'mode.txt') -Value $Name -Encoding Ascii
    $params = @('-TaskName', 'fixture', '-Pillar', 'Seeker', '-CodexExe', $stub, '-BriefFile', $brief, '-ReuseWorktree')
    if ($Skip) { $params += '-SkipOfflineTests' }
    $lines = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $dispatch @params
    $exitCode = $LASTEXITCODE
    $summaryPath = ($lines | Where-Object { $_ -like 'summary=*' }) -replace '^summary=', ''
    $summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
    $expectedExit = if ($Expected -eq 'COMPLETE') { 0 } elseif ($Expected -eq 'quota_exceeded') { 42 } else { 1 }
    if ($summary.status -cne $Expected -or $exitCode -ne $expectedExit) {
        $log = Get-Content -LiteralPath $summary.artifacts.outputLog -Raw
        throw "$Name expected $Expected/$expectedExit, got $($summary.status)/$exitCode. $($summary.reportError) $log"
    }
    if (($Skip -or $Name -eq 'quota') -and $null -ne $summary.offlineTestsPassed) { throw 'Unexpected offline run' }
    if ($Name -eq 'omitted' -and $summary.missingRequirements[0] -ne 'R2') { throw 'Missing R2 was not identified' }
    $prompt = Get-Content -LiteralPath $summary.artifacts.prompt -Raw -Encoding UTF8
    if ($prompt -notmatch '(?s)community realism mod.*Sea Power: Naval Combat.*Unity.*Harmony.*src/SPEAR.Seeker/.*Inspect UI') {
        throw 'Context, lane or brief missing from prompt'
    }
    if ((Get-Content -LiteralPath $summary.artifacts.lastMessage -Raw) -notmatch "Dispatch result: $Expected") {
        throw 'Markdown summary disagrees with dispatch result'
    }
    Write-Output "PASS $Name"
}

try {
    New-Item -ItemType Directory -Path $scripts | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\AGENTS.md') -Destination $repo
    foreach ($file in @('codex-dispatch.ps1', 'codex-completion.schema.json')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $scripts
    }
    $schema = Get-Content (Join-Path $scripts 'codex-completion.schema.json') -Raw | ConvertFrom-Json
    if ($schema.properties.status.enum.Count -ne 4) { throw 'Unexpected completion schema' }
    @'
@echo off
if "%~1"=="--version" (echo stub & exit /b 0)
findstr /c:"community realism mod" >nul || exit /b 4
set /p mode=<"%~dp0mode.txt"
if "%mode%"=="quota" (echo usage_limit_reached & exit /b 1)
if "%mode%"=="missing" exit /b 0
if "%mode%"=="outside" echo unexpected > outside.txt
:next
if "%~1"=="" exit /b 2
if "%~1"=="--output-schema" if exist "%~2" set schemaFound=1
if "%~1"=="-o" goto report
shift /1
goto next
:report
if not defined schemaFound exit /b 3
copy /y "%~dp0response.json" "%~2" >nul
if "%mode%"=="cli-error" exit /b 1
exit /b 0
'@ | Set-Content -LiteralPath $stub -Encoding Ascii
    Set-Content -LiteralPath $brief -Value '- R1: Inspect UI' -Encoding Ascii
    Set-Content -LiteralPath $testScript -Value 'exit [int](Get-Content (Join-Path $PSScriptRoot "..\..\offline-exit.txt"))' -Encoding Ascii
    git -C $repo init -q
    git -C $repo add .
    git -C $repo -c user.name=Fixture -c user.email=test@example.invalid commit -q -m fixture
    if ($LASTEXITCODE) { throw 'Could not create fixture repository' }
    Test-DispatchResult complete COMPLETE
    Test-DispatchResult skipped COMPLETE -Skip
    Test-DispatchResult partial PARTIAL PARTIAL "$done,$open"
    Test-DispatchResult blocked BLOCKED BLOCKED $open
    Test-DispatchResult failed VERIFICATION_FAILED VERIFICATION_FAILED
    Test-DispatchResult offline VERIFICATION_FAILED -OfflineExit 1
    Test-DispatchResult inconsistent PARTIAL -Items "$done,$open"
    Test-DispatchResult duplicate BLOCKED -Items "$done,$done"
    Test-DispatchResult malformed BLOCKED
    Test-DispatchResult missing BLOCKED
    Test-DispatchResult cli-error BLOCKED
    Test-DispatchResult quota quota_exceeded
    Add-Content -LiteralPath $brief -Value '- R2: Test UI' -Encoding Ascii
    Test-DispatchResult omitted PARTIAL
    Test-DispatchResult multiple COMPLETE -Items "$done,$($done.Replace('R1','R2'))"
    Set-Content -LiteralPath $brief -Value 'Inspect UI' -Encoding Ascii
    Test-DispatchResult legacy COMPLETE
    Test-DispatchResult outside VERIFICATION_FAILED
    $worker = Join-Path $root 'SPEAR-wt-fixture'
    git -C $worker add outside.txt
    git -C $worker -c user.name=Fixture -c user.email=test@example.invalid commit -q -m outside
    if ($LASTEXITCODE) { throw 'Could not create out-of-lane fixture commit' }
    Test-DispatchResult committed VERIFICATION_FAILED
} finally {
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ((Test-Path -LiteralPath $root) -and (Resolve-Path -LiteralPath $root).Path -eq "$temp\$(Split-Path $root -Leaf)" -and
        (Split-Path $root -Leaf) -match '^spear dispatch [0-9a-f]{32}$') {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}

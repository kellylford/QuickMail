<#
.SYNOPSIS
  Proves the thread watch (#1138) on xunit's forced-exit path, with a deliberate straggler.

.DESCRIPTION
  Runs only DeliberateStragglerTests, with QUICKMAIL_DELIBERATE_STRAGGLER=<Mode>, through
  scripts/run-unit-tests.ps1 exactly as the build job's Test step does. The test holds the process
  past its last test, so xunit force-exits it and `dotnet test` fails; this script then fails unless
  that happened AND the watcher's report names the method the straggler is parked in.

    thread        a foreground thread that never ends
    process-exit  a ProcessExit handler that holds the shutdown for 20 s (no foreground thread at all)

  Expects QuickMail.Tests to be built already in Release.
#>
param(
  [Parameter(Mandatory)] [ValidateSet('thread', 'process-exit')] [string] $Mode,
  [Parameter(Mandatory)] [string] $ResultsDir
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$ResultsDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ResultsDir)
New-Item -ItemType Directory -Force $ResultsDir | Out-Null
$report = Join-Path $ResultsDir 'foreground-threads.txt'
$trxName = 'results.trx'
$expected = @{ 'thread' = 'DeliberateStragglerParksHere'; 'process-exit' = 'DeliberateProcessExitHangParksHere' }[$Mode]

$env:QUICKMAIL_DELIBERATE_STRAGGLER = $Mode
try {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  & (Join-Path $PSScriptRoot 'run-unit-tests.ps1') -Report $report -Dump (Join-Path $ResultsDir 'test-host.dmp') -- `
    (Join-Path $root 'QuickMail.Tests/QuickMail.Tests.csproj') -c Release --no-build `
    --filter 'FullyQualifiedName~QuickMail.Tests.DeliberateStragglerTests' `
    --results-directory $ResultsDir --logger "trx;LogFileName=$trxName"
  $testExit = $LASTEXITCODE
  Write-Host "dotnet test exited $testExit after $([int]$clock.Elapsed.TotalSeconds) s."
}
finally {
  Remove-Item Env:QUICKMAIL_DELIBERATE_STRAGGLER -ErrorAction SilentlyContinue
}

$problems = @()
if ($testExit -eq 0) { $problems += 'dotnet test exited 0: the straggler did not make xunit force-exit the run.' }

$trx = Join-Path $ResultsDir $trxName
if (Test-Path $trx) {
  $trxText = Get-Content $trx -Raw
  if ($trxText -notmatch 'Foreground threads were left running') {
    $problems += "The trx does not say 'Foreground threads were left running': this was not the forced-exit path."
  }
  [xml]$doc = $trxText
  $c = $doc.TestRun.ResultSummary.Counters
  Write-Host "trx counters: total=$($c.total) passed=$($c.passed) failed=$($c.failed)"
  if ([int]$c.failed -gt 0) { $problems += "A test failed (failed=$($c.failed)); the straggler test should pass." }
}
else {
  $problems += "No trx at $trx."
}

if (-not (Test-Path $report)) {
  $problems += "The thread watch wrote no report at $report."
}
else {
  $text = Get-Content $report -Raw
  if ($text -notmatch [regex]::Escape($expected)) {
    $problems += "The report does not name $expected, where the straggler is parked."
  }
  # Either a listed thread is labeled the main thread, or the report says the main thread is not
  # running managed code; both need the marker's mainThread id.
  if ($text -notmatch ', main thread[,)]|The main thread \(OS thread 0x') {
    $problems += 'The report does not identify the main thread.'
  }
  if ($Mode -eq 'process-exit') {
    if ($text -notmatch 'ProcessExit had been raised') {
      $problems += 'The report does not say ProcessExit had been raised.'
    }
    if ($text -notmatch 'foreground besides the main thread: none') {
      $problems += 'The report names a foreground straggler, with none started.'
    }
  }
  if ($Mode -eq 'thread') {
    if ($text -match 'foreground besides the main thread: none') {
      $problems += 'The report found no foreground thread besides the main one, with one parked.'
    }
    # The runtime raises ProcessExit only once every foreground thread has ended.
    if ($text -notmatch 'ProcessExit had not been raised') {
      $problems += 'The report does not say ProcessExit had not been raised, with a foreground thread alive.'
    }
  }
}

if ($problems.Count -gt 0) {
  $problems | ForEach-Object { Write-Error $_ -ErrorAction Continue }
  exit 1
}
Write-Host "Proven for '$Mode': xunit force-exited the run, and the report names $expected."
exit 0

<#
.SYNOPSIS
  Runs `dotnet test` with the thread watch (#1138) beside it, and prints its report when the run failed.

.DESCRIPTION
  xunit fails a run in which every test passed when the test process is still alive 11 s after the
  run ("Foreground threads were left running, forcing process exit"). To say what held it, this starts
  Tools/ThreadSnapshot as a separate process before the tests. The test assembly writes a marker when
  its last test has run (QUICKMAIL_TESTS_DONE_MARKER, set here); if the test process is still alive 5 s
  later, the watcher writes a minidump to -Dump and every managed thread's stack to -Report.

  A clean full run can still be exiting at 5 s, so a report alone is not a failure: it is printed in
  full only when `dotnet test` failed. The watcher's own log line says when the process exited either way.

  The watcher is a diagnostic. If it cannot be built or started, this warns and runs the tests without it.

  Everything after -- is passed to `dotnet test` unchanged. Exits with `dotnet test`'s exit code, so
  the caller decides what a failure means. The watcher is built for x64, like the test host, so it needs
  an x64 `dotnet` (on an Arm64 machine it warns and runs without it).

.EXAMPLE
  ./scripts/run-unit-tests.ps1 -Report QuickMail.Tests/TestResults/foreground-threads.txt -- QuickMail.Tests/QuickMail.Tests.csproj -c Release
#>
[CmdletBinding(PositionalBinding = $false)]
param(
  [Parameter(Mandatory)] [string] $Report,
  [string] $Dump,
  [Parameter(ValueFromRemainingArguments)] [string[]] $TestArgs
)

$ErrorActionPreference = 'Stop'
if ($TestArgs.Count -gt 0 -and $TestArgs[0] -eq '--') { $TestArgs = @($TestArgs | Select-Object -Skip 1) }
$root = Split-Path $PSScriptRoot -Parent
# Relative to PowerShell's location, not the process's current directory.
function Resolve-Full([string] $path) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path) }
$Report = Resolve-Full $Report
if ($Dump) { $Dump = Resolve-Full $Dump }
$results = Split-Path $Report -Parent
$marker = Join-Path $results 'tests-done.txt'
$threadLog = Join-Path $results 'test-threads.txt'

# A dump can hold the environment variables of its process, and CI's artifacts are public. A job allowed to
# sign in to Azure gives every step the token that asks for that sign-in; no test needs it. The thread
# watch's dump is uploaded, so this matters without any crash (#1560).
if ($env:GITHUB_ACTIONS) {
  Remove-Item Env:ACTIONS_ID_TOKEN_REQUEST_TOKEN, Env:ACTIONS_ID_TOKEN_REQUEST_URL -ErrorAction SilentlyContinue
}

$watch = $null
try {
  # The runtime doesn't create the folder a crash dump goes in.
  New-Item -ItemType Directory -Force $results | Out-Null
  foreach ($stale in @($Report, $marker, $threadLog, $Dump) | Where-Object { $_ }) {
    if (Test-Path $stale) { Remove-Item $stale -Force }
  }
  Remove-Item (Join-Path $results 'crash-*.dmp'), (Join-Path $results 'crash-*.txt') -Force -ErrorAction SilentlyContinue
  # One folder per run, so two local runs never fight over the same ThreadSnapshot.dll.
  $watchOut = Join-Path ([IO.Path]::GetTempPath()) "quickmail-thread-watch-$PID"
  dotnet build (Join-Path $root 'Tools/ThreadSnapshot/ThreadSnapshot.csproj') -c Release -o $watchOut --nologo -v quiet
  if ($LASTEXITCODE -ne 0) { throw "building it failed (exit $LASTEXITCODE)" }
  $watchArgs = @((Join-Path $watchOut 'ThreadSnapshot.dll'), '--marker', $marker, '--out', $Report)
  if ($Dump) { $watchArgs += @('--dump', $Dump) }
  # Start-Process joins its arguments with spaces, so quote each one.
  $watch = Start-Process -FilePath dotnet -ArgumentList ($watchArgs | ForEach-Object { "`"$_`"" }) -NoNewWindow -PassThru
}
catch {
  Write-Warning "The thread watch (#1138) is off for this run: $_"
}

$env:QUICKMAIL_TESTS_DONE_MARKER = $marker
$env:QUICKMAIL_TEST_THREADS = $threadLog
try {
  & dotnet test @TestArgs
  $testExit = $LASTEXITCODE
}
finally {
  Remove-Item Env:QUICKMAIL_TESTS_DONE_MARKER, Env:QUICKMAIL_TEST_THREADS -ErrorAction SilentlyContinue
}

if ($watch) {
  # Not just whether the file exists: the discovery process writes its own exit to it before any test runs.
  if (-not ((Test-Path $marker) -and (Select-String -Path $marker -Pattern '^lastTest=' -Quiet))) {
    # The run never reached its end (or was not this test assembly); the watcher has nothing to watch.
    Write-Host "[thread watch] no lastTest= line in ${marker}: the test process ended before its last test, or never started."
    Stop-Process -Id $watch.Id -Force -ErrorAction SilentlyContinue
  }
  elseif (-not $watch.WaitForExit(60000)) {
    Write-Host "[thread watch] still running a minute after the tests; stopping it."
    Stop-Process -Id $watch.Id -Force -ErrorAction SilentlyContinue
  }
}

if (Test-Path $Report) {
  if ($testExit -ne 0) {
    Write-Host "::group::What held the test process after its last test (thread watch, #1138)"
    Get-Content $Report | Write-Host
    Write-Host "::endgroup::"
  }
  else {
    Write-Host "[thread watch] the test process was slow to exit but the run passed; the report is at $Report."
  }
}
exit $testExit

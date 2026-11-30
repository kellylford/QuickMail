<#
.SYNOPSIS
  Runs `dotnet test` with the thread watch (#1138) beside it, and prints its report if it wrote one.

.DESCRIPTION
  xunit fails a run in which every test passed when the test process is still alive 11 s after the
  run ("Foreground threads were left running, forcing process exit"). To say what held it, this starts
  Tools/ThreadSnapshot as a separate process before the tests. The test assembly writes a marker when
  its last test has run (QUICKMAIL_TESTS_DONE_MARKER, set here); if the test process is still alive 5 s
  later, the watcher writes every managed thread's stack to -Report, and a minidump to -Dump.

  Everything after -- is passed to `dotnet test` unchanged. Exits with `dotnet test`'s exit code, so
  the caller decides what a failure means.

.EXAMPLE
  ./scripts/run-unit-tests.ps1 -Report QuickMail.Tests/TestResults/foreground-threads.txt -- QuickMail.Tests/QuickMail.Tests.csproj -c Release
#>
param(
  [Parameter(Mandatory)] [string] $Report,
  [string] $Dump,
  [Parameter(ValueFromRemainingArguments)] [string[]] $TestArgs
)

$ErrorActionPreference = 'Stop'
if ($TestArgs.Count -gt 0 -and $TestArgs[0] -eq '--') { $TestArgs = @($TestArgs | Select-Object -Skip 1) }
$root = Split-Path $PSScriptRoot -Parent
$Report = [IO.Path]::GetFullPath($Report)
$marker = Join-Path (Split-Path $Report -Parent) 'tests-done.txt'
foreach ($stale in @($Report, $marker, $Dump) | Where-Object { $_ }) {
  if (Test-Path $stale) { Remove-Item $stale -Force }
}

$watchOut = Join-Path ([IO.Path]::GetTempPath()) 'quickmail-thread-watch'
dotnet build (Join-Path $root 'Tools/ThreadSnapshot/ThreadSnapshot.csproj') -c Release -o $watchOut --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "Building the thread watcher failed (exit $LASTEXITCODE)." }

$watchArgs = @((Join-Path $watchOut 'ThreadSnapshot.dll'), '--marker', $marker, '--out', $Report)
if ($Dump) { $watchArgs += @('--dump', [IO.Path]::GetFullPath($Dump)) }
# Start-Process joins its arguments with spaces, so quote each one.
$watch = Start-Process -FilePath dotnet -ArgumentList ($watchArgs | ForEach-Object { "`"$_`"" }) -NoNewWindow -PassThru

$env:QUICKMAIL_TESTS_DONE_MARKER = $marker
try {
  & dotnet test @TestArgs
  $testExit = $LASTEXITCODE
}
finally {
  Remove-Item Env:QUICKMAIL_TESTS_DONE_MARKER -ErrorAction SilentlyContinue
}

if (-not (Test-Path $marker)) {
  # The run never reached its end (or was not this test assembly); the watcher has nothing to watch.
  Write-Host "[thread watch] no marker at ${marker}: the test assembly never finished its run."
  Stop-Process -Id $watch.Id -Force -ErrorAction SilentlyContinue
}
elseif (-not $watch.WaitForExit(60000)) {
  Write-Host "[thread watch] still running a minute after the tests; stopping it."
  Stop-Process -Id $watch.Id -Force -ErrorAction SilentlyContinue
}

if (Test-Path $Report) {
  Write-Host "::group::What held the test process after its last test (thread watch, #1138)"
  Get-Content $Report | Write-Host
  Write-Host "::endgroup::"
}
exit $testExit

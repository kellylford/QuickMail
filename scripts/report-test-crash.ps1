<#
.SYNOPSIS
  Says why the unit-test process crashed, if it did (#1560). Exits 1 if it crashed, 0 if it did not or
  if it crashed only after the last test and `dotnet test` succeeded.

.DESCRIPTION
  A crash leaves no failed test: the log shows only "[FATAL ERROR] TestPipelineException", and the
  tests after that point are simply missing. Run this after scripts/run-unit-tests.ps1. The run
  crashed if the trx says so, or if `dotnet test` failed without the last test being reached
  (no lastTest= line in tests-done.txt). It then prints:

    - the crash text, which xunit puts in the trx and not in the log
    - the tests that ran on the thread that crashed, and the last tests to start (test-threads.txt)
    - every thread's stack, taken from the dump the runtime saved, and also written to crash-<pid>.txt

  THE DUMP ITSELF IS NEVER UPLOADED. This repository's artifacts are public, and a dump is a copy of a
  process's memory. Even the smallest kind holds the process's environment variables (checked with a
  marker value). In the build job that includes the token that asks GitHub for a sign-in to Azure, which
  run-unit-tests.ps1 removes; but the settings that turn dumps on apply to every .NET process in the
  step, MSBuild included, and MSBuild reads the git settings, where checkout leaves a token that can
  write to the repository. An artifact can be downloaded while the job, and so the token, is still
  live. The stacks are names only.

.EXAMPLE
  ./scripts/report-test-crash.ps1 -ResultsDir QuickMail.Tests/TestResults -TestExit $LASTEXITCODE
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $ResultsDir,
  [Parameter(Mandatory)] [int] $TestExit,
  [string] $TrxName = 'results.trx',
  [string] $Cdb = 'C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$ResultsDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ResultsDir)
$trx = Join-Path $ResultsDir $TrxName
$marker = Join-Path $ResultsDir 'tests-done.txt'
$threadLog = Join-Path $ResultsDir 'test-threads.txt'
$dumps = @(Get-ChildItem $ResultsDir -Filter 'crash-*.dmp' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime)

$text = ''
$failed = 0
if (Test-Path $trx) {
  [xml] $doc = Get-Content $trx
  # The run's own output, not a test's: a test may well print these words.
  $text = "$($doc.SelectSingleNode("/*[local-name()='TestRun']/*[local-name()='ResultSummary']/*[local-name()='Output']/*[local-name()='StdOut']").InnerText)"
  $failed = [int] $doc.TestRun.ResultSummary.Counters.failed
}
$saysSo = $text -match 'crashed with exit code|Assert failure'
$finished = (Test-Path $marker) -and [bool] (Select-String -Path $marker -Pattern '^lastTest=' -Quiet)
# With no trx and no dump the tests never started: a build error, which is reported as itself.
$stopped = $TestExit -ne 0 -and -not $finished -and ((Test-Path $trx) -or $dumps.Count -gt 0)
if (-not ($saysSo -or $stopped)) { exit 0 }

# From the crash on: before it come the skipped tests, and after it a stack that can be 100 lines long.
$printed = @($text -split '\r?\n' | Where-Object { $_.Trim() })
$first = 0
while ($first -lt $printed.Count -and $printed[$first] -notmatch 'Process terminated|Assert failure|Unhandled exception|Fatal error') { $first++ }
$crashText = if ($first -lt $printed.Count) { @($printed | Select-Object -Skip $first) } else { @($printed | Select-Object -Last 40) }
Write-Host '::group::What the test process printed when it crashed (from the trx)'
if ($crashText.Count -gt 0) { $crashText | Select-Object -First 120 | Write-Host } else { Write-Host '(nothing)' }
if ($crashText.Count -gt 120) { Write-Host "($($crashText.Count - 120) more lines are in $TrxName)" }
Write-Host '::endgroup::'

$threads = @([regex]::Matches($text, 'Thread: (\d+) \[0x') | ForEach-Object { $_.Groups[1].Value })

# The stacks. The dump settings are for the tests, so a fault in this tool must not add another dump.
$env:DOTNET_DbgEnableMiniDump = '0'
if ($dumps.Count -eq 0) { Write-Host 'The runtime saved no dump, so there are no stacks.' }
else {
  $tool = Join-Path ([IO.Path]::GetTempPath()) "quickmail-crash-summary-$PID"
  dotnet build (Join-Path $root 'Tools/ThreadSnapshot/ThreadSnapshot.csproj') -c Release -o $tool --nologo -v quiet | Out-Host
  # Newest first: the test process ends last, after any child process a test started.
  $newest = $dumps[-1]
  foreach ($dump in $dumps | Select-Object -Last 3 | Sort-Object LastWriteTime -Descending) {
    $summary = [IO.Path]::ChangeExtension($dump.FullName, '.txt')
    $toolArgs = @('--crash-dump', $dump.FullName, '--out', $summary)
    if (Test-Path $Cdb) { $toolArgs += @('--cdb', $Cdb) }
    & (Join-Path $tool 'ThreadSnapshot.exe') @toolArgs
    if (-not (Test-Path $summary)) { Write-Host "No stacks could be read from $($dump.Name)."; continue }
    $lines = @(Get-Content $summary)
    Write-Host "::group::Stacks when the process crashed ($($dump.Name); the dump is not uploaded)"
    $lines | Write-Host
    Write-Host '::endgroup::'
    $at = [array]::IndexOf($lines, '== The thread that crashed')
    if ($at -ge 0 -and $dump.Name -eq $newest.Name) {
      $threads += @($lines | Select-Object -Skip $at -First 4 | Select-String 'OS thread 0x[0-9a-f]+ \((\d+)\)' |
        ForEach-Object { $_.Matches[0].Groups[1].Value })
    }
  }
}

if (Test-Path $threadLog) {
  $started = @(Get-Content $threadLog)
  Write-Host '::group::Which tests ran on which thread (test-threads.txt has them all)'
  foreach ($id in $threads | Select-Object -Unique) {
    # Windows reuses thread ids, so the last one listed is the one that matters.
    $mine = @($started | Where-Object { $_.Contains("`t$id [0x") } | Select-Object -Last 3)
    Write-Host "Thread $id, which crashed, was last used by:"
    if ($mine.Count -gt 0) { $mine | ForEach-Object { Write-Host "  $_" } } else { Write-Host '  no test that is listed' }
  }
  Write-Host 'The last tests to start:'
  $started | Select-Object -Last 10 | ForEach-Object { Write-Host "  $_" }
  Write-Host '::endgroup::'
}

# Environment.FailFast prints its message on the line after "Process terminated.".
$reason = @(for ($i = 0; $i -lt $printed.Count; $i++) {
    if ($printed[$i] -match 'Assert failure|Unhandled exception|Fatal error|crashed with exit code|Process terminated') {
      ($printed[$i] -replace '^\[xUnit\.net [\d:.]+\]', '').Trim()
      if ($printed[$i] -match 'Process terminated\.\s*$' -and $i + 1 -lt $printed.Count) { $printed[$i + 1].Trim() }
    }
  }) -join ' '
if (-not $reason) { $reason = "dotnet test exited $TestExit before the last test ran." }

# A crash after the last test leaves nothing out, and `dotnet test` can still succeed. Say so without
# failing a run that did all its work.
if ($finished -and $TestExit -eq 0) {
  Write-Host "::warning::The unit test process crashed after its last test. $reason See the groups above, and #1560."
  exit 0
}
$what = if ($finished) { 'after its last test' } else { 'partway, so the tests after that point never ran' }
Write-Host ("::error::The unit test process crashed $what" +
  "$(if ($failed -gt 0) { " ($failed test(s) also failed)" }). $reason See the groups above, and #1560.")
exit 1

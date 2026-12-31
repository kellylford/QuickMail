<#
.SYNOPSIS
  Says why the unit-test process crashed, if it did (#1560). Exits 1 if it crashed, 0 if it did not or
  if it crashed only after the last test and `dotnet test` succeeded. With -FailOnLateCrash, for the
  flaky test hunt, any crash after the last test exits 2.

.DESCRIPTION
  A crash leaves no failed test: the log shows only "[FATAL ERROR] TestPipelineException", and the
  tests after that point are simply missing. Run this after scripts/run-unit-tests.ps1. The run
  crashed if the trx says so, or if `dotnet test` failed without the last test being reached
  (no lastTest= line in tests-done.txt). It then prints:

    - the crash text, which xunit puts in the trx and not in the log
    - the tests that ran on the thread that crashed, and the last tests to start (test-threads.txt)
    - every thread's stack, taken from the dump the runtime saved, and also written to crash-<pid>.txt

  THE DUMP ITSELF IS NEVER UPLOADED. This repository's artifacts are public, and a dump is a copy of
  part of a process's memory. What the smallest kind holds depends on the Windows it is made on: one
  machine's held the environment variables, and the runner's, when this was written, did not. The
  build job's variables include one that asks GitHub for a sign-in to Azure (run-unit-tests.ps1 removes
  it). The settings that turn dumps on also apply to every .NET process in the step, MSBuild included,
  and MSBuild reads the git settings, which lead to a token that can write to the repository. An
  artifact can be downloaded while the job, and so the token, is still live. The stacks are names only.

.EXAMPLE
  ./scripts/report-test-crash.ps1 -ResultsDir QuickMail.Tests/TestResults -TestExit $LASTEXITCODE
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $ResultsDir,
  [Parameter(Mandatory)] [int] $TestExit,
  [switch] $FailOnLateCrash,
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

# The run's output also repeats every failed test's message and output, each line after an "[xUnit.net
# 00:04:36.71]" stamp, and those can hold these same words: a test of a child process that crashed puts
# the child's crash text in its message. So only the forms the test process itself writes count. The
# runtime's lines have no stamp, and the last is the test adapter's.
$runtimeSays = '^(CLR: Assert failure|Process terminated\.|Unhandled exception\.|Fatal error\.)'
$adapterSays = '^\[xUnit\.net [\d:.]+\]\s+Test process crashed with exit code'

$printed = @()
$total = 0
$failed = 0
if (Test-Path $trx) {
  [xml] $doc = Get-Content $trx
  $text = "$($doc.SelectSingleNode("/*[local-name()='TestRun']/*[local-name()='ResultSummary']/*[local-name()='Output']/*[local-name()='StdOut']").InnerText)"
  $printed = @($text -split '\r?\n' | Where-Object { $_.Trim() })
  $total = [int] $doc.TestRun.ResultSummary.Counters.total
  $failed = [int] $doc.TestRun.ResultSummary.Counters.failed
}
$saysSo = @($printed -match $runtimeSays).Count -gt 0 -or @($printed -match $adapterSays).Count -gt 0
$finished = (Test-Path $marker) -and [bool] (Select-String -Path $marker -Pattern '^lastTest=' -Quiet)
# With no test recorded and no dump, the tests never started: a build or discovery error, reported as itself.
$stopped = $TestExit -ne 0 -and -not $finished -and ($total -gt 0 -or $dumps.Count -gt 0)
if (-not ($saysSo -or $stopped)) { exit 0 }

# From the crash on: before it come the skipped tests, and after it a stack that can be 100 lines long.
$first = 0
while ($first -lt $printed.Count -and $printed[$first] -notmatch $runtimeSays) { $first++ }
$crashText = if ($first -lt $printed.Count) { @($printed | Select-Object -Skip $first) } else { @($printed | Select-Object -Last 40) }
Write-Host '::group::What the test process printed when it crashed (from the trx)'
if ($crashText.Count -gt 0) { $crashText | Select-Object -First 120 | Write-Host } else { Write-Host '(nothing)' }
if ($crashText.Count -gt 120) { Write-Host "($($crashText.Count - 120) more lines are in $TrxName)" }
Write-Host '::endgroup::'

$threads = @($printed | Where-Object { $_ -match '^CLR: Assert failure\(.*?Thread: (\d+) \[0x' } | ForEach-Object { $Matches[1] })

# The stacks. Whatever goes wrong here must not hide the rest of the report or decide the result.
try {
  # The dump settings are for the tests, so a fault in this tool must not add another dump.
  $env:DOTNET_DbgEnableMiniDump = '0'
  if ($dumps.Count -eq 0) { Write-Host 'The runtime saved no dump, so there are no stacks.' }
  else {
    $tool = Join-Path ([IO.Path]::GetTempPath()) "quickmail-crash-summary-$PID"
    dotnet build (Join-Path $root 'Tools/ThreadSnapshot/ThreadSnapshot.csproj') -c Release -o $tool --nologo -v quiet | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "building Tools/ThreadSnapshot failed (exit $LASTEXITCODE)" }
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
}
catch { Write-Host "::warning::The stacks of the crashed test process could not be read: $_" }

if (Test-Path $threadLog) {
  $started = @(Get-Content $threadLog)
  Write-Host '::group::Which tests ran on which thread (test-threads.txt has them all)'
  foreach ($id in $threads | Select-Object -Unique) {
    # Windows reuses thread ids, so only the last test to start on this one matters.
    $mine = @($started | Where-Object { $_.Contains("`t$id [0x") } | Select-Object -Last 1)
    Write-Host "The last test to start on thread $id, which crashed:"
    if ($mine.Count -gt 0) { Write-Host "  $($mine[0])" } else { Write-Host '  none is listed' }
  }
  Write-Host 'The last tests to start:'
  $started | Select-Object -Last 10 | ForEach-Object { Write-Host "  $_" }
  Write-Host '::endgroup::'
}

# Environment.FailFast prints its message on the line after "Process terminated.".
$reason = @(for ($i = 0; $i -lt $printed.Count; $i++) {
    if ($printed[$i] -match $runtimeSays -or $printed[$i] -match $adapterSays) {
      ($printed[$i] -replace '^\[xUnit\.net [\d:.]+\]', '').Trim()
      if ($printed[$i] -match '^Process terminated\.\s*$' -and $i + 1 -lt $printed.Count) { $printed[$i + 1].Trim() }
    }
  }) -join ' '
if (-not $reason) { $reason = "It printed nothing about why; dotnet test exited $TestExit." }

# A crash after the last test leaves nothing out, and `dotnet test` can still succeed. Say so without
# failing a run that did all its work.
if ($finished -and $TestExit -eq 0) {
  Write-Host "::warning::The unit test process crashed after its last test. $reason See the groups above, and #1560."
  exit ($FailOnLateCrash ? 2 : 0)
}
$what = if ($finished) { 'crashed after its last test' }
        elseif ($saysSo -or $dumps.Count -gt 0) { 'crashed partway, so the tests after that point never ran' }
        else { 'stopped before its last test, so some tests never ran' }
Write-Host ("::error::The unit test process $what" +
  "$(if ($failed -gt 0) { " ($failed test(s) also failed)" }). $reason See the groups above, and #1560.")
exit ($finished -and $FailOnLateCrash ? 2 : 1)

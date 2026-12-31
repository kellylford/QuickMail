<#
.SYNOPSIS
  Runs the unit tests a number of times and says which tests failed, and which iterations went wrong in
  some other way, in how many of them. The "Flaky test hunt" workflow's one step. Exits 1 if anything did.

.DESCRIPTION
  An iteration can go wrong with no test failed: the test process crashes and the tests after that are
  missing (#211, #1560), or it crashes after the last one, or there are no results to read. Each of those
  is a reason, and so is running fewer cases than another iteration. The summary names them, and any
  reason makes the hunt fail. A green hunt means that every iteration ran to its end and no test failed.
  An iteration that goes wrong never stops the hunt.

  Each iteration has a folder, run<N>, with output.log, results.trx, test-threads.txt and, after a crash,
  crash-<pid>.txt with every thread's stack. The dump the stacks are read from is deleted: never upload
  one (scripts/report-test-crash.ps1 says why).

  scripts/flaky-hunt.tests.ps1 checks this with made-up results, and gives -RunScript and -CrashReportScript
  stand-ins to do it.

.EXAMPLE
  ./scripts/flaky-hunt.ps1 -Iterations 5 -Filter 'FullyQualifiedName~KeptBrowserTests'
#>
[CmdletBinding()]
param(
  # Text, because it is what someone typed. Blank is 10.
  [string] $Iterations,
  # A `dotnet test --filter` expression, passed on as it is. Blank is the whole suite. `dotnet test` itself
  # can't take a double quote in one (it hands the filter to MSBuild, which fails): write %22.
  [string] $Filter,
  [string] $ResultsDir = 'trx',
  [string] $RunScript = (Join-Path $PSScriptRoot 'run-unit-tests.ps1'),
  [string] $CrashReportScript = (Join-Path $PSScriptRoot 'report-test-crash.ps1')
)

$ErrorActionPreference = 'Stop'
$count = 0
if (-not $Iterations) { $count = 10 }
elseif (-not [int]::TryParse($Iterations, [ref] $count) -or $count -lt 1) {
  Write-Host "::error::'$Iterations' is not a number of iterations."
  exit 1
}
$ResultsDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ResultsDir)
$root = Split-Path $PSScriptRoot -Parent
Write-Host "$count iterations; filter: $(if ($Filter) { $Filter } else { '(none: the whole suite)' })"

# test -> how many iterations it failed in. The totals show a run that stopped partway, which records FEWER
# cases with failed=0 and so reads as a pass (issue #211).
$failures = @{}
$totals = @()
$wrong = [ordered] @{}   # iteration -> what went wrong besides a failed test

for ($i = 1; $i -le $count; $i++) {
  $reasons = @()
  # A folder each, because the crash report reads everything in one.
  $results = Join-Path $ResultsDir "run$i"
  New-Item -ItemType Directory -Force $results | Out-Null
  $testArgs = @(
    (Join-Path $root 'QuickMail.Tests/QuickMail.Tests.csproj'), '-c', 'Release', '--no-build',
    '--logger', 'trx;LogFileName=results.trx',
    '--results-directory', $results
  )
  if ($Filter) { $testArgs += @('--filter', $Filter) }

  # As in quickmail.yml's Test step (#1560): a crash saves a small dump, which stays on this machine, and the
  # crash report reads every thread's stack from it. Set for each iteration, because that script turns dumps
  # off again for its own tools.
  $env:DOTNET_DbgEnableMiniDump = '1'
  $env:DOTNET_DbgMiniDumpType = '1'
  $env:DOTNET_DbgMiniDumpName = Join-Path $results 'crash-%p.dmp'

  # Keep the console output: when the test process dies partway, the tests logged either side of the
  # [FATAL ERROR] block are part of the evidence. Discarding it is what made #211 unfindable.
  $testExit = 1
  try {
    & $RunScript -Report (Join-Path $results 'foreground-threads.txt') -- @testArgs *> (Join-Path $results 'output.log')
    $testExit = $LASTEXITCODE
  }
  catch { $reasons += "the tests could not be run ($_)" }

  try {
    & $CrashReportScript -ResultsDir $results -TestExit $testExit -FailOnLateCrash
    if ($LASTEXITCODE -eq 2) { $reasons += 'the test process crashed after its last test' }
    elseif ($LASTEXITCODE -ne 0) { $reasons += 'the test process crashed' }
  }
  catch { $reasons += "the crash report failed ($_)" }
  Remove-Item (Join-Path $results '*.dmp') -Force -ErrorAction SilentlyContinue

  $total = 0
  $trx = Join-Path $results 'results.trx'
  if (-not (Test-Path $trx)) { $reasons += "there are no results (dotnet test exited $testExit)" }
  else {
    try {
      [xml] $doc = Get-Content $trx
      $c = $doc.TestRun.ResultSummary.Counters
      $failed = @($doc.TestRun.Results.UnitTestResult | Where-Object { $_ -and $_.outcome -ne 'Passed' -and $_.outcome -ne 'NotExecuted' })
      $total = [int] $c.total
      foreach ($f in $failed) { $failures[$f.testName] = 1 + ($failures[$f.testName] ?? 0) }
      Write-Host ("iteration {0,2} : total={1} passed={2} failed={3} error={4}" -f $i, $total, [int] $c.passed, [int] $c.failed, [int] $c.error)
      if ($total -eq 0) { $reasons += 'no test ran' }
      if ($testExit -ne 0 -and $failed.Count -eq 0) { $reasons += "dotnet test exited $testExit with no failed test" }
    }
    catch { $reasons += "the results could not be read ($_)" }
  }
  # The tests write this at their very end, so without it some may never have run, whatever else looks right.
  $marker = Join-Path $results 'tests-done.txt'
  if ($reasons.Count -eq 0 -and -not ((Test-Path $marker) -and (Select-String -Path $marker -Pattern '^lastTest=' -Quiet))) {
    $reasons += 'the tests stopped before the end'
  }
  $totals += $total
  if ($reasons.Count -gt 0) {
    $wrong["$i"] = $reasons -join '; '
    Write-Host "iteration $i went wrong: $($wrong["$i"])"
  }
}

Write-Host ''
Write-Host "=== $count iterations ==="

# Where did the short runs stop? The console tail holds the crash that ended them.
$best = ($totals | Measure-Object -Maximum).Maximum
foreach ($i in 1..$count) {
  if ($totals[$i - 1] -eq $best) { continue }
  # Every iteration runs the same tests, so fewer is a fault even when nothing else shows one.
  if (-not $wrong.Contains("$i")) { $wrong["$i"] = "it ran $($totals[$i - 1]) of $best cases" }
  if ($totals[$i - 1] -eq 0) { continue }
  Write-Host ''
  Write-Host "--- iteration ${i}: stopped $($best - $totals[$i - 1]) cases short; tail of its output ---"
  $log = Join-Path $ResultsDir "run$i/output.log"
  if (Test-Path $log) { Get-Content $log -Tail 25 | ForEach-Object { Write-Host "    $_" } }
}
Write-Host ''
$distinct = @($totals | Where-Object { $_ -gt 0 } | Sort-Object -Unique)
Write-Host ("case counts seen: " + ($distinct -join ', '))
if ($distinct.Count -gt 1) {
  Write-Host 'NOTE: iterations executed different numbers of cases. A run whose host dies'
  Write-Host '      partway still reports failed=0, so this is the signal for it (issue #211).'
}

Write-Host ''
if ($wrong.Count -gt 0) {
  Write-Host "WENT WRONG with no test to blame, $($wrong.Count) of $count iterations:"
  foreach ($i in $wrong.Keys) { Write-Host "  iteration ${i}: $($wrong[$i])" }
  Write-Host "The stacks of a crash are above, and in run<N>/crash-<pid>.txt in the artifact."
  Write-Host ''
}
if ($failures.Count -gt 0) {
  Write-Host 'FLAKY (or broken) TESTS — failed in N of the iterations:'
  $failures.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object {
    Write-Host ("  {0,3}/{1}  {2}" -f $_.Value, $count, $_.Key)
  }
  Write-Host ''
  Write-Host 'A test failing in every iteration is simply broken, not flaky.'
}
# Non-zero so the run is visibly red: this is only ever run to answer "is anything flaky", and a green tick
# must mean that nothing failed and nothing crashed in N runs.
if ($wrong.Count -gt 0 -or $failures.Count -gt 0) { exit 1 }
Write-Host "Nothing failed or crashed in $count runs."
exit 0

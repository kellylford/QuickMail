<#
.SYNOPSIS
  Checks the "Flaky test hunt" workflow's step with made-up results: a hunt in which an iteration went wrong
  must fail and say why, even when no test failed (#1560). Run on every pull request by quickmail.yml.

    pwsh scripts/flaky-hunt.tests.ps1     # exits with the number of failures

.DESCRIPTION
  The command is the one in flaky-hunt.yml, read from there and given its inputs the way the workflow gives
  them. Only the running of the tests is made up: a stand-in for run-unit-tests.ps1 writes what each kind of
  run leaves behind. The crash report is the real one, except in the case where it fails. No test runs and
  no window opens.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path ([IO.Path]::GetTempPath()) "flaky-hunt-tests-$PID"
$failures = 0

function Pass($label) { Write-Host "ok   $label" }
function Fail($label) { Write-Host "FAIL $label"; $script:failures++ }

$workflow = [IO.File]::ReadAllText((Join-Path $root '.github/workflows/flaky-hunt.yml'))
$step = [regex]::Match($workflow, '(?m)^\s+run: (\./scripts/flaky-hunt\.ps1.*?)\s*$').Groups[1].Value

# HUNT_TEST_PLAN has a word for each iteration.
$standIn = @'
param([string] $Report, [Parameter(ValueFromRemainingArguments)] [string[]] $TestArgs)
$results = Split-Path $Report -Parent
$run = [int] ((Split-Path $results -Leaf) -replace '^run', '')
$kind = ($env:HUNT_TEST_PLAN -split ',')[$run - 1]
if ($TestArgs[0] -eq '--') { $TestArgs = @($TestArgs | Select-Object -Skip 1) }
# Through a real program's command line, as dotnet gets them.
pwsh -NoProfile -File (Join-Path $PSScriptRoot 'arguments.ps1') (Join-Path $results 'arguments.txt') @TestArgs

function Write-Trx([int] $total, [string] $failedTest, [string] $printed) {
  $rows = '<UnitTestResult testName="A.Good" outcome="Passed" />'
  $failed = 0
  if ($failedTest) { $rows += "<UnitTestResult testName=`"$failedTest`" outcome=`"Failed`" />"; $failed = 1 }
  if ($total -eq 0) { $rows = '' }
  [IO.File]::WriteAllText((Join-Path $results 'results.trx'),
    '<?xml version="1.0"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">' +
    "<Results>$rows</Results><ResultSummary outcome=`"Completed`">" +
    "<Counters total=`"$total`" passed=`"$($total - $failed)`" failed=`"$failed`" error=`"0`" />" +
    "<Output><StdOut>$printed</StdOut></Output></ResultSummary></TestRun>")
}
function Write-Finished { [IO.File]::WriteAllText((Join-Path $results 'tests-done.txt'), "lastTest=2026-01-01`n") }
$crash = "Fatal error. Attempt to execute managed code after the .NET runtime thread state has been destroyed."

switch ($kind) {
  'good'       { Write-Finished; Write-Trx 5; exit 0 }
  'failed'     { Write-Finished; Write-Trx 5 'A.Bad'; exit 1 }
  'crash'      { Write-Trx 3 '' $crash; exit 1 }
  'late-crash' { Write-Finished; Write-Trx 5 '' $crash; exit 0 }
  'no-trx'     { exit 1 }
  'no-trx-ok'  { exit 0 }
  'cut-off'    { Write-Finished; [IO.File]::WriteAllText((Join-Path $results 'results.trx'), '<?xml version="1.0"?><TestRun><Results>'); exit 0 }
  'exit-only'  { Write-Finished; Write-Trx 5; exit 1 }
  'no-tests'   { Write-Trx 0; exit 0 }
  'unfinished' { Write-Trx 5; exit 0 }
  'short'      { Write-Finished; Write-Trx 3; exit 0 }
  'dump'       { Write-Finished; Write-Trx 5; [IO.File]::WriteAllText((Join-Path $results 'crash-1.dmp'), 'x'); exit 0 }
  'throws'     { throw 'the stand-in threw' }
  default      { throw "unknown kind '$kind'" }
}
'@

$cases = 0
# Runs the step. $Expected is text its output must have; -Not is text it must not.
function Test-Hunt([string] $Label, [string] $Plan, [int] $Exit, [string[]] $Expected, [string[]] $Not = @(),
                   [string] $Iterations, [string] $Filter = '', [string] $CrashReport = '') {
  $script:cases++
  $out = Join-Path $work "case$cases"
  if (-not $PSBoundParameters.ContainsKey('Iterations')) { $Iterations = "$(($Plan -split ',').Count)" }
  $env:HUNT_ITERATIONS = $Iterations
  $env:HUNT_FILTER = $Filter
  $env:HUNT_TEST_PLAN = $Plan
  $command = "$step -ResultsDir '$out' -RunScript '$work/run.ps1'"
  if ($CrashReport) { $command += " -CrashReportScript '$CrashReport'" }
  # As GitHub runs a pwsh step.
  $file = Join-Path $work "case$cases.ps1"
  [IO.File]::WriteAllText($file, "`$ErrorActionPreference = 'stop'`n$command`nif ((Test-Path -LiteralPath variable:\LASTEXITCODE)) { exit `$LASTEXITCODE }")
  $text = (& pwsh -NoProfile -Command ". '$file'" 2>&1 | Out-String)
  $code = $LASTEXITCODE
  $wrong = @()
  if ($code -ne $Exit) { $wrong += "exited $code, not $Exit" }
  foreach ($e in $Expected) { if (-not $text.Contains($e)) { $wrong += "did not say '$e'" } }
  foreach ($n in $Not) { if ($text.Contains($n)) { $wrong += "said '$n'" } }
  if ($wrong.Count -eq 0) { Pass $Label } else { Fail "${Label}: $($wrong -join '; ')"; Write-Host $text }
  return
}

$saved = $env:HUNT_ITERATIONS, $env:HUNT_FILTER, $env:HUNT_TEST_PLAN
Push-Location $root
try {
  New-Item -ItemType Directory -Force $work | Out-Null
  [IO.File]::WriteAllText((Join-Path $work 'run.ps1'), $standIn)
  [IO.File]::WriteAllText((Join-Path $work 'arguments.ps1'), '[IO.File]::WriteAllLines($args[0], [string[]] ($args | Select-Object -Skip 1))')
  [IO.File]::WriteAllText((Join-Path $work 'broken-report.ps1'), 'param($ResultsDir, $TestExit, [switch] $FailOnLateCrash) throw "the stand-in report threw"')

  if ($step) { Pass 'the workflow runs scripts/flaky-hunt.ps1' } else { throw 'flaky-hunt.yml has no "run: ./scripts/flaky-hunt.ps1" line.' }
  if ($step -notmatch '\$\{\{') { Pass 'no input is pasted into the command' } else { Fail "an input is pasted into the command: $step" }

  $none = 'WENT WRONG', 'FLAKY (or broken)'
  $clean = 'Nothing failed or crashed'
  Test-Hunt 'nothing wrong is a pass' 'good,good' 0 "$clean in 2 runs." $none
  Test-Hunt 'a failed test is named, and is not also a crash' 'good,failed' 1 '1/2  A.Bad' $clean, 'WENT WRONG'
  Test-Hunt 'a crash partway' 'good,crash,good' 1 'WENT WRONG with no test to blame, 1 of 3', 'iteration 2: the test process crashed; dotnet test exited 1 with no failed test' $clean
  Test-Hunt 'a crash after the last test' 'late-crash,good' 1 'iteration 1: the test process crashed after its last test' $clean
  # The Test step in quickmail.yml runs the report without the switch, and only warns about this crash.
  & (Join-Path $PSScriptRoot 'report-test-crash.ps1') -ResultsDir (Join-Path $work "case$cases/run1") -TestExit 0 | Out-Null
  if ($LASTEXITCODE -eq 0) { Pass 'a crash after the last test does not fail the Test step' } else { Fail "a crash after the last test makes the report exit $LASTEXITCODE for the Test step" }
  Test-Hunt 'tests that stop early with nothing to show for it' 'good,unfinished' 1 'iteration 2: the tests stopped before the end' $clean, 'crashed'
  Test-Hunt 'every iteration stops early' 'unfinished,unfinished' 1 'WENT WRONG with no test to blame, 2 of 2' $clean
  Test-Hunt 'an iteration that runs fewer cases' 'good,short' 1 'iteration 2: it ran 3 of 5 cases' $clean, 'crashed'
  Test-Hunt 'no results, after a failure' 'no-trx,good' 1 'iteration 1: there are no results (dotnet test exited 1)' $clean
  Test-Hunt 'no results, after a success' 'no-trx-ok,good' 1 'iteration 1: there are no results (dotnet test exited 0)' $clean
  Test-Hunt 'dotnet test fails with no failed test' 'exit-only,good' 1 'iteration 1: dotnet test exited 1 with no failed test' $clean, 'crashed'
  Test-Hunt 'cut-off results do not stop the iterations after them' 'cut-off,failed,good' 1 'iteration 1: the crash report failed (', 'the results could not be read (', 'iteration  3 : total=5', '1/3  A.Bad' $clean
  Test-Hunt 'the crash report fails' 'good,good' 1 'iteration 2: the crash report failed (the stand-in report threw)' $clean -CrashReport "$work/broken-report.ps1"
  Test-Hunt 'a dump is there to delete' 'dump' 1 'iteration 1: the crash report failed' $clean -CrashReport "$work/broken-report.ps1"
  if (@(Get-ChildItem $work -Recurse -Filter '*.dmp').Count -eq 0) { Pass 'a dump is deleted' } else { Fail 'a dump was left behind' }
  Test-Hunt 'the tests could not be run' 'throws,good' 1 'iteration 1: the tests could not be run (the stand-in threw)', 'iteration  2 : total=5' $clean
  Test-Hunt 'no test ran' 'no-tests,no-tests' 1 'iteration 1: no test ran' $clean
  Test-Hunt 'blank iterations are 10' ((@('good') * 10) -join ',') 0 "$clean in 10 runs." $none -Iterations ''
  Test-Hunt 'iterations that are not a number are refused' 'good' 1 "'ten; exit 0' is not a number of iterations" $clean -Iterations 'ten; exit 0'
  Test-Hunt 'no iterations are refused' 'good' 1 "'0' is not a number of iterations" $clean -Iterations '0'

  $filter = 'FullyQualifiedName~A.B&(DisplayName~"two words"|DisplayName~''it''s'')|Name=$(exit 9)`$env:PATH;%PATH%'
  Test-Hunt 'a filter with special characters runs' 'good' 0 $clean -Filter $filter
  $arguments = @(Get-Content (Join-Path $work "case$cases/run1/arguments.txt"))
  $at = [array]::IndexOf($arguments, '--filter')
  if ($at -ge 0 -and $arguments.Count -eq $at + 2 -and $arguments[$at + 1] -ceq $filter) { Pass 'the filter arrives whole' }
  else { Fail "the filter did not arrive whole; the arguments were:`n$($arguments -join "`n")" }
}
finally {
  Pop-Location
  $env:HUNT_ITERATIONS, $env:HUNT_FILTER, $env:HUNT_TEST_PLAN = $saved
  Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host "$failures failure(s)"
exit $failures

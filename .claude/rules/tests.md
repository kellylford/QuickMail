---
paths:
  - "QuickMail.Tests/**"
  - "QuickMail.IntegrationTests/**"
  - "Tools/ThreadSnapshot/**"
  - "scripts/run-unit-tests.ps1"
  - ".github/workflows/quickmail.yml"
  - ".github/workflows/flaky-hunt.yml"
---

## Tests

xUnit v3 (`xunit.v3` 4.0.2) with `Xunit.StaFact` 4.0.24 for WPF STA-thread tests. Note the v3 API
differences from v2: async tests take `TestContext.Current.CancellationToken` (xUnit1051), and
`Assert.Skip`/`SkipWhen` replace the v2 skip patterns. Both test projects set
`IsTestingPlatformApplication=false`: xunit 4 otherwise makes them Microsoft Testing Platform apps,
which the .NET 10 SDK's VSTest-mode `dotnet test` (what CI and the commands below use) refuses to run.
xunit fails a run in which every test passed when the test process is still alive 11 s after the
run ("Foreground threads were left running, forcing process exit" in the trx, `[FATAL ERROR]
TestPipelineException` in the log). Despite the wording, that is a timer and not a look at the
threads: a foreground thread and a hang in shutdown (a `ProcessExit` handler that never returns,
say) look the same. Xunit.StaFact makes its STA threads foreground, so
`ShutDownStaDispatcherAttribute.Before` marks them background; any thread a test starts itself
must set `IsBackground = true` too. That alone did not stop it in CI, so CI runs the tests through
`scripts/run-unit-tests.ps1`, which starts a thread watch (`Tools/ThreadSnapshot`) as a separate
process. The test assembly writes a marker when its last test has run (`ForegroundThreadReport`,
`QUICKMAIL_TESTS_DONE_MARKER`, set by the script), and if the process is still alive 5 s later the
watcher writes a minidump and every managed thread's stack, foreground and background, the main
thread labeled, to `foreground-threads.txt`, ending with when the process exited. A clean full run
can still be exiting at 5 s, so the Test step prints the report only when `dotnet test` failed; it
is uploaded with the trx either way: read it there rather than guessing. It has never reproduced in the test VM. Two reports taken
inside the test process (at exit, then by a watch thread that looked only at foreground threads)
found nothing on the runs that failed (#1138), which is why the snapshot is out of process; the
`thread-watch-proof` job proves it on every run with a deliberate straggler
(`DeliberateStragglerTests`, enabled only by `QUICKMAIL_DELIBERATE_STRAGGLER`). A child process
that runs this test assembly must not inherit the marker variable, or `QUICKMAIL_TEST_THREADS`.

**When the test process crashes** (#1560), no test fails and the tests after that point are missing
from the trx. The Test step runs `scripts/report-test-crash.ps1`, which prints the runtime's crash
text, every thread's stack (also uploaded as `crash-<pid>.txt`, the crashed thread first), and which
tests ran on the crashed thread. That last part comes from `test-threads.txt` (`TestThreadLog`): each
test's name and Windows thread id as it starts. Windows reuses thread ids, so read the last line for
one. A test helper that starts its own thread for a window should call
`TestThreadLog.HelperThreadStarting` first, and `StaTextServices.TurnOff` last, after its Dispatcher
has shut down: WPF can leave a text box registered with Windows' text services, which then call it as
the thread ends and crash the process (https://github.com/dotnet/wpf/issues/11785).
`StaTextServicesCallTests` fails if a file that starts an STA thread leaves the call out. `[StaFact]` and
`[StaTheory]` tests are covered automatically (`ShutDownStaDispatcherAttribute.After`) and need no call. The
Flaky test hunt workflow (`scripts/flaky-hunt.ps1`) gives the same report for each iteration that crashes,
and fails if any iteration crashed or left no results, even when no test failed. The stacks come from a dump that
stays on the runner: never upload it, because it holds part of the process's memory, which can include
environment variables, and artifacts here are public.

```bat
dotnet test QuickMail.Tests/QuickMail.Tests.csproj -c Release
dotnet test QuickMail.Tests/QuickMail.Tests.csproj -c Release --filter "FullyQualifiedName~ClassName"
```

**A test class that shows a window must be in `[Collection("WpfTests")]`** (or a collection with
`DisableParallelization = true`). Collections run in parallel, and a window shown on another test
thread takes keyboard focus from whichever focus or tab-order test is running in WpfTests, which then
fails at random. `WindowTestCollectionGuard` fails any test that activates a window on its own STA
thread outside those collections, every run. It cannot see a window shown on a thread the test
starts, through another thread's dispatcher, or in a child process, so a test that does any of those
still has to be put in the right collection by hand.

All tests use `StubServices.cs` stub implementations to avoid real network and credential calls. Key test classes in `QuickMail.Tests/`:

- **ViewModelConstructionTests** — VM instantiation with stub services (catches init crashes)
- **XamlParseTests** — XAML loads without `XamlParseException` (requires STA thread via `[StaFact]`)
- **LocalStoreServiceTests** — SQLite round-trip tests
- **SettingsViewModelTests** — settings persistence and hotkey binding logic
- **CommandRegistryTests** / **ViewManagerHotkeyIntegrationTests** — command registration and hotkey override
- **RuleServiceTests** / **UnifiedRulesViewModelTests** / **RuleEditorValidationTests** — rule matching, the rules window, and the rule editor's save checks
- **ComposeViewModelReplyTests** / **ComposeViewModelTemplateTests** — compose VM behavior
- **ConversationBuilderTests** / **SenderGroupBuilderTests** — grouping utilities
- **SavedViewsTests** / **ViewManagerViewModelTests** — saved-view persistence and management
- **TemplateServiceTests** / **TemplatePickerViewModelTests** — message template CRUD
- **TabSessionModelTests** / **MainViewModelTabTests** — tab titles and tab management. The tab tests
  cover Tab mode and reading-pane mode separately: they genuinely diverge (in Tab mode a permanent
  `MessageListTabViewModel` pins index 0, the strip never hides, and it is the fallback when the last
  message tab closes), and conflating them is the likely regression.
- **ComposeWindowTitleTests** / **WindowingPreferencesTests** — compose window title derivation, and
  `MessageOpenMode` round-tripping through `config.ini`
- **ProfileContextTests** — profile directory validation
- **IcsModelTests**, **MessageFilterTests**, **TutorialViewModelTests**, **SessionFeaturesTests**, **BatchObservableCollectionTests**
- **TypeAheadWiringTests** — deterministic guards that every WPF `TextSearch` list declares a `TextSearch.TextPath` and that the path resolves to a real property on its item type. Register any new type-ahead list in its `Sites` table; the suite fails if you don't.

### Synthesized-input tests are opt-in

Tests that drive real keystrokes at a shown window are gated behind `QUICKMAIL_RUN_INPUT_TESTS=1` (CI sets it) and skip with a visible reason otherwise — they depend on focus and elapsed time, so anything on the machine that reacts to windows appearing perturbs them (issue #380). Gate a new one with:

```csharp
[StaFact(Skip = InputTests.SkipReason,
         SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
```

Do **not** subclass `FactAttribute` to do this — that trips `xUnit3003` (losing the source-file/line info IDE test navigation uses) and is evaluated at discovery rather than execution.

**MouseClickInputTests** is the mouse half of the same bargain (`InputTests.MouseSkipReason`): real `SendInput` clicks at real screen coordinates against a real `MainWindow`, which is the only rung that can prove a click on a given pixel ends up running a given handler. Everything the harness needed to learn is written up in the file's header and in `RealMouse.cs`; the four that will bite anyone extending it:

- **The window runs on its own thread with a real `Dispatcher.Run()` loop.** Pumping it from the test thread with `DispatcherFrame`/`PushFrame` instead is a nested message loop over a live WebView2 — the deadlock the Modal Dialog Rules below describe — and it duly hung the suite.
- **`SendInput` only queues.** Waiting for the dispatcher to go idle races the input it is meant to be waiting for; wait for delivery (`Delivered()`), not for idle.
- **Use `InputHitTest`, never `VisualTreeHelper.HitTest`,** to ask what a click would land on. The latter is a geometric test that cheerfully returns visuals inside a **collapsed** subtree, still carrying their last-arranged bounds — a hidden pane answering for the visible one underneath it.
- **Give the fixture an account.** With none, start-up opens the Account Manager *modally*, which disables the window under test: it receives no input at all while remaining the window `WindowFromPoint` names and hit-testing correctly in WPF, so every click looks exactly like a click the app ignored.

Tests that launch a child process and time it (`UninstallDataPromptTests`, which runs the uninstall prompt's script through `powershell.exe`) are opt-in the same way, behind `QUICKMAIL_RUN_PROCESS_TESTS=1` (`ProcessTests`), which CI also sets and guards. With them in full local runs the test host crashed (0xC0000602) about half the time on a machine with a screen reader running. The cause is unknown and not these tests alone — a run with them skipped crashed too (0xC0000005) — so treat local test-host crashes as their own problem, not a reason to delete these tests.

`CertificateRevocationTrustStoreTests` (#1503) adds a root certificate to the machine's trust store while it runs, so it is opt-in behind `QUICKMAIL_RUN_TRUST_STORE_TESTS=1`, which CI sets and guards. Set it only on a CI runner or in a test VM.

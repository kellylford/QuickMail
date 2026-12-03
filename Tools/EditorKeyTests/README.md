# Message editor keyboard tests

Drives a **published QuickMail** with **real keystrokes** and checks the message editor's actual
text and caret after each. It is the test of record for the hosted editor (#1099): the editor's
unit tests cannot see a key go to the wrong place, and the hosted editor's worst faults were
exactly that.

Three rules it is built on, each learned from a fault that got through:

1. **Keys are typed without bringing the window to the front between them.** The window is
   brought forward once, when QuickMail starts. A harness that re-activates the window before
   every key repairs focus that a person's next key would find broken, and so passes builds that
   are broken. (That is how build 4's focus faults were missed.)
2. **Focus is proven by typing.** `typing-works` types a letter and requires it to arrive in the
   editor. UI Automation reported "Message body, focused" while typed text went nowhere.
3. **The editor is read, not copied.** Text and selection come from UI Automation's text
   pattern, the way a screen reader reads them, not from Ctrl+A, Ctrl+C, which are themselves
   keys under test.

## Running it

Never on Kelly's PC: it types into whatever has focus. In the test VM, or in CI.

```
dotnet publish Tools/EditorKeyTests -c Release -r win-arm64 --self-contained true -o <folder>
<folder>\EditorKeyTests.exe --exe <QuickMail.exe> --profile <fixture profile folder>
    [--cases <dir or file>] [--report <file.md>] [--label "NVDA"]
    [--filter <text in a case name or file name>] [--modes plain,markdown,html] [--delay 60]
    [--target quickmail|editortest]
```

- `--target editortest` runs the cases against **Editor Test** (`Tools/EditorTest`), the small app
  that hosts the editor on its own: `--exe` is then `EditorTest.exe`, and `--profile` is not
  needed. Only cases whose file or case has a `targets:` line naming `editortest` run, in the
  formats that app has (Plain Text and HTML).

- `--profile` is a fixture profile (`Tools/QuickMail.Fixtures`) with **Use the new message
  editor** on. It is copied to a temporary folder for every start, so nothing carries over.
- Exit code 0 when every case passed, 1 when any failed, 2 when the run could not start.
- After a failed case QuickMail is restarted, so one fault cannot pass for many or hide them.
- Run it with no screen reader, and again with each screen reader running (`--label` names it in
  the report). A screen reader can change which keys reach QuickMail, so the same cases are
  worth running under each. What the screen reader *says* is tested separately, by the speech
  steps in `Tools/EditorPrototypes/nvda-steps/`.

## Case files (`cases/*.keys`)

One step per line, under a `== Name` line. A case runs once in each format unless `modes:` says
otherwise. `#` starts a comment.

| Step | Meaning |
|---|---|
| `modes: plain markdown html` | The formats to run the case in. Default: all three. |
| `targets: quickmail editortest` | The apps the case is for. Above the first case it is for the whole file. Default: `quickmail` only. |
| `judgment: ...` | The expected result is a judgment call; the question is listed in the report. |
| `text: one two\nthree` | Sets the body. `\n` is a line end, `\t` a tab. Quote it to keep spaces at the ends. |
| `markdown: # Title` | HTML only: sets a formatted body by writing Markdown and switching to HTML. |
| `caret: before "two"` | Puts the caret: `start`, `end`, `at 5`, `before "x"`, `after "x"`, or `select "x"`. |
| `keys: ^{RIGHT}` | Presses keys. `^` Ctrl, `+` Shift, `%` Alt; `{RIGHT}`, `{F7}`, `{DOWN 3}`; `{ALT}` is Alt pressed on its own. |
| `type: hello` | Types text, a key at a time. |
| `wait: 1.5` | Waits, in seconds. |
| `window: main` | Switches to QuickMail's main window (`main`) or back to the message (`message`), as Alt+Tab does. |
| `attend: Second` | Editor Test only: from here on the steps read the app's window whose title has this text in it (waited for up to ten seconds), without bringing it to the front or focusing anything: where the keyboard is in a window that has just opened is what the case checks. `attend: main` goes back to the main window, and a case must end there. |
| `caret-is: before "three"` | The caret must be there, with nothing selected. |
| `selection-is: "two "` | The selected text must be exactly this. |
| `text-is: one three` | The body's text must be exactly this. |
| `mode-is: html` | The window's title must show this format. |
| `front-is: Insert Link` | The window in front must have this in its title. |
| `focus-is: Subject` | UI Automation's focused element must have this in its name. `focus-is: #TitleBox` requires that automation id exactly. |
| `value-is: #TitleBox abc` | The field with that automation id must hold exactly this text. After `type:`, it proves focus was in that field. |
| `announced: Quote off` | QuickMail only: QuickMail gave this text to its announcement call, exactly once, since the last step that sent input (read from its debug log). Waits up to three seconds. It is what a screen reader is handed, not what one says. |
| `announced-as: Result interrupt Bold on` | As `announced`, and it was made with that category (`Result`, `Hint`, `Status`) and that delivery: `interrupt`, or `at-once` for one that does not interrupt. |
| `not-announced: Table cell` | QuickMail only: after two seconds, nothing containing that text has been announced since the last step that sent input. With nothing after the colon: nothing at all was announced. |
| `checked-is: #ViewMarkdown yes` | The control with that automation id reports itself checked (`yes`) or not (`no`), through its toggle state. A control with no checked state at all fails either way. A menu item can be found only while its menu is open. |
| `said-is: Result Key` | Editor Test only: the kind and source of the editor's last message (`Result Command`, `Result Key`, `Location Caret`, `Hint Command`), or, after one of its Show Document commands, what the status box holds (`Content Html`, `Content Markdown`). Waits up to three seconds for it. |
| `style-is: bold yes` | The formatting of the selection, or of the text at the caret, read through UI Automation: `bold yes/no`, `bullet yes/no` (any list item), `align left/centered/right/justified`. |
| `typing-works` | Types a letter; it must arrive at the caret. Then removes it. |
| `markdown-is: one **two**` | HTML only: switches to Markdown, compares the body, and switches back. |

Steps run in order, so a case can press keys, check, press more and check again.

## Adding a key

Every key the editor is meant to handle belongs in a case. A key that is not in a case file is
untested, and the report makes that visible: it lists every case, per format.

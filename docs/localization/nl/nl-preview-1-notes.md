QuickMail in Dutch: a preview, not a regular release. It previews two things at once: QuickMail's new localization support, which lets the app run in more than one language, and the first translation, Dutch.

The Dutch translation is by Robbert van der Starre (#1288). All of QuickMail's own text is in Dutch: every window, menu, message and status line. Dutch will ship in a regular release after this preview (#1313).

## What we'd like to hear about

Comments are welcome on #1288, or as new issues:

- **Anything that works differently from QuickMail 0.8.85.** To make translation possible, the text of every window moved out of the code. That was a large change, so look for anything that seems newly broken or missing, in English as well as Dutch.
- **Translations that are wrong** or read oddly.
- **English that still appears** where you'd expect Dutch. The list below says what stays English on purpose.

## How to try it

1. Download the portable exe for your PC:
   - `QuickMail-nl-preview-1-x64.exe` for Intel and AMD PCs.
   - `QuickMail-nl-preview-1-arm64.exe` for Arm PCs.
2. Run it. It is a single file and doesn't install anything.

## Choosing the language

- QuickMail follows the Windows display language by default. If Windows is set to Dutch, QuickMail starts in Dutch. For any other Windows language, it starts in English.
- To choose a language yourself, open Settings with Ctrl+comma. On the General tab, move to the Language box (Alt+G in English, Alt+T in Dutch) and choose a language, then press Enter to save. Each language is listed by its own name, with its name in the current language after it: in English the box lists "English" and "Nederlands (Dutch)", and in Dutch "English (Engels)" and "Nederlands".
- "Same as Windows" in the same box goes back to following Windows. In Dutch it reads "Zelfde als Windows", the Settings window reads Instellingen, and the General tab reads Algemeen.
- A change takes effect the next time QuickMail starts.

## What stays in English

- Escape, Enter and Delete in shortcut text. Space reads "Spatie".
- The Yes, No and Cancel buttons in message boxes, which Windows draws in its own language.
- Dates and day and month names, which follow the Windows regional format.
- Folder names a mail server gives, such as a Microsoft 365 mailbox's folders.
- File names QuickMail suggests, and the reply and forward headers in mail you send.

## What to know

- The preview uses your normal QuickMail settings and mail, the same as an installed copy. To keep it apart, start it with its own profile folder:

  ```
  QuickMail-nl-preview-1-x64.exe --profileDir "%TEMP%\qm-dutch"
  ```

- Installed copies of QuickMail are never offered this preview, and it doesn't update itself.
- When a newer QuickMail release comes out, the preview may say so. That release is in English until Dutch ships in a regular release; keep this exe to stay in Dutch.
- If you go back to the regular QuickMail, it shows English and carries on as before.
- It is based on QuickMail 0.8.85, and Help > About shows its version as 0.8.85-test.154.1.


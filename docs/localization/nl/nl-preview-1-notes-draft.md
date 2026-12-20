<!-- OUT OF DATE (written 2026-12-19, when 3 windows were converted). Rewrite before any preview:
     update what's in Dutch, the base version, and credit the translator as
     "Robbert van der Starre", the name they asked for on #1288. -->

QuickMail in Dutch: a preview for anyone who wants to try it. It is not a QuickMail release, and nothing updates to it.

The Dutch translation is by rvdstarre (#1288). This preview has the main window, Settings and the Add Account window in Dutch, as far as the translation reaches. Every other window, such as writing a message, the message window and the address book, is still in English. So are some strings in the translated windows that are waiting on the translator. Dutch ships in a regular release once every window is translated (#1313).

## How to try it

1. Download the portable QuickMail.exe for your PC:
   - `QuickMail-nl-preview-1-x64.exe` for Intel and AMD PCs.
   - `QuickMail-nl-preview-1-arm64.exe` for Arm PCs.
2. Run it. It is a single file and doesn't install anything.
3. Open Settings (Ctrl+comma). On the General tab, choose "Nederlands (Dutch)" in the Language box, then Save.
4. Close QuickMail and start it again.

"Same as Windows" shows Dutch when Windows itself is set to Dutch, and English for any other Windows language.

## What to know

- The preview uses your normal QuickMail settings and mail, the same as an installed copy. To keep it apart, start it with its own profile folder:

  ```
  QuickMail-nl-preview-1-x64.exe --profileDir "%TEMP%\qm-dutch"
  ```

- Installed copies of QuickMail are never offered this preview, and it doesn't update itself.
- If you go back to the regular QuickMail, it shows English and carries on as before.
- It is based on QuickMail 0.8.83.

## Feedback

Please comment on #1288: wording, anything that reads oddly, and anything still in English that you'd expect in Dutch.

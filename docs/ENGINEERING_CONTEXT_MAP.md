# Engineering map

## §0 Memory
This file is the repo index. Update it after structural changes only.

## §1 Working mode
Small, targeted edits. No secrets, keys, logs or personal file names in the repo.

## §2 Architecture
- `SETUP.cmd` copies `source/*.cs` and `source/*.js` to `%USERPROFILE%\Tele2Drive-Bar`, builds `Tele2DriveBar.exe` with the .NET Framework `csc.exe` (C# 5 only), runs `--setup`.
- `source/Setup.cs` (`Setup.Patch`, `Setup.Handle`): patches Tele2Drive 0.11.3 `app.asar`, makes shortcuts, `--uninstall`. Each change is applied only if missing; `--setup` over an older kit restores `app.asar.original` first.
  - `main.js` also loads `share.js` from the bar's folder. `src/index-store.js`: saving the file list is retried when the file is in use.
  - `main.js`, `src/webdav.js`: progress for the bar.
  - `src/pastas.js`: skip `(part n/m)` captions on channel import.
  - `src/telegram.js`: match messages by id; upload over 2 connections (`_mediaSender`), up to 8 pieces in flight (`_adapt`), longer retries. Speed limit for files of 20 MB or more: `_pace` (sends pieces evenly), `_complaint` / `_quiet` / `_setSpeed` (0.7 to 2.8 MB/s, kept in `speed.txt`); `_count` / `_allowed` cap it by the amount sent in 3 and 24 hours (`sent.json`). Downloads stay on one connection.
- `source/Queue.cs` (`Uploader`): auto-retry queue (`queue.json`, `inbox/`, `retry.log`), with a second check 7 minutes after a file appears (`Recheck`). Pacing: `Batch`, `Rest`, `SlowDown`, `TookBreak`, `PlannedRest`; times kept in `pace.txt`.
  - `SendRules` (`control.json`): Stop / Continue, one-time and daily times, safety stop after 3 forced breaks in 60 minutes (`Break`). `Uploader.Waiting` holds the queue, `Uploader.Why` gives the reason and `Mood` for the bar.
- `source/Bar.cs` (`BarForm`, `App`): progress window, round circle (`Mini`; `Note` = speed and files left, every 5 s), tray icon; drag to move (`bar-position.txt`), Share, –, Stop/Continue and Times buttons (`TimesForm`); `App.Explain` writes the reason line, also "stuck" after 60 s without movement; `--send`, `--add`.
- `source/Share.cs` (`ShareLink`, `ShareForm`): Share window and the question for new folders. Talks to `share.js` only through files.
- `source/share.js` (`Share`): runs inside Tele2Drive; looks people up, adds and removes them as view-only members, stops on any Telegram complaint.

## §2.1 Flow
Send to → inbox → `Uploader` → copy to `T:` → Tele2Drive uploads → `dados/indice.json` confirms → job removed.
Progress: patched Tele2Drive writes `dados/transfers.json` → bar reads it and `dados/registro.log`.

Sharing: Share window → `dados/share-requests/*.req` → `share.js` → Telegram → `dados/share-status.json` → window. Choices are kept in `dados/share.json`.

## §3 Docs
`README.md` (full guide), `GUIDE.txt` (plain text), `TERMS.md` (terms of use), `AGENTS.md` (rules, paths and checks for AI agents).

## §4 UI
`source/Bar.cs`, `source/Share.cs`.

## §5 Risks
A Tele2Drive update removes or breaks the patch. Uploads are not resumed, only restarted. Drive letter `T:` is assumed.

## §6 Recovery
`UNDO.cmd` restores `app.asar.original`.

## §7 Future
Configurable drive letter.

## §8 Symbols
See §2.

## §9 Next task
None.

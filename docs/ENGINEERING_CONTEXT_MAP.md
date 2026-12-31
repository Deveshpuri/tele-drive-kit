# Engineering map

## §0 Memory
This file is the repo index. Update it after structural changes only.

## §1 Working mode
Small, targeted edits. No secrets, keys, logs or personal file names in the repo.

## §2 Architecture
- `SETUP.cmd` copies `source/*.cs` to `%USERPROFILE%\Tele2Drive-Bar`, builds `Tele2DriveBar.exe` with the .NET Framework `csc.exe` (C# 5 only), runs `--setup`.
- `source/Setup.cs` (`Setup.Patch`, `Setup.Handle`): patches Tele2Drive 0.11.3 `app.asar`, makes shortcuts, `--uninstall`. Each change is applied only if missing.
  - `main.js`, `src/webdav.js`: progress for the bar.
  - `src/pastas.js`: skip `(part n/m)` captions on channel import.
  - `src/telegram.js`: match messages by id; upload over 4 connections (`_mediaSender`), self-adjusting pieces in flight (`_adapt`), longer retries. Downloads stay on one connection.
- `source/Queue.cs` (`Uploader`): auto-retry queue (`queue.json`, `inbox/`, `retry.log`), with a second check 7 minutes after a file appears (`Recheck`).
- `source/Bar.cs` (`BarForm`, `App`): progress window, round % circle (`Mini`), tray icon; `--send`, `--add`.

## §2.1 Flow
Send to → inbox → `Uploader` → copy to `T:` → Tele2Drive uploads → `dados/indice.json` confirms → job removed.
Progress: patched Tele2Drive writes `dados/transfers.json` → bar reads it and `dados/registro.log`.

## §3 Docs
`README.md` (full guide), `GUIDE.txt` (plain text).

## §4 UI
`source/Bar.cs`.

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

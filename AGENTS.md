# Guide for AI agents

For coding assistants that install, check or change this kit for a user. People should read [README.md](README.md). The code map is in [docs/ENGINEERING_CONTEXT_MAP.md](docs/ENGINEERING_CONTEXT_MAP.md).

## Hard rules
1. **Never read, print, copy or upload** `%APPDATA%\tele2drive-public\dados\config.json`. It holds the API keys and the Telegram session. Never ask for them in chat.
2. The user does these alone: the my.telegram.org login, entering keys, the QR code, account passwords, choosing who to share with.
3. **Copy, never move.** Do not delete originals, and do not tell the user it is safe to delete them.
4. Never delete messages or channels in Telegram unless the user asked for exactly that.
5. Do not raise speeds, shorten pauses or retry by hand after `FloodWait`. The limits protect the user's phone number.
   After a **safety stop** (`Stopped` = `telegram`) do not edit `control.json` or restart the bar to go on. Only the user clicks **Continue**.
6. Do not queue a folder again while its files are waiting. That uploads second copies.
7. Do not run `SETUP.cmd` or stop Tele2Drive while something is uploading, unless the user agrees. Cut-off files start again from 0%.
8. Never commit keys, logs, real file names, phone numbers or paths with a user name.

## Places

| What | Where |
|---|---|
| Installed kit | `%USERPROFILE%\Tele2Drive-Bar` |
| Queue, one entry per file (`Rel`, `Size`, `Sent`; `Sent` = 0 means waiting) | `queue.json` in that folder |
| Log of sends, retries, rests | `retry.log` in that folder |
| Speed, pauses, amounts sent | `speed.txt`, `pace.txt`, `sent.json` in that folder |
| Stop, daily times, safety stop (`Stopped`: empty, `you`, `telegram`, `damaged`) | `control.json` in that folder |
| Untouched copy of the app | `app.asar.original` in that folder |
| Running transfers (`[]` = none) | `%APPDATA%\tele2drive-public\dados\transfers.json` |
| App log | `%APPDATA%\tele2drive-public\dados\registro.log` |
| List of files on the drive | `%APPDATA%\tele2drive-public\dados\indice.json` |

Open these files for reading only, close them quickly, and do not poll `indice.json`: Tele2Drive replaces it while it works.

## Install
1. Check: 64-bit Windows 10 or 11, and Tele2Drive **0.11.3** installed with **Only for me**. Compare the installer with the SHA-256 in the README.
2. The user signs in. Continue when `Test-Path T:\` is `True`.
3. Start `SETUP.cmd` from the unzipped folder. It **opens message boxes**, so the user must be at the screen: one may ask to close Tele2Drive, the last one begins with "Tele2Drive prepared."
4. Run the health check below, then the small test in README step 6 with the user.

## Health check (read-only)

```powershell
$bar = "$env:USERPROFILE\Tele2Drive-Bar"; $data = "$env:APPDATA\tele2drive-public\dados"
"Drive T:        $(Test-Path T:\)"
"Tele2Drive runs $([bool](Get-Process 'Tele2Drive Public' -ErrorAction SilentlyContinue))"
"Bar runs        $([bool](Get-Process Tele2DriveBar -ErrorAction SilentlyContinue))"
"Starts with PC  $(Test-Path "$([Environment]::GetFolderPath('Startup'))\Tele2Drive progress bar.lnk")"
"Send to entry   $(Test-Path "$([Environment]::GetFolderPath('SendTo'))\Telegram drive (auto-retry).lnk")"
"Original saved  $(Test-Path "$bar\app.asar.original")"
$queue = if (Test-Path "$bar\queue.json") { @(Get-Content "$bar\queue.json" -Raw -Encoding UTF8 | ConvertFrom-Json | ForEach-Object { $_ }) } else { @() }
"Files waiting   $(@($queue | Where-Object { $_.Sent -eq 0 }).Count)"
"Transfers now   $(Get-Content "$data\transfers.json" -Raw -ErrorAction SilentlyContinue)"
```

The first six lines must be `True`.

## Send a folder

```powershell
Start-Process "$env:USERPROFILE\Tele2Drive-Bar\Tele2DriveBar.exe" -ArgumentList '--add', '""', '"D:\Example folder"'
```

The value after `--add` is the folder on `T:` to send into, without `T:\`; `""` means the top, so the folder gets its own channel. Keep the inner quotes, or paths with spaces break. Ask the user which folder to send, and make sure it is not waiting already. Then watch `queue.json`, no more than twice a minute. An entry disappears only after the file was seen on the drive and looked at again 7 minutes later.

Afterwards compare the number of files and the exact sizes on `D:` and `T:`. This proves names and sizes, not content. For content, copy a file back and compare `Get-FileHash`; that downloads the whole file.

## What the log lines mean

| Line | Meaning | Do |
|---|---|---|
| `FloodWait ... waiting 4s` | Telegram asked for a pause | Nothing |
| `Telegram asked to slow down` | One file at a time for 15 minutes | Nothing |
| `planned rest: 9 minutes` | Rest by amount sent | Nothing |
| `not on the drive yet, will try again` | The upload did not arrive | Wait for the retry; look at the internet if it repeats |
| `last upload was at ...` | The PC was off or offline | Nothing |

## Change the code
- The bar is **C# 5** (the compiler inside Windows): no `$"..."`, no `?.`, no `=>` members.
- Changes to Tele2Drive live in `source/Setup.cs` as exact text replacements for 0.11.3. If a text is not found, setup must stop and change nothing.
- Build into a temporary folder first, with the `csc.exe` line from `SETUP.cmd` and another `/out:`.
- Test a patch on a **copy** of `app.asar.original`, never on the installed file. Patching twice must give the same file as patching once, and an old kit plus the new one must equal a clean install.
- After a structural change update `docs/ENGINEERING_CONTEXT_MAP.md`; after a change of rules update the README tables.

## Report honestly
Say what you checked and what you did not. "The copy finished" in Windows is not proof that the upload arrived.
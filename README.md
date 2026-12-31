# tele-drive-kit

Use your own Telegram account as a drive (`T:`) on a Windows PC, with a small progress bar and uploads that retry by themselves.

![How it works](images/how-it-works.png)

The drive itself is [Tele2Drive](https://github.com/dimzfrantic/Tele2Drive), a free app made by other people. This kit is a setup guide plus a few add-ons for it. It is not affiliated with Telegram or Tele2Drive.

## Features

**From Tele2Drive**
- A drive `T:` in File Explorer. Files you put there are stored in your Telegram.
- Each top folder becomes a private channel that only you are in.
- Files over about 1.9 GB are split into parts and show as one file on the PC.
- The drive starts with Windows.

**Added by this kit**
- **Whole-folder upload with auto-retry:** right-click a folder → **Send to → Telegram drive (auto-retry)**. Inner folders are kept on `T:` and go into the same channel. Each file is checked against the drive's file list, and sent again if it did not arrive.
- **Survives lost internet or a dead laptop:** the queue is saved, and sending carries on when you are back and signed in. A cut-off file starts again from 0%.
- **Does not overwrite:** a different file with the same name gets a number added.
- **Progress bar:** overall percent, size, speed and files done, for uploads and downloads. After a few seconds it shrinks to a round **%** circle; click it to open it again.
- **Checks twice:** 7 minutes after a file appears on the drive, the bar looks again, and sends it again if it is gone.
- **Click for the list:** every file with its folder, so you can see which channel it goes to.
- **Starts with Windows:** the bar and the retry queue. The bar also opens with Tele2Drive and when a transfer starts, stays in front of other windows, and tells you if a Tele2Drive update means `SETUP.cmd` must be run again.

**Fixes and speed-ups inside Tele2Drive 0.11.3** (applied by `SETUP.cmd`, removed by `UNDO.cmd`)
- **Split files no longer break:** during a long upload, a finished part could be listed as a separate file and the real file then dropped from the list.
- **Faster uploads:** pieces go over up to 4 connections, and the number in flight adjusts to how fast they come back. In one test on one Wi-Fi, a 3 GB file took 18 minutes instead of 36. Your result will depend on your network.
- **Rides out short outages:** a piece is retried for a few minutes before the whole file has to start again.

This is one-way sending, not two-way sync: deleting or changing a file on your PC does not change what is already on Telegram.

## Read first

- Tele2Drive is **beta** and its installer is **not signed**. Once signed in, it can reach your whole Telegram account. Use a **second account** if you can.
- **Never keep your only copy** of a file there. Telegram may limit accounts.
- **Never share** your `api_hash`, login codes or QR code, and never put them in an issue or a commit.
- You need 64-bit Windows 10 or 11.

## Setup, step by step

### 1. Protect the account
In Telegram: **Settings → Privacy and Security → Two-Step Verification**.

### 2. Get your own keys
1. Open [my.telegram.org](https://my.telegram.org) and log in with your phone number.
2. Open **API development tools** and create an application: any name without the word "Telegram", platform **Desktop**.
3. Keep that page open. You need `api_id` and `api_hash` in step 4.

### 3. Install Tele2Drive 0.11.3
1. Open the [0.11.3 release page](https://github.com/dimzfrantic/Tele2Drive/releases/tag/v0.11.3).
2. Download `Tele2Drive-Public-Setup.exe` and scan it with your antivirus.
3. Run it and choose **Only for me**. If Windows warns you: **More info → Run anyway**.

### 4. Sign in
1. Open Tele2Drive and paste your `api_id` and `api_hash`.
2. On your phone: **Telegram → Settings → Devices → Link Desktop Device**, then scan the QR code.
3. Check that drive `T:` appears. This kit expects the letter `T:`.

### 5. Add the progress bar and auto-retry
1. **Quit Tele2Drive** (right-click its icon near the clock).
2. Download this repository (**Code → Download ZIP**) and unzip it.
3. Double-click **`SETUP.cmd`**. If Windows warns you: **More info → Run anyway**.

`SETUP.cmd` builds the bar from the files in `source` using the compiler that comes with Windows. It then changes a few lines inside your installed Tele2Drive so it saves its progress (a backup of the original is kept), and adds two shortcuts: one starts the bar with Windows, one is the **Send to** entry.

## How to use it

**Best way to upload:** right-click a file or folder → **Send to → Telegram drive (auto-retry)** → choose a folder on `T:`. On Windows 11 you may need **Show more options** first.

Keep the original until the bar says **Sent**. If the internet or power goes, the file is sent again from 0% once you are back and signed in to Windows.

A normal copy to `T:` also works, but it is **not retried**, and Windows can say "complete" even when the upload was cut off. Use **Copy**, never **Move**.

### The progress bar

Sending one file:

![Sending](images/bar-sending.png)

It shrinks to a circle after a few seconds; click the circle to open it (it shows the percent, or a tick when done):

![Circle](images/bubble.png)

Click the bar to open the list of files, and click again to close it:

![File list](images/bar-list.png)

Finished:

![Sent](images/bar-done.png)

Downloads under 8 MB are not shown. Tele2Drive sends two files at a time, so the file count can grow while copying.

### Folders and channels

![Folders](images/folders.png)

Deleting a whole top folder on `T:` keeps its channel on Telegram. Delete the channel in Telegram if you want it gone.

### On your phone

Open the channel in the Telegram app. Files under about 1.9 GB are one piece (MP4 plays best). Bigger files show as parts and do not play as one.

## If something is wrong

| Problem | What to do |
|---|---|
| No progress bar | Run `Tele2DriveBar.exe` in the `Tele2Drive-Bar` folder of your user folder |
| Bar stays empty after a Tele2Drive update | Quit Tele2Drive and run `SETUP.cmd` again. A newer version may not be supported; setup then changes nothing |
| Stop the retries | Right-click the bar's icon near the clock |
| Lost laptop | Telegram → Settings → Devices → end that session |

## Remove it

Quit Tele2Drive and double-click `UNDO.cmd`. Then uninstall Tele2Drive from Windows **Settings → Apps**.

The pictures above are drawn by the bar's own code with made-up file names.

## License

The code and guide in this repository are under the [MIT license](LICENSE). Tele2Drive is a separate project with its own license and terms.

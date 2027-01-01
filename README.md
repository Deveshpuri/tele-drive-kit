# tele-drive-kit

Use your own Telegram account as a drive (`T:`) on a Windows PC, with a small progress bar, uploads that retry by themselves, steady sending that respects Telegram's limits, and folder sharing.

![How it works](images/how-it-works.png)

The drive itself is [Tele2Drive](https://github.com/dimzfrantic/Tele2Drive), a free app made by other people. This kit is a setup guide plus a few add-ons for it. It is not affiliated with Telegram or Tele2Drive.

## Features

**From Tele2Drive**
- A drive `T:` in File Explorer. Files you put there are stored in your Telegram.
- Each top folder becomes a private channel that only you are in, unless you share it.
- Files over about 1.9 GB are split into parts and show as one file on the PC.
- The drive starts with Windows.

**Added by this kit**
- **Whole-folder upload with auto-retry:** right-click a folder → **Send to → Telegram drive (auto-retry)**. Inner folders are kept on `T:` and go into the same channel. Each file is checked against the drive's file list, and sent again if it did not arrive.
- **Survives lost internet or a dead laptop:** the queue is saved, and sending carries on when you are back and signed in. A cut-off file starts again from 0%.
- **Does not overwrite:** a different file with the same name gets a number added.
- **Progress bar:** overall percent, size, speed and files done, for uploads and downloads. After a few seconds it shrinks to a round **%** circle; click it to open it again.
- **Move it out of the way:** hold and drag the bar or the circle anywhere. It remembers its place. The **–** button makes it round at once, and it stays round until you click it.
- **Share folders with one person:** look them up by @username or phone number and tick the folders they may see. They can view and download only. [More below](#share-folders).
- **Goes easy on Telegram:** steady speed for big files, short pauses, and an automatic slow-down when Telegram asks for one. [The rules](#sending-speed-and-pauses).
- **Checks twice:** 7 minutes after a file appears on the drive, the bar looks again, and sends it again if it is gone.
- **Click for the list:** every file with its folder, so you can see which channel it goes to.
- **Starts with Windows:** the bar and the retry queue. The bar also opens with Tele2Drive and when a transfer starts, stays in front of other windows, and tells you if a Tele2Drive update means `SETUP.cmd` must be run again.

**Fixes and speed-ups inside Tele2Drive 0.11.3** (applied by `SETUP.cmd`, removed by `UNDO.cmd`)
- **Split files no longer break:** during a long upload, a finished part could be listed as a separate file and the real file then dropped from the list.
- **Steady uploads:** big files are sent just under the speed Telegram accepts, over 2 connections with up to 8 pieces in flight. The limit adjusts itself.
- **No more "operation not permitted" pop-up** when another program has Tele2Drive's file list open for a moment: saving is tried again instead.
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

Click the bar to open the list of files, and click again to close it. Right-click it for the menu, which also puts the bar back in its corner:

![File list](images/bar-list.png)

Finished:

![Sent](images/bar-done.png)

Downloads under 8 MB are not shown. Tele2Drive sends two files at a time, so the file count can grow while copying.

### Sending speed and pauses

Telegram answers "wait a few seconds" (`FloodWait`) when file pieces arrive too fast. Its limits are not published and change, so the kit finds a speed that works and backs off when told to.

| Situation | What happens |
|---|---|
| Files under 20 MB | Two at a time, no speed limit |
| Files of 20 MB or more | One at a time, starting at 1.5 MB/s |
| 15 minutes of sending without a complaint | 0.1 MB/s faster, up to 2.8 |
| Telegram complains | 0.2 MB/s slower (never under 0.7), then below the speed that got the complaint for 2 hours. One file at a time for 15 minutes, with a 4–10 second pause after every 4–7 files |
| A second complaint within those 15 minutes | 10 minute break |
| 3 complaints in an hour | No faster than 1.3 MB/s for an hour |
| 2.5–3.5 GB sent without a longer pause | Planned rest of 8–12 minutes |
| Every 10–20 files | 1–10 second pause |
| 24–27 files within a minute | The next 2–4 one by one, then a 19–25 second wait |
| An upload fails | One file at a time for 10 minutes |

The more you have sent lately, the lower the top speed for files of 20 MB or more:

| Sent so far | Top speed |
|---|---|
| Under 4 GB in 3 hours | 2.8 MB/s |
| 4–7 GB in 3 hours | 1.3 MB/s |
| 7–9 GB in 3 hours | 1.0 MB/s |
| 9 GB or more in 3 hours | 0.8 MB/s |
| 30 GB or more in 24 hours | 1.0 MB/s at most |
| 50 GB or more in 24 hours | 0.8 MB/s at most |

The bar keeps these times and amounts through a restart.

Why there is a limit: on one account during one day, sending big videos at full speed (about 2 MB/s) got a complaint on almost every one. With the breaks that followed, the real speed was about 0.35 MB/s. With the limit it was about 1.2 MB/s. After about 8 GB in 3 hours, complaints came even at 1.0 MB/s, which is why the amount sent counts too. The exact amounts are estimates from that one day. The higher steps, up to 2.8 MB/s, have not been reached in real use yet. Your numbers will differ.

These rules lower the risk of Telegram limiting your account. They cannot rule it out.

### Share folders

![Share window](images/share.png)

1. Click **Share** on the bar, or right-click its icon near the clock → **Share folders...**
2. Type the person's @username, or their phone number with + and the country code, and click **Look up**. **Check the name**: a wrong digit can find a stranger.
3. Click **Connect**, tick the folders they may see, and click **Save folder choices**.

- One person at a time. They can view and download everything in the ticked folders, also files you add later. They cannot upload or delete.
- For each new folder the bar asks **Yes / No**. Without an answer it stays private.
- People are added slowly to protect your number: one folder every 4–7 minutes, at most 8 in 24 hours. If Telegram complains, adding stops until you start it again.
- If their privacy settings block adding, you get an invite link that works once, for 7 days. Select the folder and click **Copy invite link**.
- Untick a folder, or click **Remove from all**, to take access away. Files they already downloaded stay with them.
- Only the drive's own folder channels are touched, never your other groups.

Share only with people who agreed to it.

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
| "Telegram asked to slow down" | Nothing. The bar waits and goes on by itself |
| The bar covers something | Hold and drag it away, or click **–** |
| A phone number is not found | They may not use Telegram, or hide their number. Use their @username |
| Stop the retries | Right-click the bar's icon near the clock |
| Lost laptop | Telegram → Settings → Devices → end that session |

## Update the kit

Download it again and run the new `SETUP.cmd`. It closes Tele2Drive, starts from the saved original, and applies the new version. Files still in the queue are kept.

## Remove it

Quit Tele2Drive and double-click `UNDO.cmd`. People you shared folders with stay in those channels, so click **Remove from all** first if you want them out. Then uninstall Tele2Drive from Windows **Settings → Apps**.

The pictures above are drawn by the bar's own code with made-up file names.

## License

The code and guide in this repository are under the [MIT license](LICENSE). Tele2Drive is a separate project with its own license and terms.

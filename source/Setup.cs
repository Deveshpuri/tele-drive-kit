// --setup / --uninstall: patches Tele2Drive so it saves its progress, and adds the shortcuts.
// Needs nothing but what Windows already has.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class Setup
{
    const string Mark = "PC-DRIVE-BAR";
    const string Line = "const t = this._track('baixando', baseOf(node.path), end - start + 1);";
    const string Snippet = @"

// --- PC-DRIVE-BAR: save current transfers so the small progress bar can read them ---
let __barLast = '';
setInterval(() => {
  try {
    if (!engine) return;
    const s = JSON.stringify(engine._atividadeVisivel().map((a) => {
      const t = engine.server.active.get(a.id);
      const full = (t && t.path) || (String(a.id).startsWith('rc:') ? '/' + a.name : '');
      const folder = full ? full.split('/').filter(Boolean).slice(0, -1).join('/') || 'Tele2Drive' : '';
      return { id: a.id, type: a.type, name: a.name.split('/').pop(), done: a.done, total: a.total, folder };
    }));
    if (s === __barLast) return;
    fs.writeFileSync(path.join(dataDir, 'transfers.json'), s);
    __barLast = s;
  } catch {}
}, 500);
";

    // Without this the bar only starts with Windows, so a closed bar stayed closed during the next transfer.
    const string OpenMark = "PCDRIVE-OPEN-BAR";
    const string SpawnLine = "const { spawn } = require('child_process');";
    const string Opener = @"

// --- PCDRIVE-OPEN-BAR: the bar opens with Tele2Drive, and again when a transfer begins ---
const __barExe = path.join(require('os').homedir(), 'Tele2Drive-Bar', 'Tele2DriveBar.exe');
const __barOpen = () => {
  try {
    if (process.platform === 'win32' && fs.existsSync(__barExe)) spawn(__barExe, [], { detached: true, stdio: 'ignore' }).on('error', () => {}).unref();
  } catch {}
};
let __barBusy = false;
__barOpen();
setInterval(() => {
  try {
    const busy = !!engine && engine._atividadeVisivel().length > 0;
    if (busy && !__barBusy) __barOpen(); // a second copy closes itself at once
    __barBusy = busy;
  } catch {}
}, 2000);
";

    // Sharing: share.js sits next to the bar and gets the app's own Telegram connection.
    const string ShareMark = "PCDRIVE-SHARE";
    const string Sharer = @"

// --- PCDRIVE-SHARE: folder sharing, asked for in the bar's Share window ---
try {
  const { Share } = require(path.join(require('os').homedir(), 'Tele2Drive-Bar', 'share.js'));
  const __share = new Share({ engine: () => engine, Api: require('telegram').Api, bigInt: require('big-integer'), dir: dataDir, log: (m) => { if (engine) engine.log(m); } });
  setInterval(() => { __share.step().catch(() => {}); }, 3000);
} catch (e) { console.error('Share:', e); }
";

    // Two Tele2Drive bugs with files over 1.9 GB: the part labels say "(part 1/2)" but the channel check
    // looked for "parte", so a part was imported as its own file; and two entries pointing at one message
    // made the "deleted files" check drop the real file from the list.
    const string PartCheck = @"/\(parte \d+(\/\d+)?\)$/.test(legenda)";
    const string PartFixed = @"/\((parte|part) \d+(\/\d+)?\)$/.test(legenda)";
    const string ExistsCheck = "return ids.map((_, i) => !!(msgs[i] && msgs[i].media && !(msgs[i] instanceof Api.MessageEmpty)));";
    const string ExistsFixed = "const byId = new Map(Array.from(msgs).filter((m) => m && !(m instanceof Api.MessageEmpty)).map((m) => [Number(m.id), m])); return ids.map((id) => !!byId.get(Number(id))?.media);";

    // Windows refuses to replace the file list while any program is reading it, and the app showed an error box
    // that stopped uploads. Wait a moment for the reader (up to 0.2 s), otherwise save again a second later.
    const string SaveLine = "    fs.renameSync(tmp, this.file);";
    const string SaveFixed = @"    for (let i = 0; ; i++) {
      try { fs.renameSync(tmp, this.file); break; } catch (e) {
        if (!['EPERM', 'EACCES', 'EBUSY'].includes(e.code)) throw e;
        if (i >= 20) { this._saveTimer = setTimeout(() => this.saveNow(), 1000); break; }
        for (const until = Date.now() + 10; Date.now() < until;);
      }
    }";

    // More speed: file pieces go over several connections instead of one, with more pieces in flight.
    // The first connection is the library's usual one; extra ones are used only once they are ready.
    const string SendLine = "const sender = await tg.client.getSender(tg.client.session.dcId);";
    const string SendNew = "const sender = await tg._mediaSender(tg.client.session.dcId);";
    const string UpCount = "const UP_PARALELO = 6;", UpCountNew = "const UP_PARALELO = 8; const CONNECTIONS = 2; const within = (p, ms) => { let timer; return Promise.race([p, new Promise((_, no) => { timer = setTimeout(() => no(new Error('part timed out')), ms); })]).finally(() => clearTimeout(timer)); };"; // 8 keeps the Wi-Fi queue shorter than 12 did

    // Ride out a few minutes of bad network instead of giving up, and retry a piece that hangs.
    static readonly string[,] Sturdy =
    {
        { "return sender.send(grande", "return within(sender.send(grande" },
        { ": new Api.upload.SaveFilePart({ fileId, filePart: i, bytes }));", ": new Api.upload.SaveFilePart({ fileId, filePart: i, bytes })), 120000).catch((e) => tg._complaint(e));" },
        { "if (t < 8) { await new Promise((r) => setTimeout(r, 1000 * (t + 1))); continue; }", "tg._adapt(-1); if (t < 40) { await new Promise((r) => setTimeout(r, Math.min(5000, 1000 * (t + 1)))); continue; }" },
        // adapt to the network: time every piece, and let that decide how many are in flight
        { "while (voando.size >= UP_PARALELO) await", "while (voando.size >= tg._window()) await" },
        { "await tg.floodWait.run('upload.SaveFilePart', async () => {", "let t0; await tg.floodWait.run('upload.SaveFilePart', async () => { await tg._pace(bytes.length, !(conhecido && tamanho < 20971520)); if (cancelado) throw new Error('Upload cancelled'); t0 = Date.now();" },
        { "enviado += bytes.length;", "tg._adapt(Date.now() - t0); tg._quiet(bytes.length); enviado += bytes.length;" },
        { "for (let attempt = 0; attempt < 5; attempt++) {", "for (let attempt = 0; attempt < 30; attempt++) {" },
        { "if (attempt < 4) { await new Promise((r) => setTimeout(r, 500 * (attempt + 1))); continue; }", "if (attempt < 29) { await new Promise((r) => setTimeout(r, Math.min(5000, 500 * (attempt + 1)))); continue; }" },
    };
    const string ChunkMethod = "async _getChunk(part, offset, state) {";
    const string PoolMethod = @"_window() { return Math.floor(this._win || 8); }

  // More pieces in flight while they come back quickly, fewer when they crawl or fail. Never above 8: with 24 Telegram kept answering FloodWait.
  _adapt(ms) {
    let w = this._win || 8;
    const now = Date.now();
    if (ms >= 0 && ms < 900) w += 1 / w;
    else if ((ms < 0 || ms > 3000) && now - (this._winCut || 0) > 2000) { w *= ms < 0 ? 0.5 : 0.75; this._winCut = now; }
    this._win = Math.max(2, Math.min(8, w));
  }

  // Big files go at a steady speed just under what Telegram accepts; small ones are not held back.
  // 15 minutes of sending without a complaint: 0.1 MB/s faster, up to 2.8. A complaint: 0.2 slower, and for
  // 2 hours below the speed that got it. 3 complaints in an hour: no faster than 1.3 for an hour.
  // The more was sent lately, the less Telegram accepts: see _allowed.
  _speed() {
    if (this._sp) return this._sp;
    const s = this._sp = { rate: 1.5, top: 0, topUntil: 0, holdUntil: 0, hits: [], saved: 4194304, at: Date.now(), cut: 0, quiet: 0, line: Promise.resolve() };
    s.file = require('path').join(require('os').homedir(), 'Tele2Drive-Bar', 'speed.txt');
    try {
      const [rate, top, topUntil, holdUntil, hits] = require('fs').readFileSync(s.file, 'utf8').trim().split(',');
      if (!(rate >= 0.7 && rate <= 2.8)) return s;
      s.rate = Number(rate);
      const now = Date.now();
      if (top >= 0.7 && topUntil - now <= 7200000) { s.top = Number(top); s.topUntil = Number(topUntil); }
      if (holdUntil - now <= 3600000) s.holdUntil = Number(holdUntil);
      s.hits = (hits || '').split(';').map(Number).filter((h) => h && h <= now);
    } catch {}
    return s;
  }

  _setSpeed(rate) {
    const s = this._speed(), now = Date.now(), before = s.rate;
    let most = this._allowed();
    if (now < s.topUntil) most = Math.min(most, s.top);
    if (now < s.holdUntil) most = Math.min(most, 1.3);
    s.quiet = 0;
    s.rate = Math.round(Math.max(0.7, Math.min(most, rate)) * 10) / 10;
    if (s.rate !== before) this.log('Upload speed limit is now ' + s.rate + ' MB/s.');
    try { require('fs').writeFileSync(s.file, [s.rate, s.top, s.topUntil, s.holdUntil, s.hits.join(';')].join(',')); } catch {}
  }

  // Bytes sent per 10 minutes, kept for a day in sent.json.
  _count(bytes) {
    const fs = require('fs'), now = Date.now(), id = Math.floor(now / 600000);
    if (!this._sent) {
      const file = require('path').join(require('os').homedir(), 'Tele2Drive-Bar', 'sent.json');
      this._sent = { file, parts: {}, wrote: now };
      try { for (const [k, v] of Object.entries(JSON.parse(fs.readFileSync(file, 'utf8')))) if (k <= id && v > 0) this._sent.parts[k] = Number(v); } catch {}
    }
    const s = this._sent;
    for (const k of Object.keys(s.parts)) if (k <= id - 144) delete s.parts[k];
    if (!bytes) return s.parts;
    s.parts[id] = (s.parts[id] || 0) + bytes;
    if (now - s.wrote > 60000) { s.wrote = now; try { fs.writeFileSync(s.file, JSON.stringify(s.parts)); } catch {} }
    return s.parts;
  }

  // The fastest speed for the amount sent in the last 3 hours and the last day.
  _allowed() {
    const now = Date.now();
    if (this._most && now - this._most.at < 30000) return this._most.speed;
    const id = Math.floor(now / 600000);
    let recent = 0, day = 0;
    for (const [k, v] of Object.entries(this._count(0))) { day += v / 1073741824; if (k > id - 18) recent += v / 1073741824; }
    let speed = recent >= 9 ? 0.8 : recent >= 7 ? 1 : recent >= 4 ? 1.3 : 2.8;
    if (day >= 30) speed = Math.min(speed, day >= 50 ? 0.8 : 1);
    if ((this._most ? this._most.speed : 2.8) !== speed) this.log('Upload speed held to ' + speed + ' MB/s at most: ' + recent.toFixed(1) + ' GB in 3 hours, ' + day.toFixed(1) + ' GB in a day.');
    this._most = { at: now, speed };
    return speed;
  }

  // one piece at a time through here, so nothing leaves in a burst after a wait
  _pace(bytes, big) {
    const s = this._speed(), sleep = (ms) => new Promise((r) => setTimeout(r, ms));
    return s.line = s.line.then(async () => {
      for (;;) {
        const now = Date.now(), blocked = this.floodWait.blockedUntil - now;
        if (blocked > 0) { await sleep(Math.min(blocked, 1000)); s.saved = 0; s.at = Date.now(); continue; }
        const perMs = Math.min(s.rate, this._allowed()) * 1048.576;
        s.saved = Math.min(4194304, s.saved + (now - s.at) * perMs);
        s.at = now;
        if (!big || s.saved >= bytes) break;
        await sleep(Math.max(10, (bytes - s.saved) / perMs));
      }
      s.saved = Math.max(0, s.saved - bytes);
    });
  }

  _quiet(bytes) {
    const s = this._speed();
    this._count(bytes);
    s.quiet += bytes;
    if (s.quiet >= s.rate * 1048576 * 900) this._setSpeed(s.rate + 0.1);
  }

  _complaint(e) {
    const s = this._speed(), now = Date.now();
    if (require('./flood-wait').floodWaitSeconds(e)) {
      s.quiet = 0;
      if (now - s.cut > 30000) { // several pieces complain together: count once
        s.cut = now;
        const speed = Math.min(s.rate, this._allowed());
        s.top = Math.max(0.7, Math.round((speed - 0.1) * 10) / 10);
        s.topUntil = now + 7200000;
        s.hits = s.hits.filter((h) => now - h < 3600000).concat(now);
        if (s.hits.length >= 3) { s.holdUntil = now + 3600000; s.hits = []; }
        this._setSpeed(speed - 0.2);
      }
    }
    throw e;
  }

  async _mediaSender(dcId) {
    const client = this.client;
    const usual = () => client.getSender(dcId);
    if (dcId !== client.session.dcId) return usual();
    let pool = this._pool;
    if (!pool || pool.client !== client) pool = this._pool = { client, next: 0, extra: [], idle: null };
    clearTimeout(pool.idle);
    pool.idle = setTimeout(() => {
      for (const x of pool.extra.splice(0)) if (x) x.sender.disconnect().catch(() => {});
    }, 60000);
    const i = pool.next++ % CONNECTIONS;
    if (i === 0) return usual();
    let x = pool.extra[i - 1];
    if (!x) {
      const sender = client._createExportedSender(dcId);
      const made = x = pool.extra[i - 1] = { sender, ready: false };
      client._connectSender(sender, dcId).then(() => { made.ready = true; }).catch(() => {});
    }
    return x.ready && x.sender.isConnected() ? x.sender : usual();
  }

  ";

    public static readonly string Asar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Programs\Tele2Drive Public\resources\app.asar");
    static readonly string Backup = Path.Combine(Uploader.Home, "app.asar.original");

    static Dictionary<string, object> Dict(object o) { return (Dictionary<string, object>)o; }

    static Dictionary<string, object> Entry(Dictionary<string, object> header, params string[] path)
    {
        Dictionary<string, object> node = header;
        foreach (string part in path) node = Dict(Dict(node["files"])[part]);
        return node;
    }

    static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

    static byte[] Slice(byte[] data, Dictionary<string, object> entry)
    {
        byte[] part = new byte[Convert.ToInt32(entry["size"])];
        Array.Copy(data, Convert.ToInt64(entry["offset"]), part, 0, part.Length);
        return part;
    }

    // Appends the new file at the end of the archive and points its entry there.
    static void Replace(MemoryStream data, Dictionary<string, object> entry, byte[] body)
    {
        entry["offset"] = data.Length.ToString();
        entry["size"] = body.Length;
        if (entry.ContainsKey("integrity"))
        {
            Dictionary<string, object> check = Dict(entry["integrity"]);
            int size = check.ContainsKey("blockSize") ? Convert.ToInt32(check["blockSize"]) : 4 * 1024 * 1024;
            using (SHA256 sha = SHA256.Create())
            {
                check["hash"] = Hex(sha.ComputeHash(body));
                List<string> blocks = new List<string>();
                for (int i = 0; i < body.Length; i += size)
                    blocks.Add(Hex(sha.ComputeHash(body, i, Math.Min(size, body.Length - i))));
                check["blocks"] = blocks;
            }
        }
        data.Position = data.Length;
        data.Write(body, 0, body.Length);
    }

    // Returns a short message; throws if this Tele2Drive version looks different.
    public static string Patch(string asar, string backup)
    {
        byte[] raw = File.ReadAllBytes(asar);
        int headerSize = BitConverter.ToInt32(raw, 4), jsonLength = BitConverter.ToInt32(raw, 12);
        JavaScriptSerializer json = new JavaScriptSerializer();
        json.MaxJsonLength = int.MaxValue;
        json.RecursionLimit = 500;
        Dictionary<string, object> header = Dict(json.DeserializeObject(Encoding.UTF8.GetString(raw, 16, jsonLength)));
        byte[] old = new byte[raw.Length - 8 - headerSize];
        Array.Copy(raw, 8 + headerSize, old, 0, old.Length);

        Dictionary<string, object> main = Entry(header, "main.js"), webdav = Entry(header, "src", "webdav.js");
        Dictionary<string, object> folders = Entry(header, "src", "pastas.js"), telegram = Entry(header, "src", "telegram.js"), index = Entry(header, "src", "index-store.js");
        string mainText = Encoding.UTF8.GetString(Slice(old, main)), webdavText = Encoding.UTF8.GetString(Slice(old, webdav));
        string foldersText = Encoding.UTF8.GetString(Slice(old, folders)), telegramText = Encoding.UTF8.GetString(Slice(old, telegram)), indexText = Encoding.UTF8.GetString(Slice(old, index));
        bool bar = !mainText.Contains(Mark), parts = !foldersText.Contains(PartFixed), exists = !telegramText.Contains(ExistsFixed);
        bool speed = !telegramText.Contains("_mediaSender"), opener = !mainText.Contains(OpenMark), save = !indexText.Contains("i >= 20"), share = !mainText.Contains(ShareMark);
        if (!bar && !parts && !exists && !speed && !opener && !save && !share) return "Tele2Drive was already prepared.";
        if ((bar && (!mainText.Contains("let engine") || !mainText.Contains("const dataDir") || !webdavText.Contains(Line)))
            || (opener && !mainText.Contains(SpawnLine))
            || (save && !indexText.Contains(SaveLine))
            || (parts && !foldersText.Contains(PartCheck)) || (exists && !telegramText.Contains(ExistsCheck))
            || (speed && !(telegramText.Contains(SendLine) && telegramText.Contains(UpCount) && telegramText.Contains(ChunkMethod))))
            throw new InvalidOperationException("This Tele2Drive version looks different (the guide uses 0.11.3). Nothing was changed.");

        if (bar) File.Copy(asar, backup, true); // otherwise the backup we already have is the original
        MemoryStream data = new MemoryStream();
        data.Write(old, 0, old.Length);
        if (bar || opener || share)
            Replace(data, main, Encoding.UTF8.GetBytes(mainText + ((bar ? Snippet : "") + (opener ? Opener : "") + (share ? Sharer : "")).Replace("\r\n", "\n")));
        if (bar) Replace(data, webdav, Encoding.UTF8.GetBytes(webdavText.Replace(Line, Line + " t.path = node.path;")));
        if (parts) Replace(data, folders, Encoding.UTF8.GetBytes(foldersText.Replace(PartCheck, PartFixed)));
        if (save) Replace(data, index, Encoding.UTF8.GetBytes(indexText.Replace(SaveLine, SaveFixed.Replace("\r\n", "\n"))));
        if (exists || speed)
        {
            if (exists) telegramText = telegramText.Replace(ExistsCheck, ExistsFixed);
            if (speed)
            {
                // uploads only: several connections for downloads are not proven faster, so they stay as they were
                telegramText = telegramText.Replace(SendLine, SendNew).Replace(UpCount, UpCountNew)
                    .Replace(ChunkMethod, PoolMethod.Replace("\r\n", "\n") + ChunkMethod);
                for (int i = 0; i < Sturdy.GetLength(0); i++)
                {
                    if (!telegramText.Contains(Sturdy[i, 0]))
                        throw new InvalidOperationException("This Tele2Drive version looks different (the guide uses 0.11.3). Nothing was changed.");
                    telegramText = telegramText.Replace(Sturdy[i, 0], Sturdy[i, 1]);
                }
            }
            Replace(data, telegram, Encoding.UTF8.GetBytes(telegramText));
        }

        byte[] text = Encoding.UTF8.GetBytes(json.Serialize(header));
        int padding = (4 - text.Length % 4) % 4, payload = 4 + text.Length + padding;
        string temp = asar + ".new";
        using (BinaryWriter w = new BinaryWriter(File.Create(temp)))
        {
            w.Write(4); w.Write(payload + 4); w.Write(payload); w.Write(text.Length);
            w.Write(text);
            w.Write(new byte[padding]);
            w.Write(data.ToArray());
        }
        File.Delete(asar);
        File.Move(temp, asar);
        return "Tele2Drive prepared.";
    }

    static string Link(Environment.SpecialFolder folder, string name)
    {
        return Path.Combine(Environment.GetFolderPath(folder), name + ".lnk");
    }

    static void Shortcut(string path, string arguments)
    {
        Type type = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(type);
        object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        Type l = link.GetType();
        l.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Application.ExecutablePath });
        l.InvokeMember("Arguments", BindingFlags.SetProperty, null, link, new object[] { arguments });
        l.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Uploader.Home });
        l.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
    }

    // Tele2Drive usually sits hidden near the clock, so offer to close it instead of only asking the user to.
    static bool AppOpen()
    {
        if (Process.GetProcessesByName("Tele2Drive Public").Length == 0) return false;
        if (MessageBox.Show("Tele2Drive is running (icon near the clock). Close it now and carry on?\n\nAnything uploading will start again later.",
            "Telegram drive", MessageBoxButtons.YesNo) != DialogResult.Yes) return true;
        ProcessStartInfo kill = new ProcessStartInfo("taskkill", "/F /T /IM \"Tele2Drive Public.exe\"");
        kill.CreateNoWindow = true;
        kill.UseShellExecute = false;
        using (Process p = Process.Start(kill)) p.WaitForExit();
        System.Threading.Thread.Sleep(3000); // let it let go of its files
        if (Process.GetProcessesByName("Tele2Drive Public").Length == 0) return false;
        MessageBox.Show("Could not close Tele2Drive. Quit it from its icon near the clock, then run this again.", "Telegram drive");
        return true;
    }

    // false = Tele2Drive is installed but our change is gone
    public static bool StillPrepared()
    {
        return !File.Exists(Asar) || Encoding.ASCII.GetString(File.ReadAllBytes(Asar)).Contains(Mark);
    }

    // true = the argument was a setup command and has been handled
    public static bool Handle(string[] args)
    {
        if (args.Length == 0 || (args[0] != "--setup" && args[0] != "--uninstall")) return false;
        string startup = Link(Environment.SpecialFolder.Startup, "Tele2Drive progress bar");
        string sendTo = Link(Environment.SpecialFolder.SendTo, "Telegram drive (auto-retry)");
        try
        {
            if (!File.Exists(Asar))
            {
                MessageBox.Show("Install Tele2Drive first (choose \"Only for me\"), then run this again.", "Telegram drive");
                return true;
            }
            if (AppOpen())
            {
                if (args[0] == "--setup") Process.Start(Application.ExecutablePath); // keep the bar running
                return true;
            }
            if (args[0] == "--setup")
            {
                // an older version of this kit: start again from the untouched app, so that changed parts are replaced too
                if (File.Exists(Backup) && StillPrepared()) File.Copy(Backup, Asar, true);
                string done = Patch(Asar, Backup);
                Process.Start(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Asar)), "Tele2Drive Public.exe"));
                Process.Start(Application.ExecutablePath);
                try
                {
                    Shortcut(startup, "");
                    Shortcut(sendTo, "--send");
                    done += "\n\nThe progress bar now starts with Windows.\nRight-click any file > Send to > Telegram drive (auto-retry).";
                }
                catch (Exception) { done += "\n\nThe progress bar opens with Tele2Drive, but Windows would not create the shortcuts."; }
                MessageBox.Show(done, "Telegram drive");
            }
            else
            {
                // after an app update the saved copy is an older version, so only put it back over our own change
                if (File.Exists(Backup) && StillPrepared()) File.Copy(Backup, Asar, true);
                File.Delete(startup);
                File.Delete(sendTo);
                MessageBox.Show("Removed. Tele2Drive is back to how it was.", "Telegram drive");
            }
        }
        catch (Exception e) { MessageBox.Show("Setup did not finish: " + e.Message, "Telegram drive"); }
        return true;
    }
}

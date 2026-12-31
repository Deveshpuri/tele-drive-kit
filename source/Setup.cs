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

    static readonly string Asar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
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
        string mainText = Encoding.UTF8.GetString(Slice(old, main)), webdavText = Encoding.UTF8.GetString(Slice(old, webdav));
        if (mainText.Contains(Mark)) return "Tele2Drive was already prepared.";
        if (!mainText.Contains("let engine") || !mainText.Contains("const dataDir") || !webdavText.Contains(Line))
            throw new InvalidOperationException("This Tele2Drive version looks different (the guide uses 0.11.3). Nothing was changed.");

        File.Copy(asar, backup, true);
        MemoryStream data = new MemoryStream();
        data.Write(old, 0, old.Length);
        Replace(data, main, Encoding.UTF8.GetBytes(mainText + Snippet.Replace("\r\n", "\n")));
        Replace(data, webdav, Encoding.UTF8.GetBytes(webdavText.Replace(Line, Line + " t.path = node.path;")));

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

    static bool AppOpen()
    {
        if (Process.GetProcessesByName("Tele2Drive Public").Length == 0) return false;
        MessageBox.Show("Quit Tele2Drive first (right-click its icon near the clock), then run this again.", "Telegram drive");
        return true;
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
            if (AppOpen()) return true;
            if (args[0] == "--setup")
            {
                string done = Patch(Asar, Backup);
                Shortcut(startup, "");
                Shortcut(sendTo, "--send");
                Process.Start(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Asar)), "Tele2Drive Public.exe"));
                Process.Start(Application.ExecutablePath);
                MessageBox.Show(done + "\n\nThe progress bar now starts with Windows.\nRight-click any file > Send to > Telegram drive (auto-retry).", "Telegram drive");
            }
            else
            {
                if (File.Exists(Backup)) File.Copy(Backup, Asar, true);
                File.Delete(startup);
                File.Delete(sendTo);
                MessageBox.Show("Removed. Tele2Drive is back to how it was.\nClose the progress bar from its icon near the clock.", "Telegram drive");
            }
        }
        catch (Exception e) { MessageBox.Show("Setup did not finish: " + e.Message, "Telegram drive"); }
        return true;
    }
}

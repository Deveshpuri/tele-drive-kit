// The Share window: connect one person and choose which drive folders they can see.
// It never talks to Telegram itself: it leaves requests for share.js inside Tele2Drive and shows its status file.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public class ShareLink
{
    public static readonly string DefaultData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"tele2drive-public\dados");
    readonly string data;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly HashSet<string> asked = new HashSet<string>();
    bool asking;

    public ShareLink(string dataFolder) { data = dataFolder; }

    public void Send(Dictionary<string, object> request)
    {
        string inbox = Path.Combine(data, "share-requests");
        Directory.CreateDirectory(inbox);
        string name = Path.Combine(inbox, DateTime.UtcNow.Ticks.ToString("D20") + Guid.NewGuid().ToString("N"));
        File.WriteAllText(name + ".tmp", json.Serialize(request), new UTF8Encoding(false));
        File.Move(name + ".tmp", name + ".req");
    }

    public static Dictionary<string, object> Request(string cmd, params object[] rest)
    {
        Dictionary<string, object> r = new Dictionary<string, object>();
        r["cmd"] = cmd;
        for (int i = 0; i + 1 < rest.Length; i += 2) r[(string)rest[i]] = rest[i + 1];
        return r;
    }

    public string RawStatus()
    {
        try
        {
            using (FileStream f = new FileStream(Path.Combine(data, "share-status.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader r = new StreamReader(f, Encoding.UTF8)) return r.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    // null = nothing readable (yet, or the file is being written right now)
    public Dictionary<string, object> Parse(string raw)
    {
        try { return raw == "" ? null : json.DeserializeObject(raw) as Dictionary<string, object>; }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    // A new folder stays private unless the answer is a clear yes.
    public void AskAboutNewFolders()
    {
        if (asking) return;
        Dictionary<string, object> s = Parse(RawStatus());
        if (s == null) return;
        Dictionary<string, object> user = s["user"] as Dictionary<string, object>;
        if (user == null) return;
        foreach (object o in (object[])s["folders"])
        {
            Dictionary<string, object> f = (Dictionary<string, object>)o;
            string id = Convert.ToString(f["id"]);
            if (Convert.ToString(f["state"]) != "ask" || !asked.Add(id)) continue;
            asking = true;
            try
            {
                using (Form front = new Form()) // only there to keep the question in front
                {
                    front.TopMost = true;
                    DialogResult answer = MessageBox.Show(front, "New folder: \"" + f["name"] + "\"\n\nShare it with " + user["name"] + " (" + user["username"] + ")?\n\n"
                        + "They will be able to see and download everything in it, also files added later. No keeps it private.",
                        "Telegram drive: share", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                    Dictionary<string, object> choice = new Dictionary<string, object>();
                    choice[id] = answer == DialogResult.Yes;
                    Send(Request("set", "folders", choice));
                }
            }
            finally { asking = false; }
            return;
        }
    }
}

public class ShareForm : Form
{
    readonly ShareLink link;
    readonly TextBox name = new TextBox();
    readonly Button find = new Button(), connect = new Button(), disconnect = new Button(), apply = new Button(), copy = new Button(), resume = new Button();
    readonly Label who = new Label(), info = new Label();
    readonly ListView list = new ListView();
    readonly CheckBox ask = new CheckBox();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    string last = null, foundId = "", tickedFor = "";
    readonly Dictionary<string, bool> shown = new Dictionary<string, bool>();
    bool filling, edited, offer; // offer: just connected, everything is ticked but not saved yet

    public ShareForm(string dataFolder)
    {
        link = new ShareLink(dataFolder);
        Text = "Share drive folders";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(560, 560);
        MinimumSize = new Size(560, 480);
        StartPosition = FormStartPosition.CenterScreen;

        Place(who, 16, 14, 528, 24); who.Font = new Font(Font, FontStyle.Bold);
        Place(name, 16, 46, 250, 27);
        Place(find, 276, 45, 90, 30); find.Text = "Look up";
        Place(connect, 376, 45, 168, 30);
        Place(disconnect, 376, 45, 168, 30); disconnect.Text = "Remove from all";
        Place(list, 16, 88, 528, 330);
        list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        list.View = System.Windows.Forms.View.Details; list.CheckBoxes = true; list.FullRowSelect = true; list.HideSelection = false; list.ShowItemToolTips = true;
        list.Columns.Add("Folder", 270); list.Columns.Add("Status", 230);
        Place(ask, 16, 428, 528, 26); ask.Text = "Ask me before sharing a new folder (off = shared automatically)";
        Place(info, 16, 458, 528, 44);
        Place(apply, 16, 512, 190, 32); apply.Text = "Save folder choices";
        Place(copy, 216, 512, 160, 32); copy.Text = "Copy invite link";
        Place(resume, 386, 512, 158, 32); resume.Text = "Start adding again";
        foreach (Control c in new Control[] { ask, info, apply, copy, resume }) c.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

        find.Click += delegate { Do(ShareLink.Request("find", "username", name.Text)); };
        connect.Click += delegate { edited = offer = false; tickedFor = ""; Do(ShareLink.Request("connect", "id", foundId)); };
        disconnect.Click += delegate
        {
            if (Sure("Remove this person from every shared folder and stop sharing new ones?\n\nFiles they already downloaded stay with them."))
                Do(ShareLink.Request("disconnect"));
        };
        apply.Click += delegate { Apply(); };
        copy.Click += delegate
        {
            string url = list.SelectedItems.Count == 1 ? (string)list.SelectedItems[0].Tag : "";
            if (url != "") Clipboard.SetText(url);
        };
        resume.Click += delegate
        {
            if (Sure("Telegram asked to stop adding people. Trying again too early can get your number limited.\n\nWaiting at least a day is safer. Start again now?"))
                Do(ShareLink.Request("resume"));
        };
        list.SelectedIndexChanged += delegate { copy.Enabled = list.SelectedItems.Count == 1 && (string)list.SelectedItems[0].Tag != ""; };
        // Windows also reports ticks while the window opens, so compare with the saved choices afterwards
        list.ItemChecked += delegate { if (!filling && IsHandleCreated) BeginInvoke(new MethodInvoker(Compare)); };
        ask.CheckedChanged += delegate
        {
            if (filling) return;
            if (!ask.Checked && !Sure("Every new folder on the drive will be shared automatically, private ones too. Turn asking off?"))
            {
                filling = true; ask.Checked = true; filling = false;
                return;
            }
            Do(ShareLink.Request("ask", "value", ask.Checked));
        };
        timer.Interval = 700;
        timer.Tick += delegate { Fill(); };
        Fill();
        timer.Start();
        FormClosed += delegate { timer.Dispose(); };
    }

    void Place(Control c, int x, int y, int w, int h) { c.SetBounds(x, y, w, h); Controls.Add(c); }

    bool Sure(string question)
    {
        return MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    void Do(Dictionary<string, object> request)
    {
        try { link.Send(request); info.Text = "Working..."; last = null; }
        catch (IOException e) { info.Text = "Could not send the request: " + e.Message; }
    }

    void Compare()
    {
        edited = offer;
        foreach (ListViewItem i in list.Items) if (shown[i.Name] != i.Checked) edited = true;
        apply.Enabled = list.Enabled && edited;
    }

    void Apply()
    {
        Dictionary<string, object> folders = new Dictionary<string, object>();
        int yes = 0;
        foreach (ListViewItem i in list.Items) { folders[i.Name] = i.Checked; if (i.Checked) yes++; }
        if (!Sure("Share " + yes + " of " + list.Items.Count + " folders?\n\nThis person can see and download everything in the ticked folders, also files added later. Unticked folders are private.")) return;
        edited = offer = false;
        apply.Enabled = false;
        Do(ShareLink.Request("set", "folders", folders));
    }

    static string Words(string state, string why)
    {
        switch (state)
        {
            case "added": return "Shared";
            case "waiting": return "Waiting to be added";
            case "ask": return "New: not decided";
            case "link": return "Send them the invite link";
            case "removing": return why == "" ? "Removing" : why;
            case "failed": return "Failed: " + why;
            default: return "Private";
        }
    }

    void Fill()
    {
        string raw = link.RawStatus();
        if (raw == last) return;
        Dictionary<string, object> s = link.Parse(raw);
        if (s == null)
        {
            who.Text = "Open Tele2Drive and sign in first";
            foreach (Control c in new Control[] { name, find, connect, disconnect, apply, copy, resume, ask }) c.Enabled = false;
            connect.Visible = false;
            return; // not remembered: it may only be half written
        }
        last = raw;
        filling = true;
        try
        {
            Dictionary<string, object> user = s["user"] as Dictionary<string, object>, found = s["found"] as Dictionary<string, object>;
            bool leaving = (bool)s["leaving"];
            string paused = Convert.ToString(s["paused"]), notice = Convert.ToString(s["notice"]);
            who.Text = user != null ? (leaving ? "Removing " : "Sharing with ") + user["name"] + " (" + user["username"] + ")" : "Nobody is connected. Type a Telegram @username or phone number with + code:";
            name.Enabled = find.Enabled = true;
            name.Visible = find.Visible = user == null;
            disconnect.Visible = user != null; disconnect.Enabled = !leaving;
            foundId = found == null ? "" : Convert.ToString(found["id"]);
            connect.Visible = user == null; connect.Enabled = found != null;
            connect.Text = found == null ? "Connect" : "Connect " + found["name"];
            ask.Enabled = user != null && !leaving; ask.Checked = (bool)s["askNew"];
            resume.Visible = paused != ""; resume.Enabled = true;

            object[] folders = (object[])s["folders"];
            string person = user == null ? "" : Convert.ToString(user["username"]);
            // right after connecting nothing is decided: offer every folder ticked, but share only on Save
            bool fresh = person != "" && Array.TrueForAll(folders, delegate(object o) { return Convert.ToString(((Dictionary<string, object>)o)["state"]) == "private"; }) && tickedFor != person;
            if (person == "") tickedFor = "";
            Dictionary<string, bool> mine = new Dictionary<string, bool>();
            if (edited) foreach (ListViewItem i in list.Items) mine[i.Name] = i.Checked;
            string selected = list.SelectedItems.Count == 1 ? list.SelectedItems[0].Name : "";
            int top = list.TopItem == null ? 0 : list.TopItem.Index;
            list.BeginUpdate();
            list.Items.Clear();
            shown.Clear();
            foreach (object o in folders)
            {
                Dictionary<string, object> f = (Dictionary<string, object>)o;
                string id = Convert.ToString(f["id"]), state = Convert.ToString(f["state"]), why = Convert.ToString(f["why"]);
                ListViewItem i = new ListViewItem(Convert.ToString(f["name"]));
                i.Name = id;
                i.Tag = Convert.ToString(f["link"]);
                i.ToolTipText = why;
                i.SubItems.Add(user == null ? "" : Words(state, why));
                shown[id] = user != null && (state == "added" || state == "waiting" || state == "link" || state == "failed");
                bool tick;
                i.Checked = mine.TryGetValue(id, out tick) ? tick : fresh || shown[id];
                list.Items.Add(i);
                if (id == selected) i.Selected = true;
            }
            list.EndUpdate();
            if (top > 0 && top < list.Items.Count) list.TopItem = list.Items[top];
            if (fresh) { tickedFor = person; edited = offer = true; }
            if (person == "") edited = offer = false;
            list.Enabled = user != null && !leaving;
            apply.Enabled = list.Enabled && edited;
            copy.Enabled = list.SelectedItems.Count == 1 && (string)list.SelectedItems[0].Tag != "";

            long next = Convert.ToInt64(s["nextAdd"]);
            if (paused != "") info.Text = "Stopped: Telegram said \"" + paused + "\". Nobody is added until you start again.";
            else if (notice != "") info.Text = notice;
            else if (found != null) info.Text = "Found " + found["name"] + " (" + found["username"] + "). Check that this is the right person" + ((bool)found["contact"] ? "." : "; you are not saved as contacts of each other, so adding may need an invite link.");
            else if (next > 0) info.Text = "Added slowly to protect your number, at most 8 folders a day. Next: about " + new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(next).ToLocalTime().ToString("d MMM, h:mm tt", System.Globalization.CultureInfo.InvariantCulture) + ".";
            else if (user != null && edited) info.Text = "Untick anything that should stay private, then save. Nothing new is shared until you do.";
            else info.Text = "People you share with can view and download, not upload or delete.";
        }
        finally { filling = false; }
    }
}

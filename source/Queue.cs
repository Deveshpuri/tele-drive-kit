// Auto-retry queue: remembers where each file came from and keeps sending it until
// Tele2Drive's own file list shows it on the drive with the right size.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

public class Job
{
    public string Src, Rel; // Rel is the path on the drive, e.g. "folder 1/photo.jpg"
    public long Size;
    public int Tries;
    public long Sent; // when it first showed up on the drive (ticks); 0 = still to be sent
}

public class Uploader
{
    public const string Drive = "T:\\";
    public static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"tele2drive-public\dados");
    static readonly string AppExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Tele2Drive Public\Tele2Drive Public.exe");
    static readonly string QueueFile = Path.Combine(Home, "queue.json"), Inbox = Path.Combine(Home, "inbox"), LogFile = Path.Combine(Home, "retry.log");

    readonly object gate = new object();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    List<Job> jobs = new List<Job>();
    string status = "";
    volatile bool clear;
    DateTime startedApp = DateTime.MinValue;

    // ---- called by the window ----
    public int Count { get { lock (gate) return jobs.FindAll(delegate(Job j) { return j.Sent == 0; }).Count; } }
    public string Status { get { lock (gate) return status; } }
    public string NextFolder
    {
        get
        {
            lock (gate)
            {
                Job next = jobs.Find(delegate(Job j) { return j.Sent == 0; });
                if (next == null) return "";
                int slash = next.Rel.LastIndexOf('/');
                return slash < 0 ? "Tele2Drive" : next.Rel.Substring(0, slash);
            }
        }
    }
    public void Clear() { clear = true; }

    // Writes a request for the running bar; safe to call from a second copy of the program.
    public static void Request(string destFolder, IEnumerable<string> sources)
    {
        Directory.CreateDirectory(Inbox);
        List<string> lines = new List<string>();
        lines.Add(destFolder);
        lines.AddRange(sources);
        string name = Path.Combine(Inbox, Guid.NewGuid().ToString("N"));
        File.WriteAllLines(name + ".tmp", lines.ToArray(), Encoding.UTF8);
        File.Move(name + ".tmp", name + ".req");
    }

    public void Start()
    {
        Load();
        Thread t = new Thread(Loop);
        t.IsBackground = true;
        t.Start();
    }

    // ---- worker ----
    static void Log(string text)
    {
        try { File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine, Encoding.UTF8); }
        catch (IOException) { }
    }

    void Say(string text) { lock (gate) status = text; }

    void Load()
    {
        if (!File.Exists(QueueFile)) return;
        try { jobs = json.Deserialize<List<Job>>(File.ReadAllText(QueueFile, Encoding.UTF8)) ?? new List<Job>(); }
        catch (Exception e) { Log("could not read the queue: " + e.Message); }
    }

    void Save()
    {
        string text;
        lock (gate) text = json.Serialize(jobs);
        string tmp = QueueFile + ".tmp";
        File.WriteAllText(tmp, text, Encoding.UTF8);
        if (File.Exists(QueueFile)) File.Replace(tmp, QueueFile, null); else File.Move(tmp, QueueFile);
    }

    // Size of a file in Tele2Drive's saved file list, or -1. A file is listed only after it is fully sent.
    long SentSize(string rel)
    {
        try
        {
            string text;
            using (FileStream f = new FileStream(Path.Combine(Data, "indice.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader r = new StreamReader(f, Encoding.UTF8)) text = r.ReadToEnd();
            JavaScriptSerializer big = new JavaScriptSerializer();
            big.MaxJsonLength = int.MaxValue;
            Dictionary<string, object> root = (Dictionary<string, object>)big.DeserializeObject(text);
            foreach (object o in (object[])root["nodes"])
            {
                Dictionary<string, object> n = (Dictionary<string, object>)o;
                if (Convert.ToString(n["type"]) == "file" && string.Equals(Convert.ToString(n["path"]), "/" + rel, StringComparison.OrdinalIgnoreCase))
                    return Convert.ToInt64(n["size"]);
            }
        }
        catch (Exception e) { Log("could not read the drive's file list: " + e.Message); }
        return -1;
    }

    static bool Transferring(string fileName)
    {
        try
        {
            string text;
            using (FileStream f = new FileStream(Path.Combine(Data, "transfers.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader r = new StreamReader(f, Encoding.UTF8)) text = r.ReadToEnd();
            object[] list = new JavaScriptSerializer().DeserializeObject(text) as object[];
            if (list == null) return false;
            foreach (object o in list)
            {
                Dictionary<string, object> t = (Dictionary<string, object>)o;
                string type = Convert.ToString(t["type"]);
                if ((type == "enviando" || type == "recebendo") && Convert.ToString(t["name"]) == fileName) return true;
            }
        }
        catch (Exception) { }
        return false;
    }

    static bool AppRunning()
    {
        Process[] found = Process.GetProcessesByName("Tele2Drive Public");
        foreach (Process p in found) p.Dispose();
        return found.Length > 0;
    }

    static bool Online()
    {
        try
        {
            using (TcpClient c = new TcpClient())
            {
                IAsyncResult a = c.BeginConnect("149.154.167.50", 443, null, null); // a Telegram server
                if (!a.AsyncWaitHandle.WaitOne(5000)) return false;
                c.EndConnect(a);
                return true;
            }
        }
        catch (SocketException) { return false; }
    }

    void TakeRequests()
    {
        if (!Directory.Exists(Inbox)) return;
        foreach (string file in Directory.GetFiles(Inbox, "*.req"))
        {
            string[] lines = File.ReadAllLines(file, Encoding.UTF8);
            for (int i = 1; i < lines.Length; i++)
            {
                try { Add(lines[i], lines[0]); }
                catch (Exception e) { Log("could not queue " + lines[i] + ": " + e.Message); }
            }
            Save();
            File.Delete(file);
        }
    }

    void Add(string source, string destFolder)
    {
        source = source.TrimEnd('\\');
        if (source.StartsWith(Drive, StringComparison.OrdinalIgnoreCase)) { Log("already on the drive: " + source); return; }
        string name = Path.GetFileName(source);
        // accept "folder", "T:\folder" or "T:/folder"
        if (destFolder.StartsWith(Drive.Substring(0, 2), StringComparison.OrdinalIgnoreCase)) destFolder = destFolder.Substring(2);
        string under = destFolder.Trim('/', '\\').Replace('\\', '/');
        string prefix = under == "" ? "" : under + "/";
        if (Directory.Exists(source))
        {
            foreach (string f in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                AddFile(f, prefix + name + "/" + f.Substring(source.Length + 1).Replace('\\', '/'));
        }
        else if (File.Exists(source)) AddFile(source, prefix + name);
    }

    void AddFile(string source, string rel)
    {
        long size = new FileInfo(source).Length;
        // never replace a different file that is already there: add a number instead
        string free = rel;
        for (int n = 2; ; n++)
        {
            long have = SentSize(free);
            if (have == size) { Log("already on the drive, skipped: " + free); return; }
            bool queued;
            lock (gate) queued = jobs.Exists(delegate(Job j) { return string.Equals(j.Rel, free, StringComparison.OrdinalIgnoreCase); });
            if (have < 0 && !queued) break;
            string ext = Path.GetExtension(rel);
            free = rel.Substring(0, rel.Length - ext.Length) + " (" + n + ")" + ext;
        }
        Job job = new Job();
        job.Src = source; job.Rel = free; job.Size = size;
        lock (gate) jobs.Add(job);
        Log("queued: " + source + " -> " + free);
    }

    void Finish(Job job, string text)
    {
        lock (gate) jobs.Remove(job);
        Save();
        Log(text + ": " + job.Rel);
    }

    // Seen on the drive: keep it a few minutes more, in case the app's own checks drop it again.
    const int RecheckMinutes = 7;

    void Sent(Job job)
    {
        job.Sent = DateTime.Now.Ticks;
        Save();
        Log("sent: " + job.Rel);
    }

    void Recheck()
    {
        List<Job> due;
        lock (gate) due = jobs.FindAll(delegate(Job j) { return j.Sent != 0 && DateTime.Now.Ticks - j.Sent > TimeSpan.FromMinutes(RecheckMinutes).Ticks; });
        foreach (Job job in due)
        {
            long have = SentSize(job.Rel);
            if (have != job.Size) { Thread.Sleep(5000); have = SentSize(job.Rel); }
            if (have == job.Size) Finish(job, "confirmed");
            else
            {
                job.Sent = 0; job.Tries = 0;
                Save();
                Log("no longer in the drive's list, will send again: " + job.Rel);
            }
        }
    }

    // Waits, but keeps taking new requests and listening for "clear".
    void Pause(int seconds, string why)
    {
        for (int s = seconds; s > 0 && !clear; s--)
        {
            Say(why + "  (next try in " + s + " s)");
            TakeRequests();
            Thread.Sleep(1000);
        }
    }

    void Loop()
    {
        while (true)
        {
            try { Step(); }
            catch (Exception e) { Log("problem: " + e.Message); Thread.Sleep(5000); }
        }
    }

    void Step()
    {
        if (clear) { lock (gate) jobs.Clear(); Save(); clear = false; Log("queue cleared"); }
        TakeRequests();
        Recheck();
        Job job;
        lock (gate) job = jobs.Find(delegate(Job j) { return j.Sent == 0; });
        if (job == null) { Say(""); Thread.Sleep(1000); return; }

        if (SentSize(job.Rel) == job.Size) { Sent(job); return; }
        if (!File.Exists(job.Src)) { Finish(job, "GIVEN UP, the original is no longer on the PC (" + job.Src + ")"); return; }
        if (!Online()) { Pause(15, "Waiting for internet"); return; }
        if (!AppRunning())
        {
            if ((DateTime.Now - startedApp).TotalSeconds > 90 && File.Exists(AppExe))
            {
                Process.Start(AppExe);
                startedApp = DateTime.Now;
                Log("started Tele2Drive");
            }
            Pause(10, "Starting Tele2Drive");
            return;
        }
        if (!Directory.Exists(Drive)) { Pause(10, "Waiting for drive T:"); return; }

        job.Tries++;
        Save();
        Say("Sending, try " + job.Tries);
        Log("sending (try " + job.Tries + "): " + job.Rel);
        string target = Drive + job.Rel.Replace('/', '\\');
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(job.Src, target, true);
        }
        catch (Exception e) { Log("copy stopped: " + e.Message); }

        // a finished copy is not proof: wait for the file to appear in the drive's list
        string fileName = Path.GetFileName(target);
        int quiet = 0;
        while (quiet < 20 && !clear)
        {
            if (SentSize(job.Rel) == job.Size) { Sent(job); return; }
            if (!AppRunning()) break;
            quiet = Transferring(fileName) ? 0 : quiet + 2;
            Thread.Sleep(2000);
        }
        int[] waits = { 15, 30, 60, 120, 300 };
        Log("not on the drive yet, will try again: " + job.Rel);
        Pause(waits[Math.Min(job.Tries, waits.Length) - 1], "Upload did not finish, try " + job.Tries);
    }
}

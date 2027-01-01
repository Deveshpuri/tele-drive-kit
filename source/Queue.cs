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
        LoadPace();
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
        long size;
        return SentSizes().TryGetValue("/" + rel, out size) ? size : -1;
    }

    Dictionary<string, long> SentSizes()
    {
        Dictionary<string, long> sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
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
                if (Convert.ToString(n["type"]) == "file") sizes[Convert.ToString(n["path"])] = Convert.ToInt64(n["size"]);
            }
        }
        catch (Exception e) { Log("could not read the drive's file list: " + e.Message); }
        return sizes;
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

    // ---- going easy on Telegram, so the account is not limited ----
    const long SmallFile = 20L * 1024 * 1024;
    const int SideBySide = 2;   // Tele2Drive itself never sends more than 2 at a time
    DateTime oneByOneUntil = DateTime.MinValue;

    // Fast minute (24 to 27 files sent): 2 to 4 files one by one, a 19 to 25 second wait, then normal speed again.
    static readonly Random random = new Random();
    readonly List<DateTime> sentTimes = new List<DateTime>();
    int fastLimit = random.Next(24, 28), slowLeft;
    bool restDue;
    // Also a 1 to 10 second pause after every 10 to 20 files.
    int pauseAfter = random.Next(10, 21), sincePause;

    // Telegram asked to slow down: for 15 minutes one file at a time, with a 4 to 10 second pause after every 4 to 7.
    // Asked again within those 15 minutes: a 10 minute break first.
    const int GentleMinutes = 15;
    DateTime gentleUntil = DateTime.MinValue;
    bool Gentle { get { return DateTime.Now < gentleUntil; } }

    // Kept in a file, so a restart of the laptop or the bar does not forget a slow-down.
    // The times are compared with the clock: a short gap carries on slowly, a long one starts fresh.
    static string PaceFile = Path.Combine(Home, "pace.txt");
    DateTime stopUntil = DateTime.MinValue, lastSent = DateTime.MinValue;

    void SavePace()
    {
        try { File.WriteAllText(PaceFile, lastSent.Ticks + "," + gentleUntil.Ticks + "," + oneByOneUntil.Ticks + "," + stopUntil.Ticks + "," + sinceRest); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void LoadPace()
    {
        try
        {
            string[] p = File.ReadAllText(PaceFile).Split(',');
            DateTime[] d = new DateTime[4];
            for (int i = 0; i < 4; i++)
            {
                d[i] = new DateTime(long.Parse(p[i]));
                if (d[i] > DateTime.Now.AddMinutes(30)) return; // the clock was changed
            }
            lastSent = d[0]; gentleUntil = d[1]; oneByOneUntil = d[2]; stopUntil = d[3];
            if (p.Length > 4) sinceRest = Math.Max(0, long.Parse(p[4]));
            if (Gentle) pauseAfter = random.Next(4, 8);
        }
        catch (Exception) { } // no file yet, or a damaged one: start fresh
    }

    // Text for the log when nothing was sent for a long time (laptop off, internet down), else null.
    string Gap()
    {
        if (lastSent == DateTime.MinValue) return null;
        TimeSpan gap = DateTime.Now - lastSent;
        if (gap.TotalMinutes < GentleMinutes || DateTime.Now < stopUntil) return null;
        sentTimes.Clear();
        return "last upload was at " + lastSent.ToString("HH:mm") + ", " + (int)gap.TotalMinutes + " minutes ago: carrying on " + (Gentle ? "slowly" : "at normal speed");
    }

    // Returns the seconds to stop for.
    int SlowDown()
    {
        int stop = Gentle ? 600 : 0;
        if (stop > 0) sinceRest = 0;
        stopUntil = DateTime.Now.AddSeconds(stop);
        gentleUntil = stopUntil.AddMinutes(GentleMinutes);
        if (gentleUntil > oneByOneUntil) oneByOneUntil = gentleUntil;
        sincePause = 0;
        pauseAfter = random.Next(4, 8);
        return stop;
    }

    // Before each send: seconds to wait first, or 0.
    int Rest()
    {
        if (restDue)
        {
            restDue = false;
            sentTimes.Clear();
            fastLimit = random.Next(24, 28);
            sincePause = 0;
            return random.Next(19, 26);
        }
        sentTimes.RemoveAll(delegate(DateTime d) { return (DateTime.Now - d).TotalSeconds > 60; });
        if (slowLeft == 0 && sentTimes.Count >= fastLimit) slowLeft = random.Next(2, 5);
        if (slowLeft == 0 && sincePause >= pauseAfter)
        {
            sincePause = 0;
            pauseAfter = Gentle ? random.Next(4, 8) : random.Next(10, 21);
            return Gentle ? random.Next(4, 11) : random.Next(1, 11);
        }
        return 0;
    }

    // Planned rest: 8 to 12 minutes after every 2.5 to 3.5 GB, before Telegram has to ask.
    long sinceRest, restAfter = random.Next(2560, 3585) * 1048576L;

    // Before each send: minutes to rest now, or 0.
    int PlannedRest()
    {
        if (lastSent != DateTime.MinValue && (DateTime.Now - lastSent).TotalMinutes >= 8) sinceRest = 0; // it was quiet anyway
        if (sinceRest < restAfter) return 0;
        sinceRest = 0;
        restAfter = random.Next(2560, 3585) * 1048576L;
        int minutes = random.Next(8, 13);
        stopUntil = DateTime.Now.AddMinutes(minutes);
        return minutes;
    }

    void CountSent() { lastSent = DateTime.Now; sentTimes.Add(lastSent); sincePause++; SavePace(); }
    void CountSlow() { if (slowLeft > 0 && --slowLeft == 0) restDue = true; }

    long logSeen = -1;

    // true if Tele2Drive logged a "slow down" from Telegram since the last call
    static bool FloodIn(string file, ref long seen)
    {
        try
        {
            using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long from = seen;
                seen = f.Length;
                if (from < 0) return false;       // first look: older lines do not count
                if (from > f.Length) from = 0;    // the log was started again
                f.Position = from;
                using (StreamReader r = new StreamReader(f, Encoding.UTF8))
                    return r.ReadToEnd().IndexOf("FloodWait", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }
        catch (IOException) { return false; }
    }

    // true = took a break, so look at everything again
    bool TookBreak()
    {
        if (FloodIn(Path.Combine(Data, "registro.log"), ref logSeen))
        {
            int stop = SlowDown();
            SavePace();
            Log("Telegram asked to slow down" + (stop > 0 ? " again: 10 minute break, then" : ":") + " one file at a time with short pauses for " + GentleMinutes + " minutes");
            Pause(stop, "Telegram asked to slow down");
            return true;
        }
        int left = (int)Math.Ceiling((stopUntil - DateTime.Now).TotalSeconds);
        if (left > 0)
        {
            Log("finishing the break from before: " + left + " s");
            Pause(left, "Resting for Telegram");
            return true;
        }
        long sent = sinceRest;
        int minutes = PlannedRest();
        if (minutes > 0)
        {
            SavePace();
            Log("planned rest: " + minutes + " minutes after " + (sent / 1073741824.0).ToString("0.0") + " GB");
            Pause(minutes * 60, "Planned rest for Telegram");
            return true;
        }
        int rest = Rest();
        if (rest == 0) return false;
        Log("short break: " + rest + " s");
        Pause(rest, "Short break for Telegram");
        return true;
    }

    // The next file, plus another small one if both are small.
    List<Job> Batch(Job first)
    {
        List<Job> batch = new List<Job>();
        batch.Add(first);
        if (first.Size >= SmallFile || slowLeft > 0 || DateTime.Now < oneByOneUntil) return batch;
        lock (gate)
            foreach (Job j in jobs)
            {
                if (batch.Count >= SideBySide) break;
                // transfers are recognised by file name, so never two with the same name together
                if (j.Sent == 0 && j.Size < SmallFile && File.Exists(j.Src)
                    && !batch.Exists(delegate(Job b) { return b == j || string.Equals(Path.GetFileName(b.Rel), Path.GetFileName(j.Rel), StringComparison.OrdinalIgnoreCase); }))
                    batch.Add(j);
            }
        return batch;
    }

    void Loop()
    {
        while (true)
        {
            try { Step(); }
            catch (Exception e) { Log("problem: " + e.Message); Thread.Sleep(5000); }
        }
    }

    string backFor; // the file the last "last upload was at" line was written for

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

        if (TookBreak()) return;
        string back = job.Rel == backFor ? null : Gap();
        if (back != null) { backFor = job.Rel; Log(back); }

        List<Job> batch = Batch(job);
        string[] errors = new string[batch.Count];
        List<Thread> copies = new List<Thread>();
        CountSlow();
        foreach (Job j in batch) j.Tries++;
        Save();
        Say("Sending, try " + job.Tries);
        for (int i = 0; i < batch.Count; i++)
        {
            Job j = batch[i];
            int at = i;
            string target = Drive + j.Rel.Replace('/', '\\');
            Log("sending (try " + j.Tries + "): " + j.Rel);
            try { Directory.CreateDirectory(Path.GetDirectoryName(target)); }
            catch (Exception e) { Log("copy stopped: " + e.Message); continue; }
            Thread copy = new Thread(delegate()
            {
                try { File.Copy(j.Src, target, true); }
                catch (Exception e) { errors[at] = e.Message; }
            });
            copy.IsBackground = true;
            copy.Start();
            copies.Add(copy);
        }
        foreach (Thread copy in copies) copy.Join();
        foreach (string error in errors) if (error != null) Log("copy stopped: " + error);

        // a finished copy is not proof: wait for the files to appear in the drive's list
        int quiet = 0;
        while (quiet < 20 && !clear)
        {
            Dictionary<string, long> there = SentSizes();
            foreach (Job j in batch.ToArray())
            {
                long size;
                if (there.TryGetValue("/" + j.Rel, out size) && size == j.Size) { Sent(j); sinceRest += j.Size; CountSent(); batch.Remove(j); }
            }
            if (batch.Count == 0) return;
            if (!AppRunning()) break;
            quiet = batch.Exists(delegate(Job j) { return Transferring(Path.GetFileName(j.Rel)); }) ? 0 : quiet + 2;
            Thread.Sleep(2000);
        }
        int[] waits = { 15, 30, 60, 120, 300 };
        int tries = 1;
        foreach (Job j in batch) { Log("not on the drive yet, will try again: " + j.Rel); tries = Math.Max(tries, j.Tries); }
        if (DateTime.Now.AddMinutes(10) > oneByOneUntil) oneByOneUntil = DateTime.Now.AddMinutes(10);
        Pause(waits[Math.Min(tries, waits.Length) - 1], "Upload did not finish, try " + tries);
    }
}
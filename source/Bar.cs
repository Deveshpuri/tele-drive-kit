// Small corner bar that shows Tele2Drive uploads and downloads.
// One main bar for everything that is moving; click it to open or close the file list, hold and drag to move it, right-click for the menu.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class Item
{
    public string Key, Name, Folder, State; // wait, send, read, done, failed, stopped
    public bool Download;
    public long Done, Total;
    public DateTime LastSeen;
    public Dictionary<string, long> Parts = new Dictionary<string, long>();
    public bool Active { get { return State == "wait" || State == "send" || State == "read"; } }
}

class View
{
    public string Title = "", Folder = "", Detail = "";
    public double Fraction; // -1 = unknown, show a moving bar
    public Color Color;
    public List<Item> Items = new List<Item>();
    public bool Expanded;
    public int Scroll, Step;
    public string Why = "", Times = ""; // the line that says how it goes, and the daily times
    public Mood Mood;
}

class BarForm : Form
{
    public const int Head = 122, Row = 44, More = 20, BarWidth = 340, MaxRows = 7;
    public static readonly Color Blue = Color.FromArgb(56, 161, 235), Green = Color.FromArgb(74, 214, 130), Red = Color.FromArgb(232, 90, 90), Amber = Color.FromArgb(240, 180, 70);
    public View Data = new View();
    // After a few seconds the bar shrinks to a round bubble with the percentage, speed and files left; a click opens it.
    public const int Bubble = 72, OpenSeconds = 6;
    public bool Mini;
    DateTime openUntil, openedAt;

    // The two small lines in the circle. They change every few seconds only, so they are easy to read.
    public const int NoteSeconds = 5;
    string noteSpeed = "", noteLeft = "";
    DateTime noteAt;
    bool noteMoving;
    string noteWord = "";
    bool Stopped { get { return Data.Mood == Mood.Stopped || Data.Mood == Mood.Safety; } }

    public void Note(long speed, int left, bool moving, DateTime now)
    {
        string word = moving ? "" : left <= 0 ? "" : Stopped ? "stopped" : Data.Mood == Mood.Resting ? "resting" : "waiting";
        bool same = moving == noteMoving && word == noteWord;
        noteMoving = moving;
        noteWord = word;
        if (same && Math.Abs((now - noteAt).TotalSeconds) < NoteSeconds) return;
        noteAt = now;
        noteSpeed = !moving ? word : (speed / 1048576.0).ToString("0.0") + " MB/s";
        noteLeft = left > 0 ? left + " left" : "";
    }

    public void Open()
    {
        openUntil = DateTime.Now.AddSeconds(OpenSeconds);
        if (!Mini) return;
        Mini = false;
        openedAt = DateTime.Now;
        Place();
    }

    public bool UnderMouse { get { return Visible && Bounds.Contains(Cursor.Position); } }

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    // other always-on-top windows (screen sharing, the taskbar) can cover the bar, so bring it back in front
    public void Raise()
    {
        if (Visible) SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13); // topmost; no move, resize or focus
    }

    // called on every tick: stays open while the mouse is on it
    public void Settle()
    {
        if (Mini) return;
        if (UnderMouse || dragging) openUntil = DateTime.Now.AddSeconds(OpenSeconds);
        else if (DateTime.Now > openUntil) { Mini = true; Data.Expanded = false; Data.Scroll = 0; }
    }

    public BarForm()
    {
        Text = "Tele2DriveBar";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        BackColor = Color.FromArgb(24, 33, 44);
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80 | 0x8; // never take focus, no alt-tab entry, on top
            return p;
        }
    }

    public int Shown { get { return Data.Expanded ? Math.Min(MaxRows, Data.Items.Count) : 0; } }

    public int WantedHeight
    {
        get { return Head + Shown * Row + (Data.Expanded && Data.Items.Count > MaxRows ? More : 0); }
    }

    public void Place()
    {
        int w = Mini ? Bubble : BarWidth, h = Mini ? Bubble : WantedHeight;
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Point end = new Point(area.Right - 12, area.Bottom - 12);
        if (corner.HasValue)
        {
            end = corner.Value;
            area = Screen.GetWorkingArea(new Point(end.X - 1, end.Y - 1)); // the nearest screen, if that one is gone
        }
        SetBounds(Math.Max(area.Left, Math.Min(end.X, area.Right) - w), Math.Max(area.Top, Math.Min(end.Y, area.Bottom) - h), w, h);
        if (Mini && Region == null)
        {
            using (System.Drawing.Drawing2D.GraphicsPath round = new System.Drawing.Drawing2D.GraphicsPath())
            {
                round.AddEllipse(0, 0, Bubble, Bubble);
                Region = new Region(round);
            }
        }
        else if (!Mini && Region != null) Region = null;
        Invalidate();
    }

    // ---- hold and drag to move; the bottom right corner is what stays put when the size changes ----
    static readonly string PlaceFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bar-position.txt");
    Point? corner = LoadCorner(); // null = the usual place
    public new MethodInvoker Menu; // right click
    public MethodInvoker Share;    // the "Share" button

    public MethodInvoker StopOrGo; // the "Stop" / "Continue" button
    public MethodInvoker SetTimes; // the "Times" button

    Rectangle StopButton { get { return new Rectangle(12, WantedHeight - Head + 96, 76, 20); } }
    Rectangle TimesButton { get { return new Rectangle(94, WantedHeight - Head + 96, 56, 20); } }
    Rectangle ShareButton { get { return new Rectangle(BarWidth - 110, WantedHeight - Head + 4, 50, 20); } }
    Rectangle RoundButton { get { return new Rectangle(BarWidth - 56, WantedHeight - Head + 4, 24, 20); } }
    bool keepRound; // made round by hand: only a click opens it again

    // new files or finished ones open the bar, unless it was made round by hand
    public void News() { if (!keepRound) Open(); }

    void MakeRound()
    {
        keepRound = Mini = true;
        Data.Expanded = false;
        Data.Scroll = 0;
        Place();
    }
    Point pressedAt, grip;
    bool pressed, dragging;

    static Point? LoadCorner()
    {
        try
        {
            string[] p = File.ReadAllText(PlaceFile).Split(',');
            return new Point(int.Parse(p[0]), int.Parse(p[1]));
        }
        catch (Exception) { return null; }
    }

    public void ResetPlace()
    {
        corner = null;
        try { File.Delete(PlaceFile); } catch (IOException) { }
        Place();
    }

    void Press(Point mouse)
    {
        pressed = true;
        dragging = false;
        pressedAt = mouse;
        grip = new Point(Right - mouse.X, Bottom - mouse.Y);
    }

    void Drag(Point mouse)
    {
        if (!pressed) return;
        if (!dragging && Math.Abs(mouse.X - pressedAt.X) < 6 && Math.Abs(mouse.Y - pressedAt.Y) < 6) return; // a shaky click
        dragging = true;
        corner = new Point(mouse.X + grip.X, mouse.Y + grip.Y);
        Place();
    }

    // true = it was a click, not a move
    bool Release()
    {
        bool click = pressed && !dragging;
        if (dragging)
        {
            corner = new Point(Right, Bottom);
            try { File.WriteAllText(PlaceFile, Right + "," + Bottom); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        pressed = dragging = false;
        return click;
    }

    void PaintBubble(Graphics g)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Rectangle ring = new Rectangle(4, 4, Bubble - 9, Bubble - 9);
        using (Pen track = new Pen(Color.FromArgb(52, 66, 82), 5f)) g.DrawEllipse(track, ring);
        using (Pen fill = new Pen(Data.Color, 5f))
        {
            if (Data.Fraction < 0) g.DrawArc(fill, ring, (Data.Step * 30) % 360, 90);
            else if (Data.Fraction > 0) g.DrawArc(fill, ring, -90, (float)(360 * Math.Min(1.0, Data.Fraction)));
        }
        string text = Data.Color == Green ? "✓" : Data.Color == Red ? "✕" : Data.Title.StartsWith("…") ? "…"
            : Data.Fraction >= 0 ? (int)(Data.Fraction * 100) + "%" : "⬇";
        using (Font bold = new Font("Segoe UI", 9f, FontStyle.Bold))
        using (Font small = new Font("Segoe UI", 6.75f))
        {
            TextFormatFlags middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            bool notes = (Data.Color == Blue || Data.Color == Amber || Stopped) && noteSpeed != "";
            if (Stopped && noteSpeed == "stopped")
                using (SolidBrush white = new SolidBrush(Color.White)) { g.FillRectangle(white, Bubble / 2 - 5, 16, 4, 12); g.FillRectangle(white, Bubble / 2 + 1, 16, 4, 12); }
            else TextRenderer.DrawText(g, text, bold, new Rectangle(0, notes ? 14 : 0, Bubble, notes ? 16 : Bubble), Color.White, middle);
            if (!notes) return;
            TextRenderer.DrawText(g, noteSpeed, small, new Rectangle(0, 31, Bubble, 12), Color.FromArgb(120, 190, 245), middle);
            TextRenderer.DrawText(g, noteLeft, small, new Rectangle(0, 43, Bubble, 12), Color.FromArgb(190, 200, 212), middle);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Press(Cursor.Position);
    }

    protected override void OnMouseMove(MouseEventArgs e) { Drag(Cursor.Position); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right && Menu != null) Menu();
        if (e.Button != MouseButtons.Left || !Release()) return;
        if (!Mini && Share != null && ShareButton.Contains(e.Location)) { Share(); return; }
        if (!Mini && StopOrGo != null && StopButton.Contains(e.Location)) { StopOrGo(); return; }
        if (!Mini && SetTimes != null && TimesButton.Contains(e.Location)) { SetTimes(); return; }
        if (!Mini && RoundButton.Contains(e.Location)) { MakeRound(); return; }
        if (Mini) { keepRound = false; Open(); return; }
        if ((DateTime.Now - openedAt).TotalMilliseconds < 300) return; // the click that opened the bubble
        Data.Expanded = !Data.Expanded;
        Data.Scroll = 0;
        Place();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int max = Math.Max(0, Data.Items.Count - MaxRows);
        Data.Scroll = Math.Max(0, Math.Min(max, Data.Scroll - Math.Sign(e.Delta)));
        Invalidate();
    }

    static void Write(Graphics g, string text, Font font, Color color, int x, int y, int width, bool right)
    {
        TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        if (right) flags |= TextFormatFlags.Right;
        TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, 18), color, flags);
    }

    void Progress(Graphics g, int y, int height, double fraction, Color color)
    {
        Rectangle bar = new Rectangle(12, y, BarWidth - 24, height);
        using (SolidBrush track = new SolidBrush(Color.FromArgb(52, 66, 82))) g.FillRectangle(track, bar);
        using (SolidBrush fill = new SolidBrush(color))
        {
            if (fraction >= 0) g.FillRectangle(fill, bar.X, bar.Y, (int)(bar.Width * Math.Min(1.0, fraction)), bar.Height);
            else g.FillRectangle(fill, bar.X + (Data.Step * 14) % (bar.Width - 60), bar.Y, 60, bar.Height);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        if (Mini) { PaintBubble(g); return; }
        Color grey = Color.FromArgb(170, 185, 200), link = Color.FromArgb(120, 190, 245);
        using (Font bold = new Font("Segoe UI", 9f, FontStyle.Bold))
        using (Font small = new Font("Segoe UI", 8.25f))
        {
            // the list sits above, the main bar stays at the bottom where it was
            int top = 0;
            if (Data.Expanded)
            {
                if (Data.Items.Count > MaxRows)
                {
                    Write(g, "Scroll to see all " + Data.Items.Count + " files", small, grey, 10, 2, BarWidth - 20, false);
                    top = More;
                }
                for (int i = 0; i < Shown; i++)
                {
                    Item t = Data.Items[Math.Min(Data.Items.Count - 1, Data.Scroll + i)];
                    int y = top + i * Row;
                    double f = t.State == "done" ? 1 : t.Total > 0 ? Math.Min(0.99, t.Done / (double)t.Total) : -1;
                    if (t.State == "wait" || t.State == "stopped" || t.State == "failed") f = 0;
                    string status = t.State == "done" ? "✓" : t.State == "failed" ? "✕ failed" : t.State == "stopped" ? "stopped"
                        : t.State == "wait" ? "waiting" : f >= 0 ? (t.Download ? "⬇ " : "") + (int)(f * 100) + "%" : t.Download ? "⬇" : "⬆";
                    Color c = t.State == "done" ? Green : t.State == "failed" ? Red : Blue;
                    Write(g, t.Name, small, Color.White, 10, y + 4, BarWidth - 90, false);
                    Write(g, status, small, c, BarWidth - 80, y + 4, 70, true);
                    Write(g, (t.Download ? "From: " : "To: ") + t.Folder, small, link, 10, y + 20, BarWidth - 20, false);
                    Progress(g, y + 38, 3, f, c);
                }
                int line = WantedHeight - Head;
                using (Pen pen = new Pen(Color.FromArgb(70, 90, 110))) g.DrawLine(pen, 0, line, BarWidth, line);
            }
            int h = WantedHeight - Head;
            Write(g, Data.Title, bold, Color.White, 10, h + 6, BarWidth - 124, false);
            using (SolidBrush back = new SolidBrush(Color.FromArgb(40, 92, 140))) g.FillRectangle(back, ShareButton);
            using (SolidBrush back = new SolidBrush(Color.FromArgb(52, 66, 82))) g.FillRectangle(back, RoundButton);
            using (Pen minus = new Pen(Color.White, 2f)) g.DrawLine(minus, RoundButton.X + 7, RoundButton.Y + 10, RoundButton.X + 17, RoundButton.Y + 10);
            TextRenderer.DrawText(g, "Share", small, ShareButton, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            Write(g, Data.Expanded ? "▼" : "▲", small, grey, BarWidth - 32, h + 6, 22, true);
            Write(g, Data.Folder, small, link, 10, h + 25, BarWidth - 20, false);
            Progress(g, h + 46, 7, Data.Fraction, Data.Color);
            Write(g, Data.Detail, small, grey, 10, h + 56, BarWidth - 20, false);
            Color tone = Data.Mood == Mood.Safety ? Color.FromArgb(255, 130, 130) : Data.Mood == Mood.Normal ? Green : Amber;
            Write(g, "● " + Data.Why, small, tone, 10, h + 75, BarWidth - 20, false);
            using (SolidBrush back = new SolidBrush(Stopped ? Color.FromArgb(38, 120, 72) : Color.FromArgb(140, 52, 52))) g.FillRectangle(back, StopButton);
            using (SolidBrush back = new SolidBrush(Color.FromArgb(52, 66, 82))) g.FillRectangle(back, TimesButton);
            TextFormatFlags middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, Stopped ? "Continue" : "Stop", small, StopButton, Color.White, middle);
            TextRenderer.DrawText(g, "Times", small, TimesButton, Color.White, middle);
            if (Data.Times != "") Write(g, "Daily " + Data.Times, small, grey, 158, h + 98, BarWidth - 168, false);
        }
    }
}

// Stop now and go on later, daily sending times, and what to do after a safety stop.
class TimesForm : Form
{
    static readonly int[] Hours = { 0, 3, 6, 12, 24 };
    public readonly CheckBox Once = new CheckBox(), Daily = new CheckBox();
    public readonly DateTimePicker At = Clock(), From = Clock(), To = Clock();
    public readonly ComboBox After = new ComboBox();
    readonly Uploader uploader;

    static DateTimePicker Clock()
    {
        DateTimePicker p = new DateTimePicker();
        p.Format = DateTimePickerFormat.Custom;
        // a Windows language without AM and PM keeps the 24-hour clock, else 11 in the morning and at night look the same
        p.CustomFormat = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.PMDesignator == "" ? "HH:mm" : "hh:mm tt";
        p.ShowUpDown = true;
        p.Width = 84;
        return p;
    }

    static void Set(DateTimePicker p, int minutes) { p.Value = DateTime.Today.AddMinutes(minutes); }
    static int Get(DateTimePicker p) { return p.Value.Hour * 60 + p.Value.Minute; }

    void Put(Control c, int x, int y) { c.Location = new Point(x, y); Controls.Add(c); }

    void Words(string text, int x, int y, int width, int height)
    {
        Label l = new Label();
        l.Text = text;
        l.Width = width;
        l.Height = height;
        Put(l, x, y);
    }

    public TimesForm(Uploader from)
    {
        uploader = from;
        Text = "Telegram drive: times";
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(400, 262);

        SendRules now = uploader.Settings;
        Once.Text = "Stop now, and continue by itself at";
        Once.Width = 232;
        Put(Once, 14, 14);
        Put(At, 250, 13);
        Daily.Text = "Every day, send only from";
        Daily.Width = 180;
        Put(Daily, 14, 56);
        Put(From, 196, 55);
        Words("to", 285, 58, 20, 20);
        Put(To, 307, 55);
        Words("A file that is being sent is always finished first. The PC must be on and awake at these times.", 14, 88, 372, 36);
        Words("After a safety stop (Telegram forced 3 breaks in an hour):", 14, 136, 372, 20);
        After.DropDownStyle = ComboBoxStyle.DropDownList;
        After.Width = 240;
        foreach (int h in Hours) After.Items.Add(h == 0 ? "Wait until I click Continue" : "Continue by itself after " + h + " hours");
        Put(After, 14, 160);

        DateTime resume = new DateTime(now.ResumeAt);
        Once.Checked = now.ResumeAt != 0 && now.IsStopped(DateTime.Now);
        Set(At, Once.Checked ? resume.Hour * 60 + resume.Minute : 23 * 60);
        Daily.Checked = now.Daily;
        Set(From, now.From);
        Set(To, now.To);
        After.SelectedIndex = Math.Max(0, Array.IndexOf(Hours, now.AfterHours));
        At.ValueChanged += delegate { Once.Checked = true; };
        From.ValueChanged += delegate { Daily.Checked = true; };
        To.ValueChanged += delegate { Daily.Checked = true; };

        Button save = new Button(), cancel = new Button();
        save.Text = "Save";
        cancel.Text = "Cancel";
        save.Size = cancel.Size = new Size(86, 28);
        Put(save, 206, 218);
        Put(cancel, 300, 218);
        save.Click += delegate { if (Save()) Close(); };
        cancel.Click += delegate { Close(); };
        AcceptButton = save;
        CancelButton = cancel;
    }

    public bool Save()
    {
        if (Daily.Checked && Get(From) == Get(To))
        {
            MessageBox.Show(this, "The two daily times are the same. Choose a start and an end.", Text);
            return false;
        }
        uploader.SetTimes(Daily.Checked, Get(From), Get(To), Hours[After.SelectedIndex], Once.Checked ? Get(At) : -1);
        return true;
    }
}

class App : ApplicationContext
{
    readonly string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"tele2drive-public\dados");
    readonly BarForm form = new BarForm();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly List<Item> batch = new List<Item>();
    readonly Queue<KeyValuePair<DateTime, long>> samples = new Queue<KeyValuePair<DateTime, long>>();
    readonly Uploader uploader = new Uploader();
    object[] entries = new object[0];
    DateTime idleSince;
    long logPos = -1;
    int ticks, seenAdded, seenEnded;
    bool running;

    public App()
    {
        ContextMenu menu = new ContextMenu();
        menu.MenuItems.Add("Share folders...", delegate { OpenShare(); });
        MenuItem stop = menu.MenuItems.Add("Stop sending", delegate { StopOrGo(); });
        menu.MenuItems.Add("Times...", delegate { OpenTimes(); });
        menu.Popup += delegate { stop.Text = uploader.IsHeld ? "Continue sending" : "Stop sending"; };
        menu.MenuItems.Add("Move the bar back to the corner", delegate { form.ResetPlace(); });
        menu.MenuItems.Add("Forget the waiting files (empty the queue)", delegate { uploader.Clear(); });
        menu.MenuItems.Add("Close progress bar", delegate { tray.Visible = false; Application.Exit(); });
        uploader.Start();
        tray.Icon = SystemIcons.Information;
        tray.Text = "Tele2Drive progress bar";
        tray.ContextMenu = menu;
        tray.Visible = true;
        // the icon knows how to open its menu so that it also closes again; this window never takes focus
        System.Reflection.MethodInfo open = typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        form.Share = OpenShare;
        form.StopOrGo = StopOrGo;
        form.SetTimes = OpenTimes;
        if (open != null) form.Menu = delegate { open.Invoke(tray, null); };
        timer.Interval = 600;
        // one bad reading must not stop the bar
        timer.Tick += delegate { try { Tick(); } catch (IOException) { } catch (Exception e) { Note(e); } };
        timer.Start();
    }

    readonly ShareLink share = new ShareLink(ShareLink.DefaultData);
    ShareForm shareForm;

    void OpenShare()
    {
        if (shareForm == null || shareForm.IsDisposed) shareForm = new ShareForm(ShareLink.DefaultData);
        shareForm.Show();
        shareForm.Activate();
    }

    TimesForm timesForm;

    void OpenTimes()
    {
        if (timesForm == null || timesForm.IsDisposed) timesForm = new TimesForm(uploader);
        timesForm.Show();
        timesForm.Activate();
    }

    void StopOrGo()
    {
        if (!uploader.IsHeld) { uploader.Stop(); return; }
        if (uploader.FreshSafetyStop)
            using (Form front = new Form()) // only there to keep the question in front
            {
                front.TopMost = true;
                if (MessageBox.Show(front, "Telegram forced 3 breaks in an hour. Going on too early can get your number limited.\n\nWaiting at least 6 hours is safer. Continue now?",
                    "Telegram drive", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
        uploader.Continue();
    }

    long movedBefore;
    DateTime movedAt;
    string limit = "";

    // How it goes, for the line on the bar.
    void Explain(View v, bool active, DateTime now)
    {
        if (ticks % 20 == 4) limit = SpeedLimit();
        Mood mood;
        string why = uploader.Why(out mood);
        long moved = 0;
        foreach (Item t in batch) moved += t.Done;
        if (!active || moved != movedBefore || movedAt == DateTime.MinValue) movedAt = now;
        movedBefore = moved;
        int stuck = (int)(now - movedAt).TotalSeconds;
        if (stuck >= 60 && mood < Mood.Resting)
        {
            mood = Mood.Slow;
            why = "Stuck: nothing moved for " + (stuck < 120 ? stuck + " s" : stuck / 60 + " min") + ", trying again by itself";
        }
        if (why == "") why = active || uploader.Count > 0 ? "Going normally" + (limit == "" ? "" : ", big files up to " + limit + " MB/s") : "Nothing waiting";
        v.Why = why;
        v.Mood = mood;
        v.Times = uploader.Times;
        if (mood == Mood.Safety && !active) { v.Color = BarForm.Red; v.Fraction = 1; }
        else if (mood != Mood.Normal && v.Color == BarForm.Blue) v.Color = BarForm.Amber;
        string alarm = uploader.TakeAlarm();
        if (alarm != null) { tray.ShowBalloonTip(20000, "Sending is stopped", alarm, ToolTipIcon.Warning); form.Open(); }
    }

    static string SpeedLimit()
    {
        try
        {
            double d;
            string first = File.ReadAllText(Path.Combine(Uploader.Home, "speed.txt")).Split(',')[0];
            return double.TryParse(first, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d.ToString("0.0") : "";
        }
        catch (IOException) { return ""; }
    }

    string lastError;
    DateTime appSeen;

    void Note(Exception e)
    {
        if (e.Message == lastError) return;
        lastError = e.Message;
        try { File.AppendAllText(Path.Combine(Uploader.Home, "bar.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + e + Environment.NewLine); }
        catch (Exception) { }
    }

    // An update or reinstall of Tele2Drive removes our change, and then there is nothing to show: say so.
    void CheckApp()
    {
        DateTime written = File.GetLastWriteTime(Setup.Asar);
        if (written == appSeen) return;
        bool prepared = Setup.StillPrepared();
        appSeen = written;
        if (!prepared) tray.ShowBalloonTip(20000, "Progress bar needs setup again", "Tele2Drive was updated or reinstalled. Run SETUP.cmd again.", ToolTipIcon.Warning);
    }

    static long Number(IDictionary<string, object> entry, string name)
    {
        object value;
        return entry.TryGetValue(name, out value) && value != null ? Convert.ToInt64(value) : 0;
    }

    static string Size(long b)
    {
        if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.00") + " GB";
        return (b / (double)(1L << 20)).ToString("0.0") + " MB";
    }

    static string Count(int n, string word) { return n + " " + word + (n == 1 ? "" : "s"); }

    Item Find(bool download, string folder, string name)
    {
        string key = (download ? "d:" : "u:") + folder + "/" + name;
        Item t = batch.Find(delegate(Item x) { return x.Key == key; });
        if (t == null)
        {
            t = new Item();
            t.Key = key; t.Name = name; t.Folder = folder; t.Download = download;
            batch.Add(t);
        }
        return t;
    }

    // The app's own log says when an upload really reached Telegram.
    void ReadLog()
    {
        string path = Path.Combine(data, "registro.log");
        if (!File.Exists(path)) return;
        using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (logPos < 0) { logPos = f.Length; return; }
            if (f.Length < logPos) logPos = 0;
            if (f.Length == logPos) return;
            f.Position = logPos;
            byte[] buf = new byte[Math.Min(f.Length - logPos, 65536)];
            int n = f.Read(buf, 0, buf.Length);
            int end = Array.LastIndexOf(buf, (byte)'\n', n - 1);
            if (end < 0) return;
            logPos += end + 1;
            foreach (string line in Encoding.UTF8.GetString(buf, 0, end).Split('\n'))
            {
                const string key = "Sent to Telegram: ";
                int i = line.IndexOf(key);
                if (i < 0) continue;
                string rest = line.Substring(i + key.Length).Trim();
                int p = rest.LastIndexOf(" (");
                string file = p > 0 ? rest.Substring(0, p) : rest;
                int slash = file.LastIndexOf('/');
                Item t = Find(false, slash > 0 ? file.Substring(0, slash).Trim('/') : "Tele2Drive", file.Substring(slash + 1));
                if (t.Total == 0 && p > 0)
                {
                    double mb;
                    string num = rest.Substring(p + 2).Split(' ')[0];
                    if (double.TryParse(num, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out mb))
                        t.Total = (long)(mb * (1 << 20));
                }
                t.Done = t.Total;
                t.State = "done";
            }
        }
    }

    void ReadTransfers()
    {
        if (ticks % 5 == 1)
        {
            Process[] found = Process.GetProcessesByName("Tele2Drive Public");
            running = found.Length > 0;
            foreach (Process p in found) p.Dispose();
        }
        if (!running) { entries = new object[0]; return; }
        string path = Path.Combine(data, "transfers.json");
        if (!File.Exists(path)) return;
        using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (StreamReader s = new StreamReader(f, Encoding.UTF8))
        {
            // a half-written file is ignored; the previous list stays until the next tick
            try
            {
                object[] parsed = json.DeserializeObject(s.ReadToEnd()) as object[];
                if (parsed != null) entries = parsed;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }
    }

    // Size of a file in Tele2Drive's saved file list, or 0 if it is not there.
    long FileSize(string folder, string name)
    {
        string wanted = (folder == "Tele2Drive" || folder == "" ? "" : "/" + folder) + "/" + name;
        try
        {
            string text;
            using (FileStream f = new FileStream(Path.Combine(data, "indice.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader r = new StreamReader(f, Encoding.UTF8)) text = r.ReadToEnd();
            JavaScriptSerializer big = new JavaScriptSerializer();
            big.MaxJsonLength = int.MaxValue;
            IDictionary<string, object> root = (IDictionary<string, object>)big.DeserializeObject(text);
            foreach (object o in (object[])root["nodes"])
            {
                IDictionary<string, object> n = (IDictionary<string, object>)o;
                if (Convert.ToString(n["type"]) == "file" && string.Equals(Convert.ToString(n["path"]), wanted, StringComparison.OrdinalIgnoreCase))
                    return Convert.ToInt64(n["size"]);
            }
        }
        catch (Exception) { }
        return 0;
    }

    void Update(DateTime now)
    {
        foreach (object o in entries)
        {
            IDictionary<string, object> e = (IDictionary<string, object>)o;
            string id = Convert.ToString(e["id"]), type = Convert.ToString(e["type"]), name = Convert.ToString(e["name"]);
            string folder = e.ContainsKey("folder") ? Convert.ToString(e["folder"]) : "";
            long done = Number(e, "done"), total = Number(e, "total");
            if (type == "falhou")
            {
                Item bad = batch.Find(delegate(Item x) { return !x.Download && x.Name == name && x.State != "done"; });
                if (bad != null) bad.State = "failed";
                continue;
            }
            Item t = Find(type == "baixando", folder, name);
            t.LastSeen = now;
            if (type == "baixando")
            {
                // the app only reports the piece being read, so take the file's size from the drive's list
                if (t.Total == 0) t.Total = FileSize(folder, name);
                // one video is read in many pieces, so add them up
                long before;
                t.Parts.TryGetValue(id, out before);
                t.Done += Math.Max(0, done - before);
                t.Parts[id] = done;
                t.State = "read";
            }
            else
            {
                t.Done = done;
                t.Total = total;
                t.State = id.StartsWith("rc:") ? "wait" : "send";
            }
        }
        foreach (Item t in batch)
        {
            if (!t.Active) continue;
            double quiet = (now - t.LastSeen).TotalSeconds;
            if (t.Download && quiet > 5) t.State = "done";
            else if (!t.Download && quiet > 4) t.State = "stopped"; // gone, and the log never said "Sent"
        }
    }

    long lastSpeed;

    void Describe(View v, DateTime now)
    {
        List<Item> active = batch.FindAll(delegate(Item x) { return x.Active; });
        int ups = 0, downs = 0, finished = 0, failed = 0;
        long done = 0, total = 0, moved = 0;
        bool unknown = false; // a file whose size we do not know
        Dictionary<string, bool> folders = new Dictionary<string, bool>();
        foreach (Item t in batch)
        {
            folders[t.Folder] = true;
            if (t.Download) downs++; else ups++;
            if (t.State == "done") finished++;
            if (t.State == "failed") failed++;
            moved += t.Done;
            if (t.State != "failed" && t.State != "stopped")
            {
                if (t.Total <= 0) unknown = true;
                done += t.State == "done" ? t.Total : Math.Min(t.Done, t.Total * 99 / 100);
                total += t.Total;
            }
        }

        samples.Enqueue(new KeyValuePair<DateTime, long>(now, moved));
        while (samples.Count > 2 && (now - samples.Peek().Key).TotalSeconds > 8) samples.Dequeue();
        double secs = (now - samples.Peek().Key).TotalSeconds;
        long speed = secs > 2 ? (long)Math.Max(0, (moved - samples.Peek().Value) / secs) : 0;
        lastSpeed = speed;

        string verb = ups > 0 && downs > 0 ? "Sending and downloading" : downs > 0 ? "Downloading" : "Sending";
        string what = batch.Count == 1 ? batch[0].Name : Count(batch.Count, "file");
        List<string> names = new List<string>(folders.Keys);
        v.Folder = (ups > 0 ? "To: " : "From: ") + (names.Count == 1 ? names[0] : Count(names.Count, "folder"));
        v.Items = batch;

        if (active.Count > 0)
        {
            v.Title = (downs > 0 && ups == 0 ? "⬇ " : "⬆ ") + verb + "  " + what;
            v.Color = BarForm.Blue;
            v.Fraction = !unknown && total > 0 ? done / (double)total : -1;
            v.Detail = v.Fraction >= 0 ? (int)(v.Fraction * 100) + "%   " + Size(done) + " of " + Size(total) : Size(moved);
            if (batch.Count > 1) v.Detail += "   " + finished + "/" + batch.Count + " done";
            if (speed > 0) v.Detail += "   " + Size(speed) + "/s";
        }
        else
        {
            bool clean = finished == batch.Count;
            v.Title = clean ? "✓ " + (downs > 0 && ups == 0 ? "Downloaded " : "Sent ") + what
                : failed > 0 ? "✕ " + Count(failed, "file") + " failed" : "Stopped";
            v.Color = clean ? BarForm.Green : BarForm.Red;
            v.Fraction = 1;
            v.Detail = Count(finished, "file") + " of " + batch.Count + " done   " + Size(moved);
        }
    }

    void Tick()
    {
        ticks++;
        DateTime now = DateTime.Now;
        if (ticks % 50 == 2) CheckApp();
        if (ticks % 8 == 3) share.AskAboutNewFolders();
        ReadTransfers();
        Update(now);
        ReadLog();

        int queued = uploader.Count;
        bool active = batch.Exists(delegate(Item x) { return x.Active; });
        if (batch.Count == 0 && queued == 0) { if (form.Visible) form.Hide(); return; }
        if (active || queued > 0) idleSince = now;
        else if (idleSince == DateTime.MinValue) idleSince = now;

        // finished: hide after a while, unless the list is open or the mouse is on it
        if ((now - idleSince).TotalSeconds > 20 && !form.Data.Expanded && !form.UnderMouse)
        {
            batch.Clear();
            samples.Clear();
            idleSince = DateTime.MinValue;
            seenAdded = seenEnded = 0;
            form.Hide();
            return;
        }
        // pop up again when something is added or finishes
        int added = batch.Count + queued;
        int ended = batch.FindAll(delegate(Item x) { return !x.Active; }).Count;
        if (!form.Visible || added > seenAdded || ended > seenEnded) form.News();
        seenAdded = added;
        seenEnded = ended;
        form.Settle();
        if (!active && queued > 0)
        {
            // nothing is moving right now, but files are still waiting to be sent
            View v = form.Data;
            v.Items = batch;
            v.Title = (uploader.IsHeld ? "Stopped, " : "… ") + Count(queued, "file") + (uploader.IsHeld ? " left" : " waiting to send");
            v.Folder = "To: " + uploader.NextFolder;
            v.Detail = Size(uploader.BytesLeft) + " left" + (uploader.IsHeld ? ", " + uploader.Then : "");
            v.Fraction = 0;
            v.Color = BarForm.Blue;
        }
        else
        {
            Describe(form.Data, now);
            if (queued > 1) form.Data.Detail += "   " + (queued - 1) + " queued";
        }
        Explain(form.Data, active, now);
        form.Note(lastSpeed, Math.Max(queued, batch.FindAll(delegate(Item x) { return x.Active; }).Count), active, now);
        form.Data.Step = ticks;
        form.Place();
        bool shown = !form.Visible;
        if (shown) form.Show();
        if (shown || ticks % 5 == 0) form.Raise();
    }

    // "--send <files>" (from the right-click menu) asks for a folder; "--add <folder> <files>" does not.
    static void Queue(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--add")
        {
            Uploader.Request(args[1], new List<string>(args).GetRange(2, args.Length - 2));
        }
        else if (args.Length >= 2 && args[0] == "--send")
        {
            if (!Directory.Exists(Uploader.Drive))
            {
                MessageBox.Show("Drive T: is not there yet. Open Tele2Drive and try again.", "Telegram drive");
                return;
            }
            using (FolderBrowserDialog pick = new FolderBrowserDialog())
            {
                pick.Description = "Choose a folder on T: (each top folder is one private channel)";
                pick.SelectedPath = Uploader.Drive;
                if (pick.ShowDialog() != DialogResult.OK) return;
                if (!pick.SelectedPath.StartsWith(Uploader.Drive, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("Please choose a folder on drive T:.", "Telegram drive");
                    return;
                }
                Uploader.Request(pick.SelectedPath.Substring(Uploader.Drive.Length), new List<string>(args).GetRange(1, args.Length - 1));
            }
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        if (Setup.Handle(args)) return;
        Queue(args);
        bool first;
        using (Mutex m = new Mutex(true, "Tele2DriveBar", out first))
        {
            if (!first) return;
            Application.Run(new App());
        }
    }
}

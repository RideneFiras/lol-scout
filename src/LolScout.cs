// LoL Scout - tiny personal OP.GG-style overlay.
// Reads only League's own local client data (127.0.0.1). No browser, no account key, nothing sent anywhere else.
// Idle cost: one process-name check every 4 seconds.
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace LolScout
{
    static class J
    {
        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static object Parse(string s) { try { return js.DeserializeObject(s); } catch { return null; } }
        public static object G(object o, string k) { var d = o as Dictionary<string, object>; object v; return (d != null && d.TryGetValue(k, out v)) ? v : null; }
        public static string S(object o) { return o == null ? "" : o.ToString(); }
        public static int I(object o) { int i; return (o != null && int.TryParse(o.ToString(), out i)) ? i : 0; }
        public static long L(object o) { long i; return (o != null && long.TryParse(o.ToString(), out i)) ? i : 0; }
        public static object[] A(object o) { return (o as object[]) ?? new object[0]; }
    }

    class Lcu
    {
        string port, auth;
        public static Lcu Open()
        {
            try
            {
                string lf = @"C:\Riot Games\League of Legends\lockfile";
                if (!File.Exists(lf)) return null;
                string txt;
                using (var fs = new FileStream(lf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs)) txt = sr.ReadToEnd();
                var p = txt.Split(':');
                if (p.Length < 4) return null;
                return new Lcu { port = p[2], auth = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + p[3])) };
            }
            catch { return null; }
        }
        static byte[] Fetch(string url, string auth, int timeout)
        {
            var rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Timeout = timeout; rq.ReadWriteTimeout = timeout; rq.Proxy = null;
            if (auth != null) rq.Headers["Authorization"] = auth;
            using (var r = rq.GetResponse())
            using (var ms = new MemoryStream()) { r.GetResponseStream().CopyTo(ms); return ms.ToArray(); }
        }
        public byte[] Bytes(string path) { try { return Fetch("https://127.0.0.1:" + port + path, auth, 8000); } catch { return null; } }
        public object Json(string path) { var b = Bytes(path); return b == null ? null : J.Parse(Encoding.UTF8.GetString(b)); }
        public static object Live(string path) { try { return J.Parse(Encoding.UTF8.GetString(Fetch("https://127.0.0.1:2999" + path, null, 1500))); } catch { return null; } }
    }

    class Player
    {
        public string Puuid = "", Name = "", Tag = "", Champ = "";
        public int ChampId, Team;
        public bool Ally, Me, Loaded;
        public string Tier = "", Div = "", QueueNote = "";
        public int LP, W, L;
        public List<bool> Recent = new List<bool>();
        public int ChampGames, ChampWins, Games;
        public double K, D, A;
        public Image Icon;
    }

    static class Scout
    {
        public static Dictionary<int, string> Champs = new Dictionary<int, string>();

        public static void LoadChamps(Lcu lcu)
        {
            if (Champs.Count > 0) return;
            foreach (var c in J.A(lcu.Json("/lol-game-data/assets/v1/champion-summary.json")))
            {
                int id = J.I(J.G(c, "id")); if (id > 0) Champs[id] = J.S(J.G(c, "name"));
            }
        }

        // Players of the current game: from the client's game session (available from the loading screen),
        // falling back to the in-game live data once the game has loaded.
        public static List<Player> Collect(Lcu lcu, out long gameId)
        {
            var list = new List<Player>();
            var me = lcu.Json("/lol-summoner/v1/current-summoner");
            string myPuuid = J.S(J.G(me, "puuid"));
            var gd = J.G(lcu.Json("/lol-gameflow/v1/session"), "gameData");
            gameId = J.L(J.G(gd, "gameId"));
            var sel = J.A(J.G(gd, "playerChampionSelections"));
            int t = 0;
            foreach (var key in new[] { "teamOne", "teamTwo" })
            {
                foreach (var e in J.A(J.G(gd, key)))
                {
                    var p = new Player { Team = t, Puuid = J.S(J.G(e, "puuid")) };
                    if (p.Puuid == "") continue;
                    p.ChampId = J.I(J.G(e, "championId"));
                    if (p.ChampId == 0)
                        foreach (var s in sel)
                            if (J.S(J.G(s, "puuid")) == p.Puuid) p.ChampId = J.I(J.G(s, "championId"));
                    p.Name = J.S(J.G(e, "gameName")); p.Tag = J.S(J.G(e, "tagLine"));
                    if (p.Name == "") p.Name = J.S(J.G(e, "riotIdGameName"));
                    if (p.Name == "") p.Name = J.S(J.G(e, "summonerName"));
                    list.Add(p);
                }
                t++;
            }
            if (list.Count == 0)
            {
                // Fallback: live game data (works once the game has loaded)
                string myName = J.S(Lcu.Live("/liveclientdata/activeplayername"));
                foreach (var e in J.A(Lcu.Live("/liveclientdata/playerlist")))
                {
                    var p = new Player
                    {
                        Name = J.S(J.G(e, "riotIdGameName")), Tag = J.S(J.G(e, "riotIdTagLine")),
                        Team = J.S(J.G(e, "team")) == "ORDER" ? 0 : 1, Champ = J.S(J.G(e, "championName"))
                    };
                    if (p.Name == "") { var rid = J.S(J.G(e, "riotId")).Split('#'); p.Name = rid[0]; if (rid.Length > 1) p.Tag = rid[1]; }
                    var a = lcu.Json("/lol-summoner/v1/alias/lookup?gameName=" + Uri.EscapeDataString(p.Name) + "&tagLine=" + Uri.EscapeDataString(p.Tag));
                    p.Puuid = J.S(J.G(a, "puuid"));
                    foreach (var kv in Champs) if (kv.Value == p.Champ) p.ChampId = kv.Key;
                    list.Add(p);
                }
                if (gameId == 0 && list.Count > 0) gameId = 1;
            }
            int myTeam = 0;
            foreach (var p in list) if (p.Puuid != "" && p.Puuid == myPuuid) { p.Me = true; myTeam = p.Team; }
            foreach (var p in list)
            {
                p.Ally = p.Team == myTeam;
                if (p.Champ == "" && Champs.ContainsKey(p.ChampId)) p.Champ = Champs[p.ChampId];
            }
            return list;
        }

        public static void Fill(Lcu lcu, Player p)
        {
            try
            {
                if (p.Puuid != "" && (p.Name == "" || p.Tag == ""))
                {
                    var s = lcu.Json("/lol-summoner/v2/summoners/puuid/" + p.Puuid);
                    if (J.S(J.G(s, "gameName")) != "") { p.Name = J.S(J.G(s, "gameName")); p.Tag = J.S(J.G(s, "tagLine")); }
                }
                if (p.ChampId > 0)
                {
                    var b = lcu.Bytes("/lol-game-data/assets/v1/champion-icons/" + p.ChampId + ".png");
                    if (b != null) using (var ms = new MemoryStream(b)) using (var img = Image.FromStream(ms)) p.Icon = new Bitmap(img, 48, 48);
                }
                if (p.Puuid == "") return;
                var qm = J.G(lcu.Json("/lol-ranked/v1/ranked-stats/" + p.Puuid), "queueMap");
                var q = J.G(qm, "RANKED_SOLO_5x5");
                string tier = J.S(J.G(q, "tier"));
                if (tier == "" || tier == "NONE")
                {
                    var f = J.G(qm, "RANKED_FLEX_SR");
                    if (J.S(J.G(f, "tier")) != "" && J.S(J.G(f, "tier")) != "NONE") { q = f; tier = J.S(J.G(f, "tier")); p.QueueNote = "Flex"; }
                }
                p.Tier = (tier == "NONE") ? "" : tier;
                p.Div = J.S(J.G(q, "division")); if (p.Div == "NA") p.Div = "";
                p.LP = J.I(J.G(q, "leaguePoints")); p.W = J.I(J.G(q, "wins")); p.L = J.I(J.G(q, "losses"));

                var games = J.A(J.G(J.G(lcu.Json("/lol-match-history/v1/products/lol/" + p.Puuid + "/matches?begIndex=0&endIndex=19"), "games"), "games"))
                    .OrderByDescending(g => J.L(J.G(g, "gameCreation"))).ToList();
                double k = 0, d = 0, a = 0;
                foreach (var g in games)
                {
                    if (J.I(J.G(g, "gameDuration")) < 300) continue; // skip remakes
                    var part = J.A(J.G(g, "participants")).FirstOrDefault();
                    var st = J.G(part, "stats");
                    bool win = J.S(J.G(st, "win")) == "True";
                    if (p.Recent.Count < 10) p.Recent.Add(win);
                    p.Games++;
                    k += J.I(J.G(st, "kills")); d += J.I(J.G(st, "deaths")); a += J.I(J.G(st, "assists"));
                    if (J.I(J.G(part, "championId")) == p.ChampId) { p.ChampGames++; if (win) p.ChampWins++; }
                }
                if (p.Games > 0) { p.K = k / p.Games; p.D = d / p.Games; p.A = a / p.Games; }
            }
            catch { }
            finally { p.Loaded = true; }
        }
    }

    class ScoutForm : Form
    {
        public List<Player> Players = new List<Player>();
        public string Status = "";
        const int RowH = 62, HeadH = 44, Pad = 12;
        static readonly Color Bg = Color.FromArgb(14, 16, 22), Card = Color.FromArgb(24, 27, 36), CardMe = Color.FromArgb(34, 40, 58);
        static readonly Color Txt = Color.FromArgb(235, 238, 245), Sub = Color.FromArgb(130, 138, 156);
        static readonly Color Blue = Color.FromArgb(83, 131, 232), Red = Color.FromArgb(232, 64, 87), Win = Color.FromArgb(46, 204, 113);
        readonly Font fName = new Font("Segoe UI Semibold", 14f, GraphicsUnit.Pixel), fSmall = new Font("Segoe UI", 11.5f, GraphicsUnit.Pixel), fTiny = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel),
            fHead = new Font("Segoe UI Black", 13.5f, GraphicsUnit.Pixel), fRank = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
        public const int W = 1180, H = 44 + 5 * 62 + 12 + 16;
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        public ScoutForm()
        {
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual;
            TopMost = true; ShowInTaskbar = false; BackColor = Bg; DoubleBuffered = true; Opacity = 0.96;
            AutoScaleMode = AutoScaleMode.None; Size = new Size(W, H);
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - W) / 2, wa.Top + 30);
            Click += delegate { Hide(); };
            Text = "LoL Scout";
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 /*NOACTIVATE*/ | 0x80 /*TOOLWINDOW*/; return cp; }
        }
        protected override void OnPaint(PaintEventArgs e) { Render(e.Graphics, Width, Height); }

        static Color TierColor(string t)
        {
            switch (t)
            {
                case "IRON": return Color.FromArgb(110, 98, 92);
                case "BRONZE": return Color.FromArgb(148, 96, 64);
                case "SILVER": return Color.FromArgb(132, 150, 166);
                case "GOLD": return Color.FromArgb(205, 160, 64);
                case "PLATINUM": return Color.FromArgb(62, 170, 165);
                case "EMERALD": return Color.FromArgb(30, 170, 105);
                case "DIAMOND": return Color.FromArgb(96, 120, 230);
                case "MASTER": return Color.FromArgb(160, 80, 205);
                case "GRANDMASTER": return Color.FromArgb(215, 70, 70);
                case "CHALLENGER": return Color.FromArgb(245, 200, 110);
                default: return Color.FromArgb(58, 63, 75);
            }
        }
        static GraphicsPath Round(Rectangle r, int rad)
        {
            var g = new GraphicsPath(); int d = rad * 2;
            g.AddArc(r.X, r.Y, d, d, 180, 90); g.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            g.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); g.AddArc(r.X, r.Bottom - d, d, d, 90, 90); g.CloseFigure(); return g;
        }
        static string Cap(string s) { return s.Length == 0 ? s : s.Substring(0, 1) + s.Substring(1).ToLower(); }

        public void Render(Graphics g, int w, int h)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Bg);
            int cw = (w - Pad * 3) / 2;
            var allies = Players.Where(p => p.Ally).ToList(); var enemies = Players.Where(p => !p.Ally).ToList();
            DrawHeader(g, Pad, "YOUR TEAM", Blue, allies);
            DrawHeader(g, Pad * 2 + cw, "ENEMY TEAM", Red, enemies);
            using (var b = new SolidBrush(Sub)) g.DrawString("LoL Scout  ·  " + Status + "  ·  Ctrl+Shift+Space show/hide  ·  click to close", fTiny, b, Pad, h - 18);
            for (int i = 0; i < 5; i++)
            {
                if (i < allies.Count) DrawRow(g, new Rectangle(Pad, HeadH + i * RowH, cw, RowH - 6), allies[i], Blue);
                if (i < enemies.Count) DrawRow(g, new Rectangle(Pad * 2 + cw, HeadH + i * RowH, cw, RowH - 6), enemies[i], Red);
            }
        }
        void DrawHeader(Graphics g, int x, string title, Color c, List<Player> team)
        {
            using (var b = new SolidBrush(c)) { g.FillRectangle(b, x, 14, 4, 18); g.DrawString(title, fHead, b, x + 10, 13); }
            var ranked = team.Where(p => p.Tier != "").ToList();
            if (ranked.Count > 0)
            {
                string[] order = { "IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND", "MASTER", "GRANDMASTER", "CHALLENGER" };
                double avg = ranked.Average(p => Array.IndexOf(order, p.Tier));
                using (var b = new SolidBrush(Sub)) g.DrawString("avg " + Cap(order[(int)Math.Round(avg)]), fSmall, b, x + 120, 16);
            }
        }
        void DrawRow(Graphics g, Rectangle r, Player p, Color side)
        {
            using (var path = Round(r, 8)) using (var b = new SolidBrush(p.Me ? CardMe : Card)) g.FillPath(b, path);
            using (var b = new SolidBrush(side)) g.FillRectangle(b, r.X, r.Y + 10, 3, r.Height - 20);
            // champion icon
            var ir = new Rectangle(r.X + 10, r.Y + 4, 48, 48);
            if (p.Icon != null)
            {
                using (var clip = Round(ir, 10)) { var st = g.Save(); g.SetClip(clip); g.DrawImage(p.Icon, ir); g.Restore(st); }
            }
            else using (var path = Round(ir, 10)) using (var b = new SolidBrush(Color.FromArgb(40, 44, 56))) g.FillPath(b, path);
            // name + champion
            int nx = r.X + 68;
            using (var tb = new SolidBrush(Txt)) using (var sb = new SolidBrush(Sub))
            {
                var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                string nm = p.Name == "" ? "?" : p.Name;
                var nsz = g.MeasureString(nm, fName);
                float nw = Math.Min(nsz.Width, 130);
                g.DrawString(nm, fName, tb, new RectangleF(nx, r.Y + 6, 130, 22), fmt);
                if (p.Tag != "") g.DrawString("#" + p.Tag, fSmall, sb, new RectangleF(nx + nw + 2, r.Y + 8, 168 - nw - 2, 18), fmt);
                string line2 = p.Champ;
                g.DrawString(line2, fSmall, sb, nx, r.Y + 30);
                if (p.ChampGames > 0)
                {
                    float cx = nx + g.MeasureString(line2, fSmall).Width;
                    int pct = 100 * p.ChampWins / p.ChampGames;
                    using (var cb = new SolidBrush(pct >= 50 ? Win : Red))
                        g.DrawString("  " + p.ChampGames + "G " + pct + "%", fSmall, cb, cx, r.Y + 30);
                }
            }
            if (!p.Loaded) { using (var sb = new SolidBrush(Sub)) g.DrawString("loading…", fSmall, sb, r.X + 300, r.Y + 20); return; }
            // rank pill
            int rx = r.X + 236;
            var pill = new Rectangle(rx, r.Y + 7, 124, 20);
            using (var path = Round(pill, 9)) using (var b = new SolidBrush(TierColor(p.Tier))) g.FillPath(b, path);
            string rank = p.Tier == "" ? "UNRANKED" : (p.Tier + (p.Div != "" ? " " + p.Div : ""));
            using (var b = new SolidBrush(p.Tier == "CHALLENGER" || p.Tier == "GOLD" ? Color.FromArgb(30, 24, 10) : Color.White))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(rank, fRank, b, pill, sf);
            }
            if (p.Tier != "")
            {
                int tot = p.W + p.L; int wr = tot > 0 ? 100 * p.W / tot : 0;
                using (var sb = new SolidBrush(Sub)) g.DrawString(p.LP + " LP · " + p.W + "W " + p.L + "L", fSmall, sb, rx, r.Y + 31);
                using (var wb = new SolidBrush(wr >= 50 ? Win : Red)) g.DrawString(wr + "%", fRank, wb, rx + 104, r.Y + 32);
                if (p.QueueNote != "") using (var sb = new SolidBrush(Sub)) g.DrawString(p.QueueNote, fTiny, sb, rx + 128, r.Y + 11);
            }
            // last 10 games + KDA
            int dx = r.X + 392;
            using (var sb = new SolidBrush(Sub)) g.DrawString("LAST " + p.Recent.Count, fTiny, sb, dx, r.Y + 7);
            for (int i = 0; i < p.Recent.Count; i++)
                using (var b = new SolidBrush(p.Recent[i] ? Win : Red)) g.FillEllipse(b, dx + 46 + i * 11, r.Y + 11, 8, 8);
            if (p.Games > 0)
            {
                double kda = (p.K + p.A) / Math.Max(1.0, p.D);
                using (var sb = new SolidBrush(Sub)) g.DrawString(string.Format(Inv, "{0:0.0} / {1:0.0} / {2:0.0}", p.K, p.D, p.A), fSmall, sb, dx, r.Y + 31);
                using (var kb = new SolidBrush(kda >= 3 ? Win : kda >= 2 ? Txt : Red)) g.DrawString(string.Format(Inv, "{0:0.00} KDA", kda), fRank, kb, dx + 104, r.Y + 32);
            }
            else using (var sb = new SolidBrush(Sub)) g.DrawString("no recent games", fSmall, sb, dx, r.Y + 31);
        }
    }

    class HotkeyWindow : NativeWindow
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        public Action Pressed;
        public HotkeyWindow() { CreateHandle(new CreateParams()); RegisterHotKey(Handle, 1, 0x2 | 0x4 | 0x4000, 0x20); } // Ctrl+Shift+Space
        protected override void WndProc(ref Message m) { if (m.Msg == 0x0312 && Pressed != null) Pressed(); base.WndProc(ref m); }
    }

    class App : ApplicationContext
    {
        readonly NotifyIcon tray; readonly System.Windows.Forms.Timer timer; readonly ScoutForm form; readonly HotkeyWindow hk;
        long current; volatile bool busy; bool autoHidden;

        public void UiToggle() { try { form.BeginInvoke((Action)Toggle); } catch { } }

        public App()
        {
            form = new ScoutForm(); var h = form.Handle;
            hk = new HotkeyWindow { Pressed = Toggle };
            var bmp = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                using (var b = new SolidBrush(Color.FromArgb(83, 131, 232))) g.FillEllipse(b, 0, 0, 15, 15);
                using (var f = new Font("Segoe UI", 8f, FontStyle.Bold)) g.DrawString("S", f, Brushes.White, 2.5f, 0.5f);
            }
            var menu = new ContextMenuStrip();
            menu.Items.Add("Show / hide   (Ctrl+Shift+Space)", null, delegate { Toggle(); });
            menu.Items.Add("Exit LoL Scout", null, delegate { tray.Visible = false; Application.Exit(); });
            tray = new NotifyIcon { Icon = Icon.FromHandle(bmp.GetHicon()), Text = "LoL Scout - waiting for a game", Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Toggle(); };
            timer = new System.Windows.Forms.Timer { Interval = 4000 };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        public void Toggle()
        {
            if (form.Visible) form.Hide();
            else if (form.Players.Count > 0) { form.Show(); form.Invalidate(); }
            else tray.ShowBalloonTip(2500, "LoL Scout", "No game yet - I will pop up by myself on the loading screen.", ToolTipIcon.Info);
        }

        void Tick()
        {
            var procs = Process.GetProcessesByName("League of Legends");
            bool inGame = procs.Length > 0; foreach (var p in procs) p.Dispose();
            if (!inGame)
            {
                if (current != 0)
                {
                    current = 0; autoHidden = false; form.Hide();
                    foreach (var p in form.Players) if (p.Icon != null) p.Icon.Dispose();
                    form.Players = new List<Player>(); tray.Text = "LoL Scout - waiting for a game";
                    GC.Collect();
                }
                return;
            }
            if (current == 0 && !busy) { busy = true; ThreadPool.QueueUserWorkItem(delegate { Load(); }); return; }
            // Hide automatically once the match has actually started (after the loading screen).
            if (current != 0 && !autoHidden && form.Visible && !busy)
            {
                busy = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    double t = 0; double.TryParse(J.S(J.G(Lcu.Live("/liveclientdata/gamestats"), "gameTime")), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out t);
                    if (t > 20) form.BeginInvoke((Action)delegate { autoHidden = true; form.Hide(); });
                    busy = false;
                });
            }
        }

        void Load()
        {
            try
            {
                var lcu = Lcu.Open(); if (lcu == null) return;
                Scout.LoadChamps(lcu);
                long gid; var players = Scout.Collect(lcu, out gid);
                if (players.Count == 0 || gid == 0) return;
                form.BeginInvoke((Action)delegate
                {
                    current = gid; form.Players = players; form.Status = "loading players…";
                    tray.Text = "LoL Scout - in game"; form.Show(); form.Invalidate();
                });
                int left = players.Count;
                using (var done = new ManualResetEvent(false))
                {
                    foreach (var p in players)
                    {
                        var pp = p;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            Scout.Fill(lcu, pp);
                            try { form.BeginInvoke((Action)delegate { form.Invalidate(); }); } catch { }
                            if (Interlocked.Decrement(ref left) == 0) done.Set();
                        });
                    }
                    done.WaitOne(60000);
                }
                form.BeginInvoke((Action)delegate { form.Status = "ready"; form.Invalidate(); });
            }
            catch { }
            finally { busy = false; }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.ServerCertificateValidationCallback = (s, c, ch, e) =>
            {
                var rq = s as HttpWebRequest; return rq != null && rq.RequestUri.Host == "127.0.0.1";
            };
            if (args.Length == 2 && args[0] == "--render") { RenderTest(args[1]); return; }
            if (args.Length == 2 && args[0] == "--demo") { RenderDemo(args[1]); return; }
            bool fresh;
            using (var m = new Mutex(true, "LolScout_single_instance", out fresh))
            {
                var toggleEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "LolScout_toggle");
                if (!fresh) { toggleEvt.Set(); return; }
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                var app = new App();
                var waiter = new Thread(() => { while (true) { toggleEvt.WaitOne(); app.UiToggle(); } }) { IsBackground = true };
                waiter.Start();
                Application.Run(app);
            }
        }

        // Demo mode: made-up players and stats (champion icons come from the local client) - used for README screenshots.
        static void RenderDemo(string outFile)
        {
            var lcu = Lcu.Open(); if (lcu == null) { Console.WriteLine("League client not running"); return; }
            Scout.LoadChamps(lcu);
            var rnd = new Random(7);
            object[][] rows = {
                new object[]{"TopGapEnjoyer","EUW",164,"DIAMOND","IV",43,58,53}, new object[]{"JungleDiff","EUW",154,"EMERALD","I",76,112,98},
                new object[]{"ZeriMain2026","EUW",221,"DIAMOND","III",12,40,31}, new object[]{"MidOrFeed","1337",42,"PLATINUM","II",55,33,37},
                new object[]{"HookCity","SUP",12,"EMERALD","III",20,201,189}, new object[]{"QuinnHD","TOP",133,"MASTER","",112,150,121},
                new object[]{"Perseverance","EUW",233,"DIAMOND","II",68,77,70}, new object[]{"AscendedKayle","EUW",10,"EMERALD","II",5,61,66},
                new object[]{"ResetQueen","BLNK",55,"DIAMOND","IV",90,80,72}, new object[]{"BurnItAll","EUW",63,"","",0,0,0} };
            var players = new List<Player>();
            for (int i = 0; i < 10; i++)
            {
                var r = rows[i];
                var p = new Player { Name = (string)r[0], Tag = (string)r[1], ChampId = (int)r[2], Tier = (string)r[3], Div = (string)r[4],
                    LP = (int)r[5], W = (int)r[6], L = (int)r[7], Team = i < 5 ? 0 : 1, Ally = i < 5, Me = i == 0, Loaded = true };
                p.Champ = Scout.Champs.ContainsKey(p.ChampId) ? Scout.Champs[p.ChampId] : "";
                var b = lcu.Bytes("/lol-game-data/assets/v1/champion-icons/" + p.ChampId + ".png");
                if (b != null) using (var ms = new MemoryStream(b)) using (var img = Image.FromStream(ms)) p.Icon = new Bitmap(img, 48, 48);
                for (int g = 0; g < 10; g++) p.Recent.Add(rnd.NextDouble() < 0.52);
                p.Games = 20; p.K = 3 + rnd.NextDouble() * 6; p.D = 3 + rnd.NextDouble() * 4; p.A = 4 + rnd.NextDouble() * 10;
                p.ChampGames = rnd.Next(0, 9); p.ChampWins = p.ChampGames == 0 ? 0 : rnd.Next(0, p.ChampGames + 1);
                players.Add(p);
            }
            var f = new ScoutForm { Players = players, Status = "ready" };
            using (var bmp = new Bitmap(ScoutForm.W, ScoutForm.H))
            {
                using (var g = Graphics.FromImage(bmp)) f.Render(g, ScoutForm.W, ScoutForm.H);
                bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine("rendered " + outFile);
        }

        // Test mode: draws the window with the logged-in account's data (repeated) into a PNG.
        static void RenderTest(string outFile)
        {
            var lcu = Lcu.Open(); if (lcu == null) { Console.WriteLine("League client not running"); return; }
            Scout.LoadChamps(lcu);
            var me = lcu.Json("/lol-summoner/v1/current-summoner");
            int[] champs = { 164, 154, 221, 42, 12, 133, 233, 10, 55, 63 };
            var players = new List<Player>();
            for (int i = 0; i < 10; i++)
            {
                var p = new Player { Puuid = J.S(J.G(me, "puuid")), ChampId = champs[i], Team = i < 5 ? 0 : 1, Ally = i < 5, Me = i == 0 };
                p.Champ = Scout.Champs.ContainsKey(p.ChampId) ? Scout.Champs[p.ChampId] : "";
                Scout.Fill(lcu, p); players.Add(p);
            }
            var f = new ScoutForm { Players = players, Status = "ready" };
            using (var bmp = new Bitmap(ScoutForm.W, ScoutForm.H))
            {
                using (var g = Graphics.FromImage(bmp)) f.Render(g, ScoutForm.W, ScoutForm.H);
                bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine("rendered " + outFile);
        }
    }
}

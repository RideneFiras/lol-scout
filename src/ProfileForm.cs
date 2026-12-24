// Profile browser: your profile + recent games, click a game to see the 10 players, click a player to open their profile.
// Opens only when you ask for it (no game running) and frees everything when closed.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace LolScout
{
    // Icon cache for the profile browser. Paint code only reads the cache; loading happens on a background thread.
    static class Assets
    {
        static readonly Dictionary<string, Image> cache = new Dictionary<string, Image>();
        public static readonly Dictionary<int, string> ItemPath = new Dictionary<int, string>();

        public static void LoadItems(Lcu lcu)
        {
            lock (ItemPath)
            {
                if (ItemPath.Count > 0) return;
                foreach (var it in J.A(lcu.Json("/lol-game-data/assets/v1/items.json")))
                {
                    int id = J.I(J.G(it, "id")); string ip = J.S(J.G(it, "iconPath"));
                    if (id > 0 && ip != "") ItemPath[id] = ip;
                }
            }
        }
        static string Key(string path, int size) { return path + "@" + size; }
        public static Image Peek(string path, int size)
        {
            if (path == null) return null;
            lock (cache) { Image i; return cache.TryGetValue(Key(path, size), out i) ? i : null; }
        }
        public static void Fetch(Lcu lcu, string path, int size)
        {
            if (path == null) return;
            string k = Key(path, size);
            lock (cache) { if (cache.ContainsKey(k)) return; }
            Image img = null;
            var b = lcu.Bytes(path);
            if (b != null) try { using (var ms = new MemoryStream(b)) using (var raw = Image.FromStream(ms)) img = new Bitmap(raw, size, size); } catch { }
            lock (cache) cache[k] = img;
        }
        public static string ChampPath(int id) { return id > 0 ? "/lol-game-data/assets/v1/champion-icons/" + id + ".png" : null; }
        public static string ItemIcon(int id) { string p; return ItemPath.TryGetValue(id, out p) ? p : null; }
        public static string SpellIcon(int id) { string p; return Scout.SpellPath.TryGetValue(id, out p) ? p : null; }
        public static string ProfileIcon(int id) { return "/lol-game-data/assets/v1/profile-icons/" + id + ".jpg"; }
        public static void Clear()
        {
            lock (cache) { foreach (var i in cache.Values) if (i != null) i.Dispose(); cache.Clear(); }
        }
    }

    class GameRow
    {
        public long Id, Created; public int Queue, Duration, Champ, S1, S2, K, D, A, CS; public bool Win, Remake;
        public int[] Items = new int[7];
    }
    class ProfileData
    {
        public string Puuid = "", Name = "", Tag = "", Tier = "", Div = "", FlexTier = "", FlexDiv = "";
        public int Level, IconId, LP, W, L, FlexLP;
        public List<GameRow> Games = new List<GameRow>();
    }
    class Part
    {
        public string Puuid = "", Name = "", Tag = ""; public int Team, Champ, S1, S2, K, D, A, CS, Dmg; public bool Win, Me;
        public string Tier = "", Rank = ""; // current rank (not the rank at the time of the game: Riot doesn't keep that)
        public int[] Items = new int[7];
    }
    class GameDetail
    {
        public long Id, Created; public int Queue, Duration; public List<Part> Parts = new List<Part>();
    }

    static class Data
    {
        public static string Queue(int q)
        {
            switch (q)
            {
                case 420: return "Ranked Solo"; case 440: return "Ranked Flex"; case 400: return "Normal Draft"; case 430: return "Normal Blind";
                case 490: return "Quickplay"; case 480: return "Swiftplay"; case 450: return "ARAM"; case 2400: return "ARAM: Mayhem"; case 1700: case 1710: return "Arena";
                case 900: case 1900: return "URF"; case 0: return "Custom"; default: return "Other mode";
            }
        }
        public static string Ago(long ms)
        {
            var t = DateTime.Now - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime();
            if (t.TotalMinutes < 60) return (int)Math.Max(1, t.TotalMinutes) + " min ago";
            if (t.TotalHours < 24) return (int)t.TotalHours + " h ago";
            return (int)t.TotalDays + " days ago";
        }
        static void Items(object st, int[] dst) { for (int i = 0; i < 7; i++) dst[i] = J.I(J.G(st, "item" + i)); }

        public static ProfileData Profile(Lcu lcu, string puuid, bool me)
        {
            var d = new ProfileData { Puuid = puuid };
            var s = me ? lcu.Json("/lol-summoner/v1/current-summoner") : lcu.Json("/lol-summoner/v2/summoners/puuid/" + puuid);
            d.Name = J.S(J.G(s, "gameName")); d.Tag = J.S(J.G(s, "tagLine"));
            d.Level = J.I(J.G(s, "summonerLevel")); d.IconId = J.I(J.G(s, "profileIconId"));
            var qm = J.G(lcu.Json("/lol-ranked/v1/ranked-stats/" + puuid), "queueMap");
            var q = J.G(qm, "RANKED_SOLO_5x5"); var f = J.G(qm, "RANKED_FLEX_SR");
            d.Tier = J.S(J.G(q, "tier")); if (d.Tier == "NONE") d.Tier = "";
            d.Div = J.S(J.G(q, "division")); if (d.Div == "NA") d.Div = "";
            d.LP = J.I(J.G(q, "leaguePoints")); d.W = J.I(J.G(q, "wins")); d.L = J.I(J.G(q, "losses"));
            d.FlexTier = J.S(J.G(f, "tier")); if (d.FlexTier == "NONE") d.FlexTier = "";
            d.FlexDiv = J.S(J.G(f, "division")); if (d.FlexDiv == "NA") d.FlexDiv = ""; d.FlexLP = J.I(J.G(f, "leaguePoints"));
            object mh = null;
            for (int t = 0; t < 3 && mh == null; t++) { if (t > 0) Thread.Sleep(1500 * t); mh = lcu.Json("/lol-match-history/v1/products/lol/" + puuid + "/matches?begIndex=0&endIndex=19"); }
            foreach (var g in J.A(J.G(J.G(mh, "games"), "games")).OrderByDescending(g => J.L(J.G(g, "gameCreation"))))
            {
                var pa = J.A(J.G(g, "participants")).FirstOrDefault(); var st = J.G(pa, "stats");
                var r = new GameRow
                {
                    Id = J.L(J.G(g, "gameId")), Created = J.L(J.G(g, "gameCreation")), Queue = J.I(J.G(g, "queueId")), Duration = J.I(J.G(g, "gameDuration")),
                    Champ = J.I(J.G(pa, "championId")), S1 = J.I(J.G(pa, "spell1Id")), S2 = J.I(J.G(pa, "spell2Id")),
                    K = J.I(J.G(st, "kills")), D = J.I(J.G(st, "deaths")), A = J.I(J.G(st, "assists")),
                    CS = J.I(J.G(st, "totalMinionsKilled")) + J.I(J.G(st, "neutralMinionsKilled")), Win = J.S(J.G(st, "win")) == "True"
                };
                r.Remake = r.Duration < 300; Items(st, r.Items);
                d.Games.Add(r);
            }
            return d;
        }

        public static GameDetail Game(Lcu lcu, long id, string myPuuid)
        {
            var det = lcu.Json("/lol-match-history/v1/games/" + id);
            var g = new GameDetail { Id = id, Created = J.L(J.G(det, "gameCreation")), Queue = J.I(J.G(det, "queueId")), Duration = J.I(J.G(det, "gameDuration")) };
            var ids = J.A(J.G(det, "participantIdentities"));
            foreach (var pa in J.A(J.G(det, "participants")))
            {
                int pid = J.I(J.G(pa, "participantId"));
                var who = J.G(ids.FirstOrDefault(x => J.I(J.G(x, "participantId")) == pid), "player");
                var st = J.G(pa, "stats");
                var p = new Part
                {
                    Puuid = J.S(J.G(who, "puuid")), Name = J.S(J.G(who, "gameName")), Tag = J.S(J.G(who, "tagLine")),
                    Team = J.I(J.G(pa, "teamId")), Champ = J.I(J.G(pa, "championId")), S1 = J.I(J.G(pa, "spell1Id")), S2 = J.I(J.G(pa, "spell2Id")),
                    K = J.I(J.G(st, "kills")), D = J.I(J.G(st, "deaths")), A = J.I(J.G(st, "assists")),
                    CS = J.I(J.G(st, "totalMinionsKilled")) + J.I(J.G(st, "neutralMinionsKilled")),
                    Dmg = J.I(J.G(st, "totalDamageDealtToChampions")), Win = J.S(J.G(st, "win")) == "True"
                };
                if (p.Name == "") p.Name = J.S(J.G(who, "summonerName"));
                p.Me = p.Puuid == myPuuid; Items(st, p.Items);
                g.Parts.Add(p);
            }
            return g;
        }

        // Short current rank like "D4 · 39 LP", "Master 120 LP" or "Unranked". Flex games show the flex rank.
        static readonly Dictionary<string, string[]> rankCache = new Dictionary<string, string[]>();
        public static void Rank(Lcu lcu, Part p, bool flex)
        {
            string key = p.Puuid + (flex ? "/flex" : "");
            string[] c;
            lock (rankCache) if (rankCache.TryGetValue(key, out c)) { p.Tier = c[0]; p.Rank = c[1]; return; }
            var qm = J.G(lcu.Json("/lol-ranked/v1/ranked-stats/" + p.Puuid), "queueMap");
            if (qm == null) return; // lookup failed: leave blank, may retry next time
            var q = J.G(qm, flex ? "RANKED_FLEX_SR" : "RANKED_SOLO_5x5");
            string tier = J.S(J.G(q, "tier")), div = J.S(J.G(q, "division")); int lp = J.I(J.G(q, "leaguePoints"));
            if (tier == "NONE") tier = "";
            string[] apex = { "MASTER", "GRANDMASTER", "CHALLENGER" };
            string divNum = div == "I" ? "1" : div == "II" ? "2" : div == "III" ? "3" : div == "IV" ? "4" : "";
            string txt = tier == "" ? "Unranked" : apex.Contains(tier) ? tier.Substring(0, 1) + tier.Substring(1).ToLower() + " " + lp + " LP" : tier.Substring(0, 1) + divNum + " · " + lp + " LP";
            if (tier != "" && flex) txt += " flex";
            p.Tier = tier; p.Rank = txt;
            lock (rankCache) rankCache[key] = new[] { tier, txt };
        }
    }

    class ProfileForm : Form
    {
        const int Wd = 900, Ht = 880;
        static readonly Color Bg = Color.FromArgb(14, 16, 22), Card = Color.FromArgb(24, 27, 36), Hover = Color.FromArgb(36, 41, 56);
        static readonly Color Txt = Color.FromArgb(235, 238, 245), Sub = Color.FromArgb(130, 138, 156);
        static readonly Color WinC = Color.FromArgb(46, 204, 113), LossC = Color.FromArgb(232, 64, 87), Blue = Color.FromArgb(83, 131, 232);
        readonly Font fBig = new Font("Segoe UI Semibold", 22f, GraphicsUnit.Pixel), fName = new Font("Segoe UI Semibold", 14f, GraphicsUnit.Pixel),
            fSmall = new Font("Segoe UI", 12f, GraphicsUnit.Pixel), fBold = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel),
            fTiny = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel), fHead = new Font("Segoe UI Black", 13f, GraphicsUnit.Pixel),
            fUnder = new Font("Segoe UI Semibold", 14f, FontStyle.Underline, GraphicsUnit.Pixel);
        int hoverIdx = -1;
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        readonly Lcu lcu; readonly string myPuuid;
        readonly Stack<Action> back = new Stack<Action>();
        readonly Dictionary<string, ProfileData> profiles = new Dictionary<string, ProfileData>();
        readonly Dictionary<long, GameDetail> games = new Dictionary<long, GameDetail>();
        ProfileData profile; GameDetail game; string loading = "";
        int scroll; Point mouse = new Point(-1, -1); Point dragFrom;
        readonly List<KeyValuePair<Rectangle, Action>> clicks = new List<KeyValuePair<Rectangle, Action>>();

        public ProfileForm(Lcu lcu, string myPuuid) : this(lcu, myPuuid, true) { }
        ProfileForm(Lcu lcu, string myPuuid, bool autoLoad)
        {
            this.lcu = lcu; this.myPuuid = myPuuid;
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.None;
            Size = new Size(Wd, Math.Min(Ht, Screen.PrimaryScreen.WorkingArea.Height - 20)); BackColor = Bg; DoubleBuffered = true;
            Text = "LoL Scout"; KeyPreview = true; ShowInTaskbar = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); if (e.KeyCode == Keys.Back) GoBack(); };
            MouseMove += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && dragFrom.Y < 40) { Location = new Point(Location.X + e.X - dragFrom.X, Location.Y + e.Y - dragFrom.Y); return; }
                mouse = e.Location;
                int idx = clicks.FindIndex(c => c.Key.Contains(e.Location));
                if (idx != hoverIdx) { hoverIdx = idx; Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); } // repaint only when the hovered item changes
            };
            MouseDown += (s, e) => { dragFrom = e.Location; };
            MouseUp += (s, e) => { if (e.Button == MouseButtons.Left) foreach (var c in clicks.ToList()) if (c.Key.Contains(e.Location)) { c.Value(); break; } };
            MouseWheel += (s, e) => { if (profile != null && game == null) { scroll = Math.Max(0, Math.Min(Math.Max(0, profile.Games.Count - 12), scroll - Math.Sign(e.Delta) * 2)); Invalidate(); } };
            if (autoLoad) ShowProfile(myPuuid, false);
        }

        // Screenshot mode for the README: renders your profile (and the newest game) to PNG files.
        public static void RenderShots(Lcu lcu, string me, string profileFile, string gameFile)
        {
            Scout.LoadChamps(lcu); Assets.LoadItems(lcu);
            var f = new ProfileForm(lcu, me, false);
            var d = Data.Profile(lcu, me, true);
            Assets.Fetch(lcu, Assets.ProfileIcon(d.IconId), 72);
            foreach (var gr in d.Games)
            {
                Assets.Fetch(lcu, Assets.ChampPath(gr.Champ), 32); Assets.Fetch(lcu, Assets.SpellIcon(gr.S1), 15); Assets.Fetch(lcu, Assets.SpellIcon(gr.S2), 15);
                foreach (var it in gr.Items) if (it > 0) Assets.Fetch(lcu, Assets.ItemIcon(it), 24);
            }
            foreach (var c in d.Games.GroupBy(x => x.Champ)) Assets.Fetch(lcu, Assets.ChampPath(c.Key), 36);
            f.profile = d; f.mouse = new Point(300, 230);
            Snap(f, profileFile);
            var first = d.Games.FirstOrDefault(x => !x.Remake);
            if (first != null && gameFile != null)
            {
                var gm = Data.Game(lcu, first.Id, me);
                foreach (var p in gm.Parts)
                {
                    Assets.Fetch(lcu, Assets.ChampPath(p.Champ), 34); Assets.Fetch(lcu, Assets.SpellIcon(p.S1), 16); Assets.Fetch(lcu, Assets.SpellIcon(p.S2), 16);
                    foreach (var it in p.Items) if (it > 0) Assets.Fetch(lcu, Assets.ItemIcon(it), 24);
                }
                foreach (var p in gm.Parts) if (p.Puuid != "") Data.Rank(lcu, p, gm.Queue == 440);
                // hide other players' names in the screenshot
                int n = 1; foreach (var p in gm.Parts) if (!p.Me) { n++; p.Name = "Player " + n; p.Tag = "•••"; }
                f.back.Push(() => { }); f.game = gm; f.mouse = new Point(-1, -1);
                Snap(f, gameFile);
            }
        }
        static void Snap(ProfileForm f, string file)
        {
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                using (var g = Graphics.FromImage(bmp)) f.OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, f.Width, f.Height)));
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        void GoBack() { if (back.Count > 0) back.Pop()(); }

        void ShowProfile(string puuid, bool pushBack)
        {
            if (pushBack) { var pp = profile; var pg = game; var ps = scroll; back.Push(() => { profile = pp; game = pg; scroll = ps; Invalidate(); }); }
            game = null; scroll = 0;
            ProfileData cached;
            if (profiles.TryGetValue(puuid, out cached)) { profile = cached; Invalidate(); return; }
            profile = null; loading = "Loading profile…"; Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                ProfileData d = null;
                try
                {
                    Scout.LoadChamps(lcu); Assets.LoadItems(lcu);
                    d = Data.Profile(lcu, puuid, puuid == myPuuid);
                    Assets.Fetch(lcu, Assets.ProfileIcon(d.IconId), 72);
                    foreach (var g in d.Games)
                    {
                        Assets.Fetch(lcu, Assets.ChampPath(g.Champ), 32);
                        Assets.Fetch(lcu, Assets.SpellIcon(g.S1), 15); Assets.Fetch(lcu, Assets.SpellIcon(g.S2), 15);
                        foreach (var it in g.Items) if (it > 0) Assets.Fetch(lcu, Assets.ItemIcon(it), 24);
                    }
                    foreach (var c in d.Games.GroupBy(x => x.Champ)) Assets.Fetch(lcu, Assets.ChampPath(c.Key), 36);
                }
                catch { }
                SafeInvoke(() => { if (d != null) { profiles[puuid] = d; profile = d; } loading = d == null ? "Couldn't load this profile." : ""; Invalidate(); });
            });
        }

        void ShowGame(long id)
        {
            var pp = profile; var ps = scroll; back.Push(() => { profile = pp; game = null; scroll = ps; Invalidate(); });
            GameDetail cached;
            if (games.TryGetValue(id, out cached)) { game = cached; Invalidate(); return; }
            game = null; profile = null; loading = "Loading game…"; Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                GameDetail g = null;
                try
                {
                    g = Data.Game(lcu, id, myPuuid);
                    foreach (var p in g.Parts)
                    {
                        Assets.Fetch(lcu, Assets.ChampPath(p.Champ), 34);
                        Assets.Fetch(lcu, Assets.SpellIcon(p.S1), 16); Assets.Fetch(lcu, Assets.SpellIcon(p.S2), 16);
                        foreach (var it in p.Items) if (it > 0) Assets.Fetch(lcu, Assets.ItemIcon(it), 24);
                    }
                }
                catch { }
                SafeInvoke(() => { if (g != null && g.Parts.Count > 0) { games[id] = g; game = g; loading = ""; } else loading = "Couldn't load this game."; Invalidate(); });
                if (g == null) return;
                // Ranks arrive one by one after the game is on screen (Riot throttles bursts: 3 at a time).
                bool flex = g.Queue == 440;
                using (var gate = new SemaphoreSlim(3))
                {
                    var jobs = g.Parts.Where(p => p.Puuid != "").Select(p => new Thread(() =>
                    {
                        gate.Wait();
                        try { Data.Rank(lcu, p, flex); } catch { }
                        finally { gate.Release(); }
                        SafeInvoke(Invalidate);
                    }) { IsBackground = true }).ToList();
                    jobs.ForEach(t => t.Start()); jobs.ForEach(t => t.Join());
                }
            });
        }

        void SafeInvoke(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }

        // ---------- drawing ----------
        static GraphicsPath Round(Rectangle r, int rad)
        {
            var g = new GraphicsPath(); int d = rad * 2;
            g.AddArc(r.X, r.Y, d, d, 180, 90); g.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            g.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); g.AddArc(r.X, r.Bottom - d, d, d, 90, 90); g.CloseFigure(); return g;
        }
        void Img(Graphics g, string path, int size, int x, int y, int rad)
        {
            var r = new Rectangle(x, y, size, size);
            var img = Assets.Peek(path, size);
            using (var clip = Round(r, rad))
            {
                if (img != null) { var st = g.Save(); g.SetClip(clip); g.DrawImage(img, r); g.Restore(st); }
                else using (var b = new SolidBrush(Color.FromArgb(36, 40, 52))) g.FillPath(b, clip);
            }
        }
        void Txt2(Graphics g, string s, Font f, Color c, float x, float y) { using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y); }
        void Hit(Rectangle r, Action a) { clicks.Add(new KeyValuePair<Rectangle, Action>(r, a)); }
        bool Hovered(Rectangle r) { return r.Contains(mouse); }
        static Color TierColor(string t)
        {
            switch (t)
            {
                case "IRON": return Color.FromArgb(110, 98, 92); case "BRONZE": return Color.FromArgb(148, 96, 64);
                case "SILVER": return Color.FromArgb(132, 150, 166); case "GOLD": return Color.FromArgb(205, 160, 64);
                case "PLATINUM": return Color.FromArgb(62, 170, 165); case "EMERALD": return Color.FromArgb(30, 170, 105);
                case "DIAMOND": return Color.FromArgb(96, 120, 230); case "MASTER": return Color.FromArgb(160, 80, 205);
                case "GRANDMASTER": return Color.FromArgb(215, 70, 70); case "CHALLENGER": return Color.FromArgb(245, 200, 110);
                default: return Color.FromArgb(58, 63, 75);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Bg); clicks.Clear();
            // top bar
            using (var b = new SolidBrush(Color.FromArgb(20, 23, 31))) g.FillRectangle(b, 0, 0, Width, 40);
            Txt2(g, "LoL Scout", fHead, Blue, 16, 11);
            if (back.Count > 0)
            {
                var br = new Rectangle(110, 7, 70, 26);
                using (var p = Round(br, 8)) using (var b = new SolidBrush(Hovered(br) ? Hover : Card)) g.FillPath(b, p);
                Txt2(g, "‹  Back", fBold, Txt, 122, 12); Hit(br, GoBack);
            }
            var hr = new Rectangle(196, 7, 90, 26);
            if (profile == null || profile.Puuid != myPuuid || game != null)
            {
                using (var p = Round(hr, 8)) using (var b = new SolidBrush(Hovered(hr) ? Hover : Card)) g.FillPath(b, p);
                Txt2(g, "My profile", fBold, Txt, 208, 12); Hit(hr, () => ShowProfile(myPuuid, true));
            }
            var xr = new Rectangle(Width - 40, 6, 28, 28);
            if (Hovered(xr)) using (var b = new SolidBrush(LossC)) g.FillEllipse(b, xr);
            Txt2(g, "✕", fName, Txt, Width - 33, 11); Hit(xr, Close);
            Txt2(g, "Esc close · Backspace back", fTiny, Sub, Width - 200, 14);

            if (loading != "" ) { Txt2(g, loading, fName, Sub, 30, 70); return; }
            if (game != null) DrawGame(g); else if (profile != null) DrawProfile(g);
        }

        void DrawProfile(Graphics g)
        {
            var d = profile;
            Img(g, Assets.ProfileIcon(d.IconId), 72, 24, 56, 14);
            Txt2(g, d.Name, fBig, Txt, 110, 54);
            float nw = g.MeasureString(d.Name, fBig).Width;
            Txt2(g, "#" + d.Tag, fName, Sub, 110 + nw, 62);
            Txt2(g, "Level " + d.Level, fSmall, Sub, 112, 86);
            var pill = new Rectangle(190, 84, 120, 20);
            using (var p = Round(pill, 9)) using (var b = new SolidBrush(TierColor(d.Tier))) g.FillPath(b, p);
            using (var b = new SolidBrush(Color.White)) g.DrawString(d.Tier == "" ? "UNRANKED" : d.Tier + " " + d.Div, fTiny, b, pill, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            if (d.Tier != "")
            {
                string wl = d.L > 0 ? string.Format("{0} LP · {1}W {2}L · {3}%", d.LP, d.W, d.L, 100 * d.W / (d.W + d.L)) : d.LP + " LP · " + d.W + " wins";
                Txt2(g, wl, fSmall, Sub, 318, 86);
            }
            if (d.FlexTier != "") Txt2(g, "Flex: " + d.FlexTier.Substring(0, 1) + d.FlexTier.Substring(1).ToLower() + " " + d.FlexDiv + " " + d.FlexLP + " LP", fSmall, Sub, 112, 108);

            // last-20 summary + top champions
            var real = d.Games.Where(x => !x.Remake).ToList();
            if (real.Count > 0)
            {
                int w = real.Count(x => x.Win);
                double k = real.Average(x => x.K), de = real.Average(x => x.D), a = real.Average(x => x.A);
                Txt2(g, "LAST " + real.Count, fTiny, Sub, 560, 56);
                Txt2(g, w + "W " + (real.Count - w) + "L  " + (100 * w / real.Count) + "%", fBold, 100 * w / real.Count >= 50 ? WinC : LossC, 560, 72);
                Txt2(g, string.Format(Inv, "{0:0.0} / {1:0.0} / {2:0.0}  ·  {3:0.00} KDA", k, de, a, (k + a) / Math.Max(1, de)), fSmall, Sub, 560, 92);
                int cx = 560;
                foreach (var c in real.GroupBy(x => x.Champ).OrderByDescending(x => x.Count()).Take(3))
                {
                    Img(g, Assets.ChampPath(c.Key), 36, cx, 114, 8);
                    int cw = c.Count(x => x.Win);
                    Txt2(g, c.Count() + "G", fTiny, Txt, cx + 40, 115);
                    Txt2(g, (100 * cw / c.Count()) + "%", fTiny, 100 * cw / c.Count() >= 50 ? WinC : LossC, cx + 40, 131);
                    cx += 96;
                }
            }

            // games list
            int y = 162, rowH = 44;
            Txt2(g, "RECENT GAMES", fHead, Sub, 24, y - 4); y += 22;
            foreach (var r in d.Games.Skip(scroll))
            {
                if (y + rowH > Height - 8) break;
                var rr = new Rectangle(20, y, Width - 40, rowH - 6);
                var col = r.Remake ? Sub : r.Win ? WinC : LossC;
                using (var p = Round(rr, 8)) using (var b = new SolidBrush(Hovered(rr) ? Hover : Card)) g.FillPath(b, p);
                using (var b = new SolidBrush(col)) g.FillRectangle(b, rr.X, rr.Y + 6, 4, rr.Height - 12);
                Img(g, Assets.ChampPath(r.Champ), 32, rr.X + 12, rr.Y + 3, 7);
                Img(g, Assets.SpellIcon(r.S1), 15, rr.X + 47, rr.Y + 3, 3); Img(g, Assets.SpellIcon(r.S2), 15, rr.X + 47, rr.Y + 20, 3);
                Txt2(g, r.Remake ? "Remake" : r.Win ? "Victory" : "Defeat", fBold, col, rr.X + 70, rr.Y + 3);
                Txt2(g, Data.Queue(r.Queue), fSmall, Sub, rr.X + 70, rr.Y + 19);
                Txt2(g, Data.Ago(r.Created), fSmall, Txt, rr.X + 180, rr.Y + 3);
                Txt2(g, (r.Duration / 60) + ":" + (r.Duration % 60).ToString("00"), fSmall, Sub, rr.X + 180, rr.Y + 19);
                Txt2(g, r.K + " / " + r.D + " / " + r.A, fBold, Txt, rr.X + 290, rr.Y + 3);
                double kda = (r.K + r.A) / Math.Max(1.0, r.D);
                Txt2(g, string.Format(Inv, "{0:0.00} KDA", kda), fSmall, kda >= 3 ? WinC : kda >= 2 ? Sub : LossC, rr.X + 290, rr.Y + 19);
                Txt2(g, r.CS + " CS", fSmall, Txt, rr.X + 400, rr.Y + 3);
                Txt2(g, r.Duration > 0 ? string.Format(Inv, "{0:0.0}/min", r.CS * 60.0 / r.Duration) : "", fSmall, Sub, rr.X + 400, rr.Y + 19);
                for (int i = 0; i < 7; i++) Img(g, r.Items[i] > 0 ? Assets.ItemIcon(r.Items[i]) : null, 24, rr.X + 500 + i * 27, rr.Y + 7, 5);
                Txt2(g, "›", fBig, Sub, rr.Right - 24, rr.Y + 3);
                var id = r.Id; Hit(rr, () => ShowGame(id));
                y += rowH;
            }
            if (d.Games.Count == 0) Txt2(g, "No recent games.", fSmall, Sub, 24, y);
        }

        void DrawGame(Graphics g)
        {
            var gm = game;
            Txt2(g, Data.Queue(gm.Queue) + "  ·  " + (gm.Duration / 60) + ":" + (gm.Duration % 60).ToString("00") + "  ·  " + Data.Ago(gm.Created), fName, Txt, 24, 54);
            int y = 86; int maxDmg = Math.Max(1, gm.Parts.Max(p => p.Dmg));
            foreach (var team in gm.Parts.GroupBy(p => p.Team).OrderBy(t => t.Key))
            {
                bool win = team.Any(p => p.Win);
                Txt2(g, (team.Key == 100 ? "BLUE TEAM" : "RED TEAM") + "  —  " + (win ? "VICTORY" : "DEFEAT"), fHead, win ? WinC : LossC, 24, y); y += 24;
                Txt2(g, "KDA", fTiny, Sub, 330, y - 18); Txt2(g, "CS", fTiny, Sub, 440, y - 18); Txt2(g, "DAMAGE", fTiny, Sub, 500, y - 18); Txt2(g, "ITEMS", fTiny, Sub, 640, y - 18);
                foreach (var p in team)
                {
                    var rr = new Rectangle(20, y, Width - 40, 42);
                    using (var path = Round(rr, 8)) using (var b = new SolidBrush(p.Me ? Color.FromArgb(34, 40, 58) : Card)) g.FillPath(b, path);
                    Img(g, Assets.ChampPath(p.Champ), 34, rr.X + 8, rr.Y + 4, 7);
                    Img(g, Assets.SpellIcon(p.S1), 16, rr.X + 46, rr.Y + 4, 3); Img(g, Assets.SpellIcon(p.S2), 16, rr.X + 46, rr.Y + 22, 3);
                    var nr = new Rectangle(rr.X + 70, rr.Y + 4, 230, 34);
                    bool h = Hovered(nr);
                    Txt2(g, p.Name, h ? fUnder : fName, h ? Blue : Txt, nr.X, nr.Y);
                    string line2 = "#" + p.Tag + "  ·  " + (Scout.Champs.ContainsKey(p.Champ) ? Scout.Champs[p.Champ] : "") + "  ·  ";
                    Txt2(g, line2, fSmall, Sub, nr.X, nr.Y + 18);
                    float rx = nr.X + g.MeasureString(line2, fSmall).Width - 4;
                    Txt2(g, p.Rank != "" ? p.Rank : p.Puuid != "" ? "…" : "", fSmall, p.Tier != "" ? Color.FromArgb(Math.Min(255, TierColor(p.Tier).R + 50), Math.Min(255, TierColor(p.Tier).G + 50), Math.Min(255, TierColor(p.Tier).B + 50)) : Sub, rx, nr.Y + 18);
                    if (p.Puuid != "") { var pu = p.Puuid; Hit(nr, () => ShowProfile(pu, true)); }
                    Txt2(g, p.K + " / " + p.D + " / " + p.A, fBold, Txt, rr.X + 310, rr.Y + 6);
                    Txt2(g, string.Format(Inv, "{0:0.00}", (p.K + p.A) / Math.Max(1.0, p.D)), fSmall, Sub, rr.X + 310, rr.Y + 22);
                    Txt2(g, p.CS.ToString(), fBold, Txt, rr.X + 420, rr.Y + 12);
                    var bar = new Rectangle(rr.X + 480, rr.Y + 26, 120, 6);
                    using (var b = new SolidBrush(Color.FromArgb(40, 44, 56))) g.FillRectangle(b, bar);
                    using (var b = new SolidBrush(LossC)) g.FillRectangle(b, bar.X, bar.Y, bar.Width * p.Dmg / maxDmg, bar.Height);
                    Txt2(g, p.Dmg.ToString("N0", Inv), fSmall, Txt, rr.X + 480, rr.Y + 6);
                    for (int i = 0; i < 7; i++) Img(g, p.Items[i] > 0 ? Assets.ItemIcon(p.Items[i]) : null, 24, rr.X + 620 + i * 27, rr.Y + 9, 5);
                    y += 46;
                }
                y += 14;
            }
        }
    }
}

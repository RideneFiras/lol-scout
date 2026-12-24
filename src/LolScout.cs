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
    static class Log
    {
        static readonly string file = Path.Combine(Path.GetTempPath(), "LolScout.log");
        public static void W(string msg)
        {
            try
            {
                var fi = new FileInfo(file); if (fi.Exists && fi.Length > 200000) fi.Delete();
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }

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
        public string Position = "";              // TOP / JUNGLE / MIDDLE / BOTTOM / UTILITY (when the client knows it)
        public long Cell = -1;                    // champ select slot
        public bool Guessed;                      // role guessed by LoL Scout, not given by Riot
        public int Spell1, Spell2;                // summoner spell ids
        public HashSet<long> GameIds = new HashSet<long>();
        public Dictionary<long, int> GameTeam = new Dictionary<long, int>();   // gameId -> their team in that game
        public int DuoGroup;                      // >0 = played several recent games with someone in this lobby
        public int TodayW, TodayL;
        public bool Highlight;                    // enemy in your lane
        public List<int> ChampItems = new List<int>(), AllItems = new List<int>();   // items from recent games (for build advice)

        public List<string> Tags()
        {
            var t = new List<string>();
            if (DuoGroup > 0) t.Add("DUO");
            if (Loaded && ChampGames >= 10) t.Add("OTP");
            else if (Loaded && Games >= 5 && ChampId > 0 && ChampGames == 0) t.Add("NEW");
            if (Recent.Count >= 3 && Recent.Take(3).All(x => x)) t.Add("HOT");
            else if (Recent.Count >= 3 && Recent.Take(3).All(x => !x)) t.Add("TILT");
            return t.Take(2).ToList();
        }
        // One plain-language line about this player, for the lane card.
        public string Insight()
        {
            var bits = new List<string>();
            int streak = 0; bool sw = Recent.Count > 0 && Recent[0];
            foreach (var r in Recent) { if (r == sw) streak++; else break; }
            if (streak >= 3) bits.Add((sw ? "won" : "lost") + " last " + streak + " games");
            string champ = Champ == "" ? "this champ" : Champ;
            if (ChampGames >= 10) bits.Add("one-trick: " + ChampGames + " of last " + Games + " games on " + champ);
            else if (ChampGames == 0 && Games >= 5 && ChampId > 0) bits.Add("hasn't played " + champ + " recently");
            else if (ChampGames >= 3) bits.Add((100 * ChampWins / ChampGames) + "% on " + champ + " (" + ChampGames + " games)");
            if (Games >= 5 && D > 0 && (K + A) / D >= 4) bits.Add("very clean KDA");
            else if (Games >= 5 && D >= 7.5) bits.Add("dies a lot (" + D.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " per game)");
            return bits.Count == 0 ? "nothing unusual in recent games" : string.Join("  ·  ", bits.Take(2));
        }
        public static string Lane(string pos) { return (pos == "BOTTOM" || pos == "UTILITY") ? "BOT" : pos; }
        public static string RoleShort(string pos)
        {
            switch (pos) { case "TOP": return "TOP"; case "JUNGLE": return "JGL"; case "MIDDLE": return "MID"; case "BOTTOM": return "ADC"; case "UTILITY": return "SUP"; default: return ""; }
        }
    }

    static class Scout
    {
        public static Dictionary<int, string> Champs = new Dictionary<int, string>();
        public static Dictionary<int, string[]> ChampRoles = new Dictionary<int, string[]>();   // e.g. support, tank
        public static Dictionary<int, string> SpellPath = new Dictionary<int, string>();
        public static Dictionary<string, int> SpellByName = new Dictionary<string, int>();
        static readonly Dictionary<int, Image> spellIcons = new Dictionary<int, Image>();

        public static Image SpellIcon(Lcu lcu, int id)
        {
            lock (spellIcons)
            {
                Image img;
                if (spellIcons.TryGetValue(id, out img)) return img;
                string path;
                if (lcu != null && SpellPath.TryGetValue(id, out path))
                {
                    var b = lcu.Bytes(path);
                    if (b != null) using (var ms = new MemoryStream(b)) using (var raw = Image.FromStream(ms)) img = new Bitmap(raw, 22, 22);
                }
                spellIcons[id] = img;
                return img;
            }
        }

        public static void LoadChamps(Lcu lcu)
        {
            if (Champs.Count > 0) return;
            foreach (var c in J.A(lcu.Json("/lol-game-data/assets/v1/champion-summary.json")))
            {
                int id = J.I(J.G(c, "id")); if (id > 0) { Champs[id] = J.S(J.G(c, "name")); ChampRoles[id] = J.A(J.G(c, "roles")).Select(J.S).ToArray(); }
            }
            foreach (var c in J.A(lcu.Json("/lol-game-data/assets/v1/summoner-spells.json")))
            {
                int id = J.I(J.G(c, "id")); string ip = J.S(J.G(c, "iconPath"));
                if (id > 0 && ip != "") { SpellPath[id] = ip; SpellByName[J.S(J.G(c, "name"))] = id; }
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
                    foreach (var s in sel)
                        if (J.S(J.G(s, "puuid")) == p.Puuid) { p.Spell1 = J.I(J.G(s, "spell1Id")); p.Spell2 = J.I(J.G(s, "spell2Id")); }
                    p.Position = J.S(J.G(e, "selectedPosition")).ToUpper(); if (p.Position == "NONE" || p.Position == "INVALID") p.Position = "";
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
                    p.Position = J.S(J.G(e, "position")).ToUpper(); if (p.Position == "NONE") p.Position = "";
                    var ss = J.G(e, "summonerSpells"); int sid;
                    if (SpellByName.TryGetValue(J.S(J.G(J.G(ss, "summonerSpellOne"), "displayName")), out sid)) p.Spell1 = sid;
                    if (SpellByName.TryGetValue(J.S(J.G(J.G(ss, "summonerSpellTwo"), "displayName")), out sid)) p.Spell2 = sid;
                    var a = lcu.Json("/lol-summoner/v1/alias/lookup?gameName=" + Uri.EscapeDataString(p.Name) + "&tagLine=" + Uri.EscapeDataString(p.Tag));
                    p.Puuid = J.S(J.G(a, "puuid"));
                    foreach (var kv in Champs) if (kv.Value == p.Champ) p.ChampId = kv.Key;
                    list.Add(p);
                }
                if (gameId == 0 && list.Count > 0) gameId = 1;
            }
            if (list.Any(p => p.Position != "")) foreach (var tm in list.GroupBy(p => p.Team).ToList()) GuessRoles(tm.ToList()); // never in ARAM: no roles there
            int myTeam = 0; string myLane = "";
            foreach (var p in list) if (p.Puuid != "" && p.Puuid == myPuuid) { p.Me = true; myTeam = p.Team; myLane = Player.Lane(p.Position); }
            foreach (var p in list)
            {
                p.Ally = p.Team == myTeam;
                p.Highlight = !p.Ally && myLane != "" && Player.Lane(p.Position) == myLane;
                if (p.Champ == "" && Champs.ContainsKey(p.ChampId)) p.Champ = Champs[p.ChampId];
            }
            // Sort Top > Jungle > Mid > ADC > Support when roles are known
            string[] order = { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" };
            if (list.All(p => p.Position != ""))
                list = list.OrderBy(p => p.Team).ThenBy(p => Array.IndexOf(order, p.Position)).ToList();
            return list;
        }

        // Riot often leaves enemy roles blank. Guess them from summoner spells and the champion's usual roles,
        // trying every way to give the 5 players the 5 roles and keeping the most likely one.
        public static void GuessRoles(List<Player> team)
        {
            if (team.Count != 5 || team.Select(p => p.Position).Where(x => x != "").Distinct().Count() == 5) return;
            string[] roles = { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" };
            var score = new int[5, 5];
            for (int i = 0; i < 5; i++)
            {
                var p = team[i]; string[] cr; ChampRoles.TryGetValue(p.ChampId, out cr); cr = cr ?? new string[0];
                Func<int, bool> has = sp => p.Spell1 == sp || p.Spell2 == sp;
                Action<string, int> add = (r, v) => score[i, Array.IndexOf(roles, r)] += v;
                if (has(11)) add("JUNGLE", 20);                       // Smite
                if (has(7)) add("BOTTOM", 4);                         // Heal
                if (has(3)) add("UTILITY", 4);                        // Exhaust
                if (has(12)) add("TOP", 4);                           // Teleport
                if (has(14)) { add("MIDDLE", 1); add("UTILITY", 1); } // Ignite
                if (has(21) || has(6)) add("MIDDLE", 2);              // Barrier, Ghost
                foreach (var r in cr)
                    switch (r)
                    {
                        case "support": add("UTILITY", 4); break;
                        case "marksman": add("BOTTOM", 5); break;
                        case "mage": add("MIDDLE", 3); add("UTILITY", 1); break;
                        case "assassin": add("MIDDLE", 3); add("JUNGLE", 1); break;
                        case "fighter": add("TOP", 3); add("JUNGLE", 1); break;
                        case "tank": add("TOP", 2); add("UTILITY", 1); break;
                    }
            }
            int[] best = null; int bestScore = int.MinValue; var perm = new[] { 0, 1, 2, 3, 4 };
            Action<int> go = null;
            go = k =>
            {
                if (k == 5) { int sc = 0; for (int i = 0; i < 5; i++) sc += score[i, perm[i]]; if (sc > bestScore) { bestScore = sc; best = (int[])perm.Clone(); } return; }
                for (int j = k; j < 5; j++) { int t = perm[k]; perm[k] = perm[j]; perm[j] = t; go(k + 1); t = perm[k]; perm[k] = perm[j]; perm[j] = t; }
            };
            go(0);
            for (int i = 0; i < 5; i++) { team[i].Position = roles[best[i]]; team[i].Guessed = true; }
        }

        // Players on the same team now who were also on the same team in 2+ of their last 20 games = probably a duo.
        // (Being matched together by chance happens, being on the same side twice by chance is rare.)
        public static void FindDuos(List<Player> players, long ignoreGame = 0)
        {
            int group = 0;
            for (int i = 0; i < players.Count; i++)
                for (int j = i + 1; j < players.Count; j++)
                {
                    var a = players[i]; var b = players[j];
                    if (a.Team != b.Team || a.GameIds.Count == 0 || b.GameIds.Count == 0) continue;
                    int together = a.GameTeam.Count(kv => kv.Key != ignoreGame && b.GameTeam.ContainsKey(kv.Key) && b.GameTeam[kv.Key] == kv.Value && kv.Value != 0);
                    if (together < 2) continue;
                    if (a.DuoGroup == 0 && b.DuoGroup == 0) { group++; a.DuoGroup = b.DuoGroup = group; }
                    else if (a.DuoGroup == 0) a.DuoGroup = b.DuoGroup;
                    else if (b.DuoGroup == 0) b.DuoGroup = a.DuoGroup;
                }
        }

        // The client forwards history/rank lookups to Riot, which throttles bursts: at most 3 players at a time.
        static readonly SemaphoreSlim gate = new SemaphoreSlim(3);

        public static void Fill(Lcu lcu, Player p)
        {
            gate.Wait();
            try
            {
                if (p.Spell1 > 0) SpellIcon(lcu, p.Spell1);
                if (p.Spell2 > 0) SpellIcon(lcu, p.Spell2);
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

                object mh = null;
                for (int tries = 0; tries < 3 && mh == null; tries++)
                {
                    if (tries > 0) Thread.Sleep(1500 * tries);
                    mh = lcu.Json("/lol-match-history/v1/products/lol/" + p.Puuid + "/matches?begIndex=0&endIndex=19");
                }
                var games = J.A(J.G(J.G(mh, "games"), "games"))
                    .OrderByDescending(g => J.L(J.G(g, "gameCreation"))).ToList();
                double k = 0, d = 0, a = 0;
                foreach (var g in games)
                {
                    if (J.I(J.G(g, "gameDuration")) < 300) continue; // skip remakes
                    p.GameIds.Add(J.L(J.G(g, "gameId")));
                    p.GameTeam[J.L(J.G(g, "gameId"))] = J.I(J.G(J.A(J.G(g, "participants")).FirstOrDefault(), "teamId"));
                    var part = J.A(J.G(g, "participants")).FirstOrDefault();
                    var st = J.G(part, "stats");
                    bool win = J.S(J.G(st, "win")) == "True";
                    if (p.Recent.Count < 10) p.Recent.Add(win);
                    p.Games++;
                    k += J.I(J.G(st, "kills")); d += J.I(J.G(st, "deaths")); a += J.I(J.G(st, "assists"));
                    bool sameChamp = J.I(J.G(part, "championId")) == p.ChampId;
                    if (sameChamp) { p.ChampGames++; if (win) p.ChampWins++; }
                    for (int it = 0; it < 6; it++) { int item = J.I(J.G(st, "item" + it)); if (item > 0) { p.AllItems.Add(item); if (sameChamp) p.ChampItems.Add(item); } }
                    var day = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(J.L(J.G(g, "gameCreation"))).ToLocalTime().Date;
                    if (day == DateTime.Today) { if (win) p.TodayW++; else p.TodayL++; }
                }
                if (p.Games > 0) { p.K = k / p.Games; p.D = d / p.Games; p.A = a / p.Games; }
            }
            catch { }
            finally { p.Loaded = true; gate.Release(); }
        }
    }

    // Today's session: wins/losses, LP gained or lost since the first game of the day, and a break hint after 3 losses in a row.
    static class Session
    {
        static readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LolScout", "session.txt");
        static int Points(Player p)
        {
            string[] tiers = { "IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND" };
            int t = Array.IndexOf(tiers, p.Tier);
            if (t < 0) return p.Tier == "" ? -1 : 2800 + p.LP;                  // Master and above: LP keeps counting
            int d = p.Div == "I" ? 3 : p.Div == "II" ? 2 : p.Div == "III" ? 1 : 0;
            return t * 400 + d * 100 + p.LP;
        }
        public static string Text(Player me, out bool takeBreak)
        {
            takeBreak = false;
            if (me == null || !me.Loaded) return "";
            int lost = 0; foreach (var r in me.Recent) { if (!r) lost++; else break; }
            takeBreak = me.TodayL >= 3 && lost >= 3;
            string s = me.TodayW + me.TodayL > 0 ? "Today " + me.TodayW + "W " + me.TodayL + "L" : "First game today";
            int now = Points(me);
            if (now >= 0)
            {
                string day = DateTime.Today.ToString("yyyy-MM-dd"); int start = now;
                try
                {
                    var old = File.Exists(file) ? File.ReadAllText(file).Split('|') : new string[0];
                    if (old.Length == 2 && old[0] == day) start = int.Parse(old[1]);
                    else { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, day + "|" + now); }
                }
                catch { }
                int diff = now - start;
                if (diff != 0) s += "  ·  " + (diff > 0 ? "+" : "") + diff + " LP";
            }
            if (takeBreak) s += "  ·  " + lost + " losses in a row: a short break helps";
            return s;
        }
    }

    class ScoutForm : Form
    {
        public string Session = ""; public bool BreakHint;
        const int LaneH = 84;
        bool HasLane { get { return Players.Any(p => p.Highlight && !p.Ally); } }
        public int FullH { get { return H + (HasLane ? LaneH : 0); } }
        public List<Player> Players = new List<Player>();
        public string Status = "";
        const int RowH = 62, HeadH = 44, Pad = 12;
        static readonly Color Bg = Color.FromArgb(14, 16, 22), Card = Color.FromArgb(24, 27, 36), CardMe = Color.FromArgb(34, 40, 58);
        static readonly Color Txt = Color.FromArgb(235, 238, 245), Sub = Color.FromArgb(130, 138, 156);
        static readonly Color Blue = Color.FromArgb(83, 131, 232), Red = Color.FromArgb(232, 64, 87), Win = Color.FromArgb(46, 204, 113);
        readonly Font fName = new Font("Segoe UI Semibold", 14f, GraphicsUnit.Pixel), fSmall = new Font("Segoe UI", 11.5f, GraphicsUnit.Pixel), fTiny = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel),
            fHead = new Font("Segoe UI Black", 13.5f, GraphicsUnit.Pixel), fRank = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
        public const int W = 1320, H = 44 + 5 * 62 + 12 + 16 + 60;
        public BuildPlan Build;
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
            // League's borderless window puts itself back on top when it redraws or regains focus.
            // While the overlay is open, keep pushing it above (no focus change, no click-through, cheap).
            keepTop = new System.Windows.Forms.Timer { Interval = 400 };
            keepTop.Tick += delegate { if (Visible) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); };
            VisibleChanged += delegate { if (Visible) keepTop.Start(); else keepTop.Stop(); };
        }
        readonly System.Windows.Forms.Timer keepTop;
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        // Borderless games can be "topmost" themselves, so push the overlay above them every time it is shown.
        public void ShowOnTop()
        {
            if (Height != FullH) Height = FullH;
            if (!Visible) Show();
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040); // NOSIZE|NOMOVE|NOACTIVATE|SHOWWINDOW
            Invalidate();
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
            var me = Players.FirstOrDefault(p => p.Me);
            string today = (me != null && me.Loaded && me.TodayW + me.TodayL > 0) ? "  ·  Your day: " + me.TodayW + "W " + me.TodayL + "L" : "";
            if (Session != "") today = "";
            using (var b = new SolidBrush(Sub)) g.DrawString("LoL Scout  ·  " + Status + today + "  ·  Ctrl+Shift+Space show/hide  ·  click to close", fTiny, b, Pad, h - 18);
            // session bar, right side of your team's header
            if (Session != "")
            {
                var sz = g.MeasureString(Session, fSmall);
                using (var b = new SolidBrush(BreakHint ? Color.FromArgb(255, 150, 50) : Sub)) g.DrawString(Session, fSmall, b, Pad + cw - sz.Width, 16);
            }
            int laneY = HeadH + 5 * RowH;
            if (HasLane)
            {
                var opp = enemies.Where(p => p.Highlight).Take(2).ToList();
                for (int i = 0; i < opp.Count; i++) DrawLane(g, new Rectangle(Pad + i * (cw + Pad), laneY, cw, LaneH - 8), opp[i]);
                laneY += LaneH;
            }
            DrawBuild(g, new Rectangle(Pad, laneY, w - Pad * 2, 52));
            for (int i = 0; i < 5; i++)
            {
                if (i < allies.Count) DrawRow(g, new Rectangle(Pad, HeadH + i * RowH, cw, RowH - 6), allies[i], Blue);
                if (i < enemies.Count) DrawRow(g, new Rectangle(Pad * 2 + cw, HeadH + i * RowH, cw, RowH - 6), enemies[i], Red);
            }
        }
        // Bigger card for the enemy you lane against: who they are on this champ, in one glance.
        void DrawLane(Graphics g, Rectangle r, Player p)
        {
            var accent = Color.FromArgb(255, 150, 50);
            using (var path = Round(r, 10)) { using (var b = new SolidBrush(Card)) g.FillPath(b, path); using (var pen = new Pen(accent, 1.6f)) g.DrawPath(pen, path); }
            var ir = new Rectangle(r.X + 12, r.Y + 10, 56, 56);
            if (p.Icon != null) using (var clip = Round(ir, 12)) { var st = g.Save(); g.SetClip(clip); g.DrawImage(p.Icon, ir); g.Restore(st); }
            int x = r.X + 82;
            using (var ab = new SolidBrush(accent)) g.DrawString("YOUR LANE  ·  " + (Player.RoleShort(p.Position) != "" ? Player.RoleShort(p.Position) : "OPPONENT"), fTiny, ab, x, r.Y + 8);
            using (var tb = new SolidBrush(Txt)) g.DrawString((p.Name == "" ? "?" : p.Name) + "  ·  " + p.Champ, fName, tb, x, r.Y + 22);
            if (!p.Loaded) { using (var sb = new SolidBrush(Sub)) g.DrawString("loading…", fSmall, sb, x, r.Y + 46); return; }
            using (var ib = new SolidBrush(Txt)) g.DrawString(p.Insight(), fSmall, ib, new RectangleF(x, r.Y + 46, r.Width - 230, 20), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
            // right: rank pill + champion win rate in big type
            int rx = r.Right - 140;
            var pill = new Rectangle(rx, r.Y + 10, 124, 20);
            using (var path = Round(pill, 9)) using (var b = new SolidBrush(TierColor(p.Tier))) g.FillPath(b, path);
            using (var b = new SolidBrush(p.Tier == "CHALLENGER" || p.Tier == "GOLD" ? Color.FromArgb(30, 24, 10) : Color.White))
                g.DrawString(p.Tier == "" ? "UNRANKED" : p.Tier + (p.Div != "" ? " " + p.Div : ""), fRank, b, pill, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            if (p.ChampGames > 0)
            {
                int pct = 100 * p.ChampWins / p.ChampGames;
                using (var cb = new SolidBrush(pct >= 50 ? Win : Red)) g.DrawString(pct + "%", fHead, cb, rx, r.Y + 36);
                using (var sb = new SolidBrush(Sub)) g.DrawString("on champ · " + p.ChampGames + "G", fTiny, sb, rx + 44, r.Y + 41);
            }
            else using (var sb = new SolidBrush(Sub)) g.DrawString("no games on champ", fTiny, sb, rx, r.Y + 41);
            if (p.Recent.Count > 0)
            {
                int rw = 100 * p.Recent.Count(won => won) / p.Recent.Count;
                using (var sb = new SolidBrush(Sub)) g.DrawString("last " + p.Recent.Count + ":", fTiny, sb, rx - 110, r.Y + 41);
                using (var wb = new SolidBrush(rw >= 50 ? Win : Red)) g.DrawString(rw + "% wins", fRank, wb, rx - 70, r.Y + 39);
            }
        }

        void DrawBuild(Graphics g, Rectangle r, BuildPlan b0 = null)
        {
            var b = Build; if (b == null || (b.Core.Count == 0 && b.Next.Count == 0)) return;
            using (var path = Round(r, 8)) using (var br = new SolidBrush(Card)) g.FillPath(br, path);
            using (var br = new SolidBrush(Color.FromArgb(255, 150, 50))) g.FillRectangle(br, r.X, r.Y + 10, 3, r.Height - 20);
            using (var sb = new SolidBrush(Sub)) { g.DrawString("BUILD", fTiny, sb, r.X + 12, r.Y + 8); g.DrawString(b.Champ, fSmall, sb, r.X + 12, r.Y + 24); }
            int x = r.X + 92;
            if (b.Core.Count > 0)
            {
                using (var sb = new SolidBrush(Sub)) g.DrawString("YOUR CORE", fTiny, sb, x, r.Y + 2);
                foreach (var id in b.Core) { DrawItem(g, b, id, x, r.Y + 17); x += 36; }
                using (var sb = new SolidBrush(Sub)) g.DrawString("→", fHead, sb, x + 4, r.Y + 20);
                x += 30;
            }
            using (var sb = new SolidBrush(Sub)) g.DrawString("SUGGESTED FOR THIS GAME   " + b.Summary, fTiny, sb, x, r.Y + 2);
            foreach (var n in b.Next)
            {
                DrawItem(g, b, n.Item, x, r.Y + 17);
                using (var tb = new SolidBrush(Txt)) g.DrawString(n.Name, fRank, tb, new RectangleF(x + 36, r.Y + 17, 270, 16), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                using (var sb = new SolidBrush(Win)) g.DrawString(n.Reason, fTiny, sb, new RectangleF(x + 36, r.Y + 33, 270, 16), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
                x += 310;
            }
        }
        void DrawItem(Graphics g, BuildPlan b, int id, int x, int y)
        {
            Image img; b.Icons.TryGetValue(id, out img);
            var ir = new Rectangle(x, y, 32, 32);
            using (var clip = Round(ir, 6))
            {
                if (img != null) { var st = g.Save(); g.SetClip(clip); g.DrawImage(img, ir); g.Restore(st); }
                else using (var br = new SolidBrush(Color.FromArgb(40, 44, 56))) g.FillPath(br, clip);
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
            using (var path = Round(r, 8))
            {
                using (var b = new SolidBrush(p.Me ? CardMe : Card)) g.FillPath(b, path);
                if (p.Highlight) using (var pen = new Pen(Color.FromArgb(255, 150, 50), 1.6f)) g.DrawPath(pen, path);
            }
            using (var b = new SolidBrush(side)) g.FillRectangle(b, r.X, r.Y + 10, 3, r.Height - 20);
            // champion icon
            var ir = new Rectangle(r.X + 10, r.Y + 4, 48, 48);
            if (p.Icon != null)
            {
                using (var clip = Round(ir, 10)) { var st = g.Save(); g.SetClip(clip); g.DrawImage(p.Icon, ir); g.Restore(st); }
            }
            else using (var path = Round(ir, 10)) using (var b = new SolidBrush(Color.FromArgb(40, 44, 56))) g.FillPath(b, path);
            // summoner spells
            for (int s = 0; s < 2; s++)
            {
                var img = Scout.SpellIcon(null, s == 0 ? p.Spell1 : p.Spell2);
                var sr = new Rectangle(r.X + 62, r.Y + 5 + s * 24, 22, 22);
                if (img != null) using (var clip = Round(sr, 5)) { var st = g.Save(); g.SetClip(clip); g.DrawImage(img, sr); g.Restore(st); }
            }
            // name + champion
            int nx = r.X + 92;
            using (var tb = new SolidBrush(Txt)) using (var sb = new SolidBrush(Sub))
            {
                var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                string nm = p.Name == "" ? "?" : p.Name;
                var nsz = g.MeasureString(nm, fName);
                float nw = Math.Min(nsz.Width, 120);
                g.DrawString(nm, fName, tb, new RectangleF(nx, r.Y + 6, 120, 22), fmt);
                if (p.Tag != "") g.DrawString("#" + p.Tag, fSmall, sb, new RectangleF(nx + nw + 2, r.Y + 8, 166 - nw - 2, 18), fmt);
                string role = Player.RoleShort(p.Position) + (p.Guessed && p.Position != "" ? "?" : "");
                string line2 = (role != "" ? role + " · " : "") + p.Champ;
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
            int rx = r.X + 264;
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
                if (p.L > 0)
                {
                    int tot = p.W + p.L; int wr = 100 * p.W / tot;
                    using (var sb = new SolidBrush(Sub)) g.DrawString(p.LP + " LP · " + p.W + "W " + p.L + "L", fSmall, sb, rx, r.Y + 31);
                    using (var wb = new SolidBrush(wr >= 50 ? Win : Red)) g.DrawString(wr + "%", fRank, wb, rx + 104, r.Y + 32);
                }
                else // Riot only shares wins (not losses) for other players
                    using (var sb = new SolidBrush(Sub)) g.DrawString(p.LP + " LP · " + p.W + " wins", fSmall, sb, rx, r.Y + 31);
                if (p.QueueNote != "") using (var sb = new SolidBrush(Sub)) g.DrawString(p.QueueNote, fTiny, sb, rx + 128, r.Y + 11);
            }
            // last 10 games + KDA
            int dx = r.X + 420;
            // win rate over the last 10 games (Riot hides other players' season losses, so this is the honest number)
            if (p.Recent.Count > 0)
            {
                int rw = 100 * p.Recent.Count(won => won) / p.Recent.Count;
                using (var sb = new SolidBrush(Sub)) g.DrawString("L" + p.Recent.Count, fTiny, sb, dx, r.Y + 7);
                using (var wb = new SolidBrush(rw >= 50 ? Win : Red)) g.DrawString(rw + "%", fTiny, wb, dx + 19, r.Y + 7);
            }
            for (int i = 0; i < p.Recent.Count; i++)
                using (var b = new SolidBrush(p.Recent[i] ? Win : Red)) g.FillEllipse(b, dx + 46 + i * 11, r.Y + 11, 8, 8);
            if (p.Games > 0)
            {
                double kda = (p.K + p.A) / Math.Max(1.0, p.D);
                using (var sb = new SolidBrush(Sub)) g.DrawString(string.Format(Inv, "{0:0.0} / {1:0.0} / {2:0.0}", p.K, p.D, p.A), fSmall, sb, dx, r.Y + 31);
                using (var kb = new SolidBrush(kda >= 3 ? Win : kda >= 2 ? Txt : Red)) g.DrawString(string.Format(Inv, "{0:0.00} KDA", kda), fRank, kb, dx + 104, r.Y + 32);
            }
            else using (var sb = new SolidBrush(Sub)) g.DrawString("no recent games", fSmall, sb, dx, r.Y + 31);
            // tags (DUO / OTP / NEW / HOT / TILT)
            var tags = p.Tags();
            for (int i = 0; i < tags.Count; i++)
            {
                var chip = new Rectangle(r.X + r.Width - 54, r.Y + 7 + i * 23, 46, 18);
                using (var path = Round(chip, 8)) using (var b = new SolidBrush(TagColor(tags[i], p.DuoGroup))) g.FillPath(b, path);
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using (var b = new SolidBrush(Color.FromArgb(20, 20, 24))) g.DrawString(tags[i], fTiny, b, chip, sf);
            }
        }
        static Color TagColor(string tag, int duo)
        {
            switch (tag)
            {
                case "DUO":
                    Color[] duoColors = { Color.FromArgb(250, 204, 21), Color.FromArgb(56, 214, 230), Color.FromArgb(244, 114, 182), Color.FromArgb(163, 230, 53) };
                    return duoColors[(Math.Max(1, duo) - 1) % duoColors.Length];
                case "OTP": return Color.FromArgb(192, 132, 252);
                case "NEW": return Color.FromArgb(251, 146, 60);
                case "HOT": return Color.FromArgb(255, 99, 71);
                case "TILT": return Color.FromArgb(125, 190, 255);
                default: return Color.Gray;
            }
        }
    }

    class HotkeyWindow : NativeWindow
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        public Action Pressed;
        public HotkeyWindow()
        {
            CreateHandle(new CreateParams());
            bool ok = RegisterHotKey(Handle, 1, 0x2 | 0x4 | 0x4000, 0x20); // Ctrl+Shift+Space
            Log.W("hotkey Ctrl+Shift+Space registered: " + ok + (ok ? "" : " (error " + Marshal.GetLastWin32Error() + ")"));
        }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x0312) { Log.W("hotkey pressed"); if (Pressed != null) Pressed(); } base.WndProc(ref m); }
    }

    // Backup for the hotkey: Windows (e.g. a Ctrl+Shift keyboard-layout switch) can swallow RegisterHotKey presses.
    // A low-level keyboard hook only watches for Ctrl+Shift+Space; it never blocks or sends keys.
    class KeyWatch
    {
        delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        readonly Proc proc; readonly IntPtr hook; public Action Pressed;
        public KeyWatch()
        {
            proc = OnKey;
            hook = SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, proc, GetModuleHandle(null), 0);
            Log.W("key watch installed: " + (hook != IntPtr.Zero));
            // Inside a match League keeps keyboard input to itself, so neither the hotkey nor the hook hears it.
            // The keyboard *state* is still readable: poll it every 40 ms and react when Space goes down with Ctrl+Shift held.
            poll = new System.Windows.Forms.Timer { Interval = 40 };
            poll.Tick += delegate
            {
                bool down = GetAsyncKeyState(0x20) < 0 && GetAsyncKeyState(0x11) < 0 && GetAsyncKeyState(0x10) < 0;
                if (down && !wasDown && Pressed != null) { Log.W("hotkey seen by key-state poll"); Pressed(); }
                wasDown = down;
            };
            poll.Start();
        }
        readonly System.Windows.Forms.Timer poll; bool wasDown;
        IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && (w.ToInt32() == 0x100 || w.ToInt32() == 0x104) && Marshal.ReadInt32(l) == 0x20
                && GetAsyncKeyState(0x11) < 0 && GetAsyncKeyState(0x10) < 0 && Pressed != null)
                Pressed();
            return CallNextHookEx(hook, code, w, l);
        }
    }

    class App : ApplicationContext
    {
        readonly NotifyIcon tray; readonly System.Windows.Forms.Timer timer; readonly ScoutForm form; readonly HotkeyWindow hk;
        long current; volatile bool busy; bool autoHidden;
        readonly KeyWatch kw; DateTime lastHot = DateTime.MinValue;

        // Both the hotkey and the key watch may report the same press: count it once.
        void HotkeyToggle()
        {
            if ((DateTime.Now - lastHot).TotalMilliseconds < 400) return;
            lastHot = DateTime.Now; Toggle();
        }

        public void UiToggle() { try { form.BeginInvoke((Action)Toggle); } catch { } }

        public App()
        {
            form = new ScoutForm(); var h = form.Handle;
            hk = new HotkeyWindow { Pressed = HotkeyToggle };
            kw = new KeyWatch { Pressed = () => form.BeginInvoke((Action)HotkeyToggle) };
            var bmp = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                using (var b = new SolidBrush(Color.FromArgb(83, 131, 232))) g.FillEllipse(b, 0, 0, 15, 15);
                using (var f = new Font("Segoe UI", 8f, FontStyle.Bold)) g.DrawString("S", f, Brushes.White, 2.5f, 0.5f);
            }
            var menu = new ContextMenuStrip();
            menu.Items.Add("Show / hide   (Ctrl+Shift+Space)", null, delegate { Toggle(); });
            menu.Items.Add("My profile && recent games", null, delegate { if (profile == null) OpenProfile(); else profile.Activate(); });
            menu.Items.Add("Exit LoL Scout", null, delegate { tray.Visible = false; Application.Exit(); });
            tray = new NotifyIcon { Icon = Icon.FromHandle(bmp.GetHicon()), Text = "LoL Scout - waiting for a game", Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Toggle(); };
            timer = new System.Windows.Forms.Timer { Interval = 4000 };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        ProfileForm profile;

        // In a game: show/hide the overlay. Outside a game: open/close the profile browser.
        public void Toggle()
        {
            Log.W("toggle: overlay=" + form.Visible + " players=" + form.Players.Count + " profile=" + (profile != null));
            // Once you show/hide it yourself, the automatic hide at game start stays out of the way.
            if ((current != 0 || csActive) && form.Players.Count > 0) { autoHidden = true; if (form.Visible) form.Hide(); else form.ShowOnTop(); return; }
            if (profile != null) { profile.Close(); return; }
            OpenProfile();
        }

        void OpenProfile()
        {
            var lcu = Lcu.Open();
            if (lcu == null) { tray.ShowBalloonTip(2500, "LoL Scout", "Open the League client first.", ToolTipIcon.Info); return; }
            string me = J.S(J.G(lcu.Json("/lol-summoner/v1/current-summoner"), "puuid"));
            if (me == "") { tray.ShowBalloonTip(2500, "LoL Scout", "League client is still starting - try again in a few seconds.", ToolTipIcon.Info); return; }
            profile = new ProfileForm(lcu, me);
            profile.FormClosed += delegate { profile.Dispose(); profile = null; Assets.Clear(); GC.Collect(); };
            profile.Show(); profile.Activate();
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
                    form.Players = new List<Player>(); form.Session = ""; form.BreakHint = false; tray.Text = "LoL Scout - waiting for a game";
                    if (form.Build != null) { form.Build.Dispose(); form.Build = null; }
                    GC.Collect();
                }
                if (!busy) { busy = true; ThreadPool.QueueUserWorkItem(delegate { try { ChampSelect(); } catch { } finally { busy = false; } }); }
                return;
            }
            if (csActive) { csActive = false; } // the game took over from champ select
            if (current == 0 && !busy) { busy = true; ThreadPool.QueueUserWorkItem(delegate { Load(); }); return; }
            // Hide automatically once the match has actually started (after the loading screen).
            if (current != 0 && !autoHidden && form.Visible && !busy)
            {
                busy = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    double t = 0; double.TryParse(J.S(J.G(Lcu.Live("/liveclientdata/gamestats"), "gameTime")), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out t);
                    if (t > 20) form.BeginInvoke((Action)delegate { autoHidden = true; form.Hide(); Log.W("auto-hidden (game started)"); });
                    busy = false;
                });
            }
        }

        // ---- Champion select: scout your own team before the game (Riot reveals enemies only at the loading screen) ----
        volatile bool csActive;
        void ChampSelect()
        {
            var lcu = Lcu.Open(); if (lcu == null) return;
            string phase = J.S(lcu.Json("/lol-gameflow/v1/gameflow-phase"));
            if (phase != "ChampSelect")
            {
                if (csActive)
                {
                    csActive = false;
                    form.BeginInvoke((Action)delegate
                    {
                        if (current == 0) { form.Hide(); foreach (var p in form.Players) if (p.Icon != null) p.Icon.Dispose(); form.Players = new List<Player>(); form.Session = ""; form.BreakHint = false; tray.Text = "LoL Scout - waiting for a game"; }
                    });
                }
                return;
            }
            var s = lcu.Json("/lol-champ-select/v1/session");
            long myCell = J.L(J.G(s, "localPlayerCellId"));
            var team = J.A(J.G(s, "myTeam"));
            if (csActive)
            {
                // Picks change during champ select: refresh champion and icon for anyone who changed.
                bool changed = false;
                foreach (var e in team)
                {
                    int champ = J.I(J.G(e, "championId")); if (champ == 0) champ = J.I(J.G(e, "championPickIntent"));
                    var p = form.Players.FirstOrDefault(x => x.Cell == J.L(J.G(e, "cellId")));
                    if (p == null || champ == 0 || champ == p.ChampId) continue;
                    p.ChampId = champ; p.Champ = Scout.Champs.ContainsKey(champ) ? Scout.Champs[champ] : "";
                    var b = lcu.Bytes("/lol-game-data/assets/v1/champion-icons/" + champ + ".png");
                    if (b != null) using (var ms = new MemoryStream(b)) using (var img = Image.FromStream(ms)) { var old = p.Icon; p.Icon = new Bitmap(img, 48, 48); if (old != null) old.Dispose(); }
                    p.ChampGames = 0; p.ChampWins = 0; changed = true; // champ stats come back with the next fill
                }
                if (changed) form.BeginInvoke((Action)delegate { form.Invalidate(); });
                return;
            }
            if (team.Length == 0) return;
            Scout.LoadChamps(lcu);
            var list = new List<Player>();
            foreach (var e in team)
            {
                var p = new Player { Team = 0, Ally = true, Puuid = J.S(J.G(e, "puuid")), Cell = J.L(J.G(e, "cellId")),
                    Name = J.S(J.G(e, "gameName")), Tag = J.S(J.G(e, "tagLine")),
                    Spell1 = J.I(J.G(e, "spell1Id")), Spell2 = J.I(J.G(e, "spell2Id")) };
                p.ChampId = J.I(J.G(e, "championId")); if (p.ChampId == 0) p.ChampId = J.I(J.G(e, "championPickIntent"));
                p.Champ = Scout.Champs.ContainsKey(p.ChampId) ? Scout.Champs[p.ChampId] : "";
                p.Position = J.S(J.G(e, "assignedPosition")).ToUpper(); if (p.Position == "NONE") p.Position = "";
                p.Me = p.Cell == myCell;
                list.Add(p);
            }
            string[] order = { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" };
            if (list.All(p => p.Position != "")) list = list.OrderBy(p => Array.IndexOf(order, p.Position)).ToList();
            csActive = true; autoHidden = false;
            bool hidden = list.All(p => p.Puuid == "");
            form.BeginInvoke((Action)delegate
            {
                form.Players = list; form.Build = null;
                form.Status = hidden ? "champ select · Riot hides names in this queue until the loading screen" : "champ select · enemies appear at the loading screen";
                tray.Text = "LoL Scout - champ select"; form.ShowOnTop(); Log.W("champ select, " + list.Count + " teammates" + (hidden ? " (names hidden)" : ""));
            });
            if (hidden) return;
            var jobs = list.Select(p => new Thread(() => { Scout.Fill(lcu, p); try { form.BeginInvoke((Action)delegate { form.Invalidate(); }); } catch { } }) { IsBackground = true }).ToList();
            jobs.ForEach(t => t.Start()); jobs.ForEach(t => t.Join(60000));
            Scout.FindDuos(list);
            bool brk2; string ses2 = Session.Text(list.FirstOrDefault(p => p.Me), out brk2);
            form.BeginInvoke((Action)delegate { form.Session = ses2; form.BreakHint = brk2; form.Invalidate(); });
        }

        void Load()
        {
            try
            {
                var lcu = Lcu.Open(); if (lcu == null) return;
                Scout.LoadChamps(lcu);
                long gid; var players = Scout.Collect(lcu, out gid);
                if (players.Count == 0 || gid == 0) return;
                // Arena (teams of 2, up to 16 players) doesn't fit a 5 vs 5 board: stay quiet instead of showing half the lobby.
                if (players.Count > 10 || players.GroupBy(p => p.Team).Any(t => t.Count() > 5))
                {
                    form.BeginInvoke((Action)delegate { current = gid; tray.Text = "LoL Scout - Arena: overlay off"; Log.W("arena-style lobby (" + players.Count + " players), overlay skipped"); });
                    return;
                }
                form.BeginInvoke((Action)delegate
                {
                    current = gid; form.Players = players; form.Status = "loading players…";
                    tray.Text = "LoL Scout - in game"; form.ShowOnTop(); Log.W("game found, " + players.Count + " players, overlay shown");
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
                Scout.FindDuos(players);
                BuildPlan plan = null;
                try { plan = BuildAdvisor.Suggest(lcu, players); } catch { }
                bool brk; string ses = Session.Text(players.FirstOrDefault(p => p.Me), out brk);
                form.BeginInvoke((Action)delegate { form.Build = plan; form.Session = ses; form.BreakHint = brk; form.Invalidate(); });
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
            if (args.Length == 2 && args[0] == "--lastgame") { RenderLastGame(args[1], -1); return; }
            if (args.Length == 3 && args[0] == "--lastgame") { RenderLastGame(args[1], int.Parse(args[2])); return; } // e.g. 450 = your last ARAM
            if (args.Length == 3 && args[0] == "--profile")
            {
                var lcu = Lcu.Open(); if (lcu == null) return;
                ProfileForm.RenderShots(lcu, J.S(J.G(lcu.Json("/lol-summoner/v1/current-summoner"), "puuid")), args[1], args[2]);
                return;
            }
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
                new object[]{"MidOrFeed","1337",42,"PLATINUM","II",55,33,37}, new object[]{"ZeriMain2026","EUW",221,"DIAMOND","III",12,40,31},
                new object[]{"Hanako","001",12,"DIAMOND","IV",43,58,53}, new object[]{"QuinnHD","TOP",133,"MASTER","",112,150,121},
                new object[]{"Perseverance","EUW",233,"DIAMOND","II",68,77,70}, new object[]{"ResetQueen","BLNK",55,"DIAMOND","IV",90,80,72},
                new object[]{"VoidHunter","EUW",145,"EMERALD","II",5,61,66}, new object[]{"BurnItAll","EUW",63,"","",0,0,0} };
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
                string[] pos = { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" }; p.Position = pos[i % 5];
                int[][] spells = { new[]{4,12}, new[]{4,11}, new[]{4,7}, new[]{4,14}, new[]{4,3}, new[]{4,12}, new[]{4,11}, new[]{4,12}, new[]{4,14}, new[]{4,1} };
                p.Spell1 = spells[i][0]; p.Spell2 = spells[i][1]; Scout.SpellIcon(lcu, p.Spell1); Scout.SpellIcon(lcu, p.Spell2);
                players.Add(p);
            }
            players[8].DuoGroup = players[9].DuoGroup = 1;               // enemy bot lane duo
            players[3].ChampGames = 14; players[3].ChampWins = 9;           // an OTP
            players[6].ChampGames = 0;                                       // first time on champ
            players[8].Highlight = players[9].Highlight = true;              // your lane (you are the support)
            players[4].Me = true; players[0].Me = false;
            players[4].TodayW = 3; players[4].TodayL = 1;
            var real = new Player { Puuid = J.S(J.G(lcu.Json("/lol-summoner/v1/current-summoner"), "puuid")), ChampId = 12 }; Scout.Fill(lcu, real);
            players[4].ChampItems = real.ChampItems; players[4].AllItems = real.AllItems;
            var f = new ScoutForm { Players = players, Status = "ready", Build = BuildAdvisor.Suggest(lcu, players) };
            using (var bmp = new Bitmap(ScoutForm.W, f.FullH))
            {
                using (var g = Graphics.FromImage(bmp)) f.Render(g, ScoutForm.W, f.FullH);
                bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine("rendered " + outFile);
        }

        static string PosFromTimeline(object tl)
        {
            string lane = J.S(J.G(tl, "lane")).ToUpper(), role = J.S(J.G(tl, "role")).ToUpper();
            if (lane == "TOP") return "TOP";
            if (lane == "JUNGLE") return "JUNGLE";
            if (lane == "MIDDLE" || lane == "MID") return "MIDDLE";
            if (lane == "BOTTOM" || lane == "BOT") return role.Contains("SUPPORT") ? "UTILITY" : "BOTTOM";
            return "";
        }

        // Screenshot mode: rebuilds the overlay for your most recent game. Other players' names are hidden.
        static void RenderLastGame(string outFile, int queue)
        {
            Console.WriteLine("step: open"); var lcu = Lcu.Open(); if (lcu == null) { Console.WriteLine("League client not running"); return; }
            Console.WriteLine("step: champs"); Scout.LoadChamps(lcu);
            Console.WriteLine("step: me " + Scout.Champs.Count + " champs, " + Scout.SpellPath.Count + " spells");
            string myPuuid = J.S(J.G(lcu.Json("/lol-summoner/v1/current-summoner"), "puuid"));
            var last = J.A(J.G(J.G(lcu.Json("/lol-match-history/v1/products/lol/" + myPuuid + "/matches?begIndex=0&endIndex=49"), "games"), "games"))
                .Where(g => J.I(J.G(g, "gameDuration")) >= 300 && (queue < 0 || J.I(J.G(g, "queueId")) == queue)).OrderByDescending(g => J.L(J.G(g, "gameCreation"))).FirstOrDefault();
            long gameId = J.L(J.G(last, "gameId"));
            Console.WriteLine("step: detail " + gameId);
            var detail = lcu.Json("/lol-match-history/v1/games/" + gameId);
            var ids = J.A(J.G(detail, "participantIdentities"));
            var parts = J.A(J.G(detail, "participants"));
            Console.WriteLine("game " + gameId + " queue " + J.S(J.G(detail, "queueId")) + " participants " + parts.Length + " identities " + ids.Length);
            if (parts.Length > 0) { Console.WriteLine("part keys: " + string.Join(",", ((Dictionary<string, object>)parts[0]).Keys)); Console.WriteLine("stats keys: " + string.Join(",", ((Dictionary<string, object>)J.G(parts[0], "stats")).Keys.Take(60))); Console.WriteLine("timeline: " + string.Join(",", ((Dictionary<string, object>)J.G(parts[0], "timeline")).Keys)); }
            if (ids.Length > 0) Console.WriteLine("player keys: " + string.Join(",", ((Dictionary<string, object>)J.G(ids[0], "player")).Keys));
            var players = new List<Player>();
            foreach (var pa in parts)
            {
                int pid = J.I(J.G(pa, "participantId"));
                var who = J.G(ids.FirstOrDefault(x => J.I(J.G(x, "participantId")) == pid), "player");
                var p = new Player
                {
                    Puuid = J.S(J.G(who, "puuid")), Name = J.S(J.G(who, "gameName")), Tag = J.S(J.G(who, "tagLine")),
                    ChampId = J.I(J.G(pa, "championId")), Team = J.I(J.G(pa, "teamId")) == 100 ? 0 : 1,
                    Spell1 = J.I(J.G(pa, "spell1Id")), Spell2 = J.I(J.G(pa, "spell2Id")), Position = PosFromTimeline(J.G(pa, "timeline"))
                };
                p.Me = p.Puuid == myPuuid;
                p.Champ = Scout.Champs.ContainsKey(p.ChampId) ? Scout.Champs[p.ChampId] : "";
                players.Add(p);
            }
            // Old games don't store roles reliably: drop a team's roles unless they are 5 different ones
            foreach (var team in players.GroupBy(p => p.Team))
                if (team.Select(p => p.Position).Where(x => x != "").Distinct().Count() < 5) foreach (var p in team) p.Position = "";
            if (players.Any(p => p.Position != "")) foreach (var team in players.GroupBy(p => p.Team).ToList()) Scout.GuessRoles(team.ToList());
            var me = players.FirstOrDefault(p => p.Me); int myTeam = me != null ? me.Team : 0; string myLane = me != null ? Player.Lane(me.Position) : "";
            foreach (var p in players) { p.Ally = p.Team == myTeam; p.Highlight = !p.Ally && myLane != "" && Player.Lane(p.Position) == myLane; }
            string[] order = { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY" };
            if (players.Any(p => p.Position != "")) players = players.OrderBy(p => p.Team).ThenBy(p => Array.IndexOf(order, p.Position)).ToList();
            Console.WriteLine("step: fill");
            var threads = players.Select(p => new Thread(() => Scout.Fill(lcu, p))).ToList();
            threads.ForEach(t => t.Start()); threads.ForEach(t => t.Join());
            Scout.FindDuos(players, gameId);
            BuildPlan plan = BuildAdvisor.Suggest(lcu, players);
            int n = 1;
            foreach (var p in players) if (!p.Me) { n++; p.Name = "Player " + n; p.Tag = ""; }
            Console.WriteLine("positions: " + string.Join(",", players.Select(p => p.Position)));
            var f = new ScoutForm { Players = players, Status = "your last game", Build = plan };
            bool brk; f.Session = Session.Text(players.FirstOrDefault(p => p.Me), out brk); f.BreakHint = brk;
            using (var bmp = new Bitmap(ScoutForm.W, f.FullH))
            {
                using (var g = Graphics.FromImage(bmp)) f.Render(g, ScoutForm.W, f.FullH);
                bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
            }
            // probes for upcoming features
            var items = J.A(lcu.Json("/lol-game-data/assets/v1/items.json"));
            if (items.Length > 0) Console.WriteLine("item keys: " + string.Join(",", ((Dictionary<string, object>)items[0]).Keys) + "  count " + items.Length);
            var ch = lcu.Json("/lol-game-data/assets/v1/champions/12.json");
            Console.WriteLine("champ keys: " + (ch is Dictionary<string, object> ? string.Join(",", ((Dictionary<string, object>)ch).Keys) : "none") + " tactical: " + (J.G(ch, "tacticalInfo") is Dictionary<string, object> ? string.Join(";", ((Dictionary<string, object>)J.G(ch, "tacticalInfo")).Select(kv => kv.Key + "=" + kv.Value)) : "none") + " roles: " + string.Join(",", J.A(J.G(ch, "roles"))));
            var meS = lcu.Json("/lol-summoner/v1/current-summoner");
            var pic = lcu.Bytes("/lol-game-data/assets/v1/profile-icons/" + J.S(J.G(meS, "profileIconId")) + ".jpg");
            Console.WriteLine("profile icon bytes: " + (pic == null ? 0 : pic.Length));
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
            using (var bmp = new Bitmap(ScoutForm.W, f.FullH))
            {
                using (var g = Graphics.FromImage(bmp)) f.Render(g, ScoutForm.W, f.FullH);
                bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine("rendered " + outFile);
        }
    }
}

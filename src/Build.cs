// Build advisor: keeps your usual first two items on this champion and suggests situational items
// for this exact lobby (enemy damage type, healers, auto-attackers). Item data comes from the local
// client, so it follows the current patch automatically.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;

namespace LolScout
{
    class ItemInfo
    {
        public int Id, Price; public string Name = "", Desc = "", Icon = ""; public HashSet<string> Cats = new HashSet<string>();
        public bool Completed;
    }

    class Suggestion { public int Item; public string Name = "", Reason = ""; }

    class BuildPlan
    {
        public string Champ = "";
        public List<int> Core = new List<int>();
        public List<Suggestion> Next = new List<Suggestion>();
        public string Summary = "";
        public Dictionary<int, Image> Icons = new Dictionary<int, Image>();
        public void Dispose() { foreach (var i in Icons.Values) if (i != null) i.Dispose(); Icons.Clear(); }
    }

    static class BuildAdvisor
    {
        static readonly Dictionary<int, ItemInfo> items = new Dictionary<int, ItemInfo>();
        static readonly Dictionary<int, object> champData = new Dictionary<int, object>();

        // Champions whose kit heals a lot (anti-heal is worth it). Names are the client's champion aliases.
        static readonly HashSet<string> healers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Aatrox","Soraka","Yuumi","Vladimir","Swain","DrMundo","Warwick","Sylas","Briar","Illaoi","Nami","Sona","Olaf",
            "Volibear","Trundle","Maokai","Zac","Fiddlesticks","Samira","Senna","Milio","Seraphine","Renekton","Sett","Kayn","Nasus" };

        static void LoadItems(Lcu lcu)
        {
            lock (items)
            {
                if (items.Count > 0) return;
                foreach (var it in J.A(lcu.Json("/lol-game-data/assets/v1/items.json")))
                {
                    var i = new ItemInfo
                    {
                        Id = J.I(J.G(it, "id")), Price = J.I(J.G(it, "priceTotal")), Name = J.S(J.G(it, "name")),
                        Desc = J.S(J.G(it, "description")), Icon = J.S(J.G(it, "iconPath"))
                    };
                    foreach (var c in J.A(J.G(it, "categories"))) i.Cats.Add(J.S(c));
                    bool inStore = J.S(J.G(it, "inStore")) != "False";
                    bool champOnly = J.S(J.G(it, "requiredChampion")) != "";
                    i.Completed = inStore && !champOnly && J.A(J.G(it, "to")).Length == 0 && i.Price >= 2000
                                  && !i.Cats.Contains("Boots") && i.Id >= 2000 && i.Id < 7000;
                    if (i.Id > 0) items[i.Id] = i;
                }
            }
        }

        static object Champ(Lcu lcu, int id)
        {
            lock (champData)
            {
                object c;
                if (!champData.TryGetValue(id, out c)) { c = lcu.Json("/lol-game-data/assets/v1/champions/" + id + ".json"); champData[id] = c; }
                return c;
            }
        }

        static bool IsTank(ItemInfo i)
        {
            bool defensive = i.Cats.Contains("Armor") || i.Cats.Contains("SpellBlock") || i.Cats.Contains("Health");
            bool offensive = i.Cats.Contains("CriticalStrike") || i.Cats.Contains("AttackSpeed") || i.Cats.Contains("LifeSteal")
                             || i.Cats.Contains("ArmorPenetration") || i.Cats.Contains("MagicPenetration");
            return defensive && !offensive;
        }

        public static BuildPlan Suggest(Lcu lcu, List<Player> players)
        {
            var me = players.FirstOrDefault(p => p.Me);
            if (me == null || me.ChampId == 0) return null;
            LoadItems(lcu);
            var plan = new BuildPlan { Champ = me.Champ };

            // 1) Your core: the 2 completed items you build most on this champion (falls back to all your games).
            var source = me.ChampItems.Count >= 4 ? me.ChampItems : me.AllItems;
            plan.Core = source.Where(id => items.ContainsKey(id) && items[id].Completed)
                              .GroupBy(id => id).OrderByDescending(g => g.Count()).Take(2).Select(g => g.Key).ToList();
            var familiar = new HashSet<int>(me.AllItems);
            // Only items people in this lobby really bought recently (keeps out other game modes' items)
            var seen = new HashSet<int>(players.SelectMany(p => p.AllItems));

            // 2) What the enemy team looks like.
            var enemies = players.Where(p => !p.Ally).ToList();
            double ad = 0, ap = 0; int marksmen = 0; var heal = new List<string>();
            foreach (var e in enemies)
            {
                var c = Champ(lcu, e.ChampId);
                string dmg = J.S(J.G(J.G(c, "tacticalInfo"), "damageType"));
                if (dmg == "kPhysical") ad += 1; else if (dmg == "kMagic") ap += 1; else { ad += 0.5; ap += 0.5; }
                if (J.A(J.G(c, "roles")).Any(r => J.S(r) == "marksman")) marksmen++;
                if (healers.Contains(J.S(J.G(c, "alias")))) heal.Add(e.Champ);
            }
            double total = Math.Max(1, ad + ap), adShare = ad / total, apShare = ap / total;
            plan.Summary = string.Format("Enemy: {0:0.#} AD / {1:0.#} AP{2}{3}", ad, ap,
                heal.Count > 0 ? " · healers: " + string.Join(", ", heal) : "", marksmen >= 2 ? " · " + marksmen + " auto-attackers" : "");

            // 3) Score every tank/support item for this lobby.
            var scored = new List<Tuple<double, ItemInfo, string>>();
            foreach (var i in items.Values)
            {
                if (!i.Completed || !IsTank(i) || plan.Core.Contains(i.Id) || (seen.Count > 20 && !seen.Contains(i.Id))) continue;
                string d = i.Desc;
                bool armor = i.Cats.Contains("Armor"), mr = i.Cats.Contains("SpellBlock");
                bool antiHeal = d.IndexOf("Grievous Wounds", StringComparison.OrdinalIgnoreCase) >= 0 || d.IndexOf("Wounds", StringComparison.OrdinalIgnoreCase) >= 0;
                bool slowsAttacks = d.IndexOf("Attack Speed", StringComparison.OrdinalIgnoreCase) >= 0 && armor;
                bool aura = i.Cats.Contains("Aura") || d.IndexOf("allies", StringComparison.OrdinalIgnoreCase) >= 0;
                double score = 0; string why = "";
                if (armor) { score += 2.2 * adShare; }
                if (mr) { score += 2.2 * apShare; }
                if (antiHeal && heal.Count > 0) { score += heal.Count >= 2 ? 2.5 : 1.2; }
                if (slowsAttacks && marksmen >= 2) score += 1.0;
                if (aura) score += 0.5;
                if (familiar.Contains(i.Id)) score += 0.8;
                if (i.Cats.Contains("Health")) score += 0.2;

                if (antiHeal && heal.Count > 0) why = "anti-heal vs " + string.Join(", ", heal.Take(2));
                else if (slowsAttacks && marksmen >= 2) why = "slows " + marksmen + " auto-attackers";
                else if (armor && mr) why = "armor + MR vs mixed damage";
                else if (armor && adShare >= 0.6) why = "armor: " + ad.ToString("0.#") + "/5 enemies deal AD";
                else if (mr && apShare >= 0.5) why = "magic resist vs " + ap.ToString("0.#") + " AP";
                else if (aura) why = "protects your team";
                else why = armor ? "armor" : mr ? "magic resist" : "tank stats";
                if (familiar.Contains(i.Id)) why += " · you build it";
                scored.Add(Tuple.Create(score, i, why));
            }
            // pick 3, avoiding two items that answer the exact same thing
            var picked = new List<string>();
            foreach (var t in scored.OrderByDescending(x => x.Item1))
            {
                string kind = t.Item3.Split('·')[0].Trim().Split(':')[0];
                if (picked.Count(k => k == kind) >= 2) continue;
                picked.Add(kind);
                plan.Next.Add(new Suggestion { Item = t.Item2.Id, Name = t.Item2.Name, Reason = t.Item3 });
                if (plan.Next.Count == 3) break;
            }
            // icons
            foreach (var id in plan.Core.Concat(plan.Next.Select(n => n.Item)))
            {
                ItemInfo i; if (!items.TryGetValue(id, out i) || plan.Icons.ContainsKey(id)) continue;
                var b = lcu.Bytes(i.Icon);
                Image img = null;
                if (b != null) try { using (var ms = new MemoryStream(b)) using (var raw = Image.FromStream(ms)) img = new Bitmap(raw, 32, 32); } catch { }
                plan.Icons[id] = img;
            }
            return plan;
        }

        public static string Name(int id) { ItemInfo i; return items.TryGetValue(id, out i) ? i.Name : ""; }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Il2Cpp;

namespace BabushkaMenu
{
    // Items tab: spawn anything the village shop or the factory sells, right in front of you.
    public partial class Mod
    {
        class SpawnEntry { public string Name; public float Price; public GameObject Prefab; public string Source; }

        readonly List<SpawnEntry> catalog = new List<SpawnEntry>();
        float catalogBuiltAt = -100f;
        string itemSearch = "";
        int itemSource;                        // 0 all, 1 shop, 2 factory
        Vector2 itemScroll;
        int spawnCount = 1;
        static readonly string[] SourceNames = { "All", "Shop", "Factory" };
        const string SearchChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZäöüÄÖÜß0123456789 -.'";

        void BuildCatalog()
        {
            catalog.Clear();
            try { var sm = ShopManager.Instance; if (sm != null && sm.ITEMS != null) foreach (var it in sm.ITEMS) Add(it, "Shop"); } catch { }
            try { var fm = FactoryManager.Instance; if (fm != null && fm.ITEMS != null) foreach (var it in fm.ITEMS) Add(it, "Factory"); } catch { }
            catalog.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            catalogBuiltAt = Time.unscaledTime;
        }

        void Add(ShopItem it, string source)
        {
            if (it == null || it.Prefab == null) return;
            string name = string.IsNullOrEmpty(it.Name) ? it.Prefab.name : it.Name;
            foreach (var e in catalog) if (e.Prefab.Pointer == it.Prefab.Pointer) return;      // same thing sold in two places
            catalog.Add(new SpawnEntry { Name = name, Price = it.Price, Prefab = it.Prefab, Source = source });
        }

        void SpawnItem(SpawnEntry e, int count)
        {
            var p = PlayerController.Instance;
            var cam = Camera.main;
            if (p == null || cam == null) { Say("Load into the world first"); return; }
            Vector3 fwd = cam.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = p.transform.forward;
            fwd.Normalize();
            int made = 0;
            for (int i = 0; i < count; i++)
            {
                // a little row in front of you, dropped from just above the ground so nothing spawns inside the floor
                Vector3 side = Vector3.Cross(Vector3.up, fwd) * ((i - (count - 1) / 2f) * 0.45f);
                Vector3 at = p.transform.position + fwd * 1.6f + side + Vector3.up * 1.2f;
                var hit = new RaycastHit();
                if (Physics.Raycast(at, Vector3.down, out hit, 6f)) at = hit.point + Vector3.up * 0.35f;
                var rot = Quaternion.LookRotation(-fwd, Vector3.up);
                try
                {
                    var go = UnityEngine.Object.Instantiate(e.Prefab, at, rot);
                    go.name = e.Prefab.name;                          // no "(Clone)", like bought items
                    if (!go.activeSelf) go.SetActive(true);
                    try { FactoryManager.GiveSaveKey(go); } catch { }  // so it's kept in your save
                    made++;
                }
                catch (Exception ex) { LoggerInstance.Warning("Spawn failed for " + e.Name + ": " + ex.Message); }
            }
            Say(made > 0 ? "Spawned " + (made > 1 ? made + "× " : "") + e.Name : "Couldn't spawn " + e.Name);
        }

        void TabItems(Rect c)
        {
            y0 = c.y;
            if (catalog.Count == 0 || Time.unscaledTime - catalogBuiltAt > 30f) BuildCatalog();

            var row = Row(c, 38);
            Ui.Field("itemsearch", new Rect(row.x, row.y, row.width - 3 * 78, row.height), ref itemSearch, "Search items…", SearchChars, 32);
            for (int i = 0; i < 3; i++)
            {
                var b = new Rect(row.xMax - (3 - i) * 78 + 6, row.y, 72, row.height);
                if (Ui.Button("src" + i, b, SourceNames[i], itemSource == i)) { itemSource = i; itemScroll = Vector2.zero; }
            }
            var amt = Row(c, 30);
            Ui.Text(new Rect(amt.x + 4, amt.y, 120, amt.height), "Amount", 13, Ui.C(1, 1, 1, 0.75f));
            int[] counts = { 1, 5, 10 };
            for (int i = 0; i < 3; i++)
                if (Ui.Button("cnt" + i, new Rect(amt.x + 80 + i * 58, amt.y, 52, amt.height), "×" + counts[i], spawnCount == counts[i])) spawnCount = counts[i];

            var shown = new List<SpawnEntry>();
            string q = itemSearch.Trim();
            foreach (var e in catalog)
            {
                if (itemSource == 1 && e.Source != "Shop") continue;
                if (itemSource == 2 && e.Source != "Factory") continue;
                if (q.Length > 0 && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                shown.Add(e);
            }
            Ui.Text(new Rect(amt.xMax - 200, amt.y, 196, amt.height), shown.Count + " of " + catalog.Count + " items", 11, Ui.C(1, 1, 1, 0.45f), TextAnchor.MiddleRight);

            var list = new Rect(c.x, y0, c.width, c.yMax - y0);
            Ui.Card(list);
            if (catalog.Count == 0) { Ui.Text(list, "No items found yet. Load into the world first.", 12, Ui.C(1, 1, 1, 0.5f), TextAnchor.MiddleCenter); return; }
            if (shown.Count == 0) { Ui.Text(list, "Nothing matches \"" + q + "\"", 12, Ui.C(1, 1, 1, 0.5f), TextAnchor.MiddleCenter); return; }

            var ev = Event.current;
            float rowH = 38f, contentH = shown.Count * rowH + 8;
            if (ev.type == EventType.ScrollWheel && list.Contains(ev.mousePosition)) { itemScroll.y += ev.delta.y * 20f; ev.Use(); }
            itemScroll.y = Mathf.Clamp(itemScroll.y, 0, Mathf.Max(0, contentH - list.height));

            GUI.BeginGroup(list, GUIContent.none, GUIStyle.none);
            for (int i = 0; i < shown.Count; i++)
            {
                float ry = 4 + i * rowH - itemScroll.y;
                if (ry + rowH < 0 || ry > list.height) continue;
                var rr = new Rect(6, ry, list.width - 12, rowH - 4);
                if (Ui.Hover(rr)) Ui.Rect(rr, Ui.C(1, 1, 1, 0.04f), 8f);
                var e = shown[i];
                Ui.Text(new Rect(rr.x + 10, rr.y, rr.width - 210, rr.height), e.Name, 13, Ui.C(1, 1, 1, 0.92f), TextAnchor.MiddleLeft, true);
                string price = e.Price > 0 ? e.Price.ToString("0.##", CultureInfo.InvariantCulture) + " ₽" : "";
                Ui.Text(new Rect(rr.xMax - 200, rr.y, 70, rr.height), e.Source, 11, Ui.C(1, 1, 1, 0.35f), TextAnchor.MiddleRight);
                Ui.Text(new Rect(rr.xMax - 126, rr.y, 50, rr.height), price, 11, Ui.C(1, 1, 1, 0.45f), TextAnchor.MiddleRight);
                if (Ui.Button("sp" + i + e.Name, new Rect(rr.xMax - 70, rr.y + 4, 66, rr.height - 8), "Spawn", true)) SpawnItem(e, spawnCount);
            }
            GUI.EndGroup();
        }
    }
}

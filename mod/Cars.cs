using System;
using System.Collections.Generic;
using UnityEngine;
using Il2Cpp;
using Il2CppNWH.VehiclePhysics2;

namespace BabushkaMenu
{
    // Vehicle TP tab: every car in the world, with "Bring" (car to you) and "Go" (you to the car).
    public partial class Mod
    {
        class CarEntry { public VehicleController Car; public string Name; public float Dist; }

        readonly List<CarEntry> carList = new List<CarEntry>();
        float carListAt = -100f;
        string carSearch = "";
        Vector2 carScroll;

        static string CarName(VehicleController v) { try { return v.gameObject.name.Replace("(Clone)", "").Trim(); } catch { return "Car"; } }

        void RefreshCars(PlayerController p)
        {
            carList.Clear();
            try
            {
                var all = UnityEngine.Object.FindObjectsByType<VehicleController>(FindObjectsSortMode.None);
                var origin = p != null ? p.transform.position : Vector3.zero;
                foreach (var v in all)
                {
                    if (v == null) continue;
                    carList.Add(new CarEntry { Car = v, Name = CarName(v), Dist = Vector3.Distance(v.transform.position, origin) });
                }
            }
            catch { }
            carList.Sort((a, b) => a.Dist.CompareTo(b.Dist));
            // same model twice? number them by distance so you can tell them apart
            var seen = new Dictionary<string, int>(); var total = new Dictionary<string, int>();
            foreach (var e in carList) total[e.Name] = (total.TryGetValue(e.Name, out var t) ? t : 0) + 1;
            foreach (var e in carList)
            {
                int n = (seen.TryGetValue(e.Name, out var s) ? s : 0) + 1; seen[e.Name] = n;
                if (total[e.Name] > 1) e.Name += " #" + n;
            }
            carListAt = Time.unscaledTime;
        }

        // car -> you: parks it beside you, like "Bring nearest car"
        void BringCar(PlayerController p, VehicleController v)
        {
            if (p == null || v == null) { Say("Load into the world first"); return; }
            if (p.currentVehicle == v) { Say("You're already in that car"); return; }
            var anchor = p.currentVehicle != null ? p.currentVehicle.transform : p.transform;
            var fwd = anchor.forward; fwd.y = 0; if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward; fwd.Normalize();
            Vector3 spot = anchor.position + fwd * (p.currentVehicle != null ? 8f : 5f);
            var hit = new RaycastHit();
            if (Physics.Raycast(spot + Vector3.up * 30f, Vector3.down, out hit, 80f)) spot = hit.point;
            var rot = Quaternion.LookRotation(Vector3.Cross(fwd, Vector3.up) * -1f, Vector3.up);
            var rb = v.vehicleRigidbody;
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            v.transform.SetPositionAndRotation(spot + Vector3.up * 0.8f, rot);
            if (rb != null) { rb.position = v.transform.position; rb.rotation = rot; }
            Say("Brought " + CarName(v));
        }

        // you -> car: lands beside it (or moves the car you're sitting in)
        void GoToCar(PlayerController p, VehicleController v)
        {
            if (p == null || v == null) { Say("Load into the world first"); return; }
            if (p.currentVehicle == v) { Say("You're already in that car"); return; }
            var ct = v.transform;
            Vector3 side = ct.right; side.y = 0; if (side.sqrMagnitude < 0.01f) side = Vector3.right; side.Normalize();
            Vector3 pos = ct.position + side * 3.2f;
            var hit = new RaycastHit();
            if (Physics.Raycast(pos + Vector3.up * 30f, Vector3.down, out hit, 80f)) pos = hit.point;
            var look = ct.position - pos; look.y = 0;
            float yaw = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look).eulerAngles.y : 0f;
            TeleportTo(p, pos, yaw, CarName(v));
        }

        void TabCars(Rect c, PlayerController p)
        {
            y0 = c.y;
            if (Time.unscaledTime - carListAt > 1.5f) RefreshCars(p);

            var row = Row(c, 38);
            Ui.Field("carsearch", new Rect(row.x, row.y, row.width - 90, row.height), ref carSearch, "Search cars…", SearchChars, 32);
            if (Ui.Button("carrefresh", new Rect(row.xMax - 82, row.y, 82, row.height), "Refresh")) RefreshCars(p);

            var shown = new List<CarEntry>();
            string q = carSearch.Trim();
            foreach (var e in carList)
            {
                if (e.Car == null) continue;
                if (q.Length > 0 && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                shown.Add(e);
            }
            var info = Row(c, 18);
            Ui.Text(new Rect(info.x + 4, info.y, info.width - 8, info.height), "Bring = car comes to you  ·  Go = you go to the car  ·  " + shown.Count + " of " + carList.Count + " cars", 11, Ui.C(1, 1, 1, 0.45f));

            var list = new Rect(c.x, y0, c.width, c.yMax - y0);
            Ui.Card(list);
            if (carList.Count == 0) { Ui.Text(list, "No cars found. Load into the world first.", 12, Ui.C(1, 1, 1, 0.5f), TextAnchor.MiddleCenter); return; }
            if (shown.Count == 0) { Ui.Text(list, "Nothing matches \"" + q + "\"", 12, Ui.C(1, 1, 1, 0.5f), TextAnchor.MiddleCenter); return; }

            var ev = Event.current;
            float rowH = 44f, contentH = shown.Count * rowH + 8;
            if (ev.type == EventType.ScrollWheel && list.Contains(ev.mousePosition)) { carScroll.y += ev.delta.y * 20f; ev.Use(); }
            carScroll.y = Mathf.Clamp(carScroll.y, 0, Mathf.Max(0, contentH - list.height));

            GUI.BeginGroup(list, GUIContent.none, GUIStyle.none);
            for (int i = 0; i < shown.Count; i++)
            {
                float ry = 4 + i * rowH - carScroll.y;
                if (ry + rowH < 0 || ry > list.height) continue;
                var rr = new Rect(6, ry, list.width - 12, rowH - 4);
                if (Ui.Hover(rr)) Ui.Rect(rr, Ui.C(1, 1, 1, 0.04f), 8f);
                var en = shown[i];
                bool driving = p != null && p.currentVehicle == en.Car;
                Ui.Text(new Rect(rr.x + 10, rr.y + 4, rr.width - 150, 18), en.Name + (driving ? "  (you're in it)" : ""), 13, Ui.C(1, 1, 1, 0.92f), TextAnchor.MiddleLeft, true);
                string dist = en.Car != null && p != null ? Mathf.RoundToInt(Vector3.Distance(en.Car.transform.position, p.transform.position)) + " m away" : "";
                Ui.Text(new Rect(rr.x + 10, rr.y + 22, rr.width - 150, 14), dist, 10, Ui.C(1, 1, 1, 0.4f));
                if (Ui.Button("cbring" + i, new Rect(rr.xMax - 124, rr.y + 4, 64, rr.height - 8), "Bring", true)) BringCar(p, en.Car);
                if (Ui.Button("cgo" + i, new Rect(rr.xMax - 54, rr.y + 4, 50, rr.height - 8), "Go")) GoToCar(p, en.Car);
            }
            GUI.EndGroup();
        }
    }
}

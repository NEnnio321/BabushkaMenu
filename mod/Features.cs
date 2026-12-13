using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;
using Il2Cpp;
using Il2CppNWH.VehiclePhysics2;
using Il2CppNWH.VehiclePhysics2.Powertrain;

namespace BabushkaMenu
{
    public partial class Mod
    {
        static Mod I;
        static bool blockedNow;

        // ---------- toggles ----------
        bool noWear, noBreak, speedo = true, superGrip, lowGravity, moonWorld, freecam;
        bool noStops, noCharges, cheapBribes, noReports, esp, espAngryOnly;
        float gripStrength = 0.5f, gravityMult = 0.35f, worldGravityMult = 0.3f, espDistance = 80f;

        // ---------- memory ----------
        PlayerController gravPlayer; float fallGravOrig;
        Vector3 worldGravOrig; bool worldGravChanged;
        VehicleController lastCar;
        RelationshipManager reportsMgr; float[] reportsOrig;
        GameObject fcObj; Camera fcCam, fcHidden; float fcYaw, fcPitch;
        int patchedCount;

        bool AnyFeatureOn() => noWear || noBreak || superGrip || lowGravity || moonWorld || freecam || noStops || noCharges || cheapBribes || noReports;

        void FeaturesOff()
        {
            noWear = noBreak = superGrip = lowGravity = moonWorld = noStops = noCharges = cheapBribes = noReports = false;
            if (freecam) { freecam = false; StopFreecam(); }
            RestoreGravity(); RestoreWorldGravity(); RestoreReports();
        }

        // ================= Harmony hooks =================
        void PatchGame()
        {
            I = this;
            // car wear
            foreach (var m in new[] { "WearBrakesByWork", "DetonationWear", "PunctureTyre", "WearEngine", "WearGasket", "WearRadiator",
                                      "WearTyre", "WearTyresByDistance", "ApplyOverheat", "ThrowRod", "AddLeak", "AddLeakSource", "RollOnRim" })
                Hook(typeof(VehicleCondition), m, nameof(SkipIfNoWear));
            foreach (var m in new[] { "WearSystem", "WearRole", "WearId", "WearByDistance" })
                Hook(typeof(VehicleConditionRules), m, nameof(SkipIfNoWear));
            Hook(typeof(LooseParts), "CrackSump", nameof(SkipIfNoWear));
            Hook(typeof(Attachable), "CheckBreak", nameof(SkipIfNoBreak));
            Hook(typeof(Detachable), "CheckBreak", nameof(SkipIfNoBreak));
            // police
            Hook(typeof(PoliceController), "BeginCarCheck", nameof(FalseIfNoStops));
            Hook(typeof(PoliceController), "BeginDentStop", nameof(FalseIfNoStops));
            Hook(typeof(PoliceController), "ChargeBlow", nameof(FalseIfNoCharges));
            Hook(typeof(PoliceController), "ChargeAssault", nameof(FalseIfNoCharges));
            Hook(typeof(PoliceController), "FileCrashCharge", nameof(FalseIfNoCharges));
            Hook(typeof(PoliceController), "ChargeBribery", nameof(SkipIfNoCharges));
            Hook(typeof(PoliceController), "ArrestBribePrice", nameof(CheapBribePrice));
            Hook(typeof(PoliceController), "BribeAnswerFor", nameof(BribeAlwaysTaken));
            // UI: Esc with the trainer open must not open the game's pause menu
            Hook(typeof(PauseMenuController), "TogglePauseMenu", nameof(BlockPauseWhileMenuOpen));
            LoggerInstance.Msg("Hooked " + patchedCount + " game functions.");
        }

        void Hook(Type t, string method, string prefix)
        {
            var pre = new HarmonyMethod(typeof(Mod).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
            bool any = false;
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (m.Name != method) continue;
                try { HarmonyInstance.Patch(m, pre); patchedCount++; any = true; }
                catch (Exception ex) { LoggerInstance.Warning("Couldn't hook " + t.Name + "." + method + ": " + ex.Message); }
            }
            if (!any) LoggerInstance.Warning("Not found: " + t.Name + "." + method);
        }

        static bool BlockPauseWhileMenuOpen()
        {
            if (I == null) return true;
            if (I.menuOpen) { I.EscInMenu(); return false; }
            if (Time.frameCount - I.escHandledFrame <= 2) return false;   // the same Esc press already closed the trainer
            return true;
        }

        static bool On(bool flag) => I != null && flag && !blockedNow;

        // return false = the game's original function is skipped
        static bool SkipIfNoWear() => !On(I.noWear);
        static bool SkipIfNoBreak() => !On(I.noBreak);
        static bool SkipIfNoCharges() => !On(I.noCharges);
        static bool FalseIfNoStops(ref bool __result) { if (On(I.noStops)) { __result = false; return false; } return true; }
        static bool FalseIfNoCharges(ref bool __result) { if (On(I.noCharges)) { __result = false; return false; } return true; }
        static bool CheapBribePrice(ref int __result) { if (On(I.cheapBribes)) { __result = 1; return false; } return true; }
        static bool BribeAlwaysTaken(ref BribeAnswer __result) { if (On(I.cheapBribes)) { __result = BribeAnswer.Taken; return false; } return true; }

        // ================= per-frame =================
        void FeaturesTick(PlayerController p, VehicleController car, bool keys)
        {
            if (car != null) lastCar = car;

            if (lowGravity && p != null) ApplyGravity(p); else RestoreGravity();
            if (moonWorld) ApplyWorldGravity(); else RestoreWorldGravity();
            if (noReports) ApplyReports(); else RestoreReports();

            if (freecam && fcObj == null) StartFreecam();
            if (!freecam && fcObj != null) StopFreecam();
            if (freecam) FreecamTick(keys);
        }

        public override void OnFixedUpdate()
        {
            if (blockedNow || !superGrip) return;
            var p = PlayerController.Instance;
            var car = p != null ? p.currentVehicle : null;
            if (car == null) return;
            var rb = car.vehicleRigidbody;
            if (rb == null) return;
            var t = car.transform;
            Vector3 local = t.InverseTransformDirection(rb.linearVelocity);
            local.x *= 1f - Mathf.Clamp01(gripStrength * 0.25f);   // kill sideways sliding
            rb.linearVelocity = t.TransformDirection(local);
            float speed = Mathf.Abs(local.z);
            rb.AddForce(-t.up * speed * gripStrength * 0.6f, ForceMode.Acceleration);   // downforce
        }

        // ---------- gravity ----------
        void ApplyGravity(PlayerController p)
        {
            if (gravPlayer == null || gravPlayer.Pointer != p.Pointer) { RestoreGravity(); gravPlayer = p; fallGravOrig = p.fallGravity; }
            p.fallGravity = fallGravOrig * gravityMult;
        }
        void RestoreGravity() { try { if (gravPlayer != null) gravPlayer.fallGravity = fallGravOrig; } catch { } gravPlayer = null; }

        void ApplyWorldGravity()
        {
            if (!worldGravChanged) { worldGravOrig = Physics.gravity; worldGravChanged = true; }
            Physics.gravity = worldGravOrig * worldGravityMult;
        }
        void RestoreWorldGravity() { if (worldGravChanged) { Physics.gravity = worldGravOrig; worldGravChanged = false; } }

        // ---------- crime reports ----------
        CrimeReportChances[] ReportSets(RelationshipManager rm) =>
            new[] { rm.vandalismChances, rm.hitPersonChances, rm.moonshineChances, rm.crueltyChances, rm.livestockChances };

        void ApplyReports()
        {
            var rm = RelationshipManager.Instance;
            if (rm == null) return;
            if (reportsMgr == null || reportsMgr.Pointer != rm.Pointer)
            {
                RestoreReports();
                var sets = ReportSets(rm);
                reportsOrig = new float[sets.Length * 3];
                for (int i = 0; i < sets.Length; i++) if (sets[i] != null) { reportsOrig[i * 3] = sets[i].bad; reportsOrig[i * 3 + 1] = sets[i].neutral; reportsOrig[i * 3 + 2] = sets[i].good; }
                reportsMgr = rm;
            }
            foreach (var s in ReportSets(rm)) if (s != null) { s.bad = 0f; s.neutral = 0f; s.good = 0f; }
        }

        void RestoreReports()
        {
            try
            {
                if (reportsMgr != null && reportsOrig != null)
                {
                    var sets = ReportSets(reportsMgr);
                    for (int i = 0; i < sets.Length; i++) if (sets[i] != null) { sets[i].bad = reportsOrig[i * 3]; sets[i].neutral = reportsOrig[i * 3 + 1]; sets[i].good = reportsOrig[i * 3 + 2]; }
                }
            }
            catch { }
            reportsMgr = null; reportsOrig = null;
        }

        // ---------- freecam ----------
        void StartFreecam()
        {
            try
            {
                var main = Camera.main;
                if (main == null) { freecam = false; Say("No camera found"); return; }
                fcHidden = main;
                fcObj = new GameObject("BabushkaFreecam");
                UnityEngine.Object.DontDestroyOnLoad(fcObj);
                fcCam = fcObj.AddComponent<Camera>();
                fcCam.CopyFrom(main);
                fcObj.transform.SetPositionAndRotation(main.transform.position, main.transform.rotation);
                var e = main.transform.eulerAngles;
                fcYaw = e.y; fcPitch = e.x > 180f ? e.x - 360f : e.x;
                main.enabled = false;
                Say("Freecam ON");
            }
            catch (Exception ex) { freecam = false; LoggerInstance.Warning("Freecam failed: " + ex.Message); Say("Freecam failed"); }
        }

        void StopFreecam()
        {
            try { if (fcHidden != null) fcHidden.enabled = true; } catch { }
            try { if (fcObj != null) UnityEngine.Object.Destroy(fcObj); } catch { }
            fcObj = null; fcCam = null; fcHidden = null;
        }

        void FreecamTick(bool keys)
        {
            if (fcObj == null) return;
            var t = fcObj.transform;
            if (keys)
            {
                try
                {
                    var mouse = Mouse.current;
                    if (mouse != null)
                    {
                        Vector2 d = mouse.delta.ReadValue();
                        fcYaw += d.x * 0.08f;
                        fcPitch = Mathf.Clamp(fcPitch - d.y * 0.08f, -89f, 89f);
                    }
                }
                catch { }
                Vector3 dir = Vector3.zero;
                if (KeyHeld(VK_W)) dir += t.forward;
                if (KeyHeld(VK_S)) dir -= t.forward;
                if (KeyHeld(VK_D)) dir += t.right;
                if (KeyHeld(VK_A)) dir -= t.right;
                if (KeyHeld(VK_SPACE)) dir += Vector3.up;
                if (KeyHeld(VK_LCTRL)) dir -= Vector3.up;
                float sp = flySpeed * (KeyHeld(VK_LSHIFT) ? 3f : 1f);
                if (dir.sqrMagnitude > 0.001f) t.position += dir.normalized * sp * Time.unscaledDeltaTime;
            }
            t.rotation = Quaternion.Euler(fcPitch, fcYaw, 0f);
        }

        void PlayerToFreecam(PlayerController p)
        {
            if (p == null || fcObj == null) { Say("Turn freecam on first"); return; }
            var pos = fcObj.transform.position;
            var hit = new RaycastHit();
            if (Physics.Raycast(pos, Vector3.down, out hit, 500f)) pos = hit.point;
            freecam = false; StopFreecam();
            TeleportTo(p, pos, fcYaw, "camera");
        }

        void GoToLastCar(PlayerController p)
        {
            if (p == null) return;
            if (lastCar == null) { Say("No car remembered yet - drive one first"); return; }
            if (p.currentVehicle != null) { Say("You're already in a car"); return; }
            var t = lastCar.transform;
            Vector3 spot = t.position - t.right * 2.6f;
            var hit = new RaycastHit();
            if (Physics.Raycast(spot + Vector3.up * 5f, Vector3.down, out hit, 20f)) spot = hit.point;
            TeleportTo(p, spot, t.eulerAngles.y + 90f, "your car");
        }

        // ================= on-screen extras =================
        void DrawSpeedo()
        {
            var p = PlayerController.Instance;
            var car = p != null ? p.currentVehicle : null;
            if (car == null) return;
            float kmh = 0f, rpm = 0f, red = 6000f, fuel = FuelPercent(car); string gear = "-";
            try { var rb = car.vehicleRigidbody; if (rb != null) kmh = rb.linearVelocity.magnitude * 3.6f; } catch { }
            try
            {
                var pt = car.powertrain;
                if (pt != null && pt.engine != null) { rpm = pt.engine.OutputRPM; if (pt.engine.revLimiterRPM > 1000f) red = pt.engine.revLimiterRPM; }
                if (pt != null && pt.transmission != null) gear = pt.transmission.GearName;
            }
            catch { }
            Ui.Alpha = 1f;
            var r = new Rect(Screen.width - 236, Screen.height - 136, 218, 116);
            Ui.Panel(r, 24f);
            Ui.Text(new Rect(r.x + 16, r.y + 8, 130, 50), Mathf.RoundToInt(kmh).ToString(), 40, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);
            Ui.Text(new Rect(r.x + 16, r.y + 52, 100, 16), "km/h", 11, Ui.C(1, 1, 1, 0.5f));
            var gr = new Rect(r.xMax - 64, r.y + 14, 48, 48);
            Ui.Glass(gr, 14f, Ui.Accent, 0.35f, 0.3f, 0.4f);
            Ui.Text(gr, string.IsNullOrEmpty(gear) ? "-" : gear, 22, Ui.C(1, 1, 1), TextAnchor.MiddleCenter, true);
            float rt = Mathf.Clamp01(rpm / red);
            var bar = new Rect(r.x + 16, r.y + 76, r.width - 32, 6);
            Ui.Rect(bar, Ui.C(1, 1, 1, 0.12f), 3f);
            Color rc = rt > 0.9f ? new Color(1f, 0.3f, 0.3f) : Ui.Accent;
            Ui.Rect(new Rect(bar.x, bar.y, Mathf.Max(6, bar.width * rt), bar.height), Ui.WithA(rc, 1f), 3f);
            Ui.Text(new Rect(r.x + 16, r.y + 86, 120, 16), Mathf.RoundToInt(rpm) + " rpm", 11, Ui.C(1, 1, 1, 0.55f));
            if (fuel >= 0) Ui.Text(new Rect(r.xMax - 116, r.y + 86, 100, 16), "fuel " + Mathf.RoundToInt(fuel * 100) + "%", 11, Ui.C(1, 1, 1, fuel < 0.15f ? 1f : 0.55f), TextAnchor.MiddleRight);
        }

        void DrawEsp()
        {
            if (Event.current.type != EventType.Repaint) return;
            var rm = RelationshipManager.Instance;
            var cam = fcCam != null ? fcCam : Camera.main;
            if (rm == null || cam == null || rm.relations == null) return;
            Ui.Alpha = 1f;
            Vector3 camPos = cam.transform.position;
            foreach (var rel in rm.relations)
            {
                try
                {
                    if (rel == null || !rel.isActiveAndEnabled) continue;
                    Vector3 eye = rel.Eye + Vector3.up * 0.35f;
                    float dist = Vector3.Distance(camPos, eye);
                    if (dist > espDistance) continue;
                    Vector3 sp = cam.WorldToScreenPoint(eye);
                    if (sp.z <= 0f) continue;
                    RelationshipRecord rec = null;
                    try { if (rm.book != null) rec = MemoryRules.Find(rm.book, rel.Id); } catch { }
                    RelationState st = rec != null ? rec.state : RelationState.Stranger;
                    bool angry = rec != null && rec.offenseCount > 0 && st == RelationState.Bad;
                    if (espAngryOnly && st != RelationState.Bad) continue;
                    string name = string.IsNullOrEmpty(rel.KnownName) ? "Stranger" : rel.KnownName;
                    Color dot = st == RelationState.Good ? new Color(0.25f, 0.85f, 0.4f) : st == RelationState.Bad ? new Color(1f, 0.32f, 0.32f) : st == RelationState.Neutral ? new Color(0.95f, 0.8f, 0.3f) : new Color(0.75f, 0.75f, 0.8f);
                    string label = name + "  " + Mathf.RoundToInt(dist) + "m" + (angry ? "  !" : "");
                    float w = label.Length * 7f + 34f;
                    float fade = Mathf.Clamp01((espDistance - dist) / 15f);
                    var r = new Rect(sp.x - w / 2f, Screen.height - sp.y - 13f, w, 24f);
                    Ui.Alpha = fade;
                    Ui.Pill(r);
                    Ui.Alpha = 1f;
                    Ui.Rect(new Rect(r.x + 10, r.y + 8, 8, 8), new Color(dot.r, dot.g, dot.b, fade), 4f);
                    Ui.Text(new Rect(r.x + 24, r.y, r.width - 28, r.height), label, 12, new Color(1, 1, 1, 0.95f * fade));
                }
                catch { }
            }
        }

        // ================= Police tab =================
        void TabPolice(Rect c)
        {
            y0 = c.y;
            Ui.Section(Row(c, 16), "Stay out of trouble");
            Ui.Toggle("nostop", Row(c, 48), "Never get pulled over", ref noStops, "No car checks and no stops for a dented car");
            Ui.Toggle("nocharge", Row(c, 48), "No new charges", ref noCharges, "Crashes, hitting people and bribery aren't charged");
            Ui.Toggle("noreport", Row(c, 48), "Nobody reports you", ref noReports, "Villagers never call in vandalism, moonshine, accidents, animals");
            Ui.Toggle("bribe", Row(c, 48), "Bribes always work", ref cheapBribes, "Arrest bribe costs 1 ₽ and the officer always takes it");
            y0 += 4;
            if (Ui.Button("polclear", Row(c, 36), "Clear all current charges", true)) ClearPolice();
            Ui.Text(Row(c, 18), patchedCount > 0 ? "Hooked into " + patchedCount + " game functions" : "Game hooks didn't load - check the log", 11, Ui.C(1, 1, 1, 0.4f));
        }
    }
}

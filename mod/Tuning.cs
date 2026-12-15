using System;
using System.Globalization;
using UnityEngine;
using Il2Cpp;
using Il2CppNWH.VehiclePhysics2;

namespace BabushkaMenu
{
    // Tuning tab: ignition timing (distributor), carb mixture screw, Weber carbs and turbo boost
    // for the car you're sitting in, using the game's own tuning code. Live knock / ping / roughness readouts.
    public partial class Mod
    {
        float tuneTiming, tuneTurbo; int tuneCarb = -1, tuneWebers = -1;
        bool tuneTimingDrag, tuneTurboDrag, tuneCarbDrag, tuneWebersDrag;
        IntPtr tunedCar;

        static string F1(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        static string F2(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        // Turn a screw (bolt) to a stage using the game's own Tighten/Untighten, so the game reacts like you used a tool.
        static void TurnBoltTo(Bolt b, int target)
        {
            if (b == null) return;
            target = Mathf.Clamp(target, 0, b.MaxStage);
            for (int guard = 0; guard < 64 && b.Stage != target; guard++)
            {
                int before = b.Stage;
                if (target > before) b.Tighten(); else b.Untighten();
                if (b.Stage == before) break;                              // stuck (e.g. at a limit)
                if (Math.Abs(target - b.Stage) > Math.Abs(target - before))
                {   // that call went the other way on this bolt: undo and use the opposite
                    if (target > before) { b.Untighten(); b.Untighten(); } else { b.Tighten(); b.Tighten(); }
                    if (Math.Abs(target - b.Stage) >= Math.Abs(target - before)) break;
                }
            }
        }

        // The game keeps its own copy of these settings and re-applies it, so update the copy too.
        static void SetCarb(VehicleCondition vc, Bolt carb, int stage)
        {
            TurnBoltTo(carb, stage);
            int now = carb.Stage;
            try { if (vc != null) { if (vc.state != null) vc.state.carbStage = now; vc.pendingCarbStage = now; vc.watchedCarbStage = now; } } catch { }
            try { if (vc != null) vc.UseCarbScrew(carb); } catch { }
            try { if (vc != null) vc.UpdateCarbPower(); } catch { }
        }

        static void SetWebers(KopekTuning kt, Bolt w, int stage)
        {
            TurnBoltTo(w, stage);
            int now = w.Stage;
            try { if (kt != null) { kt.pendingWebersStage = now; kt.heldWebersStage = now; kt.holdWebersUntil = 0; } } catch { }
        }

        static void SetTiming(KopekTuning kt, float deg)
        {
            try { kt.SetTiming(deg); } catch { }
            try { kt.timing = deg; } catch { }
        }

        void TabTuning(Rect c, PlayerController p)
        {
            y0 = c.y;
            var car = p != null ? p.currentVehicle : null;
            if (car == null)
            {
                var card0 = Row(c, 70); Ui.Card(card0);
                Ui.Text(card0, "Sit in a car to tune it.", 13, Ui.C(1, 1, 1, 0.6f), TextAnchor.MiddleCenter);
                return;
            }
            KopekTuning kt = null; VehicleCondition vc = null; Bolt carb = null, webers = null;
            try { kt = car.GetComponentInChildren<KopekTuning>(); } catch { }
            try { vc = VehicleCondition.Of(car); } catch { }
            try { carb = MechanicCar.CarbScrew(car); } catch { }
            try { if (kt != null) webers = kt.webersScrew; } catch { }

            if (tunedCar != car.Pointer) { tunedCar = car.Pointer; tuneTimingDrag = tuneTurboDrag = tuneCarbDrag = tuneWebersDrag = false; }

            // ---- live readout
            var card = Row(c, 74); Ui.Card(card);
            float rpm = 0, knock = 0, ping = 0, rough = 0, mix = -1;
            try { if (kt != null) { rpm = kt.EngineRpm; knock = kt.Knock; ping = kt.Ping; rough = kt.Rough; } } catch { }
            try { if (vc != null) mix = vc.Mixture; } catch { }
            string[] lbl = { "RPM", "KNOCK", "PING", "ROUGH", "MIXTURE" };
            string[] val = { Mathf.RoundToInt(rpm).ToString(), F2(knock), F2(ping), F2(rough), mix >= 0 ? F2(mix) : "—" };
            float[] bad = { 0, knock, ping, rough, 0 };
            float cw = (card.width - 24) / 5f;
            for (int i = 0; i < 5; i++)
            {
                Ui.Text(new Rect(card.x + 14 + i * cw, card.y + 12, cw, 14), lbl[i], 10, Ui.WithA(Ui.Accent, 1f), TextAnchor.MiddleLeft, true);
                Color vcol = bad[i] > 0.5f ? new Color(1f, 0.45f, 0.45f) : bad[i] > 0.15f ? new Color(1f, 0.82f, 0.35f) : Color.white;
                Ui.Text(new Rect(card.x + 14 + i * cw, card.y + 30, cw, 28), val[i], 18, Ui.WithA(vcol, 1f), TextAnchor.MiddleLeft, true);
            }
            Ui.Text(new Rect(card.x + 14, card.y + 56, card.width - 28, 14), "Engine running? Rev it and watch knock / ping / rough while you adjust.", 10, Ui.C(1, 1, 1, 0.4f));

            // ---- ignition timing (distributor)
            Ui.Section(Row(c, 16), "Ignition timing (distributor)");
            if (kt == null) Ui.Text(Row(c, 24), "This car has no tuning data.", 12, Ui.C(1, 1, 1, 0.5f));
            else
            {
                float tMin = -10f, tMax = 30f;
                try { tMin = KopekTuningRules.TimingMin; tMax = KopekTuningRules.TimingMax; } catch { }
                if (!tuneTimingDrag) { try { tuneTiming = kt.TimingDeg; } catch { } }
                var tr = Row(c, 44);
                bool was = tuneTimingDrag;
                Ui.Slider("tune_t", tr, "Timing (° advance)", ref tuneTiming, tMin, tMax, F1(tuneTiming) + "°");
                tuneTimingDrag = Ui.SliderActive("tune_t");
                if (was && !tuneTimingDrag) { SetTiming(kt, tuneTiming); Say("Timing set to " + F1(kt.TimingDeg) + "°"); }
                var br = Row(c, 32); float bw = (br.width - 8) / 2f;
                if (Ui.Button("t_dn", new Rect(br.x, br.y, bw, br.height), "Retard 1 step")) { try { kt.TurnTiming(-1); SetTiming(kt, kt.TimingDeg); } catch { } }
                if (Ui.Button("t_up", new Rect(br.x + bw + 8, br.y, bw, br.height), "Advance 1 step")) { try { kt.TurnTiming(1); SetTiming(kt, kt.TimingDeg); } catch { } }
            }

            // ---- carb mixture screw
            Ui.Section(Row(c, 16), "Carburetor mixture screw");
            if (carb == null) Ui.Text(Row(c, 24), "No carb screw found on this car.", 12, Ui.C(1, 1, 1, 0.5f));
            else
            {
                int max = Math.Max(1, carb.MaxStage);
                if (!tuneCarbDrag) tuneCarb = carb.Stage;
                float fc = tuneCarb;
                bool was = tuneCarbDrag;
                Ui.Slider("tune_c", Row(c, 44), "Screw (lean ↔ rich)", ref fc, 0, max, Mathf.RoundToInt(fc) + " / " + max);
                tuneCarb = Mathf.RoundToInt(fc);
                tuneCarbDrag = Ui.SliderActive("tune_c");
                if (was && !tuneCarbDrag && tuneCarb != carb.Stage) { SetCarb(vc, carb, tuneCarb); Say("Carb screw at " + carb.Stage + " / " + max); }
            }

            // ---- webers (only if fitted)
            bool hasWebers = false; try { hasWebers = kt != null && kt.HasWebers && webers != null; } catch { }
            if (hasWebers)
            {
                Ui.Section(Row(c, 16), "Weber carbs");
                int max = Math.Max(1, webers.MaxStage);
                if (!tuneWebersDrag) tuneWebers = webers.Stage;
                float fw = tuneWebers;
                bool was = tuneWebersDrag;
                Ui.Slider("tune_w", Row(c, 44), "Weber screw", ref fw, 0, max, Mathf.RoundToInt(fw) + " / " + max);
                tuneWebers = Mathf.RoundToInt(fw);
                tuneWebersDrag = Ui.SliderActive("tune_w");
                if (was && !tuneWebersDrag && tuneWebers != webers.Stage) { SetWebers(kt, webers, tuneWebers); Say("Weber screw at " + webers.Stage + " / " + max); }
            }

            // ---- turbo (only if fitted)
            bool hasTurbo = false; try { hasTurbo = kt != null && kt.TurboFitted; } catch { }
            if (hasTurbo)
            {
                Ui.Section(Row(c, 16), "Turbo");
                float bMin = 0.2f, bMax = 1.5f, safe = 0.8f;
                try { bMin = KopekTuningRules.TurboBarMin; bMax = KopekTuningRules.TurboBarMax; safe = KopekTuningRules.TurboSafeBar; } catch { }
                if (!tuneTurboDrag) { try { tuneTurbo = kt.TurboBar; } catch { } }
                bool was = tuneTurboDrag;
                Ui.Slider("tune_b", Row(c, 44), "Boost (safe ≈ " + F2(safe) + " bar)", ref tuneTurbo, bMin, bMax, F2(tuneTurbo) + " bar");
                tuneTurboDrag = Ui.SliderActive("tune_b");
                if (was && !tuneTurboDrag) { try { kt.SetTurboBar(tuneTurbo); Say("Boost set to " + F2(tuneTurbo) + " bar"); } catch { Say("Couldn't set boost"); } }
            }
            else if (kt != null) Ui.Text(Row(c, 18), "No turbo fitted (it shows up here once you fit one).", 11, Ui.C(1, 1, 1, 0.4f));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;
using Il2Cpp;
using Il2CppNWH.VehiclePhysics2;
using Il2CppNWH.VehiclePhysics2.Modules.Fuel;
using Il2CppNWH.VehiclePhysics2.Damage;
using Il2CppNWH.VehiclePhysics2.Powertrain;
using Il2CppRedLife.Online;

[assembly: MelonInfo(typeof(BabushkaMenu.Mod), "Babushka Menu", "2.8.0", "Ennio")]
[assembly: MelonGame("Black Sea Studios", "Red Life")]

namespace BabushkaMenu
{
    public partial class Mod : MelonMod
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        static bool KeyHeld(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        readonly bool[] wasDown = new bool[256];
        bool Pressed(int vk) { bool d = KeyHeld(vk); bool edge = d && !wasDown[vk]; wasDown[vk] = d; return edge; }

        const int VK_F1 = 0x70, VK_F2 = 0x71, VK_F3 = 0x72, VK_F4 = 0x73, VK_F5 = 0x74, VK_F6 = 0x75, VK_F7 = 0x76,
                  VK_F8 = 0x77, VK_F9 = 0x78, VK_F10 = 0x79, VK_F11 = 0x7A, VK_INSERT = 0x2D, VK_HOME = 0x24, VK_END = 0x23, VK_PGUP = 0x21, VK_ESCAPE = 0x1B,
                  VK_W = 0x57, VK_A = 0x41, VK_S = 0x53, VK_D = 0x44, VK_N = 0x4E, VK_SPACE = 0x20, VK_LCTRL = 0xA2, VK_LSHIFT = 0xA0;

        // ---------- menu state ----------
        bool menuOpen; float openT;
        Rect win = new Rect(80, 40, 680, 600);
        bool dragging; Vector2 dragOff;
        int tab; static readonly string[] Tabs = { "Player", "Money", "Items", "Vehicle", "Tuning", "World", "Teleport", "Vehicle TP", "People", "Police", "Debug", "Settings" };
        string toast = ""; float toastAt = -10f;

        // ---------- settings ----------
        int accentIdx; bool showHud = true; bool prefsDirty;
        static readonly Color[] Accents = { new Color(0.04f, 0.52f, 1f), new Color(0.19f, 0.82f, 0.35f), new Color(0.69f, 0.32f, 0.87f), new Color(1f, 0.58f, 0f), new Color(1f, 0.22f, 0.37f) };
        static readonly string[] AccentNames = { "Blue", "Green", "Purple", "Orange", "Pink" };

        // ---------- cheats ----------
        bool freezeNeeds, fastWalk, superJump, fly, noclip, fovOn, slowMo, showCoords;
        float fov = 90f, fovOrig = -1f, gameSpeed = 0.5f; PlayerController fovPlayer; bool flyWasOn;
        string coordInput = "";
        float walkMult = 2f, jumpMult = 2f, flySpeed = 15f;
        bool keepMoney; string moneyInput = "", moneyRemoveInput = "";
        bool infiniteFuel, carBoost, autoRepair, nitro;
        float powerMult = 2f, nitroForce = 12f; float nextRepair;
        bool freezeTime, timeSpeedOn; float timeSpeed = 1f, hourSlider = 12f; float timeScaleOriginal = -1f; bool hourDragging;
        bool calmVillagers; float nextCalm;

        // remembered originals
        EngineComponent boostedEngine; float engineOriginal;
        PlayerController walkPlayer; float walkOrig, runOrig;
        PlayerController jumpPlayer; float jumpOrig;

        // control lock (menu open / flying)
        bool moveBlocked, lookBlocked; bool savedCanMove, savedCanLook;
        bool cursorTaken; CursorLockMode savedLock; bool savedVisible;
        readonly List<InputAction> disabledActions = new List<InputAction>();
        bool flyColliderOff;

        // teleport spots
        class Spot { public string Name; public Vector3 Pos; public float Yaw; }
        readonly List<Spot> spots = new List<Spot>();
        MelonPreferences_Entry<int> prefAccent; MelonPreferences_Entry<bool> prefHud; MelonPreferences_Entry<string> prefSpots;
        MelonPreferences_Entry<bool> prefSound, prefSpeedo; MelonPreferences_Entry<float> prefVolume, prefClarity;

        public override void OnInitializeMelon()
        {
            Load();
            try { PatchGame(); } catch (Exception ex) { LoggerInstance.Warning("Hooks failed: " + ex.Message); }
            Ui.Accent = Accents[accentIdx];
            LoggerInstance.Msg("Babushka Menu 2.8 loaded. F1 = menu. Solo only.");
        }

        // ================= online safety =================
        string blockReason = "";
        bool OnlineBlocked()
        {
            blockReason = "";
            try
            {
                if (Online.IsGuest) { blockReason = "You joined someone else's game"; return true; }
                if (Online.Active)
                {
                    int count = 2;
                    try { count = Online.Players.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<PlayerInfo>>().Count; } catch { }
                    if (count > 1) { blockReason = "Other players are in your game"; return true; }
                }
                var p = Session.Phase;
                if (p == SessionPhase.Connecting || p == SessionPhase.Handshake || p == SessionPhase.DownloadingWorld)
                { blockReason = "Joining an online session"; return true; }
            }
            catch { }
            return false;
        }

        void Say(string m) { toast = m; toastAt = Time.unscaledTime; LoggerInstance.Msg(m); }

        // ================= update =================
        public override void OnUpdate()
        {
            bool focused = Application.isFocused;
            if (!focused) for (int i = 0; i < wasDown.Length; i++) wasDown[i] = false;

            if (focused && Pressed(VK_F1)) { menuOpen = !menuOpen; Ui.FocusedField = null; Sfx.Play(menuOpen ? Sfx.Kind.Open : Sfx.Kind.Close); }
            // Esc while the menu is open: leave a text box, or close the menu. Never reaches the game's pause menu.
            bool escNow = focused && Pressed(VK_ESCAPE);
            if (escNow && menuOpen) EscInMenu();
            openT = Mathf.MoveTowards(openT, menuOpen ? 1f : 0f, Time.unscaledDeltaTime / 0.18f);

            bool blocked = OnlineBlocked();
            blockedNow = blocked;
            if (blocked && AnyCheatOn()) TurnEverythingOff("Online session detected - all cheats OFF");

            var player = PlayerController.Instance;
            UpdateControlLock(player, blocked);

            if (blocked) return;

            var gm = GameManager.Instance;
            var clock = ClockController.Instance;
            var car = player != null ? player.currentVehicle : null;

            if (focused && !menuOpen)
            {
            }

            // ---- player ----
            if (freezeNeeds && gm != null) KeepNeedsZero(gm);
            if (player != null)
            {
                if (fastWalk) ApplyWalk(player); else RestoreWalk();
                if (superJump) ApplyJump(player); else RestoreJump();
                if ((fly || noclip) && car == null) FlyTick(player, focused && !menuOpen && !freecam); else StopFly(player);
                if (fovOn) ApplyFov(player); else RestoreFov();
            }
            if (keepMoney && gm != null && gm.PlayerMoney < 100000.0) gm.AddMoney(100000.0 - gm.PlayerMoney);

            // ---- vehicle ----
            if (infiniteFuel) KeepFuelFull(car);
            if (carBoost && car != null) ApplyBoost(car); else RestoreEngine();
            if (autoRepair && car != null && Time.unscaledTime > nextRepair) { RepairCar(car, false); nextRepair = Time.unscaledTime + 2f; }
            if (nitro && car != null && focused && !menuOpen && KeyHeld(VK_N))
            {
                var rb = car.vehicleRigidbody;
                if (rb != null) rb.AddForce(car.transform.forward * nitroForce, ForceMode.Acceleration);
            }

            FeaturesTick(player, car, focused && !menuOpen);

            // ---- world ----
            if (clock != null) ApplyTimeScale(clock);
            Time.timeScale = slowMo ? gameSpeed : (Time.timeScale < 0.999f && slowMoWasOn ? 1f : Time.timeScale);
            slowMoWasOn = slowMo;
            if (calmVillagers && Time.unscaledTime > nextCalm) { EveryoneLikesYou(false); nextCalm = Time.unscaledTime + 5f; }
        }

        bool AnyCheatOn() => AnyFeatureOn() || freezeNeeds || fastWalk || superJump || fly || noclip || fovOn || slowMo || keepMoney || infiniteFuel || carBoost || autoRepair || nitro || freezeTime || timeSpeedOn || calmVillagers;

        void TurnEverythingOff(string msg)
        {
            freezeNeeds = fastWalk = superJump = fly = noclip = fovOn = slowMo = keepMoney = infiniteFuel = carBoost = autoRepair = nitro = freezeTime = timeSpeedOn = calmVillagers = false;
            RestoreWalk(); RestoreJump(); RestoreEngine(); RestoreFov(); StopFly(PlayerController.Instance); if (slowMoWasOn) { Time.timeScale = 1f; slowMoWasOn = false; }
            FeaturesOff();
            var c = ClockController.Instance; if (c != null) ApplyTimeScale(c);
            Say(msg);
        }

        static string OnOff(bool b) => b ? "ON" : "OFF";

        // ================= control lock =================
        void UpdateControlLock(PlayerController p, bool blocked)
        {
            bool wantLook = menuOpen || (freecam && !blocked);
            bool wantMove = menuOpen || (freecam && !blocked) || ((fly || noclip) && !blocked && p != null && p.currentVehicle == null);

            if (p != null)
            {
                try
                {
                    if (wantMove && !moveBlocked) { savedCanMove = p.CanMove; moveBlocked = true; }
                    if (wantMove) p.CanMove = false;
                    if (!wantMove && moveBlocked) { p.CanMove = savedCanMove; moveBlocked = false; }

                    if (wantLook && !lookBlocked) { savedCanLook = p.CanLook; lookBlocked = true; }
                    if (wantLook) p.CanLook = false;
                    if (!wantLook && lookBlocked) { p.CanLook = savedCanLook; lookBlocked = false; }
                }
                catch { moveBlocked = lookBlocked = false; }

                if (menuOpen && disabledActions.Count == 0)
                {
                    TryDisable(p.fireAction); TryDisable(p.altFireAction); TryDisable(p.useAction); TryDisable(p.scrollAction);
                    TryDisable(p.zoomAction); TryDisable(p.walletAction); TryDisable(p.lookAction); TryDisable(p.jumpAction);
                }
            }
            else { moveBlocked = lookBlocked = false; }

            if (!menuOpen && disabledActions.Count > 0)
            {
                foreach (var a in disabledActions) { try { a.Enable(); } catch { } }
                disabledActions.Clear();
            }

            if (menuOpen)
            {
                if (!cursorTaken) { savedLock = Cursor.lockState; savedVisible = Cursor.visible; cursorTaken = true; }
                Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            }
            else if (cursorTaken)
            {
                Cursor.lockState = savedLock; Cursor.visible = savedVisible; cursorTaken = false;
                cursorRepair = true; repairUntil = -1f; repairStarted = Time.unscaledTime;
            }

            // Safety net: once you're back in normal gameplay after the menu closed, make sure the cursor is
            // locked and hidden again, even if some game screen in between remembered it as "free".
            if (!menuOpen && cursorRepair)
            {
                if (Time.unscaledTime - repairStarted > 120f) cursorRepair = false;
                else if (InGameplay(p))
                {
                    if (repairUntil < 0f) repairUntil = Time.unscaledTime + 0.5f;
                    if (Time.unscaledTime < repairUntil) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
                    else cursorRepair = false;
                }
                else repairUntil = -1f;
            }
        }

        bool cursorRepair; float repairUntil = -1f, repairStarted;
        public int escHandledFrame = -10;

        static bool InGameplay(PlayerController p)
        {
            try
            {
                if (p == null) return false;
                var pm = PauseMenuController.Instance;
                if (pm != null && pm.Paused) return false;
                if (MenuDriver.InMenu || LocalPlayer.InMenu) return false;
                return p.CanLook;
            }
            catch { return false; }
        }

        public void EscInMenu()
        {
            if (escHandledFrame == Time.frameCount) return;   // this Esc press was already handled
            escHandledFrame = Time.frameCount;
            if (Ui.FocusedField != null) { Ui.FocusedField = null; return; }
            menuOpen = false;
            Sfx.Play(Sfx.Kind.Close);
        }

        void TryDisable(InputAction a)
        {
            try { if (a != null && a.enabled) { a.Disable(); disabledActions.Add(a); } } catch { }
        }

        // ================= player =================
        static void KeepNeedsZero(GameManager gm)
        {
            var n = gm.needs;
            if (n != null)
            {
                n.hunger = 0f; n.thirst = 0f; n.bladder = 0f; n.stress = 0f; n.fatigue = 0f; n.dirty = 0f;
                n.starving = 0f; n.parched = 0f; n.strain = 0f; n.bladderPending = 0f; n.hangover = 0f;
                n.bladderFullMinutes = 0f; n.fatigueFullMinutes = 0f; n.stressTopMinutes = 0f; n.hungerTopMinutes = 0f; n.thirstTopMinutes = 0f;
            }
            gm.PlayerHunger = 0f; gm.PlayerThirst = 0f; gm.PlayerBladder = 0f; gm.PlayerStress = 0f; gm.PlayerFatigue = 0f; gm.PlayerDirty = 0f;
        }

        void ApplyWalk(PlayerController p)
        {
            if (walkPlayer == null || walkPlayer.Pointer != p.Pointer) { RestoreWalk(); walkPlayer = p; walkOrig = p.walkSpeed; runOrig = p.runSpeed; }
            p.walkSpeed = walkOrig * walkMult; p.runSpeed = runOrig * walkMult;
        }
        void RestoreWalk() { try { if (walkPlayer != null) { walkPlayer.walkSpeed = walkOrig; walkPlayer.runSpeed = runOrig; } } catch { } walkPlayer = null; }

        void ApplyJump(PlayerController p)
        {
            if (jumpPlayer == null || jumpPlayer.Pointer != p.Pointer) { RestoreJump(); jumpPlayer = p; jumpOrig = p.jumpForce; }
            p.jumpForce = jumpOrig * jumpMult;
        }
        void RestoreJump() { try { if (jumpPlayer != null) jumpPlayer.jumpForce = jumpOrig; } catch { } jumpPlayer = null; }

        bool slowMoWasOn;

        // Fly = you still bump into walls. Noclip = you go straight through everything.
        void FlyTick(PlayerController p, bool readKeys)
        {
            flyWasOn = true;
            var cc = p.charController;
            if (noclip && cc != null && cc.enabled) { cc.enabled = false; flyColliderOff = true; }
            if (!noclip && flyColliderOff && cc != null) { cc.enabled = true; flyColliderOff = false; }
            Vector3 dir = Vector3.zero;
            if (readKeys)
            {
                var cam = Camera.main;
                Transform look = cam != null ? cam.transform : p.transform;
                if (KeyHeld(VK_W)) dir += look.forward;
                if (KeyHeld(VK_S)) dir -= look.forward;
                if (KeyHeld(VK_D)) dir += look.right;
                if (KeyHeld(VK_A)) dir -= look.right;
                if (KeyHeld(VK_SPACE)) dir += Vector3.up;
                if (KeyHeld(VK_LCTRL)) dir -= Vector3.up;
            }
            float sp = flySpeed * (KeyHeld(VK_LSHIFT) ? 3f : 1f);
            Vector3 move = dir.sqrMagnitude > 0.001f ? dir.normalized * sp * Time.unscaledDeltaTime : Vector3.zero;
            if (noclip || cc == null) p.transform.position += move;
            else { try { cc.Move(move); } catch { p.transform.position += move; } }
        }

        void StopFly(PlayerController p)
        {
            if (!flyWasOn) return;
            flyWasOn = false;
            if (p == null) { flyColliderOff = false; return; }
            try
            {
                // land safely on the ground below instead of falling
                var cc = p.charController;
                if (cc != null) cc.enabled = false;
                var hit = new RaycastHit();
                Vector3 from = p.transform.position + Vector3.up * 0.5f;
                if (Physics.Raycast(from, Vector3.down, out hit, 2000f))
                    p.Teleport(hit.point + Vector3.up * 0.1f, Quaternion.Euler(0, p.transform.eulerAngles.y, 0));
                if (cc != null) cc.enabled = true;
            }
            catch { }
            flyColliderOff = false;
        }

        void ApplyFov(PlayerController p)
        {
            if (p == null) return;
            if (fovPlayer == null || fovPlayer.Pointer != p.Pointer) { RestoreFov(); fovPlayer = p; fovOrig = p.cameraFOV; }
            p.cameraFOV = fov;
            try { var cam = p.playerCamera; if (cam != null) cam.fieldOfView = fov; } catch { }
        }
        void RestoreFov()
        {
            try { if (fovPlayer != null && fovOrig > 0f) { fovPlayer.cameraFOV = fovOrig; var cam = fovPlayer.playerCamera; if (cam != null) cam.fieldOfView = fovOrig; } } catch { }
            fovPlayer = null;
        }

        // ================= debug / coords =================
        static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        void Copy(string text, string what)
        {
            try { GUIUtility.systemCopyBuffer = text; Say("Copied " + what); }
            catch { Say("Couldn't copy"); }
            LoggerInstance.Msg("[COPY] " + text);
        }

        Transform BodyOf(PlayerController p) => p.currentVehicle != null ? p.currentVehicle.transform : p.transform;

        void CopyPosition(PlayerController p)
        {
            if (p == null) { Say("Load into the world first"); return; }
            var t = BodyOf(p);
            Copy(F(t.position.x) + ", " + F(t.position.y) + ", " + F(t.position.z) + ", " + t.eulerAngles.y.ToString("0", CultureInfo.InvariantCulture), "position");
        }

        bool LookHit(out RaycastHit hit)
        {
            hit = new RaycastHit();
            var cam = Camera.main;
            if (cam == null) return false;
            return Physics.Raycast(cam.transform.position + cam.transform.forward * 0.6f, cam.transform.forward, out hit, 1500f);
        }

        string LookObjectName(RaycastHit hit)
        {
            try
            {
                var col = hit.collider;
                if (col == null) return "?";
                var t = col.transform;
                string path = t.name;
                if (t.parent != null) path = t.parent.name + "/" + path;
                if (t.root != null && t.root != t.parent && t.root != t) path = t.root.name + "/…/" + path;
                return path;
            }
            catch { return "?"; }
        }

        void TeleportToLook(PlayerController p)
        {
            if (p == null) return;
            RaycastHit hit;
            if (!LookHit(out hit)) { Say("Not looking at anything"); return; }
            TeleportTo(p, hit.point + hit.normal * 0.2f, p.transform.eulerAngles.y, "look point");
        }

        static bool ParseCoords(string text, out Vector3 pos, out float yaw)
        {
            pos = Vector3.zero; yaw = 0f;
            var nums = new List<float>();
            var cur = "";
            foreach (char ch in text + " ")
            {
                if ((ch >= '0' && ch <= '9') || ch == '.' || (ch == '-' && cur.Length == 0)) cur += ch;
                else
                {
                    float v;
                    if (cur.Length > 0 && cur != "-" && float.TryParse(cur, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) nums.Add(v);
                    cur = "";
                }
            }
            if (nums.Count < 3) return false;
            pos = new Vector3(nums[0], nums[1], nums[2]);
            if (nums.Count > 3) yaw = nums[3];
            return true;
        }

        void BringNearestCar(PlayerController p)
        {
            if (p == null) return;
            if (p.currentVehicle != null) { Say("You're already in a car"); return; }
            VehicleController best = null; float bestD = 1500f;
            try
            {
                var all = UnityEngine.Object.FindObjectsByType<VehicleController>(FindObjectsSortMode.None);
                foreach (var v in all)
                {
                    if (v == null) continue;
                    float d = Vector3.Distance(v.transform.position, p.transform.position);
                    if (d < bestD && d > 2f) { bestD = d; best = v; }
                }
            }
            catch { }
            if (best == null) { Say("No car nearby"); return; }
            var fwd = p.transform.forward; fwd.y = 0; fwd.Normalize();
            Vector3 spot = p.transform.position + fwd * 5f;
            var hit = new RaycastHit();
            if (Physics.Raycast(spot + Vector3.up * 30f, Vector3.down, out hit, 80f)) spot = hit.point;
            var rot = Quaternion.LookRotation(Vector3.Cross(fwd, Vector3.up) * -1f, Vector3.up);
            var rb = best.vehicleRigidbody;
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            best.transform.SetPositionAndRotation(spot + Vector3.up * 0.8f, rot);
            if (rb != null) { rb.position = best.transform.position; rb.rotation = rot; }
            Say("Brought " + best.gameObject.name.Replace("(Clone)", "").Trim() + " (" + Mathf.RoundToInt(bestD) + " m away)");
        }

        // Fixed teleport buttons. Copy a position in the Debug tab (Copy position button) and add it here as  new Place("Name", x, y, z, yaw),
        static readonly Place[] Places =
        {
            new Place("Home", 996.71f, 170.44f, -358.08f, 269f),
            new Place("Gas station", -1630.42f, 116.11f, -752.56f, 212f),
            new Place("Store", -1621.92f, 115.89f, -809.08f, 239f),
            new Place("Mechanic", -1628.69f, 115.89f, -651.50f, 1f),
        };
        struct Place { public string Name; public Vector3 Pos; public float Yaw; public Place(string n, float x, float y, float z, float yaw) { Name = n; Pos = new Vector3(x, y, z); Yaw = yaw; } }

        // ================= money =================
        void RemoveMoney(double amount)
        {
            var gm = GameManager.Instance;
            if (gm == null) { Say("Load into the world first"); return; }
            double have = Math.Floor(gm.PlayerMoney);
            if (have <= 0) { Say("You have no money"); return; }
            double take = Math.Min(amount, have);
            if (keepMoney) { keepMoney = false; }
            gm.AddMoney(-take);
            Say("-" + take.ToString("N0", CultureInfo.InvariantCulture) + " rubles");
        }

        void AddMoney(double amount)
        {
            var gm = GameManager.Instance;
            if (gm == null) { Say("Load into the world first"); return; }
            gm.AddMoney(amount);
            Say("+" + amount.ToString("N0", CultureInfo.InvariantCulture) + " rubles");
        }

        // ================= vehicle =================
        static void KeepFuelFull(VehicleController car)
        {
            if (car == null) return;
            var w = car.GetComponentInChildren<FuelModuleWrapper>();
            var f = w != null ? w.module : null;
            if (f == null) return;
            f.amount = f.capacity; f.redLifeWrongShare = 0f;
        }

        static float FuelPercent(VehicleController car)
        {
            try { var w = car.GetComponentInChildren<FuelModuleWrapper>(); if (w != null && w.module != null && w.module.capacity > 0) return w.module.amount / w.module.capacity; } catch { }
            return -1f;
        }

        void ApplyBoost(VehicleController car)
        {
            var eng = car.powertrain != null ? car.powertrain.engine : null;
            if (eng == null) { RestoreEngine(); return; }
            if (boostedEngine == null || boostedEngine.Pointer != eng.Pointer) { RestoreEngine(); boostedEngine = eng; engineOriginal = eng.maxPower; }
            eng.maxPower = engineOriginal * powerMult;
        }
        void RestoreEngine() { try { if (boostedEngine != null) boostedEngine.maxPower = engineOriginal; } catch { } boostedEngine = null; }

        void RepairCar(VehicleController car, bool loud)
        {
            if (car == null) { if (loud) Say("Sit in a car first"); return; }
            bool any = false;
            try { var d = car.GetComponentInChildren<DamageHandler>(); if (d != null) { d.Repair(); any = true; } } catch { }
            try { var cd = car.GetComponentInChildren<CarDamage>(); if (cd != null) { cd.Repair(); any = true; } } catch { }
            if (loud) Say(any ? "Car repaired" : "Nothing to repair on this car");
        }

        void FlipCar(VehicleController car)
        {
            if (car == null) { Say("Sit in a car first"); return; }
            var rb = car.vehicleRigidbody;
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            var rot = Quaternion.Euler(0, car.transform.eulerAngles.y, 0);
            car.transform.SetPositionAndRotation(car.transform.position + Vector3.up * 1.5f, rot);
            if (rb != null) { rb.position = car.transform.position; rb.rotation = rot; }
            Say("Car flipped upright");
        }

        void StopCar(VehicleController car)
        {
            if (car == null) { Say("Sit in a car first"); return; }
            var rb = car.vehicleRigidbody;
            if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            Say("Car stopped");
        }

        // ================= world =================
        void ApplyTimeScale(ClockController c)
        {
            if (timeScaleOriginal < 0f)
            {
                if (!freezeTime && !timeSpeedOn) return;
                timeScaleOriginal = c.timeScale;
            }
            if (freezeTime) c.timeScale = 0f;
            else if (timeSpeedOn) c.timeScale = timeScaleOriginal * timeSpeed;
            else { c.timeScale = timeScaleOriginal; timeScaleOriginal = -1f; }
        }

        // Kolya the mechanic: jobs count down in game minutes, so we just move the clock forward by what is left.
        float kolyaAt = -10f; int kolyaMin;
        int KolyaMinutesLeft()
        {
            if (Time.unscaledTime - kolyaAt < 1f) return kolyaMin;
            kolyaAt = Time.unscaledTime; int total = 0;
            try
            {
                foreach (var m in UnityEngine.Object.FindObjectsByType<MechanicManager>(FindObjectsSortMode.None))
                {
                    if (m == null || m.jobs == null) continue;
                    int left = m.jobs.MinutesLeft; if (left > total) total = left;
                }
            }
            catch { }
            kolyaMin = total; return total;
        }

        void SkipKolya()
        {
            var c = ClockController.Instance;
            if (c == null) { Say("Load into the world first"); return; }
            kolyaAt = -10f; int left = KolyaMinutesLeft();
            if (left <= 0) { Say("Kolya has no job running"); return; }
            c.AdvanceTime((left + 1) * 60.0);
            kolyaAt = -10f;
            Say("Skipped " + left + " min. Kolya should be done");
        }

        void AdvanceHours(int h)
        {
            var c = ClockController.Instance;
            if (c == null) { Say("Load into the world first"); return; }
            c.AdvanceTime(h * 3600.0);
            Say("+" + h + (h == 1 ? " hour" : " hours"));
        }

        void SetHour(float hour)
        {
            var c = ClockController.Instance;
            if (c == null) return;
            int h = Mathf.Clamp((int)hour, 0, 23);
            int m = Mathf.Clamp((int)((hour - h) * 60f), 0, 59);
            c.SetTime(h, m, 0);
            Say("Time set to " + h.ToString("00") + ":" + m.ToString("00"));
        }

        WeatherManager weather;
        WeatherManager Weather()
        {
            if (weather == null) { try { weather = UnityEngine.Object.FindFirstObjectByType<WeatherManager>(); } catch { } }
            return weather;
        }

        // ================= people =================
        void EveryoneLikesYou(bool loud)
        {
            var rm = RelationshipManager.Instance;
            if (rm == null || rm.book == null || rm.book.records == null) { if (loud) Say("No villagers loaded yet"); return; }
            int n = 0;
            foreach (var rec in rm.book.records.Values)
            {
                if (rec == null) continue;
                rec.state = RelationState.Good; rec.stateBeforeOffense = RelationState.Good;
                rec.angryUntil = 0.0; rec.offenseCount = 0; n++;
            }
            if (loud) Say("Villagers like you now (" + n + ")");
        }

        void ClearPolice()
        {
            var pc = PoliceController.Instance;
            if (pc == null) { Say("Police not loaded"); return; }
            try { pc.ClearCrashCharges(); } catch { }
            try { pc.ClearBlowCharges(); } catch { }
            try { pc.ClearChargesForBribe(); } catch { }
            Say("Police charges cleared");
        }

        // ================= teleport =================
        void SaveSpot(PlayerController p)
        {
            if (p == null) { Say("Load into the world first"); return; }
            var t = p.currentVehicle != null ? p.currentVehicle.transform : p.transform;
            spots.Add(new Spot { Name = "Spot " + (spots.Count + 1), Pos = t.position, Yaw = t.eulerAngles.y });
            Save();
            Say("Saved " + spots[spots.Count - 1].Name);
        }

        void GoTo(PlayerController p, Spot s) => TeleportTo(p, s.Pos, s.Yaw, s.Name);

        void TeleportTo(PlayerController p, Vector3 pos, float yaw, string name)
        {
            if (p == null) { Say("Load into the world first"); return; }
            var rot = Quaternion.Euler(0, yaw, 0);
            var car = p.currentVehicle;
            if (car != null)
            {
                var rb = car.vehicleRigidbody;
                if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                car.transform.SetPositionAndRotation(pos + Vector3.up * 0.6f, rot);
                if (rb != null) { rb.position = car.transform.position; rb.rotation = rot; }
            }
            else p.Teleport(pos + Vector3.up * 0.1f, rot);
            Say("Teleported to " + name);
        }

        void Blink(PlayerController p)
        {
            if (p == null) return;
            var cam = Camera.main;
            Vector3 fwd = cam != null ? cam.transform.forward : p.transform.forward;
            fwd.y = 0; if (fwd.sqrMagnitude < 0.01f) fwd = p.transform.forward;
            Vector3 target = p.transform.position + fwd.normalized * 25f;
            var hit = new RaycastHit();
            if (Physics.Raycast(target + Vector3.up * 50f, Vector3.down, out hit, 200f)) target = hit.point;
            TeleportTo(p, target, p.transform.eulerAngles.y, "25 m ahead");
        }

        // ================= save / load =================
        void Save()
        {
            try
            {
                var ci = CultureInfo.InvariantCulture;
                var parts = new List<string>();
                foreach (var sp in spots)
                    parts.Add(sp.Name.Replace("|", "/").Replace(";", ",") + "|" + sp.Pos.x.ToString(ci) + "|" + sp.Pos.y.ToString(ci) + "|" + sp.Pos.z.ToString(ci) + "|" + sp.Yaw.ToString(ci));
                prefAccent.Value = accentIdx; prefHud.Value = showHud; prefSpots.Value = string.Join(";", parts);
                prefSound.Value = Sfx.Enabled; prefVolume.Value = Sfx.Volume; prefClarity.Value = Ui.Clarity; prefSpeedo.Value = speedo;
                MelonPreferences.Save();
            }
            catch (Exception ex) { LoggerInstance.Warning("Save failed: " + ex.Message); }
        }

        void Load()
        {
            try
            {
                var cat = MelonPreferences.CreateCategory("RedLifeTrainer");   // old id kept so saved spots/settings carry over
                prefAccent = cat.CreateEntry("Accent", 0, null, null, false, false, null);
                prefHud = cat.CreateEntry("ShowHud", true, null, null, false, false, null);
                prefSpots = cat.CreateEntry("Spots", "", null, null, false, false, null);
                prefSound = cat.CreateEntry("Sounds", true, null, null, false, false, null);
                prefVolume = cat.CreateEntry("SoundVolume", 0.55f, null, null, false, false, null);
                prefClarity = cat.CreateEntry("GlassClarity", 0.5f, null, null, false, false, null);
                prefSpeedo = cat.CreateEntry("Speedometer", true, null, null, false, false, null);
                Sfx.Enabled = prefSound.Value; Sfx.Volume = Mathf.Clamp01(prefVolume.Value); Ui.Clarity = Mathf.Clamp01(prefClarity.Value); speedo = prefSpeedo.Value;
                accentIdx = Mathf.Clamp(prefAccent.Value, 0, Accents.Length - 1);
                showHud = prefHud.Value;
                var ci = CultureInfo.InvariantCulture;
                foreach (var item in (prefSpots.Value ?? "").Split(';'))
                {
                    var p = item.Split('|');
                    if (p.Length < 5) continue;
                    spots.Add(new Spot { Name = p[0], Pos = new Vector3(float.Parse(p[1], ci), float.Parse(p[2], ci), float.Parse(p[3], ci)), Yaw = float.Parse(p[4], ci) });
                }
            }
            catch (Exception ex) { LoggerInstance.Warning("Load failed: " + ex.Message); }
        }

        // ================= GUI =================
        public override void OnGUI()
        {
            Ui.Begin();
            bool blocked = OnlineBlocked();

            if (esp && !blocked) DrawEsp();
            if (speedo && openT <= 0f) DrawSpeedo();
            if (showHud && openT <= 0f) DrawHud(blocked);
            if (showCoords) DrawCoords();
            if (openT > 0f) DrawMenu(blocked);
            DrawToast();
        }

        void DrawHud(bool blocked)
        {
            Ui.Alpha = 1f;
            var active = new List<string>();
            if (freezeNeeds) active.Add("Needs frozen"); if (fastWalk) active.Add("Fast walk"); if (superJump) active.Add("Super jump");
            if (noclip) active.Add("Noclip"); else if (fly) active.Add("Fly"); if (fovOn) active.Add("FOV " + Mathf.RoundToInt(fov)); if (slowMo) active.Add("Game speed " + gameSpeed.ToString("0.00") + "x"); if (keepMoney) active.Add("Money lock"); if (infiniteFuel) active.Add("Infinite fuel");
            if (carBoost) active.Add("Engine x" + powerMult.ToString("0.0")); if (autoRepair) active.Add("Auto repair"); if (nitro) active.Add("Nitro (N)");
            if (freezeTime) active.Add("Time frozen"); else if (timeSpeedOn) active.Add("Time x" + timeSpeed.ToString("0.0")); if (calmVillagers) active.Add("Calm villagers");
            if (noWear) active.Add("No wear"); if (noBreak) active.Add("Unbreakable parts"); if (superGrip) active.Add("Super grip"); if (lowGravity) active.Add("Low gravity"); if (moonWorld) active.Add("Moon world"); if (freecam) active.Add("Freecam");
            if (noStops) active.Add("No police stops"); if (noCharges) active.Add("No charges"); if (noReports) active.Add("No reports"); if (cheapBribes) active.Add("Bribes work"); if (esp) active.Add("Villager ESP");
            if (active.Count == 0 && !blocked) return;
            float h = 30 + active.Count * 18 + (blocked ? 18 : 0);
            var r = new Rect(14, 14, 180, h + 6);
            Ui.Panel(r, 18f);
            Ui.Rect(new Rect(r.x + 14, r.y + 13, 8, 8), Ui.WithA(Ui.Accent, 1f), 4f);
            Ui.Text(new Rect(r.x + 28, r.y + 7, 150, 20), "Babushka · F1", 12, Ui.C(1, 1, 1, 0.95f), TextAnchor.MiddleLeft, true);
            float y = r.y + 30;
            if (blocked) { Ui.Text(new Rect(r.x + 14, y, 160, 16), "OFF (online)", 12, Ui.C(1f, 0.45f, 0.45f), TextAnchor.MiddleLeft, true); y += 18; }
            foreach (var a in active) { Ui.Text(new Rect(r.x + 14, y, 160, 16), a, 12, Ui.C(1, 1, 1, 0.82f)); y += 18; }
        }

        void DrawCoords()
        {
            var p = PlayerController.Instance;
            if (p == null) return;
            Ui.Alpha = 1f;
            var t = BodyOf(p);
            string txt = F(t.position.x) + ", " + F(t.position.y) + ", " + F(t.position.z) + "   " + t.eulerAngles.y.ToString("0", CultureInfo.InvariantCulture) + "°";
            var r = new Rect(Screen.width - 316, 14, 302, 34);
            Ui.Pill(r);
            Ui.Text(new Rect(r.x + 16, r.y, r.width - 32, r.height), txt, 13, Ui.C(1, 1, 1, 0.92f), TextAnchor.MiddleCenter, true);
        }

        void DrawToast()
        {
            float age = Time.unscaledTime - toastAt;
            if (age > 2.6f || string.IsNullOrEmpty(toast)) return;
            float a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((2.6f - age) / 0.4f);
            Ui.Alpha = a;
            float w = Mathf.Max(200f, toast.Length * 8f + 40f);
            float y = Screen.height - 90 + (1f - Ui.Ease(Mathf.Clamp01(age / 0.25f))) * 14f;
            var r = new Rect((Screen.width - w) / 2f, y, w, 42);
            Ui.Pill(r);
            Ui.Rect(new Rect(r.x + 16, r.y + 17, 8, 8), Ui.WithA(Ui.Accent, 1f), 4f);
            Ui.Text(new Rect(r.x + 32, r.y, r.width - 48, r.height), toast, 14, Ui.C(1, 1, 1, 0.96f));
            Ui.Alpha = 1f;
        }

        void DrawMenu(bool blocked)
        {
            var e = Event.current;
            float ease = Ui.Ease(openT);
            Ui.Alpha = ease;
            bool canUse = menuOpen && openT > 0.6f;

            // clamp window on screen
            win.x = Mathf.Clamp(win.x, 0, Mathf.Max(0, Screen.width - win.width));
            win.y = Mathf.Clamp(win.y, 0, Mathf.Max(0, Screen.height - win.height));
            var w = new Rect(win.x, win.y + (1f - ease) * 18f, win.width, win.height);

            // dragging via header
            var header = new Rect(w.x, w.y, w.width - 50, 58);
            if (canUse && e.type == EventType.MouseDown && e.button == 0 && header.Contains(e.mousePosition)) { dragging = true; dragOff = e.mousePosition - new Vector2(win.x, win.y); e.Use(); }
            if (dragging && e.type == EventType.MouseDrag) { win.x = e.mousePosition.x - dragOff.x; win.y = e.mousePosition.y - dragOff.y; e.Use(); }
            if (e.type == EventType.MouseUp) dragging = false;

            // shadow + body
            Ui.Panel(w, 28f);
            // faint accent tint rising from the header, like light through tinted glass
            Ui.Glass(new Rect(w.x + 1, w.y + 1, w.width - 2, 70), 27f, Ui.Accent, 0.05f, 0.05f, 0f);

            // header
            Ui.Glass(new Rect(w.x + 20, w.y + 17, 18, 18), 9f, Ui.Accent, 0.95f, 0.45f, 0.5f);
            Ui.Text(new Rect(w.x + 48, w.y + 12, 300, 22), "Babushka Menu", 17, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);
            Ui.Text(new Rect(w.x + 48, w.y + 32, 300, 16), "v2.8 · solo only · F1 or Esc to close", 11, Ui.C(1, 1, 1, 0.5f));
            var close = new Rect(w.xMax - 50, w.y + 14, 32, 32);
            float ch = Ui.AnimValue("closeh", canUse && Ui.Hover(close) ? 1f : 0f);
            Ui.Glass(close, 16f, ch > 0.01f ? new Color(0.95f, 0.3f, 0.32f) : Color.white, 0.08f + 0.6f * ch, 0.18f, 0.25f + 0.2f * ch);
            Ui.Text(close, "×", 18, Ui.C(1, 1, 1, 0.85f + 0.15f * ch), TextAnchor.MiddleCenter);
            if (canUse && e.type == EventType.MouseDown && e.button == 0 && close.Contains(e.mousePosition)) { menuOpen = false; Sfx.Play(Sfx.Kind.Close); e.Use(); }

            // sidebar
            var side = new Rect(w.x + 12, w.y + 64, 136, w.height - 76);
            Ui.Glass(side, 20f, Color.white, 0.03f, 0.06f, 0.10f);
            float targetY = side.y + 8 + tab * 40;
            float hy = Ui.AnimValue("tabhl", targetY, 15f);
            // liquid highlight: stretches while travelling between tabs
            float travel = Mathf.Clamp01(Mathf.Abs(hy - targetY) / 40f);
            float hh = 34f + 10f * travel;
            var hl = new Rect(side.x + 6 - 2f * travel, hy - 5f * travel, side.width - 12 + 4f * travel, hh);
            Ui.Glass(hl, hh / 2f, Ui.Accent, 0.30f, 0.30f, 0.45f);
            for (int i = 0; i < Tabs.Length; i++)
            {
                var tr = new Rect(side.x + 6, side.y + 8 + i * 40, side.width - 12, 34);
                if (canUse && Ui.Tab("t" + i, tr, Tabs[i], tab == i) && tab != i) { tab = i; Ui.ResetAnim("content", 0f); Ui.FocusedField = null; Sfx.Play(Sfx.Kind.Tab); }
            }

            // content
            float ct = Ui.AnimValue("content", 1f, 12f);
            var content = new Rect(w.x + 164 + (1f - ct) * 10f, w.y + 64, w.width - 180, w.height - 76);
            float saveAlpha = Ui.Alpha;
            Ui.Alpha = ease * ct;
            Ui.Interactive = canUse && !blocked;

            if (blocked && tab < 10)
            {
                var banner = new Rect(content.x, content.y, content.width, 40);
                Ui.Glass(banner, 20f, new Color(0.95f, 0.3f, 0.3f), 0.28f, 0.15f, 0.3f);
                Ui.Text(new Rect(banner.x + 14, banner.y, banner.width - 20, 40), "Cheats are off: " + blockReason, 13, Ui.C(1f, 0.7f, 0.7f), TextAnchor.MiddleLeft, true);
                content.y += 50; content.height -= 50;
            }

            var p = PlayerController.Instance;
            switch (tab)
            {
                case 0: TabPlayer(content, p); break;
                case 1: TabMoney(content); break;
                case 2: TabItems(content); break;
                case 3: TabVehicle(content, p); break;
                case 4: TabTuning(content, p); break;
                case 5: TabWorld(content); break;
                case 6: TabTeleport(content, p); break;
                case 7: TabCars(content, p); break;
                case 8: TabPeople(content); break;
                case 9: TabPolice(content); break;
                case 10: Ui.Interactive = canUse; TabDebug(content, p); break;
                case 11: Ui.Interactive = canUse; TabSettings(content); break;
            }

            Ui.Interactive = true;
            Ui.Alpha = saveAlpha;

            // eat clicks inside the window so nothing behind reacts
            if (canUse && (e.type == EventType.MouseDown || e.type == EventType.MouseUp) && w.Contains(e.mousePosition)) e.Use();
            Ui.Alpha = 1f;
        }

        // layout helper
        float y0;
        Rect Row(Rect c, float h) { var r = new Rect(c.x, y0, c.width, h); y0 += h + 8; return r; }

        void TabPlayer(Rect c, PlayerController p)
        {
            y0 = c.y;
            Ui.Section(Row(c, 16), "Survival");
            Ui.Toggle("needs", Row(c, 48), "Freeze needs", ref freezeNeeds, "Hunger, thirst, sleep, bladder, stress, dirt stay empty");
            if (Ui.Button("refill", Row(c, 34), "Reset all needs now") && GameManager.Instance != null) { KeepNeedsZero(GameManager.Instance); Say("Needs reset"); }
            y0 += 4;
            Ui.Section(Row(c, 16), "Movement");
            var half = Row(c, 44); var l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); var r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("walk", l, "Fast walk", ref fastWalk);
            Ui.Toggle("jump", r, "Super jump", ref superJump);
            half = Row(c, 44); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Slider("walkm", l, "Walk speed", ref walkMult, 1f, 6f, walkMult.ToString("0.0") + "x");
            Ui.Slider("jumpm", r, "Jump height", ref jumpMult, 1f, 6f, jumpMult.ToString("0.0") + "x");
            half = Row(c, 48); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            if (Ui.Toggle("fly", l, "Fly", ref fly, "Bumps into walls") && fly) noclip = false;
            if (Ui.Toggle("noclip", r, "Noclip", ref noclip, "Through everything") && noclip) fly = false;
            Ui.Slider("flys", Row(c, 44), "Fly speed  ·  WASD · Space up · Ctrl down · Shift fast", ref flySpeed, 3f, 80f, flySpeed.ToString("0") + " m/s");
            half = Row(c, 44); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("fov", l, "Custom FOV", ref fovOn);
            Ui.Slider("fovv", r, "Field of view", ref fov, 50f, 120f, Mathf.RoundToInt(fov) + "°");
            half = Row(c, 48); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("fcam", l, "Freecam", ref freecam, "Mouse + WASD");
            Ui.Toggle("lgrav", r, "Low gravity", ref lowGravity, "You fall slowly");
            half = Row(c, 44); l = new Rect(half.x, half.y + 6, half.width / 2 - 4, 36); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            if (Ui.Button("tocam", l, "Move me to the camera")) PlayerToFreecam(p);
            Ui.Slider("gravm", r, "Gravity", ref gravityMult, 0.1f, 1f, Mathf.RoundToInt(gravityMult * 100) + "%");
        }

        void TabMoney(Rect c)
        {
            y0 = c.y;
            var gm = GameManager.Instance;
            var card = Row(c, 78);
            Ui.Card(card);
            Ui.Text(new Rect(card.x + 16, card.y + 10, 200, 18), "BALANCE", 11, Ui.C(1, 1, 1, 0.45f), TextAnchor.MiddleLeft, true);
            string bal = gm != null ? Math.Floor(gm.PlayerMoney).ToString("N0", CultureInfo.InvariantCulture) + " ₽" : "—";
            Ui.Text(new Rect(card.x + 16, card.y + 30, card.width - 32, 38), bal, 28, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);

            Ui.Section(Row(c, 16), "Quick add");
            var row = Row(c, 38);
            double[] amounts = { 1000, 10000, 100000, 1000000 };
            string[] labels = { "+1K", "+10K", "+100K", "+1M" };
            float bw = (row.width - 3 * 8) / 4f;
            for (int i = 0; i < 4; i++)
                if (Ui.Button("q" + i, new Rect(row.x + i * (bw + 8), row.y, bw, row.height), labels[i], i == 1)) AddMoney(amounts[i]);

            Ui.Section(Row(c, 16), "Custom amount");
            row = Row(c, 38);
            Ui.NumberField("money", new Rect(row.x, row.y, row.width - 118, row.height), ref moneyInput, "Type an amount…");
            if (Ui.Button("addc", new Rect(row.xMax - 110, row.y, 110, row.height), "Add", true))
            {
                double v; if (double.TryParse(moneyInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > 0) { AddMoney(v); moneyInput = ""; Ui.FocusedField = null; }
                else Say("Type a number first");
            }
            Ui.Section(Row(c, 16), "Remove money");
            row = Row(c, 38);
            double[] rem = { 1000, 10000, 100000, 1000000 };
            string[] rl = { "-1K", "-10K", "-100K", "-1M" };
            for (int i = 0; i < 4; i++)
                if (Ui.Button("r" + i, new Rect(row.x + i * (bw + 8), row.y, bw, row.height), rl[i], false, true)) RemoveMoney(rem[i]);
            row = Row(c, 38);
            Ui.NumberField("moneyrem", new Rect(row.x, row.y, row.width - 244, row.height), ref moneyRemoveInput, "Amount to remove…");
            if (Ui.Button("remc", new Rect(row.xMax - 236, row.y, 112, row.height), "Remove", false, true))
            {
                double v; if (double.TryParse(moneyRemoveInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > 0) { RemoveMoney(v); moneyRemoveInput = ""; Ui.FocusedField = null; }
                else Say("Type a number first");
            }
            if (Ui.Button("rall", new Rect(row.xMax - 116, row.y, 116, row.height), "Remove all", false, true)) RemoveMoney(double.MaxValue);
            y0 += 4;
            Ui.Toggle("keep", Row(c, 48), "Never run out", ref keepMoney, "Tops you back up to 100,000 ₽ when you spend");
        }

        void TabVehicle(Rect c, PlayerController p)
        {
            y0 = c.y;
            var car = p != null ? p.currentVehicle : null;
            var card = Row(c, 58);
            Ui.Card(card);
            if (car == null) Ui.Text(new Rect(card.x + 16, card.y, card.width - 32, card.height), "Get in a car to use the buttons. Toggles stay on and apply to whatever you drive.", 12, Ui.C(1, 1, 1, 0.6f));
            else
            {
                string nm = car.gameObject.name.Replace("(Clone)", "").Trim();
                Ui.Text(new Rect(card.x + 16, card.y + 8, card.width - 32, 22), nm, 15, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);
                float fp = FuelPercent(car);
                string info = (fp >= 0 ? "Fuel " + Mathf.RoundToInt(fp * 100) + "%" : "Fuel ?");
                try { var rb = car.vehicleRigidbody; if (rb != null) info += "   ·   " + Mathf.RoundToInt(rb.linearVelocity.magnitude * 3.6f) + " km/h"; } catch { }
                Ui.Text(new Rect(card.x + 16, card.y + 30, card.width - 32, 18), info, 12, Ui.C(1, 1, 1, 0.55f));
                if (fp >= 0) { var bar = new Rect(card.xMax - 116, card.y + 25, 100, 6); Ui.Rect(bar, Ui.C(1, 1, 1, 0.12f), 3f); Ui.Rect(new Rect(bar.x, bar.y, Mathf.Max(6, bar.width * fp), bar.height), Ui.WithA(Ui.Accent, 1f), 3f); }
            }

            var half = Row(c, 44); var l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); var r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("fuel", l, "Infinite fuel", ref infiniteFuel);
            Ui.Toggle("arep", r, "Auto repair", ref autoRepair);
            half = Row(c, 44); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("boost", l, "Engine boost", ref carBoost);
            Ui.Toggle("nitro", r, "Nitro (hold N)", ref nitro);
            half = Row(c, 44); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Slider("pow", l, "Engine power", ref powerMult, 1f, 6f, powerMult.ToString("0.0") + "x");
            Ui.Slider("nit", r, "Nitro strength", ref nitroForce, 4f, 30f, nitroForce.ToString("0"));
            y0 += 2;
            var row = Row(c, 38); float bw = (row.width - 3 * 8) / 4f;
            if (Ui.Button("rep", new Rect(row.x, row.y, bw, row.height), "Repair", true)) RepairCar(car, true);
            if (Ui.Button("ref", new Rect(row.x + (bw + 8), row.y, bw, row.height), "Refuel")) { if (car == null) Say("Sit in a car first"); else { KeepFuelFull(car); Say("Tank full"); } }
            if (Ui.Button("flip", new Rect(row.x + 2 * (bw + 8), row.y, bw, row.height), "Flip upright")) FlipCar(car);
            if (Ui.Button("stop", new Rect(row.x + 3 * (bw + 8), row.y, bw, row.height), "Full stop")) StopCar(car);
            if (Ui.Button("bring", Row(c, 36), "Bring nearest car to me")) BringNearestCar(p);
            int kmin = KolyaMinutesLeft();
            if (Ui.Button("kolya", Row(c, 36), kmin > 0 ? "Skip Kolya's wait (" + (kmin / 60 > 0 ? kmin / 60 + "h " : "") + kmin % 60 + "min left)" : "Skip Kolya's wait (no job running)", kmin > 0)) SkipKolya();
            y0 += 2;
            Ui.Section(Row(c, 16), "Condition & handling");
            half = Row(c, 48); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("nowear", l, "No wear", ref noWear, "Engine, tyres, brakes, leaks");
            Ui.Toggle("nobreak", r, "Parts never break", ref noBreak, "Crashes don't knock parts off");
            half = Row(c, 44); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("grip", l, "Super grip", ref superGrip);
            Ui.Slider("gripv", r, "Grip strength", ref gripStrength, 0.1f, 1f, Mathf.RoundToInt(gripStrength * 100) + "%");
            if (Ui.Toggle("speedo", Row(c, 44), "Speedometer on screen", ref speedo)) Save();
        }

        void TabWorld(Rect c)
        {
            y0 = c.y;
            var clock = ClockController.Instance;
            var card = Row(c, 64);
            Ui.Card(card);
            string time = clock != null ? clock.GetHours().ToString("00") + ":" + clock.GetMinutes().ToString("00") : "--:--";
            Ui.Text(new Rect(card.x + 16, card.y + 6, 160, 40), time, 30, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);
            string day = ""; try { if (clock != null) day = clock.CurrentDay.ToString() + " · day " + clock.Day; } catch { }
            Ui.Text(new Rect(card.x + 16, card.y + 42, 260, 16), day, 11, Ui.C(1, 1, 1, 0.5f));
            float bx = card.xMax - 3 * 70 - 8;
            if (Ui.Button("h1", new Rect(bx, card.y + 16, 62, 32), "+1h")) AdvanceHours(1);
            if (Ui.Button("h6", new Rect(bx + 70, card.y + 16, 62, 32), "+6h")) AdvanceHours(6);
            if (Ui.Button("h24", new Rect(bx + 140, card.y + 16, 62, 32), "+1 day")) AdvanceHours(24);

            var s = Row(c, 44);
            if (hourDragging && !Ui.SliderActive("hour")) { hourDragging = false; SetHour(hourSlider); }
            if (!hourDragging && clock != null) hourSlider = clock.GetHours() + clock.GetMinutes() / 60f;
            Ui.Slider("hour", s, "Set time (let go to apply)", ref hourSlider, 0f, 23.98f, ((int)hourSlider).ToString("00") + ":" + ((int)((hourSlider % 1f) * 60)).ToString("00"));
            if (Ui.SliderActive("hour")) hourDragging = true;

            var half = Row(c, 44); var l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); var r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            if (Ui.Toggle("frz", l, "Freeze time", ref freezeTime) && freezeTime) timeSpeedOn = false;
            if (Ui.Toggle("tspd", r, "Custom speed", ref timeSpeedOn) && timeSpeedOn) freezeTime = false;
            Ui.Slider("tsv", Row(c, 44), "Clock speed", ref timeSpeed, 0.25f, 10f, timeSpeed.ToString("0.00") + "x");
            half = Row(c, 44); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("slow", l, "Slow motion", ref slowMo);
            Ui.Slider("gsp", r, "Game speed", ref gameSpeed, 0.1f, 1f, gameSpeed.ToString("0.00") + "x");
            var pre = Row(c, 34); float pw = (pre.width - 3 * 8) / 4f;
            string[] pn = { "Morning", "Noon", "Sunset", "Night" }; float[] ph = { 7f, 12f, 19.5f, 23f };
            for (int i = 0; i < 4; i++) if (Ui.Button("tp" + i, new Rect(pre.x + i * (pw + 8), pre.y, pw, pre.height), pn[i])) SetHour(ph[i]);
            half = Row(c, 44); l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("moon", l, "Moon gravity (world)", ref moonWorld);
            Ui.Slider("moonv", r, "World gravity", ref worldGravityMult, 0.1f, 1f, Mathf.RoundToInt(worldGravityMult * 100) + "%");

            Ui.Section(Row(c, 16), "Weather");
            var wm = Weather();
            var row = Row(c, 34);
            if (wm == null || wm.WeatherModes == null) { Ui.Text(row, "Weather not loaded yet", 12, Ui.C(1, 1, 1, 0.5f)); return; }
            int n = wm.WeatherModes.Length;
            int perRow = 4; float bw = (row.width - (perRow - 1) * 8) / perRow;
            for (int i = 0; i < n && i < 8; i++)
            {
                if (i == perRow) row = Row(c, 34);
                int col = i % perRow;
                string nm = "Mode " + (i + 1);
                try { var m = wm.WeatherModes[i]; if (m != null && !string.IsNullOrEmpty(m.Name)) nm = m.Name; } catch { }
                if (Ui.Button("w" + i, new Rect(row.x + col * (bw + 8), row.y, bw, row.height), nm))
                { try { wm.SetWeather(i, true); Say("Weather: " + nm); } catch { Say("Couldn't change weather"); } }
            }
        }

        Vector2 spotScroll; int renaming = -1; string renameText = "";
        const string NameChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZäöüÄÖÜß0123456789 -_.'()#";
        void TabTeleport(Rect c, PlayerController p)
        {
            y0 = c.y;
            var row = Row(c, 36); float bw = (row.width - 2 * 8) / 3f;
            if (Ui.Button("save", new Rect(row.x, row.y, bw, row.height), "Save this spot", true)) SaveSpot(p);
            if (Ui.Button("lastcar", new Rect(row.x + bw + 8, row.y, bw, row.height), "My last car")) GoToLastCar(p);
            if (Ui.Button("blink", new Rect(row.x + 2 * (bw + 8), row.y, bw, row.height), "Blink 25 m")) Blink(p);
            row = Row(c, 36);
            if (Ui.Button("look", new Rect(row.x, row.y, bw, row.height), "Where I look")) TeleportToLook(p);
            if (Ui.Button("bringcar", new Rect(row.x + bw + 8, row.y, bw, row.height), "Bring nearest car")) BringNearestCar(p);
            if (Ui.Button("copyall", new Rect(row.x + 2 * (bw + 8), row.y, bw, row.height), "Copy all spots"))
            {
                if (spots.Count == 0) Say("No spots saved yet");
                else
                {
                    var lines = new List<string>();
                    foreach (var sp in spots) lines.Add(sp.Name + ": " + F(sp.Pos.x) + ", " + F(sp.Pos.y) + ", " + F(sp.Pos.z) + ", " + sp.Yaw.ToString("0", CultureInfo.InvariantCulture));
                    Copy(string.Join("\n", lines), spots.Count + " spots");
                }
            }

            if (Places.Length > 0)
            {
                Ui.Section(Row(c, 16), "Places");
                int perRow = 3; float pw = (c.width - (perRow - 1) * 8) / perRow;
                Rect pr = default;
                for (int i = 0; i < Places.Length; i++)
                {
                    if (i % perRow == 0) pr = Row(c, 34);
                    var pl = Places[i];
                    if (Ui.Button("pl" + i, new Rect(pr.x + (i % perRow) * (pw + 8), pr.y, pw, pr.height), pl.Name)) TeleportTo(p, pl.Pos, pl.Yaw, pl.Name);
                }
            }

            Ui.Section(Row(c, 16), "Saved spots (" + spots.Count + ")");
            var list = new Rect(c.x, y0, c.width, c.yMax - y0);
            Ui.Card(list);
            if (spots.Count == 0) { Ui.Text(list, "No spots yet. Stand somewhere and hit \"Save this spot\".", 12, Ui.C(1, 1, 1, 0.5f), TextAnchor.MiddleCenter); return; }

            var e = Event.current;
            float rowH = 40f, contentH = spots.Count * rowH + 8;
            if (e.type == EventType.ScrollWheel && list.Contains(e.mousePosition)) { spotScroll.y = Mathf.Clamp(spotScroll.y + e.delta.y * 20f, 0, Mathf.Max(0, contentH - list.height)); e.Use(); }
            spotScroll.y = Mathf.Clamp(spotScroll.y, 0, Mathf.Max(0, contentH - list.height));

            GUI.BeginGroup(list, GUIContent.none, GUIStyle.none);
            int remove = -1;
            for (int i = 0; i < spots.Count; i++)
            {
                float ry = 4 + i * rowH - spotScroll.y;
                if (ry + rowH < 0 || ry > list.height) continue;
                var rr = new Rect(6, ry, list.width - 12, rowH - 4);
                if (Ui.Hover(rr)) Ui.Rect(rr, Ui.C(1, 1, 1, 0.04f), 8f);
                var sp = spots[i];
                if (renaming == i)
                {
                    Ui.Field("rn", new Rect(rr.x + 4, rr.y + 4, rr.width - 250, rr.height - 8), ref renameText, "Name", NameChars, 24);
                    if (Ui.Button("rnok" + i, new Rect(rr.xMax - 238, rr.y + 4, 62, rr.height - 8), "Save", true) || (Ui.FocusedField != "rn"))
                    { if (renameText.Trim().Length > 0) { sp.Name = renameText.Trim(); Save(); Say("Renamed"); } renaming = -1; }
                }
                else
                {
                    Ui.Text(new Rect(rr.x + 10, rr.y + 3, rr.width - 260, 18), sp.Name, 13, Ui.C(1, 1, 1, 0.92f), TextAnchor.MiddleLeft, true);
                    Ui.Text(new Rect(rr.x + 10, rr.y + 20, rr.width - 260, 14), Mathf.RoundToInt(sp.Pos.x) + ", " + Mathf.RoundToInt(sp.Pos.y) + ", " + Mathf.RoundToInt(sp.Pos.z), 10, Ui.C(1, 1, 1, 0.4f));
                    if (Ui.Button("rnb" + i, new Rect(rr.xMax - 238, rr.y + 4, 62, rr.height - 8), "Rename")) { renaming = i; renameText = sp.Name; Ui.FocusedField = "rn"; }
                }
                if (Ui.Button("go" + i, new Rect(rr.xMax - 168, rr.y + 4, 58, rr.height - 8), "Go", true)) GoTo(p, sp);
                if (Ui.Button("cp" + i, new Rect(rr.xMax - 102, rr.y + 4, 58, rr.height - 8), "Copy"))
                    Copy(sp.Name + ": " + F(sp.Pos.x) + ", " + F(sp.Pos.y) + ", " + F(sp.Pos.z) + ", " + sp.Yaw.ToString("0", CultureInfo.InvariantCulture), sp.Name);
                if (Ui.Button("del" + i, new Rect(rr.xMax - 40, rr.y + 4, 36, rr.height - 8), "×")) remove = i;
            }
            GUI.EndGroup();
            if (remove >= 0) { Say("Deleted " + spots[remove].Name); spots.RemoveAt(remove); Save(); }
        }

        void TabDebug(Rect c, PlayerController p)
        {
            y0 = c.y;
            // live position
            var card = Row(c, 92);
            Ui.Card(card);
            Ui.Text(new Rect(card.x + 16, card.y + 8, 200, 16), p != null && p.currentVehicle != null ? "CAR POSITION" : "MY POSITION", 11, Ui.C(1, 1, 1, 0.45f), TextAnchor.MiddleLeft, true);
            if (p != null)
            {
                var t = BodyOf(p);
                var pos = t.position;
                float cw = (card.width - 32) / 4f;
                string[] lbl = { "X", "Y", "Z", "YAW" };
                string[] val = { F(pos.x), F(pos.y), F(pos.z), t.eulerAngles.y.ToString("0", CultureInfo.InvariantCulture) + "°" };
                for (int i = 0; i < 4; i++)
                {
                    Ui.Text(new Rect(card.x + 16 + i * cw, card.y + 30, cw, 14), lbl[i], 10, Ui.WithA(Ui.Accent, 1f), TextAnchor.MiddleLeft, true);
                    Ui.Text(new Rect(card.x + 16 + i * cw, card.y + 46, cw, 26), val[i], 17, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);
                }
            }
            else Ui.Text(new Rect(card.x + 16, card.y + 30, card.width - 32, 40), "Load into the world first", 13, Ui.C(1, 1, 1, 0.5f));

            var row = Row(c, 36); float bw = (row.width - 8) / 2f;
            if (Ui.Button("cpos", new Rect(row.x, row.y, bw, row.height), "Copy position", true)) CopyPosition(p);
            if (Ui.Button("csave", new Rect(row.x + bw + 8, row.y, bw, row.height), "Save as spot")) SaveSpot(p);

            // look-at info
            Ui.Section(Row(c, 16), "What I'm looking at");
            var look = Row(c, 64);
            Ui.Card(look);
            RaycastHit hit;
            bool has = p != null && LookHit(out hit);
            string objName = "", lookPos = "";
            if (has && LookHit(out hit))
            {
                objName = LookObjectName(hit);
                lookPos = F(hit.point.x) + ", " + F(hit.point.y) + ", " + F(hit.point.z);
                Ui.Text(new Rect(look.x + 16, look.y + 8, look.width - 32, 22), objName, 14, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);
                Ui.Text(new Rect(look.x + 16, look.y + 32, look.width - 32, 18), lookPos + "   ·   " + hit.distance.ToString("0.0", CultureInfo.InvariantCulture) + " m away", 12, Ui.C(1, 1, 1, 0.55f));
            }
            else Ui.Text(look, "Nothing in front of you (close the menu and aim, then reopen)", 12, Ui.C(1, 1, 1, 0.5f), TextAnchor.MiddleCenter);
            row = Row(c, 36); bw = (row.width - 16) / 3f;
            if (Ui.Button("clook", new Rect(row.x, row.y, bw, row.height), "Copy point")) { if (has) Copy(lookPos, "look point"); else Say("Not looking at anything"); }
            if (Ui.Button("cname", new Rect(row.x + bw + 8, row.y, bw, row.height), "Copy object name")) { if (has) Copy(objName, "object name"); else Say("Not looking at anything"); }
            if (Ui.Button("tlook", new Rect(row.x + 2 * (bw + 8), row.y, bw, row.height), "Teleport there")) TeleportToLook(p);

            // go to coords
            Ui.Section(Row(c, 16), "Go to coordinates  ·  Ctrl+V to paste");
            row = Row(c, 38);
            Ui.Field("coords", new Rect(row.x, row.y, row.width - 118, row.height), ref coordInput, "x, y, z  (e.g. 120.5, 14.2, -88.0)", "0123456789.,- ", 60);
            if (Ui.Button("gocoord", new Rect(row.xMax - 110, row.y, 110, row.height), "Teleport", true))
            {
                Vector3 pos; float yaw;
                if (ParseCoords(coordInput, out pos, out yaw)) { TeleportTo(p, pos, yaw, F(pos.x) + ", " + F(pos.y) + ", " + F(pos.z)); Ui.FocusedField = null; }
                else Say("Need 3 numbers: x, y, z");
            }
            y0 += 2;
            Ui.Toggle("coordhud", Row(c, 44), "Show position on screen", ref showCoords);
        }

        void TabPeople(Rect c)
        {
            y0 = c.y;
            int count = 0, good = 0;
            try
            {
                var rm = RelationshipManager.Instance;
                if (rm != null && rm.book != null && rm.book.records != null)
                    foreach (var rec in rm.book.records.Values) { if (rec == null) continue; count++; if (rec.state == RelationState.Good) good++; }
            }
            catch { }
            var card = Row(c, 64);
            Ui.Card(card);
            Ui.Text(new Rect(card.x + 16, card.y + 8, 300, 30), good + " / " + count, 26, Ui.C(1, 1, 1), TextAnchor.MiddleLeft, true);
            Ui.Text(new Rect(card.x + 16, card.y + 40, 300, 16), "villagers who like you", 11, Ui.C(1, 1, 1, 0.5f));
            var row = Row(c, 38); float bw = (row.width - 8) / 2f;
            if (Ui.Button("like", new Rect(row.x, row.y, bw, row.height), "Everyone likes me", true)) EveryoneLikesYou(true);
            if (Ui.Button("pol", new Rect(row.x + bw + 8, row.y, bw, row.height), "Clear police charges")) ClearPolice();
            y0 += 4;
            Ui.Toggle("calm", Row(c, 48), "Villagers never stay angry", ref calmVillagers, "Re-applies every few seconds");
            y0 += 4;
            Ui.Section(Row(c, 16), "Villager ESP");
            var half = Row(c, 48); var l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); var r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            Ui.Toggle("esp", l, "Show names", ref esp, "Name, mood color, distance");
            Ui.Toggle("espbad", r, "Only angry ones", ref espAngryOnly, "Hide everyone who's fine");
            Ui.Slider("espd", Row(c, 44), "Show within", ref espDistance, 15f, 300f, Mathf.RoundToInt(espDistance) + " m");
            var leg = Row(c, 18);
            string[] ln = { "Likes you", "Neutral", "Doesn't like you", "Stranger" };
            Color[] lc = { new Color(0.25f, 0.85f, 0.4f), new Color(0.95f, 0.8f, 0.3f), new Color(1f, 0.32f, 0.32f), new Color(0.75f, 0.75f, 0.8f) };
            for (int i = 0; i < 4; i++)
            {
                float lx = leg.x + i * (leg.width / 4f);
                Ui.Rect(new Rect(lx, leg.y + 5, 8, 8), Ui.WithA(lc[i], 1f), 4f);
                Ui.Text(new Rect(lx + 14, leg.y, leg.width / 4f - 14, leg.height), ln[i], 11, Ui.C(1, 1, 1, 0.6f));
            }
        }

        void TabSettings(Rect c)
        {
            y0 = c.y;
            Ui.Section(Row(c, 16), "Accent color");
            var row = Row(c, 38);
            for (int i = 0; i < Accents.Length; i++)
            {
                var sw = new Rect(row.x + i * 46, row.y, 38, 38);
                bool sel = i == accentIdx;
                if (sel) Ui.Outline(new Rect(sw.x - 4, sw.y - 4, sw.width + 8, sw.height + 8), Ui.C(1, 1, 1, 0.85f), 2f, 23f);
                Ui.Glass(sw, 19f, Accents[i], 0.92f, 0.38f, 0.45f);
                var e = Event.current;
                if (Ui.Interactive && e.type == EventType.MouseDown && e.button == 0 && sw.Contains(e.mousePosition)) { accentIdx = i; Ui.Accent = Accents[i]; Save(); e.Use(); Sfx.Play(Sfx.Kind.Tab); Say("Accent: " + AccentNames[i]); }
            }
            y0 += 4;
            if (Ui.Toggle("hud", Row(c, 48), "Show active cheats on screen", ref showHud, "Small list top-left while the menu is closed")) Save();

            Ui.Section(Row(c, 16), "Look & sound");
            Ui.Slider("clarity", Row(c, 44), "Glass clarity", ref Ui.Clarity, 0f, 1f, Ui.Clarity < 0.34f ? "Frosted" : Ui.Clarity < 0.67f ? "Balanced" : "Clear");
            var half = Row(c, 44); var l = new Rect(half.x, half.y, half.width / 2 - 4, half.height); var r = new Rect(half.x + half.width / 2 + 4, half.y, half.width / 2 - 4, half.height);
            if (Ui.Toggle("snd", l, "UI sounds", ref Sfx.Enabled)) Save();
            Ui.Slider("vol", r, "Volume", ref Sfx.Volume, 0f, 1f, Mathf.RoundToInt(Sfx.Volume * 100) + "%");
            if (Ui.SliderActive("clarity") || Ui.SliderActive("vol")) prefsDirty = true;
            else if (prefsDirty) { prefsDirty = false; Save(); Sfx.Play(Sfx.Kind.Tab); }

            if (Ui.Button("alloff", Row(c, 36), "Turn everything off", false, true)) TurnEverythingOff("All cheats OFF");
        }
    }
}

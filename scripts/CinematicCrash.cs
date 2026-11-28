// Cinematic Crash for GTA V  (ScriptHookVDotNet v3)  -- v1.0, by Sujal
// Impact -> slow-mo wide shot -> low side shot -> 3rd shot:
//    * player thrown out of the car  -> tracking cam follows the player (as before)
//    * player still inside the car   -> an NPC is thrown out of the windshield and the cam follows him
// Also triggers when you rub/grind along a divider/wall at high speed.
// Cars/NPCs around the crash are kept from despawning for a while (KeepVehiclesSeconds).
// Install: put CinematicCrash.cs + CinematicCrash.ini in  GTA V\scripts\
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;

public class CinematicCrash : Script
{
    enum Phase { Idle, Shot1, Shot2, Track, Outro }

    // ---- settings (see ini) ----
    bool enabled = true, onlyDriver = true;
    Keys toggleKey = Keys.F10, skipKey = Keys.Return;
    float minSpeed = 161f / 3.6f;       // m/s, speed needed BEFORE the crash (ini is in km/h)
    float minLoss = 45f / 3.6f;         // m/s, velocity change needed (ini is in km/h)
    int windowMs = 500, collideLatchMs = 600, cooldownMs = 20000;
    bool scrapeEnabled = true; int scrapeMs = 300;
    int keepMs = 60000;                 // how long crash vehicles/NPCs are protected from despawning
    float chance = 1f;
    int shot1Ms = 1600, shot2Ms = 1500, trackMs = 4500, outroMs = 800;
    float slow1 = 0.15f, slow2 = 0.25f, slow3 = 0.6f, slowNpc = 0.35f;
    float fov1 = 50f, fov2 = 32f, fov3 = 55f;
    float trackDist = 9f, trackHeight = 3.2f;
    bool npcFlyOut = true;
    float npcFraction = 0.5f;           // share of shot 3 spent on the flying NPC before cutting to the player
    bool letterbox = true, hideHud = false, shake = true;
    // black bars slide in at the start and out at the end (values measured from the reference clip)
    float barH = 0.106f; int barInMs = 270, barOutMs = 770;
    float barCur = 0f, barTarget = 0f, barSpeed = 1f;
    string grade = "hud_def_desat_Neutral"; float gradeStrength = 0.6f;
    bool extraDamage = true; float engineHealthAfter = 300f; float hoodPopChance = 0.5f;

    // ---- state ----
    Phase phase = Phase.Idle;
    Stopwatch watch = new Stopwatch();
    Stopwatch clock = Stopwatch.StartNew();
    long lastTrigger = -999999, lastCollide = -999999, trackedSeen = 0, lastTickMs = 0, lastDetectMs = 0;
    long contactMs = 0;
    long blockEnterUntil = 0, cinematicStart = 0;   // Enter-key safety (skip key) + watchdog
    bool startupShown = false;
    Random rng = new Random();
    Camera cam;
    Vehicle tracked;                  // vehicle the player was driving (kept ~1.5s after being thrown out)
    Vehicle crashVeh;
    Vector3 lastDir = Vector3.RelativeFront, trackDir = Vector3.RelativeFront;
    Vector3 shot1Base, shot1Drift;
    float orbitSide = 1f, wantedScale = 1f;
    // NPC fly-out
    Vehicle lastHitVeh; long lastHitMs = -999999;     // last NPC car YOUR car actually touched
    Ped flyPed; Vehicle ejectVeh; Vector3 ejectDir; float ejectSpeed; int ejectStage = 0;
    bool npcMode = false;
    // vehicles/peds around the crash that are kept alive (persistent) so the game doesn't delete them
    readonly List<Vehicle> keepVehs = new List<Vehicle>();
    readonly List<Ped> keepPeds = new List<Ped>();
    long keepUntil = 0;
    struct Sample { public long T; public Vector3 Vel; }
    readonly Queue<Sample> history = new Queue<Sample>();

    public CinematicCrash()
    {
        LoadSettings();
        Tick += OnTick;
        KeyDown += OnKeyDown;
        Aborted += (s, e) => Cleanup();
    }

    // ================= settings =================
    void LoadSettings()
    {
        try
        {
            ScriptSettings s = ScriptSettings.Load(@"scripts\CinematicCrash.ini");
            enabled = s.GetValue("General", "Enabled", true);
            onlyDriver = s.GetValue("General", "OnlyWhenPlayerIsDriver", true);
            chance = s.GetValue("General", "Chance", 1f);
            cooldownMs = (int)(s.GetValue("General", "CooldownSeconds", 3f) * 1000f);
            keepMs = (int)(s.GetValue("General", "KeepVehiclesSeconds", 60f) * 1000f);
            toggleKey = K(s.GetValue("Keys", "Toggle", "F10"), Keys.F10);
            skipKey = K(s.GetValue("Keys", "Skip", "Return"), Keys.Return);
            minSpeed = s.GetValue("Trigger", "MinSpeedKmh", 161f) / 3.6f;
            minLoss = s.GetValue("Trigger", "MinSpeedLossKmh", 45f) / 3.6f;
            windowMs = s.GetValue("Trigger", "WindowMs", 500);
            collideLatchMs = s.GetValue("Trigger", "CollisionLatchMs", 600);
            scrapeEnabled = s.GetValue("Trigger", "ScrapeEnabled", true);
            scrapeMs = s.GetValue("Trigger", "ScrapeMs", 300);
            shot1Ms = s.GetValue("Shots", "WideMs", 1600);
            shot2Ms = s.GetValue("Shots", "LowSideMs", 1500);
            trackMs = s.GetValue("Shots", "TrackMs", 4500);
            outroMs = s.GetValue("Shots", "OutroMs", 800);
            slow1 = s.GetValue("Shots", "WideTimeScale", 0.15f);
            slow2 = s.GetValue("Shots", "LowSideTimeScale", 0.25f);
            slow3 = s.GetValue("Shots", "TrackTimeScale", 0.6f);
            slowNpc = s.GetValue("Shots", "NpcTimeScale", 0.35f);
            fov1 = s.GetValue("Shots", "WideFov", 50f);
            fov2 = s.GetValue("Shots", "LowSideFov", 32f);
            fov3 = s.GetValue("Shots", "TrackFov", 55f);
            trackDist = s.GetValue("Shots", "TrackDistance", 9f);
            trackHeight = s.GetValue("Shots", "TrackHeight", 3.2f);
            npcFlyOut = s.GetValue("Shots", "NpcFlyOutOfWindshield", true);
            npcFraction = Math.Max(0.1f, Math.Min(0.9f, s.GetValue("Shots", "NpcShotFraction", 0.5f)));
            letterbox = s.GetValue("Look", "Letterbox", true);
            barH = s.GetValue("Look", "BarHeight", 0.106f);
            barInMs = s.GetValue("Look", "BarSlideInMs", 270);
            barOutMs = s.GetValue("Look", "BarSlideOutMs", 770);
            hideHud = s.GetValue("Look", "HideHud", false);
            shake = s.GetValue("Look", "CameraShake", true);
            grade = s.GetValue("Look", "ColorGrade", "hud_def_desat_Neutral");
            gradeStrength = s.GetValue("Look", "ColorGradeStrength", 0.6f);
            extraDamage = s.GetValue("Damage", "ExtraDeformation", true);
            engineHealthAfter = s.GetValue("Damage", "EngineHealthAfterCrash", 300f);
            hoodPopChance = s.GetValue("Damage", "HoodPopChance", 0.5f);
        }
        catch { }
    }

    static Keys K(string v, Keys def)
    {
        try { return (Keys)Enum.Parse(typeof(Keys), v, true); } catch { return def; }
    }

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == toggleKey)
        {
            enabled = !enabled;
            GTA.UI.Screen.ShowSubtitle("Cinematic Crash: " + (enabled ? "ON" : "OFF"), 1500);
            if (!enabled && phase != Phase.Idle) End();
        }
        else if (e.KeyCode == skipKey && phase != Phase.Idle)
        {
            // Enter also means "enter/exit vehicle" in GTA: swallow it for a moment so skipping never kicks you out of the car
            if (skipKey == Keys.Return) blockEnterUntil = clock.ElapsedMilliseconds + 700;
            End();
        }
    }

    // ================= main loop =================
    void OnTick(object sender, EventArgs e)
    {
        try
        {
            long now = clock.ElapsedMilliseconds;

            // startup message: just the mod name, once, a few seconds after the game loads
            if (!startupShown && now > 4000)
            {
                startupShown = true;
                GTA.UI.Notification.Show("~b~Cinematic Crash");
            }

            if (keepUntil != 0 && now > keepUntil) ReleaseKept();
            if (now < blockEnterUntil) DisableEnterControls();

            if (!enabled) return;
            if (phase == Phase.Idle) { Detect(); return; }

            // watchdog: a cinematic can never get stuck (a stuck one would block every later crash)
            long maxMs = shot1Ms + shot2Ms + trackMs + Math.Max(outroMs, barOutMs) + 3000;
            if (now - cinematicStart > maxMs) { End(); return; }

            Run();
        }
        catch (Exception ex)
        {
            // never let an error kill the script or leave the game in slow-mo / script camera
            try { File.AppendAllText(@"scripts\CinematicCrash.log", DateTime.Now + "  " + ex + "\r\n"); } catch { }
            try { End(); } catch { }
        }
    }

    void DisableEnterControls()
    {
        Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 23, true);   // INPUT_ENTER
        Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 75, true);   // INPUT_VEH_EXIT
    }

    // ---- crash detection: hard hits (any speed above the minimum) AND high-speed rubbing along a divider/wall ----
    void Detect()
    {
        long now = clock.ElapsedMilliseconds;
        long dtMs = Math.Min(100, now - lastDetectMs);
        lastDetectMs = now;

        Ped p = Game.Player.Character;
        Vehicle cur = p.CurrentVehicle;

        if (cur != null && cur.Exists() && (!onlyDriver || cur.Driver == p))
        {
            if (cur != tracked) { history.Clear(); contactMs = 0; }
            tracked = cur;
            trackedSeen = now;
        }
        else if (tracked != null && now - trackedSeen > 1500)   // thrown out at high speed? keep watching briefly
        {
            tracked = null;
            history.Clear();
        }
        if (tracked == null || !tracked.Exists()) { tracked = null; contactMs = 0; return; }

        Vector3 vel = tracked.Velocity;
        vel.Z = 0;                       // ignore vertical motion: bumps, jumps and landings must not count
        float speed = vel.Length();
        if (speed > 5f) { Vector3 f = vel; f.Z = 0; if (f.Length() > 1f) { f.Normalize(); lastDir = f; } }

        // latch collisions: at high speed the speed loss happens a few frames AFTER the flagged hit
        bool hit = tracked.HasCollided;
        if (hit)
        {
            lastCollide = now; contactMs += dtMs;
            try
            {
                foreach (Vehicle o in World.GetNearbyVehicles(tracked.Position, 10f))
                    if (o != null && o.Exists() && o != tracked && tracked.IsTouching(o)) { lastHitVeh = o; lastHitMs = now; }
            }
            catch { }
        }
        else contactMs = Math.Max(0, contactMs - dtMs * 2);

        history.Enqueue(new Sample { T = now, Vel = vel });
        while (history.Count > 0 && now - history.Peek().T > windowMs) history.Dequeue();

        Sample peak = default(Sample); float peakSpeed = 0f;
        foreach (Sample s in history) { float sp = s.Vel.Length(); if (sp > peakSpeed) { peakSpeed = sp; peak = s; } }
        float deltaV = (peak.Vel - vel).Length();   // horizontal velocity change (direction + speed)

        // hard crash: big HORIZONTAL speed loss after a collision. (A hard sideways rebound with little speed loss only counts
        // if there is really something solid around - a car we touched, a wall or a divider.)
        float magLoss = peakSpeed - speed;
        bool hard = peakSpeed >= minSpeed && now - lastCollide <= collideLatchMs
                    && (magLoss >= minLoss
                        || (deltaV >= minLoss * 1.3f && (now - lastHitMs < 800 || ObstacleAround(tracked, true))));
        // rubbing along a divider: continuous contact for ScrapeMs while fast AND a wall/divider is right beside the car
        // (road bumps and curbs have nothing beside the car, so they never count)
        bool scrape = scrapeEnabled && contactMs >= scrapeMs && speed >= minSpeed && ObstacleAround(tracked, false);

        if ((hard || scrape) && now - lastTrigger > cooldownMs && !Game.Player.IsDead && rng.NextDouble() <= chance)
        {
            lastTrigger = now;
            history.Clear();
            contactMs = 0;
            Trigger(tracked, hard, Math.Max(peakSpeed, speed));
        }
    }

    // solid world (walls, dividers, barriers, props) right next to / ahead of the car? Rays start at the car's centre,
    // so a ~0.8 m jersey barrier is hit but a road bump or curb is not.
    bool ObstacleAround(Vehicle v, bool includeFront)
    {
        try
        {
            Vector3 c = v.Position;
            Vector3 right = v.RightVector;
            if (HitWorld(c, c + right * 2.2f, v) || HitWorld(c, c - right * 2.2f, v)) return true;
            if (includeFront && HitWorld(c, c + v.ForwardVector * 4f, v)) return true;
        }
        catch { }
        return false;
    }

    bool HitWorld(Vector3 a, Vector3 b, Entity ignore)
    {
        int h = Function.Call<int>(Hash.START_EXPENSIVE_SYNCHRONOUS_SHAPE_TEST_LOS_PROBE,
            a.X, a.Y, a.Z, b.X, b.Y, b.Z, 1 | 16, ignore == null ? 0 : ignore.Handle, 7);   // 1 = map, 16 = objects
        OutputArgument hit = new OutputArgument(), endC = new OutputArgument(), norm = new OutputArgument(), ent = new OutputArgument();
        Function.Call<int>(Hash.GET_SHAPE_TEST_RESULT, h, hit, endC, norm, ent);
        return hit.GetResult<bool>();
    }

    // ---- crash happened ----
    void Trigger(Vehicle v, bool hardHit, float peakSpeed)
    {
        crashVeh = v;
        cinematicStart = clock.ElapsedMilliseconds;
        Ped pl = Game.Player.Character;
        KeepNearby(v);      // stop the game from deleting the car(s) and NPC(s) involved

        flyPed = null; ejectStage = 0; npcMode = false;
        if (hardHit)
        {
            ApplyExtraDamage(v);
            // player is still inside the car -> throw an NPC out of the windshield for shot 3
            if (npcFlyOut && pl.IsInVehicle())
            {
                Ped npc = FindNpc(v, pl);
                if (npc != null) BeginEject(npc, peakSpeed);
            }
        }

        Vector3 pos = v.Position;
        Vector3 dir = lastDir;
        Vector3 right = Vector3.Cross(dir, Vector3.WorldUp); right.Normalize();
        orbitSide = rng.Next(2) == 0 ? 1f : -1f;
        trackDir = dir;

        // Shot 1: high wide shot with a slow drift
        shot1Base = pos - dir * 15f + right * (6f * orbitSide) + Vector3.WorldUp * 7f;
        shot1Drift = right * (-1.2f * orbitSide) + dir * 1.5f;

        if (!string.IsNullOrEmpty(grade))
        {
            Function.Call(Hash.SET_TIMECYCLE_MODIFIER, grade);
            Function.Call(Hash.SET_TIMECYCLE_MODIFIER_STRENGTH, gradeStrength);
        }

        cam = World.CreateCamera(shot1Base, Vector3.Zero, fov1);
        cam.PointAt(v);
        World.RenderingCamera = cam;
        if (shake) Function.Call(Hash.SHAKE_CAM, cam.Handle, "HAND_SHAKE", 0.35f);

        barCur = 0f; barTarget = letterbox ? barH : 0f;
        barSpeed = barH / Math.Max(0.05f, barInMs / 1000f);

        wantedScale = slow1;
        lastTickMs = clock.ElapsedMilliseconds;
        phase = Phase.Shot1;
        watch.Restart();
    }

    void ApplyExtraDamage(Vehicle v)
    {
        try
        {
            if (extraDamage)
            {
                Vector3 local = v.GetPositionOffset(v.Position + lastDir * 2.5f);
                Function.Call(Hash.SET_VEHICLE_DAMAGE, v.Handle, local.X, local.Y, local.Z, 350f, 200f, true);
            }
            if (v.EngineHealth > engineHealthAfter) v.EngineHealth = engineHealthAfter;
            if (rng.NextDouble() < hoodPopChance) v.Doors[VehicleDoorIndex.Hood].Open(false, false);
        }
        catch { }
    }

    // ================= keep the crash scene from despawning =================
    // vehicles (and their NPCs) near the crash are made persistent for KeepVehiclesSeconds, then released normally
    void KeepNearby(Vehicle v)
    {
        try
        {
            int n = 0;
            foreach (Vehicle o in World.GetNearbyVehicles(v.Position, 25f))
            {
                if (o == null || !o.Exists()) continue;
                if (++n > 14) break;
                o.IsPersistent = true;
                keepVehs.Add(o);
                foreach (Ped d in o.Occupants)
                    if (d != null && d.Exists() && !d.IsPlayer) { d.IsPersistent = true; keepPeds.Add(d); }
            }
            v.IsPersistent = true;
            if (!keepVehs.Contains(v)) keepVehs.Add(v);
            keepUntil = clock.ElapsedMilliseconds + keepMs;
        }
        catch { }
    }

    void ReleaseKept()
    {
        try
        {
            foreach (Vehicle o in keepVehs) if (o != null && o.Exists()) o.MarkAsNoLongerNeeded();
            foreach (Ped d in keepPeds) if (d != null && d.Exists()) d.MarkAsNoLongerNeeded();
        }
        catch { }
        keepVehs.Clear();
        keepPeds.Clear();
        keepUntil = 0;
    }

    // ================= NPC thrown out of the windshield =================
    // who flies: another passenger in YOUR car, otherwise the driver of a car you actually hit.
    // A car you never touched is never affected.
    Ped FindNpc(Vehicle v, Ped player)
    {
        try
        {
            foreach (Ped o in v.Occupants)
                if (o != null && o.Exists() && o != player && o.IsAlive) return o;

            long now = clock.ElapsedMilliseconds;
            Vehicle best = null; float bd = 12f;
            Vehicle[] near = World.GetNearbyVehicles(v.Position, 12f);
            foreach (Vehicle o in near)
            {
                if (o == null || !o.Exists() || o == v) continue;
                Ped d = o.Driver;
                if (d == null || !d.Exists() || d == player || d.IsPlayer || !d.IsAlive) continue;

                // must be a car this car really collided with
                bool touched = (o == lastHitVeh && now - lastHitMs < 1500)
                               || Function.Call<bool>(Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, o.Handle, v.Handle, true);
                if (!touched) continue;

                float dist = o.Position.DistanceTo(v.Position);
                if (dist < bd) { bd = dist; best = o; }
            }
            // forget old "damaged by" flags so they can't match a later crash
            foreach (Vehicle o in near)
                if (o != null && o.Exists()) Function.Call(Hash.CLEAR_ENTITY_LAST_DAMAGE_ENTITY, o.Handle);
            lastHitVeh = null;
            return best != null ? best.Driver : null;
        }
        catch { return null; }
    }

    void BeginEject(Ped ped, float peakSpeed)
    {
        try
        {
            ejectVeh = ped.CurrentVehicle;
            if (ejectVeh == null) return;
            ejectDir = ejectVeh.ForwardVector;
            ejectSpeed = Math.Max(12f, Math.Min(28f, peakSpeed * 0.6f));
            ped.IsPersistent = true;
            keepPeds.Add(ped);
            ped.CanRagdoll = true;
            ped.Task.ClearAllImmediately();     // out of the seat; the throw itself happens on the next ticks
            flyPed = ped;
            ejectStage = 1;
        }
        catch { flyPed = null; ejectStage = 0; }
    }

    void UpdateEject()
    {
        if (ejectStage <= 0) return;
        if (flyPed == null || !flyPed.Exists()) { ejectStage = 0; return; }
        try
        {
            if (ejectStage == 1)
            {
                Vector3 pos = (ejectVeh != null && ejectVeh.Exists())
                    ? ejectVeh.GetOffsetPosition(new Vector3(0f, 1.3f, 0.9f))     // right at the windshield
                    : flyPed.Position + Vector3.WorldUp;
                flyPed.PositionNoOffset = pos;
                Function.Call(Hash.SET_PED_TO_RAGDOLL, flyPed.Handle, 4000, 6000, 0, false, false, false);
            }
            flyPed.Velocity = ejectDir * ejectSpeed + Vector3.WorldUp * 4f;
            ejectStage++;
            if (ejectStage > 4) ejectStage = 0;
        }
        catch { ejectStage = 0; }
    }

    // ================= cinematic sequence =================
    void Run()
    {
        long now = clock.ElapsedMilliseconds;
        float dt = Math.Min(0.1f, (now - lastTickMs) / 1000f);   // real-time seconds, not slow-mo
        lastTickMs = now;

        if (Game.Player.IsDead) { End(); return; }
        if (phase != Phase.Outro && (crashVeh == null || !crashVeh.Exists())) { End(); return; }

        // the player is NEVER locked out - controls stay live during the whole cinematic
        Function.Call(Hash.ENABLE_ALL_CONTROL_ACTIONS, 0);
        if (skipKey == Keys.Return) DisableEnterControls();

        UpdateEject();

        if (hideHud) Function.Call(Hash.HIDE_HUD_AND_RADAR_THIS_FRAME);
        barCur = MoveToward(barCur, barTarget, barSpeed * dt);
        if (barCur > 0.001f) DrawBars(barCur);

        Game.TimeScale = Lerp(Game.TimeScale, wantedScale, 0.2f);
        long t = watch.ElapsedMilliseconds;

        switch (phase)
        {
            case Phase.Shot1:
                cam.Position = shot1Base + shot1Drift * (t / 1000f);
                if (t >= shot1Ms) StartShot2();
                break;

            case Phase.Shot2:
                if (t >= shot2Ms) StartTrack();
                break;

            case Phase.Track:
                // following the flying NPC: after half the shot, cut to the player shot for the rest
                if (npcMode && t >= trackMs * npcFraction) SwitchToPlayerShot();
                UpdateTrackCam(dt);
                if (t >= trackMs)
                {
                    phase = Phase.Outro;
                    wantedScale = 1f;
                    watch.Restart();
                    barTarget = 0f;                                              // bars slide out
                    barSpeed = Math.Max(0.01f, barCur) / Math.Max(0.05f, barOutMs / 1000f);
                    // smooth blend back to the normal gameplay camera
                    Function.Call(Hash.RENDER_SCRIPT_CAMS, false, true, outroMs, true, false);
                }
                break;

            case Phase.Outro:
                if (t >= Math.Max(outroMs, barOutMs)) End();
                break;
        }
    }

    void StartShot2()
    {
        // place the low camera AHEAD of the car's travel so fast cars still stay in frame
        Vector3 pos = crashVeh.Position;
        Vector3 vel = crashVeh.Velocity; vel.Z = 0;
        Vector3 dir = vel.Length() > 3f ? vel : lastDir; dir.Normalize();
        Vector3 right = Vector3.Cross(dir, Vector3.WorldUp); right.Normalize();
        Vector3 s2 = pos + dir * 12f + right * (-8f * orbitSide);
        float gz = World.GetGroundHeight(s2);
        s2.Z = (gz > 0f ? gz : pos.Z - 1f) + 0.7f;

        SwapCamera(s2, fov2);
        cam.PointAt(crashVeh, new Vector3(0f, 0f, 0.4f));
        if (shake) Function.Call(Hash.SHAKE_CAM, cam.Handle, "HAND_SHAKE", 0.15f);
        wantedScale = slow2;
        phase = Phase.Shot2;
        watch.Restart();
    }

    // ---- shot 3: player thrown out -> follow the player;  player still in the car -> follow the NPC flying out of the windshield ----
    void StartTrack()
    {
        npcMode = flyPed != null && flyPed.Exists() && Game.Player.Character.IsInVehicle();
        cam.FieldOfView = fov3;     // keep the current camera so it glides to the tracking position
        wantedScale = npcMode ? slowNpc : slow3;
        phase = Phase.Track;
        watch.Restart();
    }

    // hard cut from the flying NPC to the player (car, or the player on foot if thrown out)
    void SwitchToPlayerShot()
    {
        npcMode = false;
        Ped p = Game.Player.Character;
        Entity target = p.IsInVehicle() ? (Entity)p.CurrentVehicle : (Entity)p;
        if (target == null || !target.Exists()) target = crashVeh;

        Vector3 vel = target.Velocity; vel.Z = 0;
        Vector3 dir = vel.Length() > 3f ? vel : target.ForwardVector;
        dir.Z = 0; dir.Normalize();
        trackDir = dir;

        bool veh = target is Vehicle;
        float dist = veh ? trackDist : trackDist * 0.55f;
        float height = veh ? trackHeight : trackHeight * 0.6f;
        SwapCamera(target.Position - dir * dist + Vector3.WorldUp * height, fov3);
        cam.PointAt(target, new Vector3(0f, 0f, veh ? 0.6f : 0.3f));
        wantedScale = slow3;
    }

    void UpdateTrackCam(float dt)
    {
        Entity target;
        if (npcMode && flyPed != null && flyPed.Exists()) target = flyPed;
        else
        {
            Ped p = Game.Player.Character;
            target = p.IsInVehicle() ? (Entity)p.CurrentVehicle : (Entity)p;
            if (target == null || !target.Exists()) target = crashVeh;
        }

        Vector3 vel = target.Velocity; vel.Z = 0;
        Vector3 dir = vel.Length() > 3f ? vel : target.ForwardVector;
        dir.Z = 0; dir.Normalize();

        float kDir = 1f - (float)Math.Exp(-3.0 * dt);
        trackDir = trackDir * (1f - kDir) + dir * kDir;
        trackDir.Normalize();

        bool veh = target is Vehicle;
        float dist = veh ? trackDist : trackDist * 0.55f;
        float height = veh ? trackHeight : trackHeight * 0.6f;
        Vector3 desired = target.Position - trackDir * dist + Vector3.WorldUp * height;

        float kPos = 1f - (float)Math.Exp(-5.0 * dt);
        cam.Position = cam.Position + (desired - cam.Position) * kPos;
        cam.PointAt(target, new Vector3(0f, 0f, veh ? 0.6f : 0.3f));
    }

    void SwapCamera(Vector3 pos, float fov)
    {
        Camera next = World.CreateCamera(pos, Vector3.Zero, fov);
        World.RenderingCamera = next;     // hard cut
        if (cam != null) cam.Delete();
        cam = next;
    }

    void End()
    {
        Cleanup();
        flyPed = null; ejectVeh = null; ejectStage = 0; npcMode = false;
        barCur = 0f; barTarget = 0f;
        phase = Phase.Idle;
        history.Clear();
        contactMs = 0; lastCollide = -999999;     // fresh start for the next crash
    }

    void Cleanup()
    {
        Game.TimeScale = 1f;
        Function.Call(Hash.RENDER_SCRIPT_CAMS, false, false, 0, true, false);
        if (cam != null) { cam.Delete(); cam = null; }
        Function.Call(Hash.CLEAR_TIMECYCLE_MODIFIER);
        Function.Call(Hash.STOP_GAMEPLAY_CAM_SHAKING, true);
    }

    static float Lerp(float a, float b, float k) { return a + (b - a) * k; }

    static float MoveToward(float cur, float target, float maxStep)
    {
        if (cur < target) return Math.Min(target, cur + maxStep);
        return Math.Max(target, cur - maxStep);
    }

    // h = height of EACH bar as a fraction of the screen
    void DrawBars(float h)
    {
        Function.Call(Hash.DRAW_RECT, 0.5f, h * 0.5f, 1.0f, h, 0, 0, 0, 255, false);
        Function.Call(Hash.DRAW_RECT, 0.5f, 1.0f - h * 0.5f, 1.0f, h, 0, 0, 0, 255, false);
    }
}

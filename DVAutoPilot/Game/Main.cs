using System;
using System.Linq;
using UnityEngine;
using UnityModManagerNet;

namespace DVAutoPilot
{
    // UMM entry point. M1: F8 drives the train you're in to the track you're looking at; F8 again stops it.
    public static class Main
    {
        public static UnityModManager.ModEntry Entry;
        private static GameWorld world;
        private static Driver driver;
        private static string note;
        private static float noteUntil, lookTimer;

        public static bool Load(UnityModManager.ModEntry entry)
        {
            Entry = entry;
            Mod.Settings = UnityModManager.ModSettings.Load<Settings>(entry);
            entry.OnGUI = e => Mod.Settings.Draw(e);
            entry.OnSaveGUI = e => Mod.Settings.Save(e);
            entry.OnUpdate = Update;
            entry.OnFixedGUI = e => Hud();
            return true;
        }

        private static void Update(UnityModManager.ModEntry e, float dt)
        {
            try
            {
                if (world == null)
                {
                    // The tracks aren't there until the world has loaded: look every 2 s, quietly.
                    if ((lookTimer -= dt) > 0) return;
                    lookTimer = 2f;
                    if (PlayerManager.PlayerTransform == null) return;
                    try { if (!RailTrackRegistryBase.RailTracks.Any()) return; } catch { return; }
                    world = GameWorld.Build();
                    Mod.Game = world;
                    if (world == null) return;
                }
                world.Update(dt);
                if (Input.GetKeyDown(KeyCode.F8)) ToggleDrive();
                if (driver != null && !driver.Tick(dt))
                {
                    Notify(driver.Status);
                    driver = null;
                }
            }
            catch (Exception ex)
            {
                Entry.Logger.LogException(ex);
                driver?.Abort("internal error (see the log)");
                driver = null;
            }
        }

        private static void ToggleDrive()
        {
            if (driver != null) { driver.Abort("cancelled (F8)"); driver = null; Notify("AutoPilot off."); return; }
            Car loco = world.PlayerLoco;
            if (loco == null || !loco.IsLoco) { Notify("Get in a loco first."); return; }
            Track target = LookedAt();
            if (target == null) { Notify("Look at the track you want to go to, then press F8."); return; }
            driver = Driver.To(world, loco, new Goal { Track = target }, $"to {target.Name}", out string err);
            Notify(driver == null ? $"AutoPilot: {err}." : $"AutoPilot: driving to {target.Name}.");
        }

        // The track nearest the centre of the view, within 600 m.
        private static Track LookedAt()
        {
            Camera cam = Camera.main;
            if (cam == null) return null;
            Vector3 o = cam.transform.position, f = cam.transform.forward;
            Track best = null;
            double bestD = 4;
            foreach (Track t in world.Tracks)
                foreach (Vec p in t.Points)
                {
                    Vector3 d = new Vector3((float)p.X, (float)p.Y, (float)p.Z) - o;
                    float along = Vector3.Dot(d, f);
                    if (along < 5 || along > 600) continue;
                    double off = (d - f * along).magnitude / Math.Max(1, along / 50);
                    if (off < bestD) { bestD = off; best = t; }
                }
            return best;
        }

        public static void Notify(string s) { note = s; noteUntil = Time.time + 8; Mod.Log(s); }

        private static void Hud()
        {
            string text = driver?.Status ?? (Time.time < noteUntil ? note : null);
            if (string.IsNullOrEmpty(text)) return;
            GUI.Box(new Rect(10, Screen.height - 70, Math.Min(900, Screen.width - 20), 56), text);
        }
    }
}

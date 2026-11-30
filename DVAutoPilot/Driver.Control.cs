using System;
using System.Collections.Generic;

namespace DVAutoPilot
{
    public partial class Driver
    {
        private float throttle, brake, ind;
        private double integral, brakeI;
        private double standing;          // s stood still
        private double learnedDecel = 1;  // m/s², what this train really manages (starts high, learned down)
        private string protectNote;

        // ---------- changing direction ----------
        private static readonly Dictionary<string, int> lastDir = new Dictionary<string, int>();
        private bool reversePending;
        private double stillFor, powerAfter, waitLog;

        public const float PowerOffAfterReverse = 1f;
        public const double Still = 0.15; // m/s: the game's reading jitters a little even when standing

        // Must the train stop and stand before the reverser goes to `dir`? It was last set the other way, or
        // the train is still rolling the other way (or rolling at all, the first time).
        public static bool NeedsStop(int last, int dir, double forwardSpeed)
        {
            if (last != 0 && last != dir) return true;
            if (Math.Abs(forwardSpeed) > Still && Math.Sign(forwardSpeed) != Math.Sign(dir)) return true;
            return last == 0 && Math.Abs(forwardSpeed) > 0.3;
        }

        private void SetDirection()
        {
            lastDir.TryGetValue(loco.Id, out int was);
            reversePending = NeedsStop(was, dir, g.Speed(loco));
            stillFor = 0;
            if (reversePending) { Mod.Log($"{label}: stopping fully before changing direction."); return; }
            ctl.Reverser(dir);
            lastDir[loco.Id] = dir;
        }

        private void WaitToReverse(double dt)
        {
            double v = g.Speed(loco);
            stillFor = Math.Abs(v) < Still ? stillFor + dt : 0;
            if ((waitLog += dt) > 10) { waitLog = 0; Mod.Log($"{label}: still waiting to change direction ({Math.Abs(v) * 3.6:0.0} km/h)."); }
            Drive(-Math.Abs(v), 0, dt); // power off, brakes on
            Status = $"{label}: stopping fully before changing direction (still for {stillFor:0} of {Mod.Settings.ReverseStandSeconds:0} s)";
            if (stillFor < Mod.Settings.ReverseStandSeconds) return;
            reversePending = false;
            ctl.Reverser(dir);
            lastDir[loco.Id] = dir;
            powerAfter = g.Now + PowerOffAfterReverse;
        }

        // ---------- throttle and brakes ----------
        private void Drive(double v, double target, double dt)
        {
            Settings S = Mod.Settings;
            float ceiling = Protection(v, dt);
            if (g.Now < powerAfter) ceiling = 0;
            standing = Math.Abs(v) < Still ? standing + dt : 0;
            double err = target - v;
            float wantBrake, wantInd = 0;
            bool hard = false;

            if (target <= 0.05 || v < -0.3)
            {
                throttle = 0;
                integral = 0;
                brakeI = 0;
                wantBrake = 1;
                if (standing > 2) { wantBrake = cars.Count > 1 ? 0.5f : 0; wantInd = 1; } // hold on the loco brake
                hard = v > 1.5;
            }
            else if (v > target + Band(v) || (brakeI > 0 && v > target - 0.2))
            {
                // Over speed (or still slowing to it): PI on the brake, held steady rather than let off early.
                throttle = MoveTowards(throttle, 0, (float)dt * 0.75f);
                integral = Math.Min(integral, throttle);
                double over = v - target;
                brakeI = Math.Max(0, Math.Min(1, brakeI + 0.25 * over * dt));
                wantBrake = (float)Math.Max(0, Math.Min(1, brakeI + 0.3 * over));
                hard = over > 1.5;
            }
            else
            {
                brakeI = 0;
                wantBrake = 0;
                integral = Math.Max(0, Math.Min(ceiling + 0.05, integral + 0.05 * err * dt));
                float desired = brake > 0.2f ? 0 : (float)Math.Max(0, Math.Min(ceiling, integral + 0.15 * err));
                float up = S.ThrottleRamp * (v < 2 ? 0.6f : 1f);
                throttle = MoveTowards(throttle, desired, (float)dt * (desired > throttle ? up : up * 3));
            }
            throttle = Math.Min(throttle, ceiling);
            // Brakes on gradually (faster only when well over speed), off quickly; the loco brake likewise.
            float rate = hard ? 1.2f : S.BrakeRamp;
            brake = wantBrake > brake ? MoveTowards(brake, wantBrake, (float)dt * rate) : MoveTowards(brake, wantBrake, (float)dt * 2.5f);
            ind = wantInd > ind ? MoveTowards(ind, wantInd, (float)dt * rate) : MoveTowards(ind, wantInd, (float)dt * 2.5f);
            if (wheelSlide && brake > 0.2f) brake = Math.Max(0.1f, brake - 0.3f);

            ctl.Throttle(throttle);
            ctl.TrainBrake(brake);
            ctl.IndependentBrake(ind);
            Learn(v, dt);
        }

        private static double Band(double v) => Math.Max(0.3, Math.Min(0.8, 0.1 * v));
        private static float MoveTowards(float a, float b, float step) => Math.Abs(b - a) <= step ? b : a + Math.Sign(b - a) * step;

        // Braking actually achieved, so stops are planned with what this train can do.
        private double lastV = double.NaN;
        private void Learn(double v, double dt)
        {
            if (!double.IsNaN(lastV) && brake > 0.6f && throttle == 0 && v > 2 && dt > 0)
            {
                double decel = (lastV - v) / dt;
                if (decel > 0.02) learnedDecel = Math.Max(0.12, Math.Min(learnedDecel, learnedDecel * 0.98 + decel * 0.02 + 0.1));
            }
            lastV = v;
        }

        // ---------- protecting the loco ----------
        private bool wheelSlide;
        private double slipHold, pushingAtStand;

        // Throttle limit after pushing hard at a stand for `seconds`.
        public static float StandCap(double seconds) => seconds < 1.5 ? 1f : seconds < 4 ? 0.2f : 0f;

        private float Protection(double v, double dt)
        {
            protectNote = null;
            float ceiling = Mod.Settings.MaxThrottle;
            if (!Mod.Settings.ProtectLocos) return ceiling;
            float amps = ctl.Amps, limit = ctl.AmpLimit > 0 ? ctl.AmpLimit : 1000;
            if (amps > limit) { ceiling = Math.Min(ceiling, throttle - 0.1f); protectNote = $"{amps:0} A over the limit: easing off"; }
            else if (amps > 0.9f * limit) ceiling = Math.Min(ceiling, throttle);
            float tm = ctl.MotorTemp;
            if (tm >= Mod.Settings.MotorHotC) { ceiling = 0; protectNote = $"traction motors {tm:0} °C: coasting to cool"; }
            else if (tm >= Mod.Settings.MotorWarmC) { ceiling = Math.Min(ceiling, 0.35f); protectNote = $"traction motors warm ({tm:0} °C)"; }

            // Pushing hard at a stand against something: motors overheat with no airflow.
            bool against = ObstacleAhead < 2.5 || HoldAhead < 1;
            pushingAtStand = against && Math.Abs(v) < 0.3 && amps > 0.5f * limit ? pushingAtStand + dt : 0;
            float cap = StandCap(pushingAtStand);
            if (cap < 1) { ceiling = Math.Min(ceiling, cap); protectNote = "pushing at a stand: power off to save the motors"; }

            if (ctl.Slipping && throttle > 0) { if (slipHold <= 0) throttle = Math.Max(0, throttle - 0.15f); slipHold = 2.5; protectNote = "wheel slip: easing off, sanding"; }
            slipHold -= dt;
            wheelSlide = ctl.Slipping && brake > 0.2f && v > 1;
            ctl.Sander(slipHold > 0 || wheelSlide);
            if (slipHold > 0) ceiling = Math.Min(ceiling, throttle);
            return Math.Max(0, ceiling);
        }
    }
}

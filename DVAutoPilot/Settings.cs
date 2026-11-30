namespace DVAutoPilot
{
    // All tunable numbers in one place. In the game build (GAME defined) it's also the UMM settings page.
#if GAME
    public class Settings : UnityModManagerNet.UnityModManager.ModSettings, UnityModManagerNet.IDrawable
    {
        public override void Save(UnityModManagerNet.UnityModManager.ModEntry e) => Save(this, e);
        public void OnChange() { }
#else
    public class Settings
    {
#endif
        [D("Top speed (km/h)", Min = 10, Max = 160)] public float MaxSpeedKmh = 80f;
        [D("Shunting speed when pushing cars (km/h)", Min = 5, Max = 40)] public float ShuntKmh = 15f;
        [D("Approach speed near cars, locos and the destination (km/h)", Min = 2, Max = 15)] public float ApproachKmh = 5f;
        [D("Approach distance (m)", Min = 10, Max = 100)] public float ApproachDistance = 30f;
        [D("Keep this far under track limits (km/h)", Min = 0, Max = 20)] public float LimitMarginKmh = 5f;
        [D("Running cab-trailing: top speed (km/h)", Min = 10, Max = 80)] public float CabTrailingKmh = 40f;
        [D("Wait this far short of points (m)", Min = 5, Max = 10)] public float HoldBeforePoints = 8f;
        [D("Stand still this long before changing direction (s)", Min = 1, Max = 10)] public float ReverseStandSeconds = 3f;
        [D("Braking rate planned with (m/s²)", Min = 0.1f, Max = 1f)] public float BrakingDecel = 0.35f;
        [D("Throttle ramp (per second)", Min = 0.05f, Max = 1f)] public float ThrottleRamp = 0.25f;
        [D("Brake ramp (per second)", Min = 0.1f, Max = 2f)] public float BrakeRamp = 0.6f;
        [D("Highest throttle used", Min = 0.3f, Max = 1f)] public float MaxThrottle = 1f;
        [D("Protect locos (amps, traction motor heat, wheel slip)")] public bool ProtectLocos = true;
        [D("Traction motors: ease off from (°C)", Min = 60, Max = 110)] public float MotorWarmC = 85f;
        [D("Traction motors: power off at (°C)", Min = 70, Max = 120)] public float MotorHotC = 100f;
        [D("Turntable turning speed (°/s)", Min = 1, Max = 6)] public float TableDegPerSecond = 3f;
        [D("Prefer running cab first (turn on a turntable or wye)")] public bool CabFirst = true;
        [D("Hauling capacity: plan for a grade of (%)", Min = 0.5f, Max = 3)] public float CapacityGradePct = 2f;
        [D("Dispatcher (several trains at once)")] public bool Dispatcher = true;
        [D("Remote trains team up for heavy jobs")] public bool TeamUps = true;
        [D("Park light engines in the roundhouse")] public bool ParkInRoundhouse = true;
        [D("Shunt crews park at the loco service shed")] public bool ParkAtServiceShed = true;
        [D("Horn when setting off and at crossings")] public bool Horn = true;
        [D("Detailed log")] public bool DetailedLog = false;
    }

    // UMM's [Draw] in the game build; a no-op attribute in the tests.
#if GAME
    public class D : UnityModManagerNet.DrawAttribute { public D(string label) : base(label) { } }
#else
    [System.AttributeUsage(System.AttributeTargets.Field)]
    public class D : System.Attribute { public float Min, Max; public D(string label) { } }
#endif
}

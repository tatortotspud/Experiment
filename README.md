# Job AutoPilot v3.0 (rebuild) — milestone 1: the core driver

This is a rebuild of the mod from scratch, in milestones. **M1** is the driving core; jobs return in M2 (career mode), shunting in M3, many trains, team-ups and the roundhouse in M4, and the web map in M5.

## Using M1
Get in a loco (engine running, brakes off is fine) and **look at the track you want to go to**. Press **F8**: the mod plans a route and drives there. Press **F8** again to stop.

The status line at the bottom of the screen shows the speed and target speed, the metres to go, and any reason it's holding.

## What it does
- **Track limits.** The limits follow Derail Valley's speed signs, which go by curve radius. A 150 m curve is 50 km/h, for example.
  - Each limit starts where the curve starts.
  - The train slows down in time for it, planning for its brakes taking a moment to bite.
  - It only speeds up again once its last car is past (the tail rule).
  - It keeps *LimitMarginKmh* (5) under the limit.
- **Cab first.** The route is chosen so the loco ends up running cab first.
  - If the loco would have to run more than 1 km backwards, it turns first, on a wye or a turntable.
  - With no way to turn, it runs cab-trailing at no more than 40 km/h and says so in the log.
  - When it's pushing cars, it's held to shunting speed (15 km/h).
- **Gentle on the loco.**
  - The throttle and brakes come on gradually.
  - It eases off for high current and wheel slip, sanding when it slips.
  - Traction motors: it eases off from 85 °C and cuts power at 100 °C.
  - It cuts power if it's pushing against something at a stand.
- **Changing direction.** Before the reverser moves, the train stops fully and stands for 3 s. Then the reverser moves, and the power stays off for one more second.
- **Points.** It sets the points ahead. If a car stands on them, it waits 8 m (*HoldBeforePoints*) short of them, measured from where the tracks part.
- **Stopping.** It slows to 5 km/h for the last 30 m before cars and before its stop, and stays well short of buffer stops.
- **Turntables.**
  - It waits for the bridge to line up before driving on or off.
  - The bridge turns smoothly, speeding up and slowing down; it never jumps.
  - The loco stops centred on the bridge, and moves at walking pace on and next to it.

## Testing (the simulator)
`bash build.sh --test` compiles the game-free core together with a small Derail Valley simulator (`tests/Sim/`) and drives real scenarios. The checks fail on any of these:
- a derailment or collision;
- blown traction motors or locked wheels;
- going over a limit;
- standing on points;
- approaching a stop faster than 5 km/h.

The tests need mono (`mcs`).

The M1 scenarios are:
- **Line:** a 4 km run with a 50 km/h curve, a wye turn, a 2% climb and a siding.
- **Roundhouse:** out of a stall over the turntable to the lead, and back into another stall.

`tests/Sim/API.md` lists every game call the mod makes, and which open-source mod it was confirmed in.

## Build and install (Steam Deck / Linux)
Run `bash build.sh` in this folder. It finds the game and builds; if needed, it downloads the .NET SDK to `~/.dotnet` first. It installs into `Mods/DVAutoPilot`. If it fails, send the lines with `error`.

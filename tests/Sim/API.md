# Game API used by GameWorld.cs, and where it was confirmed

| Need | Call | Seen in |
|---|---|---|
| Controls | `car.GetComponent<SimController>().controlsOverrider` → `.Throttle/.Brake/.IndependentBrake/.Reverser/.DynamicBrake` `.Set(v)` / `.Value` | dv-driver-assist DVTrainCarWrapper |
| Speed | `TrainCar.GetForwardSpeed()` m/s | dv-driver-assist, dv-ai-traffic |
| Indicators | `car.loadedInterior.GetComponent<LocoIndicatorReader>()` `.tmTemp/.oilTemp/.amps/.engineRpm` `.Value` | dv-driver-assist |
| Brake cylinder | `car.brakeSystem.brakeCylinderPressure`; handbrake `brakeSystem.SetHandbrakePosition(v, true)` | dv-driver-assist, dv-ai-traffic |
| Bogie position | `car.FrontBogie/RearBogie .track` (RailTrack) and `.traveller.Span` (m from track start) | dv-ai-traffic |
| Couplers | `car.frontCoupler/rearCoupler`, `.coupledTo`, `.IsCoupled()`, `.TryCouple()`, `.Uncouple()`, `.ConnectAirHose(other,false)`, `.IsCockOpen` | dv-ai-traffic, dv-multiplayer |
| Junctions | `Junction.inBranch/.outBranches[i].track/.first`, `.selectedBranch`, `.Switch(Junction.SwitchMode.REGULAR, (byte)i)` | dv-ai-traffic RailGraph/JunctionController |
| Tracks | `RailTrackRegistryBase.RailTracks`, `track.curve` (BezierCurve, `.length`, `.GetPointAt(t)`), `.inIsConnected/.outIsConnected`, `.inJunction/.outJunction`, `.inBranch/.outBranch`, `.logicTrack.ID` (FullID, yardId, trackType) | dv-ai-traffic |
| Speed signs | DV signs follow curve radius buckets (≥1200 m 120 km/h … <40 m 15 km/h); radius from the curve's points | dv-ai-traffic SpeedProfileGenerator.GetSignSpeedLimitForRadius |
| Turntables | `TurntableRailTrack`: `.trackEnds[i].track/.angle`, `.targetYRotation`, `.currentYRotation`, `.RotateToTargetRotation()` | dv-ai-traffic, dv-multiplayer |
| Cars | `CarSpawner.Instance.AllCars`/`TrainCarRegistry`, `car.trainset.cars`, `car.derailed`, `car.carLivery.id` | dv-ai-traffic |
| Jobs | `StationController.allStations`, `station.logicStation.availableJobs`, `JobsManager.Instance.TakeJob/TryToCompleteAJob` | (M2: confirm from dvRadioJobControl) |
| Unverified | engine start-up (`StartupHelper`), steam firing ports, pit-stop types | logged on first use |

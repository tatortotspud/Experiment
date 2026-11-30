# Handoff: Job AutoPilot v3 rebuild
- **Plan:** see the README for the milestones.
- **Layout:**
  - `DVAutoPilot/*.cs` is game-free: Model, Graph, Limits, Planner, Driver, Settings.
  - `DVAutoPilot/Game/*.cs` touches Derail Valley (GameWorld, Main).
  - `tests/Sim` holds the simulator and harness; the tests are `tests/Test*.cs`.
- **Tests:** run `bash build.sh --test`.
- **Done:** M1, the core drive. It's tested in the simulator only, not yet in the game.
- **Next:** M2, jobs and coupling (Career, Capacity at a 2% grade, gentle coupling).

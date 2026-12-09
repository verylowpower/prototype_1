# prototype_1 — Urban Wind & Quadcopter Aerodynamic Simulation

A Unity **6000.6.8f1** (URP, Input System) physics prototype simulating an urban wind field acting on arbitrary data-driven objects (`SimulateObject`) alongside a physically simulated, real-scale (`1 unit = 1 m`) quadcopter using a **4-Motor Mixer + Quaternion Attitude/Position PID** controller.

---

## Key Features & Physics Models

### 1. Multi-Object Urban Wind Solver (`SimulateMain.cs`)
Evaluates wind velocity and aerodynamic drag independently for every active `SimulateObject`:
- **Aerodynamic Drag:** `F_drag = 0.5 · ρ · |v_rel|² · Cd · A_eff` (`ρ = 1.225 kg/m³`) opposing relative airflow `v_rel = v_obj − v_wind`.
- **Dynamic 3-Axis Effective Area (`A_eff`):** Projects relative airflow onto `transform.up`, `transform.forward`, and `transform.right` using per-axis areas (`areaTop`, `areaFront`, `areaRight`) so horizontal wind and rotated objects always produce physically accurate drag.
- **Wind Shear (Altitude Profile):** `k_shear = Clamp(1 + y / 296, 1.0, 2.2)`.
- **Venturi Street Canyon Acceleration:** Dual lateral raycasts perpendicular to horizontal wind detect narrow corridors between buildings (`_canyonMaxWidth = 550 m`, `k_venturi ∈ [1.6, 2.5]`), combined with trigger-based `WindZoneMultiplier` volumes.
- **Leeward Wake Turbulence:** Upstream obstacle raycast (`_windCheckDistance = 350 m` on `Wall` layer) switches occluded regions to 3D `Mathf.PerlinNoise` eddy gusts seeded uniquely per object.
- **Center-of-Pressure Overturning Torque:** Applies drag via `Rigidbody.AddForceAtPosition` at each object's elevated center of pressure, causing passive boxes/crates to slide under base wind (`~43.6 N > ~29.4 N` static friction) and tip/tumble in Venturi gusts.

### 2. Real-Scale Physical Quadcopter (`Drone.cs`)
- **True Scale (`0.3 m` rotor span, `1.5 kg`):** Sphere collider radius `0.15 m` yields realistic inertia `I = 0.0135 kg·m²` with full 6-DOF rotation unlocked (`RigidbodyConstraints.None`).
- **Local-Axis Quaternion PID:** Computes shortest-arc quaternion attitude error in body-local axes (`Pitch`, `Yaw`, `Roll`) with integral anti-windup clamping and angular-velocity derivative damping (zero derivative kick).
- **Switchable Actuation (`4-Motor Mixer B+` / `Direct Torque B`):** Allocates total thrust and roll/pitch torques across `FL`, `FR`, `RL`, `RR` motors via `AddForceAtPosition`, plus reaction yaw torque.
- **Position & Altitude Hold:** Auto-hover with horizontal PI-D wind-drift trimming (`H` to toggle).
- **Ground Effect & Rotor Downwash:** Downward raycast boosts lift near surfaces (`≤ 1.5 m`); zero-GC `Physics.OverlapSphereNonAlloc` + child spherical `WindZone` pushes nearby passive objects and wind particles.

### 3. Data-Driven Object Registry (`SimulateObjectDatabase.json`)
Add new physical objects purely via JSON (`Drone`, `Box`, `HeavyCrate`) with `objectCoefficient` (`Cd`), `crossSelectionArea`, per-axis areas, `centerOfPressureOffsetY`, `mass`, and thrust parameters.

---

## Project Structure

| File | Purpose |
|---|---|
| `Assets/2.Script/SimulateMain.cs` | Urban wind solver (shear, Venturi raycast + zones, Perlin wake, drag loop, debug rays). |
| `Assets/2.Script/SimulateObject.cs` | Polymorphic physical base class (`A_eff`, center of pressure, passive/active separation, Gamepad/Keyboard auto-detection). |
| `Assets/2.Script/Drone.cs` | 6-DOF quadcopter controller (4-motor Mixer, quaternion PID, position/altitude hold, ground effect, downwash). |
| `Assets/2.Script/WindZoneMultiplier.cs` | Trigger volume (`BoxCollider`) for localized Venturi gust zones. |
| `Assets/2.Script/SimulateObjectDatabase.cs` | JSON loader & cache for `Assets/Resources/SimulateObjectDatabase.json`. |
| `Assets/2.Script/DroneFollowCamera.cs` | Smooth chase camera with orbit/zoom and 4 preset viewpoints (`1`–`4`). |
| `Assets/2.Script/SimulationDemoHUD.cs` | Live telemetry dashboard, 4-motor gauges, wind controls, and scenario presets. |
| `Assets/2.Script/Editor/PrototypeSceneSetup.cs` | Idempotent scene builder (`Tools/Wind Simulation/Build Complete Prototype Scene`). |
| `Assets/2.Script/Editor/PrototypeVerification.cs` | Automated physics & scene verification suite (`Tools/Wind Simulation/Run Automated Verification`). |

---

## Quick Start & Controls

Open `Assets/1.Scenes/Prototype 1.unity` in Unity **6000.6.8f1** and press **Play** (auto-switches between `Gamepad` and `Keyboard`):

- `W` / `A` / `S` / `D` — Pitch / Roll tilt (yaw-relative)
- `Space` / `Ctrl` (or `C`) — Ascend / Descend
- `Q` / `E` — Yaw Left / Right
- `H` — Toggle Position Hold
- `1`–`4` — Switch Camera (`ChaseDrone`, `VenturiCanyon`, `WakeZone`, `CityOverview`)
- `Right-Mouse Drag` / `Scroll` — Orbit & Zoom camera
- `R` — Reset all objects | `Tab` — Toggle HUD

---

## Automated Verification

Run the headless verification suite (`PrototypeVerification.RunAllChecks`):

```powershell
& "F:\UnityEditor\6000.6.8f1\Editor\Unity.exe" -batchmode -nographics -quit `
  -projectPath "f:\UnityProject\prototype_1-2026-10-01_22-48-36" `
  -executeMethod PrototypeVerification.RunAllChecks `
  -logFile "Temp\unity_verify.log"
```

Verified metrics from `PrototypeVerification.RunAllChecks`:
- Baseline Drone Drag @ `8.14 m/s`: `2.500 N` (target `2.44 N`, `< 5%` error)
- Baseline Box Drag @ `8.14 m/s`: `43.64 N` (target `42.6 N`, `< 5%` error)
- Wind Shear factors at `y = 0.5 / 148 / 296 / 600 m`: `1.00 / 1.50 / 2.00 / 2.20`
- Venturi Canyon factor: `k = 2.33` (`15.64 N` on Drone)
- Wake Turbulence: `IsOccluded = true`, distinct per-object Perlin eddy velocities (`0.52 m/s` vs `1.87 m/s`)
- Real-scale Drone inertia: `0.01350 kg·m²`; 4-Motor Mixer sum `14.715 N`

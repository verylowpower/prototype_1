using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Runtime recruiter-facing HUD displaying live aerodynamic telemetry, 4-motor mixer thrust gauges,
/// urban wind controls, and one-click scenario presets.
/// </summary>
public class SimulationDemoHUD : MonoBehaviour
{
    [SerializeField] private SimulateMain _windSolver;
    [SerializeField] private Drone _drone;
    [SerializeField] private DroneFollowCamera _followCamera;
    [SerializeField] private bool _showHud = true;

    private GUIStyle _panelStyle;
    private GUIStyle _headerStyle;
    private GUIStyle _labelStyle;
    private GUIStyle _smallStyle;
    private Texture2D _darkBg;

    private void Awake()
    {
        ResolveReferences();
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        if (kb.tabKey.wasPressedThisFrame)
        {
            _showHud = !_showHud;
        }
        else if (kb.rKey.wasPressedThisFrame)
        {
            ResetAllObjects();
        }
    }

    private void ResolveReferences()
    {
        if (_windSolver == null) _windSolver = GetComponent<SimulateMain>();
        if (_windSolver == null) _windSolver = FindAnyObjectByType<SimulateMain>();
        if (_drone == null) _drone = FindAnyObjectByType<Drone>();
        if (_followCamera == null) _followCamera = FindAnyObjectByType<DroneFollowCamera>();
    }

    private void EnsureStyles()
    {
        if (_panelStyle != null) return;

        _darkBg = new Texture2D(1, 1);
        _darkBg.SetPixel(0, 0, new Color(0.06f, 0.08f, 0.12f, 0.82f));
        _darkBg.Apply();

        _panelStyle = new GUIStyle(GUI.skin.box);
        _panelStyle.normal.background = _darkBg;
        _panelStyle.padding = new RectOffset(10, 10, 10, 10);

        _headerStyle = new GUIStyle(GUI.skin.label);
        _headerStyle.fontSize = 13;
        _headerStyle.fontStyle = FontStyle.Bold;
        _headerStyle.normal.textColor = new Color(0.45f, 0.88f, 1f);

        _labelStyle = new GUIStyle(GUI.skin.label);
        _labelStyle.fontSize = 12;
        _labelStyle.normal.textColor = Color.white;

        _smallStyle = new GUIStyle(GUI.skin.label);
        _smallStyle.fontSize = 11;
        _smallStyle.normal.textColor = new Color(0.8f, 0.85f, 0.9f);
    }

    private void OnGUI()
    {
        if (!_showHud)
        {
            GUI.Box(new Rect(10f, 10f, 210f, 26f), "Press [Tab] to show Wind HUD");
            return;
        }

        ResolveReferences();
        EnsureStyles();

        DrawTelemetryPanel();
        DrawControlsPanel();
        DrawFooterHint();
    }

    private void DrawTelemetryPanel()
    {
        GUILayout.BeginArea(new Rect(12f, 12f, 355f, Mathf.Min(Screen.height - 54f, 640f)), _panelStyle);

        GUILayout.Label("URBAN WIND & AERODYNAMIC TELEMETRY", _headerStyle);

        if (_drone != null && _drone.ObjectRigibody != null)
        {
            Rigidbody rb = _drone.ObjectRigibody;
            SimulateObject.WindTelemetry tel = _drone.LastTelemetry;
            Vector3 euler = _drone.transform.eulerAngles;
            float pitch = NormalizeSignedAngle(euler.x);
            float roll = NormalizeSignedAngle(euler.z);

            GUILayout.Label($"Drone Pos: ({rb.position.x:F1}, {rb.position.y:F1}, {rb.position.z:F1}) m | Speed: {rb.linearVelocity.magnitude:F2} m/s", _labelStyle);
            GUILayout.Label($"Attitude: Pitch {pitch:+0.0;-0.0;0.0}° | Roll {roll:+0.0;-0.0;0.0}° | Yaw {euler.y:F0}°", _labelStyle);
            GUILayout.Label($"Input: {_drone.ActiveInputDevice} | PosHold: {(_drone.PositionHold ? "ON" : "OFF")} | GE: x{_drone.CurrentGroundEffectFactor:F2}", _labelStyle);

            string flowState = tel.IsOccluded ? "WAKE EDDY" : (tel.VenturiFactor > 1.05f ? "VENTURI" : "OPEN");
            GUILayout.Label($"Wind @ Drone [{flowState}] ({tel.ZoneName})", _headerStyle);
            GUILayout.Label($"  V_wind: {tel.WindVelocity.magnitude:F2} m/s | k_shear: {tel.ShearFactor:F2} | k_venturi: {tel.VenturiFactor:F2}", _labelStyle);
            GUILayout.Label($"  A_eff: {tel.EffectiveArea:F3} m² | F_wind: {tel.WindForce.magnitude:F2} N", _labelStyle);

            float[] m = _drone.MotorThrusts;
            GUILayout.Label($"4-Motor Mixer ({_drone.ActuationMode}):", _headerStyle);
            GUILayout.Label($"  FL: {m[0]:F2} N   FR: {m[1]:F2} N   RL: {m[2]:F2} N   RR: {m[3]:F2} N", _labelStyle);
        }
        else
        {
            GUILayout.Label("Drone reference not found in scene.", _labelStyle);
        }

        GUILayout.Space(6f);
        GUILayout.Label("PASSIVE SIMULATE OBJECTS", _headerStyle);

        List<SimulateObject> all = SimulateObject.ActiveObjects;
        for (int i = 0; i < all.Count; i++)
        {
            SimulateObject obj = all[i];
            if (obj == null || obj == _drone) continue;

            SimulateObject.WindTelemetry t = obj.LastTelemetry;
            float speed = obj.ObjectRigibody != null ? obj.ObjectRigibody.linearVelocity.magnitude : 0f;
            string tag = t.IsOccluded ? "WAKE" : (t.VenturiFactor > 1.05f ? "VENT" : "OPEN");
            GUILayout.Label($"  {obj.name} [{tag}]: F={t.WindForce.magnitude:F1} N | v={speed:F2} m/s | A={t.EffectiveArea:F2}", _smallStyle);
        }

        GUILayout.EndArea();
    }

    private void DrawControlsPanel()
    {
        float width = 300f;
        float x = Screen.width - width - 12f;
        GUILayout.BeginArea(new Rect(x, 12f, width, Mathf.Min(Screen.height - 54f, 640f)), _panelStyle);

        GUILayout.Label("WIND & FLIGHT CONTROLS", _headerStyle);

        if (_windSolver != null)
        {
            GUILayout.Label($"Base Wind Speed: {_windSolver.WindSpeed:F2} m/s", _labelStyle);
            _windSolver.WindSpeed = GUILayout.HorizontalSlider(_windSolver.WindSpeed, 0f, 25f);

            float yaw = _windSolver.GetWindYaw();
            GUILayout.Label($"Wind Azimuth (Yaw): {yaw:F0}°", _labelStyle);
            float newYaw = GUILayout.HorizontalSlider(yaw, 0f, 359f);
            if (Mathf.Abs(newYaw - yaw) > 0.25f)
            {
                _windSolver.SetWindYaw(newYaw);
            }

            _windSolver.EnableWindShear = GUILayout.Toggle(_windSolver.EnableWindShear, " Wind Shear (Altitude)");
            _windSolver.EnableVenturi = GUILayout.Toggle(_windSolver.EnableVenturi, " Venturi Acceleration");
            _windSolver.EnableWakeTurbulence = GUILayout.Toggle(_windSolver.EnableWakeTurbulence, " Wake Turbulence (Perlin)");
            _windSolver.DrawDebugRays = GUILayout.Toggle(_windSolver.DrawDebugRays, " Draw Debug Rays");
        }

        if (_drone != null)
        {
            _drone.PositionHold = GUILayout.Toggle(_drone.PositionHold, " Drone Position Hold (H)");
            string modeLabel = _drone.ActuationMode == Drone.FlightActuationMode.FourMotorMixer
                ? "Mode: 4-Motor Mixer (B+)"
                : "Mode: Direct Torque (B)";
            if (GUILayout.Button(modeLabel))
            {
                _drone.ActuationMode = _drone.ActuationMode == Drone.FlightActuationMode.FourMotorMixer
                    ? Drone.FlightActuationMode.DirectTorque
                    : Drone.FlightActuationMode.FourMotorMixer;
            }
        }

        GUILayout.Space(6f);
        GUILayout.Label("SCENARIO PRESETS", _headerStyle);

        if (GUILayout.Button("1. Open Street (Baseline 8.14 m/s)"))
        {
            TeleportDrone(new Vector3(-660f, 4f, 410f), 0f, DroneFollowCamera.CameraMode.ChaseDrone);
        }
        if (GUILayout.Button("2. Venturi Canyon (High Speed)"))
        {
            TeleportDrone(new Vector3(-660f, 8f, 595f), 0f, DroneFollowCamera.CameraMode.ChaseDrone);
        }
        if (GUILayout.Button("3. Wake Turbulence (Behind Tower)"))
        {
            TeleportDrone(new Vector3(-400f, 8f, 815f), 0f, DroneFollowCamera.CameraMode.ChaseDrone);
        }
        if (GUILayout.Button("4. Downwash Over Boxes"))
        {
            TeleportDrone(new Vector3(-652f, 2.5f, 415f), 0f, DroneFollowCamera.CameraMode.ChaseDrone);
        }
        if (GUILayout.Button("Reset All Objects (R)"))
        {
            ResetAllObjects();
        }

        if (_followCamera != null)
        {
            GUILayout.Space(6f);
            GUILayout.Label($"CAMERA MODE ({_followCamera.Mode})", _headerStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1:Chase")) _followCamera.SetCameraMode(DroneFollowCamera.CameraMode.ChaseDrone);
            if (GUILayout.Button("2:Canyon")) _followCamera.SetCameraMode(DroneFollowCamera.CameraMode.VenturiCanyon);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("3:Wake")) _followCamera.SetCameraMode(DroneFollowCamera.CameraMode.WakeZone);
            if (GUILayout.Button("4:Overview")) _followCamera.SetCameraMode(DroneFollowCamera.CameraMode.CityOverview);
            GUILayout.EndHorizontal();
        }

        GUILayout.EndArea();
    }

    private void DrawFooterHint()
    {
        float y = Screen.height - 32f;
        GUI.Box(new Rect(12f, y, Screen.width - 24f, 24f),
            "Flight: WASD Tilt | Space/Ctrl Climb | Q/E Yaw | H PosHold | 1-4 Camera | RMB Drag Orbit | Scroll Zoom | R Reset | Tab HUD");
    }

    private void TeleportDrone(Vector3 pos, float yawDeg, DroneFollowCamera.CameraMode camMode)
    {
        if (_drone != null)
        {
            _drone.TeleportTo(pos, yawDeg);
        }
        if (_followCamera != null)
        {
            _followCamera.SetCameraMode(camMode);
        }
    }

    private void ResetAllObjects()
    {
        List<SimulateObject> all = SimulateObject.ActiveObjects;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] != null)
            {
                all[i].ResetObjectState();
            }
        }
    }

    private static float NormalizeSignedAngle(float angle)
    {
        angle = Mathf.Repeat(angle + 180f, 360f) - 180f;
        return angle;
    }
}

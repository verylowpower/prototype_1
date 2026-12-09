using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Headless verification suite validating scene integrity, aerodynamic math (Table 1.5),
/// Wind Shear, Venturi Canyon acceleration, Perlin Wake Turbulence, A_eff, and 4-motor Mixer algebra.
/// </summary>
public static class PrototypeVerification
{
    private const string ScenePath = "Assets/1.Scenes/Prototype 1.unity";

    [MenuItem("Tools/Wind Simulation/Run Automated Verification")]
    public static void RunAllChecks()
    {
        int failures = 0;

        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();

        SimulateObjectDatabase.LoadDatabase();
        SimulateMain solver = UnityEngine.Object.FindAnyObjectByType<SimulateMain>();
        Drone drone = UnityEngine.Object.FindAnyObjectByType<Drone>();
        DroneFollowCamera followCam = UnityEngine.Object.FindAnyObjectByType<DroneFollowCamera>();

        // Ensure Trigger zones and SimulateObjects are registered in EditMode
        WindZoneMultiplier[] zones = UnityEngine.Object.FindObjectsByType<WindZoneMultiplier>();
        WindZoneMultiplier.ActiveZones.Clear();
        for (int i = 0; i < zones.Length; i++)
        {
            if (zones[i] != null && zones[i].isActiveAndEnabled)
            {
                zones[i].Configure(zones[i].ZoneName, zones[i].WindMultiplier, zones[i].TurbulenceBoost);
                WindZoneMultiplier.ActiveZones.Add(zones[i]);
            }
        }

        SimulateObject[] allSimObjects = UnityEngine.Object.FindObjectsByType<SimulateObject>();
        for (int i = 0; i < allSimObjects.Length; i++)
        {
            if (allSimObjects[i] != null)
            {
                allSimObjects[i].ApplyFromDatabase();
            }
        }

        // Check 1: Zero missing scripts and scene configuration integrity
        failures += Check("Missing scripts count == 0", CountMissingScripts() == 0, $"Found {CountMissingScripts()} missing scripts");
        failures += Check("Core components present", solver != null && drone != null && followCam != null, "Missing SimulateMain, Drone, or DroneFollowCamera");

        if (solver == null || drone == null)
        {
            Finish(failures);
            return;
        }

        Camera cam = followCam.GetComponent<Camera>();
        failures += Check("Camera nearClipPlane <= 0.2m for micro-scale drone", cam != null && cam.nearClipPlane <= 0.2f, $"nearClipPlane={cam?.nearClipPlane}");
        failures += Check("Passive objects not on Wall layer (7)", VerifyNoSimObjectOnWallLayer(allSimObjects), "Found SimulateObject on Wall layer 7");

        // Check 2: Baseline Drag Accuracy (Table 1.5, <= 5% tolerance)
        SimulateMain.WindSample openDroneSample = solver.SampleWindField(new Vector3(-660f, 0.5f, 410f), drone.GetHashCode());
        Vector3 droneDrag = solver.ComputeDragForce(drone, openDroneSample, out float droneAeff);
        float droneDragPctErr = Mathf.Abs(droneDrag.magnitude - 2.435f) / 2.435f;
        failures += Check($"Baseline Drone Drag @8.14m/s ({droneDrag.magnitude:F3} N vs 2.44 N)", !openDroneSample.IsOccluded && droneDragPctErr <= 0.05f, $"Err={droneDragPctErr:P2}");

        SimulateObject openBox = FindObjectByName(allSimObjects, "Box_OpenStreet");
        failures += Check("Box_OpenStreet present", openBox != null, "Box_OpenStreet missing");
        if (openBox != null)
        {
            SimulateMain.WindSample openBoxSample = solver.SampleWindField(openBox.transform.position, openBox.GetHashCode());
            Vector3 boxDrag = solver.ComputeDragForce(openBox, openBoxSample, out float boxAeff);
            float boxDragPctErr = Mathf.Abs(boxDrag.magnitude - 42.63f) / 42.63f;
            failures += Check($"Baseline Box Drag @8.14m/s ({boxDrag.magnitude:F2} N vs 42.6 N)", !openBoxSample.IsOccluded && boxDragPctErr <= 0.05f, $"Err={boxDragPctErr:P2}");
        }

        // Check 3: Wind Shear Profile (P2.4)
        float s0 = solver.SampleWindField(new Vector3(-660f, 0.5f, 410f)).ShearFactor;
        float s148 = solver.SampleWindField(new Vector3(-660f, 148f, 410f)).ShearFactor;
        float s296 = solver.SampleWindField(new Vector3(-660f, 296f, 410f)).ShearFactor;
        float s600 = solver.SampleWindField(new Vector3(-660f, 600f, 410f)).ShearFactor;
        bool shearOk = Mathf.Abs(s0 - 1.0017f) < 0.02f && Mathf.Abs(s148 - 1.50f) < 0.02f && Mathf.Abs(s296 - 2.00f) < 0.02f && Mathf.Abs(s600 - 2.20f) < 0.01f;
        failures += Check($"Wind Shear Profile ({s0:F2}, {s148:F2}, {s296:F2}, {s600:F2})", shearOk, "Shear values out of expected bounds");

        // Check 4: Venturi Acceleration in Canyon (P2.1 & P2.2)
        SimulateMain.WindSample canyonSample = solver.SampleWindField(new Vector3(-660f, 20f, 600f), drone.GetHashCode());
        Vector3 canyonDroneDrag = solver.ComputeDragForce(drone, canyonSample, out _);
        bool venturiOk = !canyonSample.IsOccluded && canyonSample.VenturiFactor >= 1.6f && canyonSample.VenturiFactor <= 2.55f && canyonDroneDrag.magnitude > droneDrag.magnitude * 2.5f;
        failures += Check($"Venturi Canyon Acceleration (k={canyonSample.VenturiFactor:F2}, F={canyonDroneDrag.magnitude:F2} N)", venturiOk, "Venturi acceleration did not trigger in canyon");

        // Check 5: Wake Turbulence behind tower (9) (P2.3)
        SimulateMain.WindSample wakeSampleA = solver.SampleWindField(new Vector3(-400f, 20f, 810f), 101);
        SimulateMain.WindSample wakeSampleB = solver.SampleWindField(new Vector3(-400f, 20f, 810f), 202);
        float maxWakeSpeed = 0.3f * solver.WindSpeed * wakeSampleA.ShearFactor + 0.05f;
        bool wakeOk = wakeSampleA.IsOccluded
            && wakeSampleA.WindVelocity.magnitude > 0.01f
            && wakeSampleA.WindVelocity.magnitude <= maxWakeSpeed
            && (wakeSampleA.WindVelocity - wakeSampleB.WindVelocity).sqrMagnitude > 1e-5f;
        failures += Check($"Wake Turbulence Leeward (vA={wakeSampleA.WindVelocity.magnitude:F2} m/s, vB={wakeSampleB.WindVelocity.magnitude:F2} m/s)", wakeOk, "Wake turbulence failed occlusion or per-object variation check");

        // Check 6: Dynamic Effective Area A_eff (P3.1)
        float droneHorizontalArea = drone.GetEffectiveArea(Vector3.forward);
        failures += Check($"Drone Horizontal A_eff != 0 ({droneHorizontalArea:F3} m^2)", Mathf.Abs(droneHorizontalArea - 0.06f) < 0.01f, $"Expected ~0.06, got {droneHorizontalArea}");

        if (openBox != null)
        {
            Quaternion origRot = openBox.transform.rotation;
            float area0 = openBox.GetEffectiveArea(Vector3.forward);
            openBox.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
            float area45 = openBox.GetEffectiveArea(Vector3.forward);
            openBox.transform.rotation = origRot;
            failures += Check($"Box A_eff Rotation 0°->45° ({area0:F2} -> {area45:F2} m^2)", Mathf.Abs(area0 - 1.0f) < 0.02f && Mathf.Abs(area45 - 1.414f) < 0.05f, "Unexpected A_eff projection");
        }

        // Check 7: Active/Passive Separation (P3.2)
        bool passiveOk = openBox != null && !openBox.IsControllable && openBox.GetThrustForce() == Vector3.zero && openBox.GetMoveForce() == Vector3.zero;
        failures += Check("Passive Box ignores control and generates zero thrust/move", passiveOk, "Passive Box generated unexpected thrust/move");

        // Check 8: Real-scale Drone Inertia & 4-Motor Mixer Algebra (P0.5 & P4.4)
        Rigidbody droneRb = drone.ObjectRigibody;
        if (droneRb != null)
        {
            droneRb.ResetInertiaTensor();
        }
        bool inertiaOk = droneRb != null && droneRb.inertiaTensor.x >= 0.005f && droneRb.inertiaTensor.x <= 0.03f;
        failures += Check($"Real-scale Drone Inertia ({droneRb?.inertiaTensor.x:F5} kg*m^2)", inertiaOk, $"Expected [0.005, 0.03], got {droneRb?.inertiaTensor.x}");

        float[] thrusts = new float[4];
        Drone.ComputeQuadMixer(14.715f, 0.25f, 0.12f, 0.1414f, 12f, thrusts);
        float sumThrust = thrusts[0] + thrusts[1] + thrusts[2] + thrusts[3];
        bool mixerOk = Mathf.Abs(sumThrust - 14.715f) < 0.01f
            && (thrusts[2] + thrusts[3]) > (thrusts[0] + thrusts[1]) // +tauX -> rear > front
            && (thrusts[1] + thrusts[3]) > (thrusts[0] + thrusts[2]); // +tauZ -> right > left
        failures += Check($"4-Motor Mixer Algebra (Sum={sumThrust:F3} N, FL={thrusts[0]:F2}, FR={thrusts[1]:F2}, RL={thrusts[2]:F2}, RR={thrusts[3]:F2})", mixerOk, "Mixer thrust sum or torque sign incorrect");

        Finish(failures);
    }

    private static int Check(string label, bool condition, string failDetail)
    {
        if (condition)
        {
            Debug.Log($"[PASS] {label}");
            return 0;
        }
        Debug.LogError($"[FAIL] {label} -> {failDetail}");
        return 1;
    }

    private static int CountMissingScripts()
    {
        int missing = 0;
        GameObject[] allGos = UnityEngine.Object.FindObjectsByType<GameObject>();
        for (int i = 0; i < allGos.Length; i++)
        {
            missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(allGos[i]);
        }
        return missing;
    }

    private static bool VerifyNoSimObjectOnWallLayer(SimulateObject[] objects)
    {
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] != null && objects[i].gameObject.layer == 7)
            {
                return false;
            }
        }
        return true;
    }

    private static SimulateObject FindObjectByName(SimulateObject[] objects, string targetName)
    {
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] != null && objects[i].name == targetName)
            {
                return objects[i];
            }
        }
        return null;
    }

    private static void Finish(int failures)
    {
        if (failures > 0)
        {
            Debug.LogError($"[PrototypeVerification] Completed with {failures} failure(s).");
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
        else
        {
            Debug.Log("[PrototypeVerification] ALL CHECKS PASSED SUCCESSFULLY.");
        }
    }
}

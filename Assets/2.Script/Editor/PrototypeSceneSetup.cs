using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Idempotent editor builder that configures Prototype 1.unity with a real-scale quadcopter,
/// passive aerodynamic test objects, Venturi trigger corridor, wind dust particles, chase camera, and HUD.
/// </summary>
public static class PrototypeSceneSetup
{
    private const string ScenePath = "Assets/1.Scenes/Prototype 1.unity";
    private const string MaterialDir = "Assets/3.Material";

    [MenuItem("Tools/Wind Simulation/Build Complete Prototype Scene")]
    public static void BuildAndSaveScene()
    {
        if (!File.Exists(ScenePath))
        {
            Debug.LogError($"[PrototypeSceneSetup] Scene not found at {ScenePath}");
            if (Application.isBatchMode) EditorApplication.Exit(1);
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EnsureDirectory(MaterialDir);

        Material matDroneBody = CreateOrLoadLitMaterial("DroneBody", new Color(0.14f, 0.16f, 0.20f, 1f), 0.55f);
        Material matRotorFront = CreateOrLoadLitMaterial("RotorFront", new Color(0.10f, 0.85f, 0.95f, 1f), 0.35f);
        Material matRotorRear = CreateOrLoadLitMaterial("RotorRear", new Color(0.95f, 0.32f, 0.22f, 1f), 0.35f);
        Material matBoxCarton = CreateOrLoadLitMaterial("BoxCarton", new Color(0.86f, 0.55f, 0.24f, 1f), 0.15f);
        Material matHeavyCrate = CreateOrLoadLitMaterial("HeavyCrate", new Color(0.28f, 0.44f, 0.62f, 1f), 0.45f);
        PhysicsMaterial boxFriction = CreateOrLoadPhysicsMaterial("BoxFriction", 0.6f, 0.5f, 0.05f);

        SimulateMain windSolver = ConfigureWindController();
        GroundCityTowers();
        Drone drone = ConfigureDrone(matDroneBody, matRotorFront, matRotorRear);
        ConfigurePassiveObjects(matBoxCarton, matHeavyCrate, boxFriction);
        ConfigureVenturiZones();
        ConfigureWindParticles();
        DroneFollowCamera followCam = ConfigureMainCamera(drone.transform);
        WireHud(windSolver, drone, followCam);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[PrototypeSceneSetup] Prototype 1.unity built and saved cleanly.");
    }

    private static SimulateMain ConfigureWindController()
    {
        GameObject controllerGo = GameObject.Find("Simulate Controller");
        if (controllerGo == null)
        {
            controllerGo = new GameObject("Simulate Controller");
        }

        controllerGo.transform.position = new Vector3(0f, 350f, 0f);
        controllerGo.transform.rotation = Quaternion.Euler(1f, 0f, 0f);
        controllerGo.layer = 0;

        SimulateMain solver = controllerGo.GetComponent<SimulateMain>();
        if (solver == null) solver = controllerGo.AddComponent<SimulateMain>();

        SerializedObject so = new SerializedObject(solver);
        so.FindProperty("_airDensity").floatValue = 1.225f;
        so.FindProperty("_windDirection").vector3Value = controllerGo.transform.forward;
        so.FindProperty("_windSpeed").floatValue = 8.14f;
        so.FindProperty("_windCheckDistance").floatValue = 350f;
        so.FindProperty("_obstacleLayer").intValue = 1 << 7;
        so.FindProperty("_enableWindShear").boolValue = true;
        so.FindProperty("_referenceBuildingHeight").floatValue = 296f;
        so.FindProperty("_shearGain").floatValue = 1.0f;
        so.FindProperty("_shearMax").floatValue = 2.2f;
        so.FindProperty("_enableVenturi").boolValue = true;
        so.FindProperty("_canyonMaxWidth").floatValue = 550f;
        so.FindProperty("_venturiMinMultiplier").floatValue = 1.6f;
        so.FindProperty("_venturiMaxMultiplier").floatValue = 2.5f;
        so.FindProperty("_enableWakeTurbulence").boolValue = true;
        so.FindProperty("_wakeFrequency").floatValue = 1.2f;
        so.FindProperty("_wakeAmplitudeRatio").floatValue = 0.3f;
        so.FindProperty("_drawDebugRays").boolValue = true;
        so.FindProperty("_enableConsoleLogging").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();

        return solver;
    }

    private static void GroundCityTowers()
    {
        GameObject ground = GameObject.Find("Cube");
        if (ground == null) return;

        float floorTopY = ground.transform.position.y + ground.transform.lossyScale.y * 0.5f;
        float parentScaleY = Mathf.Max(0.001f, ground.transform.lossyScale.y);

        for (int i = 0; i < ground.transform.childCount; i++)
        {
            Transform child = ground.transform.GetChild(i);
            if (!child.name.StartsWith("tower")) continue;

            float worldHeight = child.localScale.y * parentScaleY;
            float targetWorldCenterY = floorTopY + worldHeight * 0.5f;
            float targetLocalY = (targetWorldCenterY - ground.transform.position.y) / parentScaleY;
            Vector3 lp = child.localPosition;
            child.localPosition = new Vector3(lp.x, targetLocalY, lp.z);
            EditorUtility.SetDirty(child);
        }
    }

    private static Drone ConfigureDrone(Material matBody, Material matFront, Material matRear)
    {
        GameObject droneGo = GameObject.Find("drone");
        if (droneGo == null)
        {
            droneGo = new GameObject("drone");
        }

        int droneLayer = LayerMask.NameToLayer("Drone");
        droneGo.layer = droneLayer >= 0 ? droneLayer : 6;
        droneGo.transform.SetPositionAndRotation(new Vector3(-660f, 4f, 410f), Quaternion.identity);
        droneGo.transform.localScale = Vector3.one;

        // Remove oversized placeholder sphere mesh from root if present
        MeshRenderer rootMr = droneGo.GetComponent<MeshRenderer>();
        if (rootMr != null) Object.DestroyImmediate(rootMr);
        MeshFilter rootMf = droneGo.GetComponent<MeshFilter>();
        if (rootMf != null) Object.DestroyImmediate(rootMf);

        SphereCollider sphere = droneGo.GetComponent<SphereCollider>();
        if (sphere == null) sphere = droneGo.AddComponent<SphereCollider>();
        sphere.radius = 0.15f; // 0.3 m diameter -> I = 0.4 * 1.5 * 0.15^2 = 0.0135 kg*m^2
        sphere.center = Vector3.zero;

        Rigidbody rb = droneGo.GetComponent<Rigidbody>();
        if (rb == null) rb = droneGo.AddComponent<Rigidbody>();
        rb.mass = 1.5f;
        rb.linearDamping = 0.08f;
        rb.angularDamping = 2.0f;
        rb.useGravity = true;
        rb.isKinematic = false;
        rb.constraints = RigidbodyConstraints.None;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.ResetInertiaTensor();

        Drone drone = droneGo.GetComponent<Drone>();
        if (drone == null) drone = droneGo.AddComponent<Drone>();
        drone.ConfigureId("Drone", rb, true);

        // Rebuild procedural quadcopter visual hierarchy cleanly (zero extra colliders)
        Transform oldVisual = droneGo.transform.Find("VisualRoot");
        if (oldVisual != null) Object.DestroyImmediate(oldVisual.gameObject);

        GameObject visualRoot = new GameObject("VisualRoot");
        visualRoot.transform.SetParent(droneGo.transform, false);
        visualRoot.layer = droneGo.layer;

        CreateVisualPart("Chassis", PrimitiveType.Cube, visualRoot.transform, Vector3.zero, Quaternion.identity, new Vector3(0.12f, 0.045f, 0.16f), matBody, droneGo.layer);
        CreateVisualPart("NoseIndicator", PrimitiveType.Cube, visualRoot.transform, new Vector3(0f, 0.015f, 0.095f), Quaternion.identity, new Vector3(0.04f, 0.02f, 0.05f), matFront, droneGo.layer);
        CreateVisualPart("Arm_FL_RR", PrimitiveType.Cube, visualRoot.transform, Vector3.zero, Quaternion.Euler(0f, 45f, 0f), new Vector3(0.02f, 0.015f, 0.40f), matBody, droneGo.layer);
        CreateVisualPart("Arm_FR_RL", PrimitiveType.Cube, visualRoot.transform, Vector3.zero, Quaternion.Euler(0f, -45f, 0f), new Vector3(0.02f, 0.015f, 0.40f), matBody, droneGo.layer);

        float armOffset = 0.20f * 0.70710678f;
        Vector3[] motorPositions = new Vector3[]
        {
            new Vector3(-armOffset, 0.022f,  armOffset),
            new Vector3( armOffset, 0.022f,  armOffset),
            new Vector3(-armOffset, 0.022f, -armOffset),
            new Vector3( armOffset, 0.022f, -armOffset)
        };
        string[] rotorNames = new string[] { "Rotor_FL", "Rotor_FR", "Rotor_RL", "Rotor_RR" };
        Transform[] rotorTransforms = new Transform[4];

        for (int i = 0; i < 4; i++)
        {
            Material rotorMat = i < 2 ? matFront : matRear;
            GameObject rotor = CreateVisualPart(rotorNames[i], PrimitiveType.Cube, visualRoot.transform, motorPositions[i], Quaternion.identity, new Vector3(0.14f, 0.005f, 0.022f), rotorMat, droneGo.layer);
            rotorTransforms[i] = rotor.transform;
        }

        // Rebuild Downwash WindZone child
        Transform oldZone = droneGo.transform.Find("DownwashWindZone");
        if (oldZone != null) Object.DestroyImmediate(oldZone.gameObject);

        GameObject windZoneGo = new GameObject("DownwashWindZone");
        windZoneGo.transform.SetParent(droneGo.transform, false);
        windZoneGo.transform.localPosition = new Vector3(0f, -0.35f, 0f);
        WindZone wz = windZoneGo.AddComponent<WindZone>();
        wz.mode = WindZoneMode.Spherical;
        wz.radius = 5f;
        wz.windMain = 3f;
        wz.windTurbulence = 1.2f;

        drone.ConfigureVisualsAndDownwash(rotorTransforms, wz);
        EditorUtility.SetDirty(drone);

        SerializedObject so = new SerializedObject(drone);
        so.FindProperty("_objectId").stringValue = "Drone";
        so.FindProperty("_autoLoadFromDatabase").boolValue = true;
        so.FindProperty("_objectRigibody").objectReferenceValue = rb;
        so.FindProperty("_downwashWindZone").objectReferenceValue = wz;
        SerializedProperty rotorsProp = so.FindProperty("_rotorVisuals");
        rotorsProp.arraySize = 4;
        for (int i = 0; i < 4; i++)
        {
            rotorsProp.GetArrayElementAtIndex(i).objectReferenceValue = rotorTransforms[i];
        }
        so.FindProperty("_isControllable").boolValue = true;
        so.FindProperty("_positionHold").boolValue = true;
        so.FindProperty("_autoHover").boolValue = true;
        so.FindProperty("_actuationMode").enumValueIndex = (int)Drone.FlightActuationMode.FourMotorMixer;
        so.ApplyModifiedPropertiesWithoutUndo();

        return drone;
    }

    private static void ConfigurePassiveObjects(Material matBox, Material matHeavy, PhysicsMaterial boxFriction)
    {
        GameObject root = GameObject.Find("DemoObjects");
        if (root != null) Object.DestroyImmediate(root);

        root = new GameObject("DemoObjects");

        CreatePassiveBox("Box_OpenStreet", root.transform, new Vector3(-652f, 1.0f, 415f), Vector3.one, "Box", matBox, boxFriction);
        CreatePassiveBox("HeavyCrate_OpenStreet", root.transform, new Vector3(-668f, 1.1f, 415f), new Vector3(1.2f, 1.2f, 1.2f), "HeavyCrate", matHeavy, boxFriction);
        CreatePassiveBox("Box_VenturiCanyon_A", root.transform, new Vector3(-660f, 1.0f, 580f), Vector3.one, "Box", matBox, boxFriction);
        CreatePassiveBox("Box_VenturiCanyon_B", root.transform, new Vector3(-654f, 1.0f, 610f), Vector3.one, "Box", matBox, boxFriction);
        CreatePassiveBox("Box_WakeZone", root.transform, new Vector3(-400f, 1.0f, 810f), Vector3.one, "Box", matBox, boxFriction);
    }

    private static void CreatePassiveBox(string objName, Transform parent, Vector3 position, Vector3 scale, string objectId, Material mat, PhysicsMaterial physMat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = objName;
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        go.transform.localScale = scale;
        go.layer = 0; // Default layer, never Wall

        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        if (mr != null && mat != null) mr.sharedMaterial = mat;

        BoxCollider col = go.GetComponent<BoxCollider>();
        if (col != null && physMat != null) col.sharedMaterial = physMat;

        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.linearDamping = 0.05f;
        rb.angularDamping = 0.25f;
        rb.constraints = RigidbodyConstraints.None;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        SimulateObject simObj = go.AddComponent<SimulateObject>();
        simObj.ConfigureId(objectId, rb, true);
        EditorUtility.SetDirty(simObj);
        SerializedObject so = new SerializedObject(simObj);
        so.FindProperty("_objectId").stringValue = objectId;
        so.FindProperty("_autoLoadFromDatabase").boolValue = true;
        so.FindProperty("_objectRigibody").objectReferenceValue = rb;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureVenturiZones()
    {
        GameObject existing = GameObject.Find("VenturiZone_MainCanyon");
        if (existing != null) Object.DestroyImmediate(existing);

        GameObject zoneGo = new GameObject("VenturiZone_MainCanyon");
        zoneGo.layer = 2; // Ignore Raycast
        zoneGo.transform.position = new Vector3(-660f, 100f, 608f);

        BoxCollider box = zoneGo.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(104f, 200f, 270f);

        WindZoneMultiplier mult = zoneGo.AddComponent<WindZoneMultiplier>();
        mult.Configure("Main Street Canyon", 2.2f, 0.08f);
        EditorUtility.SetDirty(mult);
        SerializedObject so = new SerializedObject(mult);
        so.FindProperty("_zoneName").stringValue = "Main Street Canyon";
        so.FindProperty("_windMultiplier").floatValue = 2.2f;
        so.FindProperty("_turbulenceBoost").floatValue = 0.08f;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ConfigureWindParticles()
    {
        CreateWindParticleEmitter("WindDust_Open", new Vector3(-660f, 6f, 390f), new Vector3(30f, 12f, 40f), 45);
        CreateWindParticleEmitter("WindDust_Canyon", new Vector3(-660f, 10f, 520f), new Vector3(90f, 20f, 160f), 80);
    }

    private static void CreateWindParticleEmitter(string emitterName, Vector3 pos, Vector3 boxSize, int rate)
    {
        GameObject existing = GameObject.Find(emitterName);
        if (existing != null) Object.DestroyImmediate(existing);

        GameObject go = new GameObject(emitterName);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.Euler(1f, 0f, 0f);

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = 4.5f;
        main.startSpeed = 12f;
        main.startSize = 0.14f;
        main.startColor = new Color(0.85f, 0.92f, 1f, 0.55f);
        main.maxParticles = 400;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = rate;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = boxSize;

        ParticleSystem.ExternalForcesModule ext = ps.externalForces;
        ext.enabled = true;
        ext.multiplier = 1.2f;

        ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
        if (psr != null)
        {
            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null) particleShader = Shader.Find("Sprites/Default");
            if (particleShader != null)
            {
                Material pMat = new Material(particleShader);
                pMat.name = emitterName + "_Mat";
                string matPath = $"{MaterialDir}/{emitterName}_Mat.mat";
                AssetDatabase.DeleteAsset(matPath);
                AssetDatabase.CreateAsset(pMat, matPath);
                psr.sharedMaterial = pMat;
            }
        }
    }

    private static DroneFollowCamera ConfigureMainCamera(Transform droneTransform)
    {
        GameObject camGo = GameObject.Find("Main Camera");
        if (camGo == null)
        {
            camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.AddComponent<Camera>();
        }

        Camera cam = camGo.GetComponent<Camera>();
        if (cam != null)
        {
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 6000f;
        }

        camGo.transform.position = droneTransform.position + new Vector3(0f, 1.5f, -3.2f);
        camGo.transform.LookAt(droneTransform.position + Vector3.up * 0.2f);

        DroneFollowCamera follow = camGo.GetComponent<DroneFollowCamera>();
        if (follow == null) follow = camGo.AddComponent<DroneFollowCamera>();
        follow.SetTarget(droneTransform);

        SerializedObject so = new SerializedObject(follow);
        so.FindProperty("_target").objectReferenceValue = droneTransform;
        so.ApplyModifiedPropertiesWithoutUndo();

        return follow;
    }

    private static void WireHud(SimulateMain solver, Drone drone, DroneFollowCamera followCam)
    {
        SimulationDemoHUD hud = solver.GetComponent<SimulationDemoHUD>();
        if (hud == null) hud = solver.gameObject.AddComponent<SimulationDemoHUD>();

        SerializedObject so = new SerializedObject(hud);
        so.FindProperty("_windSolver").objectReferenceValue = solver;
        so.FindProperty("_drone").objectReferenceValue = drone;
        so.FindProperty("_followCamera").objectReferenceValue = followCam;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static GameObject CreateVisualPart(string partName, PrimitiveType type, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 localScale, Material mat, int layer)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = partName;
        part.layer = layer;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPos;
        part.transform.localRotation = localRot;
        part.transform.localScale = localScale;

        Collider col = part.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);

        MeshRenderer mr = part.GetComponent<MeshRenderer>();
        if (mr != null && mat != null) mr.sharedMaterial = mat;

        return part;
    }

    private static Material CreateOrLoadLitMaterial(string matName, Color color, float smoothness)
    {
        string path = $"{MaterialDir}/{matName}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) urpLit = Shader.Find("Standard");
            mat = new Material(urpLit);
            AssetDatabase.CreateAsset(mat, path);
        }

        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        else if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);

        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static PhysicsMaterial CreateOrLoadPhysicsMaterial(string matName, float staticFriction, float dynamicFriction, float bounciness)
    {
        string path = $"{MaterialDir}/{matName}.physicMaterial";
        PhysicsMaterial mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (mat == null)
        {
            mat = new PhysicsMaterial(matName);
            AssetDatabase.CreateAsset(mat, path);
        }

        mat.staticFriction = staticFriction;
        mat.dynamicFriction = dynamicFriction;
        mat.bounciness = bounciness;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static void EnsureDirectory(string dirPath)
    {
        if (!AssetDatabase.IsValidFolder(dirPath))
        {
            Directory.CreateDirectory(dirPath);
            AssetDatabase.Refresh();
        }
    }
}

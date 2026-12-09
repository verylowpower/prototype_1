using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Central urban aerodynamic wind solver operating across all active SimulateObject instances.
/// Combines wind shear, obstacle occlusion, Venturi canyon acceleration, trigger gust zones, and wake turbulence.
/// </summary>
public class SimulateMain : MonoBehaviour
{
    public struct WindSample
    {
        public Vector3 WindVelocity;
        public float ShearFactor;
        public float VenturiFactor;
        public bool IsOccluded;
        public string ZoneName;
    }

    [Header("Base Wind Parameters")]
    [SerializeField] private float _airDensity = 1.225f;
    [SerializeField] private Vector3 _windDirection = new Vector3(0f, -0.0175f, 0.9998f);
    [SerializeField] private float _windSpeed = 8.14f;
    [SerializeField] private float _windCheckDistance = 350f;
    [SerializeField] private LayerMask _obstacleLayer = 1 << 7;

    [Header("Wind Shear (Altitude Profile)")]
    [SerializeField] private bool _enableWindShear = true;
    [SerializeField] private float _referenceBuildingHeight = 296f;
    [SerializeField] private float _shearGain = 1.0f;
    [SerializeField] private float _shearMax = 2.2f;

    [Header("Venturi Street Canyon")]
    [SerializeField] private bool _enableVenturi = true;
    [SerializeField] private float _canyonMaxWidth = 550f;
    [SerializeField] private float _venturiMinMultiplier = 1.6f;
    [SerializeField] private float _venturiMaxMultiplier = 2.5f;

    [Header("Wake Turbulence (Leeward Eddies)")]
    [SerializeField] private bool _enableWakeTurbulence = true;
    [SerializeField] private float _wakeFrequency = 1.2f;
    [SerializeField] private float _wakeAmplitudeRatio = 0.3f;

    [Header("Debug")]
    [SerializeField] private bool _drawDebugRays = true;
    [SerializeField] private bool _enableConsoleLogging = false;
    [SerializeField] private float _logInterval = 0.5f;

    private float _timeLog;

    public float AirDensity => _airDensity;
    public Vector3 WindDirection => _windDirection;
    public float WindSpeed { get => _windSpeed; set => _windSpeed = Mathf.Max(0f, value); }
    public float WindCheckDistance { get => _windCheckDistance; set => _windCheckDistance = Mathf.Max(1f, value); }
    public LayerMask ObstacleLayer { get => _obstacleLayer; set => _obstacleLayer = value; }
    public bool EnableWindShear { get => _enableWindShear; set => _enableWindShear = value; }
    public bool EnableVenturi { get => _enableVenturi; set => _enableVenturi = value; }
    public bool EnableWakeTurbulence { get => _enableWakeTurbulence; set => _enableWakeTurbulence = value; }
    public bool DrawDebugRays { get => _drawDebugRays; set => _drawDebugRays = value; }

    /// <summary>
    /// Rotates the wind controller around world Y while preserving its pitch tilt.
    /// </summary>
    public void SetWindYaw(float yawDegrees)
    {
        Vector3 euler = transform.eulerAngles;
        transform.rotation = Quaternion.Euler(euler.x, yawDegrees, 0f);
        _windDirection = transform.forward;
    }

    /// <summary>
    /// Returns current wind azimuth angle in degrees [0, 360).
    /// </summary>
    public float GetWindYaw()
    {
        return Mathf.Repeat(transform.eulerAngles.y, 360f);
    }

    private void Awake()
    {
        _windDirection = transform.forward;
    }

    private void FixedUpdate()
    {
        _windDirection = transform.forward;
        _timeLog += Time.fixedDeltaTime;
        bool shouldLog = _enableConsoleLogging && _timeLog >= _logInterval;
        if (shouldLog)
        {
            _timeLog -= _logInterval;
        }

        List<SimulateObject> objects = SimulateObject.ActiveObjects;
        for (int i = objects.Count - 1; i >= 0; i--)
        {
            SimulateObject obj = objects[i];
            if (obj == null)
            {
                objects.RemoveAt(i);
                continue;
            }

            if (!obj.isActiveAndEnabled) continue;

            Rigidbody rb = obj.ObjectRigibody;
            if (rb == null)
            {
                obj.SetTelemetry(default);
                continue;
            }

            WindSample sample = SampleWindField(rb.position, obj.GetHashCode());
            Vector3 windForce = ComputeDragForce(obj, sample, out float aEff);

            if (obj.UseCenterOfPressure && (rb.constraints & RigidbodyConstraints.FreezeRotation) == 0)
            {
                rb.AddForceAtPosition(windForce, obj.GetCenterOfPressureWorld(), ForceMode.Force);
            }
            else
            {
                rb.AddForce(windForce, ForceMode.Force);
            }

            Vector3 extraForce = obj.GetThrustForce() + obj.GetMoveForce();
            if (extraForce.sqrMagnitude > 0f)
            {
                rb.AddForce(extraForce, ForceMode.Force);
            }

            obj.SetTelemetry(new SimulateObject.WindTelemetry
            {
                WindVelocity = sample.WindVelocity,
                WindForce = windForce,
                EffectiveArea = aEff,
                ShearFactor = sample.ShearFactor,
                VenturiFactor = sample.VenturiFactor,
                IsOccluded = sample.IsOccluded,
                ZoneName = sample.ZoneName
            });

            if (_drawDebugRays)
            {
                DrawObjectWindRays(rb.position, sample, windForce);
            }

            if (shouldLog)
            {
                Debug.Log($"[{obj.name}] State={(sample.IsOccluded ? "WAKE" : (sample.VenturiFactor > 1.05f ? "VENTURI" : "OPEN"))}, Vwind={sample.WindVelocity.magnitude:F2} m/s, Aeff={aEff:F3} m2, Fwind={windForce.magnitude:F2} N");
            }
        }
    }

    /// <summary>
    /// Checks whether an obstacle on _obstacleLayer blocks upstream wind toward position.
    /// </summary>
    public bool IsBlockedFromWind(Vector3 position)
    {
        if (_windDirection.sqrMagnitude <= 1e-6f) return false;
        Vector3 toWindSource = -_windDirection.normalized;
        return Physics.Raycast(position, toWindSource, _windCheckDistance, _obstacleLayer, QueryTriggerInteraction.Ignore);
    }

    /// <summary>
    /// Evaluates urban wind velocity at any world position with deterministic per-object wake seeding.
    /// </summary>
    public WindSample SampleWindField(Vector3 position, int objectSeed = 0)
    {
        if (_windDirection.sqrMagnitude <= 1e-6f || _windSpeed <= 1e-6f)
        {
            return new WindSample
            {
                WindVelocity = Vector3.zero,
                ShearFactor = 1f,
                VenturiFactor = 1f,
                IsOccluded = false,
                ZoneName = "Calm"
            };
        }

        Vector3 windDir = _windDirection.normalized;
        float kShear = _enableWindShear
            ? Mathf.Clamp(1f + _shearGain * (Mathf.Max(0f, position.y) / Mathf.Max(1f, _referenceBuildingHeight)), 1f, _shearMax)
            : 1f;

        if (IsBlockedFromWind(position))
        {
            Vector3 wakeVel = _enableWakeTurbulence
                ? SamplePerlinTurbulence(objectSeed, _wakeAmplitudeRatio * _windSpeed * kShear)
                : Vector3.zero;

            return new WindSample
            {
                WindVelocity = wakeVel,
                ShearFactor = kShear,
                VenturiFactor = 1f,
                IsOccluded = true,
                ZoneName = "Wake Eddy"
            };
        }

        float rayVenturi = 1f;
        string zoneName = "Open Flow";
        float turbBoost = 0f;

        if (_enableVenturi)
        {
            rayVenturi = SampleVenturiRaycast(position, windDir);
            float zoneVenturi = WindZoneMultiplier.GetMultiplierAt(position, out string triggerZoneName, out turbBoost);

            if (zoneVenturi > rayVenturi)
            {
                rayVenturi = zoneVenturi;
                zoneName = string.IsNullOrEmpty(triggerZoneName) ? "Venturi Zone" : triggerZoneName;
            }
            else if (rayVenturi > 1.01f)
            {
                zoneName = "Canyon Venturi";
            }
        }

        Vector3 windVelocity = windDir * (_windSpeed * kShear * rayVenturi);
        if (_enableWakeTurbulence && turbBoost > 0f)
        {
            windVelocity += SamplePerlinTurbulence(objectSeed, turbBoost * _windSpeed * kShear);
        }

        return new WindSample
        {
            WindVelocity = windVelocity,
            ShearFactor = kShear,
            VenturiFactor = rayVenturi,
            IsOccluded = false,
            ZoneName = zoneName
        };
    }

    /// <summary>
    /// Computes aerodynamic drag force F_drag = 0.5 * rho * |v_rel|^2 * Cd * A_eff opposite v_rel.
    /// </summary>
    public Vector3 ComputeDragForce(SimulateObject obj, WindSample sample, out float aEff)
    {
        if (obj == null || obj.ObjectRigibody == null)
        {
            aEff = 0f;
            return Vector3.zero;
        }

        Vector3 relativeVelocity = obj.ObjectRigibody.linearVelocity - sample.WindVelocity;
        float relativeSpeed = relativeVelocity.magnitude;

        if (relativeSpeed <= 1e-6f)
        {
            aEff = obj.CrossSelectionArea;
            return Vector3.zero;
        }

        Vector3 relDir = relativeVelocity / relativeSpeed;
        aEff = obj.GetEffectiveArea(relDir);

        float forceMag = 0.5f * _airDensity * (relativeSpeed * relativeSpeed) * obj.ObjectCoefficient * aEff;
        return -relDir * forceMag;
    }

    private float SampleVenturiRaycast(Vector3 position, Vector3 windDir)
    {
        Vector3 flatWind = new Vector3(windDir.x, 0f, windDir.z);
        if (flatWind.sqrMagnitude <= 1e-6f) return 1f;

        Vector3 lateral = Vector3.Cross(Vector3.up, flatWind.normalized).normalized;
        bool hitLeft = Physics.Raycast(position, lateral, out RaycastHit leftInfo, _canyonMaxWidth, _obstacleLayer, QueryTriggerInteraction.Ignore);
        bool hitRight = Physics.Raycast(position, -lateral, out RaycastHit rightInfo, _canyonMaxWidth, _obstacleLayer, QueryTriggerInteraction.Ignore);

        if (!hitLeft || !hitRight) return 1f;

        float totalWidth = leftInfo.distance + rightInfo.distance;
        if (totalWidth >= _canyonMaxWidth) return 1f;

        float t = 1f - Mathf.Clamp01(totalWidth / Mathf.Max(1f, _canyonMaxWidth));
        return Mathf.Lerp(_venturiMinMultiplier, _venturiMaxMultiplier, t);
    }

    private Vector3 SamplePerlinTurbulence(int objectSeed, float maxAmplitude)
    {
        float t = Time.time * _wakeFrequency;
        float seedOffset = (objectSeed & 0xFFFF) * 0.137f;

        float nx = (Mathf.PerlinNoise(t + seedOffset, 13.37f) - 0.5f) * 2f;
        float nz = (Mathf.PerlinNoise(t + seedOffset, 73.91f) - 0.5f) * 2f;
        float ny = (Mathf.PerlinNoise(t + seedOffset, 41.23f) - 0.5f) * 0.4f;

        Vector3 raw = new Vector3(nx, ny, nz);
        if (raw.sqrMagnitude > 1f)
        {
            raw.Normalize();
        }

        return raw * maxAmplitude;
    }

    private void DrawObjectWindRays(Vector3 position, WindSample sample, Vector3 windForce)
    {
        if (_windDirection.sqrMagnitude > 1e-6f)
        {
            Debug.DrawRay(position, -_windDirection.normalized * Mathf.Min(_windCheckDistance, 25f), sample.IsOccluded ? Color.red : new Color(0.5f, 0.5f, 0.5f, 0.35f));
        }

        Color windColor = sample.IsOccluded
            ? Color.yellow
            : (sample.VenturiFactor > 1.05f ? new Color(1f, 0.5f, 0f) : Color.green);

        Debug.DrawRay(position, sample.WindVelocity * 0.35f, windColor);
        Debug.DrawRay(position, windForce * 0.5f, Color.cyan);
    }

    private void OnDrawGizmos()
    {
        _windDirection = transform.forward;
        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(transform.position, transform.forward * 40f);
    }
}

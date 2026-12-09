using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Physical quadcopter controller implementing local-axis quaternion PID stabilization,
/// 4-motor Mixer thrust allocation (Phase 4.4 B+) or DirectTorque (B), Position Hold, Ground Effect, and Downwash.
/// </summary>
public class Drone : SimulateObject
{
    public enum FlightActuationMode
    {
        FourMotorMixer,
        DirectTorque
    }

    [Header("Drone Tilt & Flight")]
    [SerializeField] private float _maxTiltAngle = 30f;
    [SerializeField] private float _tiltSpeed = 8f;
    [SerializeField] private float _climbForce = 12f;
    [SerializeField] private bool _autoHover = true;
    [SerializeField] private float _yawRateDegPerSec = 95f;

    [Header("Actuation & 4-Motor Mixer (Phase 4)")]
    [SerializeField] private FlightActuationMode _actuationMode = FlightActuationMode.FourMotorMixer;
    [SerializeField] private float _motorArmLength = 0.20f;
    [SerializeField] private float _maxThrustPerMotor = 12f;
    [SerializeField] private float _maxYawTorque = 0.6f;

    [Header("Attitude PID (Local Axes, Reference I = 0.0135 kg*m^2)")]
    [SerializeField] private float _attKp = 2.2f;
    [SerializeField] private float _attKi = 0.45f;
    [SerializeField] private float _attKd = 0.30f;
    [SerializeField] private float _yawKp = 0.8f;
    [SerializeField] private float _yawKd = 0.14f;
    [SerializeField] private float _pidIntegralMax = 0.25f;

    [Header("Position & Altitude Hold (Phase 4.3)")]
    [SerializeField] private bool _positionHold = true;
    [SerializeField] private float _posKp = 6.0f;
    [SerializeField] private float _posKi = 1.8f;
    [SerializeField] private float _posKd = 5.5f;
    [SerializeField] private float _posIntegralMax = 12f;
    [SerializeField] private float _altKp = 18f;
    [SerializeField] private float _altKd = 9f;

    [Header("Ground Effect & Downwash (Phase 5)")]
    [SerializeField] private bool _enableGroundEffect = true;
    [SerializeField] private float _rotorRadius = 0.15f;
    [SerializeField] private float _groundEffectMaxHeight = 1.5f;
    [SerializeField] private float _groundEffectMaxMultiplier = 1.25f;
    [SerializeField] private LayerMask _groundLayerMask = ~0;

    [SerializeField] private bool _enableDownwash = true;
    [SerializeField] private float _downwashRadius = 2.5f;
    [SerializeField] private float _downwashStrength = 0.85f;
    [SerializeField] private LayerMask _downwashLayerMask = ~0;
    [SerializeField] private WindZone _downwashWindZone;

    [Header("Visuals")]
    [SerializeField] private Transform[] _rotorVisuals = new Transform[4];

    private static readonly Vector3[] LocalMotorDirs = new Vector3[]
    {
        new Vector3(-1f, 0f,  1f), // FL
        new Vector3( 1f, 0f,  1f), // FR
        new Vector3(-1f, 0f, -1f), // RL
        new Vector3( 1f, 0f, -1f)  // RR
    };

    private readonly Collider[] _downwashHits = new Collider[16];
    private readonly float[] _motorThrusts = new float[4];

    private float _targetYaw;
    private Vector3 _holdTargetPosition;
    private float _holdTargetAltitude;
    private Vector3 _attitudeIntegral;
    private Vector3 _posErrorIntegral;
    private float _currentGroundEffectFactor = 1f;
    private float _lastTotalThrust;
    private float _initialYaw;
    private float _smoothedPitchCmd;
    private float _smoothedRollCmd;

    public override bool IsControllable => true;
    public FlightActuationMode ActuationMode { get => _actuationMode; set => _actuationMode = value; }
    public bool PositionHold
    {
        get => _positionHold;
        set
        {
            _positionHold = value;
            if (value && _objectRigibody != null)
            {
                _holdTargetPosition = _objectRigibody.position;
                _posErrorIntegral = Vector3.zero;
            }
        }
    }
    public bool AutoHover { get => _autoHover; set => _autoHover = value; }
    public float CurrentGroundEffectFactor => _currentGroundEffectFactor;
    public float LastTotalThrust => _lastTotalThrust;
    public float[] MotorThrusts => _motorThrusts;

    protected override void Awake()
    {
        base.Awake();

        if (_objectRigibody != null)
        {
            _objectRigibody.constraints = RigidbodyConstraints.None;
            _objectRigibody.angularDamping = 2.0f;
            _objectRigibody.linearDamping = 0.08f;
            _objectRigibody.interpolation = RigidbodyInterpolation.Interpolate;
        }

        _initialYaw = transform.eulerAngles.y;
        _targetYaw = _initialYaw;
        _holdTargetPosition = transform.position;
        _holdTargetAltitude = transform.position.y;
    }

    private void Update()
    {
        ObjectControl();

        Keyboard kb = Keyboard.current;
        if (kb != null && kb.hKey.wasPressedThisFrame)
        {
            PositionHold = !PositionHold;
        }
        else if (Gamepad.current != null && Gamepad.current.buttonNorth.wasPressedThisFrame)
        {
            PositionHold = !PositionHold;
        }

        SpinRotorVisuals(Time.deltaTime);
    }

    private void FixedUpdate()
    {
        if (_objectRigibody == null) return;

        float dt = Time.fixedDeltaTime;
        _targetYaw = Mathf.Repeat(_targetYaw + _yawInput * _yawRateDegPerSec * dt, 360f);

        ComputeDesiredTilt(dt, out float targetPitch, out float targetRoll);
        float totalThrust = ComputeDesiredTotalThrust();
        _lastTotalThrust = totalThrust;

        Vector3 localTorque = ComputeAttitudePidTorque(targetPitch, targetRoll, dt);

        if (_actuationMode == FlightActuationMode.FourMotorMixer)
        {
            ApplyFourMotorMixer(totalThrust, localTorque);
        }
        else
        {
            ApplyDirectTorque(totalThrust, localTorque);
        }

        if (_enableDownwash)
        {
            ApplyDownwash(totalThrust);
        }

        if (_downwashWindZone != null)
        {
            _downwashWindZone.windMain = Mathf.Clamp(totalThrust * 0.25f, 0f, 12f);
        }
    }

    /// <summary>
    /// Computes quadcopter FL/FR/RL/RR motor thrusts from total thrust and Pitch/Roll torques.
    /// </summary>
    public static void ComputeQuadMixer(float totalThrust, float tauX, float tauZ, float armOffset, float maxThrustPerMotor, float[] outThrusts)
    {
        float safeArm = Mathf.Max(0.05f, armOffset);
        float baseThrust = 0.25f * totalThrust;
        float pitchDelta = 0.25f * (tauX / safeArm);
        float rollDelta = 0.25f * (tauZ / safeArm);

        outThrusts[0] = Mathf.Clamp(baseThrust - pitchDelta - rollDelta, 0f, maxThrustPerMotor); // FL (-X, +Z)
        outThrusts[1] = Mathf.Clamp(baseThrust - pitchDelta + rollDelta, 0f, maxThrustPerMotor); // FR (+X, +Z)
        outThrusts[2] = Mathf.Clamp(baseThrust + pitchDelta - rollDelta, 0f, maxThrustPerMotor); // RL (-X, -Z)
        outThrusts[3] = Mathf.Clamp(baseThrust + pitchDelta + rollDelta, 0f, maxThrustPerMotor); // RR (+X, -Z)
    }

    /// <summary>
    /// Teleports the drone cleanly and resets PID integrators and hold targets.
    /// </summary>
    public void TeleportTo(Vector3 position, float yawDegrees)
    {
        Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
        if (_objectRigibody != null)
        {
            _objectRigibody.position = position;
            _objectRigibody.rotation = rot;
            _objectRigibody.linearVelocity = Vector3.zero;
            _objectRigibody.angularVelocity = Vector3.zero;
        }

        transform.SetPositionAndRotation(position, rot);
        _targetYaw = yawDegrees;
        _holdTargetPosition = position;
        _holdTargetAltitude = position.y;
        _attitudeIntegral = Vector3.zero;
        _posErrorIntegral = Vector3.zero;
    }

    public override void ResetObjectState()
    {
        base.ResetObjectState();
        _targetYaw = _initialYaw;
        _holdTargetPosition = InitialPosition;
        _holdTargetAltitude = InitialPosition.y;
        _attitudeIntegral = Vector3.zero;
        _posErrorIntegral = Vector3.zero;
    }

    /// <summary>
    /// Assigns rotor visual transforms and optional downwash WindZone from editor setup tools.
    /// </summary>
    public void ConfigureVisualsAndDownwash(Transform[] rotors, WindZone windZone)
    {
        if (rotors != null && rotors.Length == 4)
        {
            _rotorVisuals = rotors;
        }
        _downwashWindZone = windZone;
    }

    // Drone applies its own 4-motor thrust directly in FixedUpdate to avoid double-force in SimulateMain.
    public override Vector3 GetThrustForce() => Vector3.zero;
    public override Vector3 GetMoveForce() => Vector3.zero;

    private void ComputeDesiredTilt(float dt, out float targetPitch, out float targetRoll)
    {
        bool hasManualHoriz = Mathf.Abs(_inputMovement.x) > 0.05f || Mathf.Abs(_inputMovement.z) > 0.05f;
        float rawPitch;
        float rawRoll;

        if (hasManualHoriz)
        {
            rawPitch = _inputMovement.z * _maxTiltAngle;
            rawRoll = -_inputMovement.x * _maxTiltAngle;
            _holdTargetPosition = _objectRigibody.position;
            _posErrorIntegral = Vector3.zero;
        }
        else if (!_positionHold)
        {
            rawPitch = 0f;
            rawRoll = 0f;
        }
        else
        {
            Vector3 posErr = _holdTargetPosition - _objectRigibody.position;
            posErr.y = 0f;

            _posErrorIntegral += posErr * dt;
            _posErrorIntegral.x = Mathf.Clamp(_posErrorIntegral.x, -_posIntegralMax, _posIntegralMax);
            _posErrorIntegral.z = Mathf.Clamp(_posErrorIntegral.z, -_posIntegralMax, _posIntegralMax);

            Vector3 horizVel = _objectRigibody.linearVelocity;
            horizVel.y = 0f;

            Vector3 cmdWorld = posErr * _posKp + _posErrorIntegral * _posKi - horizVel * _posKd;

            Quaternion yawRot = Quaternion.Euler(0f, _targetYaw, 0f);
            Vector3 yawFwd = yawRot * Vector3.forward;
            Vector3 yawRight = yawRot * Vector3.right;

            float fwdCmd = Vector3.Dot(cmdWorld, yawFwd);
            float rightCmd = Vector3.Dot(cmdWorld, yawRight);

            rawPitch = Mathf.Clamp(fwdCmd, -_maxTiltAngle, _maxTiltAngle);
            rawRoll = Mathf.Clamp(-rightCmd, -_maxTiltAngle, _maxTiltAngle);
        }

        float blend = Mathf.Clamp01(_tiltSpeed * dt);
        _smoothedPitchCmd = Mathf.Lerp(_smoothedPitchCmd, rawPitch, blend);
        _smoothedRollCmd = Mathf.Lerp(_smoothedRollCmd, rawRoll, blend);
        targetPitch = _smoothedPitchCmd;
        targetRoll = _smoothedRollCmd;
    }

    private float ComputeDesiredTotalThrust()
    {
        if (Mathf.Abs(_inputMovement.y) > 0.05f)
        {
            _holdTargetAltitude = _objectRigibody.position.y;
        }

        float upAlignment = Mathf.Max(0.55f, Vector3.Dot(transform.up, Vector3.up));
        float desiredThrust = _autoHover
            ? (_objectRigibody.mass * Physics.gravity.magnitude) / upAlignment
            : _objectForce;

        if (_autoHover)
        {
            if (Mathf.Abs(_inputMovement.y) <= 0.05f)
            {
                float altErr = _holdTargetAltitude - _objectRigibody.position.y;
                desiredThrust += altErr * _altKp - _objectRigibody.linearVelocity.y * _altKd;
            }
            else
            {
                desiredThrust += _inputMovement.y * _climbForce;
            }
        }
        else
        {
            desiredThrust += _inputMovement.y * _climbForce;
        }

        _currentGroundEffectFactor = ComputeGroundEffectFactor();
        float maxTotal = _maxThrustPerMotor * 4f;
        return Mathf.Clamp(desiredThrust * _currentGroundEffectFactor, 0f, maxTotal);
    }

    private float ComputeGroundEffectFactor()
    {
        if (!_enableGroundEffect) return 1f;

        int mask = _groundLayerMask & ~(1 << gameObject.layer);
        if (!Physics.Raycast(_objectRigibody.position, Vector3.down, out RaycastHit hit, _groundEffectMaxHeight, mask, QueryTriggerInteraction.Ignore))
        {
            return 1f;
        }

        float h = Mathf.Max(0.12f, hit.distance);
        float ratio = Mathf.Min(0.45f, _rotorRadius / (4f * h));
        float rawFactor = 1f / (1f - ratio * ratio);
        float blend = 1f - Mathf.Clamp01(hit.distance / Mathf.Max(0.2f, _groundEffectMaxHeight));
        return Mathf.Clamp(Mathf.Lerp(1f, rawFactor, blend), 1f, _groundEffectMaxMultiplier);
    }

    private Vector3 ComputeAttitudePidTorque(float targetPitch, float targetRoll, float dt)
    {
        Quaternion yawRot = Quaternion.Euler(0f, _targetYaw, 0f);
        Quaternion targetRot = yawRot * Quaternion.Euler(targetPitch, 0f, targetRoll);
        Quaternion qErr = targetRot * Quaternion.Inverse(_objectRigibody.rotation);

        if (qErr.w < 0f)
        {
            qErr.x = -qErr.x;
            qErr.y = -qErr.y;
            qErr.z = -qErr.z;
            qErr.w = -qErr.w;
        }

        qErr.ToAngleAxis(out float angleDeg, out Vector3 worldAxis);
        Vector3 localErrRad = (angleDeg > 0.001f && worldAxis.sqrMagnitude > 1e-6f)
            ? transform.InverseTransformDirection(worldAxis.normalized * (angleDeg * Mathf.Deg2Rad))
            : Vector3.zero;

        Vector3 localAngVel = transform.InverseTransformDirection(_objectRigibody.angularVelocity);

        _attitudeIntegral.x = Mathf.Clamp(_attitudeIntegral.x + localErrRad.x * dt, -_pidIntegralMax, _pidIntegralMax);
        _attitudeIntegral.z = Mathf.Clamp(_attitudeIntegral.z + localErrRad.z * dt, -_pidIntegralMax, _pidIntegralMax);

        float inertiaRef = Mathf.Max(0.001f, _objectRigibody.inertiaTensor.x);
        float inertiaScale = Mathf.Clamp(inertiaRef / 0.0135f, 0.25f, 50f);

        float tauX = (localErrRad.x * _attKp + _attitudeIntegral.x * _attKi - localAngVel.x * _attKd) * inertiaScale;
        float tauY = (localErrRad.y * _yawKp - localAngVel.y * _yawKd) * inertiaScale;
        float tauZ = (localErrRad.z * _attKp + _attitudeIntegral.z * _attKi - localAngVel.z * _attKd) * inertiaScale;

        return new Vector3(tauX, tauY, tauZ);
    }

    private void ApplyFourMotorMixer(float totalThrust, Vector3 localTorque)
    {
        float armOffset = _motorArmLength * 0.70710678f;
        ComputeQuadMixer(totalThrust, localTorque.x, localTorque.z, armOffset, _maxThrustPerMotor, _motorThrusts);

        Vector3 upDir = transform.up;
        for (int i = 0; i < 4; i++)
        {
            Vector3 worldMotorPos = transform.TransformPoint(LocalMotorDirs[i] * armOffset);
            _objectRigibody.AddForceAtPosition(upDir * _motorThrusts[i], worldMotorPos, ForceMode.Force);
        }

        float yawTorque = Mathf.Clamp(localTorque.y, -_maxYawTorque, _maxYawTorque);
        _objectRigibody.AddRelativeTorque(0f, yawTorque, 0f, ForceMode.Force);
    }

    private void ApplyDirectTorque(float totalThrust, Vector3 localTorque)
    {
        _objectRigibody.AddForce(transform.up * totalThrust, ForceMode.Force);
        _objectRigibody.AddRelativeTorque(localTorque, ForceMode.Force);

        float perMotor = totalThrust * 0.25f;
        for (int i = 0; i < 4; i++)
        {
            _motorThrusts[i] = perMotor;
        }
    }

    private void ApplyDownwash(float totalThrust)
    {
        if (totalThrust <= 0.1f) return;

        Vector3 origin = _objectRigibody.position - transform.up * (_downwashRadius * 0.55f);
        int mask = _downwashLayerMask & ~(1 << gameObject.layer);
        int hitCount = Physics.OverlapSphereNonAlloc(origin, _downwashRadius, _downwashHits, mask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            Collider col = _downwashHits[i];
            if (col == null) continue;

            Rigidbody hitRb = col.attachedRigidbody;
            if (hitRb == null || hitRb == _objectRigibody || hitRb.isKinematic) continue;

            Vector3 toTarget = hitRb.worldCenterOfMass - _objectRigibody.position;
            float dist = toTarget.magnitude;
            if (dist > _downwashRadius) continue;

            // Only push objects mostly beneath the rotor disc
            if (Vector3.Dot(toTarget, -transform.up) < -0.1f) continue;

            float falloff = 1f - Mathf.Clamp01(dist / _downwashRadius);
            Vector3 radialOut = Vector3.ProjectOnPlane(toTarget, transform.up).normalized;
            Vector3 downwashDir = (-transform.up + radialOut * 0.35f).normalized;
            Vector3 force = downwashDir * (totalThrust * _downwashStrength * falloff);

            hitRb.AddForceAtPosition(force, col.ClosestPoint(_objectRigibody.position), ForceMode.Force);
        }
    }

    private void SpinRotorVisuals(float dt)
    {
        if (_rotorVisuals == null) return;

        for (int i = 0; i < _rotorVisuals.Length && i < 4; i++)
        {
            Transform rotor = _rotorVisuals[i];
            if (rotor == null) continue;

            float dir = (i == 0 || i == 3) ? 1f : -1f;
            float rpmDeg = (1200f + _motorThrusts[i] * 550f) * dir;
            rotor.Rotate(Vector3.up, rpmDeg * dt, Space.Self);
        }
    }
}

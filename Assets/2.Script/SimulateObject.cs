using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Base physical entity participating in aerodynamic wind simulation.
/// Supports passive objects (boxes, crates) and active controllable subclasses (e.g. Drone).
/// </summary>
public class SimulateObject : MonoBehaviour
{
    public struct WindTelemetry
    {
        public Vector3 WindVelocity;
        public Vector3 WindForce;
        public float EffectiveArea;
        public float ShearFactor;
        public float VenturiFactor;
        public bool IsOccluded;
        public string ZoneName;
    }

    public static readonly List<SimulateObject> ActiveObjects = new List<SimulateObject>();

    [Header("Database")]
    [SerializeField] protected string _objectId;
    [SerializeField] protected bool _autoLoadFromDatabase = true;

    [Header("Physics & Control")]
    [SerializeField] protected float _objectCoefficient = 1.0f;
    [SerializeField] protected float _objectForce = 0f;
    [SerializeField] protected float _moveForce = 0f;
    [SerializeField] protected Rigidbody _objectRigibody;
    [SerializeField] protected float _crossSelectionArea = 1.0f;

    [Header("3-Axis Aerodynamics & Torque")]
    [SerializeField] protected float _areaTop = 0f;
    [SerializeField] protected float _areaFront = 0f;
    [SerializeField] protected float _areaRight = 0f;
    [SerializeField] protected float _centerOfPressureOffsetY = 0f;
    [SerializeField] protected bool _useCenterOfPressure = true;
    [SerializeField] protected bool _isControllable = false;

    protected Vector3 _inputMovement;
    protected float _yawInput;

    public float ObjectCoefficient => _objectCoefficient;
    public float CrossSelectionArea => _crossSelectionArea;
    public float ObjectForce => _objectForce;
    public float MoveForce => _moveForce;
    public Rigidbody ObjectRigibody => _objectRigibody;
    public Vector3 InputMovement => _inputMovement;
    public float YawInput => _yawInput;
    public bool UseCenterOfPressure => _useCenterOfPressure;
    public virtual bool IsControllable => _isControllable;
    public string ActiveInputDevice { get; protected set; } = "None";
    public WindTelemetry LastTelemetry { get; private set; }
    public Vector3 InitialPosition { get; private set; }
    public Quaternion InitialRotation { get; private set; }

    public virtual Vector3 GetThrustForce() => _objectForce > 0f ? transform.up * _objectForce : Vector3.zero;
    public virtual Vector3 GetMoveForce() => IsControllable ? _inputMovement * _moveForce : Vector3.zero;

    protected virtual void Awake()
    {
        if (_objectRigibody == null)
        {
            _objectRigibody = GetComponent<Rigidbody>();
        }

        InitialPosition = transform.position;
        InitialRotation = transform.rotation;

        if (_autoLoadFromDatabase)
        {
            ApplyFromDatabase();
        }
    }

    protected virtual void OnEnable()
    {
        if (!ActiveObjects.Contains(this))
        {
            ActiveObjects.Add(this);
        }
    }

    protected virtual void OnDisable()
    {
        ActiveObjects.Remove(this);
        LastTelemetry = default;
    }

    internal void SetTelemetry(WindTelemetry telemetry)
    {
        LastTelemetry = telemetry;
    }

    /// <summary>
    /// Computes dynamic projected frontal area A_eff against relative airflow direction.
    /// </summary>
    public float GetEffectiveArea(Vector3 relativeDirection)
    {
        float fallback = Mathf.Max(0.001f, _crossSelectionArea);
        if (relativeDirection.sqrMagnitude <= 1e-8f)
        {
            return fallback;
        }

        Vector3 n = relativeDirection.normalized;
        float aTop = _areaTop > 0f ? _areaTop : fallback;
        float aFront = _areaFront > 0f ? _areaFront : fallback;
        float aRight = _areaRight > 0f ? _areaRight : fallback;

        float aEff = Mathf.Abs(Vector3.Dot(n, transform.up)) * aTop
                   + Mathf.Abs(Vector3.Dot(n, transform.forward)) * aFront
                   + Mathf.Abs(Vector3.Dot(n, transform.right)) * aRight;

        return Mathf.Max(aEff, fallback * 0.25f);
    }

    /// <summary>
    /// World-space point where aerodynamic drag is applied; vertical offset produces realistic tipping torque.
    /// </summary>
    public Vector3 GetCenterOfPressureWorld()
    {
        return transform.TransformPoint(new Vector3(0f, _centerOfPressureOffsetY, 0f));
    }

    /// <summary>
    /// Resets transform, velocities, and cached aerodynamic telemetry to initial scene state.
    /// </summary>
    public virtual void ResetObjectState()
    {
        if (_objectRigibody != null)
        {
            _objectRigibody.position = InitialPosition;
            _objectRigibody.rotation = InitialRotation;
            _objectRigibody.linearVelocity = Vector3.zero;
            _objectRigibody.angularVelocity = Vector3.zero;
        }

        transform.SetPositionAndRotation(InitialPosition, InitialRotation);
        _inputMovement = Vector3.zero;
        _yawInput = 0f;
        LastTelemetry = default;
    }

    /// <summary>
    /// Configures database ID and Rigidbody reference from setup/editor scripts.
    /// </summary>
    public void ConfigureId(string objectId, Rigidbody rb, bool autoLoad = true)
    {
        _objectId = objectId;
        _objectRigibody = rb != null ? rb : GetComponent<Rigidbody>();
        _autoLoadFromDatabase = autoLoad;
        if (autoLoad)
        {
            ApplyFromDatabase();
        }
    }

    [ContextMenu("Apply From Database")]
    public void ApplyFromDatabase()
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            SimulateObjectDatabase.LoadDatabase();
        }
#endif
        if (_objectRigibody == null)
        {
            _objectRigibody = GetComponent<Rigidbody>();
        }

        string lookupId = string.IsNullOrEmpty(_objectId) ? GetType().Name : _objectId;

        if (!SimulateObjectDatabase.TryGetData(lookupId, out SimulateObjectData data))
        {
            Debug.LogWarning($"[{name}] Không tìm thấy id '{lookupId}' trong SimulateObjectDatabase.json", this);
            return;
        }

        _objectCoefficient = data.objectCoefficient;
        _objectForce = data.objectForce;
        _moveForce = data.moveForce;
        _crossSelectionArea = data.crossSelectionArea;
        _areaTop = data.areaTop > 0f ? data.areaTop : data.crossSelectionArea;
        _areaFront = data.areaFront > 0f ? data.areaFront : data.crossSelectionArea;
        _areaRight = data.areaRight > 0f ? data.areaRight : data.crossSelectionArea;
        _centerOfPressureOffsetY = data.centerOfPressureOffsetY;

        if (_objectRigibody != null && data.mass > 0f)
        {
            _objectRigibody.mass = data.mass;
        }
    }

    /// <summary>
    /// Reads player input only when controllable, prioritizing Gamepad when connected with Keyboard fallback.
    /// </summary>
    protected void ObjectControl()
    {
        if (!IsControllable)
        {
            _inputMovement = Vector3.zero;
            _yawInput = 0f;
            ActiveInputDevice = "Passive";
            return;
        }

        Gamepad gamepad = Gamepad.current;
        if (gamepad != null)
        {
            Vector2 leftStick = gamepad.leftStick.ReadValue();
            if (leftStick.magnitude < 0.12f) leftStick = Vector2.zero;

            float rightStickX = gamepad.rightStick.x.ReadValue();
            if (Mathf.Abs(rightStickX) < 0.12f) rightStickX = 0f;

            float vertical = gamepad.rightTrigger.ReadValue() - gamepad.leftTrigger.ReadValue();
            if (Mathf.Abs(vertical) < 0.08f) vertical = 0f;

            Vector3 horiz = new Vector3(leftStick.x, 0f, leftStick.y);
            if (horiz.sqrMagnitude > 1f) horiz.Normalize();

            _inputMovement = new Vector3(horiz.x, Mathf.Clamp(vertical, -1f, 1f), horiz.z);
            _yawInput = Mathf.Clamp(rightStickX, -1f, 1f);
            ActiveInputDevice = "Gamepad";
            return;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            float x = 0f;
            float y = 0f;
            float z = 0f;
            float yaw = 0f;

            if (keyboard.wKey.isPressed) z += 1f;
            if (keyboard.sKey.isPressed) z -= 1f;
            if (keyboard.aKey.isPressed) x -= 1f;
            if (keyboard.dKey.isPressed) x += 1f;

            if (keyboard.spaceKey.isPressed) y += 1f;
            if (keyboard.ctrlKey.isPressed || keyboard.cKey.isPressed) y -= 1f;

            if (keyboard.qKey.isPressed) yaw -= 1f;
            if (keyboard.eKey.isPressed) yaw += 1f;

            Vector3 horiz = new Vector3(x, 0f, z);
            if (horiz.sqrMagnitude > 1f) horiz.Normalize();

            _inputMovement = new Vector3(horiz.x, y, horiz.z);
            _yawInput = yaw;
            ActiveInputDevice = "Keyboard";
            return;
        }

        _inputMovement = Vector3.zero;
        _yawInput = 0f;
        ActiveInputDevice = "None";
    }
}

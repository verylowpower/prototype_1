using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Smooth chase camera and preset observation viewpoints for inspecting micro-scale drone flight and urban wind zones.
/// </summary>
public class DroneFollowCamera : MonoBehaviour
{
    public enum CameraMode
    {
        ChaseDrone,
        VenturiCanyon,
        WakeZone,
        CityOverview
    }

    [Header("Target & Chase Settings")]
    [SerializeField] private Transform _target;
    [SerializeField] private CameraMode _mode = CameraMode.ChaseDrone;
    [SerializeField] private float _distance = 3.2f;
    [SerializeField] private float _minDistance = 1.2f;
    [SerializeField] private float _maxDistance = 30f;
    [SerializeField] private float _heightOffset = 1.0f;
    [SerializeField] private float _positionSmoothTime = 0.12f;
    [SerializeField] private float _rotationLerpSpeed = 8f;

    [Header("Orbit Control")]
    [SerializeField] private float _orbitSensitivity = 0.25f;
    [SerializeField] private float _minOrbitPitch = -15f;
    [SerializeField] private float _maxOrbitPitch = 65f;

    [Header("Fixed Observation Viewpoints")]
    [SerializeField] private Vector3 _canyonAnchorPos = new Vector3(-660f, 18f, 550f);
    [SerializeField] private Vector3 _canyonLookAt = new Vector3(-660f, 4f, 605f);
    [SerializeField] private Vector3 _wakeAnchorPos = new Vector3(-378f, 16f, 835f);
    [SerializeField] private Vector3 _wakeLookAt = new Vector3(-400f, 4f, 805f);
    [SerializeField] private Vector3 _overviewAnchorPos = new Vector3(-560f, 240f, 180f);
    [SerializeField] private Vector3 _overviewLookAt = new Vector3(-620f, 20f, 620f);

    private Vector3 _velocity;
    private float _orbitYawOffset;
    private float _orbitPitch = 16f;

    public CameraMode Mode => _mode;

    public void SetTarget(Transform target)
    {
        _target = target;
    }

    public void SetCameraMode(CameraMode mode)
    {
        _mode = mode;
        _velocity = Vector3.zero;
    }

    private void Awake()
    {
        if (_target == null)
        {
            Drone drone = FindAnyObjectByType<Drone>();
            if (drone != null)
            {
                _target = drone.transform;
            }
        }
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame) SetCameraMode(CameraMode.ChaseDrone);
            else if (kb.digit2Key.wasPressedThisFrame) SetCameraMode(CameraMode.VenturiCanyon);
            else if (kb.digit3Key.wasPressedThisFrame) SetCameraMode(CameraMode.WakeZone);
            else if (kb.digit4Key.wasPressedThisFrame) SetCameraMode(CameraMode.CityOverview);
        }

        if (_mode == CameraMode.ChaseDrone)
        {
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    _orbitYawOffset += delta.x * _orbitSensitivity;
                    _orbitPitch = Mathf.Clamp(_orbitPitch - delta.y * _orbitSensitivity, _minOrbitPitch, _maxOrbitPitch);
                }

                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    _distance = Mathf.Clamp(_distance - scrollY * 0.015f, _minDistance, _maxDistance);
                }
            }
        }
    }

    private void LateUpdate()
    {
        switch (_mode)
        {
            case CameraMode.ChaseDrone:
                UpdateChaseCamera();
                break;
            case CameraMode.VenturiCanyon:
                MoveToStaticAnchor(_canyonAnchorPos, _canyonLookAt);
                break;
            case CameraMode.WakeZone:
                MoveToStaticAnchor(_wakeAnchorPos, _wakeLookAt);
                break;
            case CameraMode.CityOverview:
                MoveToStaticAnchor(_overviewAnchorPos, _overviewLookAt);
                break;
        }
    }

    private void UpdateChaseCamera()
    {
        if (_target == null) return;

        float baseYaw = _target.eulerAngles.y + _orbitYawOffset;
        Quaternion orbitRot = Quaternion.Euler(_orbitPitch, baseYaw, 0f);
        Vector3 desiredPos = _target.position + Vector3.up * _heightOffset - (orbitRot * Vector3.forward) * _distance;

        desiredPos.y = Mathf.Max(desiredPos.y, 1.0f);

        transform.position = Vector3.SmoothDamp(transform.position, desiredPos, ref _velocity, _positionSmoothTime);
        Vector3 lookTarget = _target.position + Vector3.up * 0.2f;
        Quaternion desiredRot = Quaternion.LookRotation(lookTarget - transform.position, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, _rotationLerpSpeed * Time.deltaTime);
    }

    private void MoveToStaticAnchor(Vector3 anchorPos, Vector3 lookAt)
    {
        transform.position = Vector3.SmoothDamp(transform.position, anchorPos, ref _velocity, _positionSmoothTime * 1.5f);
        Quaternion desiredRot = Quaternion.LookRotation(lookAt - transform.position, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, _rotationLerpSpeed * Time.deltaTime);
    }
}

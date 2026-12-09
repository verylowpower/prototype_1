using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Trigger volume that amplifies local wind speed (e.g. Venturi street canyons or gust corridors).
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class WindZoneMultiplier : MonoBehaviour
{
    public static readonly List<WindZoneMultiplier> ActiveZones = new List<WindZoneMultiplier>();

    [SerializeField] private string _zoneName = "Venturi Corridor";
    [SerializeField] private float _windMultiplier = 2.0f;
    [SerializeField] private float _turbulenceBoost = 0.1f;

    private BoxCollider _boxCollider;

    public string ZoneName => _zoneName;
    public float WindMultiplier => _windMultiplier;
    public float TurbulenceBoost => _turbulenceBoost;

    private void Awake()
    {
        CacheCollider();
    }

    private void OnEnable()
    {
        CacheCollider();
        if (!ActiveZones.Contains(this))
        {
            ActiveZones.Add(this);
        }
    }

    private void OnDisable()
    {
        ActiveZones.Remove(this);
    }

    /// <summary>
    /// Configures the trigger zone parameters programmatically.
    /// </summary>
    public void Configure(string zoneName, float windMultiplier, float turbulenceBoost)
    {
        _zoneName = zoneName;
        _windMultiplier = Mathf.Max(1f, windMultiplier);
        _turbulenceBoost = Mathf.Max(0f, turbulenceBoost);
        CacheCollider();
    }

    private void CacheCollider()
    {
        if (_boxCollider == null)
        {
            _boxCollider = GetComponent<BoxCollider>();
        }
        if (_boxCollider != null)
        {
            _boxCollider.isTrigger = true;
        }
    }

    /// <summary>
    /// Zero-allocation point-in-box check supporting rotated transforms.
    /// </summary>
    public bool ContainsPoint(Vector3 worldPos)
    {
        if (_boxCollider == null) return false;

        Vector3 localPoint = transform.InverseTransformPoint(worldPos) - _boxCollider.center;
        Vector3 halfSize = _boxCollider.size * 0.5f;

        return Mathf.Abs(localPoint.x) <= halfSize.x
            && Mathf.Abs(localPoint.y) <= halfSize.y
            && Mathf.Abs(localPoint.z) <= halfSize.z;
    }

    /// <summary>
    /// Returns the strongest wind multiplier among all active trigger zones containing worldPos.
    /// </summary>
    public static float GetMultiplierAt(Vector3 worldPos, out string zoneName, out float turbulenceBoost)
    {
        float bestMultiplier = 1f;
        zoneName = string.Empty;
        turbulenceBoost = 0f;

        for (int i = ActiveZones.Count - 1; i >= 0; i--)
        {
            WindZoneMultiplier zone = ActiveZones[i];
            if (zone == null)
            {
                ActiveZones.RemoveAt(i);
                continue;
            }

            if (!zone.isActiveAndEnabled) continue;
            if (!zone.ContainsPoint(worldPos)) continue;

            if (zone._windMultiplier > bestMultiplier)
            {
                bestMultiplier = zone._windMultiplier;
                zoneName = zone._zoneName;
                turbulenceBoost = zone._turbulenceBoost;
            }
        }

        return bestMultiplier;
    }

    private void OnDrawGizmos()
    {
        BoxCollider col = _boxCollider != null ? _boxCollider : GetComponent<BoxCollider>();
        if (col == null) return;

        Matrix4x4 prevMatrix = Gizmos.matrix;
        Gizmos.matrix = transform.localToWorldMatrix;

        Gizmos.color = new Color(0.15f, 0.85f, 1f, 0.12f);
        Gizmos.DrawCube(col.center, col.size);

        Gizmos.color = new Color(0.15f, 0.85f, 1f, 0.7f);
        Gizmos.DrawWireCube(col.center, col.size);

        Gizmos.matrix = prevMatrix;
    }
}

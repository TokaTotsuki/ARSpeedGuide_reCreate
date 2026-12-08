using System.Collections.Generic;
using Google.XR.ARCoreExtensions;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.ARSubsystems;

/// <summary>
/// ARCore Streetscape Geometry（建物・地形の3Dメッシュ）を「深度のみ書き込む」マテリアルで描画し、
/// ガイドUFO・ランドマークUFOが建物の裏に自然に隠れるようにする（オクルージョン）。
/// 非対応端末や Geospatial 未トラッキング時はジオメトリが届かないため何も起きない（警告UIも出さない）。
/// </summary>
public class StreetscapeOcclusionRenderer : MonoBehaviour
{
    [Tooltip("未設定の場合はシーンから自動検索する")]
    public ARStreetscapeGeometryManager geometryManager;

    [Tooltip("深度のみ書き込むマテリアル（ARSpeedGuide/DepthMaskOnly）")]
    public Material occluderMaterial;

    [Header("対象")]
    public bool includeBuildings = true;
    public bool includeTerrain   = true;

    private readonly Dictionary<TrackableId, GameObject> _objects = new Dictionary<TrackableId, GameObject>();
    private Transform _parent;
    private bool _subscribed = false;

    void Start()
    {
        TrySubscribe();
    }

    void OnEnable()
    {
        TrySubscribe();
    }

    void OnDisable()
    {
        if (_subscribed && geometryManager != null)
            geometryManager.StreetscapeGeometriesChanged -= OnGeometriesChanged;
        _subscribed = false;
    }

    void OnDestroy()
    {
        foreach (var kv in _objects)
            if (kv.Value != null) Destroy(kv.Value);
        _objects.Clear();
    }

    private void TrySubscribe()
    {
        if (_subscribed) return;

        if (geometryManager == null) geometryManager = FindObjectOfType<ARStreetscapeGeometryManager>();
        if (geometryManager == null) return;

        if (occluderMaterial == null)
        {
            Shader sh = Shader.Find("ARSpeedGuide/DepthMaskOnly");
            if (sh != null) occluderMaterial = new Material(sh);
        }

        var origin = FindObjectOfType<XROrigin>();
        _parent = origin != null && origin.TrackablesParent != null ? origin.TrackablesParent : null;

        geometryManager.StreetscapeGeometriesChanged += OnGeometriesChanged;
        _subscribed = true;
    }

    private bool IsTarget(ARStreetscapeGeometry g)
    {
        if (g.streetscapeGeometryType == StreetscapeGeometryType.Building) return includeBuildings;
        if (g.streetscapeGeometryType == StreetscapeGeometryType.Terrain)  return includeTerrain;
        return false;
    }

    private void OnGeometriesChanged(ARStreetscapeGeometriesChangedEventArgs args)
    {
        if (occluderMaterial == null) return;

        foreach (var g in args.Added)   UpsertGeometry(g);
        foreach (var g in args.Updated) UpsertGeometry(g);
        foreach (var g in args.Removed) RemoveGeometry(g);
    }

    private void UpsertGeometry(ARStreetscapeGeometry g)
    {
        if (g == null || !IsTarget(g)) return;

        bool tracking = g.trackingState == TrackingState.Tracking;

        if (!_objects.TryGetValue(g.trackableId, out var go) || go == null)
        {
            if (!tracking || g.mesh == null) return;

            go = new GameObject($"StreetscapeOccluder_{g.streetscapeGeometryType}_{g.trackableId}");
            go.layer = gameObject.layer;
            if (_parent != null) go.transform.SetParent(_parent, false);

            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = occluderMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mf.sharedMesh = g.mesh;

            _objects[g.trackableId] = go;
        }
        else
        {
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && tracking && g.mesh != null && mf.sharedMesh != g.mesh)
                mf.sharedMesh = g.mesh;
        }

        var r = go.GetComponent<MeshRenderer>();
        if (r != null) r.enabled = tracking;

        if (_parent != null)
        {
            go.transform.localPosition = g.pose.position;
            go.transform.localRotation = g.pose.rotation;
        }
        else
        {
            go.transform.SetPositionAndRotation(g.pose.position, g.pose.rotation);
        }
    }

    private void RemoveGeometry(ARStreetscapeGeometry g)
    {
        if (g == null) return;
        if (_objects.TryGetValue(g.trackableId, out var go))
        {
            if (go != null) Destroy(go);
            _objects.Remove(g.trackableId);
        }
    }
}

#if ARCORE_EXTENSIONS_ENABLED
using System.Collections.Generic;
using Google.XR.ARCoreExtensions;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.ARSubsystems;

/// <summary>
/// ARCore Streetscape Geometry（建物・地形の3Dメッシュ）を「深度のみ書き込む」マテリアルで描画し、
/// ガイドUFO・ランドマークUFO・光の柱が建物の裏に自然に隠れるようにする（オクルージョン）。
/// 非対応端末や Geospatial 未トラッキング時はジオメトリが届かないため何も起きない（警告UIも出さない）。
/// </summary>
public class StreetscapeOcclusionRenderer : MonoBehaviour
{
    [Tooltip("未設定の場合はシーンから自動検索する")]
    public ARStreetscapeGeometryManager geometryManager;

    [Tooltip("VPS精度ゲート用（未設定の場合は自動検索）")]
    public AREarthManager earthManager;

    [Tooltip("深度のみ書き込むマテリアル（ARSpeedGuide/DepthMaskOnly）")]
    public Material occluderMaterial;

    [Header("対象")]
    [Tooltip("Streetscape Geometry によるオクルージョンを有効にする（誤遮蔽が出る場合はOFFで切り分け可）")]
    public bool enableOcclusion  = true;
    public bool includeBuildings = true;
    [Tooltip("地形メッシュはVPS高さ誤差で歩道上に張り出しやすいため既定OFF")]
    public bool includeTerrain   = false;

    [Header("VPS精度ゲート（ズレ抑制）")]
    [Tooltip("水平誤差(m)がこの値以下のときのみ建物オクルージョンを有効化（0以下で無制限）")]
    public float maxHorizontalAccuracy = 15.0f;
    [Tooltip("方位誤差(度)がこの値以下のときのみ建物オクルージョンを有効化（0以下で無制限）")]
    public float maxYawAccuracy = 20.0f;

    private readonly Dictionary<TrackableId, GameObject> _objects = new Dictionary<TrackableId, GameObject>();
    private Transform _parent;
    private bool _subscribed = false;
    private bool _vpsGood    = true;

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

    void Update()
    {
        bool vpsGood = CheckVpsAccuracy();
        if (vpsGood != _vpsGood)
        {
            _vpsGood = vpsGood;
            foreach (var kv in _objects)
            {
                if (kv.Value == null) continue;
                var mr = kv.Value.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = enableOcclusion && _vpsGood;
            }
        }
    }

    private bool CheckVpsAccuracy()
    {
        if (!enableOcclusion) return false;
        if (earthManager == null) earthManager = FindObjectOfType<AREarthManager>();
        if (earthManager == null) return true;
        if (earthManager.EarthTrackingState != TrackingState.Tracking) return false;

        var pose = earthManager.CameraGeospatialPose;
        if (maxHorizontalAccuracy > 0f && pose.HorizontalAccuracy > maxHorizontalAccuracy) return false;
        if (maxYawAccuracy > 0f && pose.OrientationYawAccuracy > maxYawAccuracy) return false;
        return true;
    }

    private void TrySubscribe()
    {
        if (_subscribed) return;

        if (geometryManager == null) geometryManager = FindObjectOfType<ARStreetscapeGeometryManager>();
        if (geometryManager == null) return;
        if (earthManager == null) earthManager = FindObjectOfType<AREarthManager>();

        if (occluderMaterial == null)
        {
            Shader sh = Shader.Find("ARSpeedGuide/DepthMaskOnly");
            if (sh != null) occluderMaterial = new Material(sh);
        }

        // ARGeospatialAnchor と同一の座標系（TrackablesParent）を使用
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
        if (g == null || !enableOcclusion || !IsTarget(g))
        {
            RemoveGeometry(g);
            return;
        }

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
        if (r != null) r.enabled = tracking && _vpsGood;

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

#endif

#if ARCORE_EXTENSIONS_ENABLED
#if UNITY_EDITOR
using Google.XR.ARCoreExtensions;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

/// <summary>
/// 演出改善（ランドマークUFO＋光の柱 / 光の尾 / オクルージョン）のアセット・シーン設定を一括実行するエディタユーティリティ。
/// Tools > Setup Landmark UFO &amp; Effects で実行する。
/// </summary>
public static class LandmarkUFOSetupUtility
{
    private const string MatFolder        = "Assets/Materials";
    private const string TrailMatPath     = "Assets/Materials/UFO_Trail.mat";
    private const string DepthMaskMatPath = "Assets/Materials/StreetscapeDepthMask.mat";
    private const string BeaconMatPath    = "Assets/Materials/CatTower/CatTower_BeaconPillar.mat";
    private const string GuidePrefabPath  = "Assets/Prefabs/UFO_Guide.prefab";
    private const string LandmarkPrefabPath = "Assets/Prefabs/LandmarkUFO.prefab";
    private const string FbxPath          = "Assets/Models/UFO/UFO_Low_Poly.fbx";

    /// <summary>DestinationScale（1.0で実寸：UFO幅約6m、光柱高さ35m・幅3m）。</summary>
    private const float AssumedDestinationScale = 1.0f;
    private const float LandmarkAltitude        = 35.0f;
    private const float PillarWidthMeters       = 3.0f;

    [MenuItem("Tools/Setup Landmark UFO & Effects")]
    public static void SetupAll()
    {
        EnsureFolders();

        Material trailMat     = CreateOrUpdateTrailMaterial();
        Material depthMaskMat = CreateOrUpdateDepthMaskMaterial();

        SetupGuideTrail(trailMat);
        GameObject landmark = CreateLandmarkPrefab();
        SetupScene(landmark, depthMaskMat);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[LandmarkUFOSetup] ランドマークUFO・光の尾・オクルージョン設定が完了しました。シーンを保存してください。");
    }

    private static void EnsureFolders()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Materials")) AssetDatabase.CreateFolder("Assets", "Materials");
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs"))   AssetDatabase.CreateFolder("Assets", "Prefabs");
    }

    // ─────────────────────────────────────────────
    // マテリアル
    // ─────────────────────────────────────────────

    private static Material CreateOrUpdateTrailMaterial()
    {
        // アクティブなレンダーパイプラインに応じてシェーダーを選択（Built-in RP に URP シェーダーを入れるとピンク化するため厳密に分岐）
        bool isSRP = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
        Shader sh = isSRP
            ? (Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default"))
            : (Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default"));

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(TrailMatPath);
        if (mat == null)
        {
            mat = new Material(sh);
            AssetDatabase.CreateAsset(mat, TrailMatPath);
        }
        else
        {
            mat.shader = sh;
        }

        if (isSRP && sh.name.Contains("Universal"))
        {
            mat.SetFloat("_Surface", 1f);      // Transparent
            mat.SetFloat("_Blend", 2f);        // Additive
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3000;
            mat.SetOverrideTag("RenderType", "Transparent");
        }
        if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", Color.white);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Color"))     mat.SetColor("_Color", Color.white);

        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material CreateOrUpdateDepthMaskMaterial()
    {
        Shader sh = Shader.Find("ARSpeedGuide/DepthMaskOnly");
        if (sh == null)
        {
            Debug.LogError("[LandmarkUFOSetup] ARSpeedGuide/DepthMaskOnly シェーダーが見つかりません。");
            return null;
        }

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(DepthMaskMatPath);
        if (mat == null)
        {
            mat = new Material(sh);
            AssetDatabase.CreateAsset(mat, DepthMaskMatPath);
        }
        else
        {
            mat.shader = sh;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // ─────────────────────────────────────────────
    // UFO_Guide: TrailRenderer 子オブジェクト追加
    // ─────────────────────────────────────────────

    private static void SetupGuideTrail(Material trailMat)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(GuidePrefabPath) == null)
        {
            Debug.LogWarning("[LandmarkUFOSetup] UFO_Guide.prefab が見つかりません。先に Tools > Setup UFO Guide Character を実行してください。");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(GuidePrefabPath);
        try
        {
            var ctrl = root.GetComponent<UFOFloatController>();
            if (ctrl == null) ctrl = root.AddComponent<UFOFloatController>();

            Transform trailTr = root.transform.Find("UFO_Trail");
            TrailRenderer trail;
            if (trailTr == null)
            {
                var go = new GameObject("UFO_Trail");
                go.transform.SetParent(root.transform, false);
                // UFO下面あたり（ローカル）から尾を引く
                go.transform.localPosition = new Vector3(0f, 0f, 0f);
                trail = go.AddComponent<TrailRenderer>();
            }
            else
            {
                trail = trailTr.GetComponent<TrailRenderer>() ?? trailTr.gameObject.AddComponent<TrailRenderer>();
            }

            trail.time              = 1.2f;
            trail.minVertexDistance = 0.05f;
            trail.startWidth        = 0.08f;
            trail.endWidth          = 0f;
            trail.alignment         = LineAlignment.View;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows    = false;
            trail.sharedMaterial    = trailMat;

            // Color Gradient：青白(#88CCFF) → 透明
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.533f, 0.8f, 1f), 0f), new GradientColorKey(new Color(0.533f, 0.8f, 1f), 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = grad;

            ctrl.trailRenderer     = trail;
            ctrl.trailTime         = 1.2f;
            ctrl.maxSpeedForTrail  = 2.0f;
            ctrl.trailMaxAlpha     = 0.9f;
            ctrl.trailMinWidth     = 0.08f;
            ctrl.trailMaxWidth     = 0.45f;
            ctrl.waitSpinMax       = 120f;
            ctrl.waitSpinPeriod    = 3.0f;

            PrefabUtility.SaveAsPrefabAsset(root, GuidePrefabPath);
            Debug.Log("[LandmarkUFOSetup] UFO_Guide.prefab に TrailRenderer を追加しました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ─────────────────────────────────────────────
    // LandmarkUFO.prefab
    // ─────────────────────────────────────────────

    private static GameObject CreateLandmarkPrefab()
    {
        Material emitMat   = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/UFO/Materials/UFO_Emit.mat");
        Material silverMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/UFO/Materials/UFO_Silver.mat");
        Material domeMat   = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/UFO/Materials/UFO_Dome.mat");
        Material beaconMat = AssetDatabase.LoadAssetAtPath<Material>(BeaconMatPath);

        if (emitMat == null || silverMat == null || domeMat == null)
        {
            Debug.LogWarning("[LandmarkUFOSetup] UFOマテリアルが見つかりません。先に Tools > Setup UFO Guide Character を実行してください。");
        }

        GameObject root = new GameObject("LandmarkUFO");

        // ルートは地面原点（y=0）。UFO本体は子オブジェクト UFO_Float で上空35mに配置する。
        // （ルートを地面原点にすることで、遠方投影の方向・接地位置が従来と完全一致する）
        GameObject floatGo = new GameObject("UFO_Float");
        floatGo.transform.SetParent(root.transform, false);
        floatGo.transform.localPosition = new Vector3(0f, LandmarkAltitude, 0f);
        var ctrl = floatGo.AddComponent<UFOFloatController>();
        ctrl.hoverHeight    = 0f;
        ctrl.floatAmplitude = 0.4f;
        ctrl.floatPeriod    = 3.0f;
        ctrl.spinSpeed      = 20f;
        ctrl.emitMatIndex   = 0;

        // UFO_Body（Scale 3）
        GameObject body;
        GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (fbx != null)
        {
            body = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            body.name = "UFO_Body";
            body.transform.SetParent(floatGo.transform, false);
            foreach (var anim in body.GetComponentsInChildren<Animator>()) Object.DestroyImmediate(anim);
            foreach (var r in body.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = (i == 0) ? emitMat : silverMat;
                r.sharedMaterials = mats;
            }
        }
        else
        {
            body = new GameObject("UFO_Body");
            body.transform.SetParent(floatGo.transform, false);
            CreatePart(PrimitiveType.Sphere,   "UFOCoreLight",    body.transform, new Vector3(0f, -0.06f, 0f), new Vector3(0.7f, 0.22f, 0.7f),  emitMat);
            CreatePart(PrimitiveType.Cylinder, "SaucerMainDisc",  body.transform, Vector3.zero,                new Vector3(2.0f, 0.08f, 2.0f),  silverMat);
            CreatePart(PrimitiveType.Sphere,   "SaucerSlopeBody", body.transform, new Vector3(0f, 0.04f, 0f),  new Vector3(1.5f, 0.32f, 1.5f),  silverMat);
            CreatePart(PrimitiveType.Sphere,   "CockpitDome",     body.transform, new Vector3(0f, 0.16f, 0f),  new Vector3(0.85f, 0.55f, 0.85f), domeMat);
            CreatePart(PrimitiveType.Cylinder, "RimLightRing",    body.transform, Vector3.zero,                new Vector3(2.04f, 0.03f, 2.04f), emitMat);
        }
        body.transform.localScale = Vector3.one * 3f;

        // BeaconLight（Point Light：上空35mのUFO位置）
        GameObject lightGo = new GameObject("BeaconLight");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, LandmarkAltitude, 0f);
        Light ptLight = lightGo.AddComponent<Light>();
        ptLight.type      = LightType.Point;
        ptLight.color     = new Color(0.533f, 0.8f, 1.0f); // #88CCFF
        ptLight.range     = 30f;
        ptLight.intensity = 3f;
        ptLight.shadows   = LightShadows.None;

        // BeaconPillar（ARBeaconPillar.shader／ZTest Always で遮蔽物越しに常時表示）
        // 地面(y=0)から上空35mのUFOまで真っ直ぐ伸びる（高さ35m・幅3m）
        GameObject pillar = CreatePart(PrimitiveType.Cylinder, "BeaconPillar", root.transform,
            new Vector3(0f, LandmarkAltitude * 0.5f, 0f),
            new Vector3(PillarWidthMeters, LandmarkAltitude * 0.5f, PillarWidthMeters),
            beaconMat);

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, LandmarkPrefabPath);
        Object.DestroyImmediate(root);
        Debug.Log("[LandmarkUFOSetup] LandmarkUFO.prefab を作成しました。");
        return saved;
    }

    private static GameObject CreatePart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale    = localScale;

        Collider col = go.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);

        Renderer r = go.GetComponent<Renderer>();
        if (r != null)
        {
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        return go;
    }

    // ─────────────────────────────────────────────
    // シーン設定
    // ─────────────────────────────────────────────

    private static void SetupScene(GameObject landmarkPrefab, Material depthMaskMat)
    {
        var nav = Object.FindObjectOfType<ARNavigationManager_snap>();
        if (nav != null && landmarkPrefab != null)
        {
            Undo.RecordObject(nav, "Assign LandmarkUFO");
            nav.DestinationPrefab = landmarkPrefab;
            nav.DestinationScale  = AssumedDestinationScale;
            nav.LandmarkAltitude  = LandmarkAltitude;
            EditorUtility.SetDirty(nav);
        }
        else if (nav == null)
        {
            Debug.LogWarning("[LandmarkUFOSetup] ARNavigationManager_snap がシーンにありません。シーンを開いてから再実行してください。");
        }

        // AROcclusionManager：屋外での深度ノイズによる誤遮蔽を抑えるため Fastest を設定
        var occlusion = Object.FindObjectOfType<AROcclusionManager>();
        if (occlusion != null)
        {
            Undo.RecordObject(occlusion, "Occlusion Depth Mode");
            occlusion.requestedEnvironmentDepthMode = UnityEngine.XR.ARSubsystems.EnvironmentDepthMode.Fastest;
            EditorUtility.SetDirty(occlusion);
        }
        else
        {
            Debug.LogWarning("[LandmarkUFOSetup] AROcclusionManager がシーンにありません（AR Camera に追加してください）。");
        }

        // ARStreetscapeGeometryManager + 深度マスク描画コンポーネントを XR Origin に追加
        var origin = Object.FindObjectOfType<XROrigin>();
        if (origin == null)
        {
            Debug.LogWarning("[LandmarkUFOSetup] XR Origin がシーンにありません。");
            return;
        }

        var geoMgr = origin.GetComponent<ARStreetscapeGeometryManager>();
        if (geoMgr == null) geoMgr = Undo.AddComponent<ARStreetscapeGeometryManager>(origin.gameObject);

        var occluder = origin.GetComponent<StreetscapeOcclusionRenderer>();
        if (occluder == null) occluder = Undo.AddComponent<StreetscapeOcclusionRenderer>(origin.gameObject);
        occluder.geometryManager  = geoMgr;
        occluder.occluderMaterial = depthMaskMat;
        occluder.includeBuildings = true;
        occluder.includeTerrain   = false; // 地形メッシュの張り出しによる誤遮蔽を防止
        EditorUtility.SetDirty(occluder);

        // ARCoreExtensionsConfig の StreetscapeGeometryMode を Enabled に確認
        var config = AssetDatabase.LoadAssetAtPath<ARCoreExtensionsConfig>("Assets/Scripts/ARCoreExtensionsConfig.asset");
        if (config != null && config.StreetscapeGeometryMode != StreetscapeGeometryMode.Enabled)
        {
            config.StreetscapeGeometryMode = StreetscapeGeometryMode.Enabled;
            EditorUtility.SetDirty(config);
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(origin.gameObject.scene);
    }
}
#endif

#endif

#if ARCORE_EXTENSIONS_ENABLED
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class UFOWarpGateSetupUtility
{
    [MenuItem("Tools/Setup UFO Guide & WarpGate (All-in-One)")]
    public static void SetupAll()
    {
        SetupUFOGuide();
        SetupWarpGate();
    }

    [MenuItem("Tools/Setup UFO Guide Character")]
    public static void SetupUFOGuide()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Models"))
            AssetDatabase.CreateFolder("Assets", "Models");
        if (!AssetDatabase.IsValidFolder("Assets/Models/UFO"))
            AssetDatabase.CreateFolder("Assets/Models", "UFO");
        if (!AssetDatabase.IsValidFolder("Assets/Models/UFO/Materials"))
            AssetDatabase.CreateFolder("Assets/Models/UFO", "Materials");
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs"))
            AssetDatabase.CreateFolder("Assets", "Prefabs");

        // 1. マテリアル作成（Built-in / URP 自動判別、ピンク化防止）
        Material emitMat   = CreateOrUpdateUFOMaterial("Assets/Models/UFO/Materials/UFO_Emit.mat",
            new Color(0.3f, 0.8f, 1.0f, 1.0f), metallic: 0.4f, smoothness: 0.8f,
            enableEmission: true, emissionColor: new Color(0.3f, 0.8f, 1.0f) * 1.5f);
        Material silverMat = CreateOrUpdateUFOMaterial("Assets/Models/UFO/Materials/UFO_Silver.mat",
            new Color(0.82f, 0.85f, 0.90f, 1.0f), metallic: 0.8f, smoothness: 0.6f,
            enableEmission: false, emissionColor: Color.black);
        Material domeMat   = CreateOrUpdateUFOMaterial("Assets/Models/UFO/Materials/UFO_Dome.mat",
            new Color(0.15f, 0.35f, 0.55f, 1.0f), metallic: 0.2f, smoothness: 0.9f,
            enableEmission: false, emissionColor: Color.black);

        // 2. UFO_Low_Poly.fbx が配置されていればインポート設定を適用して使用、なければ内蔵ローポリUFOを生成
        string fbxPath = "Assets/Models/UFO/UFO_Low_Poly.fbx";
        ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        GameObject root;

        if (importer != null)
        {
            importer.globalScale          = 1.0f;
            importer.importCameras        = false;
            importer.importLights         = false;
            importer.generateSecondaryUV  = false;
            importer.animationType        = ModelImporterAnimationType.None;
            importer.SaveAndReimport();

            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            root = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
            root.name = "UFO_Guide";

            // Animator が付いていれば除去（UFOはボーン・Animator非使用）
            foreach (var anim in root.GetComponentsInChildren<Animator>())
                Object.DestroyImmediate(anim);

            // マテリアル割り当て（Slot 0 を発光用、それ以外をシルバーに）
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                if (mats.Length == 1)
                {
                    bool isLightPart = r.gameObject.name.ToLowerInvariant().Contains("light")
                                    || r.gameObject.name.ToLowerInvariant().Contains("emit")
                                    || r.gameObject.name.ToLowerInvariant().Contains("dome");
                    r.sharedMaterial = isLightPart ? emitMat : silverMat;
                }
                else if (mats.Length > 1)
                {
                    for (int i = 0; i < mats.Length; i++)
                        mats[i] = (i == 0) ? emitMat : silverMat;
                    r.sharedMaterials = mats;
                }
            }
            Debug.Log("[UFOSetup] Found Assets/Models/UFO/UFO_Low_Poly.fbx and configured ModelImporter & Materials.");
        }
        else
        {
            root = new GameObject("UFO_Guide");

            // 1番目に発光コアを配置（UFOFloatController が emitMatIndex=0 で取得できるようにする）
            CreatePart(PrimitiveType.Sphere, "UFOCoreLight", root.transform,
                new Vector3(0f, -0.06f, 0f), new Vector3(0.7f, 0.22f, 0.7f), emitMat);
            CreatePart(PrimitiveType.Cylinder, "SaucerMainDisc", root.transform,
                new Vector3(0f, 0f, 0f), new Vector3(2.0f, 0.08f, 2.0f), silverMat);
            CreatePart(PrimitiveType.Sphere, "SaucerSlopeBody", root.transform,
                new Vector3(0f, 0.04f, 0f), new Vector3(1.5f, 0.32f, 1.5f), silverMat);
            CreatePart(PrimitiveType.Sphere, "CockpitDome", root.transform,
                new Vector3(0f, 0.16f, 0f), new Vector3(0.85f, 0.55f, 0.85f), domeMat);
            CreatePart(PrimitiveType.Cylinder, "RimLightRing", root.transform,
                new Vector3(0f, 0f, 0f), new Vector3(2.04f, 0.03f, 2.04f), emitMat);

            Debug.Log("[UFOSetup] Generated built-in low-poly UFO hierarchy (drop UFO_Low_Poly.fbx into Assets/Models/UFO/ anytime to use the external FBX).");
        }

        // 3. UFOFloatController をアタッチ
        UFOFloatController floatCtrl = root.GetComponent<UFOFloatController>();
        if (floatCtrl == null)
            floatCtrl = root.AddComponent<UFOFloatController>();
        floatCtrl.hoverHeight    = 1.0f;
        floatCtrl.floatAmplitude = 0.15f;
        floatCtrl.floatPeriod    = 2.5f;
        floatCtrl.spinSpeed      = 45f;
        floatCtrl.emitMatIndex   = 0;
        floatCtrl.emitColor      = new Color(0.3f, 0.8f, 1f);
        floatCtrl.emitIntensity  = 1.5f;

        // 4. Prefab保存
        string prefabPath = "Assets/Prefabs/UFO_Guide.prefab";
        GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        // 5. シーンの ARNavigationManager_snap にアサイン
        ARNavigationManager_snap navManager = Object.FindObjectOfType<ARNavigationManager_snap>();
        if (navManager != null && savedPrefab != null)
        {
            Undo.RecordObject(navManager, "Assign UFO_Guide Prefab");
            navManager.AnchorPrefab   = savedPrefab;
            navManager.CharacterScale = 0.5f;
            EditorUtility.SetDirty(navManager);
            Debug.Log($"[UFOSetup] Assigned UFO_Guide.prefab to ARNavigationManager_snap.AnchorPrefab (CharacterScale={navManager.CharacterScale})!");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    [MenuItem("Tools/Setup WarpGate Destination")]
    public static void SetupWarpGate()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Materials"))
            AssetDatabase.CreateFolder("Assets", "Materials");
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs"))
            AssetDatabase.CreateFolder("Assets", "Prefabs");

        // 1. WarpGate.mat 作成
        Shader gateShader = Shader.Find("ARSpeedGuide/WarpGate");
        string gateMatPath = "Assets/Materials/WarpGate.mat";
        Material gateMat = AssetDatabase.LoadAssetAtPath<Material>(gateMatPath);
        if (gateMat == null)
        {
            gateMat = new Material(gateShader != null ? gateShader : Shader.Find("Sprites/Default"));
            AssetDatabase.CreateAsset(gateMat, gateMatPath);
        }
        else if (gateShader != null)
        {
            gateMat.shader = gateShader;
        }
        gateMat.SetColor("_Color",     new Color(0.3f, 0.8f, 1.0f, 1.0f));
        gateMat.SetColor("_Color2",    new Color(0.8f, 0.4f, 1.0f, 1.0f));
        gateMat.SetFloat("_Intensity", 2.0f);
        gateMat.SetFloat("_RingWidth", 0.08f);
        gateMat.SetFloat("_Speed",     1.0f);
        EditorUtility.SetDirty(gateMat);

        // 2. 光柱ビーコン用マテリアル取得（遠方視認性維持のため）
        Material beaconMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/CatTower/CatTower_BeaconPillar.mat");
        if (beaconMat == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials/CatTower"))
                AssetDatabase.CreateFolder("Assets/Materials", "CatTower");
            Shader beaconShader = Shader.Find("Custom/ARBeaconPillar") ?? Shader.Find("Sprites/Default");
            beaconMat = new Material(beaconShader);
            beaconMat.SetColor("_TintColor", new Color(0.2f, 0.85f, 1.0f, 0.85f));
            beaconMat.SetColor("_TopColor",  new Color(0.1f, 0.45f, 1.0f, 0.05f));
            beaconMat.renderQueue = 3500;
            AssetDatabase.CreateAsset(beaconMat, "Assets/Materials/CatTower/CatTower_BeaconPillar.mat");
        }

        // 3. WarpGate GameObject 構築（既存のランドマーク高さ10m設定・上空80m光柱ビーコンを維持）
        GameObject root = new GameObject("WarpGate");

        float gateHeight = 10.0f; // 現在のランドマーク高さ10m設定を維持
        float centerY    = gateHeight * 0.5f; // 5.0m（下端が地面 y=0m に接する）

        GameObject ring1 = CreatePart(PrimitiveType.Quad, "Ring_01", root.transform,
            new Vector3(0f, centerY, 0f), new Vector3(10f, 10f, 1f), gateMat);
        ring1.transform.localRotation = Quaternion.Euler(0f, 0f, 0f);

        GameObject ring2 = CreatePart(PrimitiveType.Quad, "Ring_02", root.transform,
            new Vector3(0f, centerY, 0f), new Vector3(9f, 9f, 1f), gateMat);
        ring2.transform.localRotation = Quaternion.Euler(0f, 60f, 0f);

        GameObject ring3 = CreatePart(PrimitiveType.Quad, "Ring_03", root.transform,
            new Vector3(0f, centerY, 0f), new Vector3(8f, 8f, 1f), gateMat);
        ring3.transform.localRotation = Quaternion.Euler(0f, 120f, 0f);

        // PointLight (Range: 8, Color: #88CCFF)
        GameObject lightGo = new GameObject("PointLight");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, centerY, 0f);
        Light ptLight = lightGo.AddComponent<Light>();
        ptLight.type      = LightType.Point;
        ptLight.range     = 8f;
        ptLight.intensity = 2f;
        ptLight.color     = new Color(0.533f, 0.8f, 1.0f, 1.0f); // #88CCFF
        ptLight.shadows   = LightShadows.None;

        // 遠方視認性用の光柱ビーコン（ZTest Always、高さ80m）と頂上オーブを併用
        float beaconHeight = 80f;
        CreatePart(PrimitiveType.Cylinder, "SkyBeaconPillar", root.transform,
            new Vector3(0f, gateHeight + beaconHeight * 0.5f, 0f),
            new Vector3(1.0f, beaconHeight * 0.5f, 1.0f),
            beaconMat);
        CreatePart(PrimitiveType.Sphere, "BeaconOrb", root.transform,
            new Vector3(0f, gateHeight + 0.3f, 0f),
            new Vector3(1.8f, 1.8f, 1.8f),
            beaconMat);

        // WarpGateController アタッチ
        WarpGateController gateCtrl = root.AddComponent<WarpGateController>();
        gateCtrl.rotateSpeed    = 30f;
        gateCtrl.floatAmplitude = 0.3f;
        gateCtrl.floatPeriod    = 3f;

        // 4. Prefab保存
        string prefabPath = "Assets/Prefabs/WarpGate.prefab";
        GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        // 5. シーンの ARNavigationManager_snap にアサイン
        ARNavigationManager_snap navManager = Object.FindObjectOfType<ARNavigationManager_snap>();
        if (navManager != null && savedPrefab != null)
        {
            Undo.RecordObject(navManager, "Assign WarpGate DestinationPrefab");
            navManager.DestinationPrefab = savedPrefab;
            navManager.DestinationScale  = 1.0f;
            // 現在の設定（地面深度オクルージョン防止の 0.5m オフセット）を維持
            EditorUtility.SetDirty(navManager);
            Debug.Log($"[WarpGateSetup] Assigned WarpGate.prefab to ARNavigationManager_snap.DestinationPrefab (Scale={navManager.DestinationScale}, ElevationOffset={navManager.DestinationElevationOffset})!");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    private static Material CreateOrUpdateUFOMaterial(string path, Color color, float metallic, float smoothness, bool enableEmission, Color emissionColor)
    {
        bool isSRP = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
        Shader shader = isSRP
            ? (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"))
            : (Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit"));

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
        }

        mat.color = color;
        if (mat.HasProperty("_BaseColor"))  mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Metallic"))   mat.SetFloat("_Metallic", metallic);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);

        if (enableEmission)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emissionColor);
        }

        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static GameObject CreatePart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale    = localScale;

        Collider col = go.GetComponent<Collider>();
        if (col != null)
            Object.DestroyImmediate(col);

        Renderer r = go.GetComponent<Renderer>();
        if (r != null && mat != null)
        {
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        return go;
    }
}
#endif

#endif

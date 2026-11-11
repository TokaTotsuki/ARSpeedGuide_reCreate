#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class CatSetupUtility
{
    [MenuItem("Tools/Setup Cat Character")]
    public static void SetupCat()
    {
        string fbxPath = "Assets/Models/Cat.fbx";
        ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError($"ModelImporter not found at {fbxPath}");
            return;
        }

        // 1. Rig settings (Generic)
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;

        // 2. Material extraction or Use Embedded Materials
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.SaveAndReimport();

        // Create and assign Cat_Material using the extracted Cat_Atlas.png texture
        string texPath = "Assets/Materials/Cat_Atlas.png";
        TextureImporter texImporter = AssetImporter.GetAtPath(texPath) as TextureImporter;
        if (texImporter != null)
        {
            texImporter.filterMode = FilterMode.Point; // パレットテクスチャなのでにじみを防ぐ
            texImporter.textureCompression = TextureImporterCompression.Uncompressed;
            texImporter.SaveAndReimport();
        }
        Texture2D catAtlasTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        Material catMat = CreateOrLoadMaterial("Assets/Materials/Cat_Material.mat", Color.white);
        if (catAtlasTex != null)
        {
            catMat.mainTexture = catAtlasTex;
            if (catMat.HasProperty("_BaseMap"))
                catMat.SetTexture("_BaseMap", catAtlasTex);
            EditorUtility.SetDirty(catMat);
        }

        // 3. Configure Animation Clips (Loop Time for Idle, Walk, Run)
        ModelImporterClipAnimation[] defaultClips = importer.defaultClipAnimations;
        if (defaultClips != null && defaultClips.Length > 0)
        {
            foreach (var clip in defaultClips)
            {
                if (clip.name.Contains("Idle") || clip.name.Contains("Walk") || clip.name.Contains("Run"))
                {
                    clip.loopTime = true;
                    clip.loopPose = true;
                }
            }
            importer.clipAnimations = defaultClips;
            importer.SaveAndReimport();
        }

        // Load all AnimationClips inside Cat.fbx
        Object[] allAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
        AnimationClip[] clips = allAssets.OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview__"))
            .ToArray();

        Debug.Log($"Found {clips.Length} clips in {fbxPath}: {string.Join(", ", clips.Select(c => c.name))}");

        AnimationClip idleClip = clips.FirstOrDefault(c => c.name.EndsWith("|Idle") || c.name == "Idle")
                              ?? clips.FirstOrDefault(c => c.name.Contains("Idle"));
        AnimationClip walkClip = clips.FirstOrDefault(c => c.name.EndsWith("|Walk") || c.name == "Walk")
                              ?? clips.FirstOrDefault(c => c.name.Contains("Walk"));

        if (idleClip == null || walkClip == null)
        {
            Debug.LogError($"Could not find Idle or Walk clip! Idle={idleClip}, Walk={walkClip}");
            return;
        }

        // 4. Create CatAnimator.controller
        string controllerPath = "Assets/Animations/CatAnimator.controller";
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath) != null)
        {
            AssetDatabase.DeleteAsset(controllerPath);
        }

        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        controller.AddParameter("IsWalking", AnimatorControllerParameterType.Bool);

        AnimatorStateMachine rootStateMachine = controller.layers[0].stateMachine;

        AnimatorState idleState = rootStateMachine.AddState("Idle");
        idleState.motion = idleClip;
        rootStateMachine.defaultState = idleState;

        AnimatorState walkState = rootStateMachine.AddState("Walk");
        walkState.motion = walkClip;

        // Idle -> Walk (IsWalking == true)
        AnimatorStateTransition toWalk = idleState.AddTransition(walkState);
        toWalk.AddCondition(AnimatorConditionMode.If, 0, "IsWalking");
        toWalk.hasExitTime = false;
        toWalk.duration = 0.2f;

        // Walk -> Idle (IsWalking == false)
        AnimatorStateTransition toIdle = walkState.AddTransition(idleState);
        toIdle.AddCondition(AnimatorConditionMode.IfNot, 0, "IsWalking");
        toIdle.hasExitTime = false;
        toIdle.duration = 0.2f;

        EditorUtility.SetDirty(controller);

        // 5. Create CatNavigator.prefab
        GameObject fbxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxPrefab);
        instance.name = "CatNavigator";

        Animator animator = instance.GetComponent<Animator>();
        if (animator == null)
        {
            animator = instance.AddComponent<Animator>();
        }
        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;

        // Log bounds info so we know the exact size of the cat in meters
        SkinnedMeshRenderer smr = instance.GetComponentInChildren<SkinnedMeshRenderer>();
        if (smr != null)
        {
            if (catMat != null)
            {
                Material[] mats = new Material[smr.sharedMaterials.Length];
                for (int m = 0; m < mats.Length; m++) mats[m] = catMat;
                smr.sharedMaterials = mats;
            }
            Bounds b = smr.bounds;
            Debug.Log($"[CatSetup] Cat SkinnedMeshRenderer bounds: size=({b.size.x:F2}, {b.size.y:F2}, {b.size.z:F2}), min.y={b.min.y:F3}, max.y={b.max.y:F3}");
        }

        string prefabPath = "Assets/Prefabs/CatNavigator.prefab";
        GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
        Object.DestroyImmediate(instance);

        // 6. Assign to ARNavigationManager_snap in current scene if present
        ARNavigationManager_snap navManager = Object.FindObjectOfType<ARNavigationManager_snap>();
        if (navManager != null && savedPrefab != null)
        {
            Undo.RecordObject(navManager, "Assign CatNavigator Prefab");
            navManager.AnchorPrefab = savedPrefab;
            EditorUtility.SetDirty(navManager);
            Debug.Log("[CatSetup] Assigned CatNavigator.prefab to ARNavigationManager_snap.AnchorPrefab in scene!");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[CatSetup] Successfully configured Cat.fbx, CatAnimator.controller, and CatNavigator.prefab!");
    }

    [MenuItem("Tools/Setup Cat Tower Destination")]
    public static void SetupCatTower()
    {
        string matDir = "Assets/Materials/CatTower";
        if (!AssetDatabase.IsValidFolder("Assets/Materials"))
            AssetDatabase.CreateFolder("Assets", "Materials");
        if (!AssetDatabase.IsValidFolder(matDir))
            AssetDatabase.CreateFolder("Assets/Materials", "CatTower");

        Material beigeMat = CreateOrLoadMaterial($"{matDir}/CatTower_Beige.mat", new Color(0.93f, 0.85f, 0.72f));
        Material sisalMat = CreateOrLoadMaterial($"{matDir}/CatTower_Sisal.mat", new Color(0.76f, 0.60f, 0.42f));
        Material pinkMat  = CreateOrLoadMaterial($"{matDir}/CatTower_Pink.mat",  new Color(0.95f, 0.55f, 0.65f));
        Material woodMat  = CreateOrLoadMaterial($"{matDir}/CatTower_Wood.mat",  new Color(0.55f, 0.38f, 0.24f));

        // ビーコン光柱用マテリアル（ZTest Alwaysで遮蔽物を貫通し、天に向かって光る）
        Material beaconMat = CreateOrLoadBeaconMaterial($"{matDir}/CatTower_BeaconPillar.mat");

        GameObject root = new GameObject("CatTower");

        // 1. Base Platform (y: 0.0 -> 0.1m)
        CreatePart(PrimitiveType.Cube, "BaseBoard", root.transform,
            new Vector3(0f, 0.05f, 0f), new Vector3(1.2f, 0.1f, 1.2f), beigeMat);

        // 2. Main Central Sisal Pillar (y: 0.1 -> 2.1m, height=2.0m -> cylinder scale.y=1.0)
        CreatePart(PrimitiveType.Cylinder, "MainPole", root.transform,
            new Vector3(0f, 1.1f, 0f), new Vector3(0.22f, 1.0f, 0.22f), sisalMat);

        // 3. Side Sisal Pillar 1 (y: 0.1 -> 0.8m)
        CreatePart(PrimitiveType.Cylinder, "SidePole_Left", root.transform,
            new Vector3(-0.38f, 0.45f, 0.25f), new Vector3(0.16f, 0.35f, 0.16f), sisalMat);

        // 4. First Step Platform (y: 0.8m)
        CreatePart(PrimitiveType.Cylinder, "Step1_Platform", root.transform,
            new Vector3(-0.32f, 0.82f, 0.22f), new Vector3(0.65f, 0.04f, 0.65f), beigeMat);

        // 5. Side Sisal Pillar 2 (y: 0.1 -> 1.35m)
        CreatePart(PrimitiveType.Cylinder, "SidePole_Right", root.transform,
            new Vector3(0.38f, 0.72f, -0.20f), new Vector3(0.16f, 0.62f, 0.16f), sisalMat);

        // 6. Second Step + Cat House Box (y: 1.35m)
        CreatePart(PrimitiveType.Cube, "Step2_Platform", root.transform,
            new Vector3(0.28f, 1.36f, -0.15f), new Vector3(0.75f, 0.08f, 0.75f), beigeMat);
        CreatePart(PrimitiveType.Cube, "CatHouse", root.transform,
            new Vector3(0.32f, 1.63f, -0.15f), new Vector3(0.55f, 0.46f, 0.55f), woodMat);

        // 7. Top Observatory Bed (y: 2.1m)
        CreatePart(PrimitiveType.Cylinder, "TopBed_Base", root.transform,
            new Vector3(0f, 2.12f, 0f), new Vector3(0.85f, 0.05f, 0.85f), beigeMat);
        CreatePart(PrimitiveType.Cylinder, "TopBed_Cushion", root.transform,
            new Vector3(0f, 2.18f, 0f), new Vector3(0.75f, 0.06f, 0.75f), pinkMat);

        // Cute Cat Ears on Top Bed Rim
        GameObject earL = CreatePart(PrimitiveType.Cube, "TopCatEar_L", root.transform,
            new Vector3(-0.28f, 2.30f, 0.25f), new Vector3(0.18f, 0.22f, 0.08f), pinkMat);
        earL.transform.localRotation = Quaternion.Euler(0f, 0f, 15f);

        GameObject earR = CreatePart(PrimitiveType.Cube, "TopCatEar_R", root.transform,
            new Vector3(0.28f, 2.30f, 0.25f), new Vector3(0.18f, 0.22f, 0.08f), pinkMat);
        earR.transform.localRotation = Quaternion.Euler(0f, 0f, -15f);

        // 8. Hanging Pom-Pom Ball Toy
        CreatePart(PrimitiveType.Cylinder, "ToyString", root.transform,
            new Vector3(-0.32f, 1.92f, 0f), new Vector3(0.02f, 0.18f, 0.02f), woodMat);
        CreatePart(PrimitiveType.Sphere, "PomPomBall", root.transform,
            new Vector3(-0.32f, 1.70f, 0f), new Vector3(0.18f, 0.18f, 0.18f), pinkMat);

        // 9. Sky Beacon Pillar (天に向かって伸びる巨大光柱: 高さ60m, 直径0.5m)
        // タワー頂上(y=2.3m)から上空60mまで伸び、ZTest Alwaysでビルや街並みに遮蔽されても透けて見える
        float beaconHeight = 60f;
        GameObject beacon = CreatePart(PrimitiveType.Cylinder, "SkyBeaconPillar", root.transform,
            new Vector3(0f, 2.3f + beaconHeight * 0.5f, 0f),
            new Vector3(0.45f, beaconHeight * 0.5f, 0.45f),
            beaconMat);

        // 10. Beacon Glowing Orb on top (タワー頂上の発光球体)
        GameObject orb = CreatePart(PrimitiveType.Sphere, "BeaconOrb", root.transform,
            new Vector3(0f, 2.35f, 0f),
            new Vector3(0.6f, 0.6f, 0.6f),
            beaconMat);

        // Save as Prefab
        string prefabPath = "Assets/Prefabs/CatTower.prefab";
        GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        // Assign to ARNavigationManager_snap in current scene
        ARNavigationManager_snap navManager = Object.FindObjectOfType<ARNavigationManager_snap>();
        if (navManager != null && savedPrefab != null)
        {
            Undo.RecordObject(navManager, "Assign CatTower DestinationPrefab");
            navManager.DestinationPrefab = savedPrefab;
            EditorUtility.SetDirty(navManager);
            Debug.Log($"[CatTowerSetup] Assigned CatTower.prefab to ARNavigationManager_snap.DestinationPrefab (Scale={navManager.DestinationScale})!");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[CatTowerSetup] Successfully created Assets/Prefabs/CatTower.prefab and assigned to DestinationPrefab!");
    }

    private static Material CreateOrLoadMaterial(string path, Color color)
    {
        // Built-in Render Pipeline では URP シェーダーを使うとマゼンタ（ピンク）になるため、
        // 現在の RenderPipelineAsset の有無に応じて Standard または URP/Lit を選択する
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
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Glossiness"))
            mat.SetFloat("_Glossiness", 0.2f); // マットな布・麻縄風の質感にする
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material CreateOrLoadBeaconMaterial(string path)
    {
        Shader shader = Shader.Find("Custom/ARBeaconPillar");
        if (shader == null)
            shader = Shader.Find("Mobile/Particles/Additive") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Unlit/Color");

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

        mat.SetColor("_TintColor", new Color(0.2f, 0.85f, 1.0f, 0.85f));
        mat.SetColor("_TopColor",  new Color(0.1f, 0.45f, 1.0f, 0.05f));
        mat.renderQueue = 3500; // 最前面透明キュー
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static GameObject CreatePart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;

        // Remove Collider so it doesn't interfere with physics/raycasts
        Collider col = go.GetComponent<Collider>();
        if (col != null)
            Object.DestroyImmediate(col);

        Renderer r = go.GetComponent<Renderer>();
        if (r != null && mat != null)
            r.sharedMaterial = mat;

        return go;
    }
}
#endif

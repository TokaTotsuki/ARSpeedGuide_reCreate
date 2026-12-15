#if UNITY_EDITOR
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

/// <summary>
/// XREAL One Pro + XREAL Eye (6DoF) 向けの最小3D表示テストシーンを自動生成するユーティリティ。
/// Tools > XREAL > Setup XREAL One Pro 3D Test Scene で実行する。
/// </summary>
public static class XREALTestSceneSetupUtility
{
    private const string TestScenePath      = "Assets/Scenes/XREAL_UFOTest.unity";
    private const string GuidePrefabPath    = "Assets/Prefabs/UFO_Guide.prefab";
    private const string LandmarkPrefabPath = "Assets/Prefabs/LandmarkUFO.prefab";

    [MenuItem("Tools/XREAL/Setup XREAL One Pro 3D Test Scene")]
    public static void CreateTestScene()
    {
        // 新規空シーンを作成（既存のスマホ用シーンは一切変更しない）
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // 1. 照明（Directional Light）
        GameObject lightGo = new GameObject("Directional Light");
        Light dirLight = lightGo.AddComponent<Light>();
        dirLight.type = LightType.Directional;
        dirLight.color = new Color(1f, 0.98f, 0.95f);
        dirLight.intensity = 1.2f;
        lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);

        // 2. XR Origin + Camera Offset + Main Camera（光学シースルー用：背景は完全な黒＝透過）
        GameObject originGo = new GameObject("XR Origin");
        XROrigin xrOrigin = originGo.AddComponent<XROrigin>();

        GameObject offsetGo = new GameObject("Camera Offset");
        offsetGo.transform.SetParent(originGo.transform, false);

        GameObject camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.SetParent(offsetGo.transform, false);

        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f); // 光学シースルー（黒＝透明）
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 200f;

        camGo.AddComponent<AudioListener>();
        // Unity XR / XREAL SDK 3.1+ の 6DoF ポーズを反映
        camGo.AddComponent<ARPoseDriver>();

        xrOrigin.Camera = cam;
        xrOrigin.CameraFloorOffsetObject = offsetGo;
        xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;

        // 3. ガイドUFO（前方 2.5m で周回飛行＋光の尾＋信号待ち回転テスト）
        GameObject guidePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(GuidePrefabPath);
        if (guidePrefab != null)
        {
            GameObject guide = (GameObject)PrefabUtility.InstantiatePrefab(guidePrefab);
            guide.name = "UFO_Guide_Test";
            guide.transform.position = new Vector3(0f, -0.3f, 2.5f);
            guide.transform.localScale = Vector3.one * 0.4f;

            var orbit = guide.AddComponent<XREALUFOTestOrbit>();
            orbit.centerOffset = new Vector3(0f, -0.3f, 2.5f);
            orbit.orbitRadius = 0.8f;
            orbit.moveSpeed = 1.0f;

            // テスト用に浮遊高さを少し下げて目線の高さに収める
            var ctrl = guide.GetComponentInChildren<UFOFloatController>();
            if (ctrl != null)
            {
                ctrl.hoverHeight = 0.3f;
            }
        }
        else
        {
            Debug.LogWarning("[XREALSetup] UFO_Guide.prefab が見つかりません。");
        }

        // 4. ランドマークUFO（前方 18m・テスト用縮小スケールで全体像を確認）
        GameObject landmarkPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LandmarkPrefabPath);
        if (landmarkPrefab != null)
        {
            GameObject landmark = (GameObject)PrefabUtility.InstantiatePrefab(landmarkPrefab);
            landmark.name = "LandmarkUFO_Test";
            landmark.transform.position = new Vector3(0f, -1.5f, 18.0f);
            landmark.transform.localScale = Vector3.one * 0.25f; // テスト用に高さ約9m・幅約1.5mで表示
        }
        else
        {
            Debug.LogWarning("[XREALSetup] LandmarkUFO.prefab が見つかりません。");
        }

        // 5. シーンを保存して Build Settings に追加
        EditorSceneManager.SaveScene(scene, TestScenePath);
        AddSceneToBuildSettingsTop(TestScenePath);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[XREALSetup] XREAL One Pro テストシーンを作成しました: {TestScenePath}");
    }

    private static void AddSceneToBuildSettingsTop(string scenePath)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        scenes.RemoveAll(s => s.path == scenePath);
        // 既存のシーンは無効化せず後ろに残し、XREALテストシーンを先頭(有効)に配置
        for (int i = 0; i < scenes.Count; i++)
        {
            scenes[i].enabled = false;
        }
        scenes.Insert(0, new EditorBuildSettingsScene(scenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }
}
#endif

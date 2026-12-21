#if UNITY_EDITOR
using System.Collections.Generic;
using ARSpeedGuide.UI;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// XREAL One Pro + XREAL Eye (6DoF) + Beam Pro (5G) 向けの
/// 屋外ペースメーカーナビゲーションシーン（Assets/Scenes/XREAL_Navigation.unity）を一括生成する。
/// Tools > XREAL > Setup XREAL One Pro Navigation Scene で実行する。
/// </summary>
public static class XREALNavSceneSetupUtility
{
    private const string NavScenePath           = "Assets/Scenes/XREAL_Navigation.unity";
    private const string GuidePrefabPath        = "Assets/Prefabs/UFO_Guide.prefab";
    private const string LandmarkPrefabPath     = "Assets/Prefabs/LandmarkUFO.prefab";
    private const string XrealInteractionPrefab = "Packages/com.xreal.xr/Runtime/Prefabs/XR Interaction Setup.prefab";

    [MenuItem("Tools/XREAL/Setup XREAL One Pro Navigation Scene")]
    public static void CreateNavScene()
    {
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        TMP_FontAsset jpFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Fonts/NotoSansJP-Medium SDF.asset")
                               ?? AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");

        // 1. Directional Light
        GameObject lightGo = new GameObject("Directional Light");
        Light dirLight = lightGo.AddComponent<Light>();
        dirLight.type = LightType.Directional;
        dirLight.color = new Color(1f, 0.98f, 0.95f);
        dirLight.intensity = 1.2f;
        lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);

        // 2. XREAL 公式 XR Interaction Setup（XR Origin + 6DoF Camera + Beam Pro 3DoF レーザーポインター + EventSystem + InputActionManager）
        Camera cam = null;
        GameObject interactionSetupPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(XrealInteractionPrefab);
        if (interactionSetupPrefab != null)
        {
            GameObject setupInstance = (GameObject)PrefabUtility.InstantiatePrefab(interactionSetupPrefab);
            setupInstance.name = "XR Interaction Setup";
            cam = setupInstance.GetComponentInChildren<Camera>(true);
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f); // 光学シースルー（黒＝透過）
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 120f;
            }
            Debug.Log("[XREALNavSetup] XREAL 公式 XR Interaction Setup.prefab を配置しました（Beam Pro ポインター対応）。");
        }
        else
        {
            // フォールバック：公式プレハブが見つからない場合のみ手動構築
            Debug.LogWarning("[XREALNavSetup] XR Interaction Setup.prefab が見つからないため最小構成で構築します。");
            GameObject originGo = new GameObject("XR Origin");
            XROrigin xrOrigin = originGo.AddComponent<XROrigin>();
            GameObject offsetGo = new GameObject("Camera Offset");
            offsetGo.transform.SetParent(originGo.transform, false);
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(offsetGo.transform, false);
            cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 120f;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<ARPoseDriver>();
            xrOrigin.Camera = cam;
            xrOrigin.CameraFloorOffsetObject = offsetGo;
            xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;

            GameObject esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<XRUIInputModule>();
        }

        // ※HomeMenu は XR Interaction Setup 内の XREALSessionManager がホームボタン押下時のみ動的生成するため、
        //   シーンには直置きしない（直置きすると起動直後に「Exit?」が表示されてしまう）

        // 4. Navigation System (XREALGeoTracker + SidewalkSnapper + XREALNavigationManager + XREALCaptureController)
        GameObject navGo = new GameObject("XREALNavigationSystem");
        var geoTracker  = navGo.AddComponent<XREALGeoTracker>();
        var snapper     = navGo.AddComponent<SidewalkSnapper_fromJSON>();
        var navMgr      = navGo.AddComponent<XREALNavigationManager>();
        var captureCtrl = navGo.AddComponent<XREALCaptureController>();
        navMgr.GeoTracker        = geoTracker;
        navMgr.SidewalkSnapper   = snapper;
        navMgr.GuideUFOPrefab    = AssetDatabase.LoadAssetAtPath<GameObject>(GuidePrefabPath);
        navMgr.LandmarkUFOPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LandmarkPrefabPath);

        // 5. World Space 近未来系 HUD Canvas（XRI ポインター操作対応 + 視界緩やか追従）
        GameObject canvasGo = new GameObject("XREAL_HUD_Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(TrackedDeviceGraphicRaycaster));
        Canvas canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = cam;

        RectTransform canvasRt = canvasGo.GetComponent<RectTransform>();
        canvasRt.sizeDelta = new Vector2(920f, 520f);
        canvasRt.localScale = Vector3.one * 0.0012f; // 幅約 1.1m（距離1.8mで視界に綺麗に収まるサイズ）
        canvasRt.position = new Vector3(0f, -0.25f, 1.8f);

        var hudFollower = canvasGo.AddComponent<XREALHudFollower>();
        hudFollower.distance = 1.8f;
        hudFollower.verticalOffset = -0.05f;

        // 上部ステータスバー（常時表示）
        TMP_Text routeInfo = CreateHudTextPanel(canvasGo.transform, "RouteInfoCard", new Vector2(-210f, 200f), new Vector2(460f, 88f), "道案内モード待機中", jpFont, 22);
        TMP_Text statusTxt = CreateHudTextPanel(canvasGo.transform, "StatusCard",    new Vector2(235f, 200f),  new Vector2(410f, 88f), "GPS測位待機中…", jpFont, 18);
        navMgr.RouteInfoText = routeInfo;
        navMgr.StatusText    = statusTxt;

        // 常時表示アクションバー（HUD 折りたたみ中でも録画・撮影・開閉が可能）
        Button photoBtn  = CreateCyberButton(canvasGo.transform, "PhotoBtn",     "撮影",     new Vector2(110f, 125f), new Vector2(110f, 44f), jpFont, 16);
        Button recordBtn = CreateCyberButton(canvasGo.transform, "RecordBtn",    "● MR録画", new Vector2(245f, 125f), new Vector2(140f, 44f), jpFont, 16);
        Button toggleBtn = CreateCyberButton(canvasGo.transform, "ToggleHudBtn", "HUD 開閉", new Vector2(390f, 125f), new Vector2(120f, 44f), jpFont, 16);

        captureCtrl.photoButton       = photoBtn;
        captureCtrl.recordButton      = recordBtn;
        captureCtrl.recordButtonLabel = recordBtn.GetComponentInChildren<TMP_Text>();
        captureCtrl.statusText        = statusTxt;

        // 折りたたみ可能な操作パネル
        GameObject controlPanel = new GameObject("ControlPanel", typeof(RectTransform));
        controlPanel.transform.SetParent(canvasGo.transform, false);
        RectTransform cpRt = controlPanel.GetComponent<RectTransform>();
        cpRt.anchorMin = new Vector2(0.5f, 0.5f);
        cpRt.anchorMax = new Vector2(0.5f, 0.5f);
        cpRt.sizeDelta = new Vector2(900f, 340f);
        cpRt.anchoredPosition = new Vector2(0f, -55f);
        hudFollower.collapsiblePanel = controlPanel;

        // プリセット＆アクションボタン群（市ヶ谷駅・飯田橋駅・天台駅・案内開始・移動開始）
        navMgr.Preset1Button       = CreateCyberButton(controlPanel.transform, "Preset1Btn",     "市ヶ谷駅",   new Vector2(-350f, 110f), new Vector2(160f, 56f), jpFont, 19);
        navMgr.Preset2Button       = CreateCyberButton(controlPanel.transform, "Preset2Btn",     "飯田橋駅",   new Vector2(-175f, 110f), new Vector2(160f, 56f), jpFont, 19);
        navMgr.Preset3Button       = CreateCyberButton(controlPanel.transform, "Preset3Btn",     "天台駅",     new Vector2(0f,    110f), new Vector2(160f, 56f), jpFont, 19);
        navMgr.NavigateButton      = CreateCyberButton(controlPanel.transform, "NavigateBtn",    "案内開始",   new Vector2(175f,  110f), new Vector2(160f, 56f), jpFont, 19);
        navMgr.StartMovementButton = CreateCyberButton(controlPanel.transform, "StartMoveBtn",   "移動開始",   new Vector2(350f,  110f), new Vector2(160f, 56f), jpFont, 19);
        navMgr.RecalibrateButton   = CreateCyberButton(controlPanel.transform, "RecalibrateBtn", "方位補正",   new Vector2(350f, -100f), new Vector2(160f, 56f), jpFont, 18);

        // ロールピッカー群（隠し TMP_Dropdown + RollPickerUI）
        var (modeDd, modePk) = CreateHiddenDropdownAndPicker(controlPanel.transform, "Mode",   "案内モード", new Vector2(-310f, -40f), new Vector2(220f, 110f), jpFont);
        var (spdDd,  spdPk)  = CreateHiddenDropdownAndPicker(controlPanel.transform, "Speed",  "設定速度",   new Vector2(-80f, -40f),  new Vector2(190f, 110f), jpFont);
        var (hrDd,   hrPk)   = CreateHiddenDropdownAndPicker(controlPanel.transform, "Hour",   "到着 (時)",  new Vector2(85f, -40f),   new Vector2(110f, 110f), jpFont);
        var (minDd,  minPk)  = CreateHiddenDropdownAndPicker(controlPanel.transform, "Minute", "到着 (分)",  new Vector2(205f, -40f),  new Vector2(110f, 110f), jpFont);

        navMgr.ModeDropdown          = modeDd;
        navMgr.SpeedDropdown         = spdDd;
        navMgr.ArrivalHourDropdown   = hrDd;
        navMgr.ArrivalMinuteDropdown = minDd;
        navMgr.ModePicker            = modePk;
        navMgr.SpeedPicker           = spdPk;
        navMgr.HourPicker            = hrPk;
        navMgr.MinutePicker          = minPk;

        // ToggleHudBtn のクリックイベントを永続バインド
        UnityEditor.Events.UnityEventTools.AddPersistentListener(toggleBtn.onClick, hudFollower.ToggleControlPanel);

        // 6. シーン保存 & Build Settings 先頭登録
        EditorSceneManager.SaveScene(scene, NavScenePath);
        AddSceneToBuildSettingsTop(NavScenePath);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[XREALNavSetup] XREAL One Pro ナビゲーションシーンを作成しました: {NavScenePath}");
    }

    private static TMP_Text CreateHudTextPanel(Transform parent, string name, Vector2 pos, Vector2 size, string initialText, TMP_FontAsset font, float fontSize)
    {
        GameObject panel = new GameObject(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        RectTransform rt = panel.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Image img = panel.GetComponent<Image>();
        img.sprite = FuturisticUITheme.GetHudCardSprite();
        img.type = Image.Type.Sliced;
        img.color = Color.white;
        img.raycastTarget = false;

        GameObject txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        txtGo.transform.SetParent(panel.transform, false);
        RectTransform trt = txtGo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(14f, 6f);
        trt.offsetMax = new Vector2(-10f, -6f);

        var tmp = txtGo.GetComponent<TextMeshProUGUI>();
        tmp.text = initialText;
        tmp.fontSize = fontSize;
        tmp.color = FuturisticUITheme.TextWhite;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.raycastTarget = false;
        if (font != null) tmp.font = font;

        return tmp;
    }

    private static Button CreateCyberButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, TMP_FontAsset font, float fontSize)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Image img = go.GetComponent<Image>();
        img.sprite = FuturisticUITheme.GetButtonSprite(false);
        img.type = Image.Type.Sliced;
        img.color = Color.white;

        GameObject txtGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        txtGo.transform.SetParent(go.transform, false);
        RectTransform trt = txtGo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;

        var tmp = txtGo.GetComponent<TextMeshProUGUI>();
        tmp.text = label;
        tmp.fontSize = fontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = FuturisticUITheme.TextWhite;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.raycastTarget = false;
        if (font != null) tmp.font = font;

        var fx = go.AddComponent<FuturisticButtonFX>();
        fx.ApplyThemeStyle();

        return go.GetComponent<Button>();
    }

    private static (TMP_Dropdown, RollPickerUI) CreateHiddenDropdownAndPicker(Transform parent, string key, string label, Vector2 pos, Vector2 size, TMP_FontAsset font)
    {
        GameObject ddGo = new GameObject($"{key}Dropdown_Hidden", typeof(RectTransform), typeof(TMP_Dropdown), typeof(CanvasGroup));
        ddGo.transform.SetParent(parent, false);
        var cg = ddGo.GetComponent<CanvasGroup>();
        cg.alpha = 0f;
        cg.blocksRaycasts = false;
        cg.interactable = false;
        var dd = ddGo.GetComponent<TMP_Dropdown>();

        GameObject pkGo = new GameObject($"{key}RollPicker", typeof(RectTransform));
        pkGo.transform.SetParent(parent, false);
        RectTransform prt = pkGo.GetComponent<RectTransform>();
        prt.anchoredPosition = pos;
        prt.sizeDelta = size;

        var picker = pkGo.AddComponent<RollPickerUI>();
        picker.targetDropdown = dd;
        picker.headerLabel = label;
        picker.itemHeight = 32f;
        picker.EnsureHierarchy();

        if (font != null)
        {
            foreach (var t in pkGo.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                t.font = font;
            }
        }

        return (dd, picker);
    }

    private static void AddSceneToBuildSettingsTop(string scenePath)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        scenes.RemoveAll(s => s.path == scenePath);
        for (int i = 0; i < scenes.Count; i++) scenes[i].enabled = false;
        scenes.Insert(0, new EditorBuildSettingsScene(scenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }
}
#endif

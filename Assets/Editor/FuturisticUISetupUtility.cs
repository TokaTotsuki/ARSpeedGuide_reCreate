#if ARCORE_EXTENSIONS_ENABLED
#if UNITY_EDITOR
using System.Collections.Generic;
using ARSpeedGuide.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

public static class FuturisticUISetupUtility
{
    // ─── ユーザー調整済みの初期レイアウト定数 ───────────────────────────
    public static readonly Vector2 PosRouteInfoText = new Vector2(-420f, -295f);
    public static readonly Vector2 SizeRouteInfoText = new Vector2(770f, 300f);

    public static readonly Vector2 PosStatusText    = new Vector2(-420f, -655f);
    public static readonly Vector2 SizeStatusText   = new Vector2(770f, 400f);

    public static readonly Vector2 PosModePicker    = new Vector2(210f, -75f);
    public static readonly Vector2 SizeModePicker   = new Vector2(350f, 96f);

    public static readonly Vector2 PosSpeedPicker   = new Vector2(160f, 220f);
    public static readonly Vector2 SizeSpeedPicker  = new Vector2(250f, 96f);

    public static readonly Vector2 PosHourPicker    = new Vector2(90f, 330f);
    public static readonly Vector2 SizeHourPicker   = new Vector2(120f, 96f);

    public static readonly Vector2 PosMinutePicker  = new Vector2(230f, 330f);
    public static readonly Vector2 SizeMinutePicker = new Vector2(120f, 96f);

    [MenuItem("Tools/Apply Futuristic UI to Scene")]
    public static void ApplyToScene()
    {
        var navManager = Object.FindObjectOfType<ARNavigationManager_snap>();
        if (navManager == null)
        {
            Debug.LogError("[FuturisticUI] ARNavigationManager_snap がシーン内に見つかりません。");
            return;
        }

        Canvas canvas = Object.FindObjectOfType<Canvas>();
        if (canvas == null)
        {
            Debug.LogError("[FuturisticUI] Canvas がシーン内に見つかりません。");
            return;
        }

        // フォントアセットの読み込み (NotoSansJP-Medium SDF)
        TMP_FontAsset jpFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Fonts/NotoSansJP-Medium SDF.asset");
        if (jpFont == null)
        {
            jpFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
        }

        // 1. エディタ上でドロップダウンのデフォルト選択肢を事前設定（シーン保存用）
        PopulateDropdownDefaults(navManager.ModeDropdown, new List<string> { "道案内モード", "時間厳守モード" }, 0);
        PopulateDropdownDefaults(navManager.SpeedDropdown, GetSpeedDefaultOptions(), 4); // 1.2 m/s デフォルト
        PopulateDropdownDefaults(navManager.ArrivalHourDropdown, GetHourDefaultOptions(), 12); // 12時
        PopulateDropdownDefaults(navManager.ArrivalMinuteDropdown, GetMinuteDefaultOptions(), 0); // 00分

        // 2. Canvas に FuturisticHUDStyler をアタッチまたは取得
        var styler = canvas.GetComponent<FuturisticHUDStyler>();
        if (styler == null)
        {
            styler = canvas.gameObject.AddComponent<FuturisticHUDStyler>();
            Undo.RegisterCreatedObjectUndo(styler, "Add FuturisticHUDStyler");
        }

        styler.targetCanvas = canvas;
        styler.navManager = navManager;

        // 3. 全UIスタイリング（ボタン、HUDカード、入力欄）の適用
        styler.ApplyAllStyles();

        // 4. HUDカード（RouteInfoText, StatusText）の初期位置・サイズを設定
        if (navManager.RouteInfoText != null)
        {
            var rt = navManager.RouteInfoText.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = PosRouteInfoText;
            rt.sizeDelta = SizeRouteInfoText;
            EditorUtility.SetDirty(navManager.RouteInfoText.gameObject);
        }

        if (navManager.StatusText != null)
        {
            var rt = navManager.StatusText.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = PosStatusText;
            rt.sizeDelta = SizeStatusText;
            EditorUtility.SetDirty(navManager.StatusText.gameObject);
        }

        // 5. ロールピッカー（モード選択、速度、到着時・分）の永続GameObject生成 & 初期位置設定
        if (navManager.ModeDropdown != null)
        {
            styler.modePicker = SetupPersistentPicker(canvas.transform, navManager.ModeDropdown, "案内モード", "ModeRollPicker", jpFont,
                new Vector2(0f, 1f), new Vector2(0f, 1f), PosModePicker, SizeModePicker);
        }

        if (navManager.SpeedDropdown != null)
        {
            styler.speedPicker = SetupPersistentPicker(canvas.transform, navManager.SpeedDropdown, "設定速度", "SpeedRollPicker", jpFont,
                new Vector2(0f, 0f), new Vector2(0f, 0f), PosSpeedPicker, SizeSpeedPicker);
        }

        if (navManager.ArrivalHourDropdown != null)
        {
            styler.arrivalHourPicker = SetupPersistentPicker(canvas.transform, navManager.ArrivalHourDropdown, "到着 (時)", "HourRollPicker", jpFont,
                new Vector2(0f, 0f), new Vector2(0f, 0f), PosHourPicker, SizeHourPicker);
        }

        if (navManager.ArrivalMinuteDropdown != null)
        {
            styler.arrivalMinutePicker = SetupPersistentPicker(canvas.transform, navManager.ArrivalMinuteDropdown, "到着 (分)", "MinuteRollPicker", jpFont,
                new Vector2(0f, 0f), new Vector2(0f, 0f), PosMinutePicker, SizeMinutePicker);
        }

        // 6. モード連動の初期反映（現在のModeDropdownの値に基づく）
        styler.OnModeChanged(navManager.ModeDropdown != null ? navManager.ModeDropdown.value : 0);

        EditorUtility.SetDirty(styler);
        EditorUtility.SetDirty(canvas.gameObject);
        EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);

        Debug.Log("[FuturisticUI] 近未来系UI（ドラム式ロールピッカー、ボタンFX、HUDカード、モード連動）の適用 & シーン初期位置反映が完了しました！");
    }

    private static RollPickerUI SetupPersistentPicker(
        Transform parent,
        TMP_Dropdown srcDropdown,
        string label,
        string goName,
        TMP_FontAsset font,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 anchoredPosition,
        Vector2 sizeDelta)
    {
        Transform existing = parent.Find(goName);
        GameObject pickerGo;
        if (existing == null)
        {
            pickerGo = new GameObject(goName, typeof(RectTransform));
            pickerGo.transform.SetParent(parent, false);
            Undo.RegisterCreatedObjectUndo(pickerGo, $"Create {goName}");
        }
        else
        {
            pickerGo = existing.gameObject;
        }

        // RectTransformの位置・サイズを初期位置定数に設定
        RectTransform dstRt = pickerGo.GetComponent<RectTransform>();
        dstRt.anchorMin = anchorMin;
        dstRt.anchorMax = anchorMax;
        dstRt.pivot = new Vector2(0.5f, 0.5f);
        dstRt.anchoredPosition = anchoredPosition;
        dstRt.sizeDelta = sizeDelta;

        // 元のドロップダウン本体は非表示 & クリックブロック無効化
        var cg = srcDropdown.GetComponent<CanvasGroup>();
        if (cg == null) cg = srcDropdown.gameObject.AddComponent<CanvasGroup>();
        cg.alpha = 0f;
        cg.blocksRaycasts = false;
        cg.interactable = false;
        EditorUtility.SetDirty(srcDropdown.gameObject);

        // RollPickerUI コンポーネントの設定
        var picker = pickerGo.GetComponent<RollPickerUI>();
        if (picker == null) picker = pickerGo.AddComponent<RollPickerUI>();
        picker.targetDropdown = srcDropdown;
        picker.headerLabel = label;
        picker.itemHeight = 32f;
        picker.EnsureHierarchy();

        // 階層下のTMPテキストにフォントを適用
        if (font != null)
        {
            var tmps = pickerGo.GetComponentsInChildren<TextMeshProUGUI>(true);
            foreach (var t in tmps)
            {
                t.font = font;
                EditorUtility.SetDirty(t);
            }
        }

        picker.InitializeFromDropdown(srcDropdown);
        EditorUtility.SetDirty(pickerGo);

        return picker;
    }

    private static void PopulateDropdownDefaults(TMP_Dropdown dropdown, List<string> options, int defaultValue)
    {
        if (dropdown == null) return;
        if (dropdown.options == null || dropdown.options.Count == 0 || dropdown.options[0].text.StartsWith("Option"))
        {
            dropdown.ClearOptions();
            dropdown.AddOptions(options);
            dropdown.value = Mathf.Clamp(defaultValue, 0, options.Count - 1);
            EditorUtility.SetDirty(dropdown);
        }
    }

    private static List<string> GetSpeedDefaultOptions()
    {
        var list = new List<string>();
        for (float spd = 0.4f; spd <= 2.41f; spd += 0.2f)
        {
            list.Add($"{spd:F1} m/s");
        }
        return list;
    }

    private static List<string> GetHourDefaultOptions()
    {
        var list = new List<string>();
        for (int h = 0; h < 24; h++)
        {
            list.Add($"{h:D2}");
        }
        return list;
    }

    private static List<string> GetMinuteDefaultOptions()
    {
        var list = new List<string>();
        for (int m = 0; m < 60; m += 2)
        {
            list.Add($"{m:D2}");
        }
        return list;
    }
}
#endif

#endif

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

        // 4. ロールピッカー（モード選択、速度、到着時・分）の永続GameObject生成 & シーン保存
        if (navManager.ModeDropdown != null)
        {
            styler.modePicker = SetupPersistentPicker(canvas.transform, navManager.ModeDropdown, "案内モード", "ModeRollPicker", jpFont);
        }

        if (navManager.SpeedDropdown != null)
        {
            styler.speedPicker = SetupPersistentPicker(canvas.transform, navManager.SpeedDropdown, "設定速度", "SpeedRollPicker", jpFont);
        }

        if (navManager.ArrivalHourDropdown != null)
        {
            styler.arrivalHourPicker = SetupPersistentPicker(canvas.transform, navManager.ArrivalHourDropdown, "到着 (時)", "HourRollPicker", jpFont);
        }

        if (navManager.ArrivalMinuteDropdown != null)
        {
            styler.arrivalMinutePicker = SetupPersistentPicker(canvas.transform, navManager.ArrivalMinuteDropdown, "到着 (分)", "MinuteRollPicker", jpFont);
        }

        // モード連動の初期反映（現在のModeDropdownの値に基づく）
        styler.OnModeChanged(navManager.ModeDropdown != null ? navManager.ModeDropdown.value : 0);

        EditorUtility.SetDirty(styler);
        EditorUtility.SetDirty(canvas.gameObject);
        EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);

        Debug.Log("[FuturisticUI] 近未来系UI（ドラム式ロールピッカー、ボタンFX、HUDカード、モード連動）の適用 & シーン永続化が完了しました！");
    }

    private static RollPickerUI SetupPersistentPicker(Transform parent, TMP_Dropdown srcDropdown, string label, string goName, TMP_FontAsset font)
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

        // RectTransformの位置・サイズを元のドロップダウンと一致させる
        RectTransform srcRt = srcDropdown.GetComponent<RectTransform>();
        RectTransform dstRt = pickerGo.GetComponent<RectTransform>();
        dstRt.anchorMin = srcRt.anchorMin;
        dstRt.anchorMax = srcRt.anchorMax;
        dstRt.pivot = srcRt.pivot;
        dstRt.anchoredPosition = srcRt.anchoredPosition;
        dstRt.sizeDelta = new Vector2(srcRt.sizeDelta.x, 96f);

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

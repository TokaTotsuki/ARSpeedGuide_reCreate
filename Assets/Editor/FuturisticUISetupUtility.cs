#if UNITY_EDITOR
using ARSpeedGuide.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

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

        // Canvas に FuturisticHUDStyler をアタッチまたは取得
        var styler = canvas.GetComponent<FuturisticHUDStyler>();
        if (styler == null)
        {
            styler = canvas.gameObject.AddComponent<FuturisticHUDStyler>();
            Undo.RegisterCreatedObjectUndo(styler, "Add FuturisticHUDStyler");
        }

        styler.targetCanvas = canvas;
        styler.navManager = navManager;
        styler.ApplyAllStyles();

        EditorUtility.SetDirty(canvas.gameObject);
        EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);

        Debug.Log("[FuturisticUI] 近未来系UI（ボタンFX、ロールピッカー、HUDカード、モード連動）の適用が完了しました！");
    }
}
#endif

using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARSpeedGuide.UI
{
    /// <summary>
    /// Canvas上の全UI要素を近未来系（サイバー・ミニマルHUD）に自動スタイリングし、
    /// ドロップダウンのドラム式ロールピッカー化やモード連動ハイライトを制御する統括コンポーネント。
    /// </summary>
    [ExecuteAlways]
    public class FuturisticHUDStyler : MonoBehaviour
    {
        [Header("Target UI References")]
        public Canvas targetCanvas;
        public ARNavigationManager_snap navManager;

        [Header("Created Roll Pickers")]
        public RollPickerUI speedPicker;
        public RollPickerUI arrivalHourPicker;
        public RollPickerUI arrivalMinutePicker;

        void Awake()
        {
            if (targetCanvas == null) targetCanvas = GetComponentInParent<Canvas>() ?? GetComponent<Canvas>();
            if (navManager == null) navManager = FindObjectOfType<ARNavigationManager_snap>();
        }

        void Start()
        {
            ApplyAllStyles();
            if (Application.isPlaying)
            {
                StartCoroutine(DeferredInit());
            }
        }

        private IEnumerator DeferredInit()
        {
            // ARNavigationManager_snap の Start() でドロップダウンの選択肢が生成されるのを待機
            yield return null;
            RefreshAllPickers();
        }

        /// <summary>
        /// 全ロールピッカーの選択肢・現在値を同期し、モード連動ハイライトを再適用
        /// </summary>
        public void RefreshAllPickers()
        {
            if (navManager == null) navManager = FindObjectOfType<ARNavigationManager_snap>();
            if (navManager == null) return;

            if (speedPicker != null && navManager.SpeedDropdown != null)
            {
                speedPicker.InitializeFromDropdown(navManager.SpeedDropdown);
            }

            if (arrivalHourPicker != null && navManager.ArrivalHourDropdown != null)
            {
                arrivalHourPicker.InitializeFromDropdown(navManager.ArrivalHourDropdown);
            }

            if (arrivalMinutePicker != null && navManager.ArrivalMinuteDropdown != null)
            {
                arrivalMinutePicker.InitializeFromDropdown(navManager.ArrivalMinuteDropdown);
            }

            // モード変更の監視
            if (navManager.ModeDropdown != null)
            {
                navManager.ModeDropdown.onValueChanged.RemoveListener(OnModeChanged);
                navManager.ModeDropdown.onValueChanged.AddListener(OnModeChanged);
                OnModeChanged(navManager.ModeDropdown.value);
            }
        }

        /// <summary>
        /// 全UIの近未来系スタイリングを一括適用
        /// </summary>
        public void ApplyAllStyles()
        {
            if (navManager == null) navManager = FindObjectOfType<ARNavigationManager_snap>();

            // 1. ボタン類のスタイリング
            StyleButton(navManager?.NavigateButton);
            StyleButton(navManager?.StartMovementButton);
            StyleButton(navManager?.SaveLogButton);

            // 2. 目的地入力欄のスタイリング
            StyleInputField(navManager?.DestinationInputField);

            // 3. モード切替ドロップダウンのスタイリング
            StyleModeDropdown(navManager?.ModeDropdown);

            // 4. テキスト表示（RouteInfo / StatusText）のHUDカード化
            StyleTextAsHudCard(navManager?.RouteInfoText);
            StyleTextAsHudCard(navManager?.StatusText);

            // 5. ロールピッカーの生成・設置
            SetupRollPickers();
        }

        private void StyleButton(Button btn)
        {
            if (btn == null) return;
            var fx = btn.GetComponent<FuturisticButtonFX>();
            if (fx == null) fx = btn.gameObject.AddComponent<FuturisticButtonFX>();
            fx.ApplyThemeStyle();
        }

        private void StyleInputField(TMP_InputField input)
        {
            if (input == null) return;

            var img = input.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = FuturisticUITheme.GetInputBoxSprite(active: true);
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }

            if (input.textComponent != null)
            {
                input.textComponent.color = FuturisticUITheme.TextWhite;
            }
            if (input.placeholder != null && input.placeholder is TMP_Text ph)
            {
                ph.color = FuturisticUITheme.TextDim;
            }
        }

        private void StyleModeDropdown(TMP_Dropdown dropdown)
        {
            if (dropdown == null) return;

            var img = dropdown.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = FuturisticUITheme.GetButtonSprite(highlighted: false);
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }

            if (dropdown.captionText != null)
            {
                dropdown.captionText.color = FuturisticUITheme.CyanGlow;
                dropdown.captionText.fontStyle = FontStyles.Bold;
            }
        }

        private void StyleTextAsHudCard(TMP_Text text)
        {
            if (text == null) return;

            // テキスト自体のフォントカラー
            text.color = FuturisticUITheme.TextWhite;

            // 子オブジェクトとして背景パネル（HudCardBg）を生成（TMP_Text とのコンポーネント競合を回避）
            Transform bgTr = text.transform.Find("HudCardBg");
            GameObject bgGo;
            if (bgTr == null)
            {
                bgGo = new GameObject("HudCardBg", typeof(RectTransform), typeof(Image));
                bgGo.transform.SetParent(text.transform, false);
                bgGo.transform.SetAsFirstSibling(); // 最背面に配置
            }
            else
            {
                bgGo = bgTr.gameObject;
            }

            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            bgRt.anchoredPosition = Vector2.zero;

            var bg = bgGo.GetComponent<Image>();
            if (bg != null)
            {
                bg.sprite = FuturisticUITheme.GetHudCardSprite();
                bg.type = Image.Type.Sliced;
                bg.color = Color.white;
                bg.raycastTarget = false;
            }

            // 左端のシアンアクセントバーを生成
            Transform barTr = bgGo.transform.Find("HudAccentBar");
            if (barTr == null)
            {
                var barGo = new GameObject("HudAccentBar", typeof(RectTransform), typeof(Image));
                barGo.transform.SetParent(bgGo.transform, false);
                var barRt = barGo.GetComponent<RectTransform>();
                barRt.anchorMin = new Vector2(0f, 0.08f);
                barRt.anchorMax = new Vector2(0f, 0.92f);
                barRt.pivot = new Vector2(0f, 0.5f);
                barRt.sizeDelta = new Vector2(3f, 0f);
                barRt.anchoredPosition = new Vector2(6f, 0f);

                var barImg = barGo.GetComponent<Image>();
                barImg.color = FuturisticUITheme.CyanPrimary;
                barImg.raycastTarget = false;
            }

            // 余白（マージン）の設定
            text.margin = new Vector4(16f, 8f, 12f, 8f);
        }

        private void SetupRollPickers()
        {
            if (navManager == null) return;

            // 速度ドロップダウンのロールピッカー化
            if (navManager.SpeedDropdown != null)
            {
                speedPicker = CreateOrGetRollPicker(navManager.SpeedDropdown, "設定速度", "SpeedRollPicker");
            }

            // 到着時刻（時）
            if (navManager.ArrivalHourDropdown != null)
            {
                arrivalHourPicker = CreateOrGetRollPicker(navManager.ArrivalHourDropdown, "到着 (時)", "HourRollPicker");
            }

            // 到着時刻（分）
            if (navManager.ArrivalMinuteDropdown != null)
            {
                arrivalMinutePicker = CreateOrGetRollPicker(navManager.ArrivalMinuteDropdown, "到着 (分)", "MinuteRollPicker");
            }
        }

        public RollPickerUI CreateOrGetRollPicker(TMP_Dropdown srcDropdown, string label, string goName)
        {
            Transform existing = srcDropdown.transform.parent.Find(goName);
            GameObject pickerGo;
            if (existing == null)
            {
                pickerGo = new GameObject(goName, typeof(RectTransform));
                pickerGo.transform.SetParent(srcDropdown.transform.parent, false);

                // 元のドロップダウンのRectTransform位置・サイズを継承
                RectTransform srcRt = srcDropdown.GetComponent<RectTransform>();
                RectTransform dstRt = pickerGo.GetComponent<RectTransform>();
                dstRt.anchorMin = srcRt.anchorMin;
                dstRt.anchorMax = srcRt.anchorMax;
                dstRt.pivot = srcRt.pivot;
                dstRt.anchoredPosition = srcRt.anchoredPosition;
                dstRt.sizeDelta = new Vector2(srcRt.sizeDelta.x, 96f);
            }
            else
            {
                pickerGo = existing.gameObject;
            }

            // 元のドロップダウン本体は視覚的に隠す（データ・イベントは同期で動作）
            var canvasGroup = srcDropdown.GetComponent<CanvasGroup>();
            if (canvasGroup == null) canvasGroup = srcDropdown.gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 0f;
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;

            var picker = pickerGo.GetComponent<RollPickerUI>();
            if (picker == null) picker = pickerGo.AddComponent<RollPickerUI>();
            picker.targetDropdown = srcDropdown;
            picker.headerLabel = label;
            picker.itemHeight = 32f;
            picker.EnsureHierarchy();

            if (srcDropdown.options.Count > 0)
            {
                picker.InitializeFromDropdown(srcDropdown);
            }

            return picker;
        }

        /// <summary>
        /// モード切替時に、選択されたモードのピッカーを強調し、他方を減光する
        /// 0: 道案内モード（速度を強調、到着時刻を減光）
        /// 1: 時間厳守モード（到着時刻を強調、速度を減光）
        /// </summary>
        private void OnModeChanged(int modeIndex)
        {
            bool isGuideMode = (modeIndex == 0);

            if (speedPicker != null)
                speedPicker.SetHighlightState(isGuideMode);

            if (arrivalHourPicker != null)
                arrivalHourPicker.SetHighlightState(!isGuideMode);

            if (arrivalMinutePicker != null)
                arrivalMinutePicker.SetHighlightState(!isGuideMode);
        }
    }
}

#if ARCORE_EXTENSIONS_ENABLED
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARSpeedGuide.UI
{
    /// <summary>
    /// Canvas上の全UI要素を近未来系（サイバー・ミニマルHUD）に自動スタイリングし、
    /// ドロップダウン（案内モード・設定速度・到着時刻）のドラム式ロールピッカー化や
    /// モード連動（道案内＝シアン／時間厳守＝オレンジ＋経路ライン変色）を制御する統括コンポーネント。
    /// </summary>
    [ExecuteAlways]
    public class FuturisticHUDStyler : MonoBehaviour
    {
        [Header("Target UI References")]
        public Canvas targetCanvas;
        public ARNavigationManager_snap navManager;

        [Header("Created Roll Pickers")]
        public RollPickerUI modePicker;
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

            if (modePicker != null && navManager.ModeDropdown != null)
            {
                modePicker.InitializeFromDropdown(navManager.ModeDropdown);
            }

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

            // 3. テキスト表示（RouteInfo / StatusText）のHUDカード化
            StyleTextAsHudCard(navManager?.RouteInfoText);
            StyleTextAsHudCard(navManager?.StatusText);

            // 4. ロールピッカー（モード選択、速度、到着時・分）の生成・設置
            SetupRollPickers();
        }

        private void StyleButton(Button btn)
        {
            if (btn == null) return;
            var fx = btn.GetComponent<FuturisticButtonFX>();
            if (fx == null) fx = btn.gameObject.AddComponent<FuturisticButtonFX>();
            fx.ApplyThemeStyle();
        }

        private void StyleInputField(TMP_InputField input, bool isOrange = false)
        {
            if (input == null) return;

            var img = input.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = FuturisticUITheme.GetInputBoxSprite(active: true, isOrange: isOrange);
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

            // 左端のシアン／オレンジアクセントバーを生成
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

            // モード切替ドロップダウンのロールピッカー化
            if (navManager.ModeDropdown != null)
            {
                modePicker = CreateOrGetRollPicker(navManager.ModeDropdown, "案内モード", "ModeRollPicker");
            }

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
        /// モード切替時に、アクセントカラーと各ピッカーの強調／減光、経路ライン色を切り替える
        /// 0: 道案内モード（シアンアクセント、速度を強調、到着時刻を減光、経路＝水色）
        /// 1: 時間厳守モード（オレンジアクセント、到着時刻を強調、速度を減光、経路＝オレンジ）
        /// </summary>
        public void OnModeChanged(int modeIndex)
        {
            bool isGuideMode = (modeIndex == 0);
            bool isOrange = !isGuideMode; // 時間厳守モード中はオレンジ！

            // 1. モードピッカー自身のアクセントカラー更新
            if (modePicker != null)
            {
                modePicker.SetHighlightState(true, isOrange);
            }

            // 2. 速度ピッカー（道案内モード時のみシアンで強調、時間厳守時は減光）
            if (speedPicker != null)
            {
                speedPicker.SetHighlightState(isGuideMode, false);
            }

            // 3. 到着時刻ピッカー（時間厳守モード時はオレンジで強調、道案内時は減光）
            if (arrivalHourPicker != null)
            {
                arrivalHourPicker.SetHighlightState(!isGuideMode, isOrange);
            }

            if (arrivalMinutePicker != null)
            {
                arrivalMinutePicker.SetHighlightState(!isGuideMode, isOrange);
            }

            // 4. ボタンのアクセントカラー切り替え
            UpdateAllButtonsTheme(isOrange);

            // 5. HUDカードの左アクセントバーの切り替え
            UpdateHudCardsAccent(isOrange);

            // 6. 目的地入力欄の枠線切り替え
            StyleInputField(navManager?.DestinationInputField, isOrange);

            // 7. ARNavigationManager_snap の経路ライン（パーティクル）色切り替え
            if (navManager != null)
            {
                navManager.SetRouteThemeColor(isOrange);
            }
        }

        private void UpdateAllButtonsTheme(bool isOrange)
        {
            var buttons = new Button[] { navManager?.NavigateButton, navManager?.StartMovementButton, navManager?.SaveLogButton };
            foreach (var btn in buttons)
            {
                if (btn == null) continue;
                var fx = btn.GetComponent<FuturisticButtonFX>();
                if (fx != null) fx.SetThemeColor(isOrange);
            }
        }

        private void UpdateHudCardsAccent(bool isOrange)
        {
            Color accentColor = isOrange ? FuturisticUITheme.OrangePrimary : FuturisticUITheme.CyanPrimary;
            var texts = new TMP_Text[] { navManager?.RouteInfoText, navManager?.StatusText };
            foreach (var t in texts)
            {
                if (t == null) continue;
                Transform bgTr = t.transform.Find("HudCardBg");
                if (bgTr != null)
                {
                    Transform barTr = bgTr.Find("HudAccentBar");
                    if (barTr != null)
                    {
                        var barImg = barTr.GetComponent<Image>();
                        if (barImg != null) barImg.color = accentColor;
                    }
                }
            }
        }
    }
}

#endif

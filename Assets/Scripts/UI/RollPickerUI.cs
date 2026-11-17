using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ARSpeedGuide.UI
{
    /// <summary>
    /// TMP_Dropdown と完全同期するサイバー・ミニマルHUDドラム／ホイール式ロールピッカー。
    /// - 上下ドラッグ／フリックによる慣性回転と滑らかなスナップ
    /// - 上下矢印ボタンおよびスロットタップによるダイレクト歩進
    /// - NotoSansJP-Medium SDF フォントの確実な継承（非表示不具合の解消）
    /// - RectMask2D による精密なはみ出しクリッピング
    /// - モード連動によるシアン強調（Active）／減光（Inactive）
    /// </summary>
    [ExecuteAlways]
    public class RollPickerUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        [Header("Target Dropdown")]
        public TMP_Dropdown targetDropdown;

        [Header("Label")]
        public string headerLabel = "";

        [Header("Wheel Appearance")]
        public float itemHeight = 32f;
        public float snapSpeed = 16f;

        private List<string> _options = new List<string>();
        private int _selectedIndex = 0;
        private float _scrollPos = 0f; // float単位のインデックス位置
        private float _velocity = 0f;
        private bool _isDragging = false;
        private bool _isInitialized = false;

        private RectTransform _rectTransform;
        private RectTransform _container;
        private Image _bgFrame;
        private Image _centerIndicator;
        private TMP_Text _headerText;
        private Button _btnUp;
        private Button _btnDown;
        private TMP_Text _btnUpText;
        private TMP_Text _btnDownText;
        private List<TMP_Text> _itemTexts = new List<TMP_Text>();
        private bool _isHighlighted = true;
        private bool _isOrange = false;

        public int SelectedIndex => _selectedIndex;
        public string SelectedOption => (_selectedIndex >= 0 && _selectedIndex < _options.Count) ? _options[_selectedIndex] : "";

        void Awake()
        {
            _rectTransform = GetComponent<RectTransform>();
            EnsureHierarchy();
        }

        void Start()
        {
            if (targetDropdown != null)
            {
                InitializeFromDropdown(targetDropdown);
            }
        }

        /// <summary>
        /// ドロップダウンのオプションと初期値を読み込んで初期化
        /// </summary>
        public void InitializeFromDropdown(TMP_Dropdown dropdown)
        {
            targetDropdown = dropdown;
            if (targetDropdown == null) return;

            // ドロップダウン本体の標準UI（背景やクリック判定）を非表示にする
            var cg = targetDropdown.GetComponent<CanvasGroup>();
            if (cg == null) cg = targetDropdown.gameObject.AddComponent<CanvasGroup>();
            cg.alpha = 0f;
            cg.blocksRaycasts = false;
            cg.interactable = false;

            // オプション一覧を同期
            _options.Clear();
            foreach (var opt in targetDropdown.options)
            {
                _options.Add(opt.text);
            }

            // オプションが空の場合はプレビュー用のデフォルトを用意（エディタ表示用）
            if (_options.Count == 0)
            {
                _options.Add("--");
            }

            _selectedIndex = Mathf.Clamp(targetDropdown.value, 0, Mathf.Max(0, _options.Count - 1));
            _scrollPos = _selectedIndex;
            _velocity = 0f;

            // 外部からの value 変更を監視するリスナー
            targetDropdown.onValueChanged.RemoveListener(OnExternalDropdownChanged);
            targetDropdown.onValueChanged.AddListener(OnExternalDropdownChanged);

            // フォントの継承
            ApplyFont(ResolveFontAsset());

            _isInitialized = true;
            UpdateItemDisplays();
        }

        /// <summary>
        /// 外部で targetDropdown の options が更新された場合に再読み込み
        /// </summary>
        public void RefreshOptions()
        {
            if (targetDropdown != null)
            {
                InitializeFromDropdown(targetDropdown);
            }
        }

        private void OnExternalDropdownChanged(int newValue)
        {
            if (_isDragging) return;
            if (newValue != _selectedIndex && newValue >= 0 && newValue < _options.Count)
            {
                _selectedIndex = newValue;
                _velocity = (_selectedIndex - _scrollPos) * 12f;
            }
        }

        /// <summary>
        /// 選択中のモードに応じてシアン／オレンジ強調または減光を切り替える
        /// </summary>
        public void SetHighlightState(bool highlighted, bool isOrange = false)
        {
            _isHighlighted = highlighted;
            _isOrange = isOrange;

            Color primary = _isOrange ? FuturisticUITheme.OrangePrimary : FuturisticUITheme.CyanPrimary;
            Color glow = _isOrange ? FuturisticUITheme.OrangeGlow : FuturisticUITheme.CyanGlow;

            if (_bgFrame != null)
            {
                _bgFrame.sprite = FuturisticUITheme.GetInputBoxSprite(active: highlighted, isOrange: _isOrange);
                _bgFrame.color = new Color(1f, 1f, 1f, highlighted ? 1.0f : 0.40f);
            }
            if (_centerIndicator != null)
            {
                Color indFill = _isOrange
                    ? new Color(0.80f, 0.40f, 0.00f, 0.20f)
                    : new Color(0.00f, 0.45f, 0.70f, 0.20f);
                _centerIndicator.sprite = FuturisticUITheme.GetRoundedBorderSprite(radius: 6, borderWidth: 1,
                    fillColor: indFill, borderColor: primary);
                _centerIndicator.color = highlighted ? primary : FuturisticUITheme.SlateBorder;
            }
            if (_headerText != null)
            {
                _headerText.color = highlighted ? glow : FuturisticUITheme.TextDim;
            }
            if (_btnUpText != null)
            {
                _btnUpText.color = highlighted ? glow : FuturisticUITheme.TextSubtle;
            }
            if (_btnDownText != null)
            {
                _btnDownText.color = highlighted ? glow : FuturisticUITheme.TextSubtle;
            }
            UpdateItemDisplays();
        }

        void Update()
        {
            if (!_isInitialized || _options.Count == 0) return;

            if (!_isDragging)
            {
                // 慣性スクロール
                if (Mathf.Abs(_velocity) > 0.05f)
                {
                    _scrollPos += _velocity * Time.unscaledDeltaTime;
                    _velocity = Mathf.Lerp(_velocity, 0f, Time.unscaledDeltaTime * 10f);

                    // 端でソフトバウンド
                    if (_scrollPos < -0.3f)
                    {
                        _scrollPos = Mathf.Lerp(_scrollPos, 0f, Time.unscaledDeltaTime * 15f);
                        _velocity *= 0.3f;
                    }
                    else if (_scrollPos > _options.Count - 0.7f)
                    {
                        _scrollPos = Mathf.Lerp(_scrollPos, _options.Count - 1, Time.unscaledDeltaTime * 15f);
                        _velocity *= 0.3f;
                    }
                }
                else
                {
                    // 最寄りインデックスへのスムーズスナップ
                    int targetIdx = Mathf.Clamp(Mathf.RoundToInt(_scrollPos), 0, _options.Count - 1);
                    _scrollPos = Mathf.Lerp(_scrollPos, targetIdx, Time.unscaledDeltaTime * snapSpeed);

                    if (Mathf.Abs(_scrollPos - targetIdx) < 0.005f)
                    {
                        _scrollPos = targetIdx;
                        if (_selectedIndex != targetIdx)
                        {
                            _selectedIndex = targetIdx;
                            NotifySelectionChanged(_selectedIndex);
                        }
                    }
                }
            }

            UpdateItemDisplays();
        }

        private void NotifySelectionChanged(int newIndex)
        {
            if (targetDropdown != null && targetDropdown.value != newIndex)
            {
                targetDropdown.value = newIndex;
                targetDropdown.onValueChanged.Invoke(newIndex);
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _isDragging = true;
            _velocity = 0f;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (itemHeight <= 0f) return;
            // 縦ドラッグ量をインデックス差分に変換（指を上へ動かすと正の方向へ回転）
            float deltaIndex = eventData.delta.y / itemHeight;
            _scrollPos += deltaIndex;
            _velocity = eventData.delta.y / (itemHeight * Mathf.Max(0.001f, Time.unscaledDeltaTime));
            _velocity = Mathf.Clamp(_velocity, -35f, 35f);
            UpdateItemDisplays();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _isDragging = false;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_isDragging || eventData.dragging) return;

            // クリック位置が中央より上なら前項目、下なら次項目へステップ
            if (_rectTransform == null) _rectTransform = GetComponent<RectTransform>();
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_rectTransform, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
            {
                if (localPoint.y > itemHeight * 0.45f)
                {
                    Step(-1);
                }
                else if (localPoint.y < -itemHeight * 0.45f)
                {
                    Step(1);
                }
            }
        }

        /// <summary>
        /// 指定ステップ分（+1 / -1）スクロール送り
        /// </summary>
        public void Step(int step)
        {
            if (_options.Count == 0) return;
            int targetIdx = Mathf.Clamp(_selectedIndex + step, 0, _options.Count - 1);
            if (targetIdx != _selectedIndex)
            {
                _selectedIndex = targetIdx;
                _velocity = (_selectedIndex - _scrollPos) * 16f;
                NotifySelectionChanged(_selectedIndex);
            }
        }

        /// <summary>
        /// 5つの再利用テキストスロットを動的配置し、ドラムロール回転をリアルタイム補間表示
        /// </summary>
        private void UpdateItemDisplays()
        {
            if (_itemTexts == null || _itemTexts.Count == 0) return;

            int centerSlotIndex = 2; // Slot_2 が中央基準
            int centerInt = Mathf.RoundToInt(_scrollPos);

            for (int i = 0; i < _itemTexts.Count; i++)
            {
                TMP_Text txt = _itemTexts[i];
                if (txt == null) continue;

                int slotOffset = i - centerSlotIndex; // -2, -1, 0, +1, +2
                int itemIndex = centerInt + slotOffset;
                float distFromCenter = itemIndex - _scrollPos; // 連続値オフセット

                // 物理ドラムのY位置（dist > 0 の項目は下、dist < 0 の項目は上に配置）
                float yPos = -distFromCenter * itemHeight;

                if (itemIndex >= 0 && itemIndex < _options.Count)
                {
                    txt.text = _options[itemIndex];

                    float absDist = Mathf.Abs(distFromCenter);
                    // 中央に近いほど拡大・強調
                    float scaleFactor = Mathf.Lerp(1.0f, 0.72f, Mathf.Clamp01(absDist / 1.8f));
                    float alphaFactor = Mathf.Lerp(1.0f, 0.25f, Mathf.Clamp01(absDist / 1.5f));

                    if (!_isHighlighted) alphaFactor *= 0.45f;

                    txt.transform.localScale = new Vector3(scaleFactor, scaleFactor, 1f);

                    Color c = (absDist < 0.45f && _isHighlighted)
                        ? (_isOrange ? FuturisticUITheme.OrangeGlow : FuturisticUITheme.TextWhite)
                        : FuturisticUITheme.TextDim;
                    c.a *= alphaFactor;
                    txt.color = c;
                    txt.fontStyle = (absDist < 0.45f) ? FontStyles.Bold : FontStyles.Normal;
                }
                else
                {
                    txt.text = "";
                }

                txt.rectTransform.anchoredPosition = new Vector2(0f, yPos);
            }
        }

        /// <summary>
        /// 階層構造（背景、中央バー、マスクコンテナ、スロット群、矢印ボタン、ヘッダー）を自己構築
        /// </summary>
        public void EnsureHierarchy()
        {
            _rectTransform = GetComponent<RectTransform>();
            if (_rectTransform == null) _rectTransform = gameObject.AddComponent<RectTransform>();

            // 背景フレーム
            _bgFrame = GetComponent<Image>();
            if (_bgFrame == null) _bgFrame = gameObject.AddComponent<Image>();
            _bgFrame.sprite = FuturisticUITheme.GetInputBoxSprite(active: _isHighlighted);
            _bgFrame.type = Image.Type.Sliced;
            _bgFrame.color = Color.white;
            _bgFrame.raycastTarget = true;

            TMP_FontAsset fontAsset = ResolveFontAsset();

            // 中央インジケーター（選択行のシアンバー）
            Transform indTr = transform.Find("CenterIndicator");
            if (indTr == null)
            {
                var indGo = new GameObject("CenterIndicator", typeof(RectTransform), typeof(Image));
                indGo.transform.SetParent(transform, false);
                indTr = indGo.transform;
                var indRt = indGo.GetComponent<RectTransform>();
                indRt.anchorMin = new Vector2(0.04f, 0.5f);
                indRt.anchorMax = new Vector2(0.96f, 0.5f);
                indRt.sizeDelta = new Vector2(0f, itemHeight);
                indRt.anchoredPosition = Vector2.zero;

                _centerIndicator = indGo.GetComponent<Image>();
                _centerIndicator.sprite = FuturisticUITheme.GetRoundedBorderSprite(radius: 6, borderWidth: 1,
                    fillColor: new Color(0.00f, 0.45f, 0.70f, 0.20f), borderColor: FuturisticUITheme.CyanPrimary);
                _centerIndicator.type = Image.Type.Sliced;
                _centerIndicator.raycastTarget = false;
            }
            else
            {
                _centerIndicator = indTr.GetComponent<Image>();
            }

            // ヘッダーラベル（例: "設定速度", "到着 (時)"）
            Transform headTr = transform.Find("HeaderLabel");
            if (headTr == null)
            {
                var headGo = new GameObject("HeaderLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
                headGo.transform.SetParent(transform, false);
                headTr = headGo.transform;
                var headRt = headGo.GetComponent<RectTransform>();
                headRt.anchorMin = new Vector2(0f, 1f);
                headRt.anchorMax = new Vector2(1f, 1f);
                headRt.pivot = new Vector2(0.5f, 0f);
                headRt.anchoredPosition = new Vector2(0f, 3f);
                headRt.sizeDelta = new Vector2(0f, 22f);

                _headerText = headGo.GetComponent<TextMeshProUGUI>();
                _headerText.fontSize = 15;
                _headerText.alignment = TextAlignmentOptions.Center;
                _headerText.color = FuturisticUITheme.CyanGlow;
                _headerText.raycastTarget = false;
            }
            else
            {
                _headerText = headTr.GetComponent<TextMeshProUGUI>();
            }
            if (_headerText != null)
            {
                _headerText.text = headerLabel;
                if (fontAsset != null) _headerText.font = fontAsset;
            }

            // スロットコンテナ（RectMask2D ではみ出しをクリッピング）
            Transform contTr = transform.Find("SlotsContainer");
            if (contTr == null)
            {
                var contGo = new GameObject("SlotsContainer", typeof(RectTransform), typeof(RectMask2D));
                contGo.transform.SetParent(transform, false);
                _container = contGo.GetComponent<RectTransform>();
                _container.anchorMin = Vector2.zero;
                _container.anchorMax = Vector2.one;
                _container.offsetMin = new Vector2(4f, 4f);
                _container.offsetMax = new Vector2(-4f, -4f);
            }
            else
            {
                _container = contTr.GetComponent<RectTransform>();
                if (_container.GetComponent<RectMask2D>() == null)
                {
                    _container.gameObject.AddComponent<RectMask2D>();
                }
            }

            // 5つの再利用テキストスロット（-2, -1, 0, +1, +2）
            _itemTexts.Clear();
            for (int i = 0; i < 5; i++)
            {
                Transform slotTr = _container.Find($"Slot_{i}");
                TextMeshProUGUI tmp;
                if (slotTr == null)
                {
                    var slotGo = new GameObject($"Slot_{i}", typeof(RectTransform), typeof(TextMeshProUGUI));
                    slotGo.transform.SetParent(_container, false);
                    var slotRt = slotGo.GetComponent<RectTransform>();
                    slotRt.anchorMin = new Vector2(0.02f, 0.5f);
                    slotRt.anchorMax = new Vector2(0.98f, 0.5f);
                    slotRt.sizeDelta = new Vector2(0f, itemHeight);

                    tmp = slotGo.GetComponent<TextMeshProUGUI>();
                    tmp.fontSize = 20;
                    tmp.alignment = TextAlignmentOptions.Center;
                    tmp.raycastTarget = false;
                }
                else
                {
                    tmp = slotTr.GetComponent<TextMeshProUGUI>();
                }

                if (fontAsset != null && tmp != null)
                {
                    tmp.font = fontAsset;
                }
                _itemTexts.Add(tmp);
            }

            // 上矢印ボタン（BtnUp）
            Transform upTr = transform.Find("BtnUp");
            if (upTr == null)
            {
                var upGo = new GameObject("BtnUp", typeof(RectTransform), typeof(Image), typeof(Button));
                upGo.transform.SetParent(transform, false);
                var upRt = upGo.GetComponent<RectTransform>();
                upRt.anchorMin = new Vector2(0.5f, 1f);
                upRt.anchorMax = new Vector2(0.5f, 1f);
                upRt.pivot = new Vector2(0.5f, 1f);
                upRt.sizeDelta = new Vector2(40f, 18f);
                upRt.anchoredPosition = new Vector2(0f, 0f);

                var upImg = upGo.GetComponent<Image>();
                upImg.color = new Color(0f, 0f, 0f, 0.01f); // 透明クリック領域

                var upTxtGo = new GameObject("ArrowText", typeof(RectTransform), typeof(TextMeshProUGUI));
                upTxtGo.transform.SetParent(upGo.transform, false);
                var upTxtRt = upTxtGo.GetComponent<RectTransform>();
                upTxtRt.anchorMin = Vector2.zero;
                upTxtRt.anchorMax = Vector2.one;
                upTxtRt.sizeDelta = Vector2.zero;

                _btnUpText = upTxtGo.GetComponent<TextMeshProUGUI>();
                _btnUpText.text = "▲";
                _btnUpText.fontSize = 12;
                _btnUpText.alignment = TextAlignmentOptions.Center;
                _btnUpText.color = FuturisticUITheme.CyanGlow;
                _btnUpText.raycastTarget = false;
                if (fontAsset != null) _btnUpText.font = fontAsset;

                _btnUp = upGo.GetComponent<Button>();
                _btnUp.targetGraphic = upImg;
                _btnUp.onClick.AddListener(() => Step(-1));
            }
            else
            {
                _btnUp = upTr.GetComponent<Button>();
                _btnUpText = upTr.GetComponentInChildren<TextMeshProUGUI>();
            }

            // 下矢印ボタン（BtnDown）
            Transform downTr = transform.Find("BtnDown");
            if (downTr == null)
            {
                var downGo = new GameObject("BtnDown", typeof(RectTransform), typeof(Image), typeof(Button));
                downGo.transform.SetParent(transform, false);
                var downRt = downGo.GetComponent<RectTransform>();
                downRt.anchorMin = new Vector2(0.5f, 0f);
                downRt.anchorMax = new Vector2(0.5f, 0f);
                downRt.pivot = new Vector2(0.5f, 0f);
                downRt.sizeDelta = new Vector2(40f, 18f);
                downRt.anchoredPosition = new Vector2(0f, 0f);

                var downImg = downGo.GetComponent<Image>();
                downImg.color = new Color(0f, 0f, 0f, 0.01f);

                var downTxtGo = new GameObject("ArrowText", typeof(RectTransform), typeof(TextMeshProUGUI));
                downTxtGo.transform.SetParent(downGo.transform, false);
                var downTxtRt = downTxtGo.GetComponent<RectTransform>();
                downTxtRt.anchorMin = Vector2.zero;
                downTxtRt.anchorMax = Vector2.one;
                downTxtRt.sizeDelta = Vector2.zero;

                _btnDownText = downTxtGo.GetComponent<TextMeshProUGUI>();
                _btnDownText.text = "▼";
                _btnDownText.fontSize = 12;
                _btnDownText.alignment = TextAlignmentOptions.Center;
                _btnDownText.color = FuturisticUITheme.CyanGlow;
                _btnDownText.raycastTarget = false;
                if (fontAsset != null) _btnDownText.font = fontAsset;

                _btnDown = downGo.GetComponent<Button>();
                _btnDown.targetGraphic = downImg;
                _btnDown.onClick.AddListener(() => Step(1));
            }
            else
            {
                _btnDown = downTr.GetComponent<Button>();
                _btnDownText = downTr.GetComponentInChildren<TextMeshProUGUI>();
            }

            UpdateItemDisplays();
        }

        private void ApplyFont(TMP_FontAsset font)
        {
            if (font == null) return;
            if (_headerText != null) _headerText.font = font;
            if (_btnUpText != null) _btnUpText.font = font;
            if (_btnDownText != null) _btnDownText.font = font;
            foreach (var t in _itemTexts)
            {
                if (t != null) t.font = font;
            }
        }

        private TMP_FontAsset ResolveFontAsset()
        {
            if (targetDropdown != null && targetDropdown.captionText != null && targetDropdown.captionText.font != null)
                return targetDropdown.captionText.font;
            if (targetDropdown != null && targetDropdown.itemText != null && targetDropdown.itemText.font != null)
                return targetDropdown.itemText.font;

            // シーン内の既存 TMP_Text から取得
            var anyTmp = FindObjectsOfType<TextMeshProUGUI>(true);
            foreach (var t in anyTmp)
            {
                if (t.font != null && t.font.name.Contains("NotoSans"))
                    return t.font;
            }
            if (anyTmp.Length > 0 && anyTmp[0].font != null)
                return anyTmp[0].font;

            return TMP_Settings.defaultFontAsset;
        }
    }
}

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
    /// TMP_Dropdown と完全同期するドラム／ホイール式ロールピッカー。
    /// 上下スワイプで慣性回転し、中央の項目にスナップする。
    /// 既存のロジック（ARNavigationManager_snap）側の Dropdown.value を直接読み書きするため非破壊で導入可能。
    /// </summary>
    public class RollPickerUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [Header("Target Dropdown")]
        public TMP_Dropdown targetDropdown;

        [Header("Label")]
        public string headerLabel = "";

        [Header("Wheel Appearance")]
        public float itemHeight = 36f;
        public int visibleHalfCount = 2; // 中央の上2行・下2行（計5行表示）
        public float snapSpeed = 16f;

        private List<string> _options = new List<string>();
        private int _selectedIndex = 0;
        private float _scrollPos = 0f; // float単位のインデックス位置
        private float _velocity = 0f;
        private bool _isDragging = false;
        private bool _isInitialized = false;

        private RectTransform _container;
        private List<TMP_Text> _itemTexts = new List<TMP_Text>();
        private Image _bgFrame;
        private Image _centerIndicator;
        private TMP_Text _headerText;
        private bool _isHighlighted = true;

        void Awake()
        {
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

            // ドロップダウン本体の標準ポップアップは非表示にする
            var dropImage = targetDropdown.GetComponent<Image>();
            if (dropImage != null) dropImage.enabled = false;
            // ドロップダウンのクリックによるデフォルトテンプレート展開を防止
            targetDropdown.interactable = false;

            _options.Clear();
            foreach (var opt in targetDropdown.options)
            {
                _options.Add(opt.text);
            }

            _selectedIndex = Mathf.Clamp(targetDropdown.value, 0, Mathf.Max(0, _options.Count - 1));
            _scrollPos = _selectedIndex;
            _velocity = 0f;

            // 外部からの value 変更を監視するリスナー
            targetDropdown.onValueChanged.RemoveListener(OnExternalDropdownChanged);
            targetDropdown.onValueChanged.AddListener(OnExternalDropdownChanged);

            _isInitialized = true;
            UpdateItemDisplays();
        }

        private void OnExternalDropdownChanged(int newValue)
        {
            if (_isDragging) return;
            if (newValue != _selectedIndex)
            {
                _selectedIndex = Mathf.Clamp(newValue, 0, Mathf.Max(0, _options.Count - 1));
                // スムーズにスクロールさせる
                _velocity = (_selectedIndex - _scrollPos) * 10f;
            }
        }

        /// <summary>
        /// 選択中のモードに応じてシアン強調 / 減光を切り替える
        /// </summary>
        public void SetHighlightState(bool highlighted)
        {
            _isHighlighted = highlighted;
            if (_bgFrame != null)
            {
                _bgFrame.sprite = FuturisticUITheme.GetInputBoxSprite(active: highlighted);
                _bgFrame.color = new Color(1f, 1f, 1f, highlighted ? 1.0f : 0.40f);
            }
            if (_centerIndicator != null)
            {
                _centerIndicator.color = highlighted ? FuturisticUITheme.CyanPrimary : FuturisticUITheme.SlateBorder;
            }
            if (_headerText != null)
            {
                _headerText.color = highlighted ? FuturisticUITheme.CyanGlow : FuturisticUITheme.TextDim;
            }
            UpdateItemDisplays();
        }

        void Update()
        {
            if (!_isInitialized || _options.Count == 0) return;

            // 外部で targetDropdown の options や value が直接変わった場合の同期
            if (targetDropdown != null && targetDropdown.value != _selectedIndex && !_isDragging)
            {
                _selectedIndex = Mathf.Clamp(targetDropdown.value, 0, _options.Count - 1);
            }

            if (!_isDragging)
            {
                // 慣性スクロール
                if (Mathf.Abs(_velocity) > 0.01f)
                {
                    _scrollPos += _velocity * Time.unscaledDeltaTime;
                    _velocity = Mathf.Lerp(_velocity, 0f, Time.unscaledDeltaTime * 8f);

                    // 端でバウンド
                    if (_scrollPos < 0f)
                    {
                        _scrollPos = Mathf.Lerp(_scrollPos, 0f, Time.unscaledDeltaTime * 12f);
                        _velocity *= 0.5f;
                    }
                    else if (_scrollPos > _options.Count - 1)
                    {
                        _scrollPos = Mathf.Lerp(_scrollPos, _options.Count - 1, Time.unscaledDeltaTime * 12f);
                        _velocity *= 0.5f;
                    }
                }
                else
                {
                    // 最寄りインデックスへのスナップ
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
                // TMP_Dropdown の value 変更時にイベントを確実に発火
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
            // 縦ドラッグ量をインデックス差分に変換（指を上に動かすと正の方向へ回転）
            float deltaIndex = -eventData.delta.y / itemHeight;
            _scrollPos += deltaIndex;
            _velocity = -eventData.delta.y / (itemHeight * Mathf.Max(0.001f, Time.unscaledDeltaTime));
            _velocity = Mathf.Clamp(_velocity, -35f, 35f);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _isDragging = false;
        }

        /// <summary>
        /// 上下項目をタップしたときに1行分ステップ送り
        /// </summary>
        public void StepScroll(int step)
        {
            int targetIdx = Mathf.Clamp(_selectedIndex + step, 0, _options.Count - 1);
            _selectedIndex = targetIdx;
            _velocity = (_selectedIndex - _scrollPos) * 15f;
        }

        private void UpdateItemDisplays()
        {
            int totalSlots = visibleHalfCount * 2 + 1;
            int centerSlot = visibleHalfCount;

            for (int i = 0; i < totalSlots; i++)
            {
                int offsetFromCenter = i - centerSlot; // -2, -1, 0, +1, +2
                float itemVirtualIndex = _scrollPos + offsetFromCenter;
                int intIndex = Mathf.RoundToInt(itemVirtualIndex);

                TMP_Text txt = _itemTexts[i];
                if (intIndex >= 0 && intIndex < _options.Count)
                {
                    txt.text = _options[intIndex];
                    float dist = Mathf.Abs(itemVirtualIndex - intIndex); // 0.0〜0.5
                    float distFromCenter = Mathf.Abs(_scrollPos - intIndex);

                    // 中央に近いほど大きく・明るく
                    float scaleFactor = Mathf.Lerp(1.0f, 0.78f, Mathf.Clamp01(distFromCenter / (visibleHalfCount + 0.5f)));
                    float alphaFactor = Mathf.Lerp(1.0f, 0.25f, Mathf.Clamp01(distFromCenter / (visibleHalfCount + 0.2f)));

                    if (!_isHighlighted) alphaFactor *= 0.45f;

                    txt.transform.localScale = Vector3.one * scaleFactor;
                    Color c = (distFromCenter < 0.5f && _isHighlighted) ? FuturisticUITheme.TextWhite : FuturisticUITheme.TextDim;
                    c.a *= alphaFactor;
                    txt.color = c;
                    txt.fontStyle = (distFromCenter < 0.5f) ? FontStyles.Bold : FontStyles.Normal;
                }
                else
                {
                    txt.text = "";
                }

                // Y位置の更新（ロールの上下配置）
                float yPos = -offsetFromCenter * itemHeight;
                // スクロールの端数オフセットを反映
                float frac = (_scrollPos - Mathf.Floor(_scrollPos));
                txt.rectTransform.anchoredPosition = new Vector2(0f, yPos);
            }
        }

        private void EnsureHierarchy()
        {
            var rt = GetComponent<RectTransform>();
            if (rt == null) rt = gameObject.AddComponent<RectTransform>();

            // 背景フレーム
            _bgFrame = GetComponent<Image>();
            if (_bgFrame == null) _bgFrame = gameObject.AddComponent<Image>();
            _bgFrame.sprite = FuturisticUITheme.GetInputBoxSprite(active: true);
            _bgFrame.type = Image.Type.Sliced;
            _bgFrame.color = Color.white;

            // 中央インジケーター（選択行のシアンバー）
            Transform indTr = transform.Find("CenterIndicator");
            if (indTr == null)
            {
                var indGo = new GameObject("CenterIndicator", typeof(RectTransform), typeof(Image));
                indGo.transform.SetParent(transform, false);
                indTr = indGo.transform;
                var indRt = indGo.GetComponent<RectTransform>();
                indRt.anchorMin = new Vector2(0.05f, 0.5f);
                indRt.anchorMax = new Vector2(0.95f, 0.5f);
                indRt.sizeDelta = new Vector2(0f, itemHeight);
                indRt.anchoredPosition = Vector2.zero;

                _centerIndicator = indGo.GetComponent<Image>();
                _centerIndicator.sprite = FuturisticUITheme.GetRoundedBorderSprite(radius: 6, borderWidth: 1,
                    fillColor: new Color(0.00f, 0.40f, 0.65f, 0.25f), borderColor: FuturisticUITheme.CyanPrimary);
                _centerIndicator.type = Image.Type.Sliced;
                _centerIndicator.raycastTarget = false;
            }
            else
            {
                _centerIndicator = indTr.GetComponent<Image>();
            }

            // ヘッダーラベル（例: "速度", "到着時刻"）
            Transform headTr = transform.Find("HeaderLabel");
            if (!string.IsNullOrEmpty(headerLabel))
            {
                if (headTr == null)
                {
                    var headGo = new GameObject("HeaderLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
                    headGo.transform.SetParent(transform, false);
                    var headRt = headGo.GetComponent<RectTransform>();
                    headRt.anchorMin = new Vector2(0f, 1f);
                    headRt.anchorMax = new Vector2(1f, 1f);
                    headRt.pivot = new Vector2(0.5f, 0f);
                    headRt.anchoredPosition = new Vector2(0f, 4f);
                    headRt.sizeDelta = new Vector2(0f, 20f);

                    _headerText = headGo.GetComponent<TextMeshProUGUI>();
                    _headerText.text = headerLabel;
                    _headerText.fontSize = 14;
                    _headerText.alignment = TextAlignmentOptions.Center;
                    _headerText.color = FuturisticUITheme.CyanGlow;
                    _headerText.raycastTarget = false;
                }
            }

            // スロットコンテナ
            Transform contTr = transform.Find("SlotsContainer");
            if (contTr == null)
            {
                var contGo = new GameObject("SlotsContainer", typeof(RectTransform));
                contGo.transform.SetParent(transform, false);
                _container = contGo.GetComponent<RectTransform>();
                _container.anchorMin = Vector2.zero;
                _container.anchorMax = Vector2.one;
                _container.offsetMin = Vector2.zero;
                _container.offsetMax = Vector2.zero;
            }
            else
            {
                _container = contTr.GetComponent<RectTransform>();
            }

            // アイテムテキスト行（5行分）の生成
            int totalSlots = visibleHalfCount * 2 + 1;
            while (_itemTexts.Count < totalSlots)
            {
                int idx = _itemTexts.Count;
                Transform slotTr = _container.Find($"Slot_{idx}");
                TextMeshProUGUI tmp;
                if (slotTr == null)
                {
                    var slotGo = new GameObject($"Slot_{idx}", typeof(RectTransform), typeof(TextMeshProUGUI));
                    slotGo.transform.SetParent(_container, false);
                    var slotRt = slotGo.GetComponent<RectTransform>();
                    slotRt.anchorMin = new Vector2(0.05f, 0.5f);
                    slotRt.anchorMax = new Vector2(0.95f, 0.5f);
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
                _itemTexts.Add(tmp);
            }
        }
    }
}

using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ARSpeedGuide.UI
{
    /// <summary>
    /// ボタンに近未来風の角丸シアン枠線・半透明スタイルと、
    /// 押下時の微細なスケール・明度アニメーションを付与するコンポーネント。
    /// </summary>
    [RequireComponent(typeof(Button))]
    public class FuturisticButtonFX : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [Header("Animation Settings")]
        [Tooltip("押下時のスケール倍率（0.95 = 5%縮小）")]
        public float pressScale = 0.95f;
        [Tooltip("アニメーションの滑らかさ（秒）")]
        public float animDuration = 0.08f;

        private Button _button;
        private Image _bgImage;
        private TMP_Text _buttonText;
        private Vector3 _originalScale = Vector3.one;
        private Coroutine _scaleCoroutine;
        private bool _isPressed = false;
        private bool _isHovered = false;
        private bool _isOrange = false;

        void Awake()
        {
            _button = GetComponent<Button>();
            _bgImage = GetComponent<Image>();
            _buttonText = GetComponentInChildren<TMP_Text>();
            _originalScale = transform.localScale;

            ApplyThemeStyle();
        }

        void OnEnable()
        {
            transform.localScale = _originalScale;
            UpdateVisualState();
        }

        /// <summary>
        /// 近未来系サイバースタイルをボタンに適用
        /// </summary>
        public void ApplyThemeStyle()
        {
            if (_button == null) _button = GetComponent<Button>();
            if (_bgImage == null) _bgImage = GetComponent<Image>();

            if (_bgImage != null)
            {
                _bgImage.sprite = FuturisticUITheme.GetButtonSprite(highlighted: false);
                _bgImage.type = Image.Type.Sliced;
                _bgImage.color = Color.white; // スプライト内の色をそのまま表示
            }

            // uGUI標準のTransitionはColorTintのままでもいいが、手続き型スプライトが映えるように調整
            _button.transition = Selectable.Transition.None;

            if (_buttonText != null)
            {
                _buttonText.color = FuturisticUITheme.TextWhite;
                _buttonText.fontStyle = FontStyles.Bold;
            }
        }

        void Update()
        {
            // interactable の変化を検知して見た目を同期
            if (_button != null)
            {
                bool interactable = _button.interactable;
                float targetAlpha = interactable ? 1.0f : 0.40f;
                if (_bgImage != null && Mathf.Abs(_bgImage.color.a - targetAlpha) > 0.05f)
                {
                    _bgImage.color = new Color(1f, 1f, 1f, targetAlpha);
                    if (_buttonText != null)
                    {
                        Color tc = FuturisticUITheme.TextWhite;
                        tc.a = targetAlpha;
                        _buttonText.color = tc;
                    }
                }
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_button == null || !_button.interactable) return;
            _isPressed = true;
            StartScaleAnim(_originalScale * pressScale);
            UpdateVisualState();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_button == null || !_button.interactable) return;
            _isPressed = false;
            StartScaleAnim(_isHovered ? _originalScale * 1.02f : _originalScale);
            UpdateVisualState();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_button == null || !_button.interactable) return;
            _isHovered = true;
            if (!_isPressed)
                StartScaleAnim(_originalScale * 1.02f);
            UpdateVisualState();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_button == null || !_button.interactable) return;
            _isHovered = false;
            if (!_isPressed)
                StartScaleAnim(_originalScale);
            UpdateVisualState();
        }

        /// <summary>
        /// アクセントカラー（シアン／オレンジ）を切り替え
        /// </summary>
        public void SetThemeColor(bool isOrange)
        {
            _isOrange = isOrange;
            UpdateVisualState();
        }

        private void UpdateVisualState()
        {
            if (_bgImage == null) return;
            bool high = _isPressed || _isHovered;
            _bgImage.sprite = FuturisticUITheme.GetButtonSprite(highlighted: high, isOrange: _isOrange);
        }

        private void StartScaleAnim(Vector3 target)
        {
            if (_scaleCoroutine != null) StopCoroutine(_scaleCoroutine);
            _scaleCoroutine = StartCoroutine(ScaleRoutine(target));
        }

        private IEnumerator ScaleRoutine(Vector3 target)
        {
            Vector3 start = transform.localScale;
            float elapsed = 0f;
            while (elapsed < animDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / animDuration);
                transform.localScale = Vector3.Lerp(start, target, t);
                yield return null;
            }
            transform.localScale = target;
            _scaleCoroutine = null;
        }
    }
}

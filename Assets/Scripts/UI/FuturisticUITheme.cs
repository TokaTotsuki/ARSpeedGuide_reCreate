using System.Collections.Generic;
using UnityEngine;

namespace ARSpeedGuide.UI
{
    /// <summary>
    /// 近未来系（サイバー・ミニマルHUD）の共通カラーパレットと
    /// 外部画像不要の手続き型9スライススプライト生成ユーティリティ。
    /// </summary>
    public static class FuturisticUITheme
    {
        // ─── カラーパレット ──────────────────────────────────────────
        // AR映像を邪魔しない高コントラスト・半透明ダーク背景
        public static readonly Color BgDark          = new Color(0.04f, 0.08f, 0.14f, 0.75f); // #0A1424 (Alpha 75%)
        public static readonly Color BgDarkPanel     = new Color(0.06f, 0.12f, 0.20f, 0.85f); // #0F1F33 (Alpha 85%)
        public static readonly Color BgDarkInput     = new Color(0.03f, 0.06f, 0.10f, 0.90f);

        // サイバーシアン（道案内モード用メインアクセント）
        public static readonly Color CyanPrimary     = new Color(0.00f, 0.83f, 1.00f, 0.85f); // #00D4FF
        public static readonly Color CyanGlow        = new Color(0.20f, 0.90f, 1.00f, 1.00f);
        public static readonly Color CyanDim         = new Color(0.00f, 0.50f, 0.70f, 0.40f);

        // サイバーオレンジ（時間厳守モード用メインアクセント）
        public static readonly Color OrangePrimary   = new Color(1.00f, 0.55f, 0.05f, 0.90f); // #FF8C0D
        public static readonly Color OrangeGlow      = new Color(1.00f, 0.72f, 0.20f, 1.00f);
        public static readonly Color OrangeDim       = new Color(0.70f, 0.35f, 0.00f, 0.40f);

        // サブアクセント
        public static readonly Color SlateBorder     = new Color(0.15f, 0.25f, 0.38f, 0.60f); // 非選択・無効時
        public static readonly Color TextWhite       = new Color(0.95f, 0.98f, 1.00f, 1.00f);
        public static readonly Color TextDim         = new Color(0.50f, 0.65f, 0.78f, 0.70f);
        public static readonly Color TextSubtle      = new Color(0.35f, 0.48f, 0.60f, 0.45f);

        // スプライトキャッシュ（GC抑止）
        private static readonly Dictionary<string, Sprite> _spriteCache = new Dictionary<string, Sprite>();

        /// <summary>
        /// 手続き型で角丸＋枠線付きの9スライス対応スプライトを生成・キャッシュして返す。
        /// 外部画像ファイルが一切不要で、実行時やエディタ上で即座に利用可能。
        /// </summary>
        public static Sprite GetRoundedBorderSprite(int radius = 16, int borderWidth = 2, Color? fillColor = null, Color? borderColor = null)
        {
            Color fill = fillColor ?? Color.white;
            Color border = borderColor ?? Color.white;

            string key = $"R{radius}_B{borderWidth}_{fill.GetHashCode()}_{border.GetHashCode()}";
            if (_spriteCache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            int size = radius * 2 + 8; // 中心に引き伸ばし領域を確保
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.name = $"Procedural_RoundBorder_{key}";
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color[] pixels = new Color[size * size];
            float r = radius;
            float rInner = Mathf.Max(0.5f, radius - borderWidth);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // 4隅の最近接コーナー中心からの距離
                    float cx = (x < radius) ? radius : (x >= size - radius ? (size - 1 - radius) : x);
                    float cy = (y < radius) ? radius : (y >= size - radius ? (size - 1 - radius) : y);

                    // コーナー領域のみ円形距離を評価
                    bool isCornerX = (x < radius || x >= size - radius);
                    bool isCornerY = (y < radius || y >= size - radius);

                    float dist = 0f;
                    if (isCornerX && isCornerY)
                    {
                        float dx = x - cx;
                        float dy = y - cy;
                        dist = Mathf.Sqrt(dx * dx + dy * dy);
                    }
                    else
                    {
                        // 辺の領域
                        dist = 0f;
                    }

                    Color pixelColor = Color.clear;

                    if (isCornerX && isCornerY)
                    {
                        if (dist <= rInner)
                        {
                            pixelColor = fill;
                        }
                        else if (dist <= r)
                        {
                            float alpha = Mathf.Clamp01(r - dist + 0.5f);
                            pixelColor = border;
                            pixelColor.a *= alpha;
                        }
                    }
                    else
                    {
                        // 辺のボーダー判定
                        bool isBorderEdge = (x < borderWidth || x >= size - borderWidth || y < borderWidth || y >= size - borderWidth);
                        pixelColor = isBorderEdge ? border : fill;
                    }

                    pixels[y * size + x] = pixelColor;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            // 9-slice: L, B, R, T
            Vector4 borderVector = new Vector4(radius, radius, radius, radius);
            Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, borderVector);
            _spriteCache[key] = sprite;
            return sprite;
        }

        /// <summary>
        /// 左端にアクセントバー（縦ライン）が付いた半透明HUDカード用スプライト
        /// </summary>
        public static Sprite GetHudCardSprite()
        {
            return GetRoundedBorderSprite(radius: 12, borderWidth: 1, fillColor: BgDark, borderColor: SlateBorder);
        }

        /// <summary>
        /// ボタン用（シアン／オレンジ枠＋半透明ダーク背景）
        /// </summary>
        public static Sprite GetButtonSprite(bool highlighted = false, bool isOrange = false)
        {
            Color primary = isOrange ? OrangePrimary : CyanPrimary;
            Color glow = isOrange ? OrangeGlow : CyanGlow;
            Color fillHighlight = isOrange ? new Color(0.35f, 0.16f, 0.02f, 0.85f) : new Color(0.00f, 0.20f, 0.35f, 0.85f);

            Color border = highlighted ? glow : primary;
            Color fill = highlighted ? fillHighlight : BgDarkPanel;
            return GetRoundedBorderSprite(radius: 14, borderWidth: 2, fillColor: fill, borderColor: border);
        }

        /// <summary>
        /// 入力欄・ピッカー枠用（シアン／オレンジ枠）
        /// </summary>
        public static Sprite GetInputBoxSprite(bool active = false, bool isOrange = false)
        {
            Color primary = isOrange ? OrangePrimary : CyanPrimary;
            Color border = active ? primary : SlateBorder;
            return GetRoundedBorderSprite(radius: 10, borderWidth: active ? 2 : 1, fillColor: BgDarkInput, borderColor: border);
        }
    }
}

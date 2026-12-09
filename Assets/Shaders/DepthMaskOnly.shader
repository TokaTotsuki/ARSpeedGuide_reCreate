Shader "ARSpeedGuide/DepthMaskOnly"
{
    // 色は一切描画せず、深度バッファのみ書き込む「オクルージョン専用」シェーダー。
    // ARCore Streetscape Geometry（建物・地形メッシュ）に適用すると、
    // その背後にあるUFO等の3Dオブジェクトが自然に隠れる（現実のカメラ映像はそのまま見える）。
    SubShader
    {
        Tags { "Queue"="Geometry-10" "RenderType"="Opaque" "IgnoreProjector"="True" }
        ColorMask 0
        ZWrite On
        ZTest LEqual
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                return fixed4(0, 0, 0, 0);
            }
            ENDCG
        }
    }
}

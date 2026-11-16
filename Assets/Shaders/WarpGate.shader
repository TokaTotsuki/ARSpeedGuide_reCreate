Shader "ARSpeedGuide/WarpGate"
{
    Properties
    {
        _Color      ("Ring Color",  Color)  = (0.3, 0.8, 1, 1)
        _Color2     ("Core Color",  Color)  = (0.8, 0.4, 1, 1)
        _Intensity  ("Intensity",   Float)  = 2.0
        _RingWidth  ("Ring Width",  Float)  = 0.08
        _Speed      ("Spin Speed",  Float)  = 1.0
    }

    // 1) Universal Render Pipeline (URP) 用 SubShader
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent"
               "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            half4  _Color, _Color2;
            float  _Intensity, _RingWidth, _Speed;

            struct Attributes { float4 posOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings   { float4 posCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.posCS = TransformObjectToHClip(i.posOS.xyz);
                o.uv    = i.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv  = i.uv - 0.5;      // 中心基準
                float  r   = length(uv);
                float  ang = atan2(uv.y, uv.x) + _Time.y * _Speed;

                // リング本体
                float ring = smoothstep(_RingWidth, 0.0, abs(r - 0.42));

                // 渦巻きノイズ
                float swirl = sin(ang * 6.0 + r * 20.0 - _Time.y * 4.0) * 0.5 + 0.5;
                float core  = smoothstep(0.3, 0.0, r) * swirl;

                half4 col = lerp(_Color, _Color2, core) * _Intensity;
                col.a     = saturate(ring + core * 0.6);
                return col;
            }
            ENDHLSL
        }
    }

    // 2) Built-in Render Pipeline 用フォールバック SubShader（現在のプロジェクト設定と互換）
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            fixed4 _Color2;
            float  _Intensity;
            float  _RingWidth;
            float  _Speed;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv  = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv  = i.uv - 0.5;      // 中心基準
                float  r   = length(uv);
                float  ang = atan2(uv.y, uv.x) + _Time.y * _Speed;

                // リング本体
                float ring = smoothstep(_RingWidth, 0.0, abs(r - 0.42));

                // 渦巻きノイズ
                float swirl = sin(ang * 6.0 + r * 20.0 - _Time.y * 4.0) * 0.5 + 0.5;
                float core  = smoothstep(0.3, 0.0, r) * swirl;

                float4 col = lerp(_Color, _Color2, core) * _Intensity;
                col.a      = saturate(ring + core * 0.6);
                return col;
            }
            ENDCG
        }
    }
}

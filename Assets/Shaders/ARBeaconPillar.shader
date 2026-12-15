Shader "Custom/ARBeaconPillar"
{
    Properties
    {
        _TintColor ("Beacon Color", Color) = (0.2, 0.85, 1.0, 0.8)
        _TopColor ("Top Color", Color) = (0.1, 0.4, 1.0, 0.0)
        _PulseSpeed ("Pulse Speed", Float) = 2.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+500" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha One
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
                float localY : TEXCOORD1;
            };

            fixed4 _TintColor;
            fixed4 _TopColor;
            float _PulseSpeed;

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.localY = v.vertex.y; // -1 to +1 for default cylinder
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // normalized height: 0.0 (bottom) to 1.0 (top)
                float t = saturate((i.localY + 1.0) * 0.5);

                // Vertical gradient: bright at bottom, fading towards the sky
                fixed4 col = lerp(_TintColor, _TopColor, t);
                col.a *= (1.0 - t * 0.85);

                // Subtle pulsating intensity
                float pulse = 0.85 + 0.15 * sin(_Time.y * _PulseSpeed * 3.14159);
                col.rgb *= pulse;

                return col;
            }
            ENDCG
        }
    }
}

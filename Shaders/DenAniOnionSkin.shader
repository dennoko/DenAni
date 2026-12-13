// DenAni のオニオンスキン（前後のフレームの半透明の残像）。レンダーパイプラインに依存しない（UnityCG / Core RP のインクルードを使わず、
// 必要な行列だけを宣言する）。Graphics.DrawMesh から _Color（MaterialPropertyBlock）を指定して描く。
Shader "Hidden/DenAni/OnionSkin"
{
    Properties
    {
        _Color ("Color", Color) = (0.3, 0.55, 1.0, 0.3)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            float4x4 unity_ObjectToWorld;
            float4x4 unity_MatrixVP;
            float4 _Color;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float4 world = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0));
                o.pos = mul(unity_MatrixVP, world);
                o.normal = mul((float3x3)unity_ObjectToWorld, v.normal);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.normal + float3(0.0, 1e-5, 0.0));
                float shade = 0.65 + 0.35 * abs(n.y);
                return half4(_Color.rgb * shade, _Color.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

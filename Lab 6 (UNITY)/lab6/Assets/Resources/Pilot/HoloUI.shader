// HUD image that shows the hologram's render texture (screen-space overlay canvas): additive, so black is fully
// transparent and the hologram reads as pure light. Plain UnityCG (UI is drawn outside the HDRP passes).
Shader "Lab6/HoloUI"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" "CanUseSpriteAtlas" = "True" }
        Blend One One
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; };
            V vert(A a)
            {
                V o;
                o.pos = UnityObjectToClipPos(a.pos);
                o.uv = TRANSFORM_TEX(a.uv, _MainTex);
                o.col = a.col * _Color;
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float4 t = tex2D(_MainTex, i.uv);
                float3 c = t.rgb * i.col.rgb * i.col.a;
                return float4(c, saturate(max(c.r, max(c.g, c.b))));
            }
            ENDCG
        }
    }
}

// decodes a Unity lightmap (RGBM / dLDR / HDR) into plain linear colour for read-back
Shader "Hidden/LMDecode"
{
    Properties { _MainTex ("Tex", 2D) = "white" {} }
    SubShader
    {
        ZTest Always Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 frag (v2f_img i) : SV_Target
            {
                return float4(DecodeLightmap(tex2D(_MainTex, i.uv)), 1);
            }
            ENDCG
        }
    }
}

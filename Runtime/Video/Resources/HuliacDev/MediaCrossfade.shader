// MediaPlaylist 가 두 영상의 그림을 섞어 출력 RenderTexture에 그리는 셰이더. Graphics.Blit 으로만 씀.
// _MainTex(지금 영상)와 _NextTex(다음 영상)를 _Blend(0~1)로 섞고, _Flip 의 x·y 가 1이면 각 텍스처를 위아래 뒤집어 읽는다.
Shader "Hidden/HuliacDev/Video/MediaCrossfade"
{
    Properties
    {
        _MainTex ("Current", 2D) = "black" {}
        _NextTex ("Next", 2D) = "black" {}
        _Blend ("Blend", Range(0, 1)) = 0
        _Flip ("Flip (current, next)", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _NextTex;
            float _Blend;
            float4 _Flip;

            fixed4 frag(v2f_img i) : SV_Target
            {
                float2 uvCurrent = float2(i.uv.x, lerp(i.uv.y, 1.0 - i.uv.y, _Flip.x));
                float2 uvNext = float2(i.uv.x, lerp(i.uv.y, 1.0 - i.uv.y, _Flip.y));
                return lerp(tex2D(_MainTex, uvCurrent), tex2D(_NextTex, uvNext), _Blend);
            }
            ENDCG
        }
    }
}

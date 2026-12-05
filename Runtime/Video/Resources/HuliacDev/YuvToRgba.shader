// FFmpeg 백엔드가 올린 YUV 평면 텍스처를 RGBA RenderTexture로 바꾸는 셰이더. Graphics.Blit 으로만 씀.
// 평면 텍스처는 Direct3D 메모리 순서(첫 줄이 그림 위쪽)라 v 를 뒤집어 읽어, 결과 RenderTexture는 Unity 기준으로 바로 선다.
Shader "Hidden/HuliacDev/Video/YuvToRgba"
{
    Properties
    {
        _MainTex ("Y", 2D) = "black" {}
        _PlaneU ("U or UV", 2D) = "gray" {}
        _PlaneV ("V", 2D) = "gray" {}
        _PlaneA ("A", 2D) = "white" {}
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma multi_compile_local __ HV_SEMIPLANAR
            #pragma multi_compile_local __ HV_ALPHA
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _PlaneU;
            sampler2D _PlaneV;
            sampler2D _PlaneA;
            // x: Y 오프셋, y: Y 배율, z: 색차 오프셋, w: 색차 배율(제한 범위·전체 범위)
            float4 _HvRange;
            // R = Y + x·Cr, G = Y + y·Cb + z·Cr, B = Y + w·Cb (BT.601·709·2020)
            float4 _HvMatrix;
            // 10비트 이상 평면(값이 16비트 칸의 아래쪽 비트에 있음)을 0~1로 늘리는 배율
            float _HvBitScale;

            float3 SrgbToLinear(float3 c)
            {
                return c <= 0.04045 ? c / 12.92 : pow(max((c + 0.055) / 1.055, 0.0), 2.4);
            }

            float4 frag(v2f_img i) : SV_Target
            {
                float2 uv = float2(i.uv.x, 1.0 - i.uv.y);
                float y = tex2D(_MainTex, uv).r * _HvBitScale;
            #if HV_SEMIPLANAR
                float2 c = tex2D(_PlaneU, uv).rg * _HvBitScale;
            #else
                float2 c = float2(tex2D(_PlaneU, uv).r, tex2D(_PlaneV, uv).r) * _HvBitScale;
            #endif
                y = (y - _HvRange.x) * _HvRange.y;
                c = (c - _HvRange.z) * _HvRange.w;
                float3 rgb = saturate(float3(
                    y + _HvMatrix.x * c.y,
                    y + _HvMatrix.y * c.x + _HvMatrix.z * c.y,
                    y + _HvMatrix.w * c.x));
            #ifndef UNITY_COLORSPACE_GAMMA
                // Linear 프로젝트의 sRGB RenderTexture에 쓰므로 선형 값으로 바꿔 둠(읽을 때 다시 sRGB로 풀림).
                rgb = SrgbToLinear(rgb);
            #endif
                float a = 1.0;
            #if HV_ALPHA
                a = saturate(tex2D(_PlaneA, uv).r * _HvBitScale);
            #endif
                return float4(rgb, a);
            }
            ENDCG
        }
    }
}

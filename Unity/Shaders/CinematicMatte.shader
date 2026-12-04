// BEYOND THE FRAME — Cinematic Matte
// Drawn on a small inverted sphere that follows the XR camera. For every pixel it casts a ray
// from the current eye onto a world-space "screen" rectangle (the Director's Frame). Pixels whose
// ray passes through the rectangle are transparent; everything else is matte black. Because the
// ray starts at each eye, the frame has correct stereo depth: it reads as a real screen hanging
// in the world, and the 3D scene behind it keeps full parallax.
//
// Expansion = growing _HalfExtents and fading _Opacity (driven by CinematicFrameMatte.cs).
// The same shader with negative extents is used by ScreenFader.cs as a full-view fade.

Shader "BeyondTheFrame/CinematicMatte"
{
    Properties
    {
        _MatteColor ("Matte Color", Color) = (0,0,0,1)
        _BorderColor ("Border Color", Color) = (0.96,0.93,0.86,1)
        _HalfExtents ("Opening Half Extents (m)", Vector) = (1.7,0.71,0,0)
        _RefHalfExtents ("Reference Frame Half Extents (m)", Vector) = (1.7,0.71,0,0)
        _FrameOrigin ("Frame Origin (WS)", Vector) = (0,0,3,0)
        _FrameRight ("Frame Right (WS)", Vector) = (1,0,0,0)
        _FrameUp ("Frame Up (WS)", Vector) = (0,1,0,0)
        _FrameForward ("Frame Forward (WS)", Vector) = (0,0,1,0)
        _EdgeSoftness ("Edge Softness (m)", Float) = 0.004
        _BorderWidth ("Border Width (m)", Float) = 0.006
        _BorderAlpha ("Border Alpha", Range(0,1)) = 0.35
        _RefOutlineAlpha ("Reference Outline Alpha", Range(0,1)) = 0
        _Opacity ("Matte Opacity", Range(0,1)) = 1
        _InsideAlpha ("Inside Alpha (1 = opening closed)", Range(0,1)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+100"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CinematicMatte"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Front

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _MatteColor;
                half4 _BorderColor;
                float4 _HalfExtents;
                float4 _RefHalfExtents;
                float4 _FrameOrigin;
                float4 _FrameRight;
                float4 _FrameUp;
                float4 _FrameForward;
                float _EdgeSoftness;
                float _BorderWidth;
                float _BorderAlpha;
                float _RefOutlineAlpha;
                float _Opacity;
                float _InsideAlpha;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            // Signed distance (metres, on the frame plane) to a rectangle edge. < 0 = inside.
            float RectSDF (float2 p, float2 halfExtents)
            {
                float2 d = abs(p) - halfExtents;
                return max(d.x, d.y);
            }

            // 1 on a thin line centred on sdf == 0.
            float LineMask (float sdf, float width, float soft)
            {
                return 1.0 - smoothstep(width * 0.5, width * 0.5 + soft, abs(sdf));
            }

            // Straight-alpha "over" compositing.
            void Over (inout float4 dst, float3 c, float a)
            {
                float outA = a + dst.a * (1.0 - a);
                dst.rgb = outA > 1e-5 ? (c * a + dst.rgb * dst.a * (1.0 - a)) / outA : dst.rgb;
                dst.a = outA;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float soft = max(_EdgeSoftness, 1e-5);
                float3 ro = GetCameraPositionWS();          // per-eye in single-pass instanced
                float3 rd = normalize(i.positionWS - ro);
                float3 fwd = _FrameForward.xyz;

                float matte = 1.0;
                float border = 0.0;
                float refLine = 0.0;

                float denom = dot(rd, fwd);
                if (denom > 1e-4)
                {
                    float t = dot(_FrameOrigin.xyz - ro, fwd) / denom;
                    if (t > 0.0)
                    {
                        float3 rel = ro + rd * t - _FrameOrigin.xyz;
                        float2 p = float2(dot(rel, _FrameRight.xyz), dot(rel, _FrameUp.xyz));

                        float sdf = RectSDF(p, _HalfExtents.xy);
                        matte  = smoothstep(-soft, soft, sdf);
                        border = LineMask(sdf - _BorderWidth * 0.5, _BorderWidth, soft) * _BorderAlpha;
                        refLine = LineMask(RectSDF(p, _RefHalfExtents.xy), _BorderWidth, soft) * _RefOutlineAlpha;
                    }
                }

                float4 col = float4(0, 0, 0, 0);
                // _InsideAlpha lets the opening itself be covered (phone view) and faded in.
                Over(col, _MatteColor.rgb, lerp(_InsideAlpha, 1.0, matte) * _Opacity);
                Over(col, _BorderColor.rgb, border * _Opacity);
                Over(col, _BorderColor.rgb, refLine);
                return half4(col.rgb, col.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}

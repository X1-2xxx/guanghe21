Shader "Game/2D/Tutorial Alpha Band Outline"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        _Width("Inner Outline Width (pixels)", Range(0,24)) = 3
        [HDR] _EdgeColor("Inner Outline Color", Color) = (0.12,0.9,1.2,1)

        [Header(Outer Irregular Outline)]
        [HDR] _OuterColor("Outer Color", Color) = (1,0.58,0.16,1)
        _OuterDistanceTex("Outline Distance Map", 2D) = "gray" {}
        _OuterNoiseTex("Rough Edge Texture", 2D) = "white" {}
        _DistanceRange("Distance Map Range (pixels)", Range(8,128)) = 96
        _OuterOffset("Gap After Inner Outline (pixels)", Range(0,32)) = 2
        _OuterWidth("Outer Width (pixels)", Range(0,32)) = 5
        _OuterInwardExtend("Outer Outline Inward Extension (pixels)", Range(0,32)) = 0
        _OuterRoughness("Irregular Edge Amount (pixels)", Range(0,12)) = 1.5
        _OuterNoiseScale("Texture Scale", Range(1,64)) = 1.5
        _OuterNoiseOffsetX("Texture Position X", Range(-2,2)) = 0
        _OuterNoiseOffsetY("Texture Position Y", Range(-2,2)) = 0
        _OuterNoiseStrength("Texture Breakup", Range(0,1)) = 0

        [Header(Traveling Edge Highlight)]
        _TraceLength("Moving Line Length (edge fraction)", Range(0.01,0.5)) = 0.12
        _TraceSpeed("Moving Line Speed", Range(0,2)) = 0.25
        _TraceBrightness("Moving Line Contrast", Range(0,3)) = 1.5
        _TraceSoftness("Line End Softness", Range(0.002,0.12)) = 0.025
        _TraceStart("Path Start Position", Range(0,1)) = 0

        [Header(Dashed Outer Outline)]
        [Toggle] _DashEnabled("Enable Dashed Outline", Float) = 0
        _DashCount("Dash Count", Range(4,64)) = 24
        _DashDuty("Dash Length Ratio", Range(0.05,0.95)) = 0.55
        _DashSoftness("Dash End Softness", Range(0.001,0.1)) = 0.01
        _DashSpeed("Dash Flow Speed", Range(-1,1)) = 0.15

        [HideInInspector] _RendererColor("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _AlphaTex("External Alpha", 2D) = "white" {}
        [HideInInspector] _EnableExternalAlpha("Enable External Alpha", Float) = 0
        [HideInInspector] _ZWrite("ZWrite", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "CanUseSpriteAtlas" = "True"
            "IgnoreProjector" = "True"
        }

        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Tags { "LightMode" = "Universal2D" }

            HLSLPROGRAM
            #pragma vertex OutlineVertex
            #pragma fragment OutlineFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ SKINNED_SPRITE

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                COMMON_2D_LIT_OUTPUTS
                half4 color : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Lit2DCommon.hlsl"

            TEXTURE2D(_OuterDistanceTex);
            SAMPLER(sampler_OuterDistanceTex);
            TEXTURE2D(_OuterNoiseTex);
            SAMPLER(sampler_OuterNoiseTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _EdgeColor;
                half4 _OuterColor;
                float _Width;
                float _DistanceRange;
                float _OuterOffset;
                float _OuterWidth;
                float _OuterInwardExtend;
                float _OuterRoughness;
                float _OuterNoiseScale;
                float _OuterNoiseOffsetX;
                float _OuterNoiseOffsetY;
                float _OuterNoiseStrength;
                float _TraceLength;
                float _TraceSpeed;
                float _TraceBrightness;
                float _TraceSoftness;
                float _TraceStart;
                float _DashEnabled;
                float _DashCount;
                float _DashDuty;
                float _DashSoftness;
                float _DashSpeed;
            CBUFFER_END

            Varyings OutlineVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);

                Varyings output = CommonLitVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            half4 OutlineFragment(Varyings input) : SV_Target
            {
                half4 source = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half4 sprite = source * input.color;

                // Build two adjacent, independently colored outline bands from the same SDF.
                float distanceSample = SAMPLE_TEXTURE2D(
                    _OuterDistanceTex, sampler_OuterDistanceTex, input.uv).r;
                float signedDistance = (distanceSample * 2.0 - 1.0) * _DistanceRange;
                float outside = step(0.0, signedDistance);
                float innerBand = smoothstep(-0.5, 0.5, signedDistance)
                    * (1.0 - smoothstep(_Width - 0.5, _Width + 0.5, signedDistance));
                innerBand *= outside;

                float2 noiseUV = input.uv * _OuterNoiseScale
                    + float2(_OuterNoiseOffsetX, _OuterNoiseOffsetY);
                float noise = SAMPLE_TEXTURE2D(
                    _OuterNoiseTex, sampler_OuterNoiseTex, frac(noiseUV)).r;
                float roughOffset = (noise * 2.0 - 1.0) * _OuterRoughness;
                float outerBase = max(_Width, _Width + _OuterOffset + roughOffset);
                float outerEnd = outerBase + _OuterWidth;
                // At zero extension, start remains at outerBase (full original band).
                // Increasing the slider moves only the inner edge inward; clamp it so
                // the band never collapses if the slider exceeds its width.
                float outerStart = min(outerBase - _OuterInwardExtend, outerEnd - 0.5);
                float outerBand = smoothstep(outerStart - 0.5, outerStart + 0.5, signedDistance)
                    * (1.0 - smoothstep(outerEnd - 0.5, outerEnd + 0.5, signedDistance));
                float textureMask = smoothstep(0.08, 0.92, noise);
                outerBand *= lerp(1.0, textureMask, _OuterNoiseStrength);

                // A short highlight travels around the same contour and keeps the
                // outer outline's hue; only its brightness changes while passing.
                float2 fromCenter = input.uv - float2(0.5, 0.5);
                float edgeAngle = atan2(fromCenter.y, fromCenter.x) * 0.15915494 + 0.5;
                float tracePhase = frac(edgeAngle + _TraceStart - _Time.y * _TraceSpeed);
                float traceTail = smoothstep(0.0, _TraceSoftness, tracePhase);
                float traceHead = 1.0 - smoothstep(
                    _TraceLength - _TraceSoftness, _TraceLength, tracePhase);
                float trace = outerBand * traceTail * traceHead;

                // Scroll the dash pattern around the closed contour coordinate.
                float dashPhase = frac((edgeAngle + _TraceStart - _Time.y * _DashSpeed) * _DashCount);
                float dashOn = smoothstep(0.0, _DashSoftness, dashPhase)
                    * (1.0 - smoothstep(_DashDuty, _DashDuty + _DashSoftness, dashPhase));
                outerBand *= lerp(1.0, dashOn, saturate(_DashEnabled));
                trace *= lerp(1.0, dashOn, saturate(_DashEnabled));

                half innerCoverage = (half)(innerBand * _EdgeColor.a);
                half outerCoverage = (half)(outerBand * _OuterColor.a);
                half3 color = lerp(sprite.rgb, _EdgeColor.rgb * input.color.rgb, innerCoverage);
                color = lerp(color, _OuterColor.rgb * input.color.rgb, outerCoverage);
                half traceCoverage = (half)(trace * _TraceBrightness * _OuterColor.a);
                color = lerp(color, _EdgeColor.rgb * input.color.rgb,
                    saturate(traceCoverage * _EdgeColor.a));
                half alpha = max(sprite.a, max(innerCoverage, outerCoverage));
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    Fallback "Universal Render Pipeline/2D/Sprite-Unlit-Default"
}

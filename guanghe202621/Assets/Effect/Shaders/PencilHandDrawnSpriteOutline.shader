Shader "Game/2D/Pencil Hand-Drawn Outline"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        _MaskTex("Mask", 2D) = "white" {}
        _NormalMap("Normal Map", 2D) = "bump" {}

        [Header(Pencil Outline)]
        [HDR] _OutlineColor("Neon Stroke Color", Color) = (0.12,0.9,1.2,1)
        _OutlineWidth("Neon Stroke Width (pixels)", Range(0.5,80)) = 6
        _EdgeRoughness("Uneven Width", Range(0,1)) = 0.28
        _OutlineSDF("Outline Distance Map", 2D) = "gray" {}
        _DistanceRange("Distance Map Range (pixels)", Range(8,128)) = 96
        _PencilGrain("Pencil Grain (white marks on black)", 2D) = "black" {}
        _GlowGrain("Glow Edge Texture", 2D) = "white" {}
        [Toggle] _InvertGrain("Invert Grain (white marks on black)", Float) = 0
        _GrainScale("Grain Scale", Range(1,64)) = 3
        _GrainStrength("Grain Breakup", Range(0,1)) = 0.24
        _GrainCutoff("Grain Cutoff", Range(0,1)) = 0.12
        _GrainSoftness("Grain Softness", Range(0.01,1)) = 0.28
        _GlowGrainScale("Glow Edge Texture Scale", Range(1,64)) = 3
        _GlowGrainStrength("Glow Edge Texture Amount", Range(0,1)) = 0.35
        _GlowFlowDirection("Glow Flow Direction", Vector) = (1,0.35,0,0)
        _GlowFlowSpeed("Glow Flow Speed", Range(0,2)) = 0.25
        _EdgeFlowSpeed("Edge Flow Speed", Range(0,4)) = 1.2
        _EdgeFlowRepeats("Edge Flow Segments", Range(1,12)) = 3
        _EdgeFlowStrength("Edge Flow Strength", Range(0,1)) = 0.85
        _EdgeFlowSharpness("Edge Flow Sharpness", Range(1,12)) = 6
        _GlowPulseSpeed("Glow Breathing Speed", Range(0,4)) = 1.1
        _GlowPulseAmount("Glow Breathing Amount", Range(0,0.5)) = 0.18
        _GlowWaveSpeed("Outward Wave Speed", Range(0,2)) = 0.55
        _GlowWaveStrength("Outward Wave Strength", Range(0,1)) = 0.22
        _GlowWaveWidth("Outward Wave Width (pixels)", Range(1,24)) = 7

        [Header(Pickup Glow)]
        [HDR] _GlowColor("Glow Color", Color) = (0.08,0.72,1.15,1)
        _GlowIntensity("Glow Intensity", Range(0,3)) = 1.35
        _GlowWidth("Glow Width (pixels)", Range(1,72)) = 24

        [HideInInspector] _ZWrite("ZWrite", Float) = 0
        [HideInInspector] _RendererColor("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _AlphaTex("External Alpha", 2D) = "white" {}
        [HideInInspector] _EnableExternalAlpha("Enable External Alpha", Float) = 0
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
            #pragma vertex PencilOutlineVertex
            #pragma fragment PencilOutlineFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY
            #pragma multi_compile _ SKINNED_SPRITE
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/ShapeLightShared.hlsl"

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

            TEXTURE2D(_PencilGrain);
            SAMPLER(sampler_PencilGrain);
            TEXTURE2D(_GlowGrain);
            SAMPLER(sampler_GlowGrain);
            TEXTURE2D(_OutlineSDF);
            SAMPLER(sampler_OutlineSDF);
            float4 _MainTex_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _OutlineColor;
                half4 _GlowColor;
                float _OutlineWidth;
                float _EdgeRoughness;
                float _DistanceRange;
                float _InvertGrain;
                float _GrainScale;
                float _GrainStrength;
                float _GrainCutoff;
                float _GrainSoftness;
                float _GlowGrainScale;
                float _GlowGrainStrength;
                float4 _GlowFlowDirection;
                float _GlowFlowSpeed;
                float _EdgeFlowSpeed;
                float _EdgeFlowRepeats;
                float _EdgeFlowStrength;
                float _EdgeFlowSharpness;
                float _GlowPulseSpeed;
                float _GlowPulseAmount;
                float _GlowWaveSpeed;
                float _GlowWaveStrength;
                float _GlowWaveWidth;
                float _GlowIntensity;
                float _GlowWidth;
            CBUFFER_END

            Varyings PencilOutlineVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);

                Varyings output = CommonLitVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            half4 PencilOutlineFragment(Varyings input) : SV_Target
            {
                half4 sprite = input.color * SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);

                float grain = SAMPLE_TEXTURE2D(
                    _PencilGrain, sampler_PencilGrain, input.uv * _GrainScale).r;
                // Choose whether dark or light marks represent graphite coverage.
                float graphite = lerp(grain, 1.0 - grain, _InvertGrain);
                float grainCoverage = smoothstep(
                    _GrainCutoff, _GrainCutoff + max(_GrainSoftness, 0.001), graphite);
                grainCoverage = lerp(1.0, grainCoverage, _GrainStrength);

                float widthVariation = lerp(1.0, lerp(0.68, 1.32, graphite), _EdgeRoughness);
                float4 sdfSample = SAMPLE_TEXTURE2D(
                    _OutlineSDF, sampler_OutlineSDF, input.uv);
                float signedDistance = (sdfSample.r * 2.0 - 1.0) * _DistanceRange;
                float outsideDistance = max(signedDistance, 0.0);
                float isOutside = step(0.0, signedDistance);

                // SDF expands the line into the padded transparent margin, so width is a true band.
                float outlineWidth = max(0.5, _OutlineWidth * widthVariation);
                float edge = (1.0 - smoothstep(outlineWidth - 0.5, outlineWidth + 0.5, outsideDistance));
                edge *= isOutside * grainCoverage;

                // Bright segments orbit around the silhouette without changing its hue.
                float2 fromCenter = input.uv - float2(0.5, 0.5);
                float angle01 = atan2(fromCenter.y, fromCenter.x) * 0.15915494 + 0.5;
                float edgePhase = angle01 * _EdgeFlowRepeats - _Time.y * _EdgeFlowSpeed;
                float edgePulse = pow(saturate(0.5 + 0.5 * cos(edgePhase * 6.2831853)), _EdgeFlowSharpness);
                float edgeFlow = edge * edgePulse * _EdgeFlowStrength;

                float2 flowingGlowUV = input.uv * _GlowGrainScale
                    + _GlowFlowDirection.xy * (_Time.y * _GlowFlowSpeed);
                float glowGrain = SAMPLE_TEXTURE2D(
                    _GlowGrain, sampler_GlowGrain, flowingGlowUV).r;
                float glowGraphite = lerp(glowGrain, 1.0 - glowGrain, _InvertGrain);
                float glowTextureCoverage = smoothstep(
                    _GrainCutoff, _GrainCutoff + max(_GrainSoftness, 0.001), glowGraphite);
                glowTextureCoverage = lerp(1.0, glowTextureCoverage, _GlowGrainStrength);

                float pulse = 0.5 + 0.5 * sin(_Time.y * _GlowPulseSpeed * 6.2831853);
                float pulseOffset = (pulse - 0.5) * 2.0 * _GlowPulseAmount;
                float glowWidthNoise = lerp(1.0, lerp(0.78, 1.22, glowGraphite), _GlowGrainStrength);
                float glowWidth = max(1.0, _GlowWidth * (1.0 + pulseOffset) * glowWidthNoise);
                float outsideGlow = (1.0 - smoothstep(0.0, glowWidth, outsideDistance));
                outsideGlow *= isOutside * glowTextureCoverage;
                float pulseIntensity = _GlowIntensity * (1.0 + pulseOffset);

                // A fading ring repeatedly travels from the silhouette toward the halo edge.
                float wavePhase = frac(_Time.y * _GlowWaveSpeed);
                float waveCenter = wavePhase * glowWidth;
                float waveDistance = abs(outsideDistance - waveCenter);
                float wave = (1.0 - smoothstep(0.0, max(_GlowWaveWidth, 0.1), waveDistance));
                wave *= (1.0 - wavePhase) * _GlowWaveStrength * isOutside * glowTextureCoverage;
                outsideGlow = saturate(outsideGlow + wave);

                half glowAlpha = (half)(saturate(outsideGlow * pulseIntensity) * _GlowColor.a);

                half outlineMix = (half)(edge * _OutlineColor.a);
                half3 color = lerp(sprite.rgb, _GlowColor.rgb, glowAlpha);
                color = lerp(color, _OutlineColor.rgb, outlineMix);
                half alphaOut = max(sprite.a, glowAlpha);
                alphaOut = max(alphaOut, (half)(edge * _OutlineColor.a));

                half4 mask = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, input.uv);
                half3 normalTS = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, input.uv));
                SurfaceData2D surfaceData;
                InputData2D inputData;
                InitializeSurfaceData(color, alphaOut, mask, normalTS, surfaceData);
                InitializeInputData(input.uv, input.lightingUV, inputData);
                half4 litResult = CombinedShapeLightShared(surfaceData, inputData);
                // Keep the neon rim visible even when the 2D scene lighting is dim.
                half3 emission = _GlowColor.rgb * outsideGlow * pulseIntensity * (1.0 - sprite.a);
                emission += _OutlineColor.rgb * edge * 0.7;
                emission += _OutlineColor.rgb * edgeFlow * 1.8;
                litResult.rgb += emission / max(alphaOut, 0.04);
                return litResult;
            }
            ENDHLSL
        }
    }

    Fallback "Universal Render Pipeline/2D/Sprite-Lit-Default"
}

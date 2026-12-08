Shader "Game/2D/renwu2 Auto Outline Dashed"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)

        [Header(Inner Outline)]
        _InnerWidthPx("Inner Width (px)", Range(0, 30)) = 4
        [HDR] _InnerColor("Inner Color", Color) = (0.12, 0.9, 1.2, 1)

        [Header(Outer Outline)]
        [HDR] _OuterColor("Outer Color", Color) = (1, 0.95, 0.8, 1)
        _GapPx("Gap Inner to Outer (px)", Range(0, 60)) = 8
        _OuterWidthPx("Outer Width (px)", Range(1, 40)) = 6
        _OuterInwardPx("Outer Inward Extend (px)", Range(0, 30)) = 0

        [Header(Dashed Outer Outline)]
        _DashCount("Dash Count", Range(4, 64)) = 24
        _DashDuty("Dash Length Ratio", Range(0.05, 0.95)) = 0.5
        _DashSoftness("Dash End Softness", Range(0.001, 0.1)) = 0.02
        _DashSpeed("Dash Flow Speed", Range(-3, 3)) = 0.5

        [Header(Traveling Highlight)]
        _TraceLength("Moving Line Length", Range(0.01, 0.5)) = 0.1
        _TraceSpeed("Moving Line Speed", Range(0, 3)) = 0.3
        _TraceBrightness("Moving Line Brightness", Range(0, 4)) = 2
        _TraceSoftness("Line End Softness", Range(0.002, 0.12)) = 0.02
        _TraceStart("Path Start Position", Range(0, 1)) = 0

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

            // Unity 自动填充：xy = 1/纹理宽高，zw = 纹理宽高
            float4 _MainTex_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _InnerColor;
                half4 _OuterColor;
                float _InnerWidthPx;
                float _GapPx;
                float _OuterWidthPx;
                float _OuterInwardPx;
                float _DashCount;
                float _DashDuty;
                float _DashSoftness;
                float _DashSpeed;
                float _TraceLength;
                float _TraceSpeed;
                float _TraceBrightness;
                float _TraceSoftness;
                float _TraceStart;
            CBUFFER_END

            // ============================================================
            //  顶点着色器：把 Full Rect 网格向外扩张，让描边能画出贴图边界
            // ============================================================
            Varyings OutlineVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);

                // —— 计算描边最远需要延伸多少像素 ——
                float maxExpandPx = _InnerWidthPx + _GapPx + _OuterWidthPx;
                float2 expandUV = maxExpandPx * _MainTex_TexelSize.xy;

                // —— 从角点的 pos 和 uv 反推 quad 的本地尺寸 ——
                // pos.x = (uv.x - 0.5) * quadWidth  →  quadWidth = pos.x / (uv.x - 0.5)
                float quadW = (abs(input.uv.x - 0.5) > 0.001)
                    ? input.positionOS.x / (input.uv.x - 0.5) : 0.0;
                float quadH = (abs(input.uv.y - 0.5) > 0.001)
                    ? input.positionOS.y / (input.uv.y - 0.5) : 0.0;

                // —— 根据顶点在 UV 中的位置决定外扩方向 ——
                float2 expandDir = float2(
                    input.uv.x > 0.5 ? 1.0 : (input.uv.x < 0.5 ? -1.0 : 0.0),
                    input.uv.y > 0.5 ? 1.0 : (input.uv.y < 0.5 ? -1.0 : 0.0)
                );

                // —— 把角点向外推 ——
                input.positionOS.xy += expandDir * expandUV * float2(quadW, quadH);

                Varyings output = CommonLitVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            // ============================================================
            //  安全采样：UV 超出 [0,1] 直接返回 0（绝对透明）
            //  防止 Clamp Wrap Mode 把边缘像素无限复制
            // ============================================================
            float SafeSampleAlpha(float2 uv)
            {
                if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0)
                    return 0.0;
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).a;
            }

            // ============================================================
            //  16 方向环形采样，返回该距离上能检测到的最大 alpha
            //  距离单位 = 像素（内部通过 texelSize 转 UV）
            // ============================================================
            float SampleRingAlpha(float2 uv, float distPx)
            {
                float2 d = distPx * _MainTex_TexelSize.xy;
                float a = 0.0;

                // 0° / 180°
                a = max(a, SafeSampleAlpha(uv + float2( d.x,  0)));
                a = max(a, SafeSampleAlpha(uv + float2(-d.x,  0)));
                // 90° / 270°
                a = max(a, SafeSampleAlpha(uv + float2( 0,  d.y)));
                a = max(a, SafeSampleAlpha(uv + float2( 0, -d.y)));
                // 45° / 225°
                float dx7 = d.x * 0.707107;
                float dy7 = d.y * 0.707107;
                a = max(a, SafeSampleAlpha(uv + float2( dx7,  dy7)));
                a = max(a, SafeSampleAlpha(uv + float2(-dx7,  dy7)));
                a = max(a, SafeSampleAlpha(uv + float2( dx7, -dy7)));
                a = max(a, SafeSampleAlpha(uv + float2(-dx7, -dy7)));
                // 22.5° / 202.5°
                float dx22 = d.x * 0.923880;
                float dy22 = d.y * 0.382683;
                a = max(a, SafeSampleAlpha(uv + float2( dx22,  dy22)));
                a = max(a, SafeSampleAlpha(uv + float2(-dx22,  dy22)));
                a = max(a, SafeSampleAlpha(uv + float2( dx22, -dy22)));
                a = max(a, SafeSampleAlpha(uv + float2(-dx22, -dy22)));
                // 67.5° / 247.5°
                float dx67 = d.x * 0.382683;
                float dy67 = d.y * 0.923880;
                a = max(a, SafeSampleAlpha(uv + float2( dx67,  dy67)));
                a = max(a, SafeSampleAlpha(uv + float2(-dx67,  dy67)));
                a = max(a, SafeSampleAlpha(uv + float2( dx67, -dy67)));
                a = max(a, SafeSampleAlpha(uv + float2(-dx67, -dy67)));

                return a;
            }

            // ============================================================
            //  片元着色器
            // ============================================================
            half4 OutlineFragment(Varyings input) : SV_Target
            {
                half4 source = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half4 sprite = source * input.color;

                // —— 各层距离（像素） ——
                float innerOuterPx = _InnerWidthPx;
                float outerInnerPx = _InnerWidthPx + _GapPx;
                float outerOuterPx = _InnerWidthPx + _GapPx + _OuterWidthPx;
                float inwardPx    = max(0.0, _InnerWidthPx + _GapPx - _OuterInwardPx);

                // —— 各层环形采样 ——
                float innerOuterAlpha = 0.0;
                if (_InnerWidthPx > 0.5)
                    innerOuterAlpha = SampleRingAlpha(input.uv, innerOuterPx);

                float outerInnerAlpha = SampleRingAlpha(input.uv, outerInnerPx);
                float outerOuterAlpha = SampleRingAlpha(input.uv, outerOuterPx);

                float inwardAlpha = 0.0;
                if (_OuterInwardPx > 0.5)
                    inwardAlpha = SampleRingAlpha(input.uv, inwardPx);

                // —— 内层描边 ——
                // 环形能检测到 sprite，但当前像素本身透明 → 紧贴边缘的描边
                float innerBand = 0.0;
                if (_InnerWidthPx > 0.5)
                {
                    float edge = max(0.0, innerOuterAlpha - source.a);
                    innerBand = smoothstep(0.05, 0.6, edge);
                }

                // —— 外层描边（环形相减） ——
                // 外沿能检测到 sprite 且 内沿检测不到 → 正好落在外层带上
                float outerInside  = smoothstep(0.05, 0.6, outerOuterAlpha);
                float outerOutside = 1.0 - smoothstep(0.05, 0.6, outerInnerAlpha);
                float outerBand = outerInside * outerOutside;

                // 外层向内延伸：内边界从 outerInnerPx 移到 inwardPx
                if (_OuterInwardPx > 0.5)
                {
                    float inwardOutside = 1.0 - smoothstep(0.05, 0.6, inwardAlpha);
                    float innerEdge = (_OuterInwardPx > _GapPx) ? inwardOutside : outerOutside;
                    outerBand = outerInside * innerEdge;
                }

                // —— 沿轮廓的角度坐标（用于虚线和流动高光） ——
                float2 fromCenter = input.uv - float2(0.5, 0.5);
                float angle01 = atan2(fromCenter.y, fromCenter.x) * 0.15915494 + 0.5;

                // —— 虚线流动 ——
                float dashPhase = frac((angle01 + _TraceStart - _Time.y * _DashSpeed) * _DashCount);
                float dashOn = smoothstep(0.0, _DashSoftness, dashPhase)
                             * (1.0 - smoothstep(_DashDuty, _DashDuty + _DashSoftness, dashPhase));
                float dashedOuter = outerBand * dashOn;

                // —— 流动高光 ——
                float tracePhase = frac(angle01 + _TraceStart - _Time.y * _TraceSpeed);
                float traceTail = smoothstep(0.0, _TraceSoftness, tracePhase);
                float traceHead = 1.0 - smoothstep(_TraceLength - _TraceSoftness, _TraceLength, tracePhase);
                float trace = dashedOuter * traceTail * traceHead;

                // —— 颜色混合 ——
                half innerCoverage = (half)(innerBand * _InnerColor.a);
                half outerCoverage = (half)(dashedOuter * _OuterColor.a);
                half traceCoverage = (half)(trace * _TraceBrightness * _OuterColor.a);

                half3 color = sprite.rgb;
                color = lerp(color, _InnerColor.rgb * input.color.rgb, innerCoverage);
                color = lerp(color, _OuterColor.rgb * input.color.rgb, outerCoverage);
                color = lerp(color, _InnerColor.rgb * input.color.rgb,
                    saturate(traceCoverage * _InnerColor.a));

                half alpha = max(sprite.a, max(innerCoverage, outerCoverage));

                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    Fallback "Universal Render Pipeline/2D/Sprite-Unlit-Default"
}

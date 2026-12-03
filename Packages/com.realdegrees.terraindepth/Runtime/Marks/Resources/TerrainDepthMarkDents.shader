// Draws live marks into the top-down dent map MarkService publishes (Shaders/Marks.hlsl). Each mark is a quad lying where
// its decal projects, its local z scale carrying its depth in metres. Its shade presses the ground as a track print's
// does: darker than mid grey sinks it (red), lighter pushes it up (green), scaled so the shade's darkest point reaches
// the depth. Where marks overlap the deepest wins. Dents ease out toward the map's edge.
Shader "Hidden/TerrainDepth/MarkDents"
{
    SubShader
    {
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            BlendOp Max
            Blend One One

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MarkShade);
            SAMPLER(sampler_MarkShade);
            float4 _MarkShade_TexelSize;
            float _MarkNorm;           // 1 / how far the shade's darkest point presses
            float4 _TerrainMarkGrid;   // xy = world min (x, z) of the map, z = its size in metres, w = 1 / size

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 mapUV : TEXCOORD1;
                float depth : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                float2 mapUV = (positionWS.xz - _TerrainMarkGrid.xy) * _TerrainMarkGrid.w;
                float2 clip = mapUV * 2.0 - 1.0;
            #if UNITY_UV_STARTS_AT_TOP
                clip.y = -clip.y;
            #endif
                output.positionCS = float4(clip, 0.5, 1.0);
                output.uv = input.uv;
                output.mapUV = mapUV;
                output.depth = length(float3(UNITY_MATRIX_M._m02, UNITY_MATRIX_M._m12, UNITY_MATRIX_M._m22));
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                // Read at the detail a track print's stamp keeps (128 texels on a side), not at the mip the map's coarse
                // texels would pick, which would blur a small shape shallower than its depth.
                float lod = max(0.0, log2(max(_MarkShade_TexelSize.z, _MarkShade_TexelSize.w) / 128.0));
                half4 shade = SAMPLE_TEXTURE2D_LOD(_MarkShade, sampler_MarkShade, input.uv, lod);
                float grey = (shade.r + shade.g + shade.b) / 3.0;
                float pressed = max((0.5 - grey) * 2.0 * shade.a * _MarkNorm, -1.0) * input.depth;
                float2 edge = abs(input.mapUV - 0.5) * 2.0;
                pressed *= saturate((1.0 - max(edge.x, edge.y)) / 0.15);
                return float4(max(pressed, 0.0), max(-pressed, 0.0), 0.0, 0.0);
            }
            ENDHLSL
        }
    }
}

// Draws live marks and ruts into the top-down dent map MarkService publishes (Shaders/Marks.hlsl): red is how far the
// ground sinks in metres, green how far it is pushed up, blue how much darker it is (at least a hair wherever a rut
// lies, which tells the terrain to bend its normals there; stamped marks bring their own through their decals). Where
// marks overlap the deepest wins. Everything eases out toward the map's edge.
Shader "Hidden/TerrainDepth/MarkDents"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    float4 _TerrainMarkGrid;   // xy = world min (x, z) of the map, z = its size in metres, w = 1 / size

    // Where a world point lands in the map, as a clip position, and its map uv.
    float4 MarkMapClip(float3 positionWS, out float2 mapUV)
    {
        mapUV = (positionWS.xz - _TerrainMarkGrid.xy) * _TerrainMarkGrid.w;
        float2 clip = mapUV * 2.0 - 1.0;
    #if UNITY_UV_STARTS_AT_TOP
        clip.y = -clip.y;
    #endif
        return float4(clip, 0.5, 1.0);
    }

    float MarkMapEdge(float2 mapUV)
    {
        float2 edge = abs(mapUV - 0.5) * 2.0;
        return saturate((1.0 - max(edge.x, edge.y)) / 0.15);
    }
    ENDHLSL

    SubShader
    {
        ZWrite Off ZTest Always Cull Off
        BlendOp Max
        Blend One One

        // A stamped mark: a quad lying where its decal projects, its local z scale carrying its depth in metres. Its
        // shade presses the ground as a track print's does: darker than mid grey sinks it, lighter pushes it up,
        // scaled so the shade's darkest point reaches the depth.
        Pass
        {
            Name "Mark"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            TEXTURE2D(_MarkShade);
            SAMPLER(sampler_MarkShade);
            float4 _MarkShade_TexelSize;
            float _MarkNorm;           // 1 / how far the shade's darkest point presses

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
                output.positionCS = MarkMapClip(TransformObjectToWorld(input.positionOS), output.mapUV);
                output.uv = input.uv;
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
                float pressed = max((0.5 - grey) * 2.0 * shade.a * _MarkNorm, -1.0) * input.depth * MarkMapEdge(input.mapUV);
                return float4(max(pressed, 0.0), max(-pressed, 0.0), 0.0, 0.0);
            }
            ENDHLSL
        }

        // A piece of rut: a quad from one point of a wheel's path to the next, as wide as the rut and its lips. Across
        // it the rut's profile sinks the ground (rounded, or the drawn one repeating along the rut) and the lips rise
        // beside it.
        Pass
        {
            Name "Rut"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            TEXTURE2D(_RutProfile);
            SAMPLER(sampler_linear_repeat);
            float4 _RutShape;          // x = depth, y = lip height, z = lip reach as a share of the width, w = darkening
            float4 _RutProfileParams;  // x = 1 with a drawn profile, y = 1 / profile length

            UNITY_INSTANCING_BUFFER_START(Ruts)
                UNITY_DEFINE_INSTANCED_PROP(float4, _RutSegment) // x, y = distance along the rut at the quad's ends, z = fade
            UNITY_INSTANCING_BUFFER_END(Ruts)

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
                float3 segment : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                output.positionCS = MarkMapClip(TransformObjectToWorld(input.positionOS), output.mapUV);
                output.uv = input.uv;
                output.segment = UNITY_ACCESS_INSTANCED_PROP(Ruts, _RutSegment).xyz;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float lipReach = 2.0 * _RutShape.z;
                // -1 to 1 across the rut itself, out to 1 + lipReach over the lips
                float across = (input.uv.x - 0.5) * 2.0 * (1.0 + lipReach);
                float a = abs(across);
                float sink = 0.0;
                if (a < 1.0)
                {
                    if (_RutProfileParams.x > 0.5)
                    {
                        float along = lerp(input.segment.x, input.segment.y, input.uv.y) * _RutProfileParams.y;
                        half4 p = SAMPLE_TEXTURE2D_LOD(_RutProfile, sampler_linear_repeat, float2(across * 0.5 + 0.5, along), 0);
                        sink = (1.0 - (p.r + p.g + p.b) / 3.0) * p.a;
                    }
                    else
                    {
                        sink = sqrt(saturate(1.0 - a * a));
                    }
                }
                float rise = a >= 1.0 && lipReach > 0.0 ? sin(saturate((a - 1.0) / lipReach) * PI) : 0.0;
                float fade = input.segment.z * MarkMapEdge(input.mapUV);
                float shade = max(_RutShape.w * sink * fade, 0.002);
                return float4(sink * _RutShape.x * fade, rise * _RutShape.y * fade, shade, 0.0);
            }
            ENDHLSL
        }
    }
}

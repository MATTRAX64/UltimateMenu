// Vrai flou du menu : l'image est reduite plusieurs fois puis agrandie en douceur. Aucun double, aucun carre.
Shader "Hidden/UltimateMenu/MenuBlur"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #pragma target 4.5
        #pragma vertex Vert
        #pragma multi_compile_local _ UM_STEREO // casque VR : les deux yeux en une fois
        #if defined(UM_STEREO) && !defined(STEREO_INSTANCING_ON)
            #define STEREO_INSTANCING_ON 1
        #endif
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D_X(_UM_BlurSource); float4 _UM_BlurStep; // taille d'un point de l'image lue, largeur du flou
        struct A { uint id:SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
        V Vert(A i)
        {
            V o; UNITY_SETUP_INSTANCE_ID(i); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.pos=GetFullScreenTriangleVertexPosition(i.id); o.uv=GetFullScreenTriangleTexCoord(i.id); return o;
        }
        float3 S(float2 uv, float2 o) { return SAMPLE_TEXTURE2D_X_LOD(_UM_BlurSource, sampler_LinearClamp, uv+o*_UM_BlurStep.xy, 0).rgb; }
        ENDHLSL
        Pass // reduire
        {
            HLSLPROGRAM
            #pragma fragment Frag
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); float k=_UM_BlurStep.z;
                return half4((S(i.uv,0)*4+S(i.uv,float2(k,k))+S(i.uv,float2(-k,k))+S(i.uv,float2(k,-k))+S(i.uv,float2(-k,-k)))/8,1);
            }
            ENDHLSL
        }
        Pass // agrandir
        {
            HLSLPROGRAM
            #pragma fragment Frag
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); float k=_UM_BlurStep.z*.5;
                float3 c=S(i.uv,float2(2*k,0))+S(i.uv,float2(-2*k,0))+S(i.uv,float2(0,2*k))+S(i.uv,float2(0,-2*k));
                c+=2*(S(i.uv,float2(k,k))+S(i.uv,float2(-k,k))+S(i.uv,float2(k,-k))+S(i.uv,float2(-k,-k)));
                return half4(c/12,1);
            }
            ENDHLSL
        }
    }
}

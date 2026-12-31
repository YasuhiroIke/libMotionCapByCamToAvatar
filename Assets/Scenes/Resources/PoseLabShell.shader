Shader "PoseLab/Shell"
{
    Properties { _Color ("Color", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct varying { float4 position:SV_POSITION; float3 normal:TEXCOORD0; };
            fixed4 _Color;
            varying vert(appdata_base v)
            {
                varying o;
                o.position=UnityObjectToClipPos(v.vertex);
                o.normal=mul((float3x3)UNITY_MATRIX_V,UnityObjectToWorldNormal(v.normal));
                return o;
            }
            half4 frag(varying i):SV_Target
            {
                half3 n=normalize(i.normal);
                half key=saturate(dot(n,normalize(half3(-.55,.8,.6))));
                half rim=pow(1-saturate(n.z),3);
                half spec=pow(saturate(dot(n,normalize(half3(-.28,.45,1)))),24);
                return half4(_Color.rgb*(.34+.72*key)+half3(.09,.25,.38)*rim+.13*spec,1);
            }
            ENDCG
        }
    }
}

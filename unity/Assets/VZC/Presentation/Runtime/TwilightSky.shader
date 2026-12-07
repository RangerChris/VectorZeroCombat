// Twilight gradient skybox (§1 art direction: procedural, no textures, no
// imported assets). Port of the TS SkyDome vertex-color dome: zenith deep-blue
// → warm horizon glow → underworld dark. Colors come from the C# palette
// tokens (Ambience.Palette) set on the material by GameBootstrap — the shader
// only does the §11.5 gradient lerp. Rendered via RenderSettings.skybox, so
// it is never fogged (TS: fog={false} on the dome material).

Shader "VZC/TwilightSky"
{
    Properties
    {
        _Zenith ("Zenith", Color) = (0.012, 0.031, 0.075, 1)
        _Horizon ("Horizon", Color) = (0.247, 0.137, 0.188, 1)
        _Underworld ("Underworld", Color) = (0.024, 0.039, 0.067, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Zenith;
            fixed4 _Horizon;
            fixed4 _Underworld;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.dir = vertex.xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float y = normalize(i.dir).y;
                float k = clamp(1 - y / 0.55, 0, 1);   // zenith → horizon glow band
                float below = clamp(-y / 0.25, 0, 1);  // below ≥ 1: no seam pinch
                fixed3 c = lerp(_Zenith.rgb, _Horizon.rgb, k);
                c = lerp(c, _Underworld.rgb, below);
                return fixed4(c, 1);
            }
            ENDCG
        }
    }
}

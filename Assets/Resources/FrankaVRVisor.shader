// Vidrio de la careta de soldar: un color plano con transparencia, dibujado delante de todo.
// WeldingHelmet mueve este quad pegado a la camara y le escribe el color con alfa variable
// (claro para mirar, oscuro cuando ceba el arco), asi que el shader no necesita luz ni textura.
// Cola Transparent+4: por encima de la escena pero por DEBAJO de los paneles (+5) y del texto
// (+10), para que el HUD se siga leyendo con la careta baja.
// Antes el material del visor apuntaba a un shader incorporado que en Unity 6 no resuelve y el
// visor se veia como un rectangulo magenta.
Shader "FrankaVR/Visor"
{
    Properties
    {
        _Color ("Color", Color) = (0.05,0.07,0.06,0.35)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+4" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Lighting Off Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            fixed4 _Color;
            float4 vert (float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }
            fixed4 frag () : SV_Target { return _Color; }
            ENDCG
        }
    }
}

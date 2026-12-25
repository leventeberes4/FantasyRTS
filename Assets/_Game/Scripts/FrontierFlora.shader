Shader "Hidden/Frontier/Flora"
{
 Properties {
   _Tint("Tint",Color)=(1,1,1,1)
   _Layer("Layer",Float)=0
   [Enum(UnityEngine.Rendering.BlendMode)] _Src("Source",Float)=1
   [Enum(UnityEngine.Rendering.BlendMode)] _Dst("Destination",Float)=0
   _Write("Depth",Float)=1
 }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" }
 Pass {
 Blend [_Src] [_Dst]
 ZWrite [_Write]
 Cull Off
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_instancing
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
 float4 _Tint;
 float _Layer;
 sampler2D _Burn;
 float4 _BurnScale;
 float _FireTime;
 float _Wood;
 float _CanopyHeight;
 float _Enchanted;
 sampler2D _Sight;
 float _Live;
 float _Flex, _PreviewTime;
 struct Attributes { float3 pos:POSITION; float3 normal:NORMAL; float4 shade:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
 struct V { float4 pos:SV_POSITION; float3 color:COLOR; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; };
 V vert(Attributes input){
   UNITY_SETUP_INSTANCE_ID(input);
   V o;
   float3 origin=TransformObjectToWorld(0);
   float3 p=TransformObjectToWorld(input.pos);
   o.uv=input.pos.xy*2;
   if(_Layer>1.5){
     float radius=length(TransformObjectToWorldDir(float3(1,0,0),false));
     p=origin+(UNITY_MATRIX_V[0].xyz*input.pos.x+UNITY_MATRIX_V[1].xyz*input.pos.y*(_Layer<2.5?.34:1))*radius;
   }
   float charred=0;
   if(_BurnScale.x>0 && _Layer<3.5){
     float2 local=_Live>0 ? float2(100-origin.z,100+origin.x) : origin.xz;
     float2 burn=tex2Dlod(_Burn,float4(local*_BurnScale.xy,0,0)).rg;
     charred=saturate((burn.r+burn.g-.38)*2);
     p=lerp(p,origin,charred*(1-.58*_Wood));
   }
   if(_Live>0 && _Layer<3.5){
     float clearing=tex2Dlod(_Sight,float4(origin.xz/200+.5,0,0)).r;
     p=lerp(p,origin,smoothstep(.08,.7,clearing));
   }
   if(_Flex>0){
     // Sample the same travelling gust for bark, crown and strategic mesh.
     float t=_Live>0 ? _Time.y : _PreviewTime;
     float h=max(0,p.y-origin.y);
     float along=dot(origin.xz,float2(.8,.6));
     float gust=sin(along*.16-t*1.65);
     float ripple=sin(dot(p.xz,float2(.73,-.37))+h*.85-t*3.4);
     float bend=h*_Flex*saturate(h*(_Flex>.1 ? 2 : .17))*(1-charred);
     p.xz+=bend*(float2(.8,.6)*(.25+.55*gust)+float2(.08,.2)*ripple);
   }
   o.pos=TransformWorldToHClip(p);
   o.world=p;
   float3 normal=TransformObjectToWorldNormal(input.normal);
   float light=.6+.55*saturate(dot(normal,normalize(float3(-.6,.8,.42))));
   float variation=frac(sin(dot(origin.xz,float2(7.23,1.37)))*4375.32);
   float3 tint=_Tint.rgb;
   #ifndef UNITY_COLORSPACE_GAMMA
   tint=LinearToSRGB(tint);
   #endif
   if(_Layer>.5 && _Layer<1.5){
     // Keep the stalks in shade and concentrate the emission on the caps.
     float cap=smoothstep(.58,1.65,p.y-origin.y)*(.24+.76*saturate(normal.y+.2));
     float rim=1-saturate(normal.y);
     tint=lerp(float3(.018,.056,.067),tint,cap)*(.53+.33*variation+.14*rim);
   }
   if(_Layer<.5) tint*=light*(.77+.34*variation)*lerp(float3(.8,1,1.1),float3(1.23,1,.71),variation);
   float face=clamp(input.shade.r/.75,.45,1.22);
   if(_CanopyHeight>0){
     float crown=smoothstep(.15,.98,(p.y-origin.y)/_CanopyHeight);
     float3 dir=normalize(float3(-.69,.75,.41));
     float sun=saturate(dot(normal,dir));
     float side=saturate(.5+dot((p-origin).xz,dir.xz)/(_CanopyHeight*.68));
     float exposure=saturate(.43*crown+.29*side+.4*sun-.11);
     float3 deep=float3(.115,.152,.127);
     float3 warm=float3(.96,.80,.31);
     float3 body=LinearToSRGB(_Tint.rgb);
     #ifdef UNITY_COLORSPACE_GAMMA
     body=_Tint.rgb;
     #endif
     if(_Enchanted>0){
       deep=float3(.147,.126,.19);
       warm=_Enchanted>1.5 ? float3(1,.68,.85) : float3(.75,.62,.96);
       body=lerp(body,float3(.46,.345,.51),.18+variation*.49);
     }
     float3 middle=body*(.92+.25*variation);
     tint=lerp(deep,middle,smoothstep(.02,.76,exposure));
     tint=lerp(tint,warm,.54*sun*sun*smoothstep(.41,1,exposure));
     tint*=lerp(.92,1.08,crown)*lerp(.76+.24*face,.36+.64*face,crown);
     #ifndef UNITY_COLORSPACE_GAMMA
     tint=SRGBToLinear(saturate(tint));
     #endif
   } else if(_Layer<1.5){
     if(_Wood>.5){
       float moss=saturate(normal.y*1.6-.42)*saturate(1-(p.y-origin.y)*.31);
       tint=lerp(tint,float3(.31,.345,.115),moss);
     }
     tint*=face;
   }
   o.color=lerp(tint,float3(.026,.017,.013),charred);
   return o;
 }
 float4 frag(V i):SV_Target {
   float alpha=1;
   if(_Layer>3.5){
     float h=i.uv.y*.5+.5;
     float phase=i.world.x*2.7+i.world.z*3.1-_FireTime*6;
     float bend=sin(phase+h*8)*.16+sin(phase*1.8+h*14)*.09;
     float x=abs(i.uv.x+bend*h);
     float heat=saturate(1-x*1.6-h*.87+.12*sin(phase*2+h*10));
     float fog=saturate(1-dot(i.uv,i.uv))*.42*smoothstep(.35,.68,h);
     float flame=smoothstep(.04,.31,heat)*(1-smoothstep(.48,.86,h))*smoothstep(0,.1,h);
     float3 rgb=lerp(float3(1,.055,.003),float3(1,.89,.16),smoothstep(.2,.8,heat));
     return float4(lerp(float3(.106,.09,.08),rgb,flame),max(fog,flame));
   }
   if(_Layer>1.5){
     float d=saturate(1-dot(i.uv,i.uv));
     alpha=_Layer<2.5 ? d*d*.29 : d*d*(.065+.14*d*d*d*d);
     if(_Layer<2.5) alpha*=.8+.2*sin(i.world.x+i.world.z*.58+sin(i.world.y*2));
   }
   if(_Live>0) i.color=lerp(i.color,float3(.009,.018,.03),tex2D(_Sight,i.world.xz/200+.5).a);
   return float4(i.color,alpha);
 }
 ENDHLSL
 }
 }
}

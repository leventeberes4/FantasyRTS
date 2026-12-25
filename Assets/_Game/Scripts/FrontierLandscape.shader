Shader "Hidden/Frontier/Landscape"
{
 Properties {
  _Grass("Grass",2D)="gray"{}
  _Path("Path",2D)="gray"{}
  _Stone("Stone",2D)="gray"{}
  _Mode("Surface",Float)=0
 }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" }
 Pass {
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
 sampler2D _Grass,_Path,_Stone;
 sampler2D _Navigation;
 sampler2D _TreeShade;
 float4 _ShadeScale;
 float4 _MapScale;
 sampler2D _Burn;
 float4 _BurnScale;
 float _Mode;
 sampler2D _Sight;
 float _Live;
 struct V {
   float4 pos:SV_POSITION;
   float3 world:TEXCOORD0;
   float3 normal:TEXCOORD1;
   float4 data:TEXCOORD2;
   float4 tint:COLOR;
 };
 V vert(float3 p:POSITION,float3 n:NORMAL,float4 d:TEXCOORD0,float4 c:COLOR){
   V o;
   o.data=float4(c.a,d.xy,-p.y);
   if(_Mode==1) p.y=0;
   o.world=TransformObjectToWorld(p);
   o.pos=TransformWorldToHClip(o.world);
   o.normal=TransformObjectToWorldNormal(n);
   o.tint=c;
   return o;
 }
 float4 frag(V i):SV_Target {
   float2 p=i.world.xz;
   if(_Live>0) p=float2(100-p.y,100+p.x);
   float3 n=normalize(i.normal);
   float light=.6+.55*saturate(dot(n,normalize(float3(-.6,.8,.42))));
   float3 c=i.tint.rgb;
   float road=i.data.x;
   float depth=i.data.w;
   if(_Mode<.5){
     float grass=tex2D(_Grass,p/11).g;
     float dirt=tex2D(_Path,p/7).r;
     float stone=tex2D(_Stone,(p+float2(.35,.8)*i.world.y)/12).r;
     float rows=dot(p,i.data.yz);
     float crop=saturate(length(i.data.yz));
     c*=.93+grass*.35+.07*sin(rows*4)*crop*saturate(1-fwidth(rows));
     float cliff=smoothstep(.08,.38,1-n.y);
     float3 face=cross(ddy(i.world),ddx(i.world));
     face*=rsqrt(max(dot(face,face),1e-12));
     face=face.y<0 ? -face : face;
     float3 rockNormal=normalize(lerp(n,face,.55*cliff));
     float sun=dot(rockNormal,normalize(float3(-.6,.8,.42)));
     float3 rock=lerp(float3(.39,.36,.38),float3(.82,.71,.55),smoothstep(-.25,.78,sun));
     float layers=sin(i.world.y*1.35+p.x*.23+p.y*.15+stone*3);
     rock*=.84+stone*.56+.07*layers;
     c=lerp(c,rock,smoothstep(.06,.32,1-n.y));
     c=lerp(c,float3(.46,.43,.27),.55*smoothstep(-3,0,depth));
     float tracks=.88+.12*smoothstep(.02,.18,abs(road-.58));
     c=lerp(c,float3(.72,.58,.40)*(.85+dirt*.48)*tracks,smoothstep(.08,.38,road+dirt*.1));
     c*=light;
     float2 canopyEdge=tex2D(_Grass,p/6).rg-.5;
     float3 mask=tex2D(_TreeShade,(p+canopyEdge*2.7)*_ShadeScale.xy).rgb;
     float2 root=p+(mask.gb*255-128)*.2;
     float shade=mask.r*saturate(.89+.42*canopyEdge.y);
     if(_BurnScale.x>0){
       float2 burned=tex2D(_Burn,root*_BurnScale.xy).rg;
       shade*=1-saturate((burned.x+burned.y-.38)*2);
     }
     if(_Live>0) shade*=1-smoothstep(.08,.7,tex2D(_Sight,float2(root.y,200-root.x)/200).r);
     c*=lerp(float3(1,.95,.8),float3(.28,.34,.47),shade);
   } else if(_Mode<1.5){
     float2 q=p+float2(sin(p.y*.51+p.x*.18),cos(p.x*.8-p.y*.36))*.42;
     float wave=sin(q.y*4+q.x*.72+sin(q.x*1.6))+sin(q.y*8-q.x+cos(q.x*3));
     c=lerp(float3(.28,.61,.55),float3(.085,.245,.31),smoothstep(0,2.8,depth));
     float ford=smoothstep(.05,.7,road+.065*wave)*(1-smoothstep(.14,.28,depth));
     c=lerp(c,float3(.52,.61,.49),ford);
     c+=.012*wave+.12*(1-smoothstep(.01,.19,depth+.025*wave))+.055*ford*wave;
   } else c*=light;
   if(_MapScale.x>0) c=lerp(c,tex2D(_Navigation,p*_MapScale.xy).rgb,.88);
   if(_BurnScale.x>0 && _Mode<.5){
     float2 fire=tex2D(_Burn,p*_BurnScale.xy).rg;
     float3 charcoal=float3(.16,.135,.12)+tex2D(_Path,p/5).r*.12;
     float3 ash=_MapScale.x>0 ? float3(.4,.63,.47) : charcoal;
     c=lerp(c,ash,saturate(fire.r*1.6+fire.g));
     c=lerp(c,float3(1,.27,.025),saturate(fire.r*7)*(_MapScale.x>0 ? .98 : .55));
   }
   if(_Live>0) c=lerp(c,float3(.08,.13,.19),tex2D(_Sight,i.world.xz/200+.5).a);
   #ifndef UNITY_COLORSPACE_GAMMA
   c=SRGBToLinear(saturate(c));
   #endif
   return float4(c,1);
 }
 ENDHLSL
 }
 }
}

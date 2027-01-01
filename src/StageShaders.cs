namespace Echoa
{
    // What the graphics card runs for the glass. From Refill (Glass\GlassGpu.cs), with Echoa's own: panes that are a little
    // lighter at the top, a light theme, solid colours when glass is off, lenses that leave words alone, and layers whose ends fade.
    //
    // Numbers every one of them sees (c0 to c7), then what it draws from c8 on:
    //   c0 picture width, height, pixels per unit, how many   c1 the flat colour, 1 when glass is off
    //   c2 melt distance, clarity, how solid, 1 on a light page   c3 blur step, half size   c4 a pane's own grey, 1 for black glass
    //   c5 the light's colour   c6 a layer's ends: top from, to, foot from, to   c7 strength, where the ground starts
    static class StageShaders
    {
        public const int Head = 8, SpriteStep = 5, DropStep = 3, PaneStep = 2;

        const string Common = @"
cbuffer B:register(b0){float4 c[1024];}
Texture2D A:register(t0);Texture2D Bt:register(t1);SamplerState s0:register(s0);
float sd(float2 q,float2 h,float r){q=abs(q)-h+r;return length(max(q,0))+min(max(q.x,q.y),0)-r;}
float rim(float2 n,float d,float w){float e=exp(-pow(abs((d+w)/w),2));float2 L=normalize(float2(-.55,-.83));float k=dot(n,L);return e*(.09+.66*pow(max(k,0),2)+.42*pow(max(-k,0),3));}
struct V{float4 P:SV_Position;float2 q:TEXCOORD0;nointerpolation uint i:TEXCOORD1;};
float4 place(float2 px){return float4(px/c[0].xy*float2(2,-2)+float2(-1,1),0,1);}
";
        // one triangle over the target; a strip of four corners for each sprite, and for each lens with room for its shadow
        const string FullVs = Common + "V main(uint v:SV_VertexID){V o;o.q=float2(v==1?2:0,v==2?2:0);o.P=float4(o.q.x*2-1,1-o.q.y*2,0,1);o.i=0;return o;}";
        const string SpriteVs = Common + "V main(uint v:SV_VertexID,uint n:SV_InstanceID){V o;o.i=8+n*5;float4 r=c[o.i];o.q=r.xy+float2(v&1,v>>1)*r.zw;o.P=place(o.q);return o;}";
        const string DropVs = Common + "V main(uint v:SV_VertexID,uint n:SV_InstanceID){V o;o.i=8+n*3;float4 r=c[o.i];o.q=(r.xy+(float2(v&1,v>>1)*2-1)*(r.zw+9))*c[0].z;o.P=place(o.q);return o;}";

        // the page under everything: a picture of it (c8 = where it starts, its size), and the page's colour (c9) round it
        const string Ground = Common + "float4 main(V v):SV_Target{float2 u=(v.P.xy-c[8].xy)/c[8].zw;return any(u<0)||any(u>1)?c[9]:float4(A.SampleLevel(s0,u,0).rgb,1);}";
        const string Blur = Common + "float4 main(V v):SV_Target{float2 u=v.P.xy/c[3].zw;float3 k=0;float w=0;for(int i=-7;i<=7;i++){float g=exp(-float(i*i)/18.);k+=A.SampleLevel(s0,u+c[3].xy*i,0).rgb*g;w+=g;}return float4(k/w,1);}";

        // panes: box | radius, strength, calm. Close ones melt into each other
        const string Glass = Common + @"
static float calm=0,up=0;
float fld(float2 p,out float al){float d=1e4,g=0,w=1e-9;int N=(int)c[0].w;
 [loop]for(int i=0;i<N;i++){float4 a=c[8+i*2],b=c[9+i*2];float e=sd(p-a.xy,a.zw,b.x);
  float f=exp(-min(max(e,0),70)/4);g=max(g,b.y*f);w=max(w,f);calm=max(calm,b.z*step(e,2));up=e<2?clamp((a.y-p.y)/a.w,-1,1):up;
  float K=c[2].x;float h=max(K-abs(d-e),0)/max(K,.001);float u=max(min(-d,-e),0);
  d=min(d,e)-h*h*h*K/6-u*u/(u+6);}
 al=g/w;return d;}
float4 main(V v):SV_Target{
 float S=c[0].z,flat=1-c[1].w;float2 p=v.P.xy/S;float al,z;float4 o=0;float d=fld(p,al);
 [branch]if(d<40){
  [branch]if(d>-1)o.a=exp(-max(fld(p-float2(0,6),z),0)/13)*lerp(.3,.16,c[2].w)*al;
  [branch]if(d<1){
   float2 n=float2(fld(p+float2(1,0),z)-fld(p-float2(1,0),z),fld(p+float2(0,1),z)-fld(p-float2(0,1),z));n/=max(length(n),.8);
   float t=clamp(1+d/26,0,1),D=(1-sqrt(max(1-t*t,0)))*lerp(24,58,c[2].y);
   float2 q=(p-n*D)*S/c[0].xy;float3 g=Bt.SampleLevel(s0,q,0).rgb;float l=dot(g,float3(.21,.72,.07));
   g*=lerp(.42,.74,c[2].y)*(1-.42*l);if(c[2].w>.5)g=lerp(l.xxx,1,.72);g=lerp(g,c[1].rgb,c[2].z);
   g+=c[4].rgb*(1-c[2].z)*(1-g)*(1+.32*up)*flat;
   float bl=c[4].w;      // black glass: a thinner line that goes all the way round, and no light inside it
   g+=rim(n,d,lerp(1.1,.65,bl))*(1-calm)*(1-.76*c[1].w)+t*t*t*.045*(1-.7*calm)*flat*(1-bl)+bl*.06*exp(-pow(abs((d+.65)/.65),2));
   g+=(frac(sin(dot(v.P.xy,float2(12.9898,78.233)))*43758.5)-.5)/255;      // a hair of noise: no steps in a soft grey
   float k=clamp(.5-d*S,0,1)*al;o=o*(1-k)+float4(saturate(g),1)*k;}}
 return o;}";

        // box | part of the picture (0..1) | colour | clip: corner, size | clip's radius, strength, width of an edge alone, 1 = a picture
        const string Sprite = Common + @"
float4 main(V v):SV_Target{float4 r=c[v.i],f=c[v.i+1],k=c[v.i+2],cl=c[v.i+3],m=c[v.i+4];float on=m.y;
 if(m.w>.5)k*=A.SampleLevel(s0,f.xy+(v.q-r.xy)/r.zw*f.zw,0);
 if(cl.z>0){float2 h=cl.zw/2;float d=sd(v.q-cl.xy-h,h,min(m.x,min(h.x,h.y)));on*=saturate(.5-d);if(m.z>0)on*=saturate(.5+d+m.z);}
 return k*on;}";

        // a lens, a knob or the light: box | radius, strength, fill, shade (the light: mouse) | zoom, bend, kind (0 lens, .25 a lens over words, 1 light), calm
        // A is the layer's own drawing, Bt what lies under the layer
        const string Drop = Common + @"
float3 all(float2 u){float4 k=A.SampleLevel(s0,u,0);return k.rgb+Bt.SampleLevel(s0,u,0).rgb*(1-k.a);}
float4 main(V v):SV_Target{float S=c[0].z;float2 p=v.q/S;float4 a=c[v.i],b=c[v.i+1],e=c[v.i+2];float2 q=p-a.xy;float d=sd(q,a.zw,b.x);
 // the light is round the mouse and gone before it reaches the thing's own edge, so it never looks like a filled box
 if(e.z>.5){float2 m=p-b.zw;float w=clamp(a.z*.9,24,64),s=exp(-dot(m,m)/(w*w))*smoothstep(0,1,-d/max(4,min(a.w*.85,22)))*b.y;
  return c[2].w>.5?float4(c[5].rgb,1)*s*.16:float4(c[5].rgb*s*.28,0);}
 if(d>8)discard;
 float4 o=0;if(d>0)o.a=exp(-d/3)*.14*b.y*saturate(b.z+e.y*.5);
 [branch]if(d<=1){float2 n=float2(sd(q+float2(.7,0),a.zw,b.x)-sd(q-float2(.7,0),a.zw,b.x),sd(q+float2(0,.7),a.zw,b.x)-sd(q-float2(0,.7),a.zw,b.x));n/=max(length(n),1e-4);
  float E=min(a.w*.55,12),t=clamp(1+d/E,0,1),D=(1-sqrt(max(1-t*t,0)))*E*1.25*e.y,z=1/e.x;
  // over words nothing is bent at the rim itself and little inside it, so no letter is skipped and none shows twice
  if(e.z>.1){D=2*e.y*E*t*t*(1-t);z=lerp(1,z,1-t);}
  float3 g=lerp(all((a.xy+q*z-n*D)*S/c[0].xy),b.www,b.z);
  g+=rim(n,d,1.1)*lerp(1,.35,b.z)*(1-e.w)*(1-.75*c[1].w);float k=clamp(.5-d*S,0,1)*b.y;o=o*(1-k)+float4(saturate(g),1)*k;}
 return o;}";

        // a finished layer onto what lies under it, its ends faded where it scrolls
        const string Join = Common + @"
float4 main(V v):SV_Target{float4 f=c[6];float y=v.P.y,on=c[7].x;
 if(f.y>f.x)on*=smoothstep(f.x,f.y,y);if(f.w>f.z)on*=1-smoothstep(f.z,f.w,y);
 return A.Load(int3(v.P.xy,0))*on;}";

        public enum Full { Ground, Blur, Glass, Join }
        public static readonly (string text, string target)[] All =
        {
            (FullVs, "vs_4_0"), (SpriteVs, "vs_4_0"), (DropVs, "vs_4_0"),
            (Ground, "ps_4_0"), (Blur, "ps_4_0"), (Glass, "ps_4_0"), (Join, "ps_4_0"), (Sprite, "ps_4_0"), (Drop, "ps_4_0"),
        };
    }
}

#include <metal_stdlib>
using namespace metal;

struct MeshVertex { float3 position [[attribute(0)]]; float3 normal [[attribute(1)]]; };
struct Uniforms {
    float4x4 model;
    float4 n0, n1, n2;
    float4 viewportOrigin;
    float4 scaleMetal;
};
struct MeshOut { float4 position [[position]]; float3 N; float3 W; float3 L; float metal; };
vertex MeshOut meshVertex(MeshVertex in [[stage_in]], constant Uniforms &u [[buffer(1)]]) {
    MeshOut o;
    float3 p=(u.model*float4(in.position,1)).xyz;
    float3x3 normals=float3x3(u.n0.xyz,u.n1.xyz,u.n2.xyz);
    float d=13.0-p.z;
    float2 dim=u.viewportOrigin.xy;
    float2 center=float2(u.viewportOrigin.z/dim.x*2.0-1.0, 1.0-u.viewportOrigin.w/dim.y*2.0);
    float2 proj=float2(p.x,-p.y)*u.scaleMetal.x*26.0/dim;
    o.position=float4(center*d+proj,(50.0/49.5)*d-25.0/49.5,d);
    o.N=normals*in.normal;o.W=p;o.L=in.position;o.metal=u.scaleMetal.y;
    return o;
}
float boxlight(float3 r,float3 dir,float a,float b){
    float3 u=normalize(cross(dir,float3(0,1,0))),v=cross(u,dir);
    float front=max(dot(r,dir),0.0),x=dot(r,u)/a,y=dot(r,v)/b;
    return smoothstep(0.16,0.7,front)*exp(-x*x*x*x-y*y*y*y);
}
fragment float4 chromeFragment(MeshOut in [[stage_in]]) {
    float3 n=normalize(in.N),view=normalize(float3(0,0,13)-in.W),r=reflect(-view,n);
    float3 env=float3(.032,.043,.061)+float3(.19,.25,.33)*smoothstep(-.65,.9,r.y);
    float key=boxlight(r,normalize(float3(-.70,-.42,.69)),.44,.80);
    float rim=boxlight(r,normalize(float3(.82,.08,.50)),.21,.94);
    float fill=boxlight(r,normalize(float3(.12,.76,.64)),.77,.24);
    float back=boxlight(r,normalize(float3(.2,-.4,-.95)),.63,.8);
    env+=key*float3(1.7,1.83,2.10)+rim*float3(2.,2.08,2.20)+fill*float3(.65,.72,.83)+back*.55;
    float fres=pow(1.-max(dot(view,n),0.),3.);
    float diffuse=.11+.29*max(dot(n,normalize(float3(-.55,-.70,.70))),0.);
    float3 steel=env*(.92+fres*.30)+diffuse*float3(.46,.51,.59);
    steel+=sin(in.L.y*175.+in.L.x*42.)*.018;
    if(in.metal>0.5&&in.metal<1.5){steel*=float3(.57,.61,.67);steel+=.05;}
    if(in.metal>1.5&&in.metal<2.5){steel*=float3(.28,.32,.39);steel+=.035;}
    if(in.metal>2.5){steel=steel*.18+float3(.022,.027,.036);}
    steel=steel/(steel+float3(.64));steel=pow(max(steel,float3(0.)),float3(.86));
    return float4(steel,1.);
}
// Each streak is an analytic swept capsule with a sharp core and a soft,
// directionally extended shutter fringe. No whole-cursor blur.
struct TrailVertex { float4 xyAlpha;float4 local;float4 params; };
struct TrailOut { float4 position [[position]]; float alpha; float4 local;float3 params; };
vertex TrailOut trailVertex(const device TrailVertex *v [[buffer(0)]],uint id [[vertex_id]]) {
    TrailOut o;o.position=float4(v[id].xyAlpha.xy,0,1);o.alpha=v[id].xyAlpha.z;
    o.local=v[id].local;o.params=v[id].params.xyz;return o;
}
fragment float4 trailFragment(TrailOut in [[stage_in]]) {
    float t=in.local.x,perp=abs(in.local.y),len=in.local.z,r=in.local.w;
    float feather=in.params.x,tail=in.params.y,soft=in.params.z;
    float coreDist=length(float2(perp,t-clamp(t,0.,len)));
    float coverage=coreDist<=r?1.:0.;
    if(feather>0.){
        float fringe=1.-smoothstep(max(0.,r*.48),r+feather,perp);
        float along=t<0.?1.-smoothstep(0.,max(.001,tail),-t):(t>len?1.-smoothstep(0.,max(.001,r),t-len):1.);
        float tailBlur=fringe*along*min(.62,.44*soft);
        float core=1.-smoothstep(r*.60,r+feather*.45,coreDist);
        coverage=max(core,tailBlur);
    }
    float alpha=in.alpha*clamp(coverage,0.,1.);
    return float4(float3(.94,.97,1)*alpha,alpha);
}
// Composite a depth-correct, already lit subframe over the transparent target.
struct ExposureOut {float4 position [[position]];float2 uv;};
vertex ExposureOut exposureVertex(uint id [[vertex_id]]) {
    float2 positions[3]={float2(-1,-1),float2(3,-1),float2(-1,3)};
    ExposureOut o;float2 p=positions[id];o.position=float4(p,0,1);
    o.uv=float2((p.x+1)*.5,(1-p.y)*.5);return o;
}
fragment float4 exposureFragment(ExposureOut in [[stage_in]],
                                 texture2d<float> sampleTexture [[texture(0)]],
                                 constant float &weight [[buffer(0)]]) {
    constexpr sampler s(coord::normalized,address::clamp_to_edge,filter::linear);
    return sampleTexture.sample(s,in.uv)*weight;
}

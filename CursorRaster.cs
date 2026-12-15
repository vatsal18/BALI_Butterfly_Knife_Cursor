using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;

// CPU triangle rasterizer: rigid V21 3D parts, perspective, z-buffer,
// environment-style chrome lighting, supersampled alpha for true native cursor pixels.
internal sealed class CursorRaster {
 public const int StandardSize=256, SS=2, Margin=6;
 public int Size{get;private set;}
 public int HotX{get;private set;}
 public int HotY{get;private set;}
 int W{get{return Size*SS;}} int Ox{get{return HotX*SS;}}int Oy{get{return HotY*SS;}}
 uint[] color=new uint[StandardSize*SS*StandardSize*SS];float[] depth=new float[StandardSize*SS*StandardSize*SS];
 public byte[] Pixels{get;private set;}
 bool measure;double minX,minY,maxX,maxY;
 public double MeasuredWidth{get{return maxX-minX;}}public double MeasuredHeight{get{return maxY-minY;}}
 public void FrameModel(Matrix3D b,Matrix3D l,Matrix3D r,double scale){
  // Project every part's conservative local bounding box, including both handle scales,
  // collars and screws. Preserve model scale, and move the cursor bitmap's hotspot
  // instead of translating the model relative to the user's real pointer.
  minX=minY=-4;maxX=maxY=4;measure=true;Model(b,l,r,scale);measure=false;
  int need=Math.Max((int)Math.Ceiling(Margin-minX)+(int)Math.Ceiling(Margin+maxX),(int)Math.Ceiling(Margin-minY)+(int)Math.Ceiling(Margin+maxY));
  int newSize=Math.Max(StandardSize,((need+31)/32)*32);
  if(newSize>1024)throw new InvalidOperationException("Unexpected 3D cursor extent");
  if(Size!=newSize){Size=newSize;color=new uint[W*W];depth=new float[W*W];Pixels=new byte[Size*Size*4];}
  int lx=(int)Math.Ceiling(Margin-minX),hx=(int)Math.Floor(Size-Margin-maxX);
  int ly=(int)Math.Ceiling(Margin-minY),hy=(int)Math.Floor(Size-Margin-maxY);
  HotX=Math.Max(lx,Math.Min(hx,Size/2));HotY=Math.Max(ly,Math.Min(hy,Size/2));
 }
 public bool BoundsFit(){return HotX+minX>=Margin-.001&&HotY+minY>=Margin-.001&&HotX+maxX<=Size-Margin+.001&&HotY+maxY<=Size-Margin+.001;}
 struct Vertex {public double X,Y,Z,NX,NY,NZ;public Vertex(double[] a,int i){X=a[i];Y=a[i+1];Z=a[i+2];NX=a[i+3];NY=a[i+4];NZ=a[i+5];}}
 struct Screen {public float X,Y,Z;public Screen(float x,float y,float z){X=x;Y=y;Z=z;}}
 sealed class Mesh {public Vertex[] Vert;public int[] Index;public Screen[] Pos;public double MinX,MinY,MinZ,MaxX,MaxY,MaxZ;public Mesh(double[] a){var v=new List<Vertex>();var map=new Dictionary<Tuple<float,float,float,float,float,float>,int>();Index=new int[a.Length/6];for(int i=0;i<a.Length;i+=6){var k=Tuple.Create((float)a[i],(float)a[i+1],(float)a[i+2],(float)a[i+3],(float)a[i+4],(float)a[i+5]);int idx;if(!map.TryGetValue(k,out idx)){idx=v.Count;map.Add(k,idx);v.Add(new Vertex(a,i));}Index[i/6]=idx;}Vert=v.ToArray();Pos=new Screen[Vert.Length];MinX=Vert.Min(k=>k.X);MinY=Vert.Min(k=>k.Y);MinZ=Vert.Min(k=>k.Z);MaxX=Vert.Max(k=>k.X);MaxY=Vert.Max(k=>k.Y);MaxZ=Vert.Max(k=>k.Z);}}
 readonly Dictionary<string,Mesh> meshes=new Dictionary<string,Mesh>();
 public CursorRaster(Dictionary<string,object> source){Size=StandardSize;HotX=HotY=Size/2;Pixels=new byte[Size*Size*4];foreach(var kv in source)meshes[kv.Key]=new Mesh(((object[])kv.Value).Select(x=>Convert.ToDouble(x,CultureInfo.InvariantCulture)).ToArray());}
 static double C(double x,double a,double b){return Math.Max(a,Math.Min(b,x));}
 static double Smooth(double a,double b,double x){x=C((x-a)/(b-a),0,1);return x*x*(3-2*x);}
 static Vector3D Unit(Vector3D v){if(v.LengthSquared<1e-10)return new Vector3D(0,0,1);v.Normalize();return v;}
 sealed class Light {public Vector3D D,U,V;public double A,B;public Light(double x,double y,double z,double a,double b){D=Unit(new Vector3D(x,y,z));U=Unit(Vector3D.CrossProduct(D,new Vector3D(0,1,0)));V=Vector3D.CrossProduct(U,D);A=a;B=b;}public double Amount(Vector3D r){double f=Vector3D.DotProduct(r,D);if(f<.16)return 0;double u=Vector3D.DotProduct(r,U)/A,v=Vector3D.DotProduct(r,V)/B;u*=u;v*=v;return Smooth(.16,.7,f)*Math.Exp(-u*u-v*v);}}
 static readonly Light Key=new Light(-.7,-.42,.69,.44,.8),Rim=new Light(.82,.08,.5,.21,.94),Fill=new Light(.12,.76,.64,.77,.24),Back=new Light(.2,-.4,-.95,.63,.8);
 static readonly Vector3D Diffuse=Unit(new Vector3D(-.55,-.7,.7));
 static uint Tone(double r,double g,double b){uint rr=(uint)C(Math.Pow(Math.Max(0,r)/(Math.Max(0,r)+.64),.86)*255+.5,0,255),gg=(uint)C(Math.Pow(Math.Max(0,g)/(Math.Max(0,g)+.64),.86)*255+.5,0,255),bb=(uint)C(Math.Pow(Math.Max(0,b)/(Math.Max(0,b)+.64),.86)*255+.5,0,255);return 0xff000000u|(rr<<16)|(gg<<8)|bb;}
 static uint Shade(Vertex v,Matrix3D m,Matrix3D inv,int metal){
  var n=Unit(new Vector3D(v.NX*inv.M11+v.NY*inv.M12+v.NZ*inv.M13,v.NX*inv.M21+v.NY*inv.M22+v.NZ*inv.M23,v.NX*inv.M31+v.NY*inv.M32+v.NZ*inv.M33));
  var pos=m.Transform(new Point3D(v.X,v.Y,v.Z));var view=Unit(new Vector3D(-pos.X,-pos.Y,13-pos.Z));double nv=Vector3D.DotProduct(view,n);var reflect=n*(2*nv)-view;
  double ramp=Smooth(-.65,.9,reflect.Y),k=Key.Amount(reflect),ri=Rim.Amount(reflect),fi=Fill.Amount(reflect),ba=Back.Amount(reflect)*.55;
  double fres=1-Math.Max(nv,0);fres=fres*fres*fres;double eff=.92+.30*fres,df=.11+.29*Math.Max(Vector3D.DotProduct(n,Diffuse),0);
  double r=(.032+.19*ramp+1.7*k+2*ri+.65*fi+ba)*eff+.46*df,g=(.043+.25*ramp+1.83*k+2.08*ri+.72*fi+ba)*eff+.51*df,b=(.061+.33*ramp+2.10*k+2.20*ri+.83*fi+ba)*eff+.59*df;
  if(metal==1){r=r*.57+.05;g=g*.61+.05;b=b*.67+.05;}else if(metal==2){r=r*.28+.035;g=g*.32+.035;b=b*.39+.035;}else if(metal==3){r=r*.18+.022;g=g*.18+.027;b=b*.18+.036;}
  return Tone(r,g,b);
 }
 public void Clear(){Array.Clear(color,0,color.Length);for(int i=0;i<depth.Length;i++)depth[i]=float.NegativeInfinity;}
 void Triangle(Screen a,Screen b,Screen c,Vertex v,Matrix3D m,Matrix3D inv,int metal){
  float ex=b.X-a.X,ey=b.Y-a.Y,fx=c.X-a.X,fy=c.Y-a.Y,det=ex*fy-ey*fx;if(Math.Abs(det)<.00001f)return;
  int x0=Math.Max(0,(int)Math.Ceiling(Math.Min(a.X,Math.Min(b.X,c.X))-.5f)),x1=Math.Min(W-1,(int)Math.Floor(Math.Max(a.X,Math.Max(b.X,c.X))-.5f)),y0=Math.Max(0,(int)Math.Ceiling(Math.Min(a.Y,Math.Min(b.Y,c.Y))-.5f)),y1=Math.Min(W-1,(int)Math.Floor(Math.Max(a.Y,Math.Max(b.Y,c.Y))-.5f));if(x0>x1||y0>y1)return;
  float invDet=1/det,du=fy*invDet,dv=-ey*invDet,dz1=b.Z-a.Z,dz2=c.Z-a.Z;uint shade=0;
  for(int y=y0;y<=y1;y++){float dy=y+.5f-a.Y,dx=x0+.5f-a.X,u=(dx*fy-dy*fx)*invDet,t=(ex*dy-ey*dx)*invDet;int i=y*W+x0;
   for(int x=x0;x<=x1;x++,i++,u+=du,t+=dv){if(u>=-.00001f&&t>=-.00001f&&u+t<=1.00001f){float z=a.Z+u*dz1+t*dz2;if(z>depth[i]){if(shade==0)shade=Shade(v,m,inv,metal);depth[i]=z;color[i]=shade;}}}}
 }
 void Part(string key,int metal,Matrix3D m,double scale){var mesh=meshes[key];if(measure){
  for(int i=0;i<8;i++){var v=m.Transform(new Point3D((i&1)==0?mesh.MinX:mesh.MaxX,(i&2)==0?mesh.MinY:mesh.MaxY,(i&4)==0?mesh.MinZ:mesh.MaxZ));double d=13-v.Z;if(d<=.001)throw new InvalidOperationException("3D geometry crossed camera plane");double x=v.X*13/d*scale,y=v.Y*13/d*scale;minX=Math.Min(minX,x);minY=Math.Min(minY,y);maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);}return;
 }var verts=mesh.Vert;var screen=mesh.Pos;double ds=scale*SS;var inv=m;inv.Invert();for(int i=0;i<verts.Length;i++){var v=verts[i];double x=v.X*m.M11+v.Y*m.M21+v.Z*m.M31+m.OffsetX,y=v.X*m.M12+v.Y*m.M22+v.Z*m.M32+m.OffsetY,z=v.X*m.M13+v.Y*m.M23+v.Z*m.M33+m.OffsetZ;double persp=13/(13-z);screen[i]=new Screen((float)(Ox+x*persp*ds),(float)(Oy+y*persp*ds),(float)(1/(13-z)));}var ix=mesh.Index;for(int i=0;i<ix.Length;i+=3)Triangle(screen[ix[i]],screen[ix[i+1]],screen[ix[i+2]],verts[ix[i]],m,inv,metal);}
 void Handle(Matrix3D h,double scale){foreach(int z in new[]{-1,1}){var plate=Matrix3D.Identity;plate.Scale(new Vector3D(1,1,.31));plate.Translate(new Vector3D(0,0,z*.247));plate.Append(h);Part("handle",0,plate,scale);Part("side",1,plate,scale);var a=Matrix3D.Identity;a.Translate(new Vector3D(0,0,z*.345));a.Append(h);Part("pivot",0,a,scale);a=Matrix3D.Identity;a.Translate(new Vector3D(0,0,z*.411));a.Append(h);Part("cap",3,a,scale);a=Matrix3D.Identity;a.Translate(new Vector3D(0,3.03,z*.33));a.Append(h);Part("stud",2,a,scale);}Part("collar",1,h,scale);var end=Matrix3D.Identity;end.Scale(new Vector3D(1,1,.88));end.Translate(new Vector3D(0,2.94,0));end.Append(h);Part("collar",1,end,scale);}
 public void Model(Matrix3D b,Matrix3D l,Matrix3D r,double scale){Part("blade",0,b,scale);Handle(l,scale);Handle(r,scale);}
 public void Trail(Point a,Point b,double opacity,double radius){float ax=(float)(a.X*SS+Ox),ay=(float)(a.Y*SS+Oy),bx=(float)(b.X*SS+Ox),by=(float)(b.Y*SS+Oy),dx=bx-ax,dy=by-ay,di=dx*dx+dy*dy;if(di<.01||di>W*W)return;float r=(float)(radius*SS),rr=r*r;int x0=Math.Max(0,(int)Math.Floor(Math.Min(ax,bx)-r)),x1=Math.Min(W-1,(int)Math.Ceiling(Math.Max(ax,bx)+r)),y0=Math.Max(0,(int)Math.Floor(Math.Min(ay,by)-r)),y1=Math.Min(W-1,(int)Math.Ceiling(Math.Max(ay,by)+r));uint al=(uint)(C(opacity,0,1)*255),col=(al<<24)|((al*238/255)<<16)|((al*246/255)<<8)|al;for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){float u=(float)C(((x+.5f-ax)*dx+(y+.5f-ay)*dy)/di,0,1),mx=x+.5f-(ax+u*dx),my=y+.5f-(ay+u*dy);if(mx*mx+my*my<=rr){int i=y*W+x;int edge=Math.Min(Math.Min(x,W-1-x),Math.Min(y,W-1-y));uint fade=(uint)Math.Min(al,al*Math.Max(0,edge)/(4*SS));uint shaded=fade==al?col:(fade<<24)|((fade*238/255)<<16)|((fade*246/255)<<8)|fade;if((color[i]>>24)<fade)color[i]=shaded;}}}
 public void Finish(){for(int y=Oy-6;y<=Oy+6;y++)for(int x=Ox-6;x<=Ox+6;x++){float d=(x-Ox+.5f)*(x-Ox+.5f)+(y-Oy+.5f)*(y-Oy+.5f);if(d<30)color[y*W+x]=d<13?0xffffffffu:0xff11151bu;}for(int y=0;y<Size;y++)for(int x=0;x<Size;x++){int j=y*SS*W+x*SS;uint a=color[j],b=color[j+1],c=color[j+W],d=color[j+W+1];int k=(y*Size+x)*4;for(int sh=0;sh<4;sh++){int shift=8*sh;Pixels[k+sh]=(byte)((((a>>shift)&255)+((b>>shift)&255)+((c>>shift)&255)+((d>>shift)&255)+2)/4);}}}
}


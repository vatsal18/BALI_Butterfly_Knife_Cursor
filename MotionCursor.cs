using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;
internal sealed class MotionCursor {
 readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=int.MaxValue,RecursionLimit=100};
 readonly CursorRaster raster;
 public byte[] Pixels{get{return raster.Pixels;}} public int Size{get{return raster.Size;}} public int HotX{get{return raster.HotX;}} public int HotY{get{return raster.HotY;}}
 Matrix3D bm,lm,rm,prevB,prevL,prevR;double prevScale;bool haveImage,hadTrails;
 readonly Stopwatch clock=Stopwatch.StartNew();
 readonly List<Tuple<Point,double>>[] paths={new List<Tuple<Point,double>>(),new List<Tuple<Point,double>>(),new List<Tuple<Point,double>>()};
 readonly double[][] frames;readonly double[][][] clicks;readonly Slot[] slots;readonly double period,basePeriod;
 readonly Vector3D anchor;readonly Quaternion restQ;
 struct Slot{public double Start,Length,Bridge;}
 struct Pose {public Quaternion Q;public double L,R;public Pose(Quaternion q,double l,double r){Q=q;L=l;R=r;}}
 Pose pose,seed;double phase,lastWheel=-1e9,deadline,lastTime,lastActualMove=-1e9,lastMove=-1e9,transitionAt,zoom=1,zoomTarget=1,zoomStart=1,zoomAt,zoomDuration=115,clickAt,px,py,vx,vy;int burst=0,dir=1,mode=0;bool seen,held,folded,paused,allowScroll=true,allowBoost=true,allowClick=true,allowFold=true,allowTrails=true,allowIdle=false;double cursorSize=68,response=86,idleDue=5000; // mode: 0 tracking, 1 entry, 2 trick, 3 settle, 4 click
 
 static double D(object v){return Convert.ToDouble(v,CultureInfo.InvariantCulture);}static object[] A(object v){return (object[])v;}static Dictionary<string,object> O(object v){return (Dictionary<string,object>)v;}
 static double[] V(object v){return A(v).Select(D).ToArray();}static double C(double x,double lo,double hi){return Math.Max(lo,Math.Min(hi,x));}static double E(double u){u=C(u,0,1);return u*u*(3-2*u);}static double M(double a,double b,double t){return a+(b-a)*t;}
 static Quaternion Q(double[] a){return new Quaternion(a[1],a[2],a[3],a[0]);}
 static Quaternion Rot(double x,double y,double z){var m=Matrix3D.Identity;m.Rotate(new Quaternion(new Vector3D(0,1,0),y));m.Rotate(new Quaternion(new Vector3D(1,0,0),x));m.Rotate(new Quaternion(new Vector3D(0,0,1),z));return MatrixQ(m);}
 static Quaternion MatrixQ(Matrix3D m){double tr=m.M11+m.M22+m.M33,w,x,y,z;if(tr>0){double s=Math.Sqrt(tr+1)*2;w=.25*s;x=(m.M23-m.M32)/s;y=(m.M31-m.M13)/s;z=(m.M12-m.M21)/s;}else if(m.M11>m.M22&&m.M11>m.M33){double s=Math.Sqrt(1+m.M11-m.M22-m.M33)*2;w=(m.M23-m.M32)/s;x=.25*s;y=(m.M21+m.M12)/s;z=(m.M31+m.M13)/s;}else if(m.M22>m.M33){double s=Math.Sqrt(1+m.M22-m.M11-m.M33)*2;w=(m.M31-m.M13)/s;x=(m.M21+m.M12)/s;y=.25*s;z=(m.M32+m.M23)/s;}else{double s=Math.Sqrt(1+m.M33-m.M11-m.M22)*2;w=(m.M12-m.M21)/s;x=(m.M31+m.M13)/s;y=(m.M32+m.M23)/s;z=.25*s;}var q=new Quaternion(x,y,z,w);q.Normalize();return q;}
 static Matrix3D Mat(double[] a){return new Matrix3D(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],a[8],a[9],a[10],a[11],a[12],a[13],a[14],a[15]);}

 public MotionCursor(string folder){
  var data=O(json.DeserializeObject(File.ReadAllText(Path.Combine(folder,"motion.json"))));raster=new CursorRaster(O(data["meshes"]));
  period=D(data["routinePeriod"]);basePeriod=D(data["basePeriod"]);var av=V(data["anchor"]);anchor=new Vector3D(av[0],av[1],av[2]);frames=A(data["routine"]).Select(V).ToArray();clicks=A(data["click"]).Select(t=>A(t).Select(V).ToArray()).ToArray();slots=A(data["slots"]).Select(o=>{var z=O(o);return new Slot{Start=D(z["start"]),Length=D(z["length"]),Bridge=D(z["bridge"])};}).ToArray();
  restQ=Rot(20,-33,-32);pose=new Pose(restQ,9,-9);seed=pose;

 SetPose(pose);
 }
 public string TestBounds(){
 int count=0,shifted=0,largest=0,oversized=0;double maxW=0,maxH=0;double[] scales={44/6.8,68/6.8,96/6.8,44/6.8*2,68/6.8*2,96/6.8*2};foreach(double scale in scales){
  foreach(var f in frames){SetPose(new Pose(Q(f),f[4],f[5]));Check(scale,ref count,ref shifted,ref largest,ref oversized,ref maxW,ref maxH);}
  foreach(var f in clicks){bm=Mat(f[0]);lm=Mat(f[1]);rm=Mat(f[2]);Check(scale,ref count,ref shifted,ref largest,ref oversized,ref maxW,ref maxH);}
  SetPose(Rest());Check(scale,ref count,ref shifted,ref largest,ref oversized,ref maxW,ref maxH);
  foreach(double x in new[]{0.0,20.0,40.0})foreach(double y in new[]{-57.0,-33.0,-9.0})foreach(double z in new[]{-41.0,-32.0,-23.0}){SetPose(new Pose(Rot(x,y,z),9,-9));Check(scale,ref count,ref shifted,ref largest,ref oversized,ref maxW,ref maxH);SetPose(new Pose(Rot(x,y,z),161,-161));Check(scale,ref count,ref shifted,ref largest,ref oversized,ref maxW,ref maxH);}
 }
 SetPose(Rest());haveImage=false;
 return "PASS: "+count+" pose/size combinations; "+shifted+" shifted hotspots; "+oversized+" expanded bitmaps; maximum canvas "+largest+"px, conservative projected extent "+maxW.ToString("F1")+" x "+maxH.ToString("F1")+"px; all model bounds fit inside padded native cursor frame.";
}
 void Check(double scale,ref int count,ref int shifted,ref int largest,ref int oversized,ref double maxW,ref double maxH){raster.FrameModel(bm,lm,rm,scale);if(!raster.BoundsFit())throw new Exception("Cursor geometry exceeds padded frame");count++;if(raster.HotX!=raster.Size/2||raster.HotY!=raster.Size/2)shifted++;if(raster.Size>CursorRaster.StandardSize)oversized++;largest=Math.Max(largest,raster.Size);maxW=Math.Max(maxW,raster.MeasuredWidth);maxH=Math.Max(maxH,raster.MeasuredHeight);}
 public void RenderExtreme(){
  double best=-1;double[] chosen=null;double scale=96/6.8*2;
  foreach(var f in frames){SetPose(new Pose(Q(f),f[4],f[5]));raster.FrameModel(bm,lm,rm,scale);double shift=Math.Abs(raster.HotX-raster.Size/2)+Math.Abs(raster.HotY-raster.Size/2);if(shift>best){best=shift;chosen=f;}}
  SetPose(new Pose(Q(chosen),chosen[4],chosen[5]));raster.FrameModel(bm,lm,rm,scale);
  if(!raster.BoundsFit()||best<=0)throw new Exception("Extreme framing did not demonstrate moving hotspot");
  raster.Clear();raster.Model(bm,lm,rm,scale);raster.Finish();
  for(int i=0;i<raster.Size;i++){int last=raster.Size-1;if(raster.Pixels[(i*4)+3]!=0||raster.Pixels[(last*raster.Size+i)*4+3]!=0||raster.Pixels[(i*raster.Size)*4+3]!=0||raster.Pixels[(i*raster.Size+last)*4+3]!=0)throw new Exception("Rendered extreme model touched outer bitmap edge");}
 }
 public void MovePointer(double x,double y){Move(x,y,clock.Elapsed.TotalMilliseconds);}
 public void WheelPointer(double delta){if(allowScroll)Wheel(delta,clock.Elapsed.TotalMilliseconds);}
 public void Button(bool pressed,bool click){held=pressed;if(!pressed&&click&&allowClick){mode=4;clickAt=clock.Elapsed.TotalMilliseconds;folded=false;idleDue=clickAt+6500;}}
 public void Fold(){if(allowFold){folded=!folded;mode=0;}}
 double Wrap(double p){return ((p%period)+period)%period;}
 Pose At(double p){double f=Wrap(p)/(period/(frames.Length-1));int i=Math.Min(frames.Length-2,(int)f);double u=f-i;var a=frames[i];var b=frames[i+1];return new Pose(Quaternion.Slerp(Q(a),Q(b),u),M(a[4],b[4],u),M(a[5],b[5],u));}
 Pose Blend(Pose a,Pose b,double u){return new Pose(Quaternion.Slerp(a.Q,b.Q,u),M(a.L,b.L,u),M(a.R,b.R,u));}
 Pose Rest(){return new Pose(restQ,9,-9);}
 void SetPose(Pose p){pose=p;var root=Matrix3D.Identity;root.Rotate(p.Q);var rotated=root.Transform(new Vector3D(0,3.38,0));root.Translate(anchor-rotated);bm=root;var a=Matrix3D.Identity;a.Rotate(new Quaternion(new Vector3D(0,0,1),p.L));a.Translate(new Vector3D(-.43,3.38,0));a.Append(root);lm=a;var b=Matrix3D.Identity;b.Rotate(new Quaternion(new Vector3D(0,0,1),p.R));b.Translate(new Vector3D(.43,3.38,0));b.Append(root);rm=b;}
 void Aim(double n,double now){if(n==zoomTarget)return;zoomStart=zoom;zoomTarget=n;zoomAt=now;zoomDuration=n>zoom?115:205;}
 void Wheel(double delta,double now){double grace=now-lastActualMove<=180?780:320;bool same=now<=deadline||now-lastWheel<=grace;burst=same?Math.Max(1,burst)+1:1;lastWheel=now;idleDue=now+6500;deadline=Math.Max(same?deadline:0,now+grace);if(burst>=2&&allowBoost)Aim(2,now);if(mode==1||mode==2)return;if(mode!=3)phase=delta<0?slots[0].Length:0;dir=delta<0?-1:1;seed=pose;mode=1;transitionAt=now;folded=false;}
 void Move(double x,double y,double now){if(seen){double dx=x-px,dy=y-py;if(Math.Sqrt(dx*dx+dy*dy)>.35){lastActualMove=now;idleDue=now+5000;if(now<=deadline)deadline=Math.Max(deadline,lastWheel+780);double dt=C((now-lastMove)/1000,.005,.15);vx=C(.12*vx+.88*dx/dt,-2200,2200);vy=C(.12*vy+.88*dy/dt,-2200,2200);lastMove=now;}}px=x;py=y;seen=true;}
 public void Handle(string message){var m=O(json.DeserializeObject(message));string type=(string)m["type"];double now=clock.Elapsed.TotalMilliseconds;if(type=="config"){cursorSize=C(D(m["size"]),44,96);response=C(D(m["feel"]),0,100);allowScroll=(bool)m["scroll"];allowBoost=(bool)m["boost"];allowClick=(bool)m["click"];allowFold=(bool)m["fold"];allowTrails=(bool)m["trails"];allowIdle=(bool)m["idle"];if(!allowBoost)Aim(1,now);if(!allowScroll&&(mode==1||mode==2||mode==3)){mode=0;Aim(1,now);}if(!allowTrails)ClearTrails();}else if(type=="move"||type=="wheel"){Move(D(m["x"]),D(m["y"]),now);if(type=="wheel"&&allowScroll)Wheel(D(m["delta"]),now);}else if(type=="down")held=true;else if(type=="up"){held=false;if((bool)m["click"]&&allowClick){mode=4;clickAt=now;folded=false;idleDue=now+6500;}}else if(type=="fold"&&allowFold){folded=!folded;mode=0;}else if(type=="pause"){paused=true;mode=0;Aim(1,now);ClearTrails();seen=false;held=false;folded=false;haveImage=false;}else if(type=="resume"){paused=false;seen=false;}}
 public bool Frame(){if(paused||!seen)return false;double now=clock.Elapsed.TotalMilliseconds,dt=Math.Min(100,Math.Max(0,now-lastTime));lastTime=now;if(mode==0&&allowIdle&&!held&&!folded&&now>idleDue){phase=0;dir=1;seed=pose;mode=1;transitionAt=now;deadline=now+320;idleDue=now+8000;}bool fx=mode!=0;if(zoomTarget>1&&now>=deadline)Aim(1,now);zoom=M(zoomStart,zoomTarget,E((now-zoomAt)/zoomDuration));double scale=cursorSize/6.8*zoom;
  if(mode==1||mode==2){double step=dt*basePeriod/(basePeriod*1000*(1.12-response/100*.24)-12);var cur=slots.LastOrDefault(s=>phase>=s.Start);if(cur.Length==0)cur=slots[0];double exit=cur.Start+(dir>0?cur.Length:0),dist=dir>0?Wrap(exit-phase):Wrap(phase-exit);bool released=now>=deadline;if(mode==2&&released&&(phase>cur.Start+cur.Length||dist<=step+.00001)){if(phase<=cur.Start+cur.Length)phase=exit;seed=At(phase);SetPose(seed);mode=3;transitionAt=now;}else{phase=Wrap(phase+dir*step);var p=At(phase);if(mode==1){double u=E((now-transitionAt)/125);SetPose(Blend(seed,p,u));if(u>=1)mode=2;}else SetPose(p);}}
  else if(mode==3){double u=E((now-transitionAt)/190);SetPose(Blend(seed,Rest(),u));if(u>=1)mode=0;}
  else if(mode==4){double t=C((now-clickAt)/240,0,1);int i=Math.Min(clicks.Length-1,(int)Math.Round(t*(clicks.Length-1)));bm=Mat(clicks[i][0]);lm=Mat(clicks[i][1]);rm=Mat(clicks[i][2]);if(t>=1){mode=0;pose=Rest();}}
  else{if(now-lastMove>18){double decay=Math.Exp(-dt/1000*19);vx*=decay;vy*=decay;}var p=new Pose(Rot(20+C(vy/68,-20,20)-(held?12:0),-33+C(-vx/60,-24,24),-32+C(-vx/120,-9,9)),folded?161:C(9+vx/140+vy/220,6,28)+(held?14:0),folded?-161:C(-9+vx/140-vy/220,-28,-6)-(held?12:0));double qdot= Math.Abs(pose.Q.X*p.Q.X+pose.Q.Y*p.Q.Y+pose.Q.Z*p.Q.Z+pose.Q.W*p.Q.W);
  SetPose(qdot>.9999998&&Math.Abs(pose.L-p.L)<.015&&Math.Abs(pose.R-p.R)<.015?p:Blend(pose,p,1-Math.Exp(-dt*.035)));}
  if(fx&&allowTrails)SampleTrails(now,scale);else ClearTrails();
  bool dirty=!haveImage||!bm.Equals(prevB)||!lm.Equals(prevL)||!rm.Equals(prevR)||Math.Abs(scale-prevScale)>.0001||fx&&allowTrails||hadTrails;
  if(!dirty)return false;haveImage=true;prevB=bm;prevL=lm;prevR=rm;prevScale=scale;hadTrails=fx&&allowTrails;
  raster.FrameModel(bm,lm,rm,scale);raster.Clear();if(hadTrails)PaintTrails(now);raster.Model(bm,lm,rm,scale);raster.Finish();return true;
 }

 Point Project(Matrix3D matrix,Point3D p,double scale){var v=matrix.Transform(p);double z=13/(13-v.Z);return new Point(v.X*z*scale+px,v.Y*z*scale+py);}
 void SampleTrails(double now,double scale){var pts=new[]{Project(bm,new Point3D(0,.02,0),scale),Project(lm,new Point3D(0,3.21,0),scale),Project(rm,new Point3D(0,3.21,0),scale)};for(int j=0;j<3;j++){var path=paths[j];path.Add(Tuple.Create(pts[j],now));path.RemoveAll(t=>now-t.Item2>95);}}
 void PaintTrails(double now){foreach(var path in paths)for(int i=1;i<path.Count;i++){var a=path[i-1];var b=path[i];var aa=new Point(a.Item1.X-px,a.Item1.Y-py);var bb=new Point(b.Item1.X-px,b.Item1.Y-py);double dd=(aa-bb).LengthSquared;if(dd<.7||dd>10000)continue;raster.Trail(aa,bb,C(1-(now-b.Item2)/95,0,1)*.8,.7*zoom);}}
 void ClearTrails(){foreach(var p in paths)p.Clear();}
}


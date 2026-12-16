using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media.Media3D;
// Scroll intensity is an exponentially decaying, timestamped detent accumulator.
internal sealed class ScrollTempo {
 double energy,lastPulse=-1e9,cadence=.18,rate=.72;
 public double Rate {get{return rate;}}
 public double Grace {get{return Math.Max(.52,Math.Min(.85,.35+1.3*cadence));}}
 public void Reset(){energy=0;lastPulse=-1e9;cadence=.18;rate=.72;}
 public void Pulse(double ticks,double t){
  if(!Double.IsNaN(ticks)&&!Double.IsInfinity(ticks)&&Math.Abs(ticks)>0){
   t=Math.Max(lastPulse,t);double gap=t-lastPulse;
   energy*=Math.Exp(-Math.Min(gap,5)/.18);
   if(gap>=.025&&gap<=.8)cadence=.65*cadence+.35*gap;
   energy=Math.Min(7,energy+Math.Min(6,Math.Abs(ticks)));lastPulse=t;
  }
 }
 public double Update(double now,double dt){
  double live=energy*Math.Exp(-Math.Max(0,now-lastPulse)/.18);
  double target=Math.Max(.48,Math.Min(2.65,.48+.49*live));
  rate+=(target-rate)*(1-Math.Exp(-Math.Max(0,dt)/.105));return rate;
 }
}
// 50 preserves the existing v1.2.1 shutter. Higher settings lengthen and
// strengthen exposure; zero bypasses both knife and streak blur.
internal static class BlurProfile {
 public const int Default=50;
 public static double Level(double n){return Math.Max(0,Math.Min(100,n));}
 public static double Length(double n){return .25+1.5*Level(n)/100;}
 public static double Strength(double n){return Math.Min(1.5,Level(n)/50);}
 public static double Fraction(double n,double interval){return Math.Min(.9*Length(n),11/Math.Max(3,interval)*Length(n));}
 public static double Cap(double n,double size,double zoom){return Math.Min(42,Math.Min(26,13+size/68*zoom*5)*Length(n));}
}
internal sealed class MotionCursor {
 readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=int.MaxValue,RecursionLimit=100};
 readonly CursorRaster raster;
 public byte[] Pixels{get{return raster.Pixels;}} public int Size{get{return raster.Size;}} public int HotX{get{return raster.HotX;}} public int HotY{get{return raster.HotY;}}
 Matrix3D bm,lm,rm,prevB,prevL,prevR;double prevScale;bool haveImage,hadTrails,hadBlur;double lastRendered;
 readonly Stopwatch clock=Stopwatch.StartNew();
 readonly List<Tuple<Point,double>>[] paths={new List<Tuple<Point,double>>(),new List<Tuple<Point,double>>(),new List<Tuple<Point,double>>()};
 readonly double[][] frames;readonly double[][][] clicks;readonly Slot[] slots;readonly double period,basePeriod;
 readonly Vector3D anchor;readonly Quaternion restQ;
 struct Slot{public double Start,Length,Bridge;}
 struct Pose {public Quaternion Q;public double L,R;public Pose(Quaternion q,double l,double r){Q=q;L=l;R=r;}}
 readonly ScrollTempo tempo=new ScrollTempo(); uint rng=0x8A5CB731; int clip=0,prevClip=-1,clipDir=1; double travel,clipDL,clipDR; Quaternion alignment; bool clipReady; int wheelDir=1;
 Pose pose,seed;double lastWheel=-1e9,deadline,lastTime,lastActualMove=-1e9,lastMove=-1e9,transitionAt,zoom=1,zoomTarget=1,zoomStart=1,zoomAt,zoomDuration=115,clickAt,px,py,vx,vy;int burst=0,mode=0;bool seen,held,folded,paused,allowScroll=true,allowBoost=true,allowClick=true,allowFold=true,allowTrails=true,allowBlur=true,allowIdle=false;double cursorSize=68,response=86,blurLevel=BlurProfile.Default,idleDue=5000; // mode: 0 tracking, 1 entry, 2 trick, 3 settle, 4 click
 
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
 public string TestMotionBlur(){
  // Same current pose with one slow and one fast shutter vector. Verify that
  // extra visible pixels come from the geometry, not the hotspot, and that
  // alpha remains premultiplied and never touches the expanded canvas edge.
  int chosen=-1;double fastest=0;double scale=96/6.8*2;
  for(int i=5;i<frames.Length-1;i++){var a=frames[i-5];var b=frames[i];double dot=Math.Abs(a[0]*b[0]+a[1]*b[1]+a[2]*b[2]+a[3]*b[3]);double motion=1-dot+Math.Abs(a[4]-b[4])/180+Math.Abs(a[5]-b[5])/180;if(motion>fastest){fastest=motion;chosen=i;}}
  var old=frames[chosen-5];var cur=frames[chosen];SetPose(new Pose(Q(old),old[4],old[5]));Matrix3D b0=bm,l0=lm,r0=rm;
  SetPose(new Pose(Q(cur),cur[4],cur[5]));
  raster.NoExposure();raster.FrameModel(bm,lm,rm,scale,28);raster.Clear();raster.Model(bm,lm,rm,scale);raster.Finish();
  byte[] sharp=(byte[])raster.Pixels.Clone();int hotX=raster.HotX,hotY=raster.HotY,side=raster.Size;
  SaveFrame("motion-sharp.png");
  raster.SetExposure(b0,l0,r0,.12,26);raster.Clear();raster.Model(bm,lm,rm,scale);raster.Finish();int slow=raster.BlurPixels;
  raster.SetExposure(b0,l0,r0,.90,26);var timer=Stopwatch.StartNew();raster.Clear();raster.Model(bm,lm,rm,scale);raster.Finish();timer.Stop();int fast=raster.BlurPixels;SaveFrame("motion-blur.png");
  if(fast<=slow||fast<25)throw new Exception("Fast motion blur did not add more exposure");
  int hot=(hotY*side+hotX)*4;for(int c=0;c<4;c++)if(sharp[hot+c]!=raster.Pixels[hot+c])throw new Exception("Hotspot was blurred");
  for(int y=0;y<side;y++)for(int x=0;x<side;x++){int k=(y*side+x)*4;byte a=raster.Pixels[k+3];for(int c=0;c<3;c++)if(raster.Pixels[k+c]>a)throw new Exception("Non-premultiplied motion color");if((x==0||y==0||x==side-1||y==side-1)&&a!=0)throw new Exception("Motion blur clipped");}
  // Levels should produce a monotonic increase compared to the same sharp
  // frame and a zero level must not render any motion exposure.
  var coverage=new List<long>();var streakCoverage=new List<long>();double maxFrameMs=0;
  foreach(int level in new[]{0,25,50,100}){
   raster.FrameModel(bm,lm,rm,scale,44);
   raster.SetExposure(b0,l0,r0,BlurProfile.Fraction(level,16),BlurProfile.Cap(level,96,2),BlurProfile.Strength(level));
   var levelTimer=Stopwatch.StartNew();raster.Clear();raster.Model(bm,lm,rm,scale);raster.Finish();levelTimer.Stop();if(level==100)maxFrameMs=levelTimer.Elapsed.TotalMilliseconds;SaveFrame("knife-level-"+level+".png");
   long alpha=0;for(int k=3;k<raster.Pixels.Length;k+=4)alpha+=raster.Pixels[k];coverage.Add(alpha);
   if(level==0&&raster.BlurPixels!=0)throw new Exception("Zero blur level still blurred the knife");
   for(int x=0;x<raster.Size;x++){int last=raster.Size-1;if(raster.Pixels[x*4+3]!=0||raster.Pixels[(last*raster.Size+x)*4+3]!=0||raster.Pixels[(x*raster.Size)*4+3]!=0||raster.Pixels[(x*raster.Size+last)*4+3]!=0)throw new Exception("Max blur clipped at the cursor edge");}
   raster.NoExposure();raster.Clear();raster.Trail(new Point(-20,14),new Point(20,14),.8,.8,BlurProfile.Strength(level));raster.Finish();SaveFrame("streak-level-"+level+".png");
   alpha=0;for(int k=3;k<raster.Pixels.Length;k+=4)alpha+=raster.Pixels[k];streakCoverage.Add(alpha);
  }
  for(int i=1;i<coverage.Count;i++)if(coverage[i]<=coverage[i-1]||streakCoverage[i]<=streakCoverage[i-1])throw new Exception("Blur intensity was not monotonic");
  string levels="; slider knife alpha "+String.Join("/",coverage)+", streak alpha "+String.Join("/",streakCoverage)+", maximum-intensity offscreen frame "+maxFrameMs.ToString("F1")+" ms";
  raster.NoExposure();SetPose(Rest());haveImage=false;hadBlur=false;
  return "PASS: velocity blur expands with speed ("+slow+" vs "+fast+" affected pixels), sharp hotspot, correctly premultiplied alpha and padded edges. Extreme off-screen blur frame "+timer.Elapsed.TotalMilliseconds.ToString("F1")+" ms. "+levels+"." ;
 }
 void SaveFrame(string filename){var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(raster.Size,raster.Size,96,96,System.Windows.Media.PixelFormats.Pbgra32,null,raster.Pixels,raster.Size*4)));using(var output=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,filename)))png.Save(output);}
 public void RenderExtreme(){
  raster.NoExposure();double best=-1;double[] chosen=null;double scale=96/6.8*2;
  foreach(var f in frames){SetPose(new Pose(Q(f),f[4],f[5]));raster.FrameModel(bm,lm,rm,scale);double shift=Math.Abs(raster.HotX-raster.Size/2)+Math.Abs(raster.HotY-raster.Size/2);if(shift>best){best=shift;chosen=f;}}
  SetPose(new Pose(Q(chosen),chosen[4],chosen[5]));raster.FrameModel(bm,lm,rm,scale);
  if(!raster.BoundsFit()||best<=0)throw new Exception("Extreme framing did not demonstrate moving hotspot");
  raster.Clear();raster.Model(bm,lm,rm,scale);raster.Finish();
  for(int i=0;i<raster.Size;i++){int last=raster.Size-1;if(raster.Pixels[(i*4)+3]!=0||raster.Pixels[(last*raster.Size+i)*4+3]!=0||raster.Pixels[(i*raster.Size)*4+3]!=0||raster.Pixels[(i*raster.Size+last)*4+3]!=0)throw new Exception("Rendered extreme model touched outer bitmap edge");}
 }
 public void MovePointer(double x,double y){Move(x,y,clock.Elapsed.TotalMilliseconds);}
 public void WheelPointer(double delta){double now=clock.Elapsed.TotalMilliseconds;if(allowScroll)Wheel(delta/120,now,now);}
 public void WheelPointer(double delta,uint eventTick){double now=clock.Elapsed.TotalMilliseconds;uint age=unchecked((uint)Environment.TickCount-eventTick);if(allowScroll)Wheel(delta/120,now,now-Math.Min((double)age,800));}
 public void Button(bool pressed,bool click){held=pressed;if(!pressed&&click&&allowClick){tempo.Reset();clipReady=false;mode=4;clickAt=clock.Elapsed.TotalMilliseconds;folded=false;idleDue=clickAt+6500;}}
 public void Fold(){if(allowFold){folded=!folded;mode=0;clipReady=false;tempo.Reset();}}
 double Wrap(double p){return ((p%period)+period)%period;}
 Pose At(double p){double f=Wrap(p)/(period/(frames.Length-1));int i=Math.Min(frames.Length-2,(int)f);double u=f-i;var a=frames[i];var b=frames[i+1];return new Pose(Quaternion.Slerp(Q(a),Q(b),u),M(a[4],b[4],u),M(a[5],b[5],u));}
 Pose Blend(Pose a,Pose b,double u){return new Pose(Quaternion.Slerp(a.Q,b.Q,u),M(a.L,b.L,u),M(a.R,b.R,u));}
 Pose Rest(){return new Pose(restQ,9,-9);}
 // Rebase each captured clip on the exact final orientation of its predecessor.
 // Relative quaternion motion stays intact, while the two hinge angles ease
 // through their small endpoint differences. No reset to rest between clips.
 uint NextRandom(){rng^=rng<<13;rng^=rng>>17;rng^=rng<<5;return rng;}
 void BeginClip(int index,int direction,Pose from){
  prevClip=clipReady?clip:-1;clip=index;clipDir=direction;travel=0;
  Slot s=slots[clip];Pose first=At(s.Start+(clipDir<0?s.Length:0));Quaternion inv=first.Q;inv.Invert();
  alignment=from.Q*inv;alignment.Normalize();clipDL=from.L-first.L;clipDR=from.R-first.R;clipReady=true;
 }
 Pose ClipPose(){
  Slot s=slots[clip];Pose p=At(s.Start+(clipDir>0?travel:s.Length-travel));Quaternion q=alignment*p.Q;q.Normalize();
  double fade=1-E(travel/.11);return new Pose(q,p.L+clipDL*fade,p.R+clipDR*fade);
 }
 int ChooseClip(){
  var candidates=new List<int>();for(int i=0;i<slots.Length;i++)if(i!=clip&&i!=prevClip)candidates.Add(i);
  if(candidates.Count==0)for(int i=0;i<slots.Length;i++)if(i!=clip&&i!=prevClip)candidates.Add(i);
  if(candidates.Count==0)for(int i=0;i<slots.Length;i++)if(i!=clip)candidates.Add(i);
  if(candidates.Count==0)return clip;
  return candidates[(int)(NextRandom()%(uint)candidates.Count)];
 }
 int ChooseDirection(){return NextRandom()%5==0?-wheelDir:wheelDir;}
 Pose AdvanceClip(double step,bool stopAtBoundary,out bool boundary){
  boundary=false;Pose result=ClipPose();while(step>1e-8){
   double remaining=Math.Max(0,slots[clip].Length-travel),take=Math.Min(step,remaining);
   travel+=take;step-=take;result=ClipPose();
   if(remaining-take<=1e-8){boundary=true;if(stopAtBoundary)break;BeginClip(ChooseClip(),ChooseDirection(),result);}
  }
  return result;
 }
 void BeginFlow(double now,int direction){wheelDir=direction;seed=pose;BeginClip(clipReady?ChooseClip():0,wheelDir,pose);mode=1;transitionAt=now;folded=false;}
 public string TestScrollFlow(){
  var slow=new ScrollTempo();var fast=new ScrollTempo();double sumSlow=0,sumFast=0;
  for(int i=0;i<600;i++){double t=i/120.0;if(i%48==0)slow.Pulse(1,t);if(i%6==0)fast.Pulse(1,t);
   double a=slow.Update(t,1.0/120),b=fast.Update(t,1.0/120);if(i>=120){sumSlow+=a;sumFast+=b;}}
  if(sumFast<sumSlow*1.6)throw new Exception("Fast scrolling did not accelerate motion");
  double peak=fast.Rate;for(int i=600;i<720;i++)fast.Update(i/120.0,1.0/120);if(fast.Rate>=peak*.75)throw new Exception("Scroll speed failed to decay");
  // Verify actual clip seams, extended non-repeating order and transformed poses.
  clipReady=false;prevClip=-1;wheelDir=1;BeginClip(0,1,Rest());var order=new List<int>();int reverse=0;
  for(int i=0;i<80;i++){
   int old=clip;travel=slots[clip].Length;Pose end=ClipPose();int next=ChooseClip();int d=ChooseDirection();
   if(next==old&&slots.Length>1)throw new Exception("Repeated trick");if(d<0)reverse++;
   BeginClip(next,d,end);Pose start=ClipPose();double dot=Math.Abs(end.Q.X*start.Q.X+end.Q.Y*start.Q.Y+end.Q.Z*start.Q.Z+end.Q.W*start.Q.W);
   if(dot<.999999||Math.Abs(end.L-start.L)>1e-6||Math.Abs(end.R-start.R)>1e-6)throw new Exception("Discontinuous clip seam");
   order.Add(next);for(int j=0;j<=12;j++){travel=slots[clip].Length*j/12;SetPose(ClipPose());raster.FrameModel(bm,lm,rm,96/6.8*2);if(!raster.BoundsFit())throw new Exception("Extended trick exceeded cursor frame");}
  }
  if(order.Distinct().Count()<Math.Min(4,slots.Length)||reverse==0)throw new Exception("Insufficient trick variety");
  bool repeats=true;for(int i=4;i<order.Count;i++)if(order[i]!=order[i%4]){repeats=false;break;}if(repeats)throw new Exception("Four-clip sequence repeated");
  clipReady=false;prevClip=-1;tempo.Reset();SetPose(Rest());haveImage=false;
  // Drive the real animation state machine with 15 seconds of mixed scroll
  // intensity, simultaneous pointer motion, and then a complete release.
  mode=0;seen=false;lastTime=0;deadline=0;lastWheel=-1e9;lastActualMove=-1e9;lastMove=-1e9;
  zoom=zoomStart=zoomTarget=1;burst=0;double slowRate=0,fastRate=0;int slowFrames=0,fastFrames=0;var visited=new HashSet<int>();
  for(int i=0;i<1100;i++){
   double t=i*1000.0/60;Move(100+30*Math.Sin(t/80),100+20*Math.Cos(t/111),t);
   if(i<900 && ((i<450&&i%24==0)||(i>=450&&i%3==0)))Wheel(1,t,t);
   FrameAt(t,false);
   if(i>12&&i<900&&(mode!=1&&mode!=2))throw new Exception("Continuous scroll flow interrupted");
   if(i>100&&i<440){slowRate+=tempo.Rate;slowFrames++;}
   if(i>550&&i<890){fastRate+=tempo.Rate;fastFrames++;}
   if(i<900)visited.Add(clip);
  }
  if(mode!=0||Math.Abs(zoom-1)>.001)throw new Exception("Scroll release did not settle");
  if(fastRate/fastFrames<1.5*slowRate/slowFrames||visited.Count<Math.Min(4,slots.Length))throw new Exception("Actual flow lacks rate response or variety");
  mode=0;seen=false;lastTime=0;lastWheel=lastMove=lastActualMove=-1e9;deadline=0;vx=vy=0;burst=0;tempo.Reset();clipReady=false;prevClip=-1;SetPose(Rest());haveImage=false;
  return "PASS: 80 joined trick clips, continuous quaternion/hinge seams and cursor bounds; fast/slow playback ratio "+(sumFast/sumSlow).ToString("F2")+"; 15 seconds of mixed scrolling plus movement stayed active and settled with zoom restored.";
 }
 void SetPose(Pose p){pose=p;var root=Matrix3D.Identity;root.Rotate(p.Q);var rotated=root.Transform(new Vector3D(0,3.38,0));root.Translate(anchor-rotated);bm=root;var a=Matrix3D.Identity;a.Rotate(new Quaternion(new Vector3D(0,0,1),p.L));a.Translate(new Vector3D(-.43,3.38,0));a.Append(root);lm=a;var b=Matrix3D.Identity;b.Rotate(new Quaternion(new Vector3D(0,0,1),p.R));b.Translate(new Vector3D(.43,3.38,0));b.Append(root);rm=b;}
 void Aim(double n,double now){if(n==zoomTarget)return;zoomStart=zoom;zoomTarget=n;zoomAt=now;zoomDuration=n>zoom?115:205;}
 void Wheel(double ticks,double now,double pulseAt){
  if(!allowScroll||Math.Abs(ticks)<.000001)return;
  bool running=mode==1||mode==2;bool same=(running||mode==3)&&now<=deadline;
  if(!same&&!running&&mode!=3){tempo.Reset();burst=0;clipReady=false;}
  tempo.Pulse(ticks,pulseAt/1000);wheelDir=ticks<0?-1:1;
  double grace=tempo.Grace*1000;if(now-lastActualMove<=180)grace=Math.Max(grace,780);
  burst=(same||running)?Math.Max(1,burst)+1:1;lastWheel=now;idleDue=now+6500;deadline=now+grace;
  if(burst>=2&&allowBoost)Aim(2,now);
  if(!running)BeginFlow(now,wheelDir);
 }
 void Move(double x,double y,double now){if(seen){double dx=x-px,dy=y-py;if(Math.Sqrt(dx*dx+dy*dy)>.35){lastActualMove=now;idleDue=now+5000;if(now<=deadline)deadline=Math.Max(deadline,lastWheel+780);double dt=C((now-lastMove)/1000,.005,.15);vx=C(.12*vx+.88*dx/dt,-2200,2200);vy=C(.12*vy+.88*dy/dt,-2200,2200);lastMove=now;}}px=x;py=y;seen=true;}
 public void Handle(string message){var m=O(json.DeserializeObject(message));string type=(string)m["type"];double now=clock.Elapsed.TotalMilliseconds;if(type=="config"){cursorSize=C(D(m["size"]),44,96);response=C(D(m["feel"]),0,100);allowScroll=(bool)m["scroll"];allowBoost=(bool)m["boost"];allowClick=(bool)m["click"];allowFold=(bool)m["fold"];allowTrails=(bool)m["trails"];allowBlur=!m.ContainsKey("blur")||(bool)m["blur"];blurLevel=m.ContainsKey("blurIntensity")?BlurProfile.Level(D(m["blurIntensity"])):BlurProfile.Default;allowIdle=(bool)m["idle"];if(!allowBoost)Aim(1,now);if(!allowScroll&&(mode==1||mode==2||mode==3)){mode=0;clipReady=false;tempo.Reset();Aim(1,now);}if(!allowTrails)ClearTrails();}else if(type=="move"||type=="wheel"){Move(D(m["x"]),D(m["y"]),now);if(type=="wheel"&&allowScroll)Wheel(D(m["delta"])/120,now,now);}else if(type=="down")held=true;else if(type=="up"){held=false;if((bool)m["click"]&&allowClick){mode=4;clickAt=now;folded=false;idleDue=now+6500;}}else if(type=="fold"&&allowFold){folded=!folded;mode=0;}else if(type=="pause"){paused=true;mode=0;clipReady=false;tempo.Reset();Aim(1,now);ClearTrails();seen=false;held=false;folded=false;haveImage=false;}else if(type=="resume"){paused=false;seen=false;}}
 public bool Frame(){return FrameAt(clock.Elapsed.TotalMilliseconds,true);}
 bool FrameAt(double now,bool render){if(paused||!seen)return false;double dt=Math.Min(100,Math.Max(0,now-lastTime));lastTime=now;if(mode==0&&allowIdle&&!held&&!folded&&now>idleDue){tempo.Reset();clipReady=false;BeginFlow(now,1);deadline=now+320;idleDue=now+8000;}bool fx=mode!=0;if(zoomTarget>1&&now>=deadline)Aim(1,now);zoom=M(zoomStart,zoomTarget,E((now-zoomAt)/zoomDuration));double scale=cursorSize/6.8*zoom;
  if(mode==1||mode==2){
   bool released=now>=deadline;double rate=tempo.Update(now/1000,dt/1000);
   double releaseProgress=released?E((now-deadline)/240):0;
   double step=dt/1000*rate*(.84+response/100*.24)*(1-.76*releaseProgress);
   bool boundary;var p=AdvanceClip(step,released,out boundary);
   if(mode==1){double u=E((now-transitionAt)/110);SetPose(Blend(seed,p,u));if(u>=1)mode=2;}else SetPose(p);
   if(released&&(boundary||now-deadline>=240)){seed=pose;mode=3;transitionAt=now;}
  }
  else if(mode==3){double u=E((now-transitionAt)/235);SetPose(Blend(seed,Rest(),u));if(u>=1){mode=0;clipReady=false;tempo.Reset();}}
  else if(mode==4){double t=C((now-clickAt)/240,0,1);int i=Math.Min(clicks.Length-1,(int)Math.Round(t*(clicks.Length-1)));bm=Mat(clicks[i][0]);lm=Mat(clicks[i][1]);rm=Mat(clicks[i][2]);if(t>=1){mode=0;pose=Rest();}}
  else{if(now-lastMove>18){double decay=Math.Exp(-dt/1000*19);vx*=decay;vy*=decay;}var p=new Pose(Rot(20+C(vy/68,-20,20)-(held?12:0),-33+C(-vx/60,-24,24),-32+C(-vx/120,-9,9)),folded?161:C(9+vx/140+vy/220,6,28)+(held?14:0),folded?-161:C(-9+vx/140-vy/220,-28,-6)-(held?12:0));double qdot= Math.Abs(pose.Q.X*p.Q.X+pose.Q.Y*p.Q.Y+pose.Q.Z*p.Q.Z+pose.Q.W*p.Q.W);
  SetPose(qdot>.9999998&&Math.Abs(pose.L-p.L)<.015&&Math.Abs(pose.R-p.R)<.015?p:Blend(pose,p,1-Math.Exp(-dt*.035)));}
  if(!render)return true;
  if(fx&&allowTrails)SampleTrails(now,scale);else ClearTrails();
  bool dirty=!haveImage||!bm.Equals(prevB)||!lm.Equals(prevL)||!rm.Equals(prevR)||Math.Abs(scale-prevScale)>.0001||fx&&allowTrails||hadTrails||hadBlur;
  if(!dirty)return false;
  double interval=now-lastRendered;
  bool blur=allowBlur&&blurLevel>0&&fx&&haveImage&&interval>=3&&interval<=70&&(!bm.Equals(prevB)||!lm.Equals(prevL)||!rm.Equals(prevR));
  double cap=BlurProfile.Cap(blurLevel,cursorSize,zoom);
  if(blur)raster.SetExposure(prevB,prevL,prevR,BlurProfile.Fraction(blurLevel,interval),cap,BlurProfile.Strength(blurLevel));else raster.NoExposure();
  hadTrails=fx&&allowTrails;raster.FrameModel(bm,lm,rm,scale,blur?Math.Ceiling(cap)+2:0);
  raster.Clear();if(hadTrails)PaintTrails(now);raster.Model(bm,lm,rm,scale);raster.Finish();
  hadBlur=blur&&raster.BlurPixels>0;haveImage=true;prevB=bm;prevL=lm;prevR=rm;prevScale=scale;lastRendered=now;return true;
 }

 Point Project(Matrix3D matrix,Point3D p,double scale){var v=matrix.Transform(p);double z=13/(13-v.Z);return new Point(v.X*z*scale+px,v.Y*z*scale+py);}
 void SampleTrails(double now,double scale){var pts=new[]{Project(bm,new Point3D(0,.02,0),scale),Project(lm,new Point3D(0,3.21,0),scale),Project(rm,new Point3D(0,3.21,0),scale)};for(int j=0;j<3;j++){var path=paths[j];path.Add(Tuple.Create(pts[j],now));path.RemoveAll(t=>now-t.Item2>95);}}
 void PaintTrails(double now){foreach(var path in paths)for(int i=1;i<path.Count;i++){var a=path[i-1];var b=path[i];var aa=new Point(a.Item1.X-px,a.Item1.Y-py);var bb=new Point(b.Item1.X-px,b.Item1.Y-py);double dd=(aa-bb).LengthSquared;if(dd<.7||dd>10000)continue;raster.Trail(aa,bb,C(1-(now-b.Item2)/95,0,1)*.8,.7*zoom,allowBlur?BlurProfile.Strength(blurLevel):0);}}
 void ClearTrails(){foreach(var p in paths)p.Clear();}
}


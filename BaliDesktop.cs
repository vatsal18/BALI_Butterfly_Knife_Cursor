using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

internal static class Native {
 [StructLayout(LayoutKind.Sequential)] internal struct POINT {public int X,Y;}
 [StructLayout(LayoutKind.Sequential)] internal struct MSLL {public POINT pt;public uint mouseData,flags,time;public UIntPtr extra;}
 internal delegate IntPtr MouseProc(int code,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT p);
 [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll",SetLastError=true)] internal static extern IntPtr SetWindowsHookEx(int type,MouseProc p,IntPtr mod,uint thread);
 [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr h);
 [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr w,IntPtr l);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
 [DllImport("user32.dll",SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
 [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h,int id);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern bool SystemParametersInfo(uint action,uint param,IntPtr pv,uint flags);
 internal static void RestoreCursors(){SystemParametersInfo(0x57,0,IntPtr.Zero,0);}
}
internal sealed class BaliWindow:Window{
 // The host Window is never shown. It only supplies the existing settings UI with
 // a lifetime controller; the hotkey belongs to a message-only HWND.
 readonly string dir=AppDomain.CurrentDomain.BaseDirectory;
 readonly bool backgroundStart;readonly DispatcherTimer saveTimer,signalTimer;
 readonly EventWaitHandle showSignal;readonly Forms.NotifyIcon tray;readonly Forms.ToolStripMenuItem pauseItem,cursorItem;
 readonly object gate=new object();readonly ConcurrentQueue<Tuple<int,Native.MSLL>> input=new ConcurrentQueue<Tuple<int,Native.MSLL>>();
 HwndSource messageSource;IntPtr hook;Native.MouseProc mouseCallback;SettingsWindow panel;
 Thread worker;volatile bool closing,ready,paused,cursorActive;volatile int revision;volatile string config;
 EventWaitHandle watchPulse,watchStop,watchReady;Process watchdog;bool exitRegistered;string exitShortcut="Ctrl+Alt+F12",rendererName="Starting native cursor";
 public BaliSettings Settings{get;private set;}public bool IsPaused{get{return paused;}}public bool IsClosing{get{return closing;}}public bool IsReady{get{return ready;}}
 public string ExitShortcut{get{return exitRegistered?exitShortcut:"tray menu";}}public string RendererName{get{return rendererName;}}
 public string StatusText{get{return !ready?"Starting...":paused?"Paused":cursorActive?"Native cursor active":"Normal Windows pointer";}}
 public BaliWindow(bool background){backgroundStart=background;Settings=BaliSettings.Load();config=Settings.Message();showSignal=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\BALI_ShowSettings_1");
  saveTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};saveTimer.Tick+=(s,e)=>{saveTimer.Stop();Save();};
  signalTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};signalTimer.Tick+=(s,e)=>{if(showSignal.WaitOne(0))ShowSettings();};
  tray=new Forms.NotifyIcon();try{tray.Icon=new System.Drawing.Icon(Path.Combine(dir,"BALI.ico"));}catch{tray.Icon=System.Drawing.SystemIcons.Application;}tray.Text="BALI - Native kinetic cursor";tray.Visible=true;
  var menu=new Forms.ContextMenuStrip();var open=new Forms.ToolStripMenuItem("Settings");open.Click+=(s,e)=>ShowSettings();menu.Items.Add(open);menu.Items.Add(new Forms.ToolStripSeparator());
  pauseItem=new Forms.ToolStripMenuItem("Pause BALI");pauseItem.Click+=(s,e)=>TogglePause();menu.Items.Add(pauseItem);cursorItem=new Forms.ToolStripMenuItem("Use BALI cursor");cursorItem.Click+=(s,e)=>{Settings.ReplacePointer=!Settings.ReplacePointer;ApplySettings();};menu.Items.Add(cursorItem);
  menu.Items.Add(new Forms.ToolStripSeparator());var exit=new Forms.ToolStripMenuItem("Exit BALI");exit.Click+=(s,e)=>Shutdown();menu.Items.Add(exit);tray.ContextMenuStrip=menu;tray.DoubleClick+=(s,e)=>ShowSettings();Closed+=(s,e)=>Shutdown();
 }
 public void Start(){try{var p=new HwndSourceParameters("BALI_Input"){ParentWindow=new IntPtr(-3),WindowStyle=0};messageSource=new HwndSource(p);messageSource.AddHook(WndProc);exitRegistered=Native.RegisterHotKey(messageSource.Handle,1,0x0002|0x0001|0x4000,0x7B);if(!exitRegistered){exitRegistered=Native.RegisterHotKey(messageSource.Handle,1,0x0002|0x0001|0x4000,0x7A);exitShortcut="Ctrl+Alt+F11";}
  mouseCallback=MouseHook;hook=Native.SetWindowsHookEx(14,mouseCallback,Native.GetModuleHandle(null),0);
  Log("Native cursor mode. No visual HWND. Mouse observation "+(hook!=IntPtr.Zero)+", exit shortcut "+exitRegistered);
  signalTimer.Start();worker=new Thread(Worker){IsBackground=true,Name="BALI cursor render"};worker.SetApartmentState(ApartmentState.STA);worker.Start();if(!backgroundStart)ShowSettings();
 }catch(Exception ex){Fail(ex.ToString());}}
 IntPtr WndProc(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){if(msg==0x0312&&wp.ToInt32()==1){handled=true;Shutdown();}return IntPtr.Zero;}
 void Log(string msg){try{Directory.CreateDirectory(BaliSettings.Folder);File.AppendAllText(Path.Combine(BaliSettings.Folder,"desktop.log"),DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+" "+msg+Environment.NewLine);}catch{}}
 void Save(){try{Settings.Save();}catch(Exception ex){Log("Settings save: "+ex.Message);}}
 public void ShowSettings(){if(closing)return;if(panel==null)panel=new SettingsWindow(this);else panel.Sync();panel.Show();if(panel.WindowState==WindowState.Minimized)panel.WindowState=WindowState.Normal;panel.Activate();}
 public void ApplySettings(){if(closing)return;Settings.Clamp();config=Settings.Message();if(ready&&Settings.ReplacePointer&&!paused&&!cursorActive){if(!exitRegistered||hook==IntPtr.Zero||!StartWatchdog()){Settings.ReplacePointer=false;tray.ShowBalloonTip(6000,"BALI","Cursor replacement could not be enabled. Your normal pointer remains.",Forms.ToolTipIcon.Warning);}else{lock(gate){cursorActive=true;revision++;}}}
  else if(cursorActive&&(!Settings.ReplacePointer||paused))StopCursor();cursorItem.Text=cursorActive?"Restore normal Windows pointer":"Use BALI cursor";saveTimer.Stop();saveTimer.Start();if(panel!=null)panel.Sync();
 }
 public void ResetSettings(){try{BaliSettings.SetStartup(false);}catch{}Settings=new BaliSettings();ApplySettings();}
 public void TogglePause(){if(!ready||closing)return;paused=!paused;pauseItem.Text=paused?"Resume BALI":"Pause BALI";ApplySettings();if(panel!=null)panel.Sync();}
 void StopCursor(){lock(gate){bool was=cursorActive;cursorActive=false;revision++;if(was)Native.RestoreCursors();}StopWatchdog();}
 void Fail(string error){if(closing)return;Log(error);StopCursor();ready=false;rendererName="Restart BALI to retry";Settings.ReplacePointer=false;Save();paused=true;pauseItem.Text="Resume BALI";cursorItem.Text="Use BALI cursor";if(panel!=null)panel.Sync();tray.ShowBalloonTip(7000,"BALI paused","Native cursor could not be updated. Normal Windows pointer restored.",Forms.ToolTipIcon.Warning);}
 IntPtr MouseHook(int code,IntPtr wp,IntPtr lp){try{if(code>=0&&cursorActive&&!closing){int m=wp.ToInt32();if(m==0x20A||m==0x20E||m==0x201||m==0x202||m==0x205){var data=(Native.MSLL)Marshal.PtrToStructure(lp,typeof(Native.MSLL));input.Enqueue(Tuple.Create(m,data));}}}catch{}return Native.CallNextHookEx(hook,code,wp,lp);}
 void Worker(){try{var motion=new MotionCursor(dir);using(var presenter=new CursorPresenter()){
  motion.MovePointer(0,0);motion.Frame();presenter.Prepare(motion.Pixels,motion.Size,motion.HotX,motion.HotY);presenter.Validate();
  Dispatcher.BeginInvoke(new Action(()=>{if(closing)return;ready=true;rendererName="Native Windows cursor";Log("3D renderer and HCURSOR verified");ApplySettings();}));
  bool active=false,down=false,dragged=false;Native.POINT start=new Native.POINT();int seenRev=-1;string seenConfig=null;DateTime pulse=DateTime.MinValue;
  var sw=Stopwatch.StartNew();while(!closing){long tick=sw.ElapsedMilliseconds;bool nowActive=cursorActive;int rev=revision;string settings=config;Tuple<int,Native.MSLL> evt;
   if(!nowActive){if(active){motion.Handle("{\"type\":\"pause\"}");active=false;}while(input.TryDequeue(out evt)){}Thread.Sleep(20);continue;}
   bool refresh=!active||seenRev!=rev; if(refresh){motion.Handle("{\"type\":\"resume\"}");down=dragged=false;seenRev=rev;active=true;seenConfig=null;}
   if(settings!=seenConfig){motion.Handle(settings);seenConfig=settings;}
   Native.POINT point;bool got=Native.GetCursorPos(out point);if(got){motion.MovePointer(point.X,point.Y);if(down&&(Math.Abs(point.X-start.X)>6||Math.Abs(point.Y-start.Y)>6))dragged=true;}
   while(input.TryDequeue(out evt)){var data=evt.Item2;if(evt.Item1==0x20A||evt.Item1==0x20E){int delta=unchecked((short)(data.mouseData>>16));if(delta!=0)motion.WheelPointer(delta,data.time);}else if(evt.Item1==0x201){down=true;dragged=false;start=data.pt;motion.Button(true,false);}else if(evt.Item1==0x202){bool click=down&&!dragged&&Math.Abs(data.pt.X-start.X)<=6&&Math.Abs(data.pt.Y-start.Y)<=6;down=false;motion.Button(false,click);}else if(evt.Item1==0x205)motion.Fold();}
   if(motion.Frame()||refresh){presenter.Prepare(motion.Pixels,motion.Size,motion.HotX,motion.HotY);lock(gate){if(cursorActive&&revision==rev){if(watchdog==null||watchdog.HasExited)throw new Exception("Watchdog stopped");presenter.Apply();}}}
   lock(gate){if(cursorActive&&revision==rev&&DateTime.UtcNow-pulse>TimeSpan.FromMilliseconds(650)){if(watchdog==null||watchdog.HasExited)throw new Exception("Watchdog stopped");watchPulse.Set();pulse=DateTime.UtcNow;}}
   int sleep=(int)Math.Max(1,16-(sw.ElapsedMilliseconds-tick));Thread.Sleep(sleep);
  }
 }}catch(Exception ex){lock(gate){if(cursorActive){cursorActive=false;Native.RestoreCursors();}}if(!closing)Dispatcher.BeginInvoke(new Action(()=>Fail(ex.ToString())));}}
 bool StartWatchdog(){try{string token="Local\\BALI_Watch_"+Guid.NewGuid().ToString("N");watchPulse=new EventWaitHandle(false,EventResetMode.AutoReset,token+"_pulse");watchStop=new EventWaitHandle(false,EventResetMode.ManualReset,token+"_stop");watchReady=new EventWaitHandle(false,EventResetMode.ManualReset,token+"_ready");watchdog=Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,"--restore-watchdog "+Process.GetCurrentProcess().Id+" "+token){UseShellExecute=false,CreateNoWindow=true});if(watchdog==null||!watchReady.WaitOne(1800)){StopWatchdog();return false;}watchPulse.Set();return true;}catch(Exception ex){Log("Watchdog: "+ex.Message);StopWatchdog();return false;}}
 void StopWatchdog(){try{if(watchStop!=null)watchStop.Set();if(watchdog!=null&&!watchdog.HasExited)watchdog.WaitForExit(800);}catch{}finally{if(watchPulse!=null)watchPulse.Dispose();if(watchStop!=null)watchStop.Dispose();if(watchReady!=null)watchReady.Dispose();watchPulse=watchStop=watchReady=null;if(watchdog!=null)watchdog.Dispose();watchdog=null;}}
 public void Shutdown(){if(closing)return;closing=true;StopCursor();signalTimer.Stop();saveTimer.Stop();Save();if(worker!=null&&worker.IsAlive)worker.Join(500);if(panel!=null)panel.Close();if(hook!=IntPtr.Zero)Native.UnhookWindowsHookEx(hook);if(messageSource!=null){if(exitRegistered)Native.UnregisterHotKey(messageSource.Handle,1);messageSource.Dispose();}tray.Visible=false;tray.Dispose();showSignal.Dispose();Log("Stopped");Application.Current.Shutdown();}
}
internal static class Program {
 [STAThread] static void Main(string[] args){
  if(args.Length==1&&args[0]=="--self-test"){try{var m=new MotionCursor(AppDomain.CurrentDomain.BaseDirectory);string bounds=m.TestBounds();string flow=m.TestScrollFlow();string blur=m.TestMotionBlur();var oldSettings=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<BaliSettings>("{\"Size\":68}");if(!oldSettings.MotionBlur||oldSettings.BlurIntensity!=50)throw new Exception("Existing settings did not receive default motion blur intensity");oldSettings.BlurIntensity=160;oldSettings.Clamp();if(oldSettings.BlurIntensity!=100)throw new Exception("Blur setting clamp failed");m.MovePointer(100,100);m.Frame();using(var p=new CursorPresenter()){p.Prepare(m.Pixels,m.Size,m.HotX,m.HotY);p.Validate();m.WheelPointer(120);m.WheelPointer(120);Thread.Sleep(20);m.Frame();p.Prepare(m.Pixels,m.Size,m.HotX,m.HotY);p.Validate();m.RenderExtreme();p.Prepare(m.Pixels,m.Size,m.HotX,m.HotY);p.Validate();var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(m.Size,m.Size,96,96,System.Windows.Media.PixelFormats.Pbgra32,null,m.Pixels,m.Size*4)));using(var img=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"extreme-frame.png")))png.Save(img);}File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"self-test.txt"),"PASS: 3D frame raster, scroll motion, real native HCURSOR creation and exact dynamic hotspot. No system cursor settings changed. "+bounds+" "+flow+" "+blur);}catch(Exception ex){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"self-test.txt"),ex.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==3&&args[0]=="--restore-watchdog"){try{using(var pulse=EventWaitHandle.OpenExisting(args[2]+"_pulse"))using(var stop=EventWaitHandle.OpenExisting(args[2]+"_stop"))using(var ready=EventWaitHandle.OpenExisting(args[2]+"_ready"))using(var parent=Process.GetProcessById(int.Parse(args[1]))){ready.Set();while(!parent.HasExited){int result=WaitHandle.WaitAny(new WaitHandle[]{stop,pulse},6500);if(result==WaitHandle.WaitTimeout||result==0)break;}}}catch{}Native.RestoreCursors();return;}
  bool created;using(var mutex=new Mutex(true,"Local\\BALI_Desktop_1",out created)){if(!created){try{using(var signal=EventWaitHandle.OpenExisting("Local\\BALI_ShowSettings_1"))signal.Set();}catch{}return;}try{Native.SetProcessDpiAwarenessContext(new IntPtr(-4));}catch{}var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var host=new BaliWindow(args.Length>0&&args[0]=="--background");app.DispatcherUnhandledException+=(s,e)=>{try{host.Shutdown();}catch{Native.RestoreCursors();}e.Handled=true;app.Shutdown();};app.Dispatcher.BeginInvoke(new Action(host.Start));app.Run();}
 }
}


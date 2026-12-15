using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

// There is no visual window in this implementation. GDI creates an actual HCURSOR
// from each alpha-blended 3D frame, and USER32 owns mouse hit-testing everywhere.
internal sealed class CursorPresenter:IDisposable {
 [StructLayout(LayoutKind.Sequential)] internal struct Header{public uint size;public int width,height;public ushort planes,bits;public uint compression,imageSize;public int xppm,yppm;public uint used,important;}
 [StructLayout(LayoutKind.Sequential)] internal struct Info{public Header head;public uint color0,color1;}
 [StructLayout(LayoutKind.Sequential)] internal struct IconInfo{[MarshalAs(UnmanagedType.Bool)]public bool icon;public uint x,y;public IntPtr mask,color;}
 [DllImport("gdi32.dll",SetLastError=true)] static extern IntPtr CreateDIBSection(IntPtr dc,ref Info info,uint usage,out IntPtr bits,IntPtr section,uint offset);
 [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
 [DllImport("user32.dll",SetLastError=true)] static extern IntPtr CreateIconIndirect(ref IconInfo info);
 [DllImport("user32.dll",SetLastError=true)] static extern bool GetIconInfo(IntPtr h,out IconInfo info);
 [DllImport("user32.dll",SetLastError=true)] static extern bool SetSystemCursor(IntPtr h,uint id);
 [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr h);
 IntPtr colorBmp,maskBmp,colorBits,maskBits;int size,stride,hotX,hotY;byte[] mask;
 public CursorPresenter(){}
 void Allocate(int n){Dispose();size=n;stride=((size+31)/32)*4;mask=new byte[size*stride];var info=new Info{head=new Header{size=40,width=size,height=-size,planes=1,bits=32,compression=0,imageSize=(uint)(size*size*4)}};colorBmp=CreateDIBSection(IntPtr.Zero,ref info,0,out colorBits,IntPtr.Zero,0);info.head.bits=1;info.head.imageSize=(uint)(stride*size);info.head.used=2;info.color0=0;info.color1=0x00ffffff;maskBmp=CreateDIBSection(IntPtr.Zero,ref info,0,out maskBits,IntPtr.Zero,0);if(colorBmp==IntPtr.Zero||maskBmp==IntPtr.Zero){Dispose();throw new Win32Exception(Marshal.GetLastWin32Error(),"Could not create cursor bitmaps");}}
 public void Prepare(byte[] pixels,int frameSize,int hx,int hy){if(frameSize<=0||pixels.Length!=frameSize*frameSize*4||hx<0||hx>=frameSize||hy<0||hy>=frameSize)throw new ArgumentException("Cursor frame dimensions or hotspot");if(size!=frameSize||colorBmp==IntPtr.Zero)Allocate(frameSize);hotX=hx;hotY=hy;Marshal.Copy(pixels,0,colorBits,pixels.Length);Array.Clear(mask,0,mask.Length);for(int y=0;y<size;y++)for(int x=0;x<size;x++)if(pixels[(y*size+x)*4+3]==0)mask[y*stride+(x>>3)]|=(byte)(0x80>>(x&7));Marshal.Copy(mask,0,maskBits,mask.Length);}
 public IntPtr Create(){var info=new IconInfo{icon=false,x=(uint)hotX,y=(uint)hotY,mask=maskBmp,color=colorBmp};IntPtr h=CreateIconIndirect(ref info);if(h==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error(),"Could not create native animated cursor frame");return h;}
 // This test creates and inspects a genuine cursor handle without changing the user's cursor.
 public void Validate(){IntPtr h=Create();try{IconInfo i;if(!GetIconInfo(h,out i))throw new Exception("GetIconInfo failed");try{if(i.icon||i.x!=hotX||i.y!=hotY||i.color==IntPtr.Zero)throw new Exception("Incorrect cursor hotspot or bitmap");}finally{if(i.mask!=IntPtr.Zero)DeleteObject(i.mask);if(i.color!=IntPtr.Zero)DeleteObject(i.color);}}finally{DestroyCursor(h);}}
 public void Apply(){// Replace only arrow and link/select hand; leave I-beam, resize, wait and custom application cursors alone.
  IntPtr arrow=Create(),hand=IntPtr.Zero;try{hand=Create();if(!SetSystemCursor(arrow,32512))throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows rejected the arrow cursor update");arrow=IntPtr.Zero;if(!SetSystemCursor(hand,32649))throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows rejected the hand cursor update");hand=IntPtr.Zero;}finally{if(arrow!=IntPtr.Zero)DestroyCursor(arrow);if(hand!=IntPtr.Zero)DestroyCursor(hand);}
 }
 public void Dispose(){if(colorBmp!=IntPtr.Zero)DeleteObject(colorBmp);if(maskBmp!=IntPtr.Zero)DeleteObject(maskBmp);colorBmp=maskBmp=IntPtr.Zero;}
}


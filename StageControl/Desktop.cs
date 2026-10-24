using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace StageControl;
public static class Desktop {
 public record Monitor(string Id,int X,int Y,int Width,int Height,bool Primary);
 public record WindowItem(long Handle,string Title,string Process);
 public static Monitor[] Monitors()=>Screen.AllScreens.Select(s=>new Monitor(s.DeviceName,s.Bounds.X,s.Bounds.Y,s.Bounds.Width,s.Bounds.Height,s.Primary)).ToArray();
 public static Rectangle Bounds(string id)=>id=="all"?SystemInformation.VirtualScreen:(Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==id)??Screen.PrimaryScreen!).Bounds;
 public static List<WindowItem> Windows(){var result=new List<WindowItem>();EnumWindows((h,p)=>{int n=GetWindowTextLength(h);if(n>0&&IsWindowVisible(h)){var t=new System.Text.StringBuilder(n+1);GetWindowText(h,t,t.Capacity);GetWindowThreadProcessId(h,out var pid);if(pid!=Environment.ProcessId){try{result.Add(new(h.ToInt64(),t.ToString(),Process.GetProcessById((int)pid).ProcessName));}catch{}}}return true;},IntPtr.Zero);return result;}
 public static void Place(long handle,string monitor){var h=new IntPtr(handle);if(!Windows().Any(x=>x.Handle==handle))throw new InvalidOperationException("창이 더 이상 존재하지 않습니다");var b=Bounds(monitor);ShowWindow(h,9);SetWindowPos(h,IntPtr.Zero,b.X,b.Y,b.Width,b.Height,0x0040);SetForegroundWindow(h);}
 public sealed record CaptureResult(Rectangle Bounds,Size Size,byte[] Jpeg);
 public sealed record CursorState(double X,double Y,bool Visible,string Shape);
 public static CaptureResult Capture(string monitor,int maxWidth,int maxHeight,long quality=65){
  var bounds=Bounds(monitor);var fit=Rules.Fit(bounds.Width,bounds.Height,maxWidth,maxHeight);
  using var bitmap=new Bitmap(fit.Width,fit.Height,PixelFormat.Format24bppRgb);
  using(var graphics=Graphics.FromImage(bitmap)){
   var source=GetDC(IntPtr.Zero);if(source==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
   IntPtr destination=IntPtr.Zero;
   try{destination=graphics.GetHdc();SetStretchBltMode(destination,4);SetBrushOrgEx(destination,0,0,IntPtr.Zero);
    if(!StretchBlt(destination,0,0,fit.Width,fit.Height,source,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x00CC0020))throw new System.ComponentModel.Win32Exception();
   }finally{if(destination!=IntPtr.Zero)graphics.ReleaseHdc(destination);ReleaseDC(IntPtr.Zero,source);}
  }
  using var memory=new MemoryStream();var encoder=ImageCodecInfo.GetImageEncoders().First(x=>x.MimeType=="image/jpeg");
  using var parameters=new EncoderParameters(1);parameters.Param[0]=new EncoderParameter(Encoder.Quality,quality);bitmap.Save(memory,encoder,parameters);
  return new(bounds,new Size(fit.Width,fit.Height),memory.ToArray());
 }
 public static CursorState Cursor(Rectangle bounds){
  var cursor=new CURSORINFO{Size=Marshal.SizeOf<CURSORINFO>()};
  if(!GetCursorInfo(ref cursor))return new(0,0,false,"default");
  string shape="default";
  foreach(var item in new[]{(32513,"text"),(32514,"wait"),(32515,"crosshair"),(32642,"nwse-resize"),(32643,"nesw-resize"),(32644,"ew-resize"),(32645,"ns-resize"),(32646,"move"),(32648,"not-allowed"),(32649,"pointer"),(32650,"progress")})
   if(cursor.Handle==LoadCursor(IntPtr.Zero,new IntPtr(item.Item1))){shape=item.Item2;break;}
  return new((cursor.Position.X-bounds.X)/(double)Math.Max(1,bounds.Width-1),(cursor.Position.Y-bounds.Y)/(double)Math.Max(1,bounds.Height-1),(cursor.Flags&1)!=0&&bounds.Contains(cursor.Position.X,cursor.Position.Y),shape);
 }
 [StructLayout(LayoutKind.Sequential)]struct CURSORINFO{public int Size;public uint Flags;public IntPtr Handle;public POINT Position;}
 [StructLayout(LayoutKind.Sequential)]struct POINT{public int X,Y;}
 [DllImport("user32.dll")]static extern bool GetCursorInfo(ref CURSORINFO info);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr LoadCursor(IntPtr instance,IntPtr id);
 [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
 [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
 [DllImport("gdi32.dll")]static extern int SetStretchBltMode(IntPtr dc,int mode);
 [DllImport("gdi32.dll")]static extern bool SetBrushOrgEx(IntPtr dc,int x,int y,IntPtr previous);
 [DllImport("gdi32.dll",SetLastError=true)]static extern bool StretchBlt(IntPtr destination,int x,int y,int width,int height,IntPtr source,int sx,int sy,int sw,int sh,uint operation);
 [StructLayout(LayoutKind.Sequential)]struct INPUT{public uint type;public Union u;}
 [StructLayout(LayoutKind.Explicit)]struct Union{[FieldOffset(0)]public MOUSEINPUT m;[FieldOffset(0)]public KEYBDINPUT k;}
 [StructLayout(LayoutKind.Sequential)]struct MOUSEINPUT{public int x,y;public uint data,flags,time;public UIntPtr extra;}
 [StructLayout(LayoutKind.Sequential)]struct KEYBDINPUT{public ushort key,scan;public uint flags,time;public UIntPtr extra;}
 static void Send(INPUT input){if(SendInput(1,new[]{input},Marshal.SizeOf<INPUT>())!=1)throw new InvalidOperationException("입력 거부: 권한 또는 보안 데스크톱을 확인하세요");}
 public static void Mouse(string monitor,double x,double y,string action,int button,int wheel){
  var b=Bounds(monitor);var v=SystemInformation.VirtualScreen;
  Send(new(){type=0,u=new(){m=new(){x=Rules.Absolute(x,b.X,b.Width,v.X,v.Width),y=Rules.Absolute(y,b.Y,b.Height,v.Y,v.Height),flags=0x8000|0x4000|1}}});
  uint flags=action=="down"?(button switch{0=>2u,1=>32u,2=>8u,_=>128u}):action=="up"?(button switch{0=>4u,1=>64u,2=>16u,_=>256u}):action=="wheel"?0x800u:action=="hwheel"?0x1000u:0;
  uint data=action is "wheel" or "hwheel"?unchecked((uint)wheel):button==3?1u:button==4?2u:0u;
  if(flags!=0)Send(new(){type=0,u=new(){m=new(){flags=flags,data=data}}});
 }
 static readonly HashSet<ushort> held=new();
 public static void Key(ushort key,bool down){lock(held){Send(new(){type=1,u=new(){k=new(){key=key,flags=(down?0u:2u)|(key is >=33 and <=46 or 91 or 92?1u:0u)}}});if(down)held.Add(key);else held.Remove(key);}}
 public static void WindowAction(long handle,int action){if(!Windows().Any(x=>x.Handle==handle))throw new InvalidOperationException("창이 없습니다");ShowWindow(new IntPtr(handle),action);}
 public static void CloseWindow(long handle){if(!Windows().Any(x=>x.Handle==handle))throw new InvalidOperationException("창이 없습니다");PostMessage(new IntPtr(handle),0x10,IntPtr.Zero,IntPtr.Zero);}
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
 public static void Text(string text){foreach(char c in text){Send(new(){type=1,u=new(){k=new(){scan=c,flags=4}}});Send(new(){type=1,u=new(){k=new(){scan=c,flags=6}}});}}
 public static void Release(){lock(held){foreach(var k in held.ToArray())Key(k,false);}foreach(var k in new ushort[]{16,17,18,91})Key(k,false);foreach(var f in new uint[]{4,16,64})Send(new(){type=0,u=new(){m=new(){flags=f}}});foreach(var data in new uint[]{1,2})Send(new(){type=0,u=new(){m=new(){flags=256,data=data}}});}
 delegate bool EnumProc(IntPtr h,IntPtr p);
 [DllImport("user32.dll")]static extern bool EnumWindows(EnumProc callback,IntPtr p);
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,System.Text.StringBuilder text,int max);
 [DllImport("user32.dll")]static extern int GetWindowTextLength(IntPtr h);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint flags);
 [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]static extern uint SendInput(uint count,INPUT[] inputs,int size);
 [DllImport("user32.dll")]public static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
 [DllImport("user32.dll")]public static extern bool UnregisterHotKey(IntPtr h,int id);
}

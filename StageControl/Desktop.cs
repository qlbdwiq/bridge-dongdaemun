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
 public static byte[] Capture(string monitor,int width=1280,long quality=65){var b=Bounds(monitor);using var full=new Bitmap(b.Width,b.Height);using(var g=Graphics.FromImage(full))g.CopyFromScreen(b.Location,Point.Empty,b.Size);int w=Math.Min(width,b.Width),h=Math.Max(1,b.Height*w/b.Width);using var scaled=new Bitmap(full,w,h);using var ms=new MemoryStream();var encoder=ImageCodecInfo.GetImageEncoders().First(x=>x.MimeType=="image/jpeg");using var parameters=new EncoderParameters(1);parameters.Param[0]=new EncoderParameter(Encoder.Quality,quality);scaled.Save(ms,encoder,parameters);return ms.ToArray();}
 [StructLayout(LayoutKind.Sequential)]struct INPUT{public uint type;public Union u;}
 [StructLayout(LayoutKind.Explicit)]struct Union{[FieldOffset(0)]public MOUSEINPUT m;[FieldOffset(0)]public KEYBDINPUT k;}
 [StructLayout(LayoutKind.Sequential)]struct MOUSEINPUT{public int x,y;public uint data,flags,time;public UIntPtr extra;}
 [StructLayout(LayoutKind.Sequential)]struct KEYBDINPUT{public ushort key,scan;public uint flags,time;public UIntPtr extra;}
 static void Send(INPUT input){if(SendInput(1,new[]{input},Marshal.SizeOf<INPUT>())!=1)throw new InvalidOperationException("입력 거부: 권한 또는 보안 데스크톱을 확인하세요");}
 public static void Mouse(string monitor,double x,double y,string action,int button,int wheel){var b=Bounds(monitor);var v=SystemInformation.VirtualScreen;Send(new(){type=0,u=new(){m=new(){x=Rules.Absolute(x,b.X,b.Width,v.X,v.Width),y=Rules.Absolute(y,b.Y,b.Height,v.Y,v.Height),flags=0x8000|0x4000|1}}});uint flags=action=="down"?(button==2?8u:2u):action=="up"?(button==2?16u:4u):action=="wheel"?0x800u:0;if(flags!=0)Send(new(){type=0,u=new(){m=new(){flags=flags,data=unchecked((uint)wheel)}}});}
 static readonly HashSet<ushort> held=new();
 public static void Key(ushort key,bool down){lock(held){Send(new(){type=1,u=new(){k=new(){key=key,flags=(down?0u:2u)|(key is >=33 and <=46 or 91 or 92?1u:0u)}}});if(down)held.Add(key);else held.Remove(key);}}
 public static void WindowAction(long handle,int action){if(!Windows().Any(x=>x.Handle==handle))throw new InvalidOperationException("창이 없습니다");ShowWindow(new IntPtr(handle),action);}
 public static void CloseWindow(long handle){if(!Windows().Any(x=>x.Handle==handle))throw new InvalidOperationException("창이 없습니다");PostMessage(new IntPtr(handle),0x10,IntPtr.Zero,IntPtr.Zero);}
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
 public static void Text(string text){foreach(char c in text){Send(new(){type=1,u=new(){k=new(){scan=c,flags=4}}});Send(new(){type=1,u=new(){k=new(){scan=c,flags=6}}});}}
 public static void Release(){lock(held){foreach(var k in held.ToArray())Key(k,false);}foreach(var k in new ushort[]{16,17,18,91})Key(k,false);foreach(var f in new uint[]{4,16})Send(new(){type=0,u=new(){m=new(){flags=f}}});}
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

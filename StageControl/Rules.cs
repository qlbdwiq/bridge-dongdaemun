using System;
using System.Net;
namespace StageControl;
public static class Rules {
 public static bool IsLan(IPAddress ip){if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();if(IPAddress.IsLoopback(ip))return true;var b=ip.GetAddressBytes();return b.Length==4&&(b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31);}
 public static int Absolute(double normalized,int origin,int length,int virtualOrigin,int virtualLength){if(!double.IsFinite(normalized)||length<1||virtualLength<1)throw new ArgumentOutOfRangeException();int pixel=origin+(int)(Math.Clamp(normalized,0,1)*(length-1));return (int)Math.Clamp((pixel-virtualOrigin)*65535L/Math.Max(1,virtualLength-1),0,65535);}
}

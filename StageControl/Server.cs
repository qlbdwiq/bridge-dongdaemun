using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
namespace StageControl;
public sealed partial class Server : IAsyncDisposable {
 readonly OperatorWindow ui;
 WebApplication? app;
 sealed record Session(bool Control,DateTimeOffset Expires);
 readonly ConcurrentDictionary<string,Session> sessions=new();
 readonly ConcurrentDictionary<string,(int Count,DateTimeOffset Reset)> attempts=new();
 readonly ConcurrentDictionary<string,WebSocket> sockets=new();
 readonly object gate=new();
 string? owner;
 DateTimeOffset lease;
 readonly Timer sweep;
 public string Address {get;private set;}="";
 public int SessionCount=>sessions.Count(x=>x.Value.Expires>DateTimeOffset.UtcNow);
 public Server(OperatorWindow window){ui=window;sweep=new Timer(_=>{lock(gate){if(owner!=null&&lease<DateTimeOffset.UtcNow)ReleaseControl();}foreach(var item in sessions)if(item.Value.Expires<DateTimeOffset.UtcNow)sessions.TryRemove(item.Key,out var expired);},null,1000,1000);}
 Task<T> UI<T>(Func<T> f)=>ui.Dispatcher.InvokeAsync(f).Task;
 Task UI(Action f)=>ui.Dispatcher.InvokeAsync(f).Task;
 public async Task Start(){var builder=WebApplication.CreateBuilder(new WebApplicationOptions{ContentRootPath=AppContext.BaseDirectory});var certPath=Path.Combine(Store.Root,"server.pfx");X509Certificate2 cert;if(File.Exists(certPath))cert=X509CertificateLoader.LoadPkcs12FromFile(certPath,null);else{using var rsa=RSA.Create(3072);var request=new CertificateRequest("CN=StageControl",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);var san=new SubjectAlternativeNameBuilder();san.AddDnsName("localhost");san.AddDnsName(Environment.MachineName);san.AddIpAddress(IPAddress.Loopback);foreach(var ip in Dns.GetHostAddresses(Dns.GetHostName()).Where(x=>x.AddressFamily==AddressFamily.InterNetwork))san.AddIpAddress(ip);request.CertificateExtensions.Add(san.Build());request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,false));request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,false));using var generated=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddYears(1));File.WriteAllBytes(certPath,generated.Export(X509ContentType.Pfx));File.WriteAllBytes(Path.Combine(Store.Root,"StageControl.cer"),generated.Export(X509ContentType.Cert));cert=X509CertificateLoader.LoadPkcs12FromFile(certPath,null);}
 builder.WebHost.ConfigureKestrel(k=>{k.Limits.MaxRequestBodySize=65536;k.ListenAnyIP(ui.Store.Data.Port,l=>{l.Protocols=HttpProtocols.Http1AndHttp2;l.UseHttps(cert);});});app=builder.Build();
 app.Use(async(ctx,next)=>{ctx.Response.Headers["X-Content-Type-Options"]="nosniff";ctx.Response.Headers["X-Frame-Options"]="DENY";ctx.Response.Headers["Cache-Control"]="no-store";ctx.Response.Headers["Content-Security-Policy"]="default-src 'self'; img-src 'self' blob:; style-src 'self'; script-src 'self'; connect-src 'self'";var ip=ctx.Connection.RemoteIpAddress;if(ip!=null&&!Local(ip)){ctx.Response.StatusCode=403;return;}if(ctx.Request.Headers.TryGetValue("Origin",out var origin)&&origin.ToString()!="https://"+ctx.Request.Host){ctx.Response.StatusCode=403;return;}try{await next();}catch(Exception ex){Store.Log("HTTP "+ex.Message);if(!ctx.Response.HasStarted)ctx.Response.StatusCode=500;}});
 app.UseWebSockets();app.UseDefaultFiles();app.UseStaticFiles(new Microsoft.AspNetCore.Builder.StaticFileOptions{FileProvider=new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory,"wwwroot"))});
 app.MapPost("/api/login",async(HttpContext c)=>{var ip=c.Connection.RemoteIpAddress?.ToString()??"unknown";var now=DateTimeOffset.UtcNow;var a=attempts.GetOrAdd(ip,(_)=>(0,now.AddMinutes(5)));if(a.Reset<now)a=(0,now.AddMinutes(5));if(a.Count>=5)return Results.StatusCode(429);attempts[ip]=(a.Count+1,a.Reset);var data=await c.Request.ReadFromJsonAsync<Login>();if(data==null)return Results.BadRequest();var allowed=await UI(()=>ui.Sharing);if(!allowed)return Results.StatusCode(403);bool admin=await UI(()=>ui.Store.CheckPassword(data.Password));bool pair=await UI(()=>data.Password==ui.PairCode&&ui.PairExpiry>now&&ui.PairCode!="");if(!admin&&!pair){Store.Log("인증 실패 "+ip);return Results.Unauthorized();}attempts.TryRemove(ip,out _);if(sessions.Count>=32)return Results.StatusCode(429);var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));sessions[token]=new(admin,now.AddHours(2));c.Response.Cookies.Append("stage",token,new CookieOptions{Secure=true,HttpOnly=true,SameSite=SameSiteMode.Strict,MaxAge=TimeSpan.FromHours(2),Path="/"});Store.Log("접속 "+ip+(admin?" 제어":" 보기"));return Results.Ok(new{control=admin});});
 app.MapPost("/api/logout",(HttpContext c)=>{var t=Token(c);sessions.TryRemove(t,out _);lock(gate){if(owner==t)ReleaseControl();}c.Response.Cookies.Delete("stage");return Results.Ok();});
 app.MapGet("/api/state",async(HttpContext c)=>{if(!Auth(c,false))return Results.Unauthorized();return Results.Ok(await UI(()=>new{scene=ui.Store.Data.Scene,presets=ui.Store.Data.Presets,monitors=Desktop.Monitors(),windows=Desktop.Windows(),programs=ui.Store.Data.Programs.Keys,mode=ui.Mode,input=ui.InputEnabled,display=ui.Store.Data.Display,programDisplay=ui.Store.Data.ProgramDisplay,sessionCount=SessionCount,control=sessions[Token(c)].Control}));});
 app.MapPost("/api/scene",async(HttpContext c)=>{if(!Auth(c,true))return Results.Unauthorized();var s=await c.Request.ReadFromJsonAsync<Scene>();if(s==null)return Results.BadRequest();await UI(()=>ui.ApplyScene(s));return Results.Ok();});
 app.MapPost("/api/action",async(HttpContext c)=>{if(!Auth(c,true))return Results.Unauthorized();var d=await c.Request.ReadFromJsonAsync<Command>();if(d==null)return Results.BadRequest();await UI(()=>{switch(d.Action){case "guide":ui.ShowGuide();break;case "hideGuide":ui.HideGuide();break;case "program":if(d.Monitor!=""&&!Desktop.Monitors().Any(m=>m.Id==d.Monitor))throw new Exception("없는 디스플레이입니다");if(d.Monitor!=""){ui.Store.Data.ProgramDisplay=d.Monitor;ui.Store.Save();}ui.ShowProgram(d.Handle);break;case "savePreset":ui.Store.Data.Presets.RemoveAll(x=>x.Name==ui.Store.Data.Scene.Name);ui.Store.Data.Presets.Add(ui.Store.Data.Scene with{});ui.Store.Save();break;case "deletePreset":ui.Store.Data.Presets.RemoveAll(x=>x.Name==d.Name);ui.Store.Save();break;case "minimize":Desktop.WindowAction(d.Handle,6);break;case "maximize":Desktop.WindowAction(d.Handle,3);break;case "close":Desktop.CloseWindow(d.Handle);break;case "launch":if(!ui.Store.Data.Programs.TryGetValue(d.Name,out var path))throw new Exception("미등록 프로그램");System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});break;default:throw new Exception("알 수 없는 명령");}});return Results.Ok();});
 app.MapPost("/api/control",async(HttpContext c)=>{if(!Auth(c,true))return Results.Unauthorized();if(!await UI(()=>ui.InputEnabled))return Results.StatusCode(403);lock(gate){if(owner!=null&&owner!=Token(c)&&lease>DateTimeOffset.UtcNow)return Results.Conflict();owner=Token(c);lease=DateTimeOffset.UtcNow.AddSeconds(15);}Store.Log("제어권 획득");return Results.Ok();});
 app.MapPost("/api/release",(HttpContext c)=>{if(!Auth(c,true))return Results.Unauthorized();lock(gate){if(owner==Token(c))ReleaseControl();}return Results.Ok();});
 app.MapPost("/api/input",async(HttpContext c)=>{if(!Auth(c,true))return Results.Unauthorized();var input=await c.Request.ReadFromJsonAsync<Input>();return await UI(()=>Results.StatusCode(ApplyRemoteInput(Token(c),input)));});
 app.Map("/stream",Stream);
 await app.StartAsync();var lan=Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(x=>x.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(x));Address=$"https://{lan?.ToString()??"localhost"}:{ui.Store.Data.Port}";
 }
 static bool Local(IPAddress ip)=>Rules.IsLan(ip);
 string Token(HttpContext c)=>c.Request.Cookies["stage"]??"";
 bool Auth(HttpContext c,bool control)=>ui.Sharing&&sessions.TryGetValue(Token(c),out var s)&&s.Expires>DateTimeOffset.UtcNow&&(!control||s.Control);
 public void ReleaseControl(){lock(gate){if(owner!=null){try{Desktop.Release();}catch(Exception ex){Store.Log(ex.Message);}owner=null;}}}
 public void Revoke(){sessions.Clear();foreach(var s in sockets.Values)s.Abort();ReleaseControl();}
 public async ValueTask DisposeAsync(){sweep.Dispose();Revoke();if(app!=null){await app.StopAsync();await app.DisposeAsync();}}
 sealed record Login(string Password);
 sealed record Command(string Action,long Handle=0,string Name="",string Monitor="");
 sealed record Input(string Kind,string Monitor="all",double X=0,double Y=0,string Action="move",int Button=0,int Wheel=0,ushort Key=0,bool Down=false,string Text="");
}

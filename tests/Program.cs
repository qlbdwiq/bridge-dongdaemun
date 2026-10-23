using StageControl;
using System.Net;
string dataRoot=Path.Combine(Path.GetTempPath(),"stagecontrol-check-"+Guid.NewGuid());
Environment.SetEnvironmentVariable("XDG_DATA_HOME",dataRoot);
int passed=0;
void Check(bool result,string name){if(!result)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);passed++;}
foreach(var ip in new[]{"127.0.0.1","::1","10.2.3.4","192.168.1.3","172.16.0.1","172.31.255.254","::ffff:192.168.1.1"})Check(Rules.IsLan(IPAddress.Parse(ip)),"LAN allow "+ip);
foreach(var ip in new[]{"8.8.8.8","172.15.0.1","172.32.0.1","192.169.1.1","0.0.0.0","2001:4860:4860::8888"})Check(!Rules.IsLan(IPAddress.Parse(ip)),"public deny "+ip);
Check(Rules.Absolute(0,-1920,1920,-1920,3840)==0,"left monitor negative origin");
Check(Rules.Absolute(1,0,1920,-1920,3840)==65535,"right monitor endpoint");
Check(Rules.Absolute(0,0,1920,-1920,3840)==32776,"right monitor origin");
Check(Rules.Absolute(-2,0,1920,0,1920)==0,"clamp below zero");
Check(Rules.Absolute(2,0,1920,0,1920)==65535,"clamp above one");
Check(Rules.Absolute(.5,0,1,0,1)==0,"one pixel edge");
bool rejected=false;try{Rules.Absolute(double.NaN,0,1920,0,1920);}catch(ArgumentOutOfRangeException){rejected=true;}Check(rejected,"NaN reject");
for(int i=0;i<1000;i++){var x=i/999.0;var n=Rules.Absolute(x,-2560,2560,-2560,4480);Check(n>=0&&n<=65535,"mixed size bound "+i);}
var portrait=Rules.Fit(1080,1920,1280,720);Check(portrait==(405,720),"portrait fits height with side bars");
var landscape=Rules.Fit(3840,2160,1280,720);Check(landscape==(1280,720),"landscape fits viewport");
Check(Rules.Fit(1280,720,720,1280)==(720,405),"landscape fits portrait viewport");
Check(Rules.Fit(640,480,1920,1080)==(640,480),"capture does not upscale source");
Check(Rules.Fit(10000,100,320,180)==(320,3),"wide virtual desktop preserves ratio");
bool invalidFit=false;try{Rules.Fit(0,1920,1280,720);}catch(ArgumentOutOfRangeException){invalidFit=true;}Check(invalidFit,"invalid capture dimensions rejected");
for(int flags=0;flags<64;flags++){
 bool accepted=Rules.CanInput((flags&1)!=0,(flags&2)!=0,(flags&4)!=0,(flags&8)!=0,(flags&16)!=0,(flags&32)!=0);
 Check(accepted==(flags==63),"input requires valid auth, control role, sharing, local permission, ownership and lease: "+flags);
}
var store=new Store(dataRoot);
Check(!store.CheckPassword("wrong"),"no default administrator password");
store.SetPassword("This is a test password 123!");
Check(store.CheckPassword("This is a test password 123!"),"PBKDF2 correct password");
Check(!store.CheckPassword("This is a test password 124!"),"PBKDF2 reject wrong password");
store.SetPassword("1234");
Check(store.CheckPassword("1234"),"short password accepted after length policy removal");
Check(!store.CheckPassword("12345"),"short password reject wrong value");
store.Data.Scene.Title="한글 행사";store.Save();
var restored=new Store(dataRoot);Check(restored.Data.Scene.Title=="한글 행사","UTF-8 settings roundtrip");
Check(restored.CheckPassword("1234"),"persisted short password verification");
Check(!File.Exists(Path.Combine(dataRoot,"settings.json.tmp")),"atomic save leaves no temporary file");
File.WriteAllText(Path.Combine(dataRoot,"settings.json"),"{broken");var recovered=new Store(dataRoot);
Check(recovered.Data.Scene.Title=="환영합니다","corrupt settings fallback");
Check(Directory.GetFiles(dataRoot,"settings.json.corrupt-*").Length==1,"corrupt settings preservation");
Directory.Delete(dataRoot,true);
Console.WriteLine($"{passed} checks passed");

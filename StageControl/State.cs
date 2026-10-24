using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
namespace StageControl;
public sealed record Scene {
 public string Name {get;set;}="행사 시작 전";
 public string Title {get;set;}="환영합니다";
 public string Body {get;set;}="행사가 곧 시작됩니다";
 public string Background {get;set;}="#101827";
 public string Foreground {get;set;}="#FFFFFF";
 public double FontSize {get;set;}=64;
 public string FontFamily {get;set;}="Malgun Gothic";
 public string Alignment {get;set;}="Center";
 public string ImagePath {get;set;}="";
 public string LogoPath {get;set;}="";
 public string BackgroundPath {get;set;}="";
 public string Status {get;set;}="";
 public bool ShowClock {get;set;}=true;
 public DateTimeOffset? CountdownEnd {get;set;}
}
public sealed record Hotkey(uint Modifiers,uint Key);
public sealed class Settings {
 public Scene Scene {get;set;}=new();
 public List<Scene> Presets {get;set;}=new(){new(),new(){Name="행사 진행 중",Title="행사 진행 중"},new(){Name="휴식 시간",Title="잠시 쉬어갑니다"},new(){Name="행사 종료",Title="감사합니다"}};
 public Dictionary<string,string> Programs {get;set;}=new();
 public string Display {get;set;}="";
 public string ProgramDisplay {get;set;}="";
 public string PasswordHash {get;set;}="";
 public string PasswordSalt {get;set;}="";
 public int Port {get;set;}=7443;
 public Dictionary<int,Hotkey> Hotkeys {get;set;}=new(){[10]=new(3,121),[11]=new(3,122),[12]=new(3,123)};
}
public sealed class Store {
 public static readonly string Root=Path.Combine(string.IsNullOrEmpty(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))?Path.GetTempPath():Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"StageControl");
 public Settings Data {get;private set;}=new();
 readonly object gate=new();
 readonly string directory;
 public Store(string? dataDirectory=null){directory=dataDirectory??Root;Directory.CreateDirectory(directory);var p=Path.Combine(directory,"settings.json");if(File.Exists(p)){try{Data=JsonSerializer.Deserialize<Settings>(File.ReadAllText(p))??new();}catch(Exception ex){Log("설정 손상: "+ex.Message);File.Copy(p,p+".corrupt-"+DateTime.UtcNow.Ticks);}}if(Data.Scene.Status=="대기 중")Data.Scene.Status="";foreach(var preset in Data.Presets)if(preset.Status=="대기 중")preset.Status="";}
 public void Save(){lock(gate){var p=Path.Combine(directory,"settings.json");File.WriteAllText(p+".tmp",JsonSerializer.Serialize(Data,new JsonSerializerOptions{WriteIndented=true}));File.Move(p+".tmp",p,true);}}
 public void SetPassword(string password){Data.PasswordSalt=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));Data.PasswordHash=Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromBase64String(Data.PasswordSalt),210000,HashAlgorithmName.SHA256,32));Save();}
 public bool CheckPassword(string password)=>Data.PasswordHash!=""&&CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(Data.PasswordHash),Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromBase64String(Data.PasswordSalt),210000,HashAlgorithmName.SHA256,32));
 public static void Log(string text){try{Directory.CreateDirectory(Root);var p=Path.Combine(Root,"audit.log");if(File.Exists(p)&&new FileInfo(p).Length>5_000_000)File.Move(p,p+".1",true);File.AppendAllText(p,DateTimeOffset.Now+" "+text+Environment.NewLine);}catch{}}
}

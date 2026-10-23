using System;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
namespace StageControl;
public sealed class OperatorWindow : Window {
 public Store Store {get;}=new();
 public bool Sharing {get;private set;}
 public bool InputEnabled {get;private set;}
 public string Mode {get;private set;}="Windows";
 public string PairCode {get;private set;}="";
 public DateTimeOffset PairExpiry {get;private set;}
 public Server? Server;
 readonly Window stage=new(){WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Background=Brushes.Black};
 readonly ComboBox displays=new(){MinWidth=350};
 readonly ComboBox windows=new(){MinWidth=350,DisplayMemberPath="Title"};
 readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8)};
 readonly TextBlock address=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8)};
 readonly System.Windows.Controls.Image qr=new(){Width=160,Height=160};
 readonly TextBox title=new(),body=new(){AcceptsReturn=true,Height=80};
 readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
 long target;
 bool closing;
 IntPtr hwnd;
 public OperatorWindow(){Title="StageControl · 행사 운영";Width=920;Height=850;Background=new SolidColorBrush(Color.FromRgb(20,26,38));Foreground=Brushes.White;FontFamily=new FontFamily("Malgun Gothic");FontSize=16;
 var panel=new StackPanel(){Margin=new Thickness(24)};Content=new ScrollViewer(){Content=panel};
 void Label(string s)=>panel.Children.Add(new TextBlock(){Text=s,FontSize=22,Margin=new Thickness(0,14,0,10)});
 void Button(string s,Action a){var b=new Button(){Content=s,Padding=new Thickness(14,9,14,9),Margin=new Thickness(0,4,0,4)};b.Click+=(_,_)=>{try{a();}catch(Exception ex){Error(ex);}};panel.Children.Add(b);}
 Label("StageControl — 행사 운영");panel.Children.Add(status);Label("행사장 디스플레이");panel.Children.Add(displays);RefreshDisplays();displays.SelectionChanged+=(_,_)=>{if(displays.SelectedItem is Desktop.Monitor m){Store.Data.Display=m.Id;Store.Save();if(stage.IsVisible)ShowGuide();}};
 title.Text=Store.Data.Scene.Title;body.Text=Store.Data.Scene.Body;panel.Children.Add(title);panel.Children.Add(body);Button("안내 문구 적용",()=>{Store.Data.Scene.Title=title.Text;Store.Data.Scene.Body=body.Text;ApplyScene(Store.Data.Scene);});
 Button("안내 화면 표시 · Ctrl+Alt+F11",ShowGuide);Button("안내 화면 끄기 · Windows 화면 보기",HideGuide);panel.Children.Add(windows);Button("실행 중인 창 새로 고침",()=>windows.ItemsSource=Desktop.Windows());windows.ItemsSource=Desktop.Windows();Button("선택 프로그램 송출 · Ctrl+Alt+F12",()=>{if(windows.SelectedItem is Desktop.WindowItem w)target=w.Handle;ShowProgram(target);});
 Button("EXE 등록",()=>{var dialog=new OpenFileDialog(){Filter="Windows 프로그램|*.exe"};if(dialog.ShowDialog()==true){Store.Data.Programs[Path.GetFileNameWithoutExtension(dialog.FileName)]=dialog.FileName;Store.Save();}});
 Label("원격 접속 — 명시적으로 활성화해야 화면을 공유합니다");panel.Children.Add(address);panel.Children.Add(qr);
 var password=new PasswordBox();panel.Children.Add(password);Button("관리자 암호 설정 / 변경 (12자 이상)",()=>{if(password.Password.Length<12)throw new Exception("암호는 12자 이상 입력하세요");Store.SetPassword(password.Password);password.Clear();Server?.Revoke();});
 Button("원격 화면 공유 켜기 / 끄기",()=>{if(Store.Data.PasswordHash=="")throw new Exception("먼저 관리자 암호를 설정하세요");Sharing=!Sharing;if(!Sharing)StopRemote();UpdateStatus();});
 Button("원격 입력 허용 / 일시정지",()=>{if(!Sharing)throw new Exception("먼저 화면 공유를 켜세요");InputEnabled=!InputEnabled;if(!InputEnabled)Server?.ReleaseControl();UpdateStatus();});
 Button("페어링 코드 생성 (5분)",()=>{PairCode=System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000,1000000).ToString();PairExpiry=DateTimeOffset.UtcNow.AddMinutes(5);address.Text=Server?.Address+"\n보기 전용 페어링 코드: "+PairCode;});
 Button("원격 접속 즉시 종료 · Ctrl+Alt+F10",StopRemote);
 Loaded+=async(_,_)=>{hwnd=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(hwnd).AddHook(Hook);foreach(var binding in Store.Data.Hotkeys){var id=binding.Key;if(!Desktop.RegisterHotKey(hwnd,id,0x4000|binding.Value.Modifiers,binding.Value.Key))Store.Log("단축키 등록 실패 "+id);}try{Server=new Server(this);await Server.Start();address.Text=Server.Address+"\nHTTPS 인증서를 클라이언트에서 신뢰해야 합니다.";using var generator=new QRCoder.QRCodeGenerator();using var data=generator.CreateQrCode(Server.Address,QRCoder.QRCodeGenerator.ECCLevel.Q);using var code=new QRCoder.PngByteQRCode(data);qr.Source=Image(code.GetGraphic(6));}catch(Exception ex){Error(ex);}};
 stage.Closing+=(_,e)=>{if(!closing){e.Cancel=true;HideGuide();}};
 timer.Tick+=(_,_)=>{Render();UpdateStatus();if(Mode=="프로그램"&&!Desktop.Windows().Any(w=>w.Handle==target))ShowGuide();};timer.Start();SystemEvents.DisplaySettingsChanged+=DisplayChanged;
 Closed+=async(_,_)=>{timer.Stop();SystemEvents.DisplaySettingsChanged-=DisplayChanged;for(int id=10;id<=12;id++)Desktop.UnregisterHotKey(hwnd,id);StopRemote();closing=true;stage.Close();if(Server!=null)await Server.DisposeAsync();};UpdateStatus();
 }
 void DisplayChanged(object? s,EventArgs e)=>Dispatcher.BeginInvoke(()=>{RefreshDisplays();if(stage.IsVisible)ShowGuide();});
 void RefreshDisplays(){var ms=Desktop.Monitors();displays.ItemsSource=ms;displays.DisplayMemberPath="Id";displays.SelectedItem=ms.FirstOrDefault(x=>x.Id==Store.Data.Display)??ms.FirstOrDefault(x=>!x.Primary)??ms.FirstOrDefault();}
 IntPtr Hook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){if(msg==0x312){try{switch(w.ToInt32()){case 10:StopRemote();break;case 11:ShowGuide();break;case 12:ShowProgram(target);break;}}catch(Exception ex){Error(ex);}handled=true;}return IntPtr.Zero;}
 public void Error(Exception ex){Store.Log(ex.ToString());MessageBox.Show(this,ex.Message,"StageControl",MessageBoxButton.OK,MessageBoxImage.Warning);}
 public void StopRemote(){Sharing=false;InputEnabled=false;Server?.Revoke();UpdateStatus();}
 public void UpdateStatus()=>status.Text=$"송출: {Mode} | 공유: {(Sharing?"켜짐":"꺼짐")} | 원격 입력: {(InputEnabled?"허용 — 현장 터치와 포커스 충돌 주의":"중지")} | 연결: {Server?.SessionCount??0}";
 public void HideGuide(){stage.Hide();Mode="Windows";UpdateStatus();}
 public void ShowGuide(){var id=(displays.SelectedItem as Desktop.Monitor)?.Id??Store.Data.Display;var b=Desktop.Bounds(id);stage.Show();var h=new WindowInteropHelper(stage).Handle;stage.Topmost=true;NativePlace(h,b.X,b.Y,b.Width,b.Height);Mode="안내";Render();}
 [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SetWindowPos")]static extern bool NativePlace(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint f);
 static void NativePlace(IntPtr h,int x,int y,int w,int ht)=>NativePlace(h,new IntPtr(-1),x,y,w,ht,0x40);
 public void ShowProgram(long handle){Desktop.Place(handle,(displays.SelectedItem as Desktop.Monitor)?.Id??Store.Data.Display);target=handle;stage.Hide();Mode="프로그램";}
 public void ApplyScene(Scene scene){if(scene.Title.Length>2000||scene.Body.Length>20000||scene.FontSize<12||scene.FontSize>300)throw new Exception("문구 또는 글자 크기 범위를 확인하세요");_ = new BrushConverter().ConvertFromString(scene.Background);_ = new BrushConverter().ConvertFromString(scene.Foreground);Store.Data.Scene=scene;Store.Save();title.Text=scene.Title;body.Text=scene.Body;Render();}
 static BitmapImage Image(byte[] bytes){var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=new MemoryStream(bytes);image.EndInit();image.Freeze();return image;}
 void Render(){if(!stage.IsVisible)return;var s=Store.Data.Scene;try{var grid=new Grid(){Background=(Brush)new BrushConverter().ConvertFromString(s.Background)!};if(File.Exists(s.BackgroundPath))grid.Background=new ImageBrush(Image(File.ReadAllBytes(s.BackgroundPath))){Stretch=Stretch.UniformToFill};var stack=new StackPanel(){VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(50)};var align=Enum.TryParse<TextAlignment>(s.Alignment,out var a)?a:TextAlignment.Center;void Text(string t,double size){stack.Children.Add(new TextBlock(){Text=t,FontSize=size,Foreground=(Brush)new BrushConverter().ConvertFromString(s.Foreground)!,FontFamily=new FontFamily(s.FontFamily),TextAlignment=align,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)});}if(File.Exists(s.LogoPath))stack.Children.Add(new System.Windows.Controls.Image(){Source=Image(File.ReadAllBytes(s.LogoPath)),Height=90});Text(s.Title,s.FontSize);Text(s.Body,s.FontSize*.55);if(File.Exists(s.ImagePath))stack.Children.Add(new System.Windows.Controls.Image(){Source=Image(File.ReadAllBytes(s.ImagePath)),MaxHeight=350});Text(s.Status,24);Text(DateTime.Now.ToString("HH:mm:ss"),28);if(s.CountdownEnd.HasValue){var left=s.CountdownEnd.Value-DateTimeOffset.UtcNow;Text(left>TimeSpan.Zero?left.ToString(@"hh\:mm\:ss"):"00:00:00",60);}grid.Children.Add(stack);stage.Content=grid;}catch(Exception ex){Store.Log("장면 렌더링: "+ex.Message);}}
}

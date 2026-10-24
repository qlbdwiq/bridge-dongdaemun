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
public sealed partial class OperatorWindow : Window {
 public Store Store {get;}=new();
 public bool Sharing {get;private set;}
 public bool InputEnabled {get;private set;}
 public string Mode {get;private set;}="Windows";
 public string PairCode {get;private set;}="";
 public DateTimeOffset PairExpiry {get;private set;}
 public Server? Server;
 readonly Window stage=new(){WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Background=Brushes.Black};
 readonly ComboBox displays=new();
 readonly ComboBox windows=new(){DisplayMemberPath="Title"};
 readonly ComboBox programDisplays=new();
 readonly TextBlock address=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(8)};
 readonly System.Windows.Controls.Image qr=new(){Width=160,Height=160};
 readonly TextBox title=new(),body=new(){AcceptsReturn=true,Height=80};
 readonly CheckBox showClock=new(){Content="안내 화면에 현재 시간 표시"};
 readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
 long target;
 bool closing;
 IntPtr hwnd;
 public OperatorWindow(){
 BuildLayout();
 RefreshDisplays();
 displays.SelectionChanged+=(_,_)=>{if(displays.SelectedItem is Desktop.Monitor m){Store.Data.Display=m.Id;Store.Save();if(stage.IsVisible)ShowGuide();UpdateStatus();}};
 programDisplays.SelectionChanged+=(_,_)=>{if(programDisplays.SelectedItem is Desktop.Monitor m){Store.Data.ProgramDisplay=m.Id;Store.Save();if(Mode=="프로그램"&&Desktop.Windows().Any(w=>w.Handle==target))ShowProgram(target);UpdateStatus();}};
 title.Text=Store.Data.Scene.Title;body.Text=Store.Data.Scene.Body;showClock.IsChecked=Store.Data.Scene.ShowClock;
 windows.ItemsSource=Desktop.Windows();
 Loaded+=async(_,_)=>{hwnd=new WindowInteropHelper(this).Handle;ApplyNativeTheme();HwndSource.FromHwnd(hwnd).AddHook(Hook);foreach(var binding in Store.Data.Hotkeys){var id=binding.Key;if(!Desktop.RegisterHotKey(hwnd,id,0x4000|binding.Value.Modifiers,binding.Value.Key))Store.Log("단축키 등록 실패 "+id);}try{Server=new Server(this);await Server.Start();address.Text=Server.Address;using var generator=new QRCoder.QRCodeGenerator();using var data=generator.CreateQrCode(Server.Address,QRCoder.QRCodeGenerator.ECCLevel.Q);using var code=new QRCoder.PngByteQRCode(data);qr.Source=Image(code.GetGraphic(6));}catch(Exception ex){Error(ex);}};
 stage.Closing+=(_,e)=>{if(!closing){e.Cancel=true;HideGuide();}};
 timer.Tick+=(_,_)=>{Render();UpdateStatus();if(Mode=="프로그램"&&!Desktop.Windows().Any(w=>w.Handle==target))ShowGuide();};timer.Start();SystemEvents.DisplaySettingsChanged+=DisplayChanged;
 Closed+=async(_,_)=>{timer.Stop();SystemEvents.DisplaySettingsChanged-=DisplayChanged;for(int id=10;id<=12;id++)Desktop.UnregisterHotKey(hwnd,id);StopRemote();closing=true;stage.Close();if(Server!=null)await Server.DisposeAsync();};UpdateStatus();
 }
 void DisplayChanged(object? s,EventArgs e)=>Dispatcher.BeginInvoke(()=>{RefreshDisplays();if(stage.IsVisible)ShowGuide();});
 void RefreshDisplays(){var ms=Desktop.Monitors();displays.ItemsSource=ms;displays.DisplayMemberPath="Id";displays.SelectedItem=ms.FirstOrDefault(x=>x.Id==Store.Data.Display)??ms.FirstOrDefault(x=>!x.Primary)??ms.FirstOrDefault();programDisplays.ItemsSource=ms;programDisplays.DisplayMemberPath="Id";programDisplays.SelectedItem=ms.FirstOrDefault(x=>x.Id==Store.Data.ProgramDisplay)??displays.SelectedItem;}
 IntPtr Hook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){if(msg==0x312){try{switch(w.ToInt32()){case 10:StopRemote();break;case 11:ShowGuide();break;case 12:ShowProgram(target);break;}}catch(Exception ex){Error(ex);}handled=true;}return IntPtr.Zero;}
 public void Error(Exception ex){Store.Log(ex.ToString());MessageBox.Show(this,ex.Message,"StageControl",MessageBoxButton.OK,MessageBoxImage.Warning);}
 public void StopRemote(){Sharing=false;InputEnabled=false;Server?.Revoke();UpdateStatus();}
 public void UpdateStatus()=>UpdateDashboardStatus();
 public void HideGuide(){stage.Hide();Mode="Windows";UpdateStatus();}
 public void ShowGuide(){var id=(displays.SelectedItem as Desktop.Monitor)?.Id??Store.Data.Display;var b=Desktop.Bounds(id);stage.Show();var h=new WindowInteropHelper(stage).Handle;stage.Topmost=true;NativePlace(h,b.X,b.Y,b.Width,b.Height);Mode="안내";Render();UpdateStatus();}
 [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SetWindowPos")]static extern bool NativePlace(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint f);
 static void NativePlace(IntPtr h,int x,int y,int w,int ht)=>NativePlace(h,new IntPtr(-1),x,y,w,ht,0x40);
 string ProgramTarget(){var id=Store.Data.ProgramDisplay;return id!=""&&Desktop.Monitors().Any(m=>m.Id==id)?id:(displays.SelectedItem as Desktop.Monitor)?.Id??Store.Data.Display;}
 public void ShowProgram(long handle){Desktop.Place(handle,ProgramTarget());target=handle;stage.Hide();Mode="프로그램";UpdateStatus();}
 public void ApplyScene(Scene scene){if(scene.Title.Length>2000||scene.Body.Length>20000||scene.FontSize<12||scene.FontSize>300)throw new Exception("문구 또는 글자 크기 범위를 확인하세요");_ = new BrushConverter().ConvertFromString(scene.Background);_ = new BrushConverter().ConvertFromString(scene.Foreground);Store.Data.Scene=scene;Store.Save();title.Text=scene.Title;body.Text=scene.Body;showClock.IsChecked=scene.ShowClock;Render();UpdateStatus();}
 static BitmapImage Image(byte[] bytes){var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=new MemoryStream(bytes);image.EndInit();image.Freeze();return image;}
 void Render(){if(!stage.IsVisible)return;var s=Store.Data.Scene;try{var grid=new Grid(){Background=(Brush)new BrushConverter().ConvertFromString(s.Background)!};if(File.Exists(s.BackgroundPath))grid.Background=new ImageBrush(Image(File.ReadAllBytes(s.BackgroundPath))){Stretch=Stretch.UniformToFill};var stack=new StackPanel(){VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(50)};var align=Enum.TryParse<TextAlignment>(s.Alignment,out var a)?a:TextAlignment.Center;void Text(string t,double size){stack.Children.Add(new TextBlock(){Text=t,FontSize=size,Foreground=(Brush)new BrushConverter().ConvertFromString(s.Foreground)!,FontFamily=new FontFamily(s.FontFamily),TextAlignment=align,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)});}if(File.Exists(s.LogoPath))stack.Children.Add(new System.Windows.Controls.Image(){Source=Image(File.ReadAllBytes(s.LogoPath)),Height=90});if(s.Title!="")Text(s.Title,s.FontSize);if(s.Body!="")Text(s.Body,s.FontSize*.55);if(File.Exists(s.ImagePath))stack.Children.Add(new System.Windows.Controls.Image(){Source=Image(File.ReadAllBytes(s.ImagePath)),MaxHeight=350});if(s.Status!="")Text(s.Status,24);if(s.ShowClock)Text(DateTime.Now.ToString("HH:mm:ss"),28);if(s.CountdownEnd.HasValue){var left=s.CountdownEnd.Value-DateTimeOffset.UtcNow;Text(left>TimeSpan.Zero?left.ToString(@"hh\:mm\:ss"):"00:00:00",60);}grid.Children.Add(stack);stage.Content=grid;}catch(Exception ex){Store.Log("장면 렌더링: "+ex.Message);}}
}

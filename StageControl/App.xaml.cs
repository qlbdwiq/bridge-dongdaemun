using System.Windows;
namespace StageControl;
public partial class App : Application {
 protected override void OnStartup(StartupEventArgs e) { base.OnStartup(e); ShutdownMode=ShutdownMode.OnMainWindowClose; var window=new OperatorWindow(); MainWindow=window; window.Show(); }
}
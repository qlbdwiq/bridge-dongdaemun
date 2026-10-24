using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace StageControl;

public sealed partial class OperatorWindow
{
    readonly Dictionary<string, UIElement> pages = new();
    readonly Dictionary<string, Button> navigation = new();
    readonly TextBlock pageTitle = new();
    readonly TextBlock pageDescription = new();
    readonly TextBlock sceneState = new();
    readonly TextBlock displayState = new();
    readonly TextBlock displayDetail = new();
    readonly TextBlock remoteState = new();
    readonly TextBlock sessionState = new();
    readonly TextBlock previewTitle = new();
    readonly TextBlock previewBody = new();
    readonly TextBlock previewStatus = new();
    readonly TextBlock pairing = new();
    readonly TextBlock serverBadge = new();
    Button sharingButton = null!;
    Button inputButton = null!;
    static Brush Paint(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

    static TextBlock Text(string value, double size = 14, string color = "#A4B4C8") => new()
    {
        Text = value, FontSize = size, Foreground = Paint(color),
        TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.6
    };

    static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    static Border Card(UIElement child) => new()
    {
        Background = Paint("#141D2A"), BorderBrush = Paint("#2A3748"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(22), Child = child,
        Margin = new Thickness(0, 0, 0, 18)
    };

    static TextBlock Heading(string value)
    {
        var text = Text(value, 17, "#F2F6FC");
        text.FontWeight = FontWeights.SemiBold;
        text.Margin = new Thickness(0, 0, 0, 14);
        return text;
    }

    static UIElement Field(string label, Control control)
    {
        AutomationProperties.SetName(control, label);
        var caption = Text(label, 13);
        caption.Margin = new Thickness(0, 0, 0, 7);
        var group = Stack(caption, control);
        group.Margin = new Thickness(0, 0, 0, 16);
        return group;
    }

    Button ActionButton(string label, Action action, string? style = null)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 0, 10) };
        if (style != null) button.Style = (Style)FindResource(style);
        button.Click += (_, _) => { try { action(); } catch (Exception ex) { Error(ex); } };
        return button;
    }

    static Grid Columns(UIElement first, UIElement second, double firstWeight = 1.4)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(firstWeight, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(first);
        Grid.SetColumn(second, 2);
        grid.Children.Add(second);
        return grid;
    }

    void BuildLayout()
    {
        Title = "StageControl · 행사 운영";
        MinWidth = Math.Min(960, Math.Max(640, SystemParameters.WorkArea.Width - 30));
        MinHeight = Math.Min(620, Math.Max(420, SystemParameters.WorkArea.Height - 30));
        Width = Math.Min(1280, Math.Max(MinWidth, SystemParameters.WorkArea.Width - 40));
        Height = Math.Min(900, Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Paint("#0C121C"); Foreground = Paint("#F2F6FC");
        FontFamily = new FontFamily("Segoe UI, Malgun Gothic"); FontSize = 14;
        UseLayoutRounding = true;
        displays.MinWidth = 0; windows.MinWidth = 0;
        body.Height = 160; body.TextWrapping = TextWrapping.Wrap;
        body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        Content = root;

        var rail = new DockPanel { Margin = new Thickness(18, 28, 18, 20) };
        var brand = Stack(Text("SC", 30, "#67E8C3"), Text("StageControl", 20, "#F2F6FC"), Text("EVENT OPERATIONS", 10));
        brand.Margin = new Thickness(14, 0, 0, 35);
        DockPanel.SetDock(brand, Dock.Top); rail.Children.Add(brand);
        var bottom = Stack(Text("현장 제어", 12), ActionButton("원격 접속 즉시 종료", StopRemote, "DangerButton"), Text(Shortcut(10), 11));
        bottom.Children[1].SetValue(FrameworkElement.MarginProperty, new Thickness(0, 10, 0, 5));
        DockPanel.SetDock(bottom, Dock.Bottom); rail.Children.Add(bottom);
        var nav = new StackPanel();
        foreach (var (key, label) in new[] { ("dashboard", "대시보드"), ("scene", "안내 문구 편집"), ("remote", "원격 접속"), ("settings", "설정") })
        {
            var captured = key;
            var button = ActionButton(label, () => Navigate(captured));
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            navigation[key] = button; nav.Children.Add(button);
        }
        rail.Children.Add(nav);
        root.Children.Add(new Border { Background = Paint("#101824"), BorderBrush = Paint("#263243"), BorderThickness = new Thickness(0, 0, 1, 0), Child = rail });

        var work = new Grid { Margin = new Thickness(30, 24, 30, 16) };
        work.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        work.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        work.RowDefinitions.Add(new RowDefinition());
        work.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(work, 1); root.Children.Add(work);
        pageTitle.FontSize = 28; pageTitle.FontWeight = FontWeights.SemiBold;
        pageDescription.TextWrapping = TextWrapping.Wrap;
        pageDescription.Foreground = Paint("#9CAEC3"); pageDescription.Margin = new Thickness(0, 6, 0, 0);
        var topActions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var show = ActionButton("안내 표시", ShowGuide, "PrimaryButton"); show.Margin = new Thickness(10, 0, 8, 0);
        topActions.Children.Add(show);
        var hide = ActionButton("안내 끄기", HideGuide); hide.Margin = new Thickness(0); topActions.Children.Add(hide);
        var heading = Columns(Stack(pageTitle, pageDescription), topActions, 1.6);
        heading.Margin = new Thickness(0, 0, 0, 24); work.Children.Add(heading);

        var metrics = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        for (int i = 0; i < 3; i++) metrics.ColumnDefinitions.Add(new ColumnDefinition());
        var metricItems = new[] { Metric("현재 송출", sceneState, "안내 · 프로그램 · Windows"), Metric("행사장 디스플레이", displayState, "선택한 송출 모니터"), Metric("원격 접속", remoteState, "공유와 입력은 각각 허용합니다") };
        for (int i = 0; i < metricItems.Length; i++) { metricItems[i].Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 2 ? 0 : 6, 18); Grid.SetColumn(metricItems[i], i); metrics.Children.Add(metricItems[i]); }
        Grid.SetRow(metrics, 1); work.Children.Add(metrics);

        var pageHost = new Grid(); Grid.SetRow(pageHost, 2); work.Children.Add(pageHost);
        void Page(string key, UIElement content)
        {
            var view = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 8, 0) };
            pages[key] = view; pageHost.Children.Add(view);
        }

        previewTitle.MaxHeight = 120; previewBody.MaxHeight = 110;
        previewTitle.FontSize = 30; previewTitle.FontWeight = FontWeights.SemiBold;
        previewBody.FontSize = 16; previewBody.Foreground = Paint("#BCCADD");
        previewStatus.FontSize = 12; previewStatus.Foreground = Paint("#67E8C3");
        foreach (var t in new[] { previewTitle, previewBody, previewStatus }) { t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 8, 0, 8); }
        var preview = new Border { MinHeight = 245, Background = Paint("#0B1420"), BorderBrush = Paint("#304156"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(24), Child = Stack(previewStatus, previewTitle, previewBody) };
        var programButton = ActionButton("선택 프로그램 송출", () => { if (windows.SelectedItem is not Desktop.WindowItem window) throw new Exception("송출할 프로그램 창을 선택하세요"); target = window.Handle; ShowProgram(target); }, "PrimaryButton");
        var refresh = ActionButton("창 목록 새로 고침", () => windows.ItemsSource = Desktop.Windows());
        var left = Stack(Card(Stack(Heading("저장된 안내 콘텐츠"), preview)), Card(Stack(Heading("실제 프로그램 송출"), Text("선택한 창을 송출 디스플레이로 이동합니다. 터치 입력은 실제 프로그램에 전달됩니다."), Field("송출 디스플레이", programDisplays), Field("실행 중인 창", windows), programButton, refresh)));
        displayDetail.TextWrapping = TextWrapping.Wrap; displayDetail.Foreground = Paint("#9CAEC3"); displayDetail.Margin = new Thickness(0, 0, 0, 14);
        var right = Stack(Card(Stack(Heading("송출 디스플레이"), Field("모니터 선택", displays), displayDetail, Text("Windows에서 디스플레이를 확장 모드로 설정하고 행사장 모니터를 선택하세요.", 12))), Card(Stack(Heading("빠른 작업"), ActionButton("안내 문구 편집", () => Navigate("scene")), ActionButton("스마트폰 연결", () => Navigate("remote")), Text($"안내 표시   {Shortcut(11)}\n프로그램    {Shortcut(12)}\n원격 종료   {Shortcut(10)}", 12))));
        Page("dashboard", Columns(left, right));
        showClock.Foreground = Paint("#F2F6FC"); showClock.Margin = new Thickness(0, 0, 0, 16);
        Page("scene", Card(Stack(Heading("행사 안내 문구"), Text("수정한 문구를 적용하면 표시 중인 안내 화면에 바로 반영됩니다."), Field("제목", title), Field("본문", body), showClock, ActionButton("안내 문구 적용", () => { ApplyScene(Store.Data.Scene with { Title = title.Text, Body = body.Text, ShowClock = showClock.IsChecked == true }); }, "PrimaryButton"), Text("안내 화면을 꺼도 저장한 문구는 유지됩니다. 프리셋·이미지·디자인은 웹 제어판에서 편집할 수 있습니다.", 12))));

        sharingButton = ActionButton("원격 화면 공유 켜기", () => { if (Store.Data.PasswordHash == "") throw new Exception("설정에서 관리자 암호를 먼저 설정하세요"); Sharing = !Sharing; if (!Sharing) StopRemote(); UpdateStatus(); }, "PrimaryButton");
        inputButton = ActionButton("원격 입력 허용", () => { if (!Sharing) throw new Exception("화면 공유를 먼저 켜세요"); InputEnabled = !InputEnabled; if (!InputEnabled) Server?.ReleaseControl(); UpdateStatus(); });
        address.TextWrapping = TextWrapping.Wrap; address.FontSize = 18; address.Foreground = Paint("#67E8C3"); address.Margin = new Thickness(0, 10, 0, 14);
        address.Text = "접속 주소를 준비하고 있습니다…";
        serverBadge.Foreground = Paint("#9CAEC3"); serverBadge.Text = "HTTPS 서버 준비 중";
        sessionState.Foreground = Paint("#9CAEC3"); sessionState.Margin = new Thickness(0, 4, 0, 16);
        pairing.Foreground = Paint("#67E8C3"); pairing.FontSize = 19; pairing.Text = "페어링 코드가 없습니다"; pairing.Margin = new Thickness(0, 8, 0, 12);
        var qrCard = Card(Stack(Heading("스마트폰으로 접속"), new Border { Background = Brushes.White, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, Child = qr }, address, ActionButton("접속 주소 복사", () => { if (Server == null || Server.Address == "") throw new Exception("서버 시작을 기다려 주세요"); Clipboard.SetText(Server.Address); }), Text("같은 로컬 네트워크에서 접속하세요. QR에는 주소만 포함됩니다. 접속 기기에서 HTTPS 인증서를 신뢰해야 합니다.", 12)));
        var controls = Stack(Card(Stack(Heading("화면 공유와 입력"), serverBadge, sessionState, sharingButton, inputButton, Text("현장 터치와 원격 입력은 하나의 Windows 포커스를 공유합니다. 현장 조작 중에는 원격 입력을 일시정지하세요.", 12))), Card(Stack(Heading("보기 전용 페어링"), pairing, ActionButton("새 코드 생성 · 5분 유효", () => { PairCode = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString(); PairExpiry = DateTimeOffset.UtcNow.AddMinutes(5); UpdateStatus(); }), Text("페어링 코드는 화면 보기 권한만 부여합니다. 전체 조작에는 관리자 암호가 필요합니다.", 12))));
        Page("remote", Columns(qrCard, controls, 1));

        var password = new PasswordBox();
        Page("settings", Stack(Card(Stack(Heading("관리자 인증"), Text("원격 조작에 사용할 관리자 암호를 설정합니다."), Field("새 암호", password), ActionButton("관리자 암호 저장", () => { Store.SetPassword(password.Password); password.Clear(); Server?.Revoke(); UpdateStatus(); }, "PrimaryButton"))), Card(Stack(Heading("프로그램 등록"), Text("등록한 EXE는 웹 제어판의 프로그램 목록에서 실행할 수 있습니다."), ActionButton("EXE 찾아서 등록", () => { var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Windows 프로그램|*.exe" }; if (dialog.ShowDialog() == true) { Store.Data.Programs[System.IO.Path.GetFileNameWithoutExtension(dialog.FileName)] = dialog.FileName; Store.Save(); } }))), Card(Stack(Heading("연결과 환경"), Text("기본 포트 7443 · 로컬 네트워크 전용\n포트와 단축키는 설정 파일에서 변경 후 앱을 재시작하세요.\n파일 전송과 클립보드 동기화는 제공하지 않습니다.", 13)))));
        var footer = Text("STAGECONTROL  /  현장 화면을 유지하며 운영하세요", 10);
        footer.Margin = new Thickness(0, 12, 0, 0); Grid.SetRow(footer, 3); work.Children.Add(footer);
        Navigate("dashboard");
    }

    static Border Metric(string label, TextBlock value, string detail)
    {
        value.FontSize = 22; value.FontWeight = FontWeights.SemiBold; value.TextTrimming = TextTrimming.CharacterEllipsis;
        value.Margin = new Thickness(0, 5, 0, 7);
        return Card(Stack(Text(label, 12), value, Text(detail, 11)));
    }

    string Shortcut(int id)
    {
        if (!Store.Data.Hotkeys.TryGetValue(id, out var hotkey)) return "미등록";
        var parts = new List<string>();
        if ((hotkey.Modifiers & 2) != 0) parts.Add("Ctrl");
        if ((hotkey.Modifiers & 1) != 0) parts.Add("Alt");
        if ((hotkey.Modifiers & 4) != 0) parts.Add("Shift");
        if ((hotkey.Modifiers & 8) != 0) parts.Add("Win");
        parts.Add(((System.Windows.Forms.Keys)hotkey.Key).ToString());
        return string.Join(" + ", parts);
    }

    void Navigate(string key)
    {
        foreach (var page in pages) page.Value.Visibility = page.Key == key ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in navigation) { button.Value.Background = Paint(button.Key == key ? "#1D3935" : "#101824"); button.Value.Foreground = Paint(button.Key == key ? "#83F1D2" : "#A4B4C8"); button.Value.BorderBrush = Paint(button.Key == key ? "#365B51" : "#101824"); }
        (pageTitle.Text, pageDescription.Text) = key switch
        {
            "scene" => ("안내 문구 편집", "행사장에 전달할 메시지를 정리하세요."),
            "remote" => ("원격 접속", "같은 네트워크에서 화면을 보고 PC를 조작하세요."),
            "settings" => ("설정", "인증과 실행 프로그램을 관리하세요."),
            _ => ("대시보드", "지금 송출 중인 화면과 연결 상태를 확인하세요.")
        };
    }

    void UpdateDashboardStatus()
    {
        sceneState.Text = Mode == "안내" ? "안내 화면" : Mode == "프로그램" ? "프로그램" : "Windows 화면";
        sceneState.Foreground = Paint(Mode == "안내" ? "#67E8C3" : "#F2F6FC");
        var monitor = displays.SelectedItem as Desktop.Monitor;
        displayState.Text = monitor == null ? "선택 안 됨" : $"{monitor.Width} × {monitor.Height}";
        displayState.ToolTip = monitor?.Id;
        displayDetail.Text = monitor == null ? "연결된 모니터가 없습니다." : $"{monitor.Id}\n위치 {monitor.X}, {monitor.Y} · {(monitor.Primary ? "Windows 주 모니터" : "확장 모니터")}";
        var programItems = programDisplays.ItemsSource as Desktop.Monitor[] ?? Array.Empty<Desktop.Monitor>();
        programDisplays.SelectedItem = programItems.FirstOrDefault(x => x.Id == Store.Data.ProgramDisplay) ?? programItems.FirstOrDefault(x => x.Id == Store.Data.Display) ?? programItems.FirstOrDefault();
        remoteState.Text = !Sharing ? "공유 꺼짐" : InputEnabled ? "입력 허용" : "화면 공유 중";
        remoteState.Foreground = Paint(InputEnabled ? "#FFD58D" : Sharing ? "#67E8C3" : "#A4B4C8");
        sessionState.Text = $"연결된 세션 {Server?.SessionCount ?? 0}개";
        serverBadge.Text = Server != null && Server.Address != "" ? "● HTTPS 서버 실행 중" : "HTTPS 서버 준비 중";
        sharingButton.Content = Sharing ? "원격 화면 공유 끄기" : "원격 화면 공유 켜기";
        inputButton.Content = InputEnabled ? "원격 입력 일시정지" : "원격 입력 허용";
        inputButton.IsEnabled = Sharing;
        previewTitle.Text = Store.Data.Scene.Title; previewBody.Text = Store.Data.Scene.Body; previewStatus.Text = Store.Data.Scene.Status;
        previewTitle.Visibility = Store.Data.Scene.Title == "" ? Visibility.Collapsed : Visibility.Visible;
        previewBody.Visibility = Store.Data.Scene.Body == "" ? Visibility.Collapsed : Visibility.Visible;
        if (PairCode != "") pairing.Text = PairExpiry > DateTimeOffset.UtcNow ? $"{PairCode}  ·  {(int)Math.Ceiling((PairExpiry - DateTimeOffset.UtcNow).TotalMinutes)}분 남음" : "페어링 코드 만료";
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    void ApplyNativeTheme() { int enabled = 1; if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0) DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int)); }
}

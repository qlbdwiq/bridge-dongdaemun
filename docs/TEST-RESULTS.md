# 검증 결과

검증 환경: Linux x64, .NET 10 SDK, Windows x64 크로스 빌드. 결과는 이 코드의 현재 클라우드 인스턴스에 한정합니다.

## 실행한 검사

- Release 컴파일: 통과 (초기 빌드 경고 0/오류 0; 최종 publish 결과는 artifacts/publish.log 참고).
- Windows x64 self-contained publish: 결과 PE32+ GUI x86-64 실행 파일 및 런타임 DLL 생성. Windows에서 실행한 결과와 구분합니다.
- `dotnet run --project tests -c Release`: LAN 허용/공인 IP 차단, IPv4 mapped 주소, 음수 원점/다중 모니터 좌표/경계값/NaN 거부, PBKDF2 암호 정오 검증, UTF-8 설정 저장·재로드·손상 설정 보존. 총 1,098개 검사 통과. 상세 기록은 artifacts/core-checks.log 참고.
- `node --check StageControl/wwwroot/app.js`: 통과. 브라우저 기능 시험은 아닙니다.

## 요청한 장비 시나리오

아래 14개는 모두 **미실행**입니다. Windows GUI, 외부 터치 디스플레이와 iPhone/iPad가 이 환경에 없습니다.

| # | 시나리오 | 상태 |
|---|---|---|
|1|터치 디스플레이 안내 화면|미실행|
|2|실제 프로그램 전환·터치|미실행|
|3|안내 복귀|미실행|
|4|iPhone 문구 수정|미실행|
|5|iPhone 장면 전환|미실행|
|6|iPhone 데스크톱 보기|미실행|
|7|iPhone 마우스 입력|미실행|
|8|한글·영어 입력|미실행|
|9|원격 프로그램 실행|미실행|
|10|다중 모니터 전환|미실행|
|11|원격·현장 터치 입력 충돌|미실행|
|12|연결 단절 시 송출 유지|미실행|
|13|미인증 원격 입력 차단 (HTTP 통합)|미실행|
|14|원격 종료 후 정상 동작|미실행|

현장 승인 기준: 모든 시나리오와 혼합 DPI, 핫플러그, 화면 잠금/UAC 거부, 세션 만료, 두 기기 제어권 경쟁, 방화벽/인증서 설치, 8시간 운영 부하를 실제 Windows에서 확인하세요. 단위 검사 통과를 이들 시나리오 통과로 해석하면 안 됩니다.

## v0.1.0-preview.3 변경 검증

안내 화면 끄기 버튼을 운영자 앱과 웹 대시보드에 추가했습니다. Windows x64 publish와 웹 JavaScript 구문 검사를 실행했습니다. 실제 Windows에서 버튼 클릭 후 숨김/다시 표시, 끈 상태에서 문구 수정·모니터 변경 시 숨김 유지, 웹 보기 전용 계정의 요청 거부는 미실행입니다.

## v0.1.0-preview.4 UI 개편

- 운영자 앱: WPF 테마와 페이지 레이아웃 컴파일, Windows x64 self-contained 빌드. 실제 Windows에서의 시각 확인/GUI 조작은 미실행입니다.
- 웹: Chromium에서 34개 UI 검사 통과. 320/375/390/600/768/1440px의 4개 탭에서 가로 넘침 없음, 로그인 오류/재시도, 키보드 탭 이동, 문구 자동 저장, 안내 끄기 요청, 보기 전용 조작 제한, 원격 입력 영역 간 포커스 이동과 탭 이탈 시 제어 해제를 확인했습니다.
- 이 검사는 테스트용 API와 합성 이미지 스트림을 사용합니다. Windows 캡처·SendInput·실제 인증 서버·아이폰 Safari 동작을 검증한 결과로 해석하지 마세요.
- 스크린샷: artifacts/ui/dashboard-desktop.png, dashboard-mobile.png, remote-mobile.png, login-desktop.png. 로그: artifacts/ui-checks.log.

## v0.1.0-preview.5 원격 데스크톱 개선

- .NET: 세로/가로/가상 데스크톱 축소 크기와 입력의 인증/역할/공유/로컬 허용/제어권/만료 조건 64가지 조합을 포함해 총 1,098개 검사 통과.
- Chromium 기존 UI: 34개 검사 통과.
- Chromium 원격 UI: 모의 서버를 이용한 28개 검사 통과. 세로 화면 전체 표시·비율 유지·레터박스 클릭 차단·hover 좌표·드래그 해제·실시간 문자·Ctrl+C 순서·한글 조합 1회 전송·전체 화면 키 입력/단축키·종료 시 해제·오래된 커서 응답 무시·PC 커서 모양/위치·창 크기/화질 재협상·포커스 이탈·모바일 대체 전체 화면·보기 전용/로컬 입력 금지 유지·행사 장면 변경 없음.
- 위 브라우저 검사는 테스트용 API, 합성 이미지와 입력 기록을 사용합니다. 실제 GDI 화면 캡처/SendInput/Windows 콘솔/아이폰 Safari 시험은 하지 않았습니다. 기존 14개 장비 시나리오는 계속 미실행입니다.
- 로그: artifacts/core-checks.log, ui-checks.log, remote-ui-checks.log. 세로 화면 배치 스크린샷: artifacts/ui/remote-portrait-fit.png (합성 화면).

## v0.1.0-preview.8 클릭 위치 입력

- Chromium 원격 UI 30개 검사 통과: 일반/전체 화면에서 버튼을 누르지 않은 이동은 입력 패킷을 보내지 않음, 클릭 좌표와 down/up 순서, 드래그 해제, 키보드 및 기존 제어권 보호 동작 확인.
- 기존 웹 UI 34개 및 .NET 핵심 검사 1,100개 통과. 핵심 검사 빌드의 기존 nullable 경고 CS8632 1건.
- 브라우저 검사는 모의 API·화면·입력 기록을 사용합니다. 실제 Windows SendInput 및 iPhone/iPad 장비 시험은 미실행입니다.

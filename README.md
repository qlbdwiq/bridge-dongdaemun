# StageControl

Windows 10/11 x64 행사 안내·실제 프로그램 전환·LAN 원격 콘솔 제어 프로그램입니다. **v0.1.0-preview.11 — 현장 투입 전 Windows 및 실장비 검증이 필요한 미리보기입니다.**

## 실행

배포 ZIP 전체를 같은 폴더에 풀고 `StageControl.exe`를 실행하세요. .NET 런타임은 포함되어 있습니다. EXE 파일 하나만 복사하면 실행되지 않습니다.

1. 행사장 디스플레이를 선택하고 안내 화면을 표시합니다.
2. 실행 중인 창을 선택해 실제 프로그램을 송출합니다. 영상 대체가 아닌 실제 창 이동입니다.
3. 관리자 암호를 설정합니다. 원격 화면 공유와 원격 입력은 각각 명시적으로 켭니다.
4. 앱에 표시된 HTTPS 주소/QR로 접속합니다. 먼저 서버 인증서를 안전하게 설치해야 합니다.

[사용 설명서](docs/USER-GUIDE.ko.md) · [검증 결과](docs/TEST-RESULTS.md) · [제한 사항](docs/LIMITATIONS.md) · [라이선스 고지](THIRD-PARTY-NOTICES.md)

## 구현 범위

- WPF 전체 화면 안내, 텍스트/색상/폰트/정렬/이미지/로고/배경/현재 시각(표시 선택 가능)/카운트다운, JSON 프리셋
- 실제 Windows 창 열거·이동·복귀·최소화·최대화·정상 종료 요청, 등록 EXE 실행
- 내장 ASP.NET Core HTTPS, 모바일 웹 제어판, QR, 관리자/보기 전용 인증, 시도 제한, 세션 만료, 감사 로그
- GDI 콘솔 화면 JPEG 캡처 → 양방향 WSS, 세로/가로 창 맞춤 및 레터박스, 창·전체 화면 크기에 따라 전송 해상도 자동 조정
- 전체 화면 안의 제어권/입력 중지/키보드/단축키 도구, 클릭 위치로 이동·클릭 및 누른 상태의 드래그, PC 커서 위치·일반 모양 동기화
- SendInput 클릭/휠/드래그·실시간 키 입력·브라우저 한글 IME 조합 완료 시 유니코드 전송
- 한 기기 제어권, 활성 원격 탭의 연결 확인으로 제어권 유지, 끊김/포커스 이탈 시 키·마우스 해제, 로컬 긴급 중지

WebRTC/H.264, 하드웨어 캡처, 30FPS 보장, 파일 전송과 클립보드 동기화는 구현하지 않았습니다. AnyDesk 수준의 성능/호환성으로 소개하지 않습니다. Windows 보안 데스크톱과 다른 권한 프로세스의 입력 제약을 우회하지 않습니다.

## 빌드

.NET 10 SDK와 Windows x64 대상 팩이 필요합니다. `global.json`은 10.0.100 이상 최신 feature band를 허용합니다.

```powershell
./scripts/publish.ps1
```

Linux에서 크로스 빌드도 가능합니다. WPF는 Linux에서 실행할 수 없습니다.

```sh
dotnet run --project tests -c Release
dotnet publish StageControl -c Release -r win-x64 --self-contained true -o artifacts/StageControl-win-x64
```

`.github/workflows/release.yml`은 `v*` 태그 push 시 Windows에서 검사/빌드하고 GitHub 미리보기 Release를 게시합니다. 원격 게시는 실제 workflow 성공 여부를 확인해야 합니다.

## UI 개발 검증

```sh
python -m pip install playwright
python -m playwright install chromium
python tests/ui-smoke.py
python tests/remote-ui.py
```

테스트용 API/화면 데이터를 이용해 반응형 레이아웃, 탭 이동, 버튼 연결, 문구 저장과 권한별 UI를 검사합니다. 실제 Windows 캡처/입력은 검사하지 않습니다. 스크린샷과 기록은 `artifacts/ui`에 생성됩니다. 시스템 Chromium이 없으면 Playwright가 설치한 브라우저를 사용합니다.

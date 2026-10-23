# StageControl v0.1.0-preview.6

관리자 암호 길이 제한을 제거했습니다.

- 설정 화면의 관리자 암호 저장 시 12자 최소 길이 검사를 없앰. 원하는 길이의 암호를 바로 저장
- README와 사용 설명서의 12자 이상 문구 삭제
- 암호 저장 방식은 그대로 유지 (PBKDF2-SHA256 210,000회·무작위 salt), 짧은 암호 저장·검증 회귀 검사 추가

브라우저 검사는 모의 API와 합성 이미지/입력 대상을 사용합니다. 실제 Windows 캡처·SendInput·터치·아이폰 Safari 시험은 미실행입니다. 브라우저나 운영체제가 예약한 단축키는 제한될 수 있으며 화면 버튼을 사용하세요. WebRTC/H.264/1080p 30FPS는 제공하지 않습니다.

Windows x64 self-contained ZIP 전체를 풀고 StageControl.exe를 실행하세요. 기존 프로그램을 종료한 뒤 업데이트하고 웹 제어판도 새로고침하세요. 미리보기이며 현장 투입 전에 docs/TEST-RESULTS.md 및 docs/LIMITATIONS.md의 장비 검증이 필요합니다. 실행 파일은 서명되지 않았습니다.

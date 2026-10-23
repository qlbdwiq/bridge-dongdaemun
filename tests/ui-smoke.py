"""Browser UI checks with a simulated API. Does not validate Windows capture or input.
Run: python3 tests/ui-smoke.py (requires Playwright and Chromium).
"""
from pathlib import Path
from functools import partial
from http.server import ThreadingHTTPServer, SimpleHTTPRequestHandler
from threading import Thread
import base64
import copy
import json
import os
import shutil
from playwright.sync_api import sync_playwright, expect

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / 'artifacts' / 'ui'
OUTPUT.mkdir(parents=True, exist_ok=True)
FIXTURE = {
    'scene': {'name': '행사 시작 전', 'title': '동대문 브릿지에 오신 것을\n환영합니다',
              'body': '행사가 곧 시작됩니다.\n편안한 마음으로 잠시만 기다려 주세요.', 'background': '#101827', 'foreground': '#ffffff',
              'fontSize': 64, 'fontFamily': 'Malgun Gothic', 'alignment': 'Center', 'imagePath': '', 'logoPath': '',
              'backgroundPath': '', 'status': '행사 시작 전', 'countdownEnd': None},
    'presets': [], 'mode': '안내', 'input': True, 'control': True, 'sessionCount': 2, 'display': 'DISPLAY2',
    'monitors': [{'id': 'DISPLAY1', 'x': 0, 'y': 0, 'width': 1920, 'height': 1080, 'primary': True},
                 {'id': 'DISPLAY2', 'x': 1920, 'y': 0, 'width': 3840, 'height': 2160, 'primary': False}],
    'windows': [{'handle': 123, 'title': '행사 발표 자료 - PowerPoint', 'process': 'POWERPNT'}],
    'programs': ['행사 브라우저']
}
FIXTURE['presets'] = [copy.deepcopy(FIXTURE['scene'])]

class Handler(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass

server = ThreadingHTTPServer(('127.0.0.1', 0), partial(Handler, directory=ROOT / 'StageControl' / 'wwwroot'))
Thread(target=server.serve_forever, daemon=True).start()
url = f'http://127.0.0.1:{server.server_port}'
passed = []

def check(condition, name):
    if not condition:
        raise AssertionError(name)
    passed.append(name)
    print('PASS', name)

def create_page(browser, control=True, width=1440, height=1060):
    page = browser.new_page(viewport={'width': width, 'height': height}, device_scale_factor=1)
    data = copy.deepcopy(FIXTURE)
    data['control'] = control
    calls, errors = [], []
    page.on('pageerror', lambda error: errors.append(str(error)))
    def api(route):
        path = route.request.url.split('/api/')[1]
        body = route.request.post_data_json if route.request.method == 'POST' else None
        calls.append((path, body))
        if path == 'login' and body['password'] == 'wrong':
            route.fulfill(status=401, json={})
            return
        if path == 'action':
            if body['action'] == 'hideGuide':
                data['mode'] = 'Windows'
            elif body['action'] == 'guide':
                data['mode'] = '안내'
        elif path == 'scene':
            data['scene'] = body
        route.fulfill(json=data if path == 'state' else {})
    page.route('**/api/**', api)
    def stream(socket):
        # A synthetic 1x1 PNG verifies UI state only, never a Windows screen capture.
        socket.send(base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aV1sAAAAASUVORK5CYII='))
    page.route_web_socket('**/stream?*', stream)
    page.goto(url)
    return page, data, calls, errors

def login(page):
    page.locator('#password').fill('ui-fixture-password')
    page.locator('#password').press('Enter')
    expect(page.locator('#app')).to_be_visible()

try:
    with sync_playwright() as playwright:
        browser_options = {'args': ['--no-sandbox']}
        chromium = os.environ.get('CHROMIUM_PATH') or shutil.which('chromium') or shutil.which('chromium-browser')
        if chromium:
            browser_options['executable_path'] = chromium
        browser = playwright.chromium.launch(**browser_options)
        page, data, calls, errors = create_page(browser)
        page.screenshot(path=str(OUTPUT / 'login-desktop.png'), full_page=True)
        page.locator('#password').fill('wrong')
        page.locator('#signin').click()
        expect(page.locator('#error')).to_contain_text('암호 또는 페어링 코드')
        check(True, 'login error is readable and retry remains available')
        login(page)
        expect(page.locator('#sceneMode')).to_have_text('안내 화면')
        page.screenshot(path=str(OUTPUT / 'dashboard-desktop.png'), full_page=True)
        page.locator('#hideGuide').click()
        expect(page.locator('#sceneMode')).to_have_text('Windows 화면')
        check(any(path == 'action' and body['action'] == 'hideGuide' for path, body in calls), 'guide off button sends the real action contract')
        page.locator('#guide').click()
        expect(page.locator('#sceneMode')).to_have_text('안내 화면')
        page.get_by_role('tab', name='안내 편집').click()
        page.locator('#title').fill('수정한 행사 안내')
        expect(page.locator('#saveStatus')).to_have_text('저장 완료')
        check(data['scene']['title'] == '수정한 행사 안내', 'editing saves Korean text through the scene API contract')
        page.get_by_role('tab', name='원격 데스크톱').click()
        expect(page.locator('#take')).to_be_disabled()
        page.locator('#watch').click()
        expect(page.locator('#streamStatus')).to_have_text('화면 수신 중')
        page.locator('#take').click()
        expect(page.locator('#controlStatus')).to_contain_text('제어 중')
        page.locator('#screenbox').focus()
        page.locator('#text').click()
        expect(page.locator('#controlStatus')).to_contain_text('제어 중')
        page.locator('#text').fill('한글 입력 테스트')
        page.locator('#sendText').click()
        expect(page.locator('#text')).to_have_value('')
        check(any(path == 'input' and body.get('text') == '한글 입력 테스트' for path, body in calls), 'remote text controls remain usable after screen focus')
        page.get_by_role('tab', name='대시보드').click()
        page.get_by_role('tab', name='원격 데스크톱').click()
        expect(page.locator('#controlStatus')).to_contain_text('입력 잠김')
        check(True, 'leaving remote tab releases input control')
        page.locator('#stopWatch').click()
        expect(page.locator('#screenPlaceholder')).to_be_visible()
        check(True, 'stopping a stream restores the empty state')
        for width in [320, 375, 390, 600, 768, 1440]:
            page.set_viewport_size({'width': width, 'height': 900})
            for name in ['대시보드', '안내 편집', '원격 데스크톱', '설정']:
                page.get_by_role('tab', name=name).click()
                check(page.evaluate('document.documentElement.scrollWidth <= window.innerWidth'), f'no horizontal overflow at {width}px / {name}')
        page.set_viewport_size({'width': 390, 'height': 844})
        page.get_by_role('tab', name='대시보드').click()
        page.locator('#feedback').evaluate("element => element.textContent = ''")
        page.screenshot(path=str(OUTPUT / 'dashboard-mobile.png'))
        page.get_by_role('tab', name='원격 데스크톱').click()
        page.screenshot(path=str(OUTPUT / 'remote-mobile.png'))
        page.get_by_role('tab', name='대시보드').click()
        page.get_by_role('tab', name='대시보드').focus()
        page.keyboard.press('ArrowRight')
        expect(page.get_by_role('tab', name='안내 편집')).to_have_attribute('aria-selected', 'true')
        check(True, 'keyboard tab navigation updates selection and panel')
        check(not errors, 'administrator UI has no JavaScript runtime errors')
        page.close()
        viewer, _, viewer_calls, viewer_errors = create_page(browser, control=False, width=390, height=844)
        login(viewer)
        expect(viewer.locator('#permissionNotice')).to_be_visible()
        expect(viewer.locator('#hideGuide')).to_be_disabled()
        viewer.get_by_role('tab', name='안내 편집').click()
        expect(viewer.locator('#title')).to_be_disabled()
        viewer.get_by_role('tab', name='원격 데스크톱').click()
        expect(viewer.locator('#watch')).to_be_enabled()
        expect(viewer.locator('#take')).to_be_disabled()
        check(True, 'view-only UI allows viewing and blocks editing and input controls')
        check(not viewer_errors, 'view-only UI has no JavaScript runtime errors')
        viewer.close()
        browser.close()
    print(f'{len(passed)} UI checks passed. API and stream are simulated; native Windows behavior untested.')
finally:
    server.shutdown()

"""Browser UI checks with a simulated API. Does not validate Windows capture or input.
Run: python3 tests/ui-smoke.py (requires Playwright and Chromium).
"""
from pathlib import Path
from functools import partial
from http.server import ThreadingHTTPServer, SimpleHTTPRequestHandler
from threading import Thread
import struct
import zlib
from urllib.parse import urlparse, parse_qs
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
              'backgroundPath': '', 'status': '행사 시작 전', 'showClock': True, 'countdownEnd': None},
    'presets': [], 'mode': '안내', 'input': True, 'control': True, 'sessionCount': 2, 'display': 'DISPLAY2', 'programDisplay': 'DISPLAY1',
    'monitors': [{'id': 'DISPLAY1', 'x': 0, 'y': 0, 'width': 1920, 'height': 1080, 'primary': True},
                 {'id': 'DISPLAY2', 'x': 1920, 'y': 0, 'width': 3840, 'height': 2160, 'primary': False}],
    'windows': [{'handle': 123, 'title': '행사 발표 자료 - PowerPoint', 'process': 'POWERPNT'}],
    'programs': ['행사 브라우저']
}
FIXTURE['presets'] = [copy.deepcopy(FIXTURE['scene'])]

def png(width,height):
    # Valid synthetic RGB image; no real Windows screen is involved.
    def chunk(kind,payload):
        return struct.pack('!I',len(payload))+kind+payload+struct.pack('!I',zlib.crc32(kind+payload)&0xffffffff)
    rows = b''.join(b'\0' + bytes((20 + y*30//height,45,62))*width for y in range(height))
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR',struct.pack('!2I5B',width,height,8,2,0,0,0)) + chunk(b'IDAT',zlib.compress(rows)) + chunk(b'IEND',b'')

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
    page.remote_streams = []
    def stream(socket):
        query = parse_qs(urlparse(socket.url).query)
        monitor_id = query.get('monitor', ['all'])[0]
        selected = [item for item in data['monitors'] if monitor_id == 'all' or item['id'] == monitor_id]
        source_width = max(item['x'] + item['width'] for item in selected) - min(item['x'] for item in selected)
        source_height = max(item['y'] + item['height'] for item in selected) - min(item['y'] for item in selected)
        channel = {'socket': socket, 'seq': 0, 'cursor': {'x': .3, 'y': .4, 'visible': True, 'shape': 'default'}, 'sizes': []}
        def send_frame(width=1280, height=720, image=True, cursor=None, seq=None):
            scale = min(1, width/source_width, height/source_height)
            frame_width, frame_height = max(1,int(source_width*scale)), max(1,int(source_height*scale))
            if cursor is not None: channel['cursor'] = cursor
            metadata = {'type':'frame', 'sourceWidth':source_width, 'sourceHeight':source_height,
                        'width':frame_width, 'height':frame_height, 'cursor':channel['cursor'],
                        'seq':channel['seq'] if seq is None else seq}
            socket.send(json.dumps(metadata))
            if image: socket.send(png(frame_width,frame_height))
        channel['send_frame'] = send_frame
        page.remote_streams.append(channel)
        def receive(message):
            packet = json.loads(message)
            calls.append(('wire',packet))
            if packet['type'] == 'viewport':
                channel['sizes'].append((packet['width'],packet['height']))
                send_frame(packet['width'],packet['height'])
            elif packet['type'] == 'input':
                body = packet['input']
                calls.append(('input',body))
                status = 200 if data['control'] and data['input'] else 423
                if status == 200:
                    channel['seq'] = packet['seq']
                    if body['kind'] == 'mouse':
                        channel['cursor'].update(x=body['x'],y=body['y'],visible=True)
                if packet.get('ack') or status != 200:
                    socket.send(json.dumps({'type':'inputAck','seq':packet['seq'],'status':status}))
            elif packet['type'] == 'keepalive':
                socket.send(json.dumps({'type':'lease','control':data['control'] and data['input']}))
        socket.on_message(receive)
        send_frame(int(query.get('width',['1280'])[0]),int(query.get('height',['720'])[0]))
    page.route_web_socket('**/stream?*', stream)
    page.goto(url)
    return page, data, calls, errors

def login(page):
    page.locator('#password').fill('ui-fixture-password')
    page.locator('#password').press('Enter')
    expect(page.locator('#app')).to_be_visible()



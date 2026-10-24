"""Remote viewport/input protocol browser checks. API/capture/input are simulated."""
from ui_harness import *


def start_remote(page, data):
    data['monitors'][1].update(width=1080, height=1920)
    login(page)
    page.get_by_role('tab', name='원격 데스크톱').click()
    page.locator('#monitors').select_option('DISPLAY2')
    page.locator('#watch').click()
    expect(page.locator('#streamStatus')).to_have_text('화면 수신 중')


def contained(page):
    return page.evaluate('''() => {
        const box=document.getElementById('screenbox').getBoundingClientRect();
        const image=document.getElementById('screen').getBoundingClientRect();
        return image.width>0 && image.height>0 && image.width<=box.width+1 && image.height<=box.height+1
           && image.left>=box.left-1 && image.right<=box.right+1 && image.top>=box.top-1 && image.bottom<=box.bottom+1;
    }''')


def packets(calls, kind=None):
    return [body for path, body in calls if path == 'input' and (kind is None or body['kind'] == kind)]


try:
    with sync_playwright() as playwright:
        options = {'args': ['--no-sandbox']}
        chromium = os.environ.get('CHROMIUM_PATH') or shutil.which('chromium') or shutil.which('chromium-browser')
        if chromium: options['executable_path'] = chromium
        browser = playwright.chromium.launch(**options)
        page, data, calls, errors = create_page(browser, width=1440, height=1000)
        start_remote(page, data)
        page.wait_for_function('document.getElementById("screen").naturalWidth > 0')
        check(contained(page), 'portrait capture is entirely contained in normal viewport')
        image = page.locator('#screen').bounding_box()
        box = page.locator('#screenbox').bounding_box()
        check(abs(image['width']/image['height'] - 1080/1920) < .005, 'portrait aspect ratio is preserved')
        check(image['width'] < box['width']*.6, 'portrait capture has side letterboxing')
        page.screenshot(path=str(OUTPUT/'remote-portrait-fit.png'))
        page.locator('#take').click()
        expect(page.locator('#controlStatus')).to_contain_text('제어 중')
        before = len(packets(calls,'mouse'))
        page.mouse.move(image['x']+image['width']*.25, image['y']+image['height']*.75)
        page.wait_for_timeout(80)
        check(len(packets(calls,'mouse')) == before, 'hover without a pressed button sends no remote input')
        before = len(packets(calls,'mouse'))
        page.mouse.click(box['x']+8, box['y']+box['height']*.5)
        page.wait_for_timeout(50)
        check(not any(item['action']=='down' for item in packets(calls,'mouse')[before:]), 'clicking a letterbox does not inject a mouse click')
        page.mouse.click(image['x']+image['width']*.5,image['y']+image['height']*.5)
        page.wait_for_timeout(50)
        clicks=[item for item in packets(calls,'mouse') if item['action']=='down']
        check(abs(clicks[-1]['x']-.5)<.02 and abs(clicks[-1]['y']-.5)<.02, 'fitted-image center click maps to native monitor center')
        page.mouse.move(image['x']+image['width']*.5,image['y']+image['height']*.5)
        page.mouse.down()
        page.mouse.move(box['x']+box['width']-3,box['y']+box['height']*.5,steps=3)
        page.mouse.up()
        page.wait_for_timeout(50)
        check(packets(calls,'mouse')[-1]['action']=='up' and packets(calls,'mouse')[-1]['x']==1, 'drag outside the image clamps and sends button release')
        page.locator('#remoteKeyboard').focus()
        page.keyboard.type('ab')
        page.wait_for_timeout(50)
        check(''.join(item['text'] for item in packets(calls,'text')).endswith('ab'), 'desktop text is sent immediately over WebSocket')
        page.keyboard.down('Control'); page.keyboard.press('c'); page.keyboard.up('Control')
        page.wait_for_timeout(50)
        keys=packets(calls,'key')
        check([(item['key'],item['down']) for item in keys[-4:]]==[(17,True),(67,True),(67,False),(17,False)], 'Ctrl+C virtual keys are ordered without sequential HTTP requests')
        before=len(packets(calls,'text'))
        page.locator('#remoteKeyboard').evaluate('''element=>{
            element.dispatchEvent(new CompositionEvent('compositionstart',{bubbles:true}));
            element.value='ㅎ';element.dispatchEvent(new InputEvent('input',{bubbles:true,data:'ㅎ',isComposing:true,inputType:'insertCompositionText'}));
            element.value='한';element.dispatchEvent(new CompositionEvent('compositionend',{bubbles:true,data:'한'}));
            element.dispatchEvent(new InputEvent('input',{bubbles:true,data:'한',inputType:'insertFromComposition'}));
        }''')
        page.wait_for_timeout(50)
        check([item['text'] for item in packets(calls,'text')[before:]]==['한'], 'Korean composition commits exactly once and sends no partial syllable')
        page.locator('#fullscreen').click()
        page.wait_for_function('document.fullscreenElement===document.getElementById("screenbox") || document.getElementById("screenbox").classList.contains("expanded")')
        expect(page.locator('#fullscreenStatus')).to_contain_text('제어 중')
        check(contained(page), 'portrait capture fits browser fullscreen without vertical overflow')
        full_image = page.locator('#screen').bounding_box()
        before = len(packets(calls,'mouse'))
        page.mouse.move(full_image['x']+full_image['width']*.3,full_image['y']+full_image['height']*.4)
        page.wait_for_timeout(80)
        check(len(packets(calls,'mouse')) == before, 'fullscreen hover sends no remote input')
        expect(page.locator('#remoteCursor')).to_be_visible()
        cursor_left=page.locator('#remoteCursor').evaluate('element=>parseFloat(element.style.left)')
        cursor_top=page.locator('#remoteCursor').evaluate('element=>parseFloat(element.style.top)')
        layer_size=page.locator('#cursorLayer').evaluate('element=>[element.clientWidth,element.clientHeight]')
        check(abs(cursor_left/layer_size[0]-.3)<.02 and abs(cursor_top/layer_size[1]-.4)<.02, 'fullscreen hover shows the local pointer at the mouse position')
        check(page.evaluate("document.getElementById('screenbox').classList.contains('remote-cursor-visible')"), 'native cursor is hidden only while the remote marker is visible')
        page.mouse.click(full_image['x']+full_image['width']*.3,full_image['y']+full_image['height']*.4)
        page.wait_for_timeout(50)
        clicked = packets(calls,'mouse')[before:]
        check([item['action'] for item in clicked] == ['down','up'] and all(abs(item['x']-.3)<.02 and abs(item['y']-.4)<.02 for item in clicked), 'fullscreen click sends only down/up at the selected monitor coordinates')
        page.locator('#fullscreenShortcut').click()
        page.wait_for_timeout(50)
        check([(item['key'],item['down']) for item in packets(calls,'key')[-4:]]==[(18,True),(9,True),(9,False),(18,False)], 'fullscreen Alt+Tab button sends the shortcut to Windows')
        page.locator('#remoteKeyboard').focus(); page.keyboard.press('ArrowLeft')
        page.wait_for_timeout(50)
        check([(item['key'],item['down']) for item in packets(calls,'key')[-2:]]==[(37,True),(37,False)], 'physical arrow key works in fullscreen')
        page.locator('#fullscreenStart').click();page.wait_for_timeout(30)
        check([(item['key'],item['down']) for item in packets(calls,'key')[-2:]]==[(91,True),(91,False)], 'fullscreen start-menu button sends Windows key without a browser shortcut')
        page.locator('#fullscreenEscape').click();page.wait_for_timeout(30)
        check([(item['key'],item['down']) for item in packets(calls,'key')[-2:]]==[(27,True),(27,False)], 'fullscreen Esc button reaches Windows without exiting the browser')
        page.locator('#exitFullscreen').click()
        expect(page.locator('#controlStatus')).to_contain_text('입력 잠김')
        check(not page.evaluate('!!document.fullscreenElement'), 'leaving fullscreen releases input control')
        page.locator('#take').click()
        expect(page.locator('#controlStatus')).to_contain_text('제어 중')
        # Chromium briefly suppresses clicks after leaving fullscreen.
        page.wait_for_timeout(1200)
        channel=page.remote_streams[-1]
        page.locator('#remoteKeyboard').focus()
        image=page.locator('#screen').bounding_box()
        page.mouse.click(image['x']+image['width']*.7,image['y']+image['height']*.6)
        page.wait_for_timeout(50)
        latest_sequence=channel['seq']
        channel['send_frame'](image=False,cursor={'x':.1,'y':.1,'visible':True,'shape':'default'},seq=0)
        page.wait_for_timeout(50)
        cursor_left=page.locator('#remoteCursor').evaluate('element=>parseFloat(element.style.left)')
        layer_width=page.locator('#cursorLayer').evaluate('element=>element.clientWidth')
        check(cursor_left > layer_width*.5, 'stale server cursor positions cannot jump over a newer local pointer update')
        channel['send_frame'](image=False,cursor={'x':.2,'y':.3,'visible':True,'shape':'text'},seq=latest_sequence)
        expect(page.locator('#remoteCursor')).to_have_attribute('data-shape','text')
        page.wait_for_timeout(50)
        cursor_left=page.locator('#remoteCursor').evaluate('element=>parseFloat(element.style.left)')
        check(abs(cursor_left/layer_width-.2)<.02, 'acknowledged PC cursor position and shape synchronize back to viewer')
        count=len(channel['sizes'])
        page.set_viewport_size({'width':1100,'height':760})
        page.wait_for_timeout(350)
        check(len(channel['sizes'])>count and contained(page), 'window resize renegotiates stream size without reconnecting')
        page.locator('#quality').select_option('800')
        page.wait_for_timeout(200)
        check(channel['sizes'][-1][0]<=800 and channel['sizes'][-1][1]<=800, 'quality cap changes in place while keeping the live connection')
        page.evaluate('window.dispatchEvent(new Event("blur"))')
        expect(page.locator('#controlStatus')).to_contain_text('입력 잠김')
        check(any(path=='wire' and body['type']=='release' for path,body in calls), 'window focus loss releases remote keys and buttons')
        page.locator('#screenbox').evaluate('element=>{element.requestFullscreen=undefined;element.webkitRequestFullscreen=undefined}')
        page.locator('#fullscreen').click()
        expect(page.locator('#screenbox')).to_have_class(__import__('re').compile('expanded'))
        expect(page.locator('#fullscreenStatus')).to_contain_text('제어 중')
        check(contained(page), 'fullscreen fallback also fits portrait screen and acquires allowed control')
        page.locator('#fullscreenPause').click()
        expect(page.locator('#fullscreenStatus')).not_to_contain_text('제어 중')
        check(True,'input can be paused from inside fullscreen')
        page.locator('#exitFullscreen').click()
        page.locator('#take').click()
        page.locator('#text').fill('전송되지 않은 문구 보존')
        page.evaluate('Object.defineProperty(ws,"bufferedAmount",{value:300000,configurable:true})')
        page.locator('#sendText').click()
        expect(page.locator('#text')).to_have_value('전송되지 않은 문구 보존')
        expect(page.locator('#controlStatus')).to_contain_text('입력 잠김')
        check(True, 'congested transport pauses input and preserves unsent text')
        check(not errors, 'remote session has no JavaScript runtime errors')
        check(not any(path=='action' for path,_ in calls), 'view, resize, fullscreen and input release never switch the event scene')
        page.close()

        viewer, viewer_data, viewer_calls, viewer_errors=create_page(browser,control=False,width=390,height=844)
        start_remote(viewer,viewer_data)
        viewer.locator('#screenbox').evaluate('element=>{element.requestFullscreen=undefined;element.webkitRequestFullscreen=undefined}')
        viewer.locator('#fullscreen').click()
        expect(viewer.locator('#fullscreenStatus')).to_have_text('보기 전용 접속')
        expect(viewer.locator('#fullscreenKeyboard')).to_be_disabled()
        check(contained(viewer) and not any(path=='control' for path,_ in viewer_calls),'view-only mobile fullscreen never acquires input privileges')
        viewer.locator('#exitFullscreen').click();viewer.close()

        denied, denied_data, denied_calls, denied_errors=create_page(browser,width=1440,height=900)
        denied_data['input']=False
        start_remote(denied,denied_data)
        denied.locator('#fullscreen').click()
        expect(denied.locator('#fullscreenStatus')).to_contain_text('입력 허용 필요')
        check(not any(path=='control' for path,_ in denied_calls),'fullscreen never enables remote input that is disabled on the PC')
        denied.locator('#exitFullscreen').click();denied.close()
        browser.close()
    print(f'{len(passed)} remote UI checks passed. API, capture and native input are simulated.')
finally:
    server.shutdown()
    server.server_close()

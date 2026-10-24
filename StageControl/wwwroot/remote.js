"use strict";

let frameInfo = null,
  wireSequence = 0,
  lastPointerSequence = 0;
let moveFrame = 0,
  pendingMove = null,
  resizeTimer,
  heartbeat;
let lastViewport = "",
  controlGeneration = 0,
  immersive = false;
let pointer = null,
  pressTimer,
  longPress = false,
  composing = false,
  justCommitted = "";
const pendingAcks = new Map(),
  pressedKeys = new Set();
const shapes = new Set([
  "default",
  "text",
  "pointer",
  "crosshair",
  "wait",
  "progress",
  "move",
  "not-allowed",
  "ew-resize",
  "ns-resize",
  "nwse-resize",
  "nesw-resize",
]);

function remoteError(error) {
  const message = error instanceof Error ? error.message : String(error);
  $("error").textContent = message;
  $("fullscreenNotice").textContent = message;
}
function isImmersive() {
  return (
    document.fullscreenElement === $("screenbox") ||
    document.webkitFullscreenElement === $("screenbox") ||
    $("screenbox").classList.contains("expanded")
  );
}
function wire(message) {
  if (!ws || ws.readyState !== WebSocket.OPEN) return false;
  try {
    ws.send(JSON.stringify(message));
    return true;
  } catch {
    return false;
  }
}
function remoteUpdateUI() {
  if (!state) return;
  const canTake =
    state.control &&
    state.input &&
    hasFrame &&
    ws?.readyState === WebSocket.OPEN &&
    !controlled;
  $("take").disabled = !canTake || !!$("take").dataset.busy;
  $("fullscreenTake").disabled = !canTake;
  $("fullscreenPause").disabled = !controlled;
  $("fullscreenKeyboard").disabled = !controlled;
  $("fullscreenShortcut").disabled = !controlled;
  $("fullscreenStart").disabled = !controlled;
  $("fullscreenEscape").disabled = !controlled;
  $("remoteKeyboard").disabled = !controlled;
  $("fullscreenToolbar").hidden = !isImmersive();
  $("fullscreenStatus").textContent = controlled
    ? "제어 중 · 마우스 / 키보드 실시간 입력"
    : state.input && state.control
      ? "보기 모드 · 제어권을 획득하세요"
      : "보기 모드 · PC에서 입력 허용 필요";
  if (!state.control) $("fullscreenStatus").textContent = "보기 전용 접속";
  $("screenbox").classList.toggle("is-controlling", controlled);
  if (state.control) $("fullscreen").textContent = "전체 화면 · 직접 조작";
}
function setControlled(value) {
  controlled = value;
  clearInterval(heartbeat);
  clearTimeout(controlTimer);
  if (!value) {
    pressedKeys.clear();
    composing = false;
    justCommitted = "";
    $("remoteKeyboard").value = "";
    cancelAnimationFrame(moveFrame);
    moveFrame = 0;
    pendingMove = null;
    clearTimeout(pressTimer);
    pointer = null;
    navigator.keyboard?.unlock?.();
  } else {
    heartbeat = setInterval(() => {
      if (
        controlled &&
        !document.hidden &&
        document.hasFocus() &&
        !$("remote").hidden
      )
        wire({ type: "keepalive" });
      else releaseInput();
    }, 4000);
  }
  syncControls();
}
function releaseInput() {
  controlGeneration++;
  setControlled(false);
  wire({ type: "release" });
  // An independent release also works if the stream is congested or closing.
  api("release", {}).catch(() => {});
}
async function acquireControl() {
  const generation = ++controlGeneration;
  try {
    await api("control", {});
    if (generation !== controlGeneration || !hasFrame || document.hidden) {
      api("release", {}).catch(() => {});
      return false;
    }
    setControlled(true);
    $("fullscreenNotice").textContent = "";
    if (isImmersive()) lockKeyboard();
    focusRemoteInput();
    return true;
  } catch (error) {
    remoteError(error);
    throw error;
  }
}
function focusRemoteInput() {
  if (!controlled) {
    $("screenbox").focus({ preventScroll: true });
    return;
  }
  const target = matchMedia("(pointer:fine)").matches
    ? $("remoteKeyboard")
    : $("screenbox");
  target.focus({ preventScroll: true });
}
async function lockKeyboard() {
  if (document.fullscreenElement && navigator.keyboard?.lock) {
    try {
      await navigator.keyboard.lock([
        "Tab",
        "AltLeft",
        "AltRight",
        "ControlLeft",
        "ControlRight",
        "MetaLeft",
        "MetaRight",
      ]);
    } catch {
      /* Browser/OS shortcuts can remain reserved. */
    }
  }
}

function fitScreen() {
  if (!hasFrame) return;
  const box = $("screenbox"),
    image = $("screen");
  const width = frameInfo?.sourceWidth || image.naturalWidth;
  const height = frameInfo?.sourceHeight || image.naturalHeight;
  if (!width || !height || !box.clientWidth || !box.clientHeight) return;
  const scale = Math.min(box.clientWidth / width, box.clientHeight / height);
  image.style.width = `${Math.max(1, width * scale)}px`;
  image.style.height = `${Math.max(1, height * scale)}px`;
  const layer = $("cursorLayer");
  layer.style.left = `${image.offsetLeft}px`;
  layer.style.top = `${image.offsetTop}px`;
  layer.style.width = `${image.clientWidth}px`;
  layer.style.height = `${image.clientHeight}px`;
  layer.hidden = false;
  positionCursor();
}
function updateViewport() {
  if ($("remote").hidden) return;
  const box = $("screenbox");
  if (isImmersive()) {
    box.style.setProperty(
      "--remote-height",
      `${window.visualViewport?.height || innerHeight}px`,
    );
  } else {
    const viewportHeight = window.visualViewport?.height || innerHeight;
    const top = box.getBoundingClientRect().top + scrollY;
    const controls = document.querySelector(".remote-actions").offsetHeight;
    const nav =
      innerWidth <= 800 ? document.querySelector(".sidebar").offsetHeight : 0;
    box.style.height = `${Math.max(180, Math.min(900, viewportHeight - top - controls - nav - 24))}px`;
  }
  fitScreen();
  clearTimeout(resizeTimer);
  resizeTimer = setTimeout(sendViewport, 140);
}
function viewportSize() {
  const box = $("screenbox"),
    density = Math.min(devicePixelRatio || 1, 2);
  const cap = $("quality").value === "auto" ? 2560 : Number($("quality").value);
  return {
    width: Math.max(160, Math.min(cap, Math.round(box.clientWidth * density))),
    height: Math.max(
      160,
      Math.min(cap, Math.round(box.clientHeight * density)),
    ),
  };
}
function sendViewport() {
  const size = viewportSize(),
    signature = `${size.width}x${size.height}`;
  if (signature !== lastViewport && wire({ type: "viewport", ...size }))
    lastViewport = signature;
}
new ResizeObserver(updateViewport).observe($("screenbox"));
window.addEventListener("resize", updateViewport);
window.visualViewport?.addEventListener("resize", updateViewport);

let cursor = { x: 0, y: 0, visible: false, shape: "default" };
let localPointerSequence = -1;
function positionCursor() {
  const marker = $("remoteCursor"),
    layer = $("cursorLayer");
  marker.hidden = !hasFrame || !cursor.visible;
  $("screenbox").classList.toggle(
    "remote-cursor-visible",
    hasFrame && cursor.visible,
  );
  marker.dataset.shape = shapes.has(cursor.shape) ? cursor.shape : "default";
  marker.style.left = `${cursor.x * Math.max(0, layer.clientWidth - 1)}px`;
  marker.style.top = `${cursor.y * Math.max(0, layer.clientHeight - 1)}px`;
}
function handleWireMessage(message) {
  if (message.type === "frame") {
    frameInfo = message;
    if (
      message.cursor &&
      (!controlled || (message.seq || 0) >= lastPointerSequence)
    ) {
      // The local pointer owns the marker position while it is over the
      // image, until a newer acknowledged input syncs the PC cursor back.
      // Hover still sends no input to the PC.
      cursor =
        controlled && (message.seq || 0) <= localPointerSequence
          ? { ...message.cursor, x: cursor.x, y: cursor.y, visible: true }
          : message.cursor;
      positionCursor();
    }
    $("streamResolution").textContent =
      `전송 ${message.width} × ${message.height} · 창에 맞춤 · 화면 비율 유지`;
    fitScreen();
  } else if (message.type === "inputAck") {
    const pending = pendingAcks.get(message.seq);
    if (pending) {
      clearTimeout(pending.timer);
      pendingAcks.delete(message.seq);
    }
    if (message.status !== 200) {
      const error = Error(
        message.status === 423
          ? "제어권이 해제되었거나 PC에서 입력을 중지했습니다."
          : "PC가 입력을 처리하지 못했습니다. 권한 또는 보안 화면을 확인하세요.",
      );
      pending?.reject(error);
      if (controlled) {
        releaseInput();
        remoteError(error);
      }
    } else pending?.resolve();
  } else if (message.type === "lease" && !message.control && controlled) {
    releaseInput();
    remoteError("제어권이 해제되었습니다. 다시 획득하세요.");
  }
}
function stop() {
  releaseInput();
  const previous = ws;
  ws = null;
  previous?.close();
  for (const pending of pendingAcks.values()) {
    clearTimeout(pending.timer);
    pending.reject(Error("원격 연결이 종료되었습니다."));
  }
  pendingAcks.clear();
  hasFrame = false;
  frameInfo = null;
  cursor.visible = false;
  wireSequence = 0;
  lastPointerSequence = 0;
  localPointerSequence = -1;
  lastViewport = "";
  if (objectUrl) {
    URL.revokeObjectURL(objectUrl);
    objectUrl = null;
  }
  $("screen").removeAttribute("src");
  $("screen").hidden = true;
  $("screenPlaceholder").hidden = false;
  $("cursorLayer").hidden = true;
  $("streamStatus").textContent = "화면 연결 안 됨";
  $("streamStatus").classList.add("idle");
  if (isImmersive()) exitImmersive();
  syncControls();
}
$("screen").onload = () => {
  if (!ws) return;
  hasFrame = true;
  $("screen").hidden = false;
  $("screenPlaceholder").hidden = true;
  $("streamStatus").textContent = "화면 수신 중";
  $("streamStatus").classList.remove("idle");
  fitScreen();
  syncControls();
};
$("watch").onclick = run(() => {
  stop();
  streamMonitor = $("monitors").value;
  updateViewport();
  const size = viewportSize();
  const socket = new WebSocket(
    `wss://${location.host}/stream?monitor=${encodeURIComponent(streamMonitor)}&width=${size.width}&height=${size.height}`,
  );
  ws = socket;
  socket.binaryType = "blob";
  $("streamStatus").textContent = "화면 연결 중…";
  socket.onopen = () => {
    if (ws === socket) {
      lastViewport = "";
      sendViewport();
      syncControls();
    }
  };
  socket.onmessage = (event) => {
    if (ws !== socket) return;
    if (typeof event.data === "string") {
      try {
        handleWireMessage(JSON.parse(event.data));
      } catch {
        remoteError("화면 상태 메시지를 처리하지 못했습니다.");
      }
      return;
    }
    const old = objectUrl;
    objectUrl = URL.createObjectURL(event.data);
    $("screen").src = objectUrl;
    if (old) URL.revokeObjectURL(old);
  };
  socket.onclose = () => {
    if (ws === socket) stop();
  };
  socket.onerror = () => {
    if (ws === socket)
      remoteError(
        "화면 연결에 실패했습니다. PC의 공유 상태와 인증서를 확인하세요.",
      );
  };
  syncControls();
});
$("stopWatch").onclick = stop;
$("take").onclick = run(async () => {
  if (await acquireControl()) notify("원격 제어권을 획득했습니다.");
});
$("release").onclick = run(() => {
  releaseInput();
  notify("원격 입력을 중지했습니다.");
});
$("monitors").onchange = stop;
$("quality").onchange = () => {
  lastViewport = "";
  sendViewport();
};

async function enterImmersive() {
  $("fullscreenNotice").textContent = "";
  const box = $("screenbox");
  try {
    if (box.requestFullscreen)
      await box.requestFullscreen({ navigationUI: "hide" });
    else if (box.webkitRequestFullscreen) box.webkitRequestFullscreen();
    else throw Error("fallback");
  } catch {
    box.classList.add("expanded");
    document.body.classList.add("remote-expanded");
  }
  immersive = true;
  remoteUpdateUI();
  updateViewport();
  if (state?.control && state.input && !controlled) {
    try {
      await acquireControl();
    } catch {
      /* Error remains visible inside fullscreen. */
    }
  }
  if (controlled) {
    lockKeyboard();
    focusRemoteInput();
  }
}
async function exitImmersive() {
  if (document.fullscreenElement) {
    try {
      await document.exitFullscreen();
    } catch {}
  } else if (document.webkitFullscreenElement)
    document.webkitExitFullscreen?.();
  $("screenbox").classList.remove("expanded");
  document.body.classList.remove("remote-expanded");
  immersive = false;
  releaseInput();
  remoteUpdateUI();
  updateViewport();
}
$("fullscreen").onclick = run(enterImmersive);
$("exitFullscreen").onclick = run(exitImmersive);
$("fullscreenTake").onclick = run(acquireControl);
$("fullscreenPause").onclick = releaseInput;
$("fullscreenKeyboard").onclick = () => {
  if (document.activeElement === $("remoteKeyboard"))
    $("screenbox").focus({ preventScroll: true });
  else $("remoteKeyboard").focus({ preventScroll: true });
};
function fullscreenChanged() {
  if (immersive && !isImmersive()) {
    immersive = false;
    releaseInput();
  }
  remoteUpdateUI();
  updateViewport();
}
document.addEventListener("fullscreenchange", fullscreenChanged);
document.addEventListener("webkitfullscreenchange", fullscreenChanged);

function input(data, acknowledge = false) {
  if (!controlled || !ws || ws.readyState !== WebSocket.OPEN)
    return acknowledge
      ? Promise.reject(Error("원격 입력 연결이 해제되었습니다."))
      : Promise.resolve();
  if (ws.bufferedAmount > 262144) {
    const error = Error(
      "입력 전송이 지연되어 제어를 중지했습니다. 네트워크를 확인하세요.",
    );
    releaseInput();
    remoteError(error);
    return acknowledge ? Promise.reject(error) : Promise.resolve();
  }
  const seq = ++wireSequence;
  if (data.kind === "mouse") {
    lastPointerSequence = seq;
    cursor = { ...cursor, x: data.x, y: data.y, visible: true };
    positionCursor();
  }
  let result = Promise.resolve();
  if (acknowledge)
    result = new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        pendingAcks.delete(seq);
        releaseInput();
        reject(Error("PC 입력 확인 시간이 초과되었습니다."));
      }, 5000);
      pendingAcks.set(seq, { resolve, reject, timer });
    });
  wire({ type: "input", seq, input: data, ack: acknowledge });
  return result;
}
function point(event, clamp = false) {
  const rect = $("screen").getBoundingClientRect();
  if (!rect.width || !rect.height) return null;
  const x = (event.clientX - rect.left) / rect.width,
    y = (event.clientY - rect.top) / rect.height;
  if (!clamp && (x < 0 || y < 0 || x > 1 || y > 1)) return null;
  return { x: Math.max(0, Math.min(1, x)), y: Math.max(0, Math.min(1, y)) };
}
function mouse(event, action, button = 0, wheel = 0, clamp = false) {
  const position = point(event, clamp);
  if (!position) return;
  return input({
    kind: "mouse",
    monitor: streamMonitor,
    ...position,
    action,
    button,
    wheel,
  });
}
function flushMove() {
  cancelAnimationFrame(moveFrame);
  moveFrame = 0;
  if (pendingMove && controlled && ws?.bufferedAmount < 65536)
    mouse(pendingMove, "move", 0, 0, !!pointer);
  pendingMove = null;
}
$("screen").onpointerdown = (event) => {
  if (!controlled || pointer) return;
  event.preventDefault();
  focusRemoteInput();
  flushMove();
  try {
    $("screen").setPointerCapture(event.pointerId);
  } catch {}
  pointer = {
    id: event.pointerId,
    x: event.clientX,
    y: event.clientY,
    event,
    down: false,
    button: event.button,
  };
  longPress = false;
  if (event.pointerType === "mouse") {
    pointer.down = true;
    mouse(event, "down", event.button);
  } else
    pressTimer = setTimeout(() => {
      if (!pointer) return;
      longPress = true;
      mouse(event, "down", 2);
      mouse(event, "up", 2);
    }, 600);
};
$("screen").onpointermove = (event) => {
  if (!controlled) return;
  if (pointer && event.pointerId !== pointer.id) return;
  const local = point(event);
  if (local) {
    cursor = { ...cursor, x: local.x, y: local.y, visible: true };
    localPointerSequence = lastPointerSequence;
    positionCursor();
  }
  if (
    pointer &&
    Math.hypot(event.clientX - pointer.x, event.clientY - pointer.y) > 8 &&
    !longPress &&
    !pointer.down
  ) {
    clearTimeout(pressTimer);
    pointer.down = true;
    mouse(pointer.event, "down");
  }
  // Hover must not move the shared Windows cursor; only an active drag sends moves.
  if (pointer?.down) {
    pendingMove = event;
    if (!moveFrame) moveFrame = requestAnimationFrame(flushMove);
  }
};
$("screen").onpointerup = (event) => {
  if (!pointer || event.pointerId !== pointer.id) return;
  clearTimeout(pressTimer);
  flushMove();
  if (pointer.down) mouse(event, "up", pointer.button, 0, true);
  else if (!longPress) {
    mouse(event, "down");
    mouse(event, "up");
  }
  pointer = null;
};
$("screen").onpointercancel = () => releaseInput();
$("screen").onpointerleave = () => {
  localPointerSequence = -1;
};
$("screen").oncontextmenu = (event) => event.preventDefault();
$("screen").addEventListener(
  "wheel",
  (event) => {
    if (!controlled) return;
    event.preventDefault();
    flushMove();
    const horizontal = Math.abs(event.deltaX) > Math.abs(event.deltaY);
    const delta = horizontal ? event.deltaX : -event.deltaY;
    mouse(event, horizontal ? "hwheel" : "wheel", 0, Math.sign(delta) * 120);
  },
  { passive: false },
);

const codeKeys = {
  Backspace: 8,
  Tab: 9,
  Enter: 13,
  NumpadEnter: 13,
  ShiftLeft: 16,
  ShiftRight: 16,
  ControlLeft: 17,
  ControlRight: 17,
  AltLeft: 18,
  AltRight: 18,
  Pause: 19,
  CapsLock: 20,
  Escape: 27,
  Space: 32,
  PageUp: 33,
  PageDown: 34,
  End: 35,
  Home: 36,
  ArrowLeft: 37,
  ArrowUp: 38,
  ArrowRight: 39,
  ArrowDown: 40,
  PrintScreen: 44,
  Insert: 45,
  Delete: 46,
  MetaLeft: 91,
  MetaRight: 92,
  ContextMenu: 93,
  NumLock: 144,
  ScrollLock: 145,
  Semicolon: 186,
  Equal: 187,
  Comma: 188,
  Minus: 189,
  Period: 190,
  Slash: 191,
  Backquote: 192,
  BracketLeft: 219,
  Backslash: 220,
  BracketRight: 221,
  Quote: 222,
  NumpadMultiply: 106,
  NumpadAdd: 107,
  NumpadSubtract: 109,
  NumpadDecimal: 110,
  NumpadDivide: 111,
};
for (let i = 0; i < 26; i++)
  codeKeys[`Key${String.fromCharCode(65 + i)}`] = 65 + i;
for (let i = 0; i < 10; i++) {
  codeKeys[`Digit${i}`] = 48 + i;
  codeKeys[`Numpad${i}`] = 96 + i;
}
for (let i = 1; i <= 12; i++) codeKeys[`F${i}`] = 111 + i;
const modifierCodes = new Set([
  "ControlLeft",
  "ControlRight",
  "AltLeft",
  "AltRight",
  "ShiftLeft",
  "ShiftRight",
  "MetaLeft",
  "MetaRight",
]);
const textCodes = new Set([
  "Space",
  ...Object.keys(codeKeys).filter((code) =>
    /^(Key[A-Z]|Digit[0-9]|Numpad[0-9])$/.test(code),
  ),
  "Semicolon",
  "Equal",
  "Comma",
  "Minus",
  "Period",
  "Slash",
  "Backquote",
  "BracketLeft",
  "BracketRight",
  "Backslash",
  "Quote",
]);
function keyboardTarget(target) {
  return (
    target === $("screenbox") ||
    target === $("remoteKeyboard") ||
    target === $("screen")
  );
}
document.addEventListener(
  "keydown",
  (event) => {
    if (
      !controlled ||
      !keyboardTarget(event.target) ||
      event.isComposing ||
      event.keyCode === 229
    )
      return;
    const key = codeKeys[event.code];
    if (event.code === "Escape" && isImmersive()) return; // Keep the browser's exit gesture available.
    if (
      key &&
      (modifierCodes.has(event.code) ||
        event.ctrlKey ||
        event.altKey ||
        event.metaKey ||
        !textCodes.has(event.code))
    ) {
      event.preventDefault();
      flushMove();
      pressedKeys.add(event.code);
      input({ kind: "key", key, down: true });
    } else if (event.target !== $("remoteKeyboard") && event.key.length === 1) {
      event.preventDefault();
      input({ kind: "text", text: event.key });
    }
  },
  true,
);
document.addEventListener(
  "keyup",
  (event) => {
    if (!pressedKeys.has(event.code)) return;
    event.preventDefault();
    pressedKeys.delete(event.code);
    if (controlled)
      input({ kind: "key", key: codeKeys[event.code], down: false });
  },
  true,
);
$("remoteKeyboard").addEventListener("compositionstart", () => {
  composing = true;
  justCommitted = "";
});
$("remoteKeyboard").addEventListener("compositionend", (event) => {
  composing = false;
  const text = event.data || "";
  justCommitted = text;
  $("remoteKeyboard").value = "";
  if (text && controlled) input({ kind: "text", text });
  setTimeout(() => {
    justCommitted = "";
  }, 0);
});
$("remoteKeyboard").addEventListener("input", (event) => {
  if (!controlled || composing || event.isComposing) return;
  const keyboard = $("remoteKeyboard"),
    text = keyboard.value;
  keyboard.value = "";
  if (
    justCommitted &&
    (event.data === justCommitted || text === justCommitted)
  ) {
    justCommitted = "";
    return;
  }
  if (text.length > 4096)
    remoteError("한 번에 입력하는 텍스트는 4,096자 이내로 나누어 주세요.");
  else if (text) input({ kind: "text", text });
});
$("sendText").onclick = run(async () => {
  if (!controlled) return;
  await input({ kind: "text", text: $("text").value }, true);
  $("text").value = "";
  notify("텍스트를 전송했습니다.");
});
const modifiers = [];
for (const [name, key] of [
  ["Ctrl", 17],
  ["Alt", 18],
  ["Shift", 16],
  ["Win", 91],
]) {
  const label = document.createElement("label"),
    box = document.createElement("input");
  box.type = "checkbox";
  label.append(box, name);
  $("modifiers").append(label);
  modifiers.push({ key, box });
}
const keys = [
  ["Enter", 13],
  ["Esc", 27],
  ["Tab", 9],
  ["Backspace", 8],
  ["Delete", 46],
  ["Space", 32],
  ["←", 37],
  ["↑", 38],
  ["→", 39],
  ["↓", 40],
  ["C", 67],
  ["V", 86],
  ["A", 65],
  ...Array.from({ length: 12 }, (_, index) => ["F" + (index + 1), 112 + index]),
];
for (const [label, key] of keys) {
  const button = document.createElement("button");
  button.textContent = label;
  button.onclick = run(async () => {
    for (const modifier of modifiers.filter((item) => item.box.checked))
      await input({ kind: "key", key: modifier.key, down: true });
    await input({ kind: "key", key, down: true });
    await input({ kind: "key", key, down: false });
    for (const modifier of modifiers
      .filter((item) => item.box.checked)
      .reverse())
      await input({ kind: "key", key: modifier.key, down: false });
  });
  $("keys").append(button);
}
$("fullscreenShortcut").onclick = () => {
  input({ kind: "key", key: 18, down: true });
  input({ kind: "key", key: 9, down: true });
  input({ kind: "key", key: 9, down: false });
  input({ kind: "key", key: 18, down: false });
  focusRemoteInput();
};
for (const [id, key] of [
  ["fullscreenStart", 91],
  ["fullscreenEscape", 27],
])
  $(id).onclick = () => {
    input({ kind: "key", key, down: true });
    input({ kind: "key", key, down: false });
    focusRemoteInput();
  };
document.addEventListener("focusin", (event) => {
  if (controlled && !$("remote").contains(event.target)) releaseInput();
});
window.addEventListener("blur", () => {
  if (controlled) releaseInput();
});
window.addEventListener("pagehide", () => {
  navigator.sendBeacon(
    "/api/release",
    new Blob(["{}"], { type: "application/json" }),
  );
  stop();
});
document.addEventListener("visibilitychange", () => {
  if (document.hidden) releaseInput();
});
$("logout").onclick = run(async () => {
  stop();
  clearInterval(pollTimer);
  await api("logout", {});
  location.reload();
});
$("streamStatus").classList.add("idle");

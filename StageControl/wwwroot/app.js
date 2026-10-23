"use strict";

const $ = (id) => document.getElementById(id);
let state,
  scene,
  ws,
  objectUrl,
  editTimer,
  pollTimer,
  feedbackTimer,
  controlTimer;
let signingIn = false,
  controlled = false,
  hasFrame = false,
  streamMonitor = "all",
  saveRevision = 0;
let inputQueue = Promise.resolve(),
  saveQueue = Promise.resolve();

async function api(path, data) {
  const response = await fetch("/api/" + path, {
    method: data === undefined ? "GET" : "POST",
    headers: { "Content-Type": "application/json" },
    body: data === undefined ? undefined : JSON.stringify(data),
  });
  if (!response.ok) {
    const errors = {
      401:
        path === "login"
          ? "암호 또는 페어링 코드를 확인하세요."
          : "인증이 만료되었거나 권한이 없습니다. 다시 접속하세요.",
      403:
        path === "login"
          ? "Windows 앱에서 화면 공유를 먼저 켜세요."
          : "PC에서 원격 입력 허용 상태를 확인하세요.",
      409: "다른 기기가 제어 중입니다. 제어권이 해제된 후 다시 시도하세요.",
      423: "제어권이 만료되었거나 입력이 일시정지되었습니다. 다시 제어권을 획득하세요.",
      429: "접속 시도가 너무 많습니다. 잠시 후 다시 시도하세요.",
    };
    throw Error(
      errors[response.status] ||
        `요청을 처리하지 못했습니다. (${response.status})`,
    );
  }
  return response.headers.get("content-type")?.includes("json")
    ? response.json()
    : null;
}

function run(fn) {
  return async (event) => {
    const button =
      event?.currentTarget instanceof HTMLButtonElement
        ? event.currentTarget
        : null;
    if (button?.dataset.busy) return;
    if (button) {
      button.dataset.busy = "true";
      button.disabled = true;
    }
    try {
      $("error").textContent = "";
      await fn(event);
    } catch (error) {
      $("error").textContent = error.message;
    } finally {
      if (button) {
        delete button.dataset.busy;
        button.disabled = false;
      }
      syncControls();
    }
  };
}

function notify(message) {
  clearTimeout(feedbackTimer);
  $("feedback").textContent = message;
  feedbackTimer = setTimeout(() => ($("feedback").textContent = ""), 3000);
}

const action = (name, extra = {}) => api("action", { action: name, ...extra });
const pages = {
  dashboard: ["대시보드", "지금 송출 중인 화면과 연결 상태를 확인하세요."],
  scene: ["안내 편집", "행사장에 전달할 문구와 디자인을 정리하세요."],
  remote: ["원격 데스크톱", "같은 네트워크에서 PC 화면을 보고 조작하세요."],
  settings: ["설정", "접속 권한과 운영 환경을 확인하세요."],
};

function navigate(page) {
  document
    .querySelectorAll(".tab")
    .forEach((panel) => (panel.hidden = panel.id !== page));
  document.querySelectorAll("[data-tab]").forEach((button) => {
    const active = button.dataset.tab === page;
    button.classList.toggle("active", active);
    button.setAttribute("aria-selected", String(active));
    button.tabIndex = active ? 0 : -1;
  });
  $("pageTitle").textContent = pages[page][0];
  $("pageDescription").textContent = pages[page][1];
  document.title = `${pages[page][0]} · StageControl`;
  if (page !== "remote" && controlled) releaseInput();
  window.scrollTo({ top: 0, behavior: "instant" });
}

document
  .querySelectorAll("[data-tab]")
  .forEach((button) => (button.onclick = () => navigate(button.dataset.tab)));
document.querySelector(".brand").onclick = (event) => {
  event.preventDefault();
  navigate("dashboard");
};
document.querySelector("nav").onkeydown = (event) => {
  const buttons = [...document.querySelectorAll("[data-tab]")];
  let index = buttons.indexOf(document.activeElement);
  if (
    ![
      "ArrowLeft",
      "ArrowRight",
      "ArrowDown",
      "ArrowUp",
      "Home",
      "End",
    ].includes(event.key) ||
    index < 0
  )
    return;
  event.preventDefault();
  index =
    event.key === "Home"
      ? 0
      : event.key === "End"
        ? buttons.length - 1
        : (index +
            (event.key === "ArrowRight" || event.key === "ArrowDown" ? 1 : -1) +
            buttons.length) %
          buttons.length;
  navigate(buttons[index].dataset.tab);
  buttons[index].focus();
};

$("loginForm").onsubmit = run(async (event) => {
  event.preventDefault();
  if (signingIn) return;
  signingIn = true;
  $("signin").disabled = true;
  $("signin").textContent = "연결 중…";
  try {
    await api("login", { password: $("password").value });
    $("password").value = "";
    await refresh(true);
    $("login").hidden = true;
    $("app").hidden = false;
    clearInterval(pollTimer);
    pollTimer = setInterval(
      () =>
        refresh(false).catch((error) => {
          $("status").textContent = "연결 확인 필요";
          $("error").textContent = error.message;
          stop();
        }),
      3000,
    );
  } finally {
    signingIn = false;
    $("signin").disabled = false;
    $("signin").textContent = "안전하게 접속";
  }
});

function options(id, items, value, text) {
  const previous = $(id).value;
  const children = items.map((item) => {
    const option = document.createElement("option");
    option.value = value(item);
    option.textContent = text(item);
    return option;
  });
  if (!children.length) {
    const option = document.createElement("option");
    option.value = "";
    option.textContent =
      {
        windows: "실행 중인 창이 없습니다",
        programs: "등록한 프로그램이 없습니다",
        presets: "저장된 프리셋이 없습니다",
      }[id] || "선택 항목이 없습니다";
    children.push(option);
  }
  $(id).replaceChildren(...children);
  if (children.some((option) => option.value === previous))
    $(id).value = previous;
}

function updatePreview(saved) {
  $("previewTitle").textContent = saved.title;
  $("previewBody").textContent = saved.body;
  $("previewStatus").textContent = saved.status || "행사 안내";
}

async function refresh(initial) {
  state = await api("state");
  $("status").textContent =
    `접속됨 · ${state.control ? "관리자" : "보기 전용"}`;
  $("sceneMode").textContent =
    state.mode === "안내"
      ? "안내 화면"
      : state.mode === "프로그램"
        ? "프로그램"
        : "Windows 화면";
  $("modeDescription").textContent =
    state.mode === "안내"
      ? "저장된 안내를 표시하고 있습니다"
      : state.mode === "프로그램"
        ? "실제 프로그램을 송출하고 있습니다"
        : "안내 화면이 꺼져 있습니다";
  const monitor =
    state.monitors.find((item) => item.id === state.display) ||
    state.monitors.find((item) => !item.primary) ||
    state.monitors[0];
  $("displaySize").textContent = monitor
    ? `${monitor.width} × ${monitor.height}`
    : "연결 안 됨";
  $("displayName").textContent =
    monitor?.id || "Windows 앱에서 모니터를 선택하세요";
  $("inputState").textContent = state.input ? "입력 허용" : "입력 중지";
  $("sessionCount").textContent = `연결된 세션 ${state.sessionCount ?? 1}개`;
  $("info").textContent =
    state.monitors
      .map(
        (item) =>
          `${item.id}${item.primary ? " · 주 모니터" : ""}\n${item.width} × ${item.height}  /  위치 ${item.x}, ${item.y}`,
      )
      .join("\n\n") || "연결된 모니터가 없습니다.";
  options(
    "windows",
    state.windows,
    (item) => item.handle,
    (item) => `${item.title} · ${item.process}`,
  );
  options(
    "programs",
    state.programs,
    (item) => item,
    (item) => item,
  );
  options(
    "presets",
    state.presets,
    (item) => item.name,
    (item) => item.name,
  );
  options(
    "monitors",
    [{ id: "all" }, ...state.monitors],
    (item) => item.id,
    (item) =>
      item.id === "all"
        ? "전체 모니터"
        : `${item.id} · ${item.width}×${item.height}`,
  );
  $("connectionAddress").textContent = location.origin;
  $("permissionLabel").textContent = state.control
    ? "관리자 · 화면 보기 및 조작"
    : "보기 전용";
  $("permissionNotice").hidden = !!state.control;
  updatePreview(state.scene);
  if (initial) {
    scene = structuredClone(state.scene);
    fill();
  }
  if (!state.input || !state.control) setControlled(false);
  syncControls();
}

function syncControls() {
  if (!state) return;
  document
    .querySelectorAll("[data-admin]")
    .forEach(
      (control) =>
        (control.disabled = !state.control || !!control.dataset.busy),
    );
  const hasWindows = state.windows.length > 0;
  for (const id of ["program", "minimize", "maximize", "closeWindow"])
    $(id).disabled = !state.control || !hasWindows || !!$(id).dataset.busy;
  $("launch").disabled =
    !state.control || !state.programs.length || !!$("launch").dataset.busy;
  for (const id of ["preset", "deletePreset"])
    $(id).disabled =
      !state.control || !state.presets.length || !!$(id).dataset.busy;
  $("take").disabled =
    !state.control ||
    !state.input ||
    !hasFrame ||
    controlled ||
    !!$("take").dataset.busy;
  $("release").disabled = !controlled || !!$("release").dataset.busy;
  $("sendText").disabled = !controlled || !!$("sendText").dataset.busy;
  $("text").disabled = !controlled;
  $("fullscreen").disabled = !hasFrame;
  $("stopWatch").disabled = !ws;
  document
    .querySelectorAll("#keys button, #modifiers input")
    .forEach(
      (control) => (control.disabled = !controlled || !!control.dataset.busy),
    );
  $("controlStatus").textContent = controlled
    ? "제어 중 · 현장 터치와 포커스 공유"
    : "입력 잠김 · 보기 모드";
  $("controlStatus").classList.toggle("enabled", controlled);
}

function fill() {
  for (const key of [
    "name",
    "title",
    "body",
    "background",
    "foreground",
    "fontSize",
    "alignment",
    "imagePath",
    "logoPath",
    "backgroundPath",
  ])
    $(key).value = scene[key];
  $("sceneStatus").value = scene.status;
}

async function save() {
  clearTimeout(editTimer);
  for (const key of [
    "name",
    "title",
    "body",
    "background",
    "foreground",
    "alignment",
    "imagePath",
    "logoPath",
    "backgroundPath",
  ])
    scene[key] = $(key).value;
  scene.fontSize = Number($("fontSize").value);
  scene.status = $("sceneStatus").value;
  if (
    !Number.isFinite(scene.fontSize) ||
    scene.fontSize < 12 ||
    scene.fontSize > 300
  )
    throw Error("글자 크기는 12~300 사이로 입력하세요.");
  const snapshot = structuredClone(scene),
    revision = ++saveRevision;
  $("saveStatus").textContent = "저장 중…";
  saveQueue = saveQueue.catch(() => {}).then(() => api("scene", snapshot));
  try {
    await saveQueue;
    if (revision === saveRevision) {
      $("saveStatus").textContent = "저장 완료";
      updatePreview(snapshot);
    }
  } catch (error) {
    $("saveStatus").textContent = "저장 실패";
    throw error;
  }
}

for (const key of [
  "name",
  "title",
  "body",
  "background",
  "foreground",
  "fontSize",
  "alignment",
  "sceneStatus",
  "imagePath",
  "logoPath",
  "backgroundPath",
]) {
  $(key).oninput = () => {
    clearTimeout(editTimer);
    $("saveStatus").textContent = "저장 대기 중";
    editTimer = setTimeout(run(save), 350);
  };
}

for (const [id, command, message] of [
  ["guide", "guide", "안내 화면을 표시했습니다."],
  ["hideGuide", "hideGuide", "안내 화면을 껐습니다."],
  ["program", "program", "선택한 프로그램을 송출했습니다."],
  ["launch", "launch", "프로그램을 실행했습니다."],
  ["minimize", "minimize", "창을 최소화했습니다."],
  ["maximize", "maximize", "창을 최대화했습니다."],
  ["closeWindow", "close", "창 닫기를 요청했습니다."],
])
  $(id).onclick = run(async () => {
    await action(command, {
      handle: Number($("windows").value),
      name: $("programs").value,
    });
    await refresh(false);
    notify(message);
  });

$("preset").onclick = run(async () => {
  const selected = state.presets.find(
    (item) => item.name === $("presets").value,
  );
  if (!selected) return;
  scene = structuredClone(selected);
  fill();
  await save();
  notify("프리셋을 적용했습니다.");
});
$("savePreset").onclick = run(async () => {
  await save();
  await action("savePreset");
  await refresh(false);
  notify("프리셋을 저장했습니다.");
});
$("deletePreset").onclick = run(async () => {
  await action("deletePreset", { name: $("presets").value });
  await refresh(false);
  notify("프리셋을 삭제했습니다.");
});
$("countdown").onclick = run(async () => {
  const minutes = Number($("minutes").value);
  if (!Number.isFinite(minutes) || minutes < 0 || minutes > 1440)
    throw Error("시간은 0~1440분 사이로 입력하세요.");
  scene.countdownEnd = new Date(Date.now() + minutes * 60000).toISOString();
  await save();
  notify("카운트다운을 시작했습니다.");
});
$("stopTimer").onclick = run(async () => {
  scene.countdownEnd = null;
  await save();
  notify("카운트다운을 껐습니다.");
});

function setControlled(value) {
  controlled = value;
  clearTimeout(controlTimer);
  syncControls();
}
function renewLease() {
  clearTimeout(controlTimer);
  controlTimer = setTimeout(() => {
    releaseInput();
    notify("입력이 없어 제어권을 해제했습니다.");
  }, 15000);
}
function releaseInput() {
  setControlled(false);
  api("release", {}).catch(() => {});
}
function stop() {
  const previous = ws;
  ws = null;
  previous?.close();
  hasFrame = false;
  releaseInput();
  if (objectUrl) {
    URL.revokeObjectURL(objectUrl);
    objectUrl = null;
  }
  $("screen").removeAttribute("src");
  $("screen").hidden = true;
  $("screenPlaceholder").hidden = false;
  $("streamStatus").textContent = "화면 연결 안 됨";
  $("streamStatus").classList.add("idle");
  syncControls();
}

$("watch").onclick = run(() => {
  stop();
  streamMonitor = $("monitors").value;
  const socket = new WebSocket(
    `wss://${location.host}/stream?monitor=${encodeURIComponent(streamMonitor)}&width=${$("quality").value}`,
  );
  ws = socket;
  socket.binaryType = "blob";
  $("streamStatus").textContent = "화면 연결 중…";
  syncControls();
  socket.onmessage = (event) => {
    if (ws !== socket) return;
    const old = objectUrl;
    objectUrl = URL.createObjectURL(event.data);
    $("screen").src = objectUrl;
    if (old) URL.revokeObjectURL(old);
    $("screen").hidden = false;
    $("screenPlaceholder").hidden = true;
    if (!hasFrame) {
      hasFrame = true;
      $("streamStatus").textContent = "화면 수신 중";
      $("streamStatus").classList.remove("idle");
      syncControls();
    }
  };
  socket.onclose = () => {
    if (ws === socket) stop();
  };
  socket.onerror = () => {
    if (ws === socket)
      $("error").textContent =
        "화면 연결에 실패했습니다. PC의 공유 상태와 인증서를 확인하세요.";
  };
});
$("stopWatch").onclick = stop;
$("take").onclick = run(async () => {
  await api("control", {});
  setControlled(true);
  renewLease();
  notify("원격 제어권을 획득했습니다.");
});
$("release").onclick = run(async () => {
  setControlled(false);
  await api("release", {});
  notify("원격 입력을 중지했습니다.");
});
$("monitors").onchange = stop;
$("quality").onchange = () => {
  if (ws) {
    stop();
    notify("선택한 화질로 다시 화면 보기를 눌러 주세요.");
  }
};

$("fullscreen").onclick = run(async () => {
  if ($("screenbox").requestFullscreen) {
    try {
      await $("screenbox").requestFullscreen();
      return;
    } catch {}
  }
  $("screenbox").classList.add("expanded");
  $("exitFullscreen").hidden = false;
});
$("exitFullscreen").onclick = run(async () => {
  if (document.fullscreenElement) await document.exitFullscreen();
  $("screenbox").classList.remove("expanded");
  $("exitFullscreen").hidden = true;
});
document.addEventListener(
  "fullscreenchange",
  () => ($("exitFullscreen").hidden = !document.fullscreenElement),
);

function input(data) {
  if (!controlled) return Promise.resolve();
  renewLease();
  inputQueue = inputQueue
    .then(() => (controlled ? api("input", data) : null))
    .catch((error) => {
      releaseInput();
      $("error").textContent = error.message;
    });
  return inputQueue;
}
function mouse(event, action, button = 0, wheel = 0) {
  const rect = $("screen").getBoundingClientRect();
  return input({
    kind: "mouse",
    monitor: streamMonitor,
    x: Math.max(0, Math.min(1, (event.clientX - rect.left) / rect.width)),
    y: Math.max(0, Math.min(1, (event.clientY - rect.top) / rect.height)),
    action,
    button,
    wheel,
  });
}
let pointer = null,
  longPress = false,
  pressTimer,
  lastMove = 0;
$("screen").onpointerdown = (event) => {
  if (!controlled) return;
  event.preventDefault();
  $("screenbox").focus({ preventScroll: true });
  $("screen").setPointerCapture(event.pointerId);
  pointer = {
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
      longPress = true;
      mouse(event, "down", 2);
      mouse(event, "up", 2);
    }, 600);
};
$("screen").onpointermove = (event) => {
  if (!pointer || !controlled) return;
  const distance = Math.hypot(
    event.clientX - pointer.x,
    event.clientY - pointer.y,
  );
  if (distance > 8 && !longPress && !pointer.down) {
    clearTimeout(pressTimer);
    pointer.down = true;
    mouse(pointer.event, "down");
  }
  if (pointer.down && performance.now() - lastMove > 60) {
    lastMove = performance.now();
    mouse(event, "move");
  }
};
$("screen").onpointerup = (event) => {
  clearTimeout(pressTimer);
  if (pointer) {
    if (pointer.down) mouse(event, "up", pointer.button);
    else if (!longPress) {
      mouse(event, "down");
      mouse(event, "up");
    }
    pointer = null;
  }
};
$("screen").onpointercancel = () => {
  clearTimeout(pressTimer);
  pointer = null;
  releaseInput();
};
$("screen").oncontextmenu = (event) => event.preventDefault();
$("screen").addEventListener(
  "wheel",
  (event) => {
    if (controlled) {
      event.preventDefault();
      mouse(event, "wheel", 0, event.deltaY > 0 ? -120 : 120);
    }
  },
  { passive: false },
);
$("sendText").onclick = run(async () => {
  if (!controlled) return;
  await input({ kind: "text", text: $("text").value });
  if (controlled) {
    $("text").value = "";
    notify("텍스트를 전송했습니다.");
  }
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
$("screenbox").onkeydown = (event) => {
  if (!controlled || event.isComposing || event.target !== $("screenbox"))
    return;
  event.preventDefault();
  input({ kind: "key", key: event.keyCode, down: true });
};
$("screenbox").onkeyup = (event) => {
  if (!controlled || event.target !== $("screenbox")) return;
  event.preventDefault();
  input({ kind: "key", key: event.keyCode, down: false });
};
$("screenbox").onblur = (event) => {
  if (event.relatedTarget && $("remote").contains(event.relatedTarget)) return;
  if (controlled) releaseInput();
};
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

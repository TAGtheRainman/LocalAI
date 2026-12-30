(() => {
  const UI = window.UI;
  const Tel = window.LocalAITelemetry;
  const params = new URLSearchParams(window.location.search);
  const isStandaloneLogs = params.get("view") === "logs";

  const state = {
    settings: null,
    hardware: null,
    catalog: [],
    selectedModelId: null,
    downloads: {},
    runtimeInstall: null,
    setup: null,
    engine: null,
    tools: null,
    logs: [],
    logFilter: "all",
    drawerTab: null,
    chatHistory: [],
    thoughtBlocks: [],
    chatAbort: null,
    engineStarting: false,
    pollTimer: null
  };

  async function api(path, options = {}) {
    const res = await fetch(path, {
      headers: { "Content-Type": "application/json" },
      ...options
    });
    if (!res.ok) {
      let msg = `API ${path} failed (${res.status})`;
      try {
        const err = await res.json();
        if (err?.error) msg = err.error;
      } catch {}
      throw new Error(msg);
    }
    return res.json();
  }

  function formatGb(bytes) {
    if (!bytes) return "0 GB";
    return (bytes / (1024 * 1024 * 1024)).toFixed(1) + " GB";
  }

  function formatSize(bytes) {
    if (!bytes) return "0 MB";
    if (bytes >= 1024 * 1024 * 1024) return formatGb(bytes);
    return (bytes / (1024 * 1024)).toFixed(0) + " MB";
  }

  function showBanner(text, actionLabel = null, onAction = null) {
    const banner = document.getElementById("app-banner");
    const txt = document.getElementById("app-banner-text");
    const btn = document.getElementById("app-banner-action");
    if (!banner || !txt) return;
    txt.textContent = text;
    if (actionLabel && onAction) {
      btn.textContent = actionLabel;
      btn.classList.remove("hidden");
      btn.onclick = () => {
        banner.classList.add("hidden");
        onAction();
      };
    } else {
      btn.classList.add("hidden");
      btn.onclick = null;
    }
    banner.classList.remove("hidden");
  }

  document.getElementById("app-banner-close")?.addEventListener("click", () => {
    document.getElementById("app-banner").classList.add("hidden");
  });

  // =========================================================================
  // LOG FILTERING & STREAMING (Shared between Drawer Logs & Popout Window)
  // =========================================================================
  function matchesFilter(entry, filter) {
    if (filter === "all") return true;
    if (filter === "steps") return entry.level === "STEP" || entry.category === "lifecycle";
    if (filter === "server") return entry.category === "server";
    if (filter === "command") return entry.category === "command";
    if (filter === "errors") return entry.level === "WARN" || entry.level === "ERROR";
    return true;
  }

  function badgeTone(entry) {
    if (entry.level === "ERROR") return { text: "ERROR", tone: "error" };
    if (entry.level === "WARN") return { text: "WARN", tone: "warning" };
    if (entry.level === "STEP") return { text: "STEP", tone: "success" };
    if (entry.category === "server") return { text: "SERVER", tone: "sky" };
    if (entry.category === "command") return { text: "CMD", tone: "violet" };
    if (entry.category === "download") return { text: "DL", tone: "teal" };
    if (entry.category === "hardware") return { text: "HW", tone: "primary" };
    return { text: entry.category?.toUpperCase() || "INFO", tone: "neutral" };
  }

  function createLogRow(entry) {
    const row = document.createElement("div");
    const b = badgeTone(entry);
    const time = new Date(entry.timestamp).toLocaleTimeString();
    row.className = "flex flex-col gap-0.5 leading-relaxed font-mono text-xs";
    const main = document.createElement("div");
    main.className = "flex items-start gap-1.5";

    const tEl = document.createElement("span");
    tEl.className = "text-slate-500 shrink-0";
    tEl.textContent = time;
    const sEl = document.createElement("span");
    sEl.className = "text-slate-400 shrink-0";
    sEl.textContent = `[${entry.source}]`;
    const mEl = document.createElement("span");
    mEl.className = "text-slate-200 break-all";
    mEl.textContent = entry.message;

    main.append(tEl, UI.StatusPill(b.text, b.tone), sEl, mEl);
    row.appendChild(main);

    if (entry.details) {
      const det = document.createElement("div");
      det.className = "pl-16 text-[11px] text-slate-400 break-all";
      det.textContent = `↳ ${entry.details}`;
      row.appendChild(det);
    }
    return row;
  }

  function renderLogsInto(container) {
    if (!container) return;
    const t0 = performance.now();
    container.innerHTML = "";
    const filtered = state.logs.filter(e => matchesFilter(e, state.logFilter));
    filtered.slice(-300).forEach(e => container.appendChild(createLogRow(e)));
    container.scrollTop = container.scrollHeight;
    Tel.track("render", "logs-list", t0, `filter=${state.logFilter},count=${filtered.length}`);
  }

  function startLogStream(getContainer) {
    api("/api/engine/logs").then(entries => {
      state.logs = entries;
      const c = getContainer();
      if (c) renderLogsInto(c);
    }).catch(() => {});

    const es = new EventSource("/api/engine/logs/stream");
    es.onmessage = (ev) => {
      try {
        const entry = JSON.parse(ev.data);
        state.logs.push(entry);
        if (state.logs.length > 2000) state.logs.shift();
        const c = getContainer();
        if (c && matchesFilter(entry, state.logFilter)) {
          c.appendChild(createLogRow(entry));
          c.scrollTop = c.scrollHeight;
        }
      } catch {}
    };
  }

  if (isStandaloneLogs) {
    document.getElementById("main-header").classList.add("hidden");
    document.getElementById("main-layout").classList.add("hidden");
    document.getElementById("standalone-logs-view").classList.remove("hidden");
    const popConsole = document.getElementById("popout-log-console");
    document.querySelectorAll(".pop-filter-btn").forEach(btn => {
      btn.addEventListener("click", () => {
        state.logFilter = btn.dataset.logFilter;
        document.querySelectorAll(".pop-filter-btn").forEach(b => {
          b.className = b.dataset.logFilter === state.logFilter
            ? "pop-filter-btn px-3 py-1 rounded-lg bg-indigo-600 text-white font-medium"
            : "pop-filter-btn px-3 py-1 rounded-lg bg-slate-800 text-slate-300";
        });
        renderLogsInto(popConsole);
      });
    });
    startLogStream(() => popConsole);
    return;
  }

  // =========================================================================
  // SLIM HUD & SETTINGS HELPERS
  // =========================================================================
  function setHudActivity(text, tone = "success", active = false) {
    const dot = document.getElementById("hud-activity-dot");
    const lbl = document.getElementById("hud-activity-text");
    const stopBtn = document.getElementById("btn-hud-stop-chat");
    const colors = {
      success: "bg-emerald-400",
      primary: "bg-indigo-400",
      warning: "bg-amber-400",
      error: "bg-rose-400"
    };
    dot.className = `w-2 h-2 rounded-full shrink-0 ${colors[tone] || colors.success} ${active ? "hud-pulse" : ""}`;
    lbl.textContent = text;
    stopBtn.classList.toggle("hidden", !state.chatAbort);
  }

  document.getElementById("btn-hud-stop-chat").addEventListener("click", () => {
    if (state.chatAbort) {
      state.chatAbort.abort();
      state.chatAbort = null;
      Tel.track("click", "hud-stop-chat");
      setHudActivity("Stopped by user", "warning", false);
    }
  });

  function applyUiMode(mode) {
    const t0 = performance.now();
    const isAdv = mode === "advanced";
    document.querySelectorAll(".advanced-only").forEach(el => el.classList.toggle("hidden", !isAdv));
    document.getElementById("btn-mode-basic").className = !isAdv
      ? "px-2 py-0.5 rounded font-medium bg-indigo-600 text-white"
      : "px-2 py-0.5 rounded font-medium text-slate-400 hover:text-white";
    document.getElementById("btn-mode-advanced").className = isAdv
      ? "px-2 py-0.5 rounded font-medium bg-indigo-600 text-white"
      : "px-2 py-0.5 rounded font-medium text-slate-400 hover:text-white";
    Tel.track("mode-switch", `uiMode:${mode}`, t0);
  }

  function applyOnlineToggle(online) {
    const btn = document.getElementById("btn-online-toggle");
    const dot = document.getElementById("online-dot");
    const label = document.getElementById("online-label");
    if (online) {
      btn.className = "px-2.5 py-1 rounded-full border font-medium flex items-center gap-1.5 bg-amber-950/60 border-amber-600/60 text-amber-300 transition";
      dot.className = "w-1.5 h-1.5 rounded-full bg-amber-400";
      label.textContent = "Online";
    } else {
      btn.className = "px-2.5 py-1 rounded-full border font-medium flex items-center gap-1.5 bg-emerald-950/60 border-emerald-700/60 text-emerald-300 transition";
      dot.className = "w-1.5 h-1.5 rounded-full bg-emerald-400";
      label.textContent = "Offline";
    }
  }

  async function saveSettingsPatch(patch) {
    const next = { ...state.settings, ...patch };
    state.settings = await api("/api/settings", {
      method: "PUT",
      body: JSON.stringify(next)
    });
    Tel.setEnabled(state.settings.enableUiTelemetry);
    renderSettingsState();
  }

  function renderSettingsState() {
    const s = state.settings;
    if (!s) return;
    applyUiMode(s.uiMode);
    applyOnlineToggle(s.onlineModeEnabled);
    document.querySelectorAll(".purpose-btn").forEach(btn => {
      const active = btn.dataset.purpose === s.activePurpose;
      btn.className = active
        ? "purpose-btn px-2.5 py-1 rounded bg-indigo-600 text-white font-medium"
        : "purpose-btn px-2.5 py-1 rounded text-slate-400 hover:text-white";
    });
    if (state.drawerTab === "settings") renderDrawerContent("settings");
  }

  function getSelectedModel() {
    return state.catalog.find(x => x.model.id === state.selectedModelId)
      || state.catalog.find(x => x.isInstalled)
      || state.catalog[0]
      || null;
  }

  function updateHudModelChip() {
    const item = getSelectedModel();
    const nameEl = document.getElementById("hud-model-name");
    const metaEl = document.getElementById("hud-model-meta");
    if (!item) {
      nameEl.textContent = "No Model";
      metaEl.textContent = "";
      return;
    }
    state.selectedModelId = item.model.id;
    nameEl.textContent = item.model.name;
    metaEl.textContent = `· ${formatSize(item.fit.estimatedVramBytes || item.fit.estimatedRamBytes)} ${item.isInstalled ? "Ready" : "Not DL"}`;
  }

  // =========================================================================
  // PERSISTENT GLOBAL DOWNLOADS BAR & ON-DEMAND POLLING
  // =========================================================================
  function renderGlobalDownloadsBar() {
    const bar = document.getElementById("global-downloads-bar");
    if (!bar) return;

    const activeModels = Object.values(state.downloads).filter(
      d => d.state === "Downloading" || d.state === "Queued"
    );
    const rt = state.runtimeInstall;
    const rtActive = rt && (rt.state === "Downloading" || rt.state === "Extracting");

    if (activeModels.length === 0 && !rtActive) {
      bar.classList.add("hidden");
      bar.innerHTML = "";
      return;
    }

    bar.classList.remove("hidden");
    bar.innerHTML = "";

    if (rtActive) {
      const row = document.createElement("div");
      row.className = "space-y-1 text-xs";
      row.innerHTML = `
        <div class="flex items-center justify-between text-sky-300">
          <span>Runtime (${rt.backend.toUpperCase()}): ${rt.message}</span>
          <span class="font-mono">${rt.percent}%</span>
        </div>
        <div class="w-full h-1.5 bg-slate-800 rounded-full overflow-hidden">
          <div class="h-full bg-sky-500 transition-all" style="width: ${rt.percent}%"></div>
        </div>`;
      bar.appendChild(row);
    }

    activeModels.forEach(dl => {
      const speedMb = dl.speedBytesPerSec > 0 ? ` · ${(dl.speedBytesPerSec / (1024 * 1024)).toFixed(1)} MB/s` : "";
      const row = document.createElement("div");
      row.className = "space-y-1 text-xs";
      row.innerHTML = `
        <div class="flex items-center justify-between text-emerald-300">
          <span>Downloading ${dl.fileName} (${formatSize(dl.bytesDownloaded)} / ${formatSize(dl.totalBytes)}${speedMb})</span>
          <div class="flex items-center gap-2">
            <span class="font-mono">${dl.percent}%</span>
            <button data-global-cancel="${dl.modelId}" class="px-2 py-0.5 rounded bg-rose-900/70 hover:bg-rose-800 text-rose-200 text-[11px]">Cancel</button>
          </div>
        </div>
        <div class="w-full h-1.5 bg-slate-800 rounded-full overflow-hidden">
          <div class="h-full bg-emerald-500 transition-all" style="width: ${dl.percent}%"></div>
        </div>`;
      bar.appendChild(row);
    });

    bar.querySelectorAll("[data-global-cancel]").forEach(btn => {
      btn.addEventListener("click", async () => {
        await api(`/api/models/downloads/${encodeURIComponent(btn.dataset.globalCancel)}/cancel`, { method: "POST" });
        await pollDownloadsOnce();
      });
    });
  }

  function ensureDownloadPolling() {
    if (state.pollTimer) return;
    state.pollTimer = setInterval(pollDownloadsOnce, 1000);
  }

  async function pollDownloadsOnce() {
    try {
      const prevActive = Object.values(state.downloads).some(d => d.state === "Downloading" || d.state === "Queued");
      const prevRtActive = state.runtimeInstall && (state.runtimeInstall.state === "Downloading" || state.runtimeInstall.state === "Extracting");

      const [downloads, rtStatus] = await Promise.all([
        api("/api/models/downloads"),
        api("/api/tools/install/status")
      ]);
      state.downloads = downloads;
      state.runtimeInstall = rtStatus;

      const nowActive = Object.values(state.downloads).some(d => d.state === "Downloading" || d.state === "Queued");
      const nowRtActive = rtStatus && (rtStatus.state === "Downloading" || rtStatus.state === "Extracting");

      if (prevActive && !nowActive) {
        state.catalog = await api(`/api/models/catalog?purpose=${encodeURIComponent(state.settings.activePurpose)}`);
        updateHudModelChip();
        await refreshSetup();
      }
      if (prevRtActive && !nowRtActive) {
        state.tools = await api("/api/tools");
        await refreshSetup();
      }

      if (!nowActive && !nowRtActive && state.pollTimer) {
        clearInterval(state.pollTimer);
        state.pollTimer = null;
      }

      renderGlobalDownloadsBar();
      if (state.drawerTab === "models" || state.drawerTab === "setup") {
        renderDrawerContent(state.drawerTab);
      }
    } catch {}
  }

  async function triggerDownload(modelId) {
    if (!state.settings.onlineModeEnabled) {
      showBanner(
        "Offline mode is active. Enable Online Mode to download this model from Hugging Face.",
        "Go Online & Download",
        async () => {
          await saveSettingsPatch({ onlineModeEnabled: true });
          await triggerDownload(modelId);
        }
      );
      return;
    }
    try {
      await api("/api/models/download", {
        method: "POST",
        body: JSON.stringify({ modelId })
      });
      ensureDownloadPolling();
      await pollDownloadsOnce();
    } catch (err) {
      showBanner(err.message);
    }
  }

  async function triggerRuntimeInstall(backend) {
    if (!state.settings.onlineModeEnabled) {
      showBanner(
        `Offline mode is active. Enable Online Mode to install llama.cpp (${backend.toUpperCase()}).`,
        `Go Online & Install ${backend.toUpperCase()}`,
        async () => {
          await saveSettingsPatch({ onlineModeEnabled: true });
          await triggerRuntimeInstall(backend);
        }
      );
      return;
    }
    try {
      state.runtimeInstall = await api("/api/tools/install", {
        method: "POST",
        body: JSON.stringify({ backend })
      });
      ensureDownloadPolling();
      renderGlobalDownloadsBar();
    } catch (err) {
      showBanner(err.message);
    }
  }

  async function refreshSetup() {
    state.setup = await api("/api/setup/status");
    state.runtimeInstall = state.setup.installProgress;
    if (state.drawerTab === "setup") renderDrawerContent("setup");
  }

  // =========================================================================
  // ENGINE START / STOP & LIVE RESOURCES
  // =========================================================================
  async function startSelectedEngine() {
    if (state.engineStarting || state.engine?.state === "Starting") return false;
    const item = getSelectedModel();
    if (!item || !item.isInstalled || !item.localPath) {
      showBanner(
        `Model "${item?.model?.name || "selected"}" is not downloaded yet.`,
        state.settings.onlineModeEnabled ? "Download Now" : "Go Online & Download",
        () => triggerDownload(item.model.id)
      );
      return false;
    }
    const t0 = performance.now();
    state.engineStarting = true;
    updateEngineButtonUi();
    setHudActivity(`Loading ${item.model.name} into VRAM...`, "primary", true);
    try {
      await api("/api/engine/start", {
        method: "POST",
        body: JSON.stringify({ modelPath: item.localPath, modelId: item.model.id })
      });
      state.engineStarting = false;
      await refreshResourcesAndEngine();
      Tel.track("action", "engine-start", t0, item.model.id);
      return true;
    } catch (err) {
      state.engineStarting = false;
      updateEngineButtonUi();
      showBanner(err.message);
      setHudActivity("Engine start failed", "error", false);
      return false;
    }
  }

  function updateEngineButtonUi() {
    const engBtn = document.getElementById("btn-hud-engine");
    const isStarting = state.engineStarting || state.engine?.state === "Starting";
    const isRunning = state.engine?.state === "Running";

    if (isStarting) {
      engBtn.disabled = true;
      engBtn.textContent = "Starting...";
      engBtn.className = "px-2.5 py-1 rounded-lg bg-indigo-700/70 text-[11px] font-medium text-indigo-200 cursor-wait shrink-0 transition";
    } else if (isRunning) {
      engBtn.disabled = false;
      engBtn.textContent = "Stop";
      engBtn.className = "px-2.5 py-1 rounded-lg bg-slate-800 hover:bg-slate-700 text-[11px] font-medium text-slate-200 shrink-0 transition";
    } else {
      engBtn.disabled = false;
      engBtn.textContent = "Start";
      engBtn.className = "px-2.5 py-1 rounded-lg bg-indigo-600 hover:bg-indigo-500 text-[11px] font-medium text-white shrink-0 transition";
    }
  }

  async function stopEngine() {
    await api("/api/engine/stop", { method: "POST" });
    await refreshResourcesAndEngine();
    Tel.track("action", "engine-stop");
  }

  document.getElementById("btn-hud-engine").addEventListener("click", async () => {
    if (state.engine?.state === "Running") {
      await stopEngine();
    } else {
      await startSelectedEngine();
    }
  });

  async function refreshResourcesAndEngine() {
    try {
      const [res, eng] = await Promise.all([api("/api/resources"), api("/api/engine/status")]);
      state.engine = eng;
      document.getElementById("hud-ram-text").textContent = `RAM ${res.freeRamPercent}%`;
      const dot = document.getElementById("engine-dot");
      const isStarting = state.engineStarting || eng.state === "Starting";

      dot.className =
        eng.state === "Running" ? "w-2 h-2 rounded-full bg-emerald-400 shrink-0" :
        isStarting ? "w-2 h-2 rounded-full bg-sky-400 hud-pulse shrink-0" :
        eng.state === "Yielded" ? "w-2 h-2 rounded-full bg-amber-400 shrink-0" :
        eng.state === "Error" ? "w-2 h-2 rounded-full bg-rose-400 shrink-0" :
        "w-2 h-2 rounded-full bg-slate-500 shrink-0";

      updateEngineButtonUi();

      if (!state.chatAbort) {
        if (isStarting) setHudActivity("Loading model into VRAM...", "primary", true);
        else if (eng.state === "Running") setHudActivity("Engine running · Ready", "success", false);
        else if (eng.state === "Yielded") setHudActivity("Auto-Yielded · Freeing RAM/VRAM", "warning", false);
        else if (eng.state === "Error") setHudActivity("Engine error", "error", false);
        else setHudActivity("Idle · Engine stopped", "neutral", false);
      }
    } catch {}
  }

  // =========================================================================
  // CHAT TURNS, THINKING TRACE & ERROR RECOVERY CHIPS
  // =========================================================================
  const chatBox = document.getElementById("chat-messages");
  const turnsRoot = document.getElementById("turns-root");
  const jumpBtn = document.getElementById("btn-jump-latest");

  function updateJumpBtn() {
    const dist = chatBox.scrollHeight - chatBox.scrollTop - chatBox.clientHeight;
    jumpBtn.classList.toggle("hidden", dist <= 40);
  }
  chatBox.addEventListener("scroll", updateJumpBtn);
  jumpBtn.addEventListener("click", () => chatBox.scrollTo({ top: chatBox.scrollHeight, behavior: "smooth" }));

  document.getElementById("btn-collapse-all").addEventListener("click", () => {
    const t0 = performance.now();
    state.thoughtBlocks.forEach(tb => tb.setCollapsed(true));
    Tel.track("click", "collapse-all-thoughts", t0);
  });

  function splitThinkTags(rawText) {
    const startIdx = rawText.indexOf("<think>");
    if (startIdx === -1) return { thought: "", answer: rawText };
    const endIdx = rawText.indexOf("</think>", startIdx + 7);
    if (endIdx === -1) {
      return { thought: rawText.slice(startIdx + 7).trim(), answer: rawText.slice(0, startIdx).trim() };
    }
    return {
      thought: rawText.slice(startIdx + 7, endIdx).trim(),
      answer: (rawText.slice(0, startIdx) + rawText.slice(endIdx + 8)).trim()
    };
  }

  function appendChatTurn({ user, thoughtCfg, answer = "...", chips = [] }) {
    const wrap = document.createElement("div");
    wrap.className = "space-y-3";

    const uRow = document.createElement("div");
    uRow.className = "flex justify-end";
    const uBub = document.createElement("div");
    uBub.className = "px-4 py-2.5 rounded-2xl rounded-tr-sm bg-indigo-600 text-white text-sm max-w-[85%]";
    uBub.textContent = user;
    uRow.appendChild(uBub);
    wrap.appendChild(uRow);

    const aCol = document.createElement("div");
    aCol.className = "space-y-2";

    const tb = UI.ThoughtBlock({
      ...thoughtCfg,
      onToggle: (open) => Tel.track("toggle", "thought-block", null, open ? "open" : "closed")
    });
    state.thoughtBlocks.push(tb);
    aCol.appendChild(tb);

    const ansEl = document.createElement("div");
    ansEl.className = "text-sm leading-relaxed text-slate-200 whitespace-pre-wrap px-1";
    ansEl.textContent = answer;
    aCol.appendChild(ansEl);

    const chipsHost = document.createElement("div");
    if (chips.length > 0) chipsHost.appendChild(UI.ActionChips(chips));
    aCol.appendChild(chipsHost);

    wrap.appendChild(aCol);
    turnsRoot.appendChild(wrap);
    return { wrap, tb, ansEl, chipsHost };
  }

  async function sendChatMessage(overridePrompt = null) {
    const input = document.getElementById("chat-input");
    const text = (overridePrompt ?? input.value).trim();
    if (!text) return;
    if (!overridePrompt) input.value = "";

    const tSend = performance.now();

    if (!state.engine || state.engine.state !== "Running") {
      const sel = getSelectedModel();
      const recovery = [];
      if (sel?.isInstalled) {
        recovery.push({ label: `Start ${sel.model.name}`, primary: true, onClick: () => startSelectedEngine() });
      } else if (sel) {
        recovery.push({ label: `Download ${sel.model.name}`, primary: true, onClick: () => triggerDownload(sel.model.id) });
      }
      recovery.push({ label: "Open Models", onClick: () => openDrawer("models") });

      const { wrap } = appendChatTurn({
        user: text,
        thoughtCfg: {
          summary: "Engine is not running",
          expanded: true,
          hasError: true,
          steps: [{ title: "Checked local llama-server status", detail: `State: ${state.engine?.state || "Stopped"}`, status: "error" }],
          reasoning: "No active local inference server is running. Use a recovery action below to start or download a model."
        },
        answer: "Local engine is currently stopped. Pick an action below to start chatting:",
        chips: recovery
      });
      wrap.scrollIntoView({ behavior: "smooth", block: "start" });
      Tel.track("chat-error", "engine-not-running", tSend);
      return;
    }

    state.chatHistory.push({ role: "user", content: text });
    const ac = new AbortController();
    state.chatAbort = ac;
    setHudActivity("Thinking...", "primary", true);

    const { wrap, tb, ansEl, chipsHost } = appendChatTurn({
      user: text,
      thoughtCfg: {
        summary: "Thinking...",
        expanded: true,
        steps: [
          { title: `Sending prompt (${state.settings.activePurpose} mode)`, detail: getSelectedModel()?.model?.name || "local", status: "running" }
        ]
      },
      answer: "..."
    });
    wrap.scrollIntoView({ behavior: "smooth", block: "start" });

    try {
      const res = await fetch("/api/chat", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ messages: state.chatHistory }),
        signal: ac.signal
      });

      if (!res.ok) {
        const err = await res.text();
        tb.update({
          summary: "Request failed",
          hasError: true,
          expanded: true,
          steps: [{ title: `POST /api/chat failed (${res.status})`, detail: err, status: "error" }]
        });
        ansEl.textContent = "Something went wrong talking to llama-server.";
        chipsHost.appendChild(UI.ActionChips([
          { label: "Inspect Error Logs", primary: true, onClick: () => { state.logFilter = "errors"; openDrawer("logs"); } },
          { label: "Restart Engine", onClick: () => startSelectedEngine() }
        ]));
        return;
      }

      const reader = res.body.getReader();
      const decoder = new TextDecoder();
      let rawFull = "";
      let buffer = "";
      let firstTokenMs = null;

      while (true) {
        const { value, done } = await reader.read();
        if (done) break;
        buffer += decoder.decode(value, { stream: true });
        const lines = buffer.split("\n");
        buffer = lines.pop() || "";

        for (const line of lines) {
          if (!line.startsWith("data: ")) continue;
          const data = line.slice(6).trim();
          if (data === "[DONE]") continue;
          try {
            const parsed = JSON.parse(data);
            const delta = parsed.choices?.[0]?.delta?.content;
            if (delta) {
              if (firstTokenMs === null) {
                firstTokenMs = Math.round(performance.now() - tSend);
                setHudActivity("Streaming local reply...", "primary", true);
              }
              rawFull += delta;
              const { thought, answer } = splitThinkTags(rawFull);
              ansEl.textContent = answer || (thought ? "(thinking...)" : "...");
              if (thought) {
                tb.update({ reasoning: thought });
              }
              updateJumpBtn();
            }
          } catch {}
        }
      }

      const totalSec = ((performance.now() - tSend) / 1000).toFixed(1);
      const { thought, answer } = splitThinkTags(rawFull);
      state.chatHistory.push({ role: "assistant", content: answer || rawFull });

      tb.update({
        summary: `Thought for ${totalSec}s`,
        expanded: false,
        steps: [
          { title: `Prompt processed (${state.settings.activePurpose})`, detail: `First token in ${firstTokenMs ?? "--"} ms`, status: "done" },
          { title: "Streamed response locally", detail: `${(answer || rawFull).length} chars`, status: "done" }
        ],
        reasoning: thought
      });
      Tel.track("chat-complete", "stream", tSend, `chars=${(answer || rawFull).length}`);
    } catch (err) {
      if (err.name === "AbortError") {
        tb.update({
          summary: "Stopped by user",
          expanded: false,
          steps: [{ title: "Generation aborted", detail: "Stream halted from HUD Stop button", status: "done" }]
        });
      } else {
        tb.update({
          summary: "Stream error",
          hasError: true,
          expanded: true,
          steps: [{ title: "Streaming failed", detail: err.message, status: "error" }]
        });
        ansEl.textContent = `Error: ${err.message}`;
      }
    } finally {
      state.chatAbort = null;
      await refreshResourcesAndEngine();
      updateJumpBtn();
    }
  }

  document.getElementById("btn-send-chat").addEventListener("click", () => sendChatMessage());
  document.getElementById("chat-input").addEventListener("keydown", e => {
    if (e.key === "Enter") sendChatMessage();
  });

  // =========================================================================
  // ON-DEMAND SLIDE-OVER DRAWER (Models, Setup, Logs, Settings)
  // =========================================================================
  const drawer = document.getElementById("slide-drawer");
  const drawerBackdrop = document.getElementById("drawer-backdrop");
  const drawerBody = document.getElementById("drawer-body");

  function openDrawer(tab) {
    const t0 = performance.now();
    state.drawerTab = tab;
    drawer.classList.remove("hidden");
    drawerBackdrop.classList.remove("hidden");
    renderDrawerContent(tab);
    Tel.track("drawer-open", tab, t0);
  }

  function closeDrawer() {
    if (!state.drawerTab) return;
    const prev = state.drawerTab;
    state.drawerTab = null;
    drawer.classList.add("hidden");
    drawerBackdrop.classList.add("hidden");
    Tel.track("drawer-close", prev);
  }

  function renderDrawerContent(tab) {
    document.querySelectorAll(".dtab").forEach(btn => {
      const active = btn.dataset.dtab === tab;
      btn.className = active
        ? "dtab px-2.5 py-1 rounded-md bg-slate-800 border border-slate-700 font-medium text-white"
        : "dtab px-2.5 py-1 rounded-md text-slate-400 hover:text-white";
    });

    const t0 = performance.now();
    drawerBody.innerHTML = "";

    if (tab === "models") {
      if (state.hardware) {
        const gpu = state.hardware.gpus?.[0];
        drawerBody.appendChild(UI.InfoCard({
          title: state.hardware.cpuName,
          subtitle: gpu ? `${gpu.name} (${formatGb(gpu.vramBytes)})` : "CPU-only mode",
          badge: state.hardware.recommendedBackend.toUpperCase(),
          badgeTone: "primary",
          metrics: [
            { label: "Total RAM", value: formatGb(state.hardware.totalRamBytes) },
            { label: "Free Disk", value: formatGb(state.hardware.freeDiskBytes) },
            { label: "Context", value: `${state.settings.contextLength}` }
          ]
        }));
      }

      state.catalog.forEach(item => {
        const m = item.model;
        const fit = item.fit;
        const dl = state.downloads[m.id];
        const isDl = dl && (dl.state === "Downloading" || dl.state === "Queued");
        const isSelected = state.selectedModelId === m.id;
        const tone =
          fit.level === "FitsInVram" ? "success" :
          fit.level === "CpuGpuSplit" ? "sky" :
          fit.level === "CpuOnly" ? "warning" : "error";

        drawerBody.appendChild(UI.InfoCard({
          title: m.name,
          subtitle: `${m.quantization} · ${m.purposes.join(", ")}${isSelected ? " · Selected" : ""}`,
          badge: fit.label,
          badgeTone: tone,
          description: m.description,
          metrics: [
            { label: "Disk", value: formatSize(fit.diskBytes) },
            { label: "VRAM", value: formatSize(fit.estimatedVramBytes) },
            { label: "RAM", value: formatSize(fit.estimatedRamBytes) },
            { label: "KV Ctx", value: formatSize(fit.contextOverheadBytes) }
          ],
          secondaryAction: isSelected ? null : "Select",
          onSecondary: () => {
            state.selectedModelId = m.id;
            updateHudModelChip();
            renderDrawerContent("models");
          },
          actionLabel: item.isInstalled ? ((state.engineStarting || state.engine?.state === "Starting") ? "Starting..." : "Start Engine") : isDl ? `Cancel (${dl.percent}%)` : "Download",
          onAction: async (btn) => {
            if (item.isInstalled) {
              if (state.engineStarting || state.engine?.state === "Starting") return;
              btn.disabled = true;
              btn.textContent = "Starting...";
              state.selectedModelId = m.id;
              updateHudModelChip();
              await startSelectedEngine();
              if (state.drawerTab === "models") renderDrawerContent("models");
            } else if (isDl) {
              await api(`/api/models/downloads/${encodeURIComponent(m.id)}/cancel`, { method: "POST" });
              await pollDownloadsOnce();
            } else {
              await triggerDownload(m.id);
            }
          }
        }));
      });
    } else if (tab === "setup") {
      const readiness = state.setup?.readiness;
      if (!readiness) {
        drawerBody.textContent = "Loading component readiness...";
        return;
      }

      readiness.steps.forEach(step => {
        const tone = step.status === "Ready" ? "success" : step.status === "Pending" ? "sky" : "warning";
        let actLabel = null;
        let onAct = null;

        if (step.id === "runtime") {
          if (step.status === "Missing") {
            actLabel = `Install ${readiness.recommendedBackend.toUpperCase()}`;
            onAct = () => triggerRuntimeInstall(readiness.recommendedBackend);
          } else if (readiness.canSwitchToCuda) {
            actLabel = "Switch to CUDA";
            onAct = () => triggerRuntimeInstall("cuda");
          }
        } else if (step.id === "model" && step.status === "Missing" && readiness.recommendedStarterModelId) {
          actLabel = "Download Starter";
          onAct = () => triggerDownload(readiness.recommendedStarterModelId);
        } else if (step.id === "preferences" && !state.settings.setupCompleted) {
          actLabel = "Finish Setup";
          onAct = async () => {
            await saveSettingsPatch({ setupCompleted: true });
            await refreshSetup();
            closeDrawer();
          };
        }

        drawerBody.appendChild(UI.InfoCard({
          title: step.title,
          subtitle: step.detail || "",
          description: step.summary,
          badge: step.status,
          badgeTone: tone,
          actionLabel: actLabel,
          onAction: onAct
        }));
      });
    } else if (tab === "logs") {
      drawerBody.appendChild(UI.ActionChips([
        { label: "Pop Out", primary: true, onClick: () => window.chrome?.webview ? window.chrome.webview.postMessage({ action: "popout-logs" }) : window.open("/?view=logs", "_blank") },
        { label: "Open Folder", onClick: () => window.chrome?.webview?.postMessage({ action: "open-logs-folder" }) },
        { label: "Clear", onClick: () => { state.logs = []; renderDrawerContent("logs"); } }
      ]));

      drawerBody.appendChild(UI.ActionChips([
        { label: "All", primary: logFilter === "all", onClick: () => { state.logFilter = "all"; renderDrawerContent("logs"); } },
        { label: "Steps", primary: logFilter === "steps", onClick: () => { state.logFilter = "steps"; renderDrawerContent("logs"); } },
        { label: "Server", primary: logFilter === "server", onClick: () => { state.logFilter = "server"; renderDrawerContent("logs"); } },
        { label: "Commands", primary: logFilter === "command", onClick: () => { state.logFilter = "command"; renderDrawerContent("logs"); } },
        { label: "Errors", primary: logFilter === "errors", onClick: () => { state.logFilter = "errors"; renderDrawerContent("logs"); } }
      ]));

      const logBox = document.createElement("div");
      logBox.id = "drawer-log-console";
      logBox.className = "log-scroll rounded-xl border border-slate-800 bg-slate-950 p-3 h-[380px] overflow-y-auto space-y-1 select-text";
      drawerBody.appendChild(logBox);
      renderLogsInto(logBox);
    } else if (tab === "settings") {
      const s = state.settings;
      const basic = document.createElement("div");
      basic.className = "rounded-xl border border-slate-800 bg-slate-900/70 p-4 space-y-3";
      basic.innerHTML = `
        <div class="font-semibold text-slate-200">General (Basic)</div>
        <div class="flex items-center justify-between gap-2">
          <span>Close Behavior</span>
          <select id="set-close-behavior" class="bg-slate-950 border border-slate-700 rounded-lg px-2.5 py-1 text-xs">
            <option value="ask">Ask every time</option>
            <option value="tray">Minimize to Tray</option>
            <option value="quit">Quit Completely</option>
          </select>
        </div>
        <label class="flex items-center justify-between">
          <span>Smart Auto-Yield</span>
          <input id="set-autoyield" type="checkbox" class="w-4 h-4 accent-indigo-600" />
        </label>
        <label class="flex items-center justify-between">
          <span>UI Perf Telemetry (ui-perf-*.jsonl)</span>
          <input id="set-telemetry" type="checkbox" class="w-4 h-4 accent-indigo-600" />
        </label>
        <div class="flex items-center justify-between gap-2">
          <div class="min-w-0 flex-1">
            <div>Models Folder</div>
            <div id="set-models-dir" class="text-[11px] text-slate-400 font-mono truncate"></div>
          </div>
          <button id="btn-browse-models" class="px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700">Browse...</button>
        </div>
      `;
      drawerBody.appendChild(basic);

      basic.querySelector("#set-close-behavior").value = s.closeBehavior;
      basic.querySelector("#set-autoyield").checked = s.autoYieldEnabled;
      basic.querySelector("#set-telemetry").checked = s.enableUiTelemetry;
      basic.querySelector("#set-models-dir").textContent = s.modelsDirectory || "--";
      basic.querySelector("#btn-browse-models").addEventListener("click", () => {
        window.chrome?.webview?.postMessage({ action: "browse-models-dir" });
      });

      if (s.uiMode === "advanced") {
        const adv = document.createElement("div");
        adv.className = "rounded-xl border border-slate-800 bg-slate-900/70 p-4 space-y-3";
        adv.innerHTML = `
          <div class="font-semibold text-indigo-300">Engine &amp; Cloud APIs (Advanced)</div>
          <div class="grid grid-cols-3 gap-2">
            <div><label class="block text-[11px] text-slate-400 mb-1">Context</label><input id="set-context" type="number" class="w-full bg-slate-950 border border-slate-700 rounded px-2 py-1" /></div>
            <div><label class="block text-[11px] text-slate-400 mb-1">GPU Layers</label><input id="set-gpu-layers" type="number" class="w-full bg-slate-950 border border-slate-700 rounded px-2 py-1" /></div>
            <div><label class="block text-[11px] text-slate-400 mb-1">Threads</label><input id="set-threads" type="number" class="w-full bg-slate-950 border border-slate-700 rounded px-2 py-1" /></div>
          </div>
          <div class="pt-2 border-t border-slate-800 space-y-2">
            <div class="flex justify-between"><span>Cloud API Key (DPAPI)</span><span class="text-amber-300">Cloud · Paid</span></div>
            <div class="flex gap-1.5">
              <select id="secret-provider" class="bg-slate-950 border border-slate-700 rounded px-2 py-1"><option value="openai">OpenAI</option><option value="anthropic">Anthropic</option><option value="gemini">Gemini</option></select>
              <input id="secret-value" type="password" placeholder="API key..." class="flex-1 bg-slate-950 border border-slate-700 rounded px-2 py-1" />
              <button id="btn-save-secret" class="px-2.5 py-1 rounded bg-indigo-600 text-white">Save</button>
            </div>
          </div>
        `;
        drawerBody.appendChild(adv);
        adv.querySelector("#set-context").value = s.contextLength;
        adv.querySelector("#set-gpu-layers").value = s.gpuLayers;
        adv.querySelector("#set-threads").value = s.threads;
        adv.querySelector("#btn-save-secret").addEventListener("click", async () => {
          const k = adv.querySelector("#secret-provider").value;
          const v = adv.querySelector("#secret-value").value.trim();
          if (!v) return;
          await api(`/api/secrets/${encodeURIComponent(k)}`, { method: "PUT", body: JSON.stringify({ value: v }) });
          adv.querySelector("#secret-value").value = "";
          showBanner(`Saved encrypted API key for ${k}.`);
        });
      }

      drawerBody.appendChild(UI.ActionChips([
        {
          label: "Save Settings",
          primary: true,
          onClick: async (b) => {
            const patch = {
              closeBehavior: basic.querySelector("#set-close-behavior").value,
              autoYieldEnabled: basic.querySelector("#set-autoyield").checked,
              enableUiTelemetry: basic.querySelector("#set-telemetry").checked
            };
            const ctxEl = drawerBody.querySelector("#set-context");
            if (ctxEl) {
              patch.contextLength = parseInt(ctxEl.value || "4096", 10);
              patch.gpuLayers = parseInt(drawerBody.querySelector("#set-gpu-layers").value || "-1", 10);
              patch.threads = parseInt(drawerBody.querySelector("#set-threads").value || "0", 10);
            }
            await saveSettingsPatch(patch);
            b.textContent = "Saved ✓";
          }
        },
        {
          label: "View Perf Summary",
          onClick: async () => {
            const sum = await api("/api/telemetry/summary");
            showBanner(`UI Perf: ${sum.eventCount} events · Peak App CPU ${sum.peakAppCpuPercent}% · Peak WebView2 CPU ${sum.peakWebViewCpuPercent}% · WebView2 RAM ${sum.peakWebViewRamMb} MB · Max DOM ${sum.maxDomNodes}`);
          }
        }
      ]));
    }

    Tel.track("render", `drawer:${tab}`, t0);
  }

  document.getElementById("hud-model-btn").addEventListener("click", () => openDrawer("models"));
  document.getElementById("btn-drawer-setup").addEventListener("click", () => openDrawer("setup"));
  document.getElementById("btn-drawer-settings").addEventListener("click", () => openDrawer("settings"));
  document.getElementById("btn-drawer-logs").addEventListener("click", () => openDrawer("logs"));
  document.getElementById("btn-close-drawer").addEventListener("click", closeDrawer);
  drawerBackdrop.addEventListener("click", closeDrawer);
  document.querySelectorAll(".dtab").forEach(btn => {
    btn.addEventListener("click", () => {
      state.drawerTab = btn.dataset.dtab;
      renderDrawerContent(state.drawerTab);
    });
  });

  // =========================================================================
  // COMMAND PALETTE (Ctrl+K)
  // =========================================================================
  const palBackdrop = document.getElementById("palette-backdrop");
  const palInput = document.getElementById("palette-input");
  const palList = document.getElementById("palette-list");

  const paletteCommands = [
    { name: "Switch / Download Models", hint: "Models", run: () => openDrawer("models") },
    { name: "Start / Stop Local Engine", hint: "Engine", run: () => document.getElementById("btn-hud-engine").click() },
    { name: "Open Setup & Component Readiness", hint: "Setup", run: () => openDrawer("setup") },
    { name: "Open Color-Coded Live Logs", hint: "Logs", run: () => openDrawer("logs") },
    { name: "Pop Out Engine Logs Window", hint: "Window", run: () => window.chrome?.webview?.postMessage({ action: "popout-logs" }) },
    { name: "Open Settings & Telemetry Summary", hint: "Settings", run: () => openDrawer("settings") },
    { name: "Toggle Basic / Advanced Mode", hint: "UI", run: () => saveSettingsPatch({ uiMode: state.settings.uiMode === "basic" ? "advanced" : "basic" }) },
    { name: "Toggle Offline / Online Mode", hint: "Privacy", run: () => saveSettingsPatch({ onlineModeEnabled: !state.settings.onlineModeEnabled }) },
    { name: "Collapse All Thought Blocks", hint: "Chat", run: () => state.thoughtBlocks.forEach(tb => tb.setCollapsed(true)) }
  ];

  function renderPalette(q = "") {
    palList.innerHTML = "";
    paletteCommands
      .filter(c => c.name.toLowerCase().includes(q.toLowerCase()))
      .forEach(c => {
        const b = document.createElement("button");
        b.className = "w-full px-3 py-2 rounded-lg hover:bg-slate-800 flex items-center justify-between text-left";
        const n = document.createElement("span");
        n.className = "font-medium text-slate-200";
        n.textContent = c.name;
        const h = document.createElement("span");
        h.className = "font-mono text-slate-500";
        h.textContent = c.hint;
        b.append(n, h);
        b.addEventListener("click", () => { closePalette(); c.run(); });
        palList.appendChild(b);
      });
  }

  function openPalette() {
    renderPalette("");
    palInput.value = "";
    palBackdrop.classList.remove("hidden");
    palInput.focus();
    Tel.track("click", "command-palette-open");
  }
  function closePalette() { palBackdrop.classList.add("hidden"); }

  document.getElementById("btn-palette").addEventListener("click", openPalette);
  palInput.addEventListener("input", () => renderPalette(palInput.value));
  palBackdrop.addEventListener("click", e => { if (e.target === palBackdrop) closePalette(); });
  window.addEventListener("keydown", e => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
      e.preventDefault();
      palBackdrop.classList.contains("hidden") ? openPalette() : closePalette();
    } else if (e.key === "Escape") {
      closePalette();
      closeDrawer();
    }
  });

  // =========================================================================
  // INITIALIZATION & EVENT WIRING
  // =========================================================================
  document.getElementById("btn-mode-basic").addEventListener("click", () => saveSettingsPatch({ uiMode: "basic" }));
  document.getElementById("btn-mode-advanced").addEventListener("click", () => saveSettingsPatch({ uiMode: "advanced" }));
  document.getElementById("btn-online-toggle").addEventListener("click", () => saveSettingsPatch({ onlineModeEnabled: !state.settings.onlineModeEnabled }));

  document.querySelectorAll(".purpose-btn").forEach(btn => {
    btn.addEventListener("click", async () => {
      await saveSettingsPatch({ activePurpose: btn.dataset.purpose });
      state.catalog = await api(`/api/models/catalog?purpose=${encodeURIComponent(btn.dataset.purpose)}`);
      updateHudModelChip();
      if (state.drawerTab === "models") renderDrawerContent("models");
    });
  });

  if (window.chrome?.webview) {
    window.chrome.webview.addEventListener("message", ev => {
      if (ev.data?.type === "models-dir-updated") {
        state.settings.modelsDirectory = ev.data.path;
        renderSettingsState();
      }
    });
  }

  document.getElementById("welcome-chips").appendChild(UI.ActionChips([
    { label: "Choose / Download Model", primary: true, onClick: () => openDrawer("models") },
    { label: "Check Setup & Components", onClick: () => openDrawer("setup") },
    { label: "Command Palette (Ctrl+K)", onClick: openPalette }
  ]));

  async function loadAll() {
    const t0 = performance.now();
    const [health, hw, settings, catalog, tools, setup] = await Promise.all([
      api("/api/health"),
      api("/api/hardware"),
      api("/api/settings"),
      api("/api/models/catalog"),
      api("/api/tools"),
      api("/api/setup/status")
    ]);

    state.settings = settings;
    state.hardware = hw;
    state.catalog = catalog;
    state.tools = tools;
    state.setup = setup;
    state.runtimeInstall = setup.installProgress;

    Tel.setEnabled(settings.enableUiTelemetry);
    document.getElementById("app-version").textContent = `v${health.version}`;
    const gpu = hw.gpus?.[0];
    document.getElementById("hardware-mini").textContent =
      gpu ? `${gpu.name} (${formatGb(gpu.vramBytes)})` : `${hw.cpuName} · ${formatGb(hw.totalRamBytes)} RAM`;

    renderSettingsState();
    updateHudModelChip();
    await refreshResourcesAndEngine();
    renderGlobalDownloadsBar();

    if (!settings.setupCompleted) {
      openDrawer("setup");
    }
    Tel.track("init", "app-loaded", t0);
  }

  startLogStream(() => document.getElementById("drawer-log-console"));
  loadAll();
  setInterval(refreshResourcesAndEngine, 5000);
})();

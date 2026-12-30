// Standardized reusable UI primitive library for LocalAI.
// Shared across Chat, Slim HUD, Slide-Over Drawers (Models, Setup, Logs, Settings), and Command Palette.
(() => {
  const TONE_MAP = {
    success: "bg-emerald-950/80 text-emerald-300 border-emerald-700/60",
    warning: "bg-amber-950/80 text-amber-300 border-amber-700/60",
    error: "bg-rose-950/80 text-rose-300 border-rose-700/60",
    primary: "bg-indigo-950/80 text-indigo-300 border-indigo-700/60",
    sky: "bg-sky-950/80 text-sky-300 border-sky-700/60",
    violet: "bg-violet-950/80 text-violet-300 border-violet-700/60",
    teal: "bg-teal-950/80 text-teal-300 border-teal-700/60",
    neutral: "bg-slate-800/90 text-slate-300 border-slate-700"
  };

  function StatusPill(label, tone = "neutral") {
    const el = document.createElement("span");
    const cls = TONE_MAP[tone] || TONE_MAP.neutral;
    el.className = `inline-flex items-center px-2 py-0.5 rounded-full border text-[11px] font-medium shrink-0 ${cls}`;
    el.textContent = label;
    return el;
  }

  function StepRow(title, detail = null, state = "done") {
    const row = document.createElement("div");
    row.className = "flex items-start gap-2 text-xs py-1";

    const icon = document.createElement("span");
    icon.className = "font-mono shrink-0 mt-0.5";
    if (state === "done") {
      icon.textContent = "✓";
      icon.classList.add("text-emerald-400");
    } else if (state === "running") {
      icon.textContent = "●";
      icon.classList.add("text-indigo-400", "hud-pulse");
    } else if (state === "error") {
      icon.textContent = "✕";
      icon.classList.add("text-rose-400");
    } else {
      icon.textContent = "○";
      icon.classList.add("text-slate-500");
    }

    const body = document.createElement("div");
    body.className = "min-w-0 flex-1";
    const t = document.createElement("div");
    t.className = "font-medium text-slate-200";
    t.textContent = title;
    body.appendChild(t);

    if (detail) {
      const d = document.createElement("div");
      d.className = "text-[11px] text-slate-400 font-mono break-all";
      d.textContent = detail;
      body.appendChild(d);
    }

    row.append(icon, body);
    return row;
  }

  function ThoughtBlock({ summary, steps = [], reasoning = "", expanded = false, hasError = false, onToggle = null }) {
    const box = document.createElement("div");
    box.className = `rounded-xl border ${hasError ? "border-rose-700/80" : "border-slate-800"} bg-slate-900/70 overflow-hidden`;

    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = "w-full px-3 py-2 flex items-center justify-between gap-2 text-xs hover:bg-slate-800/60 transition";

    const left = document.createElement("span");
    left.className = `flex items-center gap-2 font-medium ${hasError ? "text-rose-300" : "text-slate-400"}`;
    const chev = document.createElement("span");
    chev.className = "font-mono";
    chev.textContent = expanded ? "▾" : "▸";
    const sumEl = document.createElement("span");
    sumEl.textContent = summary;
    left.append(chev, sumEl);

    const badge = StatusPill(hasError ? "Error trace" : `${steps.length} steps`, hasError ? "error" : "neutral");
    btn.append(left, badge);

    const body = document.createElement("div");
    body.className = `px-3 pb-3 pt-2 border-t border-slate-800 space-y-2 ${expanded ? "" : "hidden"}`;

    const stepsList = document.createElement("div");
    stepsList.className = "divide-y divide-slate-800/60";
    steps.forEach(s => stepsList.appendChild(StepRow(s.title, s.detail, s.state || "done")));
    body.appendChild(stepsList);

    const note = document.createElement("div");
    note.className = `p-2.5 rounded-lg bg-slate-950 border border-slate-800 text-xs text-slate-400 whitespace-pre-wrap leading-relaxed ${reasoning ? "" : "hidden"}`;
    note.textContent = reasoning;
    body.appendChild(note);

    btn.addEventListener("click", () => {
      const wasOpen = !body.classList.contains("hidden");
      body.classList.toggle("hidden", wasOpen);
      chev.textContent = wasOpen ? "▸" : "▾";
      if (onToggle) onToggle(!wasOpen);
    });

    box.setCollapsed = (collapse) => {
      body.classList.toggle("hidden", collapse);
      chev.textContent = collapse ? "▸" : "▾";
    };

    box.update = ({ summary: nextSum, steps: nextSteps, reasoning: nextReason, hasError: nextErr, expanded: nextExp }) => {
      if (nextSum !== undefined) sumEl.textContent = nextSum;
      if (nextErr !== undefined) {
        box.className = `rounded-xl border ${nextErr ? "border-rose-700/80" : "border-slate-800"} bg-slate-900/70 overflow-hidden`;
        left.className = `flex items-center gap-2 font-medium ${nextErr ? "text-rose-300" : "text-slate-400"}`;
      }
      if (nextSteps) {
        stepsList.innerHTML = "";
        nextSteps.forEach(s => stepsList.appendChild(StepRow(s.title, s.detail, s.state || "done")));
        badge.textContent = nextErr ? "Error trace" : `${nextSteps.length} steps`;
        if (nextErr) badge.className = `inline-flex items-center px-2 py-0.5 rounded-full border text-[11px] font-medium shrink-0 ${TONE_MAP.error}`;
      }
      if (nextReason !== undefined) {
        note.textContent = nextReason;
        note.classList.toggle("hidden", !nextReason);
      }
      if (nextExp !== undefined) {
        box.setCollapsed(!nextExp);
      }
    };

    box.append(btn, body);
    return box;
  }

  function ActionChips(chips = []) {
    const row = document.createElement("div");
    row.className = "flex flex-wrap gap-1.5 pt-1";
    chips.forEach(c => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = c.primary
        ? "tactile-btn px-3 py-1 rounded-full border border-indigo-500/70 bg-indigo-950/70 text-indigo-200 hover:bg-indigo-900/70 text-xs font-medium"
        : "tactile-btn px-3 py-1 rounded-full border border-slate-700 bg-slate-900 text-slate-300 hover:border-indigo-500/60 text-xs font-medium";
      btn.textContent = c.label;
      btn.addEventListener("click", () => c.onClick(btn));
      row.appendChild(btn);
    });
    return row;
  }

  function InfoCard({ title, subtitle = "", badge = null, badgeTone = "neutral", description = "", metrics = [], actionLabel = null, secondaryAction = null, onAction = null, onSecondary = null }) {
    const card = document.createElement("div");
    card.className = "rounded-xl border border-slate-800 bg-slate-900/70 p-3.5 space-y-2.5";

    const head = document.createElement("div");
    head.className = "flex items-start justify-between gap-2";
    const titles = document.createElement("div");
    titles.className = "min-w-0";
    const tEl = document.createElement("div");
    tEl.className = "font-semibold text-xs text-slate-100 truncate";
    tEl.textContent = title;
    const sEl = document.createElement("div");
    sEl.className = "text-[11px] text-slate-400 font-mono truncate";
    sEl.textContent = subtitle;
    titles.append(tEl, sEl);
    head.appendChild(titles);
    if (badge) head.appendChild(StatusPill(badge, badgeTone));
    card.appendChild(head);

    if (description) {
      const desc = document.createElement("div");
      desc.className = "text-xs text-slate-300 leading-relaxed";
      desc.textContent = description;
      card.appendChild(desc);
    }

    if (metrics.length > 0) {
      const grid = document.createElement("div");
      grid.className = `grid gap-1.5 ${metrics.length === 4 ? "grid-cols-2 sm:grid-cols-4" : "grid-cols-3"}`;
      metrics.forEach(m => {
        const cell = document.createElement("div");
        cell.className = "p-2 rounded-lg bg-slate-950/80 border border-slate-800/80";
        const ml = document.createElement("div");
        ml.className = "text-[10px] text-slate-500 uppercase";
        ml.textContent = m.label;
        const mv = document.createElement("div");
        mv.className = "font-mono text-xs text-slate-200 mt-0.5 truncate";
        mv.textContent = m.value;
        cell.append(ml, mv);
        grid.appendChild(cell);
      });
      card.appendChild(grid);
    }

    if (actionLabel || secondaryAction) {
      const foot = document.createElement("div");
      foot.className = "flex items-center justify-end gap-2 pt-1";
      if (secondaryAction) {
        const secBtn = document.createElement("button");
        secBtn.type = "button";
        secBtn.className = "px-2.5 py-1 rounded-lg border border-slate-700 bg-slate-800 hover:bg-slate-700 text-xs text-slate-200";
        secBtn.textContent = secondaryAction;
        if (onSecondary) secBtn.addEventListener("click", () => onSecondary(secBtn));
        foot.appendChild(secBtn);
      }
      if (actionLabel) {
        const actBtn = document.createElement("button");
        actBtn.type = "button";
        actBtn.className = "px-3 py-1 rounded-lg bg-indigo-600 hover:bg-indigo-500 text-xs font-medium text-white";
        actBtn.textContent = actionLabel;
        if (onAction) actBtn.addEventListener("click", () => onAction(actBtn));
        foot.appendChild(actBtn);
      }
      card.appendChild(foot);
    }

    return card;
  }

  window.UI = { StatusPill, StepRow, ThoughtBlock, ActionChips, InfoCard };
})();

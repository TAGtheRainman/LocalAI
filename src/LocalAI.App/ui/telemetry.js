// Isolated, removable UI & process footprint telemetry collector.
// Tracks screen transitions, render durations, and DOM growth against CPU/RAM samples.
(() => {
  const queue = [];
  let enabled = true;
  let flushTimer = null;

  function domCount() {
    return document.getElementsByTagName("*").length;
  }

  async function flush() {
    if (flushTimer) {
      clearTimeout(flushTimer);
      flushTimer = null;
    }
    if (!enabled || queue.length === 0) return;

    const batch = queue.splice(0, queue.length);
    try {
      await fetch("/api/telemetry/ui", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ events: batch })
      });
    } catch {
      // Never block UI on telemetry failures
    }
  }

  function scheduleFlush() {
    if (queue.length >= 8) {
      flush();
    } else if (!flushTimer) {
      flushTimer = setTimeout(flush, 2000);
    }
  }

  window.LocalAITelemetry = {
    setEnabled(val) {
      enabled = !!val;
      if (!enabled) queue.length = 0;
    },
    track(eventType, target, startMs = null, meta = null) {
      if (!enabled) return;
      const duration = typeof startMs === "number" ? Math.max(0, performance.now() - startMs) : 0;
      queue.push({
        eventType,
        target,
        renderDurationMs: Math.round(duration * 100) / 100,
        domNodeCount: domCount(),
        meta: meta ? String(meta) : null
      });
      scheduleFlush();
    },
    flush
  };

  // Lightweight baseline heartbeat while visible to compare idle vs active CPU/RAM
  setInterval(() => {
    if (enabled && !document.hidden) {
      window.LocalAITelemetry.track("heartbeat", "window", null, "visible");
    }
  }, 15000);
})();

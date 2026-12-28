import type { DanmakuEvent } from "@/types";

const CHAT_TRACK_COUNT = 12;
const TRACK_HEIGHT_PX = 32;
const CHAT_SCROLL_DURATION_SECONDS = 8;
const MAX_ACTIVE_CHATS = 80;
const MAX_ACTIVE_EVENTS = 3;
const EVENT_DISPLAY_DURATION_MS = 3500;
const LOOKBACK_SECONDS = 0.15;
const LOOKAHEAD_SECONDS = 0.1;

interface ActiveChat {
  id: string;
  element: HTMLSpanElement;
  trackIndex: number;
  spawnTime: number;
}

interface ActiveEventNotification {
  id: string;
  element: HTMLDivElement;
  spawnTime: number;
}

export interface DanmakuEngine {
  start(): void;
  stop(): void;
  reset(): void;
  destroy(): void;
}

export function createDanmakuEngine(
  video: HTMLVideoElement,
  events: DanmakuEvent[],
  overlay: HTMLElement
): DanmakuEngine {
  let animationId = 0;
  let running = false;

  // Pre-sort events by offsetSeconds
  const sortedEvents = [...events].sort(
    (a, b) => a.offsetSeconds - b.offsetSeconds
  );

  // Separate chats and non-chat events
  const chatEvents = sortedEvents.filter((e) => e.type === "chat");
  const nonChatEvents = sortedEvents.filter((e) => e.type !== "chat");

  let nextChatIndex = 0;
  let nextEventIndex = 0;

  // Track occupancy
  const activeChats: ActiveChat[] = [];
  const activeEventNotifications: ActiveEventNotification[] = [];

  let lastTime = 0;

  function spawnChat(event: DanmakuEvent, currentTime: number): void {
    // Garbage collect finished chats first
    while (
      activeChats.length > 0 &&
      currentTime - activeChats[0].spawnTime > CHAT_SCROLL_DURATION_SECONDS
    ) {
      const finished = activeChats.shift()!;
      if (finished.element.parentNode) {
        finished.element.remove();
      }
    }

    // Cap active chats
    if (activeChats.length >= MAX_ACTIVE_CHATS) {
      const oldest = activeChats.shift()!;
      if (oldest.element.parentNode) {
        oldest.element.remove();
      }
    }

    // Pick the least-occupied track
    const trackUsage = new Array<number>(CHAT_TRACK_COUNT).fill(0);
    for (const chat of activeChats) {
      if (chat.trackIndex < CHAT_TRACK_COUNT) {
        trackUsage[chat.trackIndex]++;
      }
    }
    let bestTrack = 0;
    let minUsage = Infinity;
    // Add some randomness to avoid all chats on the same "best" track
    const startTrack = Math.floor(Math.random() * CHAT_TRACK_COUNT);
    for (let offset = 0; offset < CHAT_TRACK_COUNT; offset++) {
      const trackIndex = (startTrack + offset) % CHAT_TRACK_COUNT;
      if (trackUsage[trackIndex] < minUsage) {
        minUsage = trackUsage[trackIndex];
        bestTrack = trackIndex;
      }
    }

    const element = document.createElement("span");
    element.className = "danmaku-chat";
    element.textContent = event.content || "";

    const color = event.color || "FFFFFF";
    const fontSize = event.fontSize || 25;
    const topPx = bestTrack * TRACK_HEIGHT_PX;

    element.style.cssText = [
      `color: #${color}`,
      `font-size: ${fontSize}px`,
      `top: ${topPx}px`,
      "position: absolute",
      "white-space: nowrap",
      "text-shadow: 1px 1px 2px rgba(0, 0, 0, 0.8)",
      "pointer-events: auto",
      "font-weight: 700",
      "will-change: transform",
      "left: 100%",
      `transform: translateX(0)`,
    ].join("; ");

    overlay.appendChild(element);

    activeChats.push({
      id: `chat-${event.offsetSeconds}-${Math.random().toString(36).slice(2, 8)}`,
      element,
      trackIndex: bestTrack,
      spawnTime: currentTime,
    });
  }

  function spawnEventNotification(event: DanmakuEvent): void {
    // Garbage collect finished notifications
    const now = performance.now();
    while (
      activeEventNotifications.length > 0 &&
      now - activeEventNotifications[0].spawnTime > EVENT_DISPLAY_DURATION_MS
    ) {
      const finished = activeEventNotifications.shift()!;
      if (finished.element.parentNode) {
        finished.element.remove();
      }
    }

    // Cap active notifications
    if (activeEventNotifications.length >= MAX_ACTIVE_EVENTS) {
      const oldest = activeEventNotifications.shift()!;
      if (oldest.element.parentNode) {
        oldest.element.remove();
      }
    }

    const element = document.createElement("div");
    element.className = `danmaku-event-notification danmaku-event-notification--${event.type}`;

    const userLabel = event.user ? `<strong>${escapeHtml(event.user)}</strong>` : "";
    const contentLabel = escapeHtml(event.content || "");

    let typeIcon = "";
    switch (event.type) {
      case "gift":
        typeIcon = "🎁 ";
        break;
      case "like":
        typeIcon = "❤️ ";
        break;
      case "member":
        typeIcon = "⭐ ";
        break;
      case "enter":
        typeIcon = "👤 ";
        break;
      case "superchat":
        typeIcon = "💬 ";
        break;
      default:
        typeIcon = "📌 ";
        break;
    }

    element.innerHTML = `${typeIcon}${userLabel} ${contentLabel}`;

    overlay.appendChild(element);

    activeEventNotifications.push({
      id: `event-${event.offsetSeconds}-${Math.random().toString(36).slice(2, 8)}`,
      element,
      spawnTime: performance.now(),
    });
  }

  function binarySearchFirst(
    arr: DanmakuEvent[],
    startIndex: number,
    target: number
  ): number {
    let low = startIndex;
    let high = arr.length - 1;
    while (low <= high) {
      const mid = Math.floor((low + high) / 2);
      if (arr[mid].offsetSeconds < target) {
        low = mid + 1;
      } else {
        high = mid - 1;
      }
    }
    return low;
  }

  function tick(): void {
    if (!running) return;

    const currentTime = video.currentTime;

    // If seeking backwards, reset
    if (currentTime < lastTime - 0.5) {
      resetState();
    }
    lastTime = currentTime;

    const lookback = currentTime - LOOKBACK_SECONDS;
    const lookahead = currentTime + LOOKAHEAD_SECONDS;

    // Binary search to find the start of new chats
    nextChatIndex = binarySearchFirst(chatEvents, nextChatIndex, lookback);
    // Spawn chats within the window
    while (nextChatIndex < chatEvents.length && chatEvents[nextChatIndex].offsetSeconds <= lookahead) {
      spawnChat(chatEvents[nextChatIndex], currentTime);
      nextChatIndex++;
    }

    // Same for non-chat events
    nextEventIndex = binarySearchFirst(nonChatEvents, nextEventIndex, lookback);
    while (nextEventIndex < nonChatEvents.length && nonChatEvents[nextEventIndex].offsetSeconds <= lookahead) {
      spawnEventNotification(nonChatEvents[nextEventIndex]);
      nextEventIndex++;
    }

    // Update chat positions based on elapsed time since spawn
    const overlayWidth = overlay.clientWidth || video.clientWidth || 640;
    for (let i = activeChats.length - 1; i >= 0; i--) {
      const chat = activeChats[i];
      const elapsed = currentTime - chat.spawnTime;
      const progress = Math.max(0, Math.min(1, elapsed / CHAT_SCROLL_DURATION_SECONDS));
      const translateX = -overlayWidth * progress;
      chat.element.style.transform = `translateX(${translateX}px)`;

      // Remove finished chats
      if (elapsed > CHAT_SCROLL_DURATION_SECONDS + 0.5) {
        if (chat.element.parentNode) {
          chat.element.remove();
        }
        activeChats.splice(i, 1);
      }
    }

    // Garbage collect finished event notifications
    const now = performance.now();
    for (let i = activeEventNotifications.length - 1; i >= 0; i--) {
      const notif = activeEventNotifications[i];
      if (now - notif.spawnTime > EVENT_DISPLAY_DURATION_MS) {
        if (notif.element.parentNode) {
          notif.element.remove();
        }
        activeEventNotifications.splice(i, 1);
      }
    }

    animationId = requestAnimationFrame(tick);
  }

  function resetState(): void {
    // Clear all active elements
    for (const chat of activeChats) {
      if (chat.element.parentNode) {
        chat.element.remove();
      }
    }
    activeChats.length = 0;

    for (const notif of activeEventNotifications) {
      if (notif.element.parentNode) {
        notif.element.remove();
      }
    }
    activeEventNotifications.length = 0;

    // Reset indices to the beginning
    nextChatIndex = 0;
    nextEventIndex = 0;
	// Reset lastTime so a seek to 0 doesn't trigger another reset
    lastTime = 0;
  }

  function start(): void {
    if (running) return;
    running = true;
    resetState();
    lastTime = video.currentTime;
    animationId = requestAnimationFrame(tick);
  }

  function stop(): void {
    running = false;
    if (animationId) {
      cancelAnimationFrame(animationId);
      animationId = 0;
    }
  }

  function reset(): void {
    stop();
    resetState();
    start();
  }

  function destroy(): void {
    stop();
    resetState();
  }

  return { start, stop, reset, destroy };
}

function escapeHtml(text: string): string {
  const div = document.createElement("div");
  div.textContent = text;
  return div.innerHTML;
}

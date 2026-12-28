import { expect, test, type Page, type TestInfo } from "@playwright/test";

const now = "2026-08-02T12:00:00Z";
const room = {
  id: "room-1",
  platform: 0,
  platformName: "哔哩哔哩",
  sourceUrl: "https://live.example/123",
  originalLiveRoomUrl: "https://live.example/123",
  normalizedUrl: "https://live.example/123",
  roomId: "123456",
  title: "夏日音乐直播间",
  anchorName: "示例主播",
  isPinned: true,
  isPriority: false,
  overrides: {},
  effectiveSettings: {
    preferredQuality: "origin",
    outputFormat: 0,
    saveMode: 1,
    recordingTemplate: 0,
    segmentDurationMinutes: 30,
    enableAutoReconnect: true,
    reconnectDelayMaxSeconds: 60,
    readWriteTimeoutMilliseconds: 30000,
    enableDanmakuRecording: true,
    danmakuIncludeNonChatEvents: false,
    danmakuMinPollIntervalMilliseconds: 1000,
    danmakuRetryDelayMaxSeconds: 30
  },
  isEnabled: true,
  availabilityStatus: 2,
  currentRecordingState: 2,
  lastAutoStartDecisionCode: "started",
  lastAutoStartDecisionSummary: "已自动开始录制",
  lastAutoStartDecisionDetail: "直播状态确认后创建录制会话。",
  lastAutoStartDecisionAt: now,
  lastCheckedAt: now,
  createdAt: now,
  updatedAt: now
};

const task = {
  id: "task-1",
  liveRoomId: room.id,
  recordSessionId: "session-12345678",
  segmentIndex: 1,
  liveRoomTitle: room.title,
  platform: 0,
  roomId: room.roomId,
  status: 4,
  preferredQuality: "origin",
  outputFormat: 0,
  outputFilePath: "/volume1/录制/示例主播/2026-08-02/分片-001.mp4",
  createdAt: now,
  startedAt: now,
  endedAt: now,
  durationSeconds: 1800,
  uploadStatus: 0
};

const session = {
  id: "session-12345678",
  liveRoomId: room.id,
  liveRoomTitle: room.title,
  anchorName: room.anchorName,
  platform: 0,
  roomId: room.roomId,
  status: 4,
  preferredQuality: "origin",
  outputFormat: 0,
  saveMode: 1,
  activeSegmentIndex: 0,
  segmentCount: 1,
  createdAt: now,
  startedAt: now,
  endedAt: now,
  totalFileSizeBytes: 8_589_934_592,
  totalDanmakuMessageCount: 2680,
  uploadedSegmentCount: 0,
  failedUploadSegmentCount: 0,
  uploadingSegmentCount: 0,
  tasks: [task]
};

const sessionDetail = {
  session,
  timeline: {
    anchorAt: now,
    totalDurationSeconds: 5400,
    segments: Array.from({ length: 3 }, (_, index) => ({
      recordTaskId: `task-${index + 1}`,
      segmentIndex: index + 1,
      status: 4,
      startedAt: new Date(Date.parse(now) + index * 1_800_000).toISOString(),
      endedAt: new Date(Date.parse(now) + (index + 1) * 1_800_000).toISOString(),
      offsetSeconds: index * 1800,
      durationSeconds: 1800,
      label: `/volume1/录制/示例主播/2026-08-02/分片-${String(index + 1).padStart(3, "0")}.mp4`,
      detail: "录制完成"
    })),
    events: [],
    heatBuckets: []
  },
  logs: []
};

const uploadTask = {
  recordTaskId: task.id,
  recordSessionId: session.id,
  liveRoomId: room.id,
  liveRoomTitle: room.title,
  platform: room.platform,
  roomId: room.roomId,
  segmentIndex: 1,
  outputFormat: 0,
  filePath: task.outputFilePath,
  fileSizeBytes: 8_589_934_592,
  uploadStatus: 0,
  uploadProgressPercent: 0,
  uploadAttemptCount: 0,
  createdAt: now
};

const recordingFailure = {
  recordTaskId: "failed-task-1",
  recordSessionId: "failed-session-1",
  liveRoomId: room.id,
  liveRoomTitle: room.title,
  roomId: room.roomId,
  platformName: room.platformName,
  segmentIndex: 7,
  failureKind: "ReadableFragment",
  failureLabel: "异常退出分片",
  recommendedAction: "文件可以读取。确认内容有效后，将它转为待上传任务。",
  errorMessage: "FFmpeg 异常退出；原始文件会保留，不会被修复流程覆盖。",
  filePath: "/volume1/录制/示例主播/2026-08-02/一个用于验证窄屏换行的很长文件名-007.mp4",
  fileSizeBytes: 4_294_967_296,
  durationSeconds: 1789,
  fileExists: true,
  canAccept: true,
  canRepair: false,
  canRetryRoom: false,
  isRepairing: false,
  createdAt: now
};

const dashboard = {
  activeRecordingCount: 1,
  liveRoomCount: 3,
  offlineRoomCount: 5,
  totalRoomCount: 8,
  todayRecordingSeconds: 12600,
  todayDataBytes: 32_212_254_720,
  todayDanmakuCount: 12860,
  activeSessionCount: 1,
  recentErrorCount: 2,
  currentErrorCount: 0,
  storageStatus: {
    isEnabled: true,
    isAvailable: true,
    hasEnoughSpace: true,
    message: "空间充足",
    checkedPath: "/volume1/录制/示例主播/2026-08-02",
    totalBytes: 1_000_000_000_000,
    usedBytes: 750_000_000_000,
    availableBytes: 250_000_000_000,
    requiredBytes: 100_000_000_000,
    tier: "Green",
    usagePercent: 75,
    freePercent: 25,
    greenThresholdPercent: 30,
    redThresholdPercent: 10
  },
  recentSessions: [session],
  topRooms: [{ liveRoomId: room.id, title: room.title, anchorName: room.anchorName, platformName: room.platformName, roomId: room.roomId, sessionCount: 1, totalDurationSeconds: 12600 }],
  pendingTranscodeCount: 2,
  pendingUploadCount: 3,
  queuedDataBytes: 4_294_967_296
};

async function mockApi(page: Page) {
  await page.addInitScript(() => {
    localStorage.setItem("live-recorder-token", "e2e-token");
    localStorage.setItem("live-recorder-user", JSON.stringify({
      userId: "e2e-user",
      username: "tester",
      displayName: "界面测试"
    }));
  });

  await page.route(/^http:\/\/127\.0\.0\.1:47173\/api\//, async (route) => {
    const url = new URL(route.request().url());
    const path = url.pathname;
    let body: unknown = {};

    if (path === "/api/dashboard") body = dashboard;
    else if (path === "/api/live-rooms") body = [room];
    else if (path === "/api/record-sessions/page") body = {
      items: [session],
      totalCount: 1,
      skip: 0,
      take: 20,
      totalSessionCount: 1,
      activeSessionCount: 0,
      totalTaskCount: 1,
      totalDanmakuCount: session.totalDanmakuMessageCount
    };
    else if (path === `/api/record-sessions/${session.id}`) body = sessionDetail;
    else if (path === "/api/record-sessions") body = [session];
    else if (path === "/api/record-tasks/upload-status") body = {
      items: [uploadTask],
      totalCount: 1,
      notUploadedCount: 1,
      failedArtifactCount: 0,
      succeededCount: 0,
      failedCount: 0,
      queuedCount: 0,
      uploadingCount: 0,
      waitingRetryCount: 0,
      matchingRetryableCount: 0,
      queueHealth: { state: "Healthy", isPaused: false }
    };
    else if (path === "/api/recovery/recording-failures") body = {
      items: [recordingFailure],
      totalCount: 1
    };
    else if (path === "/api/recovery") body = {
      storage: dashboard.storageStatus,
      liveRooms: [],
      finalizations: []
    };
    else if (path === "/api/operations") body = { items: [], totalCount: 0 };
    else if (path === "/api/settings") body = {};
    else if (path.includes("/record-sessions/stream")) {
      await route.fulfill({ status: 200, contentType: "text/event-stream", body: "" });
      return;
    }

    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
  });
}

async function expectNoDocumentOverflow(page: Page) {
  await expect.poll(() => page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    clientWidth: document.documentElement.clientWidth
  }))).toEqual(await page.evaluate(() => ({
    scrollWidth: document.documentElement.clientWidth,
    clientWidth: document.documentElement.clientWidth
  })));
}

async function capture(page: Page, testInfo: TestInfo, name: string) {
  await page.screenshot({ path: testInfo.outputPath(`${name}.png`), fullPage: true });
}

test.beforeEach(async ({ page }) => {
  page.on("pageerror", (error) => console.error("[browser pageerror]", error.message));
  page.on("console", (message) => {
    if (message.type() === "error") console.error("[browser console]", message.text());
  });
  await mockApi(page);
});

test("login preserves the product hierarchy without viewport overflow", async ({ page }, testInfo) => {
  await page.addInitScript(() => localStorage.clear());
  await page.goto("/login");
  await expect(page.getByRole("heading", { name: "Live Recorder" })).toBeVisible();
  await expect(page.getByText("欢迎回来", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: /登录控制台/ })).toBeVisible();
  await expectNoDocumentOverflow(page);
  await capture(page, testInfo, "login");
});

test("dashboard keeps storage semantics and the shell within the viewport", async ({ page }, testInfo) => {
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "运行中心" })).toBeVisible();
  const storage = page.getByTestId("storage-capacity");
  await expect(storage).toContainText("75.0%");
  await expect(storage).toContainText("已使用");
  await expect(storage).toContainText("25.0%");
  if ((page.viewportSize()?.width ?? 0) <= 768) {
    const avatarGeometry = await page
      .locator('header button:has([data-slot="avatar"])')
      .evaluate((button) => {
        const avatar = button.querySelector<HTMLElement>('[data-slot="avatar"]')!;
        const fallback = button.querySelector<HTMLElement>('[data-slot="avatar-fallback"]')!;
        const buttonRect = button.getBoundingClientRect();
        const avatarRect = avatar.getBoundingClientRect();
        const fallbackRect = fallback.getBoundingClientRect();
        return {
          radius: getComputedStyle(avatar).borderRadius,
          buttonDelta: Math.abs(buttonRect.width - buttonRect.height),
          avatarDelta: Math.abs(avatarRect.width - avatarRect.height),
          fallbackDelta: Math.abs(fallbackRect.width - fallbackRect.height)
        };
      });
    expect(avatarGeometry.radius).not.toBe("0px");
    expect(avatarGeometry.buttonDelta).toBeLessThanOrEqual(1);
    expect(avatarGeometry.avatarDelta).toBeLessThanOrEqual(1);
    expect(avatarGeometry.fallbackDelta).toBeLessThanOrEqual(1);
  }
  await expectNoDocumentOverflow(page);
  await capture(page, testInfo, "dashboard");
});

test("mobile navigation uses the sidebar sheet and marks the active route", async ({ page }, testInfo) => {
  test.skip((page.viewportSize()?.width ?? 0) > 768, "mobile navigation contract");
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "运行中心" })).toBeVisible();

  const trigger = page.locator("header").getByRole("button", { name: "Toggle Sidebar" });
  await expect(trigger).toBeVisible();
  await expect(page.locator('[data-sidebar="sidebar"][data-mobile="true"]')).toHaveCount(0);
  const tapHighlight = await trigger.evaluate((element) =>
    getComputedStyle(element).webkitTapHighlightColor
  );
  expect(tapHighlight).toBe("rgba(0, 0, 0, 0)");

  await trigger.click();
  const sheet = page.locator('[data-sidebar="sidebar"][data-mobile="true"]');
  await expect(sheet).toBeVisible();
  const recordLink = sheet.getByRole("link", { name: "直播间", exact: true });
  await expect(recordLink).toBeVisible();
  await recordLink.click();
  await expect(page).toHaveURL(/\/live-rooms$/);
  await expect(sheet).toBeHidden();

  await trigger.click();
  const reopened = page.locator('[data-sidebar="sidebar"][data-mobile="true"]');
  const activeLink = reopened.getByRole("link", { name: "直播间", exact: true });
  await expect(activeLink).toHaveAttribute("data-active", "true");
  const inactiveLink = reopened.getByRole("link", { name: "系统设置", exact: true });
  const activeColors = await activeLink.evaluate((element) => ({
    background: getComputedStyle(element).backgroundColor
  }));
  const inactiveColors = await inactiveLink.evaluate((element) => ({
    background: getComputedStyle(element).backgroundColor
  }));
  expect(activeColors.background).not.toBe("rgba(0, 0, 0, 0)");
  expect(activeColors.background).not.toBe(inactiveColors.background);
  await capture(page, testInfo, "mobile-navigation-active");
});

test("dark mode gives teleported overlays dark surfaces and borders", async ({ page }) => {
  await page.context().addCookies([
    { name: "vite-ui-theme", value: "dark", url: "http://127.0.0.1:47173" }
  ]);
  await page.goto("/");
  await expect(page.locator("html")).toHaveClass(/\bdark\b/);

  await page.locator('header button:has([data-slot="avatar"])').click();
  const dropdown = page.locator('[data-slot="dropdown-menu-content"][data-state="open"]').first();
  await expect(dropdown).toBeVisible();
  const colors = await dropdown.evaluate((element) => {
    const style = getComputedStyle(element);
    const isDark = (value: string) => {
      if (value.startsWith("rgb")) {
        const channels = value.match(/[\d.]+/g)?.map(Number) ?? [];
        return channels.length >= 3 && (channels[0] + channels[1] + channels[2]) / 3 < 90;
      }
      const oklch = value.match(/oklch\(\s*([\d.]+)/);
      return oklch ? Number(oklch[1]) < 0.45 : false;
    };
    return {
      background: style.backgroundColor,
      backgroundIsDark: isDark(style.backgroundColor),
      borderWidth: parseFloat(style.borderTopWidth),
      border: style.borderTopColor,
      borderIsDark: isDark(style.borderTopColor)
    };
  });
  expect(colors.backgroundIsDark).toBe(true);
  expect(colors.borderWidth).toBeGreaterThanOrEqual(1);
  expect(colors.border).not.toBe(colors.background);
});

test("live room table, drawer and dialog retain their final actions", async ({ page }, testInfo) => {
  await page.goto("/live-rooms");
  await expect(page.getByText("直播间列表", { exact: true })).toBeVisible();
  await expectNoDocumentOverflow(page);

  if ((page.viewportSize()?.width ?? 0) > 768) {
    const actionHeader = page.getByRole("columnheader", { name: "操作" }).last();
    await expect(actionHeader).toBeVisible();
    const tableScroll = page.locator('[data-slot="table-container"]').first();
    await expect(tableScroll).toBeVisible();
    const dimensions = await tableScroll.evaluate((element) => ({
      clientWidth: element.clientWidth,
      scrollWidth: element.scrollWidth
    }));
    if (dimensions.scrollWidth > dimensions.clientWidth + 1) {
      await tableScroll.evaluate((element) => {
        element.scrollLeft = element.scrollWidth;
      });
    }
    const box = await actionHeader.boundingBox();
    expect(box && box.x >= -1 && box.x + box.width <= (page.viewportSize()?.width ?? 0) + 1).toBe(true);
    if (dimensions.scrollWidth > dimensions.clientWidth + 1) {
      await tableScroll.evaluate((element) => {
        element.scrollLeft = 0;
      });
    }
  }

  await page.getByRole("button", { name: /^查看/ }).first().click();
  const drawer = page.locator(".right-drawer");
  const drawerFooter = page.locator(".right-drawer__footer");
  await expect(drawerFooter).toBeVisible();
  if ((page.viewportSize()?.width ?? 0) <= 768) {
    const viewportWidth = page.viewportSize()?.width ?? 0;
    await expect.poll(async () => {
      const box = await drawer.boundingBox();
      return Boolean(box && box.x >= -1 && box.x + box.width <= viewportWidth + 1);
    }).toBe(true);
    if (viewportWidth <= 640) {
      const box = await drawer.boundingBox();
      expect(Math.round(box?.width ?? 0)).toBe(viewportWidth);
    }
    const drawerBody = page.locator(".right-drawer__body");
    const bodyOverflow = await drawerBody.evaluate((element) => ({
      clientWidth: element.clientWidth,
      scrollWidth: element.scrollWidth,
      overflowY: getComputedStyle(element).overflowY
    }));
    expect(bodyOverflow.scrollWidth).toBeLessThanOrEqual(bodyOverflow.clientWidth);
    expect(bodyOverflow.overflowY).toBe("auto");
    await drawerBody.evaluate((element) => { element.scrollTop = element.scrollHeight; });
    const lastDetailRow = page.locator(".detail-panel__descriptions > div").last();
    await expect(lastDetailRow).toBeVisible();
    const lastRowBox = await lastDetailRow.boundingBox();
    const fixedFooterBox = await drawerFooter.boundingBox();
    expect(lastRowBox && fixedFooterBox && lastRowBox.y + lastRowBox.height)
      .toBeLessThanOrEqual((fixedFooterBox?.y ?? 0) + 1);
  }
  const footerBox = await drawerFooter.boundingBox();
  expect(footerBox && footerBox.y + footerBox.height).toBeLessThanOrEqual((page.viewportSize()?.height ?? 0) + 1);
  await capture(page, testInfo, "live-room-drawer");
  await page.getByRole("button", { name: "关闭", exact: true }).click();
  await expect(drawerFooter).toBeHidden();

  await page.getByRole("button", { name: "新增直播间" }).click();
  const dialogFooter = page.locator('[data-slot="dialog-footer"]');
  await expect(dialogFooter).toBeVisible();
  const dialogFooterBox = await dialogFooter.boundingBox();
  expect(dialogFooterBox && dialogFooterBox.y + dialogFooterBox.height).toBeLessThanOrEqual((page.viewportSize()?.height ?? 0) + 1);
  await page.getByRole("button", { name: "取消", exact: true }).click();
  await expect(dialogFooter).toBeHidden();
  await capture(page, testInfo, "live-rooms");
});

test("mobile live room list paginates large collections", async ({ page }) => {
  test.skip((page.viewportSize()?.width ?? 0) > 768, "mobile-only pagination contract");
  const manyRooms = Array.from({ length: 25 }, (_, index) => ({
    ...room,
    id: `room-${index + 1}`,
    roomId: String(100000 + index + 1),
    title: `分页直播间 ${index + 1}`,
    anchorName: `分页主播 ${index + 1}`
  }));
  await page.route("**/api/live-rooms", async (route) => {
    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(manyRooms) });
  });

  await page.goto("/live-rooms");
  await expect(page.locator(".room-card")).toHaveCount(8);
  await expect(page.getByText("分页直播间 1", { exact: true })).toBeVisible();
  await page.locator(".mobile-room-pagination").getByRole("button", { name: "下一页" }).click();
  await expect(page.getByText("分页直播间 9", { exact: true })).toBeVisible();
  await expect(page.locator(".room-card")).toHaveCount(8);
});

test("record task cards and tables expose one primary action", async ({ page }, testInfo) => {
  await page.goto("/record-tasks");
  await expect(page.getByRole("heading", { name: "录制任务" })).toBeVisible();
  if ((page.viewportSize()?.width ?? 0) <= 768) {
    if ((page.viewportSize()?.width ?? 0) <= 768) {
    await expect(page.getByText("示例主播 · 123456", { exact: true })).toBeVisible();
  } else {
    await expect(page.getByText("示例主播", { exact: true }).first()).toBeVisible();
  }
  } else {
    await expect(page.getByText("示例主播", { exact: true }).first()).toBeVisible();
  }
  if ((page.viewportSize()?.width ?? 0) <= 768) {
    const tapHighlight = await page.getByRole("button", { name: "刷新", exact: true }).evaluate((element) =>
      getComputedStyle(element).webkitTapHighlightColor
    );
    expect(tapHighlight).toBe("rgba(0, 0, 0, 0)");
  }
  await expect(page.getByPlaceholder(/搜索直播间/)).toBeVisible();
  await expect(page.getByRole("button", { name: /查看/ }).first()).toBeVisible();
  await expect(page.getByRole("button", { name: /更多/ }).first()).toBeVisible();
  await expectNoDocumentOverflow(page);
  await capture(page, testInfo, "record-tasks");
});

test("record sessions paginate on the server and bound the rendered page", async ({ page }, testInfo) => {
  const allSessions = Array.from({ length: 200 }, (_, index) => ({
    ...session,
    id: `session-${index + 1}`,
    liveRoomTitle: `分页录制会话 ${index + 1}`,
    roomId: String(200000 + index + 1),
    tasks: [{ ...task, id: `task-${index + 1}`, recordSessionId: `session-${index + 1}` }]
  }));
  const requests: Array<{ skip: number; take: number }> = [];

  await page.route("**/api/record-sessions/page**", async (route) => {
    const url = new URL(route.request().url());
    const skip = Number(url.searchParams.get("skip") || 0);
    const take = Number(url.searchParams.get("take") || 20);
    requests.push({ skip, take });
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        items: allSessions.slice(skip, skip + take),
        totalCount: allSessions.length,
        skip,
        take,
        totalSessionCount: allSessions.length,
        activeSessionCount: 0,
        totalTaskCount: allSessions.length,
        totalDanmakuCount: allSessions.length * session.totalDanmakuMessageCount
      })
    });
  });

  await page.goto("/record-tasks");
  const expectedPageSize = (page.viewportSize()?.width ?? 0) <= 768 ? 8 : 12;
  await expect.poll(() => requests.length).toBeGreaterThan(0);
  expect(requests[0]).toEqual({ skip: 0, take: expectedPageSize });
  await expect(page.getByText("当前页 " + expectedPageSize + " / 共 200")).toBeVisible();
  await expect(page.locator((page.viewportSize()?.width ?? 0) <= 768 ? ".session-card" : ".session-panel"))
    .toHaveCount(expectedPageSize);
  const renderedNodeCount = await page.evaluate(() => document.getElementsByTagName("*").length);
  expect(renderedNodeCount).toBeLessThan(5_000);

  if ((page.viewportSize()?.width ?? 0) <= 768) {
    await page.locator('nav[aria-label="分页"]').getByRole("button", { name: "下一页" }).click();
  } else {
    await page.getByRole("button", { name: "下一页", exact: true }).click();
  }
  await expect.poll(() => requests.some((item) => item.skip === expectedPageSize)).toBeTruthy();
  await expect(page.getByText(`分页录制会话 ${expectedPageSize + 1}`, { exact: true })).toBeVisible();
  if ((page.viewportSize()?.width ?? 0) <= 768) {
    if ((page.viewportSize()?.width ?? 0) <= 640) {
      if ((page.viewportSize()?.width ?? 0) <= 640) {
      await expect(page.locator('nav[aria-label="分页"]').getByRole("button")).toHaveCount(2);
    } else {
      await expect(page.locator('nav[aria-label="分页"]').getByRole("button", { name: "下一页" })).toBeVisible();
    }
    } else {
      await expect(page.locator('nav[aria-label="分页"]').getByRole("button", { name: "下一页" })).toBeVisible();
    }
    const pageCount = Math.ceil(allSessions.length / expectedPageSize);
    const middlePage = Math.ceil(pageCount / 2);
    for (let pageNumber = 2; pageNumber < middlePage; pageNumber++) {
      await page.locator('nav[aria-label="分页"]').getByRole("button", { name: "下一页" }).click();
      await expect(page.getByText(`分页录制会话 ${pageNumber * expectedPageSize + 1}`, { exact: true })).toBeVisible();
    }
    await expect(page.locator('nav[aria-label="分页"]')).toContainText(`${middlePage} / ${pageCount}`);
    if ((page.viewportSize()?.width ?? 0) <= 640) {
      if ((page.viewportSize()?.width ?? 0) <= 640) {
      await expect(page.locator('nav[aria-label="分页"]').getByRole("button")).toHaveCount(2);
    } else {
      await expect(page.locator('nav[aria-label="分页"]').getByRole("button", { name: "下一页" })).toBeVisible();
    }
    } else {
      await expect(page.locator('nav[aria-label="分页"]').getByRole("button", { name: "下一页" })).toBeVisible();
    }
    await expectNoDocumentOverflow(page);
    await page.locator('nav[aria-label="分页"]').scrollIntoViewIfNeeded();
    await capture(page, testInfo, "record-session-middle-page");
  }
});

test("mobile record session refresh keeps the current page and scroll position", async ({ page }) => {
  test.skip((page.viewportSize()?.width ?? 0) > 768, "mobile refresh contract");

  await page.addInitScript(() => {
    class MockEventSource {
      onopen: ((event: Event) => void) | null = null;
      onerror: ((event: Event) => void) | null = null;
      private listeners = new Map<string, Array<(event: Event) => void>>();

      constructor(url?: string | URL) {
        if (String(url ?? "").includes("/record-sessions/stream")) {
          (window as any).__recordSessionEventSource = this;
        }
        window.setTimeout(() => this.onopen?.(new Event("open")), 0);
      }

      addEventListener(type: string, listener: EventListenerOrEventListenerObject) {
        const callback = typeof listener === "function"
          ? listener
          : (event: Event) => listener.handleEvent(event);
        this.listeners.set(type, [...(this.listeners.get(type) ?? []), callback]);
      }

      emit(type: string) {
        this.listeners.get(type)?.forEach((listener) => listener(new MessageEvent(type, { data: "{}" })));
      }

      close() {}
    }

    Object.defineProperty(window, "EventSource", { configurable: true, value: MockEventSource });
    (window as any).__emitRecordSessionRefresh = () =>
      (window as any).__recordSessionEventSource?.emit("refresh");
  });

  const allSessions = Array.from({ length: 60 }, (_, index) => ({
    ...session,
    id: `refresh-session-${index + 1}`,
    liveRoomTitle: `刷新录制会话 ${index + 1}`,
    tasks: [{ ...task, id: `refresh-task-${index + 1}`, recordSessionId: `refresh-session-${index + 1}` }]
  }));
  let requestCount = 0;
  await page.route("**/api/record-sessions/page**", async (route) => {
    requestCount++;
    const url = new URL(route.request().url());
    const skip = Number(url.searchParams.get("skip") || 0);
    const take = Number(url.searchParams.get("take") || 8);
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        items: allSessions.slice(skip, skip + take),
        totalCount: allSessions.length,
        skip,
        take,
        totalSessionCount: allSessions.length,
        activeSessionCount: 0,
        totalTaskCount: allSessions.length,
        totalDanmakuCount: 0
      })
    });
  });

  await page.goto("/record-tasks");
  await expect(page.locator(".session-card")).toHaveCount(8);
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
  const scrollTopBefore = await page.evaluate(() => window.scrollY);
  expect(scrollTopBefore).toBeGreaterThan(500);

  await page.evaluate(() => (window as any).__emitRecordSessionRefresh());
  await expect.poll(() => requestCount).toBeGreaterThan(1);
  await expect(page.locator(".session-card")).toHaveCount(8);
  const scrollTopAfter = await page.evaluate(() => window.scrollY);
  expect(Math.abs(scrollTopAfter - scrollTopBefore)).toBeLessThanOrEqual(2);
});

test("upload tasks use cards on mobile and never require table horizontal scrolling", async ({ page }, testInfo) => {
  await page.goto("/upload-tasks");
  await expect(page.getByRole("heading", { name: "上传任务" })).toBeVisible();
  await expect(page.getByPlaceholder(/搜索直播间/)).toBeVisible();
  await expect(page.getByText(task.outputFilePath, { exact: true })).toBeVisible();
  await expectNoDocumentOverflow(page);

  if ((page.viewportSize()?.width ?? 0) < 1280) {
    await expect(page.locator(".upload-item-card")).toBeVisible();
    await expect(page.locator('[data-slot="table"]')).toHaveCount(0);
    await expect(page.getByRole("button", { name: "查看详情" })).toBeVisible();
    await expect(page.getByRole("button", { name: "立即上传" })).toBeVisible();
  } else {
    await expect(page.getByRole("columnheader", { name: "操作" })).toBeVisible();
    const tableScroll = page.locator('[data-slot="table-container"]').first();
    await expect(tableScroll).toBeVisible();
    const dimensions = await tableScroll.evaluate((element) => ({
      clientWidth: element.clientWidth,
      scrollWidth: element.scrollWidth
    }));
    expect(dimensions.scrollWidth).toBeLessThanOrEqual(dimensions.clientWidth + 1);
    const uploadButton = page.getByRole("button", { name: "上传", exact: true });
    await expect(uploadButton).toBeVisible();
    const uploadButtonBox = await uploadButton.boundingBox();
    expect(uploadButtonBox && uploadButtonBox.x + uploadButtonBox.width)
      .toBeLessThanOrEqual((page.viewportSize()?.width ?? 0) + 1);
  }

  await capture(page, testInfo, "upload-tasks");
});

test("paused uploads expose retry controls without overflowing the viewport", async ({ page }, testInfo) => {
  await page.route("**/api/record-tasks/upload-status**", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        items: [{
          ...uploadTask,
          uploadStatus: 5,
          uploadAttemptCount: 3,
          uploadErrorMessage: "OpenList 登录请求过多，队列已全局暂停，当前任务次数不会继续消耗。"
        }],
        totalCount: 1,
        notUploadedCount: 0,
        failedArtifactCount: 0,
        succeededCount: 0,
        failedCount: 0,
        queuedCount: 0,
        uploadingCount: 0,
        waitingRetryCount: 1,
        matchingRetryableCount: 1,
        queueHealth: {
          state: "RateLimited",
          isPaused: true,
          reason: "OpenList 登录请求触发限流。队列暂停期间不会发起新的上传请求，也不会消耗单任务重试额度。",
          retryAt: "2026-08-02T12:15:00Z"
        }
      })
    });
  });

  await page.goto("/upload-tasks");
  await expect(page.getByText("OpenList 正在限流", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "验证并恢复队列" })).toBeVisible();
  await expect(page.getByRole("button", { name: "重试全部匹配" })).toBeVisible();
  const retryLabel = (page.viewportSize()?.width ?? 0) < 1280 ? "立即重试" : "重试";
  await expect(page.getByRole("button", { name: retryLabel, exact: true })).toBeVisible();
  await expectNoDocumentOverflow(page);
  await capture(page, testInfo, "upload-queue-paused");
});

test("recording failure recovery adapts its actions and long paths to each viewport", async ({ page }, testInfo) => {
  await page.goto("/recovery");
  await expect(page.getByRole("heading", { name: "恢复中心" })).toBeVisible();
  await expect(page.getByText("录制失败产物", { exact: true })).toBeVisible();
  await expect(page.getByText(recordingFailure.filePath, { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "确认有效" })).toBeVisible();

  if ((page.viewportSize()?.width ?? 0) <= 768) {
    await expect(page.locator(".failure-card")).toHaveCount(1);
    await expect(page.getByRole("columnheader", { name: "操作" })).toHaveCount(0);
  } else {
    await expect(page.locator(".failure-card")).toHaveCount(0);
    await expect(page.getByRole("columnheader", { name: "操作" })).toBeVisible();
  }

  await expectNoDocumentOverflow(page);
  await capture(page, testInfo, "recording-failure-recovery");
});

test("mobile session details keep segment actions visible and left aligned", async ({ page }, testInfo) => {
  test.skip((page.viewportSize()?.width ?? 0) > 768, "mobile session detail contract");

  await page.goto("/record-tasks");
  const sessionCard = page.locator(".session-card").first();
  await expect(sessionCard).toBeVisible();
  await sessionCard.locator(":scope > .data-card__actions").getByRole("button", { name: "查看", exact: true }).click();

  await expect(page.getByRole("heading", { name: "会话详情" })).toBeVisible();
  await expect(page.locator(".segment-card")).toHaveCount(3);
  await expect(page.getByRole("columnheader", { name: "操作" })).toHaveCount(0);

  const firstCard = page.locator(".segment-card").first();
  const firstActions = firstCard.locator(".segment-card__actions");
  const cardBox = await firstCard.boundingBox();
  const actionsBox = await firstActions.boundingBox();
  expect(cardBox).not.toBeNull();
  expect(actionsBox).not.toBeNull();
  expect(actionsBox!.x - cardBox!.x).toBeLessThanOrEqual(20);

  const lastActions = page.locator(".segment-card__actions").last();
  await lastActions.scrollIntoViewIfNeeded();
  await expect(lastActions.getByRole("button", { name: "查看分片" })).toBeVisible();
  const actionsBottom = await lastActions.boundingBox();
  expect(actionsBottom).not.toBeNull();
  expect(actionsBottom!.y + actionsBottom!.height)
    .toBeLessThanOrEqual((page.viewportSize()?.height ?? 0) + 1);
  await expectNoDocumentOverflow(page);
  await capture(page, testInfo, "mobile-session-detail");
});

test("mobile upload polling keeps cards and scroll position while progress updates", async ({ page }) => {
  test.skip((page.viewportSize()?.width ?? 0) > 768, "mobile polling contract");

  const allItems = Array.from({ length: 60 }, (_, index) => ({
    ...uploadTask,
    recordTaskId: `upload-task-${index + 1}`,
    segmentIndex: index + 1,
    liveRoomTitle: `轮询直播间 ${index + 1}`,
    uploadStatus: 3,
    uploadProgressPercent: 10
  }));
  let requestCount = 0;
  let inFlight = 0;
  let maxInFlight = 0;

  await page.route("**/api/record-tasks/upload-status**", async (route) => {
    requestCount++;
    inFlight++;
    maxInFlight = Math.max(maxInFlight, inFlight);
    const url = new URL(route.request().url());
    const skip = Number(url.searchParams.get("skip") || 0);
    const take = Number(url.searchParams.get("take") || 8);
    if (requestCount > 1) {
      await new Promise((resolve) => setTimeout(resolve, 500));
    }
    const progress = requestCount > 1 ? 42 : 10;
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        items: allItems.slice(skip, skip + take).map((item) => ({ ...item, uploadProgressPercent: progress })),
        totalCount: allItems.length,
        notUploadedCount: 0,
        failedArtifactCount: 0,
        succeededCount: 0,
        failedCount: 0,
        queuedCount: 0,
        uploadingCount: allItems.length,
        waitingRetryCount: 0,
        matchingRetryableCount: 0,
        queueHealth: { state: "Healthy", isPaused: false }
      })
    });
    inFlight--;
  });

  await page.goto("/upload-tasks");
  await expect(page.locator(".upload-item-card")).toHaveCount(8);
  await expect(page.getByText("10.0% · 第 0 次").first()).toBeVisible();

  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
  const scrollTopBefore = await page.evaluate(() => window.scrollY);
  expect(scrollTopBefore).toBeGreaterThan(500);

  await expect.poll(() => requestCount, { timeout: 10_000 }).toBeGreaterThan(1);
  await expect(page.locator(".upload-item-card")).toHaveCount(8);
  await expect(page.locator('[data-slot="skeleton"]')).toHaveCount(0);
  await expect(page.getByText("42.0% · 第 0 次").first()).toBeVisible();

  const scrollTopAfter = await page.evaluate(() => window.scrollY);
  expect(Math.abs(scrollTopAfter - scrollTopBefore)).toBeLessThanOrEqual(2);
  expect(maxInFlight).toBe(1);
});

test("settings layer advanced controls without clipping the quick bar", async ({ page }, testInfo) => {
  await page.goto("/settings/recording");
  await expect(page.getByRole("heading", { name: "系统设置" })).toBeVisible();
  await expect(page.getByText("保留清理", { exact: true })).toBeHidden();
  await page.getByText("高级设置", { exact: true }).click();
  await expect(page.getByText("保留清理", { exact: true })).toBeVisible();
  await expectNoDocumentOverflow(page);
  await capture(page, testInfo, "settings");
});

test("OpenList test distinguishes login success from a broken destination mount", async ({ page }) => {
  await page.route("**/api/settings", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        enableFileUpload: true,
        enableAutoUpload: true,
        uploadTarget: 3,
        openListUpload: {
          baseUrl: "https://openlist.example.com",
          username: "tester",
          password: "secret",
          basePath: "/archive",
          sourcePath: "/source",
          destinationPath: "/archive"
        }
      })
    });
  });
  await page.route("**/api/settings/openlist/test", async (route) => {
    const request = route.request().postDataJSON();
    expect(request.sourcePath).toBe("/source");
    expect(request.destinationPath).toBe("/archive");
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        success: false,
        version: "4.1.10",
        message: "OpenList 登录成功，但一个或多个配置目录不可用。",
        sourcePath: { path: "/source", success: true, canWrite: false, message: "目录可访问。" },
        destinationPath: { path: "/archive", success: false, canWrite: false, message: "provider timeout" }
      })
    });
  });

  await page.goto("/settings/upload");
  await expect(page.getByRole("heading", { name: "OpenList 服务端复制" })).toBeVisible();
  await page.getByRole("button", { name: "测试连接" }).click();
  await expect(page.getByText("配置异常", { exact: true })).toBeVisible();
  await expect(page.getByText("目录可访问。", { exact: true })).toBeVisible();
  await expect(page.getByText("provider timeout", { exact: true })).toBeVisible();
  await expectNoDocumentOverflow(page);
});

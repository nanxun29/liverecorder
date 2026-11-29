import { expect, test, type Page } from "@playwright/test";

const providerEnabled = {
  enabled: true,
  displayName: "Keycloak",
  misconfigured: false,
  misconfiguredReason: null,
  allowLocalPasswordLogin: true,
  deviceFlowEnabled: true,
  autoRedirect: false
};

const currentUser = {
  userId: "sso-user",
  username: "nanxun",
  displayName: "SSO 用户",
  token: "e2e-sso-token",
  expiresAt: "2099-12-31T23:59:59.000Z"
};

async function mockSsoApi(page: Page, provider: Record<string, unknown>) {
  await page.route(/^http:\/\/127\.0\.0\.1:47173\/api\//, async (route) => {
    const url = new URL(route.request().url());
    const path = url.pathname;

    if (path.includes("/record-sessions/stream") || path.includes("/operations/stream")) {
      await route.fulfill({ status: 200, contentType: "text/event-stream", body: "" });
      return;
    }

    let body: unknown = {};
    if (path === "/api/auth/oauth/provider") body = provider;
    else if (path === "/api/auth/me") body = currentUser;
    else if (path === "/api/operations") body = { items: [], totalCount: 0 };
    else if (path === "/api/live-rooms") body = [];
    else if (path === "/api/record-sessions/page") {
      body = { items: [], totalCount: 0, skip: 0, take: 20, totalSessionCount: 0, activeSessionCount: 0, totalTaskCount: 0, totalDanmakuCount: 0 };
    } else if (path === "/api/record-tasks/upload-status") {
      body = { items: [], totalCount: 0, notUploadedCount: 0, failedArtifactCount: 0, succeededCount: 0, failedCount: 0, queuedCount: 0, uploadingCount: 0, waitingRetryCount: 0, matchingRetryableCount: 0, queueHealth: { state: "Healthy", isPaused: false } };
    } else if (path === "/api/recovery") {
      body = { storage: { isEnabled: false, hasEnoughSpace: true, checkedPath: "", availableBytes: 0, requiredBytes: 0, message: "" }, liveRooms: [], finalizations: [] };
    } else if (path === "/api/settings") {
      body = {};
    } else if (path === "/api/dashboard") {
      body = { storageStatus: { isEnabled: false, hasEnoughSpace: true, checkedPath: "", availableBytes: 0, requiredBytes: 0, message: "" } };
    }

    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
  });
}

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.clear());
});

test("login page offers SSO while keeping the local form", async ({ page }) => {
  await mockSsoApi(page, providerEnabled);

  await page.goto("/login");

  await expect(page.getByRole("button", { name: /使用 Keycloak 登录/ })).toBeVisible();
  await expect(page.locator("#username")).toBeVisible();
  await expect(page.locator("#password")).toBeVisible();
});

test("login page hides the local form when only SSO is allowed", async ({ page }) => {
  await mockSsoApi(page, { ...providerEnabled, allowLocalPasswordLogin: false });

  await page.goto("/login");

  await expect(page.getByRole("button", { name: /使用 Keycloak 登录/ })).toBeVisible();
  await expect(page.locator("#username")).toHaveCount(0);
  await expect(page.locator("#password")).toHaveCount(0);
});

test("login page surfaces an incomplete SSO configuration", async ({ page }) => {
  await mockSsoApi(page, {
    ...providerEnabled,
    misconfigured: true,
    misconfiguredReason: "未配置允许的用户组"
  });

  await page.goto("/login");

  await expect(page.getByText("单点登录配置不完整")).toBeVisible();
});

test("SSO callback stores the session and returns to the requested page", async ({ page }) => {
  await mockSsoApi(page, providerEnabled);
  const expiresAt = new Date(Date.now() + 3600 * 1000).toISOString();

  await page.goto(
    `/auth/callback#token=e2e-sso-token&expiresAt=${encodeURIComponent(expiresAt)}&rememberMe=1&returnUrl=${encodeURIComponent("/live-rooms")}`
  );

  await expect(page).toHaveURL(/\/live-rooms$/);
  const stored = await page.evaluate(() => localStorage.getItem("live-recorder-token"));
  expect(stored).toBe("e2e-sso-token");
});

test("SSO callback shows a readable failure instead of hanging", async ({ page }) => {
  await mockSsoApi(page, providerEnabled);

  await page.goto("/auth/callback#error=%E7%94%A8%E6%88%B7%E4%B8%8D%E5%9C%A8%E5%85%81%E8%AE%B8%E7%9A%84%E7%BB%84%E5%86%85");

  await expect(page.getByText("单点登录失败")).toBeVisible();
  await expect(page.getByText("用户不在允许的组内")).toBeVisible();
  await expect(page.getByRole("button", { name: "返回登录页" })).toBeVisible();
  const stored = await page.evaluate(() => localStorage.getItem("live-recorder-token"));
  expect(stored).toBeNull();
});

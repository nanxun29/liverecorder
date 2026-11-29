# OAuth2 / OIDC 单点登录接入

Live Recorder 支持使用标准 OIDC 提供方（Keycloak、Authentik、Entra ID、Casdoor、Auth0、Okta 等）登录。
实现为进程内的授权码 + PKCE 流程，**不引入 ASP.NET Core 认证方案**，因此现有的 Bearer 会话、
前端与移动端的 `token` / `expiresAt` / `user` 契约完全不变。

## 1. 授权模型（重要）

- 启用单点登录后，**只有属于允许组名（`allowedGroups`）的用户可以登录**，其余一律拒绝。
- `allowedGroups` 为空时**任何人都无法登录**（fail-closed），登录页会显示"单点登录配置不完整"，
  设置页会给出红字提示。
- 允许名单内的用户在系统内拥有**完整管理权限**（系统当前没有细分角色），因此只应添加可信的组。
- 本地 `admin` 账号始终保留，作为 SSO 故障时的救急入口。
- 被拒绝的登录会写入系统日志（分类 `Auth`），**不记录令牌**。

## 2. 配置步骤

1. 在身份提供方创建 **Web 应用 / Confidential Client**，启用 Authorization Code + PKCE。
2. 回调地址（Redirect URI）填写：

   ```text
   {对外访问地址}/api/auth/oauth/callback
   ```

   例如 `https://recorder.example.com/api/auth/oauth/callback`。若前面的地址前面还有反向代理，
   请在 Live Recorder 设置里填写"外部访问地址"，否则会自动使用请求头 `X-Forwarded-Proto/Host` 推导。
3. 在 Live Recorder「设置 → 单点登录」中填写：

   | 字段 | 说明 |
   |------|------|
   | 启用单点登录 | 总开关 |
   | 登录按钮名称 | 登录页按钮文案，例如 `Keycloak` |
   | Authority | OIDC 发行方，例如 `https://sso.example.com/realms/main`，用于自动发现端点与校验 id_token |
   | Client ID / Client Secret | 提供方分配的应用凭据（密钥不会回显，保存时留 `********` 即保持不变） |
   | Scopes | 默认 `openid profile email`，需要组信息时通常要加上 `groups` 或 `roles` |
   | 组声明 | 组名所在的声明路径，多个用逗号分隔，支持点号嵌套（默认 `groups,roles,realm_access.roles`） |
   | 允许登录的组名 | **必填**。只有命中其中之一的用户才能进入 |
   | 外部访问地址 | 反向代理后的对外地址，用于生成回调地址 |
   | 自动创建本地账号 | 首次登录时创建本地账号（关闭后仅允许已存在的账号） |
   | 保留本地账号密码登录 | 关闭后登录页只显示单点登录按钮 |
   | 启用设备码登录 | 供移动端使用 |
   | 登录页自动跳转 | 打开登录页立即跳转到身份提供方 |

4. 点击「测试连接」确认端点发现成功（会显示 issuer、authorize/token/userinfo 端点与最终回调地址）。

### 各组声明位置参考

| 提供方 | 建议的「组声明」 |
|--------|------------------|
| Keycloak（realm 角色） | `realm_access.roles` |
| Keycloak（client 角色） | `resource_access.{clientId}.roles` 中的 `roles`（可填 `resource_access.my-client.roles`） |
| Authentik | `groups` |
| Entra ID（需要配置 groups claim） | `groups` |
| Casdoor | `groups` 或 `roles` |
| 通用 OIDC | `groups` |

## 3. 手动端点（非标准 OIDC 提供方）

不填写 Authority 时，可手动填写 `Authorize URL` / `Token URL` / `UserInfo URL`。
此时不会校验 `id_token`，用户身份改由 `userinfo` 端点确定（仍要求 HTTPS）。

## 4. 移动端登录

移动端不引入额外插件，使用两种方式之一：

1. **设备码（RFC 8628）**：`POST /api/auth/oauth/device/start` 返回 `userCode` 与验证地址，App 用浏览器打开，
   由后端代为轮询 `/api/auth/oauth/device/poll`；授权成功后 App 立即获得会话。
2. **回退方式**（提供方不支持设备码时）：同一个 `device/start` 返回本地设备码与 `/auth/device?code=...` 页面，
   用户在浏览器完成标准授权后，回调会把会话挂到该设备码上，App 轮询即可拿到。

## 5. 相关接口

| 方法 | 路径 | 说明 |
|------|------|------|
| GET | `/api/auth/oauth/provider` | 公开的提供方信息（登录页用，无密钥） |
| GET | `/api/auth/oauth/start?returnUrl=&rememberMe=&flow=` | 跳转到身份提供方 |
| GET | `/api/auth/oauth/callback` | 提供方回调，成功后 302 到 `/auth/callback#token=...` |
| POST | `/api/auth/oauth/device/start` | 设备码申请 |
| POST | `/api/auth/oauth/device/poll` | 设备码轮询 |
| GET/PUT | `/api/auth/oauth/settings` | 读取/保存 SSO 配置（需登录，密钥以 `********` 占位） |
| POST | `/api/auth/oauth/test` | 连接与配置自检（需登录） |
| GET | `/api/auth/me` | 当前会话的用户信息（回调页用来补齐 `user`） |

## 6. 排障

| 现象 | 原因与处理 |
|------|-----------|
| 登录页提示"单点登录配置不完整" | 未配置允许的组名，或缺少 Client ID / 端点 |
| 回调后提示"登录状态已失效" | state 有效期 10 分钟，或后端重启导致待处理状态丢失，重新登录即可 |
| 提示"不在允许的用户组内" | 用户所在组与允许名单不一致；检查「组声明」路径是否正确（测试连接会显示端点信息，系统日志分类 `Auth` 会记录实际读到的组名） |
| `id_token 校验失败` | 时钟偏移、audience（Client ID）或 issuer 不匹配；可适当增大"时钟偏移容忍" |
| 反向代理后回调地址错误 | 在设置中填写"外部访问地址"，或让代理传递 `X-Forwarded-Proto` / `X-Forwarded-Host` |
| 需要使用 `http://` 提供方 | 仅测试环境可用；生产请使用 HTTPS，否则令牌可被窃听 |

## 7. 安全说明

- `client_secret` 保存在数据库的 `AppSettings` 中（与其它集成凭据一致），接口不会回显明文。
- 授权码交换使用 PKCE（S256），回调通过 `state`（10 分钟、一次性）与 `nonce` 防重放。
- 回调地址只允许跳转到站内绝对路径，避免开放重定向。
- 允许名单内的账号拥有完整管理权限；如需更细粒度权限，需要引入角色模型（当前版本不含）。

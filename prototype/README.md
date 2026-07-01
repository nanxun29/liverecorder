# Live Recorder · 高保真原型

商业级 SaaS 风格 UI 重设计原型（参考 Ant Design Pro / 飞书 / 云控制台 / Linear）。
纯静态 HTML + CSS + 少量 JS，**无需构建**，直接用浏览器打开即可浏览。

## 如何查看

直接双击打开 `login.html` 或 `index.html`，通过左侧导航在各页之间跳转。

> 建议用本地静态服务器以获得最佳体验（可选）：
> `npx serve prototype` 或 VSCode Live Server。

## 页面清单

| 文件 | 页面 | 说明 |
|---|---|---|
| `login.html` | 登录 | 品牌左栏 + 表单右栏 |
| `index.html` | 仪表盘 | KPI + 存储水位 + 队列 + 最近会话/热门房间 |
| `live-rooms.html` | 直播间控制台 | 收敛表格 + 分段筛选 + 详情抽屉（**重点重构**） |
| `record-tasks.html` | 录制任务 | 实时态 + 折叠会话卡 + 嵌套分片表 |
| `session-detail.html` | 会话详情 | 时间轴 + 弹幕热力 + 回放播放器 |
| `record-task-detail.html` | 分片详情 | 预览播放器 + 描述列表 + 日志 |
| `transcode-tasks.html` | 转码任务 | 进度条 + 分段筛选 |
| `upload-tasks.html` | 上传任务 | 上传状态 + 批量重传 |
| `media-browser.html` | 文件库 | 面包屑目录浏览 |
| `daily-reviews.html` | 回顾日报 | 维度表 + 高光会话 + 高光时刻 |
| `logs.html` | 系统日志 | 多维筛选 + 实体下钻 |
| `recovery.html` | 恢复中心 | 存储守护 + 可恢复房间/收尾 |
| `settings.html` | 系统设置 | 左锚点 + 分组卡片 + 吸底保存栏 |

## 交互说明

- **主题切换**：顶栏月亮/太阳图标，切换深/浅色（localStorage 记忆）。
- **侧栏折叠**：顶栏菜单图标。
- **详情抽屉**：直播间页点行尾「⋯」打开右侧抽屉。
- **折叠会话**：录制任务页点会话头部展开/收起分片表。
- **设置锚点**：设置页左侧锚点定位到对应分组。

## 资源

- `assets/design-system.css` — 设计系统（tokens + 全部组件样式，含暗色/密度）。
- `assets/shell.js` — 应用外壳注入（侧栏/顶栏/主题/折叠/抽屉）。

所有页面共享同一套设计系统与外壳，与第四阶段《设计规范》一致。

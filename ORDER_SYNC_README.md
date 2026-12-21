# PaperOrder（基于 PaperTodo 单进程定制）

基于 [snownico0722/PaperTodo](https://github.com/snownico0722/PaperTodo) 改造的单进程原生 WPF 订单跟进工具：只有一个 `PaperTodo.exe` 进程，不额外启动 Python 桥接服务或多余浮窗。

## 核心能力

- `src/OrderModels.cs`：定义 `OrderConfig`（`paper-order.json`）、`OrderFileData`（项目目录 `_order.json`）、三组分组常量（`未完成` / `已完成` / `free`）与账本汇总模型。
- `src/OrderSyncService.cs`：
  - **三组订单**：自动扫描 `workRoot` 根目录（`未完成`）、`workRoot\已完成\`、`workRoot\free\`。手动挪动文件夹后，`FileSystemWatcher`（2s 防抖）+ 定时轮询自动同步到对应分组纸片。
  - **每项目同步文件 `_order.json`**：在各项目目录维护轻量 JSON（`title` / `group` / `quote` / `received` / `paymentStatus` / `chatSource` / `chatName` / `lastChatTime` / `lastChatPreview` / `note` / `updatedAt`），仅在实质变更时原子写入。
  - **分组锁定**：用户在待办里打勾或右键改分组时写入 `groupLocked=true`，目录扫描不会再按文件夹位置覆盖你的分类。
  - **轻量记账**：从新项目目录尾号推断初始报价（不覆盖已有 `_order.json` 金额），在待办项内联展示金额与收款状态，并维护折叠的 `账本汇总` 纸片实时汇总报价 / 已收 / 待收 / free 单数。
  - **直读微信 & 企微导出**：后台只读解析导出目录（`*/manifest.json` + Markdown，按 `chat` 取最新导出；可选企微 `000_最新变化.md` / `000_chat.md`），零自动点击、零额外进程。两者均为可选，目录留空即关闭。
  - **直达项目文件夹**：每条订单使用 PaperTodo 原生 `LinkedPath`（目录模式），点击即可打开对应项目文件夹。

## 交互（本次新增）

- **打勾即流转**：在 `未完成` 里勾选 → 订单移入 `已完成` 并锁定分组；在 `已完成` 里取消勾选 → 退回 `未完成`。
- **右键一键分组**：订单行的右键菜单顶部提供 `✓ 移到「已完成」`、`↩ 移回/复活到「未完成」`、`📦 移到「free」`、`📊 打开月度账本表格`。
- **账本汇总胶囊**：悬停显示 4 行纯文本概览（无 Markdown 竖线），点击或托盘右键 `📊 打开月度账本表格` 直接打开原生可编辑表格窗口。
- **月度账本表格**：三张 KPI 卡（已完成待收 · 本月已收 / 总报价 · 订单分布）、已完成置顶并按待收降序、`free` 默认隐藏（勾选 `显示 free (N)` 可随时复活）、名称/分类/月份/报价/已收/群聊均可直接编辑。

## 配置文件（`paper-order.json`，与 `PaperTodo.exe` 同目录）

首次启动会在 exe 同目录生成默认配置，**所有路径默认留空，必须先填写才会开始扫描**：

```json
{
  "enabled": true,
  "workRoot": "D:\\Orders",
  "siwxExportsRoot": "",
  "wecomExportsRoot": "",
  "syncIntervalSeconds": 30,
  "autoCreateOrderFiles": true,
  "ignoredRootFolders": ["已完成", "free", "user", "通话录音"],
  "ai": {
    "enabled": false,
    "baseUrl": "",
    "model": "",
    "apiKey": "",
    "apiKeyEnv": "PAPER_ORDER_API_KEY",
    "intervalMinutes": 30,
    "allowInsecureTls": false,
    "autoAddDiscoveredOrders": false,
    "pinnedBossChats": []
  }
}
```

- `workRoot` 是订单项目根目录，子目录即一张订单；`已完成` / `free` 两个子目录分别对应另外两组。
- AI 简报为可选功能：`ai.enabled=true` 且 `ai.baseUrl` 指向一个 OpenAI 兼容的 `/chat/completions` 端点（密钥走 `apiKey` 或环境变量 `APIKEYENV`）才会启用，留空则完全跳过。

## 编译

```powershell
dotnet build .\PaperTodo.csproj -c Release
```

产物输出到 `输出\PaperTodo-v<Version>\`。构建目标为 `net10.0-windows10.0.17763.0` + WPF，需要 .NET 10 SDK 与 Windows 10 1809 以上。

## 许可

本仓库是 PaperTodo 的修改版，沿用上游
[PolyForm Noncommercial License 1.0.0 + 附加条款](LICENSE.md)：允许非商业修改与分发（须保留许可证与原项目声明），不得销售或作为商业产品/服务提供。

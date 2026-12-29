# PaperTodo 架构决策

> 本文记录 **PaperTodo 重要技术选择的历史背景、取舍、被淘汰的路线和值得防止重复踩坑的结论**。
>
> 它不是当前架构说明、changelog 或验收清单。当前技术选型与架构方向见 [`ARCHITECTURE.md`](ARCHITECTURE.md)；Agent 的任务路由和执行规则见 [`AGENTS.md`](../AGENTS.md)。
>
> - 当前代码和可观察行为描述实现事实；commit/PR 是历史证据，不替代代码阅读。
> - 本文首次建立时以 `main@626fe60d` 为代码基线，并独立回读 PR #94 / V3 Lite 及其后续收敛提交。

## 决策索引

索引只用于定位，不替代各条目的 Context / Why / Rejected / Evidence。

| ID | 主题 | Status | 领域 |
| --- | --- | --- | --- |
| D-001 | “桌面纸片”作为主要交互和对象边界 | Extended by D-077 / D-078 | 产品边界 |
| D-002 | `data.json` 与 LMDB 分域 | Accepted | 持久化 |
| D-003 | Crash boundary 不做强制最终保存 | Accepted | 持久化 / 恢复 |
| D-004 | Paper body 通过 session 边界接入 | Accepted | 插件 |
| D-005 | Edge typed Intent → Reducer → Presenter | Accepted | Edge 状态 |
| D-006 | Queue placement 与物理几何单一 authority | Accepted | Edge 几何 |
| D-007 | per-paper bounded live host | Accepted | Edge surface |
| D-008 | WPF owns shape；DComp translation-only | Accepted | Edge composition |
| D-009 | Visual authority 显式交接 | Accepted | Edge handoff |
| D-010 | Successor 继承 predecessor live authority | Accepted | Edge transaction |
| D-011 | Floating drag 使用独立持久 HWND | Accepted | Edge drag |
| D-012 | Rendering cadence + rescue-only watchdog | Superseded by D-032 | Edge animation |
| D-013 | Proxy handoff 等待真实 WPF terminal presentation | Accepted | Edge handoff |
| D-014 | Pointer truth 来自 `InteractiveBounds` | Accepted | Edge input |
| D-015 | AGENTS / Architecture / Decisions / 注释分工 | Accepted | 文档体系 |
| D-016 | V3 Lite 收敛后删除一次性验证脚手架 | Accepted | 验证 / 工具 |
| D-017 | Hardcodet WPF `IconSource` + 本地 popup lifecycle | Accepted | 托盘 |
| D-018 | Edge plugin mini 由宿主持有关键 authority | Accepted | 插件 / Edge |
| D-019 | Note 编辑与浏览共享 `MarkdownTextBox` | Accepted | Note |
| D-020 | 插件状态与核心 `data.json` 分域持久化 | Partially superseded by D-040 | 插件 / 持久化 |
| D-021 | 插件与 MCP 共用 `PaperCommandService` | Partially superseded by D-040 | 外部命令 / 一致性 |
| D-022 | Plugin Top Bar 使用宿主绘制 descriptor + Paper/Runtime 分域 | Accepted | 插件 / UI ownership |
| D-023 | Lightweight Prewarm 保留一次性首用预热 | Accepted | Edge performance |
| D-024 | Web `backgroundUpdates` 使用 per-Paper Runtime | Superseded by D-029 | 插件 / 生命周期 |
| D-025 | Note 图片若干限制为已接受取舍 | Accepted | Note / 图片 |
| D-026 | Markdig 拥有标准 Markdown grammar；宿主仅做有界兼容处理 | Accepted | Note / Markdown |
| D-027 | Built-in Note Markdown 语义更新使用同线程同步发布 | Accepted | Note / Markdown / performance |
| D-028 | 大 Note 使用轻量局部重解析与 fence 状态扩窗 | Accepted | Note / Markdown / performance |
| D-029 | 插件后台统一为 provider 单 Runtime | Accepted | 插件 / 生命周期 |
| D-030 | Full 档 = 编辑器内 WYSIWYG 块级编辑态 | Accepted | Note / Markdown |
| D-031 | 插件弹窗只保留一次定位与失焦关闭 | Accepted | 插件 / UI ownership |
| D-032 | Edge 仅由 Rendering 推进，owner 释放后恢复订阅 | Partially superseded by D-038 | Edge animation |
| D-033 | 有界预览重段落使用共享 STA 排版 | Superseded by D-035 | Edge performance |
| D-034 | 整体预热保留不可变绘制结果，不缓存隐藏 WPF 正文 | Superseded by D-035 | Edge performance / lifecycle |
| D-035 | 冷渲染与预热共用唯一 artifact renderer | Accepted | Edge structure / lifecycle |
| D-036 | 正式分发保持两档单文件且不增加 ReadyToRun 变体 | Accepted | 启动性能 / 发布 |
| D-037 | 可浏览队列保留已验证的 live authority | Deferred; experiments archived | Edge performance / lifecycle |
| D-038 | 活动就绪动画使用可撤销 render demand | Accepted | Edge animation / lifecycle |
| D-039 | 插件 API 采用向后兼容的 major.minor 演进 | Accepted | 插件 / 兼容性 |
| D-040 | 插件基础读写不承担业务恢复，查询与普通通知不扩大副作用 | Accepted | 插件 / 外部命令 |
| D-041 | 普通窗口原生 Mica 与 layered 胶囊边界 | Superseded by D-042 | 主题 / Window integration |
| D-042 | 原生云母使用单一窗口外框，验证最终桌面像素 | Partially superseded by D-057（CI 截图） | 主题 / Window integration |
| D-043 | 透色亚克力试用可调色 accent，保留单窗口边界 | Experimental | 主题 / Window integration |
| D-044 | 自绘材质顶栏使用零物理 glass，清透皮肤分离 alpha recipe | Superseded by D-045 | 主题 / Window integration |
| D-045 | 系统材质保留 full glass，清透接法的零边距不通用 | Partially superseded by D-046 | 主题 / Window integration |
| D-046 | 现代 redirection alpha 消除材质下方原生 caption | Experimental | 主题 / Window integration |
| D-049 | Aero 独立透明合成与材质光照分层 | Experimental | 主题 / Rendering |
| D-051 | Aero 清透合成与辅助材质强度 | Partially superseded by D-052 | 主题 / Rendering |
| D-052 | 实际辅助窗口背景处理与材质清理 | Partially superseded by D-053 | 主题 / Rendering |
| D-053 | 材质绘制、原生背景与可选采样职责收敛 | Partially superseded by D-054 | 主题 / Rendering |
| D-054 | 辅助材质背景改为一次性静态快照，拖动复用虚拟桌面纹理 | Superseded by D-058（产品功能） | 主题 / Rendering |
| D-055 | Aero 不采用 ACCENT_ENABLE_BLURBEHIND 原生模糊 | Rejected | 主题 / Window integration |
| D-056 | 精确终帧与主胶囊纯视觉输入隔离 | Accepted | Edge handoff / input |
| D-057 | DWM 桌面截图退出 CI 自动验收 | Accepted | 测试 / Window integration |
| D-058 | 辅助表面统一轻量材质，退休完整材质设置 | Accepted | 主题 / Rendering |
| D-059 | 删除辅助材质截图与离屏背景会话代码 | Accepted | 主题 / Rendering |
| D-060 | data.json 仅显式重载，普通保存保持原路径 | Accepted, restored by D-063 | 持久化 / 外部 API |
| D-061 | 显式合并由调用方提供真实原始版本 | Revised by D-063 | 持久化 / 外部 API |
| D-062 | 写入准入、外部变化暂停与终止边界 | Partially superseded by D-063 | 持久化 / 写入安全 |
| D-063 | 仅显式热重载和有基线三方合并，普通保存不检测外部修改 | Accepted | 持久化 / 产品边界 |
| D-064 | 固定编号工作区共用代码，不共用运行数据 | Accepted | 工作区 / 持久化 |
| D-065 | DComp 视觉与 Win32 输入提交的非原子边界 | Accepted (historical findings; native-owner candidate deferred) | Edge input / composition |
| D-066 | Free queues extend existing direct manipulation | Partially superseded by D-067, D-068 and D-072 | Edge queues / gestures |
| D-067 | Free-queue masters follow queue identity | Accepted | Edge master ownership |
| D-068 | Free-queue drops preview independent placement and prefer downward insertion | Partially superseded by D-069 | Edge queues / gestures |
| D-069 | Independent landing ghosts consume adjacent gaps | Accepted | Edge queues / gestures |
| D-070 | 完整快照按来源顺序恢复，损坏时须用户确认重建 | Accepted | 核心持久化 / 恢复 |
| D-071 | 有界冲突归档与健康主文件后清理孤立临时文件 | Accepted | 核心持久化 / 归档 |
| D-072 | Ctrl 整队拖拽归属胶囊自由队列 | Accepted | Edge / 队列 |
| D-073 | 默认纸片缩放使用预计算高斯九宫格阴影 | Accepted | Paper / Rendering / performance |
| D-074 | 背景偏好并入工作区设置 | Accepted | 外观 / 持久化 |
| D-075 | 用纸片底边浮层承载插件底栏 | Accepted | Paper / Plugins |
| D-076 | 可编辑无限工作台与单正文租借 | Superseded by D-078 | 工作台 / 布局 / 生命周期 |
| D-077 | 可编辑灵感空间与单正文租借 | Superseded by D-078（内容归属与关系范围） | 灵感空间 / 布局 / 生命周期 |
| D-078 | 工作空间素材 Note、手动分组与跨纸内容搬运 | Accepted | 灵感空间 / 内容 / 持久化 |

## 维护规则

Decisions 的核心问题是：**“为什么今天会这样设计，以及哪些已经付过代价的路不要轻易重走？”**

新条目优先回答：

1. **Context**：当时面对什么问题/约束，为什么需要做选择。
2. **Decision**：最终选择了什么。
3. **Why**：核心 trade-off 和判断依据。
4. **Rejected / Pitfalls**：哪些路线已经试过、证明危险或不符合当前目标。
5. **Consequences**：这个选择长期带来什么约束或成本。
6. **Evidence**：当前代码入口、关键 commit / PR。

维护时遵守：

- Decisions 是**历史记录**，不是当前状态镜像。已 Accepted 的条目可以修正事实错误、补证据或澄清原意，但不要为了让它“看起来一直正确”而抹掉当时的背景。
- 如果一个旧选择真正失效，优先新增下一条 D-xxx，并把旧条目标为 `Superseded by D-xxx`；不要直接把旧 Decision 改写成后来完全不同的路线。
- 普通 bugfix、参数调整、UI 调整、测试结果和 PR 逐步试错不自动产生 Decision；只有最终形成可复用的技术取舍/踩坑结论时才提炼。
- `Rejected / Pitfalls` 只记录有证据的失败/高风险路线，不把所有“没选中”的想法升级成永久禁令。
- Evidence 区分实现证据与决策来源：代码文件、测试和 commit 证明实现；产品取舍须能追溯到用户明确要求或维护者确认。当前对话中确定的要求准确整理到对应 PR／issue 作为长期记录，不以 Agent 自己的总结或另一篇文档冒充确认。
- 无依据的归因、误写的设计理由直接纠正，并在相关 PR 说明；不要先将其包装成 Accepted，再人为制造一条推翻它的决策。

---

## D-001 — 保持“桌面纸片”作为主要交互和对象边界

**Status:** Accepted

### Decision

PaperTodo 当前的主要交互单元仍是一张可独立存在、独立显示和独立交互的桌面纸片。Todo、Markdown/Note、插件 body、胶囊等能力以 paper 为自然组合边界；应用级能力由 controller 协调，但不会在没有新产品决策的情况下自动把所有 paper 行为收束成一个中心主界面。

这条选择约束的是对象与交互边界，不是永久禁止新的后端、索引、提醒、外部数据源或知识管理能力。后续如果产品方向明确扩展，应通过新的 decision 更新边界，而不是让旧结论反过来否决已经明确的新路线。

### Why

大量窗口生命周期、持久化几何、跨纸片链接、托盘恢复、边缘胶囊和插件 session 都以 `PaperData` / `PaperWindow` 为自然边界。保持这个边界能让新增能力组合到纸片上，而不是默认把所有功能提升到全局 controller。

### Consequences

- `AppController` 可以全局协调，但不吸走所有单纸片业务行为。
- `PaperWindow`、`PaperBodyHost`、edge per-paper presenter/host 保留清晰的 paper ownership。
- 新功能先判断它属于 paper、paper body 还是应用级 runtime；若要改变这个分层，记录新的明确决策。

### Evidence

- 当前 `AppState -> PaperData[] -> PaperWindow` 主结构。
- `ARCHITECTURE.md` 的 ownership/边界说明。

---

## D-002 — 业务状态使用 `data.json`，图片资产独立进入 LMDB

**Status:** Accepted

### Decision

`data.json` 是 PaperTodo 的核心业务状态协议；图片二进制不进入 JSON，而由 `NoteImageStore` / LMDB 独立保存。

恢复和图片 GC 均采用保守策略：无法证明恢复源或图片引用扫描可信时，宁可保留旧数据/禁用 GC，也不猜测删除。

后来加入的插件 settings/per-paper state 没有反向塞回这两个域，而是形成独立插件持久化域，见 D-020。

### Why

JSON 适合可迁移、可恢复的结构化 paper 状态；图片二进制会放大写入、备份和恢复成本。将二者分开后，可以对 JSON 做版本化 snapshot 保存，对图片做引用 reachability 和独立容量管理。

### Rejected / Do not reintroduce

- 不把图片 blob/base64 重新塞回 `data.json`。
- 不在失败启动后用默认空状态覆盖无法解析的主文件。
- 不在保护 snapshot 无法可靠扫描时继续做破坏性 image GC/id reuse。
- 不绕过 `NoteImageStore` 建立另一套 LMDB transaction authority。

### Evidence

- `src/StateStore.cs`。
- `src/NoteImageStore.cs` / `src/LmdbImageDatabase.cs`。

---

## D-003 — Crash boundary 不做“最后一次强行保存”

**Status:** Accepted

### Decision

未处理异常的全局边界负责记录 crash log 和结束当前错误路径，不尝试把此刻内存中的整个 `AppState` 强制持久化。

### Why

抛出未处理异常时，内存对象可能已经处于只完成一半的业务事务中。此时“尽量保存”可能比丢失最后几秒编辑更危险，因为它可能覆盖此前健康的 `data.json` / backup。

正常 durability 由自动保存、force-save 上限、同步退出保存和 `data.backup.json` 提供。

### Rejected / Do not reintroduce

不要在 Dispatcher/AppDomain crash handler 中直接调用普通保存流程，除非未来先建立可证明一致的 crash-safe snapshot 机制。

### Evidence

- `App.xaml.cs` 当前异常处理路径。
- `src/StateStore.cs` 的正常恢复/backup 机制。

---

## D-004 — Paper body 插件通过 session 边界接入，而不是直接接管 `PaperWindow`

**Status:** Accepted

### Decision

Provider 发现与单纸片 provider session 分开：

- `PaperBodyPluginRegistry` 发现/校验 builtin、Native、Web provider。
- `PaperBodyHost` 管理一张纸当前 `IPaperBodySession` 的 attach、invoke、commit/cancel/dispose。
- `PaperWindow` 仍拥有 WPF placement、paper chrome 和 provider 选择。

Native plugin 是 fully trusted / unsandboxed，并且已载入版本不能在同一进程中安全热替换。当前协议对 Web 也不提供插件级热重载：manifest、入口和 provider 文件变化统一在下次启动时重新发现。宿主可为当前已发现 provider 重建 Web Body session，或在 renderer 恢复时重载当前 Runtime document；这些都不会重新扫描 manifest/provider。

### Why

插件只替换“纸片 body”，不会把窗口 placement、保存、edge capsule、主题和宿主生命周期一起变成插件 ABI。

### Rejected / Do not reintroduce

- 不让插件直接成为 `PaperWindow` 生命周期 authority。
- 不假设 Native WPF assembly 可以像 Web 内容一样无代价热替换。
- 不把 Web document/session 的 retry、recreate 或 renderer reload 误当成插件 manifest/provider 热重载。

### Evidence

- `src/PaperBodyHost.cs`。
- `src/PaperBodyPluginRegistry.cs`。
- `src/WebPaperBodySession.cs` / `src/WebPluginRuntime.cs`：当前 document/session 重建与 renderer 恢复边界。
- `527f2a63c841cb95a29fbff4d197d3877e14f6a7` — `feat: implement paper body plugin system v2`。

---

## D-005 — 单纸片 Edge 状态必须走 typed Intent → Reducer → Presenter

**Status:** Accepted

### Decision

会改变一张纸 Slot / Visual / Gesture / Preview / Placement 的产品级输入使用 `EdgeCapsuleIntent`；`EdgeCapsuleReducer` 原子地产生完整 `EdgeCapsuleModel`；`EdgeCapsulePresenter` 是该纸 desired model、target plan、transition、applied frame 和 deferred work 的 authority。

队列级 preview owner、transfer corridor、arrange、visual transaction 和 proxy 生命周期由 `AppController` 协调。它可以向多张纸 dispatch intent、捕获起终帧和组织事务，但不持有第二份单纸片 desired model。

### Why

Edge capsule 同时存在单纸片状态与跨纸片会话。若 `PaperWindow`、controller、host 各自直接修改一组 bool/enum，局部修复很容易制造无法枚举的非法组合；反过来，如果把整个队列会话强塞进每张纸 reducer，又会复制 owner/corridor/transaction 状态。

### Rejected / Do not reintroduce

- 不增加通用 `SetEdgeState(...)` / 一组公开 field setter。
- 不在 `PaperWindow` 再维护第二套单纸片 edge FSM。
- 不让 controller 的 preview/transaction 状态反写成另一份 per-paper model。
- 不为每个新 race 单独增加一对 `pendingX/scheduledX` 绕开现有 reconcile。

### Evidence

- `src/EdgeCapsuleModel.cs`。
- `src/EdgeCapsuleReducer.cs`。
- `src/EdgeCapsulePresenter.cs`。
- `src/AppController.EdgeCapsulePreview*.cs` 与 `src/AppController.EdgeCapsuleVisualTransaction.cs`。

---

## D-006 — Queue placement 与物理几何各只有一个 authority

**Status:** Accepted

### Decision

- 队列 index / master offset / slot count 只由 `EdgeCapsuleQueueCoordinator` 计算。
- monitor/edge/DIP 到物理 `DeviceScreenRect` 的 docked geometry 只由 `EdgeCapsuleGeometry` 计算。
- 队列不分页；超出工作区的成员仍保持完整顺序，可以直接延伸出屏幕。

### Why

最危险的一类 edge bug 来自“每个窗口都能从邻居/当前 HWND 猜一次队列位置”和“多个路径复制像素取整公式”。PerMonitorV2、多 DPI、左右墙和跨屏环境会把这类复制放大成 1px/一帧分歧。

展开位置记忆也不能把 `Window.Left/Top` 当成系统 DPI 坐标：PMv2 下它们属于该 HWND 的缩放空间。仅改成按记忆矩形选屏仍会在混合 DPI 下误判；必须记录保存时的缩放，先还原物理矩形，再按目标屏 DPI 恢复。缺少缩放的旧数据无法唯一反推原屏幕，兼容读取不能假装已经完成精确迁移（#231）。

分页还会把纯 placement 升级成可变 visibility/state ownership，为 reorder、preview corridor、drag 和 master offset 增加另一套隐藏状态。

### Rejected / Do not reintroduce

- 不按工作区高度推导“安全容量”。
- 不加入 overflow page/header/page number/自动翻页。
- 不在动画、measure、host apply 或 controller 中复制 docked physical-pixel 公式。

### Evidence

- `src/EdgeCapsuleQueueCoordinator.cs`。
- `src/EdgeCapsuleGeometry.cs`。

---

## D-007 — V3 Lite 采用 per-paper bounded live host

**Status:** Accepted

### Decision

每张 docked capsule 的真实 HWND 由 `EdgeCapsuleHost` 长期拥有。`HostBounds` 是当前 host generation 的稳定 bounded capacity；`Bounds` 是当前可见 WPF shape。

容量只覆盖该纸在当前 monitor/DPI/edge 上真实可能需要的最大 Preview，不扩成整个工作区或整条队列。Late-bound plugin preview 可以让 capacity 增长，但正常 Resting/Hover/Preview 不靠反复 resize native host 做形变。

### Why

endpoint-sized HWND 会让 Hover/Preview 每轮改变 native surface identity，使 compositor translation 和 resize ownership 缠在一起；过大的长期透明 host 又扩大 hit-test、z-order、资源和透明区域 ownership 问题。bounded live host 把 native capacity 与可见 shape 分开。

`agent/edge-animation-v2` / PR #84 先证明了另一个更基础的事实：Edge 热帧的主要成本曾经不是插值或 C# 属性赋值，而是同步 native geometry boundary。对应 trace 中第一次真实 HWND move 常见约 10–15ms，逐帧把位置交给 `EndDeferWindowPos` 在部分机器上也会出现 10–20ms+ 阻塞；固定 HWND、只更新内部 WPF surface 后，活跃视觉更新可以降到亚毫秒级。因此这里保留“正常动画不逐帧提交 native geometry”的方向，而不是回头优化同一条昂贵系统调用。

但 V2 又把这个结论推得过远：为了完全避免 HWND movement，每张纸预留 work-area / queue 级永久透明 motion envelope。PR #85 随后必须专门测量透明 host 数量、像素面积、内存和 handle 成本。V3 Lite 因此选择中间边界：**native capacity 可以稳定，但必须按真实单纸片需求有界；不能用永久巨型透明 surface 交换掉所有 resize/move。**

### Rejected / Do not reintroduce

- 不恢复逐帧 resize 真实 HWND 的 endpoint-sized 架构。
- 不把每张纸扩成 work-area-sized / queue-sized 透明合成面。
- 透明 capacity 不能被当成交互区域。

### Evidence

- `6fb9c33d1827963df1fb84b1c7eb837eeb54cc77` — ordinary edge frames 从 HDWP batch 退回直接 HWND move，暴露 native boundary 本身的高成本。
- `26afaed1b5b65b4a9771916d4edaf91c5abbb028` / PR #84 — fixed-host V2，把 per-frame HWND geometry 移出动画热路径。
- `b02add61e9d61c427af31e3a3859e7dcb499ce1d` / PR #85 — 专门测量永久透明 host 的资源成本。
- `32866e9085c2002c3411d4a2c93a96903fe6c9ee` — `refactor(edge): establish V3 Lite bounded live hosts`。
- `ca70631d2c3b77a883a5c78f5a912cfe2ccc9294` — late-bound plugin preview capacity。
- 当前 `src/EdgeCapsuleTargetPlanner.cs` / `src/EdgeCapsuleHost.cs`。

---

## D-008 — WPF 拥有 shape；DirectComposition 只允许 live-surface translation

**Status:** Accepted

### Decision

V3 Lite 的最终职责切分：

**WPF / bounded host**：width/height morph、Resting/Hover/Active/Preview shape、rounded geometry、content/opacity、presentation/interactive bounds。

**DirectComposition queue proxy**：获取真实 live HWND surface、保持 surface identity/尺寸不变、只改变 X/Y offset、在 cover 下让 real HWND 一次 settle 到 endpoint，并用同一 logical frame 路由 proxy 输入。

### Why

如果 compositor 同时拥有 translation、clip、scale、resize、snapshot，而 WPF 也在改变真实 HWND/visual size，就会出现两套 presentation model。successor、pointer hit test、DPI handoff 和 rollback 都必须额外判断“此刻谁才是真的”。translation-only 把 compositor 限制成位置加速层，而不是第二套 UI renderer。

`codex/edge-queue-composition-proxy-v2` / PR #86 正确地纠正了 V2 的永久大 host：真实 HWND 恢复 compact，只在当前 queue 的浏览事务中临时建立 DComp proxy。但当 proxy 后续开始拥有 snapshot、clip、rounded morph、opacity、pointer geometry、endpoint replacement 和 cloak/uncloak 时，它事实上已经从“临时位置加速器”扩成第二套 presentation engine。此后每个 DPI、rollback、successor、drag、hide/close 边界都必须额外回答 WPF 与 proxy 谁拥有 shape、输入和当前可见帧。

`agent/v25-edge-smoothness-final` / PR #90 把这个信号暴露得最清楚：为了继续维护 proxy-owned resize/shape，需要逐渐增加 snapshot host/pool、warm lease、successor/late latch、admission、reveal/conceal、freeze、deferred endpoint handoff、secondary owner routing、output-growth fallback 和资源退休时序。单个机制各自都有局部理由，但如果 correctness 持续依赖越来越多 shadow ownership / deferred recovery 状态，应该把它视为 **authority 划分失衡的架构报警器**，优先收窄 owner，而不是继续扩 handoff 状态机。V3 Lite 最终通过“WPF owns shape；DComp translation-only”消掉这一类补偿需求。

### Rejected / Do not reintroduce

V3 Lite production translation backend 明确不包含：

- bitmap snapshot / frozen frame
- clip resize
- scale resize
- effect-based resize
- Reveal / Conceal resize handoff
- deferred resize state machine
- 用 compositor opacity/bitmap trick 模拟 WPF Preview shape

如果为了让 compositor-owned shape/resize 继续成立，又开始需要 snapshot pool、warm lease、freeze/conceal、deferred handoff、secondary owner index 等成套补偿状态，不把它当作“再补一个边界 case”；先重新审视 presentation authority 是否已经分叉。

### Evidence

- `c181f63dc02dde6c101439f8ee0d3737f49c4b45` / PR #86 — compact real HWND + transient queue DComp proxy 的 V2 探索。
- PR #90 (`agent/v25-edge-smoothness-final`) — 在 proxy 路线上集中出现 snapshot/warm lease/successor/late latch/freeze/deferred handoff 等补偿机制。
- `49cf645796730cdc8d2a93338a135b75aa0c44bf` / `63df9f049077ece9050f12943b4b768453a64998` / `a402a80c656f0e6aa9769225035aa6aa53267857` — conceal/freeze/owner recovery 链路的典型后期修补。
- `32866e9085c2002c3411d4a2c93a96903fe6c9ee`。
- `d4af6affc0d5b704e20e020ae9e9621170613c8c` — 删除 snapshot/pointer-proxy 路径并收紧 backend 能力。
- `849c9bb044550a7c267078e0a6bfe1f8af56b1bb` — closeout 验证 live-surface bridge 且拒绝 clip/scale/effect/snapshot。
- 当前 `src/EdgeCapsuleQueueCompositionProxy.Visuals.cs` / `Routing.cs`。

---

## D-009 — Visual authority 必须显式交接；失败路径不能出现 all-hidden gap

**Status:** Accepted

### Decision

Queue compositor、真实 docked HWND 和 floating drag HWND 是显式 visual authority。publication / successor / handoff / rollback 任一边界都必须保证至少一个可见 authority 存在。

DComp root replacement 与 DWM cloak/uncloak 通过可验证 transaction boundary 协调。cover 丢失时先立即尝试恢复真实 HWND；只有即时恢复本身失败时才进入有界 completion retry。普通 handoff completion 同样最多只安排两次延迟重试；预算耗尽后保留当前 cover authority，不把它升级成另一套自动恢复循环。

一次 visual transaction 的原子单位对应**用户看到的一次 authority swap**，而不是一个 HWND。涉及同一队列的 endpoint settle / reveal / cloak / root detach 时，优先先完成所有成员需要的 apply/layout，再跨一个共享的 render / desktop-composition boundary，最后统一验证和交接；不要让每个成员各自完成一套完整 flush/handoff。

### Why

真实 HWND 已经到 endpoint 并不代表用户一定能看到它。如果 source 仍 cloaked 而 proxy root 已撤，用户会看到空白；如果 proxy 和 real source 无约束同时可见，又会出现 duplicate/flash。真正需要原子化的是谁拥有可见像素。

V2.5 的日志还证明了 transaction 粒度本身会成为性能和正确性问题：逐成员执行 endpoint / cloak / flush / verify 时，close 后仍存在约 58–85ms 的 proxy handoff 尾段，中位约 76.6ms，并随参与 member 数增长。PR #90 因此把 endpoint apply/layout 和 cloak/uncloak 收敛成整队列批处理，并减少重复 Render/DwmFlush 边界。这里保留的经验不是“永远只有一次某个 Win32 调用”，而是**共享一个可见交接的成员应该共享 publication/verification 边界**。

### Rejected / Do not reintroduce

- 不允许“先全部 cloak，稍后再发布 cover”。
- 不允许 cover 丢失后什么都不做、先空等 timer 才首次恢复 real source。
- 不在 completion retry 预算耗尽后再切入另一套持续定时恢复。
- 不把资源 Dispose 当作 authority transfer。
- 不为同一 visual transaction 按 HWND 重复执行 `apply → render/flush → verify → next member` 的完整交接；成员级准备可以独立，但 authority swap 应在共享边界统一完成和验证。

### Evidence

- `9c5c2679194edf2e3d84261f1b9a58faf7b16a5b` / PR #90 — 批量 endpoint、cloak/reveal 与 UI-critical handoff 收敛。
- `59920e0bd8b50cfc476c090b9fcfa38f427e9862` — shared compositor failure 时按 queue 安全 reveal/drain，而不是破坏其他 authority。
- `f444f2897d1a741d2478a5d9af15744ed6a99716`。
- `bb45739d49b16b4e609333476888f65f402fb17b`。
- 当前 `src/EdgeCapsuleQueueCompositionProxy.Handoff.cs`。

---

## D-010 — Successor 继承 predecessor 的 live authority

**Status:** Accepted

### Decision

同一 monitor/edge queue 上已有 active proxy 时，新事务作为 successor generation：复用同一 output HWND / DComp target，从 predecessor 当前呈现 sample 重新基线化，carry forward predecessor 仍拥有的成员和 cloaked real source；引入新 source 时可以用 predecessor live surfaces + 新 live sources 组成短暂 admission cover。只有现有 output envelope 已覆盖 successor 需要区域时才允许直接 admission。

### Why

把 successor 当成一次新的冷 proxy，会产生两套 cloak/source 集合和两个 output HWND 的 z-order，并可能让 predecessor 的 stationary peer 在 root replacement 时消失。

### Rejected / Do not reintroduce

- 不先 dispose predecessor 再冷启动 successor。
- root replacement 不只带本次 changed member 而遗漏 predecessor stationary peers。
- 不为扩大 successor envelope 移动仍承载 predecessor root 的 output HWND。

### Evidence

- `be94659d555b79759853fb392b1af5a4577d19fa`。
- `bb45739d49b16b4e609333476888f65f402fb17b`。
- 当前 successor admission / carry-forward 代码。

---

## D-011 — Floating drag 是独立且持久复用的真实 HWND

**Status:** Accepted

### Decision

脱离队列/跨边拖拽使用 `EdgeCapsuleDragWindow`，不复用 docked 单边 host。controller 序列化 capsule reorder，因此进程级只维护一个 pooled drag HWND；其 HWND 和 WPF tree 长期存在，lease 时只重新绑定当前拖动对象的 presentation。主胶囊横向整队迁移同样租用这一 pooled HWND，只复用 `FloatingFree` 视觉与 native drag；队列成员、monitor/edge、collapse 状态和起始高度仍由 controller 的 queue transfer 一次提交，master 不伪装成 Paper。

### Why

Docked capsule 有 wall-side straight edge、close segment、bounded capacity 和 queue placement；FloatingFree 是对称自由胶囊。复用同一 host/visual tree 会让 edge column、corner、DPI 和 width 状态相互污染；每次重新 Create/Show/Close 又会把 WPF Window 冷启动放回输入热路径。

### Rejected / Do not reintroduce

- 不让 `EdgeCapsuleHost` 临时变成 floating pill。
- 不为每次拖拽重建 WPF visual tree / HWND。
- 在 controller 仍保证单 drag session 时，不建立多个备用 drag host 池。

### Evidence

- `cc9906ab940bc0e11905401fb079fdedc1f05427` — `fix(edge): keep one persistent drag host`。
- 当前 `src/EdgeCapsuleDragWindow.cs`。
- 当前 `src/MasterCapsuleQueueTransfer.cs` / `src/MasterCapsuleWindow.cs`。

---

## D-012 — Presenter transition 使用 Rendering cadence；watchdog 只救活

**Status:** Superseded by D-032

### Decision

正常 edge transition 由 presenter 持有，并由同 Dispatcher 的 shared `EdgeCapsuleFrameScheduler` 在 `CompositionTarget.Rendering` 上推进。liveness watchdog 只在 active transition 未及时得到 Rendering 推进时补一次 frame；具体阈值属于实现参数，不是架构决策。

### Why

长期 `DispatcherTimer`/高频 timer 会与 WPF compositor cadence 漂移；纯 Rendering 又可能在某些调度边界失去活性。最终选择是一套正常 frame clock + 一个按需 rescue，而不是两套持续竞速的 frame producer。

### Rejected / Do not reintroduce

- 不恢复长期固定间隔 `DispatcherTimer` 作为第二动画引擎。
- watchdog 不在无 active transition 时持续运行。
- pending reconcile / external native batch 未释放时，watchdog 不穿透 ownership 强行推进。

### Evidence

- `303c9ebd22fa69d75a32bb7cb923c42cfb512fb5`。
- `708dcd267827cee9f9174d9e9c49303ae3b760e8`。
- `e5e07526da0d9b6178975e5c7e90debf4d4a6241`。
- `ce406c10507418c67b32bd17b9c7b99819201145`。
- `a3c8b62962178ca5d6a63f5c555c7c0a847eee56`。
- 当前 `src/EdgeCapsuleFrameScheduler.cs`。

---

## D-013 — Proxy handoff 等待真实 WPF terminal presentation，而不是靠额外 delay

**Status:** Accepted

### Decision

proxy animation 到逻辑终点后，最终 real/WPF presentation 必须先完成 endpoint flush/apply、必要的 WPF render turn、真实 bounds verify 和 authority swap 条件，再允许撤 compositor cover。

completion timer 只能发起完成尝试，本身不是 WPF terminal frame 已就绪的证明；尝试失败时 cover 继续持有 authority，并在后续重试中重新走 endpoint 准备与验证。D-056 补充精确终帧要求；不能用动画准入容差替代终态提交与 handoff 验证。

### Why

DComp 动画结束和 WPF 最后一帧真正进入 DWM 并非天然同一个调用点。固定 completion guard 只能降低 race 概率，不能构成 correctness proof。

### Rejected / Do not reintroduce

- 不使用“再延迟几毫秒”作为 terminal-frame 正确性的证明。
- 不把 completion timer 到期等同于 WPF 已完成。
- endpoint apply/layout/verify 失败时不先撤 cover。

### Evidence

- `c9aa1910d6533e95947567e4b057e87b0e93f7ae`。
- `bcc6740e992af048cc28f8b810168301434f9555`。
- `4200162d363dc4f22bacc198e599ba917da3f36f`。
- `9f7a04ba4c1d01103fb53679f3b939b9e16083d0`。
- 当前 `FinishEdgeCapsuleQueueCompositionProxy` 路径。

---

## D-014 — Pointer truth 来自 presented `InteractiveBounds`

**Status:** Accepted

### Decision

Hover、Preview 和 preview corridor 的物理命中，以当前用户实际看见/已应用 presentation 的 `InteractiveBounds` 为准。WPF/native enter/leave 只是触发重新采样的 signal。proxy 拥有可见像素时，也消费同一 sampled logical frame 的 `InteractiveBounds` 做输入路由。主胶囊收起／展开 proxy 不拥有 capsule 输入语义，因此其 output HWND 在 publication 前进入已验证的原生 passthrough 模式，而不是把整个透明 envelope 交给 hit-test 兜底；该模式按 host generation 单向锁存，interactive proxy 使用未进入 passthrough 的 output host。

### Why

透明 chrome、bounded host capacity、DComp translation 和 WPF transition 会让 HWND rectangle 与真正可交互 capsule rectangle 不一致。native leave 不是最终 truth，整个 host/proxy envelope 也不能变成 hit area。

### Rejected / Do not reintroduce

- 不直接在 `MouseEnter/MouseLeave` handler 写 Hover business state。
- 不把透明 host capacity 或 compositor envelope 当 capsule/corridor bounds。
- 预测算法不能否决“已经物理离开整个合法区域”的事实。

### Evidence

- 当前 `EdgeCapsulePresenter.Reconcile`。
- 当前 `src/EdgeCapsuleQueueCompositionProxy.Routing.cs`。
- D-065 / E-019：逻辑上的同一 `InteractiveBounds` 或时间样本，不构成 DComp 可见帧与 Win32 输入区域原子生效的证明；历史实验与当前主线实现必须区分。
- `dcf2033d41b3b52c3036eb6a3d4204b2b3441cd9` / `e15796d57f6126e242445c54a8813fd022c35978`。

---

## D-015 — 四类知识分工：AGENTS 路由与执行，Architecture 当前方向，Decisions 历史取舍

**Status:** Accepted

### Context

同一个架构事实如果同时被复制进 AGENTS、专题文档、Architecture 和手工验收矩阵，会快速漂移；但把 AGENTS 过度瘦成几行目录，又会丢掉已经验证有价值的详细 Agent 执行规则。

### Decision

PaperTodo 长期维护四类互补知识：

- `AGENTS.md`：**任务路由 + Agent 执行规则**。告诉 Agent 什么任务先读哪里，同时保留项目专用、可执行、容易踩错的详细规则。
- `ARCHITECTURE.md`：**当前技术选型、架构结构和已确立技术方向**。回答“现在应该按什么原则设计”。
- `DECISIONS.md`：**历史取舍、失败路线、踩坑和 why**。回答“为什么会走到这里”。
- 关键代码注释：局部 why、不变量和危险边界。

不建立需要人工长期同步的第二套完整架构说明或长期场景验收矩阵。可执行正确性优先进入编译、行为测试、probe、诊断日志或任务当次验证记录。

### Why

这四类信息的读取时机不同：AGENTS 是常驻执行上下文，Architecture 用于建立当前技术 mental model，Decisions 用于防止重复走历史弯路，代码注释服务局部修改。让每种知识有自然 owner，才能减少漂移而不牺牲 Agent 执行细节。

### Consequences

- 把知识迁入 Architecture/Decisions **不等于机械删除 AGENTS 的详细规则**；凡是 Agent 执行任务时仍需直接遵守的规则可以继续留在 AGENTS。
- AGENTS 可以用一句硬规则重复 Decisions 的结论，但历史原因、失败过程和证据放 Decisions。
- Architecture 不记录未确认未来方案，也不复述 PR 历史。
- `docs/edge-presentation-v3-lite.md` 不再作为并行当前架构文档保留；历史演进由 Decisions + git/PR 保存。

---

## D-016 — V3 Lite 完成后删除一次性验证脚手架

**Status:** Accepted

### Decision

PR #94 为完成 V3 Lite 曾引入 source export、finalizer、clean-state verifier 等一次性 workflow/script。最终实现验证完成后，这些迁移脚手架被删除，主线只保留生产代码、通用 CI 和仍有长期价值的 diagnostics。

### Why

一次性迁移脚本适合受控大重构，但完成后继续留在仓库会制造“它是不是仍是生产流程的一部分”的歧义，并增加根目录/Actions 噪音。通用 diagnostics 与一次性 orchestrator 是不同类别。

### Evidence

- `849c9bb044550a7c267078e0a6bfe1f8af56b1bb`。
- `899f3cd284eaa19b45cc8ae6a953f5500ca2a57b` — PR #94 merge。

---

## D-017 — 托盘沿用 Hardcodet WPF `IconSource` + 本地 popup lifecycle

**Status:** Accepted

### Context

托盘菜单曾集中暴露首次右键定位、跨 DPI 坐标、Popup HWND 建立时机和 focus 归还问题。单独在 PaperTodo 外层加 popup/预热/轮询补丁会绕开 Hardcodet 自己的生命周期，修一个时序又制造另一个时序。

### Decision

托盘继续使用 `TaskbarIcon.IconSource = LoadTrayIconSource()`；外部 `PaperTodo.ico` 保持用户覆盖入口。跨 DPI popup activation/focus 由仓库固定的 `vendor/wpf-notifyicon` 路线承担，菜单仍在打开时按当前状态重建。

### Why

当前 `IconSource + 本地 wpf-notifyicon fork + 真实 Popup HWND` 是已经共同解决 DPI/focus 问题的一整套路径。这里保留的是“不要绕开这套控件生命周期”的结论，而不是声称某一个 API 单独解释所有托盘 bug。

### Rejected / Do not reintroduce

- 不把默认托盘路径换回 `System.Drawing.Icon`。
- 不用手动 popup、菜单预热或全局鼠标轮询修首次菜单问题。
- edge context-menu focus 清理不无条件提前到 WPF menu mode 尚未退出时。

### Evidence

- `src/AppController.Tray.cs`。
- `vendor/wpf-notifyicon`。
- `200b23e0826632dae630bc565b41328421381b63` — 接入本地 fork 处理 DPI/focus。
- `5da90e5428e8f68a29b777227454556f862b8e5c` — 托盘打开前清理遗留激活状态。

---

## D-018 — Edge plugin mini 由宿主持有 window/queue/input authority；不同能力走各自安全路径

**Status:** Accepted

### Context

插件协议从结构化 capsule 发展到 1.8 mini 后，Native mini、Web `miniEntry`、曾试验的真实 WPF 正文迁移和旧 capsule fallback 的生命周期并不相同。把它们强行做成一条“先显示旧 fallback、稍后替换”的统一流水线，会重新制造 surface ownership、冷启动和 publication 时序问题。

### Decision

插件可以提供 Native 专属 mini、Web `miniEntry`、自定义/标准 capsule 或 plain text，但 Edge preview 的窗口、queue placement、外层尺寸会话和输入 authority 始终属于宿主。

当前能力路径分别处理：

- Native 专属 mini：只接纳 fresh、unparented、pure-WPF tree；创建失败可以降级到 capsule fallback。
- Web `miniEntry`：使用专属 Web mini host；当前实现不先画旧 1.6/1.7 capsule，准备期间使用透明占位，只有当前文档完成、`mini.ready()` challenge 通过并跨过真实 Rendering publication boundary 后才显示 Web surface。
- Native 正文迁移：该便利路线已退役；需要丰富 Native Edge Preview 时提供专属 `IPaperMiniViewProvider`，否则进入 capsule fallback。
- 没有专属 preview 能力时：进入 custom/standard capsule/plain-text fallback。

### Why

如果插件自己拥有 preview HWND、queue placement 或第二份 authoritative state，Edge 会重新出现多套 geometry/visibility/input ownership。直接搬运 `HwndHost`、WebView2、已挂载 tree 等 foreign/native 生命周期也会破坏 bounded-host 边界。

### Rejected / Do not reintroduce

- 不让插件拥有 edge queue HWND 或 placement authority。
- 不把 `Window`、`HwndHost`、WindowsFormsHost、WebView2 或已挂载控件当作可迁移 Native mini tree。
- 不让旧 same-origin Web document 仅凭 queued `miniReady` 获得新 generation publication authority。
- 不让插件复制宿主的自动宽度/queue placement 算法。

- 不重新引入把 authoritative body View 搬进 Edge Preview 的 reparent/snapshot/warmup/retry 路线；需要 richer Native preview 时由插件提供 fresh dedicated mini tree。

### Evidence

- `51ca6393e96c8c40a73332aea50aac5440f28907` — protocol 1.8 edge mini views。
- `0d972264c581970e9a9a762ce07f7131653e5f2b` — harden protocol 1.8 mini previews。
- `18c65047f7651d1d697b1fad21611ee65e99b940` — defer cold Web mini initialization。
- `src/PaperWindow.PluginMiniView.cs`。
- `src/WebPaperBodySession.Mini.cs`。
- PR #137 — 退役 Native body migration，删除 reparent/snapshot/warmup/retry 路线。

---

## D-019 — 内置 Note 编辑与浏览共享同一个 `MarkdownTextBox`

**Status:** Accepted

### Decision

内置 Note 的编辑态和浏览态复用同一个 `MarkdownTextBox`，通过 presentation/interaction 状态切换，而不是建立两套文本控件并同步内容、滚动和选区。

### Why

两套文本 surface 会产生滚动位置、换行测量、selection、caret、图片布局和编辑提交时序的双向同步问题。单控件切状态保持一份真实文本 surface，避免浏览态和编辑态短暂分叉。

### Rejected / Do not reintroduce

不为了浏览态视觉方便复制第二个 Markdown 编辑/显示控件并做双向同步。

### Evidence

- `src/PaperWindow.Note.cs`。
- `src/MarkdownTextBox.cs`。

---

## D-020 — 插件状态与核心 `data.json` 分域持久化

**Status:** Partially superseded by D-040（恢复分流部分由 D-040 替代；数据分域与附属清理边界保留）

### Context

Paper body plugin 引入后，provider settings、provider-scoped Runtime state、stateVersion 和 per-paper frontend state 具有独立版本迁移、独立失败和独立删除清理语义。如果把 opaque plugin state 塞进核心 `AppState`，插件损坏/迁移会直接扩大核心数据恢复面的风险。

### Decision

宿主管理的插件 settings、provider Runtime state 与 per-paper frontend state 由 `PaperBodyPluginDataStore` 独立保存在 `plugins/data/*.json`；核心 `data.json` 只保留 PaperTodo 自己需要理解的 paper/provider 关系和轻量 presentation cache。Runtime state 每个 provider 一份，Body/Mini 共用的 frontend state 按 Paper 保存。

插件状态读失败时保留问题源，并使用独立 recovery 路径继续；插件状态故障不能阻断核心 `data.json` 的正常读取。删除 paper 后的插件状态清理也独立重试，不把附属清理失败升级成核心 save failure。

### Why

插件数据和核心业务状态的 ownership、版本节奏和可靠性边界不同。分域后，宿主仍控制插件数据协议，但单个插件的数据问题不会污染整个 PaperTodo 恢复路径。

### Rejected / Do not reintroduce

- 不把任意插件 JSON/blob 重新并入 `PaperData` / `data.json` 主协议。
- 不让插件绕过宿主 DataStore 自己建立一份会与宿主状态竞争的 authoritative Runtime 或 per-paper state。
- 不因为插件附属清理失败而回滚已经成功提交的核心 paper 删除。

### Evidence

- `src/PaperBodyPluginDataStore.cs`。
- `src/PaperBodyPluginRegistry.Settings.cs`。
- `src/PaperPluginRuntimeStateApi.cs`。
- `src/AppController.PluginApi.cs` 的 deferred plugin-state cleanup。
- `aac0ef7c400a53d65e185e5c41e21e67c35f1e4b` — plugin protocol 1.2 引入 `PaperBodyPluginDataStore`，将插件 settings 与 per-paper state 从核心 `data.json` 分离到 `plugins/data/*.json`。
- `a7dc481f2a5c6dfe95de51a5cfc2eb01f97cb69d` — plugin/MCP hardening，强化失败/恢复边界。

---

## D-021 — 插件与 MCP 共用 `PaperCommandService` 作为外部业务命令边界

**Status:** Partially superseded by D-040（读取前提交部分由 D-040 替代；共享 mutation 边界保留）

### Context

MCP 和 paper-body plugin 是两种不同的外部入口，但都需要读取和修改同一份 Paper/Todo/Note 业务状态。早期 MCP 路径曾拥有自己的 commit、rollback 和 UI reconcile 辅助逻辑；插件 workspace API 加入后，如果继续让每种 transport 各复制一份业务 mutation，会产生参数约束、保存失败回滚、待提交 UI flush 和事件发布语义逐渐分叉的问题。

### Decision

所有供插件 Host API 与 GUI 侧 MCP 共用的 Paper/Todo/Note 读取和业务 mutation 统一进入 `PaperCommandService`。该 service 拥有跨 transport 一致的业务边界，包括：

- 外部写入若目标是正在编辑的内置 Markdown，只先提交该目标的待提交文字；不为其他目标或第三方正文做全局 Commit；
- 统一参数、类型和业务约束；
- 对一次 mutation 做同步持久化提交；
- 保存失败时恢复内存 snapshot / 新建对象等可回滚状态；
- 持久化成功后再做必要的 UI reconcile；
- 以 `PaperOperationContext` 区分来源并在成功后发布外部事件。

MCP transport 继续拥有 JSON/MCP 参数映射和 MCP 授权；plugin host 继续拥有 manifest permission、session validity 与事件裁剪。Transport、权限和 surface 生命周期不下沉进 `PaperCommandService`。

### Why

同一项业务操作不应因为来自 MCP 还是插件就拥有两套 transaction 语义。把可复用业务命令集中后，新增外部入口只需要做 transport/permission 适配，保存、rollback、UI/event 顺序仍由一个 authority 保证；同时避免把 `PaperCommandService` 扩成了解 WebView、MCP protocol 或插件生命周期的万能层。

### Rejected / Do not reintroduce

- 不让 MCP、Web bridge 或 Native plugin adapter 直接修改 `AppState` 后自行保存、回滚和刷新 UI。
- 不为不同外部 transport 各维护一套近似的 Paper/Todo/Note command service。
- 不把 transport authorization、plugin permission 或 surface lifecycle 吸收到共享业务 service。
- 不因为 post-commit UI 刷新失败而把已经成功持久化的 mutation 伪装成“业务未提交”，从而诱发调用方重放。

### Consequences

- 新增外部 Paper/Todo/Note 能力时，先判断能否扩展 `PaperCommandService` 的共享业务合同，再由各 transport 做适配。
- GUI 内部直接交互不因此强制全部改走这层；这条 Decision 约束的是**外部命令边界的共享业务语义**。

### Evidence

- `src/PaperCommandService.cs`。
- `src/McpCommandService.cs`：只做 MCP transport/authorization，并把业务读写委托给 `PaperCommandService`。
- `src/PaperBodyPluginHostApi.cs`：只做 plugin permission/session 边界，并把业务读写委托给同一 service。
- `16cfdb76672390df28a8445937f994af0a0cdc2f` — `feat: add reviewed MCP architecture`，形成最初外部命令事务边界。
- `a7dc481f2a5c6dfe95de51a5cfc2eb01f97cb69d` — plugin v2 / MCP hardening，收敛外部写入失败与恢复语义。

---

## D-022 — Plugin Top Bar 使用宿主绘制 descriptor + Paper/Runtime 分域

**Status:** Accepted

### Context

Protocol 2.0 引入 Top Bar 时，后台还命名为 provider `appRuntime`：Paper action 跟随某张 paper body session，Global action 跟随 provider 级 app runtime，而后者是否存在由这个 provider 当前是否至少拥有一张实体插件 Paper 决定。后续 D-029 将 `appRuntime` / `paperRuntime` 收敛为一个 provider `runtime`，但 Paper/Global 两类 presentation owner 分域不变。

如果直接让插件塞 `FrameworkElement` / Button / WebView，插件会同时获得尺寸、主题、Hover、DPI、focus、responsive layout 和 popup 等宿主 chrome ownership；如果把 Top Bar 方法塞进 `Workspace`，又会污染 D-021 已经收敛的 Paper/Todo/Note 数据命令边界。反过来，如果 Global 直接跟随某张 body session，就会因为纸片折叠、隐藏或正文未启动而误丢 Global UI；如果只凭插件安装状态又会让没有任何实体插件实例的 provider 永久占据全局 UI。

### Decision

当前协议 2.1 将 Top Bar 定义为**宿主绘制、并按真实 owner 生命周期分域的 presentation capability**：

- Paper scope 使用 `PaperBodyContext.TopBar` / `IPaperTopBarApi`，只属于当前 paper body session。
- Global scope 使用 `PaperPluginRuntimeContext.GlobalTopBar` / `IPaperGlobalTopBarApi`，属于 provider 级 Runtime，但 Runtime 本身以**实体插件 Paper 的存在性**为 owner：至少一张 `Note` Paper 的 `BodyProviderId` 指向该 provider 时存在，0 张时不存在。
- 正常可见启动时先处理已启用的 `startupPaper`，使其有机会创建/恢复真实插件 Paper；`startupPaper` 阶段完成后再按最终 `State.Papers` reconcile Runtime。`--hide` 不创建 `startupPaper`，而是直接按已持久化的实体 Paper reconcile。运行中 0→1 启动、1→0 Dispose；隐藏、折叠、没有展开正文或没有 live body session 都不影响 Runtime。
- 未声明 manifest capability `runtime` 的 Native plugin 继续保持 manifest-only discovery 与按 Paper 使用时懒加载；声明后也只有满足实体 Paper 条件时才因此加载 Native DLL，并要求实现 `IPaperPluginRuntimeProvider`。Web Runtime 使用同一插件 origin 下独立的 `runtime.html`。
- PaperTodo 始终拥有顶栏 WPF tree、按钮尺寸/位置、主题、Hover、DPI、字体缩放和 responsive layout。插件只提交 action descriptor，不提交真实控件。
- 图标只接受短字符或受限 SVG/WPF Path Data。Path 可以使用宿主当前前景色 Fill 或 Stroke；不接受完整 SVG document、WebView 或任意 WPF tree。
- Paper scope 只能 suppression 宿主明确白名单中的 `NewTodoPaper` / `NewNotePaper`，不能删除关闭、置顶、标题拖动或窗口生命周期入口。
- 每个 provider 至多有一个运行中的 Global Top Bar Runtime owner。删除/改造非最后一张实体插件 Paper 不影响 Global action；最后一张消失时 Runtime 和 Global contribution 一起结束。
- Global 点击提供目标 `PaperId` / `Type` / `BodyProviderId`。插件若要读取或修改目标内容，仍通过 Runtime Workspace → `PaperCommandService`，不在 Top Bar 再复制一套业务 mutation。
- Web Body 只拥有 Paper Top Bar，Web Mini 不拥有 Top Bar；Web `runtime.html` 拥有 Global Top Bar 及其他 Runtime-scope API。对应 document 导航、renderer failure、最后一张实体插件 Paper 消失或 Runtime/session Dispose 都撤销自己 scope 的 contribution。
- Runtime Workspace / GlobalTopBar facade 把 Native 后台线程调用 marshal 回宿主 UI Dispatcher；paper-session presentation 继续遵守自己的 WPF Dispatcher 生命周期。
- PaperTodo 不提供插件热重载入口。插件 manifest、DLL、Web body/mini/runtime 等文件的安装、删除或修改统一在下一次启动时重新发现并生效。

### Why

这套边界让插件获得“功能入口”，但不获得宿主 chrome 的结构 authority。主题、DPI、布局和交互一致性继续只维护一套；未来 PaperTodo 修改顶栏实现时，不需要把任意插件 WPF tree 当成 ABI。

Global 的关键不是“某张纸片 session 是否正活着”，也不是“这个插件是否安装”，而是**这个 provider 当前是否真的有实体 Paper 实例**。因此正常可见启动中，已启用的 `startupPaper` 必须先执行，再决定 Runtime；已有实体 Paper 即使隐藏、折叠或从未展开正文，Global 仍可在软件启动后正常注册；删除/改造最后一张时又能自然回收。这样既不会用隐藏 session 冒充全局生命周期，也不会让无实例插件静态占据全局按钮。

把 Top Bar 与 Workspace 分开也保持了 D-021 的可理解性：Workspace/MCP 共享的是业务数据语义，Top Bar 是 presentation；Runtime Workspace 仍复用相同 `PaperCommandService`，只是拥有 provider 级生命周期和线程适配。

### Rejected / Do not reintroduce

- 不开放 `AddGlobalTopBar(FrameworkElement)`、任意 Button/WebView 或完整 SVG DOM。
- 不把 Global Top Bar 做成仅凭 manifest/安装状态就永久存在、没有实体 plugin paper owner 的静态 UI。
- 不把 Global action 绑回某张 paper session、Web body 或 Web Mini。
- 不为了维持 Global action 创建隐藏 paper/session；需要启动时产生实体插件实例时使用真实 `startupPaper`。
- 不把 Paper 可见性、折叠/展开状态或 body session 是否启动误当成 Runtime existence truth。
- 不把 Top Bar 方法塞回 `IPaperTodoHostApi` / Workspace 数据合同。
- 不在 Top Bar callback 内复制 Note/Todo 读写、保存、rollback 或 UI reconcile；业务 mutation 继续走 `PaperCommandService`。

### Consequences

- Top Bar action descriptor 是公开协议，需要保持小而稳定；新增复杂控件能力前先判断是否会重新转移宿主 chrome ownership。
- Global action 数量、字符/SVG 输入范围和可隐藏宿主 action 属于宿主保护边界；具体视觉尺寸仍由 PaperTodo 当前主题/布局实现决定。
- `runtime` 是显式 opt-in 的 provider 生命周期，但其存在性由实体插件 Paper 集合派生；普通插件没有实体 Paper 时不会仅因安装而运行。
- 插件没有 Reload/hot-replace UI；修改插件文件后统一重启 PaperTodo，避免同时维护 Web 热重载与 Native CLR 已加载版本两套语义。
- Web Body/Mini/Runtime 可以复用底层 request/response transport，但各 surface 的 API scope 必须由宿主来源决定，不能靠页面自己声明身份。
- 当时宿主只接受 `apiVersion: "2.1"`；后续版本兼容与演进策略由 D-039 更新，Top Bar 的 ownership 决策本身不变。

### Evidence

- `PaperTodo.Plugin.Abstractions/PaperBodyPluginContracts.cs`：Paper action/icon/invocation contract 与 `IPaperTopBarApi`。
- `PaperTodo.Plugin.Abstractions/PaperPluginRuntimeContracts.cs`：`IPaperGlobalTopBarApi`、`PaperPluginRuntimeContext`、`IPaperPluginRuntimeProvider`。
- `src/AppController.PluginStartup.cs`：`startupPaper` 先于 Runtime ownership reconcile。
- `src/AppController.PluginRuntime.cs`：实体 Paper 0↔1 reconcile、provider Runtime lifetime 与失败隔离。
- `src/PaperPluginRuntimeWorkspaceApi.cs`、`src/PaperPluginRuntimeHostApi.cs`：Runtime Workspace / GlobalTopBar facade 与 UI Dispatcher 边界。
- `src/AppController.PluginTopBar.cs`：Paper session 与 Global Runtime 注册分域、输入校验与统一渲染状态。
- `src/PaperWindow.PluginTopBar.cs`：宿主绘制、主题/字体/响应式与 suppression reconcile。
- `src/WebPaperBodySession.TopBar.cs`：Web body 的 Paper document-generation ownership。
- `src/WebPluginRuntime.cs`：独立 Web Runtime surface、Global action 与失效清理。
- `src/PaperBodyPluginRegistry.cs` 与 `tests/PaperTodo.ProtocolPolicyChecks/Program.cs`：单一协议 2.1 基线。
- `plugin-samples/PaperTodo.Plugin.TopBarWeb/`：Body Paper action + `runtime.html` Global action、字符/Stroke SVG、点击后复用 Workspace 的当前示例。

---

## D-023 — Lightweight Prewarm 保留一次性首用预热

**Status:** Accepted

### Context

V3 Lite 收敛后，`EdgeCapsuleQueueCompositionProxy.PrewarmLightweight` 仍会在启动 idle 阶段创建并释放一组临时 WPF HWND / DComp surface / visual，用于提前支付首次真实 Edge hover / queue composition 的一部分系统首用成本。因为这段代码本身看起来不“轻”，后续性能审查容易反复把它当成尚未验证的删除候选。

### Decision

保留当前 **Lightweight、一次性、启动 idle 后执行** 的预热。此前已经做过实际 A/B，对首次交互有可观察收益；没有新的可复现实测反证时，不因为它会临时创建 HWND/DComp 资源而重复要求同一轮“是否需要 A/B / 是否直接删除”的验证。

这次整理没有在仓库中找回当时的原始数字，因此这里只记录已经确认的结论与边界，不补造延迟、CPU 或 DWM 数据。若以后找回原始记录，可以补充 Evidence。

### Consequences / Boundaries

- 预热不取得 presentation ownership；WPF/bounded host 继续拥有 shape/size/presentation，DComp 仍只承担 live HWND surface translation/handoff。
- 不因为“预热有效”重新引入 bitmap snapshot、clip/scale/effect resize、Reveal/Conceal、第二套 presentation state 或长期 warm pool。
- 如果未来预热实现明显扩张、Windows/DWM 行为改变，或出现新的可复现实测回归，可以重新 benchmark。

### Evidence

- `App.xaml.cs`：启动 idle 条件与预热调度。
- `src/EdgeCapsuleQueueCompositionProxy.LightPrewarm.cs`：Lightweight Prewarm 本体。
- D-007～D-010：bounded live host、WPF owns shape、DComp translation-only 与 handoff authority 的长期架构边界。
- PR #137：4.0 slim-down review 再次暴露了该实测结论此前没有进入长期知识 owner。


---

## D-024 — Web `backgroundUpdates` 使用 per-Paper Runtime，不借 Body WebView 保活

**Status:** Superseded by D-029

> 本条保留协议 2.0 时曾经采用的 per-Paper Runtime 路线。D-029 已将它替换为 provider 单 Runtime；下列为当时的 Decision 与取舍，不再是当前插件合同。

### Decision

Web provider 声明 `backgroundUpdates` 时必须同时声明 `paperRuntime` 入口。宿主由 `AppController` 按真实 `PaperData.Id` 持有一份独立后台 WebView；它从创建起固定挂在后台 runtime host，不进入 `PaperWindow`，也不因 Paper 隐藏、折叠、Body reload/失败/重建或当前没有 Window 而结束。

`WebPaperBodySession` 只负责完整正文 UI；provider 级 `appRuntime` 继续保持每 provider 0/1 的全局生命周期。Native `backgroundUpdates` 保持现有 body-session 语义，因为它没有 WebView 跨 HWND 的 controller 搬运问题。

### Why

旧实现让同一个 WebView 同时承担前台 UI 和后台 JS runtime。未展示的 WebView 先挂在隐藏 HWND，第一次进入真实 PaperWindow 时又必须 Dispose/Recreate，导致 timer、Promise、WebSocket、closure 和内存状态被 UI 宿主切换误杀。把 runtime 仅移到 `PaperWindow` 仍不完整，因为启动时本来就隐藏的 Paper 可以没有 Window。

### Rejected / Do not reintroduce

- 不把已初始化的 Body WebView 在隐藏 HWND 与 PaperWindow HWND 之间搬运。
- 不用 provider 级 `appRuntime` 模拟多 Paper 实例；每张 Paper 的后台实例必须独立。
- 不让 PaperRuntime lifetime 依赖 `PaperWindow` 是否已经构造。
- 不用保存 JSON 假装能恢复 WebSocket、Promise、timer 或 JS 闭包的连续 runtime。

### Evidence

- `cced20b` / PR #148：建立过独立于 Body/PaperWindow 的 per-Paper Web Runtime。
- 该提交中的 `src/WebPaperRuntime.cs` 与 `src/AppController.WebPaperRuntime.cs`；当前代码已由 D-029 路线删除这些实现。


---

## D-029 — 插件后台统一为 provider 单 Runtime

**Status:** Accepted

### Context

协议 2.0 一度同时存在 provider `appRuntime` 与 Web `paperRuntime`：前者一插件一个，后者一张 Paper 一个隐藏 WebView。随着后台状态、消息、失败重试和 presentation ownership 都开始在两层重复，插件作者需要先选择“哪个后台”，宿主也需要维护两套生命周期。

### Decision

PaperTodo 只提供 **一个 provider Runtime 后端**。一个插件无论有一张还是多张 Paper，宿主最多创建一个 Runtime；多张 Paper 是 Runtime 中以 `paperId` 区分的逻辑实例。Body 和 Mini 是前端 surface，不承担后台保活职责。

Web 与 Native 使用相同语义：Web Runtime 是一个隐藏 WebView/JS 页面，Native Runtime 是一个长期 C# 对象。插件如果需要多个 Worker、线程、子进程、浏览器实例或隔离域，由插件在自己的 Runtime 内创建和管理，宿主不提供第二种 per-Paper backend 协议。

Runtime 使用 provider-scoped state；Body/Mini 继续使用 per-paper frontend state。声明 Runtime 后，长期 Paper 标题/Header/胶囊由 Runtime 按 `paperId` 唯一发布，避免后台与前端双写。

生命周期与状态合同同时收敛为：

- manifest 统一使用 capability `runtime`，公开类型统一使用 `PluginRuntime` / `PaperPluginRuntime*`，不再保留 `AppRuntime` 或 `PaperRuntime` 第二套名字。
- 每张 Paper frontend/body state 最大 10 MiB，整个 provider Runtime state 最大 20 MiB，独立计额；新版 Runtime 不用低 `stateVersion` 覆盖已存在的高版本状态。
- Runtime 启动时通过 `Papers.List()` 读取全量快照，之后 `Subscribe()` 只接收增量。删除 provider 最后一张 Paper 时，若当前仍有存活且可投递的 Runtime lease，宿主在撤销 lifetime 前先 reconcile 并投递最终 `PaperRemoved`。启动/重建中、`Failed` 或 Web document 不可投递期间不承诺该事件必达。
- Web Runtime renderer 恢复期间不缓存业务消息；不能真实投递时返回 `runtime_unavailable`，宿主不提供 exactly-once 或延迟业务命令队列。
- 宿主级恢复不维护 Backoff 队列：成功运行后的 Runtime 需要整体重建时只立即尝试一次，重建期间保留最后展示；再次失败后清除 Runtime 动态 Header/Capsule 并回退静态 Paper 展示。

### Why

- 常见插件后台天然是一插件一个；多实例通常是同一后台管理多个业务对象。
- 旧 Web per-Paper Runtime 并没有提供独立浏览器 Profile/Cookie 隔离，却为每张 Paper 额外创建 WebView、重试状态和消息桥。
- 插件数据文件本来就是“一 provider + 多 Paper”的结构，单 Runtime 与持久化模型更一致。
- 删除宿主的 per-Paper backend 后，Web/Native 的概念和生命周期一致，第三方插件不再需要理解两套后台。

### Rejected / Do not reintroduce

- 不恢复 manifest `paperRuntime` 或宿主管理的 `WebPaperRuntime[paperId]`。
- 不用 Body/Mini 的可见性作为长期业务后台生命周期。
- 不为“可能需要隔离”预建第二套后台协议；真实插件需要隔离时自己管理内部 Worker/进程。
- 不让 Runtime 与 Body/Mini 同时成为同一长期 presentation 的 authority。

### Consequences

一个 provider Runtime 故障会暂时影响该 provider 的所有逻辑 Paper，这是用更小、更明确的宿主模型换取的故障域扩大。需要更细隔离的插件自行在 Runtime 内拆 Worker/进程。PaperTodo 仍负责 Runtime 的 provider 生命周期、薄路由和粗粒度恢复，不升级成通用消息总线或进程编排器；因此也不对 Runtime 不可投递期间的生命周期事件做 exactly-once 保证。

### Evidence

- `src/AppController.PluginRuntime.cs` / `src/AppController.PluginRuntimePapers.cs`。
- `src/PaperPluginRuntimePapersApi.cs` / `src/PaperPluginRuntimeStateApi.cs`。
- `src/PaperBodyPluginDataStore.cs`。
- `src/WebPluginRuntime.cs`。
- `PaperTodo.Plugin.Abstractions/PaperPluginRuntimeContracts.cs` / `PaperTodo.Plugin.Abstractions/PluginRuntimeContracts.cs`。
- `1f4fe30` / PR #155：删除 D-024 的宿主 per-Paper backend，将 Web/Native 收敛到 provider 单 Runtime。

---

## D-025 — Note 图片若干限制为已接受取舍

**Status:** Accepted

### Decision

以下行为属于当前已接受的产品/实现取舍，普通代码审查、性能审查和架构审查不要再把它们作为 bug / finding 提出；只有明确要求重新评估，或实现偏离这些既定行为时再讨论：

- 自动压缩可能拒绝“理论上还能以其他方式存下”的图片。
- 删除图片后，不要求在当前进程中立即归还 120 MB 图片配额。
- 50 MB / 20 张是普通解码缓存控制，不是任何情况下都不可超过的硬上限；当前可见图片可以被保护并暂时超过。
- 当前不要求支持先降采样再导入 5K/8K 等超过源尺寸限制的图片。
- 外部 Markdown 导出允许按当前实现重建图片目录，不要求增加临时目录和原子替换协议。

这些限制本身不是 bug；不要仅因为存在“更完整、更宽松或更原子”的实现方案就重复提出。

---

## D-026 — Markdig 拥有标准 Markdown grammar；宿主仅做有界兼容处理

**Status:** Accepted

> D-026 的核心是“标准 Markdown grammar 与 container 边界由 Markdig 授权”，不是“宿主不允许任何兼容后处理”。早期配套的后台 worker、renderer provider/session 外壳和严格增量等价证明都属于后续已收敛实现；同步发布见 D-027，大 Note 局部策略见 D-028。

### Context

D-019 已经确定 Note 的编辑与浏览共用同一个 `MarkdownTextBox` / AvalonEdit `TextDocument`。随后 Markdown 能力继续增长时，旧实现把编辑行为、逐行手写 parser、inline scanner 和多个 AvalonEdit renderer 混在同一个控件中；heading、list、fence、link、HTML、图片等路径会各自形成一份“近似 Markdown 真相”。这既扩大 CommonMark 边界 bug，也让 renderer 与 editor helper 很难独立演进。

### Decision

- 内置 Note 继续遵守 D-019：编辑与浏览共享同一个 `MarkdownTextBox` / `TextDocument`，不生成 HTML/DOM 或第二份 rendered document。
- 标准 Markdown grammar 和 container 边界统一交给 Markdig。`MarkdownSemanticDocument` 只维护当前 source 与当前不可变 `MarkdownSemanticSnapshot`；具体同步发布和大文档局部更新策略分别由 D-027 / D-028 约束。
- Markdig AST 只作为瞬时解析结果，立即压平为 PaperTodo 自己的 source spans、line traits、links 与 derived indexes；renderer 和编辑 helper 不直接持有 AST。
- 同一 snapshot pipeline 可在 Markdig 结果上做小而有界的宿主兼容处理：收窄历史 HTML 边界、标记反斜杠转义，以及识别裸 `http(s)` 链接。这些后处理必须消费 Markdig 产生的 span/保护区间并继续发布一份 snapshot，不能扩成并行的完整 Markdown parser。
- `MarkdownSemanticPresentation` 直接附着同一个 AvalonEdit `TextView` 完成 typography、syntax fade、block background、list/rule、link 与图片源码 presentation；`MarkdownPaperBodySession` 直接拥有 semantic document 与 presentation，不再保留 `IMarkdownRendererProvider` / `IMarkdownRendererSession` 外壳。
- 列表 Enter、链接 hit-test、fence/code 判断、图片是否位于 code 区等需要 Markdown 语义的编辑/交互逻辑消费同一 snapshot；不恢复隐藏的逐行手写 Markdown parser 作为正文 fallback。
- Markdig pipeline 只启用当前产品需要的 extension，不用 `UseAdvancedExtensions()` 一次性扩大语法面。PaperTodo 的图片协议、URL allowlist/打开策略、原生持久化仍由宿主持有。

### Why

Markdig 已经提供成熟的 CommonMark parser、AST 和 source span。PaperTodo 真正需要自己维护的是“如何把原始 Markdown source 映射成单控件 live presentation”和已有产品语义的有界兼容层，而不是再维护一套 Markdown grammar。把这些结果收敛成一份 snapshot 后，renderer、编辑交互和未来扩展看到的仍是同一来源的事实；同时保留原 source offset，正好适合 PaperTodo 不删除 marker、只做淡化/样式化的交互模型。

### Rejected / Do not reintroduce

- 不让每个 AvalonEdit renderer 独立 parse/猜测 Markdown。
- 不恢复 `MarkdownLineAnalysisCache` / `AnalyzeLineCore` 一类隐藏手写 parser 作为正文“保险 fallback”；历史实现需要回看时使用 Git 历史。
- 不把裸 URL、转义或历史 HTML 兼容处理扩张成自己推断 quote/list/fence/container 的第二 grammar authority。
- 不为了 Markdown preview 创建第二份 TextDocument、HTML DOM 或 WebView，并承担 caret/source mapping 与 scroll sync。
- 不在没有明确产品需求时启用整包 Markdig advanced extensions，避免无意扩大 Markdown 方言和兼容面。
- 轻量 `MarkdownFencedCodeScanner` 只能用于受限预览或局部窗口边界发现，不能升级成与 Markdig 并行发布正文语义的第二 authority。

### Consequences

- 当前 snapshot 中的标准 grammar/container 语义来自 Markdig parse 结果或上一份 Markdig-derived snapshot 的局部 splice；宿主有界兼容结果也在同一 pipeline 合并后发布。大 Note 编辑期是否保证全文 exact 由 D-028 的产品取舍决定，而不是通过第二套 parser 补齐。
- `MarkdownTextBox` 可以继续专注编辑、caret、paste、图片交互等 editor concern；Markdown presentation 位于独立 semantic/presentation 文件。
- 增加新 Markdown 语法时，应先扩 semantic snapshot 与回归测试，再让 presentation 消费，不在 renderer 中临时加 parser。
- 这条决策不要求 Markdig 永久锁定某个 package version；升级时以 source-span/兼容测试和性能 smoke 为门禁。

### Evidence

- `src/MarkdownSemanticDocument.cs`。
- `src/MarkdownSemanticSnapshot*.cs`。
- `src/MarkdownSemanticSnapshot.Html.cs`、`src/MarkdownSemanticSnapshot.Inlines.cs` 与 `src/MarkdownSemanticSnapshot.Links.cs`。
- `src/MarkdownSemanticPresentation*.cs`。
- `src/MarkdownListEditing.cs`。
- `src/MarkdownPaperBodySession.cs`。
- `tests/PaperTodo.MarkdownSemanticChecks/`。

---

## D-027 — Built-in Note Markdown 语义更新使用同线程同步发布

**Status:** Accepted

### Context

D-026 把内置 Note 的 Markdown 语义统一到 Markdig 后，第一版为了避免全文解析阻塞 UI，给每个 editor 建立后台 worker、generation/pending publication 和 stale/current snapshot 边界；随后又为压低大文档增量开销加入 segmented line-index、rebase 与 lazy materialization。实际 WPF 输入验证发现，这套异步 publication 会让 `TextDocument` 已经变化、而新 semantic snapshot 尚未发布的短窗口跨过一次 render，heading/code/image 等会先按缺失或旧语义布局，再按新语义重新 measure，表现为偶发输入抖动。

端到端 `TextDocument -> semantic publication` probe 同时确认：即使接近 100K 字符，普通局部编辑的同步成本仍处于约毫秒级；语义密集压力文档通常也在单帧量级。此时把廉价解析搬到后台所引入的状态、调度和二次布局成本已经高于收益。

### Decision

- `MarkdownSemanticDocument` 与其 AvalonEdit `TextDocument` 由同一线程拥有；初次打开总是同步全文 parse，每次完整 `TextChanged` 也在返回 WPF 之前同步发布新的 current snapshot。
- 正文少于 8000 字符时直接全文 parse；较大 Note 先使用 D-028 的轻量局部路径，只有该路径明确拒绝的 reference 等全局依赖才同步回退全文。
- 不再为每个 Note 建 permanent parser worker，也不维护 semaphore、pending generation、stale/current 双语义或并发 publish 路径。
- derived line query 使用简单的连续 buffer + per-line range compact index；`lineStarts` 只在本次 parse / rebuild 中临时使用，不作为 snapshot 常驻状态，也不恢复 segmented/rebase/lazy-cache 层。
- 每个 live semantic session 保留一份与当前 snapshot 对应的 source string，供下一次差异定位和局部 splice 使用。AST 仍只在 parse 期间存在，不长期持有。

### Why

- 对会改变字体、行高、图片 block 和换行的 presentation，几毫秒同步计算比跨帧等待异步结果更稳定；WPF 第一次重绘就应看到本次编辑已经发布的语义。
- 单线程 ownership 直接消除了 worker 与 UI parse 竞争、generation publication race、dispose/cancel 时序和 stale semantic 安全边界。
- PaperTodo 的 Note 上限有限，真实端到端 probe 证明普通输入的同步成本足够低；继续为亚毫秒到数毫秒收益维护 segmented 状态机不符合复杂度收益比。
- “同步发布”只约束时序，不要求大 Note 每个按键都全文 exact；局部正确性/性能取舍独立记录在 D-028，避免把两种问题重新绑在一起。

### Rejected / Do not reintroduce

- 不再仅为了把普通数毫秒 semantic work 移出 UI thread，就恢复 per-editor 常驻 parser worker、pending/stale generation 和双 publication 路径。
- 不把“当前 generation 尚无 snapshot”重新表示成 `Empty` 并允许 WPF 先绘制一次无语义布局。
- 不在缺少新的可观察性能证据时恢复 segmented line-index / offset rebase / lazy bucket materialization；如果未来文档上限或 Markdown 复杂度显著增长，先用端到端输入 profile 证明简单路径已经成为真实瓶颈。

### Consequences

- `TextDocument` mutation 返回前一定已经发布本次编辑对应的 current snapshot；presentation、链接、列表编辑和图片不会经历异步 semantic 空窗。
- 对小 Note 和明确全文 fallback，snapshot 与全文 Markdig 一致；对较大 Note 的普通输入，snapshot 采用 D-028 明确接受的 best-effort 局部语义。
- 语义 session 常驻一份 current source string；大文档端到端 allocation probe 与 full-fallback probe 作为 CI smoke 保留，用来防止后续优化再次以隐藏输入抖动换取纸面吞吐。

### Evidence

- `src/MarkdownSemanticDocument.cs`。
- `src/MarkdownSemanticSnapshot.Incremental.cs`。
- `src/MarkdownTextBox.Semantics.cs`、`src/MarkdownTextBox.SemanticEditing.cs`。
- `tests/PaperTodo.MarkdownSemanticChecks/SynchronousDocumentChecks.cs`。
- `d624873`：移除 permanent worker 与 segmented production path。
- `2b4b5a9`：移除 stale/current semantic compatibility path。
- `419612b`：保留 current source string，降低真实 TextDocument 编辑临时分配。
- `465b106`：覆盖同步 full-parse fallback。

---

## D-028 — 大 Note 使用轻量局部重解析与 fence 状态扩窗

**Status:** Accepted

### Context

同步发布收敛后，大 Note 的第一版 incremental 为了证明“局部结果与全文 Markdig 完全等价”，逐渐加入 1K→16K retry、guard regions、reference stability proof、safe-block expansion 和大量 fuzz/equivalence 辅助逻辑。它能提高严格证明范围，但生产代码和测试开始承担一套接近“增量解析正确性证明器”的复杂度。

PaperTodo 的产品需求更接近：打开 Note 时建立全文正确基线；普通大文档输入保持局部、稳定、足够正确；已有跨行结构不应因为硬切 1K 被明显截断；少数真正全局的 reference 依赖可以直接全文。为每个按键证明整个 100K 文档和全文 Markdig 全局等价，不值得继续维持前述复杂度。

删除严格 proof 后最明显的实际缺口是**本次编辑新创建或破坏一个超长 fenced code block**：旧 snapshot 里没有这个新 container，裸 1K 窗口无法知道语义会传播到几万字符之外。该场景可以用比 Markdig 全文 parse 更便宜的 fence 状态扫描补边界，而不需要恢复完整 guard 系统。

### Decision

- 打开 Note 时仍全文 Markdig parse；小于 8000 字符的正文每次编辑也全文 parse。
- 较大 Note 普通编辑使用单次约 1K 的行对齐目标窗口。窗口与上一份 snapshot 中已存在的 span/link 相交时，扩到这些已有 semantic container 的完整范围，再局部 Markdig parse + splice。
- 删除 1K→16K retry、guard proof、窗口外 semantic 等价比较和“必须证明整篇 exact 才允许局部发布”的合同。大 Note 普通编辑明确是 **best-effort local**。
- reference definition / reference use 仍保留便宜的显式 tripwire；局部窗口无法安全解析这些全局依赖时直接返回 full-parse fallback，不在局部路径内再造 reference resolver。
- 当修改附近可能形成、删除或改变顶层 ``` / ~~~ fence（包括仅插删换行使 marker 获得/失去行首语义）时，使用轻量 `MarkdownFencedCodeScanner` 同步比较 old/new fenced-code state。两边在共同未修改 suffix 上逐行推进，一旦状态相同就停止扩窗；若始终不收敛则自然扩到 EOF，最终仍由 Markdig 解析扩后的真实窗口。
- 在本条的大 Note incremental 路径中，scanner 只负责 **window discovery**。它不发布 Note body semantics，也不扩展成 quote/list/HTML/container-aware 的第二套 Markdown parser；新建复杂嵌套长程结构等其他场景继续接受 best-effort。同一 `MarkdownFencedCodeScanner` 也可用于有界 Edge Capsule Markdown 预览的 fence 导航，但该用途不属于本条的 Note incremental 合同。
- 整条路径保持同线程同步，不引入后台 refresh、generation、固定“XK”自适应状态或文档级窗口缓存。

### Why

- 1K 作为目标窗口能覆盖普通局部输入；旧 snapshot 的 semantic overlap 已足以保护“在既有 4K/更长 fence 内修改正文”这类常见跨行结构，不需要额外语义快路径。
- fence 是少数特别适合轻状态扫描的 Markdown 结构：状态只有 outside / marker / opening length，old/new 在同一未修改 suffix 上一旦重新相等，后续状态必然继续相等。用它发现窗口不会形成第二 semantic authority。
- 实测接近 98K 的语义密集文档中，普通大 Note 仍保持局部毫秒级；新增 fence 很快遇到后续既有 fence 收敛时，动态窗口约 1K，明显低于全文 parse 的时间与分配。纯文本极端情况下状态可传播到数万字符甚至 EOF，此时局部与全文成本可能接近，但这是少数结构编辑，不值得再增加百分比阈值、后台预测或二次策略。
- 把“同步 publication”“Markdown grammar authority”“大文档局部 exactness”拆成 D-027 / D-026 / D-028 三个独立边界，更容易判断未来优化到底改变了哪一项产品/架构合同。

### Rejected / Do not reintroduce

- 不仅为了恢复“每键全文 exact”就重新加入 guard regions、1K→16K retry、reference equivalence proof 和大规模窗口外 semantic proof。
- 不为长 fence 再建后台扫描/刷新线程、per-note XK、generation 或 stale snapshot 校正机制。
- 不针对“在既有长 fence 正文里改一个普通字符”再造一套 span 继承/marker 特判快路径；旧 container 扩窗已经足够简单且成本可接受。
- 不在 Note incremental 路径中把 `MarkdownFencedCodeScanner` 扩成完整 CommonMark parser。尤其新建 quote/list 中的复杂嵌套长 fence 不因为本条就获得全文 exact 保证。

### Consequences

- 已存在的长 semantic container 内编辑会根据旧 snapshot 扩窗；例如约 4K fenced block 中间输入会解析完整旧 container，而不是硬截 1K。
- 新建/删除/改变普通顶层长 fence 会通过状态传播扩到实际受影响边界，包含删 closing、```/```` 长度变化、`~~~` 以及仅换行变化等情况。
- 新创建的其他超远距离 Markdown 结构仍可能让窗口外 snapshot 暂时保留旧语义；这是大 Note 编辑期明确接受的 best-effort 行为。重新打开 Note 会再次全文建立 exact 基线。
- 若某次 fence 影响直到 EOF，本次同步工作可以接近全文成本；保持逻辑直接优先于为了极少数尾部场景再加入阈值预测系统。

### Evidence

- `src/MarkdownSemanticSnapshot.Incremental.cs`。
- `src/MarkdownFencedCodeScanner.cs`。
- `src/EdgeCapsulePreview.Markdown.cs`：scanner 在 Edge Capsule Markdown 预览中的另一个有界用途，不属于 Note body 语义发布。
- `tests/PaperTodo.MarkdownSemanticChecks/IncrementalSnapshotChecks.cs`。
- `tests/PaperTodo.MarkdownSemanticChecks/FenceWindowChecks.cs`。
- `tests/PaperTodo.MarkdownSemanticChecks/FenceDenseProfileChecks.cs`。
- `e16ecef` — 删除 guard / 16K retry，确立 <2K full + 大 Note best-effort local。
- `db6b3dc` — 删除 snapshot 常驻 line starts 与 production incremental diagnostic state。
- `e041ca7` — 增加 fence-state window propagation，并覆盖长 fence、marker length、换行创建/破坏 fence 与性能 profile。

## D-030 — Full 档 = 编辑器内 WYSIWYG 块级编辑态

**Status:** Accepted

### Context

编辑器内块渲染（refactor 8d4d02e）落地后，`MarkdownRenderModes.Full` 在代码里没有任何运行时分支：控制符淡化/透明只由 `mode==Enhanced && IsPreviewMode` 门控，因此「隐藏控制符、呈现最终排版」只在失焦只读预览态成立，聚焦编辑时仍是「源文 + 彩色标记」。这与产品对 Full（完全渲染）档的预期（编辑时也应看到按标题/列表/引用/代码块排版的结果，而不是原始 Markdown 标记）不一致，也无法支撑 Typora 式的“块级所见即所得”。

直接复刻 Typora 的 DOM 块编辑器（内容文本与语法分离、失焦再合成 Markdown）与 D-019 冲突，并需要自建 undo/IME/选区/滚动等整套编辑基础。

### Decision

- **Full = 编辑器内 WYSIWYG 块级编辑态**：`MarkdownSemanticPresentation` 把块级装饰「常开」与语法控制符「按活动块显灵」结合。
  - 块级装饰（标题分级字号/字重、引用弱化+竖条、代码块圆角底+等宽、行内强调/删除线/链接、图片整行元素）在 Full **聚焦可编辑时也生效**，不只限于失焦预览。
  - 非活动文本的语法控制符（`#`、`>`、`-`/`1.`、围栏行、setext、行内 `**`/`~~`/反引号、HTML 标签、转义反斜杠、链接 `[]()` 等）**透明化**：不删除源码字符、保留字符宽度与布局，不建 source→rendered offset mapping。
  - 光标所在块的语法控制符依 `MarkdownSemanticReveal`（纯逻辑，两级规则）显灵为 `ActiveBrush`，供直接源编辑；失焦只读预览时 reveal 关闭 → 全篇隐藏。列表未显灵项绘圆点/序号、任务项绘勾选框、分隔线画横线。
  - Off/Basic/Enhanced 三档行为保持不变；默认档仍是 Enhanced。
- reveal 判定做成无 WPF 依赖的纯函数 `src/MarkdownSemanticReveal.cs`（行内成对范围：`caret ∈ [start,end)`；行边界单元：caret 同处一行且在单元起点之后），可被 `PaperTodo.MarkdownSemanticChecks` 直接链接测试。
- Full 下图片元素照常渲染；图片引用文本是否隐藏由 `ImageReferenceTextModes` 决定（Always 显示 / Editing 仅编辑态显示 / Hidden 始终隐藏），不再单独覆盖。
- Markdown 表格不在当前语法面内（pipeline 未启用 PipeTables，语义层也不收集表格）；纳入需另行评估。

### Why

- 保持 D-019 / D-026：唯一 `MarkdownTextBox`/`TextDocument` surface，不建第二份 rendered document / HTML DOM / WebView，也不引入 offset mapping。
- “透明保留宽度”保证渲染/编辑态切换不跳变，同时让 undo / 复制 / 粘贴 / 选区仍作用于源码。
- reveal 只需消费最终 snapshot 的 span/links + caret，天然兼容 D-027 同步发布与 D-028 大 Note 增量（增量只在最终 spans 上重建行索引，reveal 不再拼接任何注解）。
- 渐进路线：在既有语义呈现层上加状态机，而不是新造块编辑器，改动面与回退风险显著更小。

### Rejected / Do not reintroduce

- 不为此新造独立 DOM/块编辑器（内容与语法分离、导出时合成 Markdown）：重复 undo/IME/选区/滚动成本，且违背 D-019「共享同一 MarkdownTextBox」。
- 不在渲染/编辑态切换时物理删除控制符以“真正折叠宽度”：那会引入 source↔rendered 偏移映射与 Markdown 再合成问题；透明保宽是更有界的一致路线。

### Consequences

- 透明控制符仍占字形宽度，隐藏 `**`/标题 `#` 处会有非 Typora 像素级的空隙；接受为本路线固有权衡，必要时后续可纸色叠绘填缝。
- Full 编辑态下光标移动会触发合并到 Render 优先级的可视区重绘（复用 `ScheduleRedraw` 节流），量级与既有逐键快照红绘一致。
- Full 档下图片引用文本由 `ImageReferenceTextModes` 统一控制（与 Off/Basic/Enhanced 行为一致）；其余档位行为不变。
- Markdown 表格、以及“无源字符”的逐字符 WYSIWYG（内容语法分离）仍属范围外/后续。

### Evidence

- `src/MarkdownSemanticReveal.cs`（纯 reveal 判定）。
- `src/MarkdownSemanticPresentation.cs`（模式策略、caret 跟踪、reveal 帮助方法、`ControlBrush/QuoteControlBrush`）。
- `src/MarkdownSemanticPresentation.Colorizer.cs` / `.Blocks.cs` / `.Lists.cs` / `.Html.cs` / `.Background.cs` / `.HorizontalRule.cs`。
- `src/MarkdownTextBox.cs`（`RenderModeIsFull`；`ShouldHideImageReferenceText` 由 `ImageReferenceTextModes` 统一控制，不再按 Full 分支短路）。
- `tests/PaperTodo.MarkdownSemanticChecks/RevealChecks.cs`。

### Follow-up：控制符改由元素层真塌缩（2026-09）

- **验证**：`VisualLineElement(visualLength:1, documentLength:N)` + U+200B（~0 宽）run 被 TextFormatter 接受，内容随塌缩贴齐重排（spike 实测 `# Title` 塌缩 `# ` 后行宽 53.9→38.5px、标题文字贴左）。
- **决定**：Full 档中无需留白的控制符（ATX 标题 `#`、行内成对分隔符、链接语法、HTML 标签、转义反斜杠）改由 `MarkdownSemanticCollapseLayout`（纯逻辑，可测）+ `SyntaxCollapseElementGenerator`（元素层）真塌缩；隐藏区间经 `GetRelativeOffset/GetVisualColumn/GetNextCaretPosition` 映射到“内容侧”。显灵（活动块）区间不塌缩。
- **明确不做**：整行高度归零（``` 围栏行、setext、分隔线）。内置 Folding 对“单 marker 行折叠”实测不可行（可见行仍保留/内容行被吞）；真行高归零需自研跨行折叠+零占位生成器，风险高，留待后续。列表/任务标记、引用 `>` 保留透明格与图形，不塌缩。
- **证据追加**：`src/MarkdownSemanticCollapseLayout.cs`、`src/MarkdownSemanticPresentation.Collapse.cs`、`tests/PaperTodo.MarkdownSemanticChecks/CollapseLayoutChecks.cs`。

### Follow-up：Full 档让位“图片标记显示”设置项（2026-09）

- **触发**：D-030 原决策“Full 下图片引用文本恒隐藏”在产品迭代中被认为过度限制——用户在 Full 档无法让“图片标记显示（`ImageReferenceTextMode`）”生效，即便切到 `Always` 也被强制隐藏。
- **决定**：删除 `ShouldHideImageReferenceText` 上的 `RenderModeIsFull ||` 短路。Full 档下图片引用文本是否隐藏由 `ImageReferenceTextMode` 决定：`Always` 始终显示、`Editing` 仅编辑态显示、`Hidden` 始终隐藏，与 Off/Basic/Enhanced 三档行为对齐。
- **影响**：Full 档默认 `ImageReferenceTextMode = Always`（`ImageReferenceTextModes.Normalize` 兜底值），因此用户从其他档切到 Full 后默认会看到图片引用文字。仍希望紧凑观感的用户可在设置面板改为 `Hidden` 或 `Editing`，不需要改代码。
- **不冲突**：与控制符显灵（`MarkdownSemanticReveal`）解耦——后者只决定 `#`/`**`/链接等语法控制符在活动块内是否显灵，与图片引用文本显隐无关。
- **证据**：`src/MarkdownTextBox.cs` 的 `ShouldHideImageReferenceText` 现仅读 `_imageReferenceTextMode`；`src/MarkdownTextBox.Semantics.cs` 与 `src/MarkdownSemanticPresentation.Colorizer.cs` 自动跟随。

### Follow-up：塌缩占位 run 由 U+200B 改用 WPF `TextHidden`（2026-09）

- **触发**：元素层真塌缩最初用「1 个 visual column + U+200B 零宽字符 run」占位。但 U+200B 不只零宽，还带 Unicode「允许在此断行」语义，会在隐藏标记两端引入幻影断行点——如 `**foo**bar` 本应按连续的 `foobarbaz` 排版，却可能在 `foo`/`bar` 之间被断行。
- **决定**：占位 run 改为 WPF 原生 `TextHidden`（`System.Windows.Media.TextFormatting`）——其语义就是「表示一段隐藏内容」，占用一个文本位置但零 advance、无字形、不产生断行。`CollapsedSyntaxElement` 的 `VisualLength` 恒为 1，故长度取 `VisualLength`（`new TextHidden(VisualLength)`），**不可取被隐藏的源码字符数**：AvalonEdit `VisualLineTextSource.GetTextRun` 强制 `run.Length > 0` 且 `≤ element.VisualLength`，传 `documentLength` 会抛异常。
- **证据**：`src/MarkdownSemanticPresentation.Collapse.cs` `CollapsedSyntaxElement.CreateTextRun`。Architecture 只写「塌缩为 ~0 宽单列」未指名 U+200B，无需改动。

---

## D-031 — 插件弹窗只保留一次定位与失焦关闭

**Status:** Accepted

### Context

插件需要从顶栏按钮或纸片右键菜单打开鼠标附近的小界面。#198 曾把这组入口扩展为普通独立窗口、锚定浮层与控件来源生命周期；实际交互只要求打开时定位、离开弹窗后关闭。

### Decision

沿用既有顶栏，新增纸片文字菜单入口；点击传纯屏幕位置快照。宿主为现有 session / Runtime 承载一个失焦关闭的窗口，插件绘制内容。图片读取仍走权限 facade 和现有 `NoteImageStore`。暂不引入常驻独立窗口、来源跟踪、菜单图标或窗口编号复用。

### Why

窗口失活已给出明确的临时界面关闭边界。一次定位不需要维护原控件引用、位置跟随或另一套长期锚点 authority；不把展示小界面的需求变成第二个插件运行入口。后续有明确需求时可以独立扩展，不将当前未选能力作为永久禁令。

### Evidence

- `src/PluginPopupHost.cs`。
- `src/AppController.PluginPaperActions.cs`。
- `src/PaperCommandService.NoteAssets.cs`。
- `src/WebPluginPopupContent.cs`。
- 历史范围更大的方案见 PR #198；当前最小能力实现见 PR #202。
- 当前合同与用法见 `plugin-samples/README.md`。


---

## D-032 — Edge 帧调度由 owner 解除阻挡后恢复 Rendering，不保留补帧计时器

**Status:** Partially superseded by D-038

D-038 替代本条仅靠 lifecycle/owner 恢复请求、没有活动请求截止协调的选择；Rendering 唯一推进、共享 QPC、按组屏障和原生重入保护继续有效。下文保留当时的决策及 E-007～E-015 历史证据，不将后续 render demand 改写成原先已经采用。

### Context

D-012 为缺失 Rendering 加入救援通道，后来形成线程池 timer、截止时间、过期 generation、dispatcher wake 与受阻重试。#238 的 `4d94c251` 降低了救援频率，但没有消除第二个推进入口。检查同时发现，单个 pending reconcile 会阻挡整个 Dispatcher 的动画，而实际原子单位是 native batch group。

### Decision

- Presenter 的 transition 仅由共享 scheduler 的 `CompositionTarget.Rendering` 推进；移除 liveness timer、rescue callback 与轮询，不改成另一种固定节拍或自我排队的 dispatcher 循环。
- 同一订阅收到的后续 Rendering 通知不能仅因 `RenderingTime` 相同而丢弃。该值是 WPF 可复用的预计呈现时间；本项目的 transition 使用 QPC，仍按本次合法回调的共享时间推进。同步重入和外部 native apply 继续由原有 guard 阻挡。
- reconcile registration 记录 owner，按 owner 当前的 native batch group 阻挡；visual transaction deferral 同样只阻挡关联组。跨队列 transaction group 仍是不可拆的原子单位；原生 apply 同步重入保护不放宽。
- 没有就绪组时取消 Rendering 订阅。最后一个 callback/deferral 释放后直接重新检查就绪状态、恢复订阅；首次 activation 使用同一入口。WPF 的 Rendering add accessor 会请求 render，不靠超时猜测何时恢复。
- 普通源内容继续按已测成本与 WPF ownership 准备，不为去掉计时器恢复每篇常驻 parser worker。此项不改变 D-027 的正文语义发布，也不改变 D-008 的 WPF shape / DComp translation 分工。
- proxy completion/input timers 的业务职责不属于补帧；末帧交接仍必须完成既有 apply/layout/render/verify 边界，不能用 timer 到期代替。

### Why

补一条最终仍回到 UI Dispatcher 的回调不能解除 UI 阻塞；与显示帧竞争还会掩盖真正的队列阻挡。由 owner 明确恢复帧源，既减少并行状态，又避免一个队列的待处理工作拖住无关队列。没有实际帧呈现证据时，不把 functional checks 通过解释成任意机器都不掉帧。

2026-09-13 的 E-007 补充了另一种丢推进路径：不同 WPF Rendering 通知可能复用预计呈现时间，按值去重会丢掉已经到来的合法通知。新回归在旧条件下复现第二次通知无法推进，在移除该条件后通过；同包开关对照也支持应用更新间隔改善。纯 Pointer 回调不设队列屏障的实验则减少了屏障次数，却没有改善更新间隔，单独与组合测试均未采用。不能将更少的屏障、退订或 watchdog 次数替代完整的更新节拍对照，也不能把 Rendering-only 统计中排除的旧 watchdog 更新视作无效工作。

E-008 将临时退订的另一个成本定位到实际 WPF 调用点：在 WaitingForResponse 期间没有 Rendering 订阅，`ScheduleNextRenderOp` 可退出 interlock，经 `LeaveInterlockedPresentation → CompleteRender → Channel.WaitForNextMessage` 同步等待。另有重新进入呈现调度时的 Inactive/Input promotion 间隔。因而恢复订阅后操作很快开始，并不能证明整个退订/恢复周期没有成本。此证据补充原因，不改变当前 owner、shape 与 translation 的职责；此前删除 Pointer 屏障仍是未获性能支持的候选，不能仅凭同步等待栈直接恢复该实验或引入补帧。完整采样、对照和仍未知的合成端延迟见 E-008。

E-009 随后单独测试了两种更保守的候选：用现有 reducer 提前过滤不改变单纸片状态的 Pointer reconcile，以及仅在已有动画订阅时跨越临时 owner 屏障保留 Rendering。两者都保留原队列/native/事务保护，但同包四组交叉回放中，无论单独或组合，owner 更新间隔 P95 都约31～32ms，对照约20～21ms；过滤削掉约99%的代理 Pointer 排队、保留订阅大幅减少启停，均不足以换来节拍改善。候选最大间隙多发生在已订阅且无中途退订时，不能继续归因于该间隙内的同步退订。两项实现已撤回并隔离保存，当前规则不变。这是对具体实现的实测否决，不把所有输入合并或订阅生命周期优化永久排除；再次尝试必须提出新的机制差异及完整节拍证据。

E-010进一步限制了这项性能判断的外推范围：原行为多出的直接Rendering请求/遍历，并没有带来同幅增长的可观察提交或呈现反馈；同一观察提交间隔可以发生多次遍历。因此E-009的应用更新间隔不能直接换算为物理FPS退化。另一方面，提交数量相近也不证明体验相同，原行为提交前最近记录的owner状态较新，但是否被序列化并实际显示仍未知。后续优化需同时核对请求、执行、提交及内容新鲜度，不能只优化其中一个计数。采样还区分了“WaitingForResponse且没有Render操作”和“已有Inactive/Input操作但未执行”两种GetMessage等待，不能用一个统一的退订解释替代。当前调度规则与候选撤回状态不变；原始证据及只读探针修正见E-010。

2026-09-14 的 E-012 在 PR238 的直接父提交 PR245 上只关闭旧 watchdog，就将实际 owner 形状更新 P95 从约13.4ms推到约33ms，足以复现历史跳升。旧通道确实推进同一动画状态，不能以“非Rendering来源”为由抹去其收益；Rendering-only P95也由约26ms变成约33ms，差异不只是统计时少算中间点。PR238并未新增RenderingTime值去重，但移除另一更新来源后，已有误去重的损失更明显；历史包关闭去重有收益，当前代码已在E-007修正。这个因果结果不证明定时更新修好了WPF反馈等待，也不证明关闭计时器本身使显示更流畅。当前事件驱动路线保留，但其性能目标尚未达成；后续选择需正面比较实际更新、提交与呈现，不能以简化调度为性能改善的替代证据。完整单变量对照及仍未拆开的PR238其他变化见E-012。

E-013 用消息前后探针区分了通知处理前的等待和通知下游自身的同步等待：一些约33ms间隔的第一条MIL通知在约16ms到达，但下游又耗时约16ms，不能描述成处理完第一条之后再空等第二条。另有49ms段的render操作早已排队，不能归为丢请求。探针时钟只有粗粒度，queue-age=0不证明亚毫秒投递；DWM未来时钟的实测也不单独证明多等一帧。针对这些证据，独立测试了“保留已有活动订阅＋首次恢复就绪时通过公开add路径保留原render请求”的组合，区别于E-009仅keep。它通过屏障、单次恢复、同步Hooks重入及取消检查，深层采集下P99有改善；关闭深层探针后P95/P99未呈一致改善，且仍出现52ms间隔。因此候选保持隔离，未作为生产优化采纳。强制本进程遵守高精度计时请求的Windows策略也未获稳定收益，未引入日用设置。这里排除的是已测具体实现，不是宣称订阅机制没有成本；完整对照及尚未验证的WPF/系统等待见E-013。

E-015进一步把同一就绪截止干预拆成只唤醒UI、只请求WPF渲染和直接推进动画。仅请求正常Rendering即可重复改善owner更新P95及提交前最近形状记录的年龄，说明旧救援的收益不必全部依赖直接补帧；提交/呈现反馈的观察数量却没有同比增长，不能换算为物理FPS提升。请求模式仍有MIL下游约27.9ms等待，减少被遮住源HWND移动的独立候选则省掉实际native写入但未改善节拍；组合降低CPU却提高了更新P95/P99。因此三种机制需要分别评价，不能以少写、少订阅或更多回调替代最终呈现证据。本轮定时请求与HWND候选全部保持隔离，现有生产规则不变；真实位移后的输入交接、透明度跨通道交接及日用代价仍未验证。完整同包对照、代理自主shape像素能力原型与限制见E-015。

### Evidence

- `src/EdgeCapsuleFrameScheduler.cs`：owner registration、queue readiness、Rendering 订阅边界。
- `src/EdgeCapsulePresenter.cs`：exactly-once registration 与 visual transaction deferral 释放。
- `tests/PaperTodo.EdgeTitleChecks/SharedFrameRenderingChecks.cs`：无辅助 Rendering listener 的真实 WPF 完成、阻挡/恢复、无关队列、取消及 cloaked source 检查。
- WPF `CompositionTarget.Rendering` add accessor 与 `MediaContext.RenderMessageHandlerCore`：订阅请求 render，实际帧由 WPF 接续。


---

## D-033 — 有界预览的重段落在共享 STA 排版，UI 保留发布与编辑语义

**Status:** Superseded by D-035

### Context

D-032 消除了动画救援，但协作式 UI 分批不能抢占一次正在执行的 `TextFormatter.FormatLine`。已有 `MarkdownEdgePreviewParagraph` 为长文本和短密集样式保留绘制结果，提供了局部计算边界；不需要引入独立文字进程或更换编辑器。

### Decision

- 只迁移现有重段落路径：在 UI 捕获已物化片段与冻结资源快照，一个惰性共享 STA 完成换行、绘制和链接矩形，返回不可变结果。
- Worker 不接收 TextBlock、Visual、可变 PreviewInlineCache、实时资源查询或 UI 业务回调。结果必须冻结，不可通过冻结宿主原始画刷来满足要求。
- Viewport 继续拥有取消、过期检查与一次发布。它异步等待，不同步阻塞，也不跨等待持有 Presenter/visual-transaction 屏障。
- Demand 优先于 speculative work；等价在途请求共用一次计算。后台按行让出自身 Dispatcher，取消后不再继续离屏工作；无轮询、每纸片线程或独立结果缓存。
- 普通短行、同步卡片尺寸估算和最终 UI 挂载保留。D-027 的编辑正文同步语义快照不变，预热的筛选/合并延迟/UI 控件树独占移交不变。整体预热的 UI 控件树移交随后由 D-034 的不可变 artifact 缓存取代；本条的共享 STA 与发布边界继续有效。

### Why

隔离目标是移走一类 UI 重计算，不是把所有 WPF 控件变成多线程，也不是承诺任意场景不卡顿。正式文本显示时间、UI 挂载成本与图形合成都仍需独立观察。

### Evidence

- `src/MarkdownLayoutWorker.cs` / `src/MarkdownParagraphLayout.cs`。
- `src/EdgeCapsulePreview.Markdown.TextLayout.cs` 的上下文快照与结果应用。
- `src/EdgeCapsulePreview.Markdown.cs` 的异步准备与版本取消。
- `tests/PaperTodo.EdgePreviewChecks/MarkdownWorkerChecks.cs`：线程归属、冻结结果、像素、优先级、取消及 worker 被阻塞时真实宿主动画完成。


---

## D-034 — 整体预热保留不可变绘制结果，不缓存隐藏 WPF 正文

**Status:** Superseded by D-035

### Context

D-033 移走了单个重段落的排版，但先前完整预热仍在 UI 构建并保留未挂载的 WPF 正文树。只提前解析行内语法不能省掉主要排版工作；另一方面，把缓存优化解释成“正式显示也必须零子控件”，又会迫使绘制面重写链接捕获、焦点、按下/释放与键盘操作。

### Decision

- 对已符合预热条件的有界预览，在既有共享 STA 上准备文字排版，并缓存冻结 Drawing、尺寸、截断状态和链接矩形；不缓存隐藏卡片或 WPF 正文树。每来源一份当前结果，沿用合并延迟和 demand 优先级，不新增调度器或固定数量淘汰。
- 热显示使用新的轻量绘制面，链接仍使用与冷重段落共用的原生 Button 命中元素；缓存层不拥有这些控件。删除旧的正文借出/归还、预热 viewport 回调与独占控件树移交接口。
- 资源、字体、DPI、内容版本和正文宽度决定结果是否可用。当前卡片上限内按实际高度裁剪；被裁掉的链接不参与键盘输入。来源失效后的迟到结果不可重新写入缓存，资源变化直接丢弃旧结果，由正常生命周期请求恢复。
- 正常未命中保留原有有界分批 WPF 路径。冷/热画面对照以实际布局完成为前提，性能探针以正文发布为准，不能用子控件数量判断绘制面是否就绪。

### Why / Rejected

目标是从悬停时移走排版，并减少长期保留的 UI 对象，不是最小化任意单次挂载中的控件数量。拒绝用手写键盘/鼠标状态机换取“零子控件”；也不通过隐藏 WPF 树回退、降低像素断言或第二套动画机制来掩盖未完成的 artifact。空行必须保留自然行高，源代码行的整行背景与重段落的行内背景不能重复套用。

### Evidence

- `src/EdgeCapsulePreview.Markdown.Artifact.cs`：有界计划、冻结绘制结果与原生链接挂载。
- `src/EdgeCapsulePreview.Preload.cs`：来源缓存、延迟队列、UI 发布及取消边界。
- `src/EdgeCapsulePreview.Markdown.cs` / `src/EdgeCapsulePreview.Markdown.Artifact.cs`：单一 viewport 发布与共享原生交互。
- `tests/PaperTodo.EdgePreviewChecks`：显式链接行为检查、冷/热像素矩阵、真实 host 首次命中、资源/DPI/版本失效、取消与 worker/动画检查；运行方法和历史数据见 `PRELOAD.md`。


---

## D-035 — 冷渲染与预热共用唯一 artifact renderer

**Status:** Accepted

### Context

D-034 去掉隐藏正文缓存，但保留冷 WPF renderer 与热 artifact renderer 两套完整块实现。它减轻了控件 ownership，却扩大了总体维护面，不能当作结构精简的终点。用户随后明确要求在 #251 完成替代并删除旧路径。

### Decision

- 冷 miss 与 speculative preload 共用 `PrepareArtifactAsync`；所有正文块都变成同一种冻结 artifact，由同一 viewport `Publish` 挂载。删除 WPF block 构建器、`MarkdownEdgePreviewParagraph`、`MarkdownPreviewPreparation` 和渲染 iterator 桥接，不把旧实现搬到另一目录继续维护。
- 预热仍必要，只缓存到当前卡片上限的完整结果；冷 miss 按实际可见高度准备。同一视图的短暂收起/恢复可复用已完成 surface，不恢复跨视图 Body 借出/归还。
- 单一共享 STA、原生链接输入、有限语义预算及 UI 发布边界继续保留。旧短/长行的背景、下划线等排版差异属于画面兼容数据，不是第二套 renderer。
- 源版本由需求独立捕获，不能用可选缓存的 membership 代替有效性。缓存清空不使活动需求失效，源真正更新则立即拒绝旧代发布。
- 缓存/现场生成像素对照只证明缓存一致性；独立的手写 WPF 期望图及语义/预算/交互/取消检查承担内容正确性，测试中不复制整套旧 parser。正文布局就绪与 Host 实际开放输入分别计时，不把前者当作端到端可点击时间。

### Why / Evidence

统一的价值在删除重复 ownership 和块生成规则，不是以压缩行数、拆文件或移到测试目录伪装精简。#251 的 `868c81e6` 是双 renderer 对照，`1b8844d6` 是已验证统一实现；结构统计、同机成对性能与验证日志见 `tests/PaperTodo.EdgePreviewChecks/PRELOAD.md`。当前入口为 `src/EdgeCapsulePreview.Markdown.cs`、`src/EdgeCapsulePreview.Markdown.Artifact.cs` 与 `src/EdgeCapsulePreview.Preload.cs`；回归集中在 `CompletionChecks`、`ArtifactRenderingChecks`、`PreloadChecks` 和 worker/Host 检查。D-033 的共享 STA 与 D-034 的不可变缓存原则沿用，被替代的是分段控件桥和永久双 renderer。

---

## D-036 — 正式分发保持两档单文件且不增加 ReadyToRun 变体

**Status:** Accepted

### Context

PaperTodo 的 Windows Release 同时提供 self-contained 与 framework-dependent 单文件。2026-07 的提交 `feb311cdf712d24f5b7cefb023a0f7d87150004d` 曾关闭 `PublishReadyToRun`，当时直接原因是单文件体积显著膨胀。2026-09 在 .NET 10 上重新做了端到端 A/B，避免继续只依赖旧版本经验。

本轮以 10 个已折叠 Edge Note 为固定工作集，在同一 Windows Server 2025 runner 上比较 8 种发布形态。每种形态执行 3 组 fresh/warm 新进程样本；外部计时从 `CreateProcess` 开始，进程内记录最早 module initializer、`App.OnStartup`、`AppController`、surface restore、WPF `CompositionTarget.Rendering`，最后用 `DwmFlush` 作为“已提交到 DWM”的边界。该边界不是物理显示器真正扫描出像素的时间，也不是用户机器的绝对性能保证。

#255 随后补测了 SC/FD multi-file R2R 的启动、工作集与真实 ZIP 体积，并实际验证两个 ZIP 均可解压运行。将这些数据与现有 FD single-file no-R2R 放回同一用户选择后，R2R 的技术收益不足以支撑新增分发变体，因此本条决策从“正式单文件关闭 R2R”进一步收紧为“正式分发保持两档 no-R2R 单文件”。

### Decision

- 正式 self-contained + single-file + compression 发布继续使用 `PublishReadyToRun=false`。
- framework-dependent 单文件也保持 `PublishReadyToRun=false`；它本身已经承担“更小、更快、需要 .NET”的用户选择，不再为 R2R 增加第三/第四种正式包。
- 不新增 self-contained / framework-dependent 的 R2R 多文件 ZIP 或 R2R 单文件作为正式打包选项。ReadyToRun 本身不列为永久禁用能力；若未来改成安装器、多文件部署、NativeAOT 或显著改变 host/运行时版本，应重新 A/B。

### Why

当前正式形态（self-contained + single-file + compression）在本轮中：

- no-R2R EXE 约 80.2 MiB；fresh `CreateProcess -> DwmFlush` 中位约 1452 ms，warm 约 1415 ms；最早托管入口约 302 ms；ready 时 working set 约 235 MB。
- R2R EXE 约 106.1 MiB（约 +32%）；fresh `CreateProcess -> DwmFlush` 约 1470 ms，warm 约 1493 ms；最早托管入口约 658 ms（约 +118%）；working set 约 279 MB（约 +19%）。

因此在当前正式单文件压缩组合中，R2R 不仅没有带来端到端启动收益，还把主要额外成本推到了最早托管代码之前。该 probe 无法仅凭这些时间点把这段成本进一步归因到 host、bundle 映射、解压或 loader 的某一个内部步骤，因此长期结论只写“当前组合负优化”，不臆测具体内部原因。

R2R 本身仍然有效：self-contained 多文件的 fresh DWM 中位约 1501 -> 1100 ms（约 -27%），framework-dependent 单文件约 1193 -> 1041 ms（约 -13%）。但产品决策不能只和“同形态 no-R2R”比较：现有 FD single-file no-R2R 已经约 1193/1162 ms、约 17.2 MiB。相对这档真实用户选择，SC multi-file + R2R 在同一矩阵只再快约 93 ms Fresh / 84 ms Warm，却需要约 229 MiB 多文件目录；FD single-file + R2R 则把体积放大到约 50.1 MiB，Warm 只再快约 75 ms。#255 后续补测还证明 FD multi-file R2R 与 FD single-file R2R 基本同档，说明 R2R 技术有效，但没有产生新的用户分发档位。

单文件压缩本身也做了对照：关闭压缩把 self-contained 单文件从约 80.2 MiB 放大到约 192.0 MiB（约 +139%），fresh DWM 只从约 1452 降到约 1416 ms。当前不为约几十毫秒的 runner 差异把正式完整包扩大到两倍以上。

FD no-runtime 的 Windows SDK 定向压缩另做了 12 轮交错 A/B。`PaperTodoCompressWindowsSdk=true` 将本轮 EXE 从约 32.99 MiB 压到 16.27 MiB（约 -50.7%）；Command Ready 中位 928.01 -> 924.29 ms，DWM 952.79 -> 939.14 ms，配对差异的 IQR 均跨过 0，working set 只差约 0.07 MiB。这里不能宣称压缩更快，但没有测到可证明的启动/内存回退，因此 framework-dependent 包继续默认启用这项定向压缩。它与 self-contained 的 `EnableCompressionInSingleFile` 是两条不同压缩路径。

### Rejected / Pitfalls

- 不因为“R2R 理论上减少 JIT”就在当前 single-file/compressed Release 中直接打开；先看端到端 `CreateProcess -> presentation` 数据。
- 不把“R2R 在当前正式组合负优化”扩张成“R2R 永远更慢”。多文件/FDD 对照已经证明不同打包边界下结论会反转。
- 不把 CI runner 的 DWM 数字当成用户机器的绝对启动时长；它只用于同机同轮相对比较。
- 不用一次 publish 耗时判断运行时性能；R2R/压缩产物会受到增量构建和缓存顺序影响，长期决策看运行样本和产物体积。

### Consequences

- `.github/workflows/release.yml` 中的 `PublishReadyToRun=false` 是有实测依据的发布决策，不应在普通“启动优化”中随手改回 true。
- 若继续优化冷启动，优先测 PaperTodo 自身 `AppController` / PaperWindow / Edge Host 与单文件 host 的真实阶段，而不是先假设 JIT 是主瓶颈。
- framework-dependent no-R2R 单文件继续作为对启动速度敏感且已安装匹配 .NET Runtime 用户的轻量选择；当前不再把“是否单独启用 R2R”作为待选正式分发方案。

### Evidence

- benchmark workflow run `34723619518`，commit `524b3fd9ce1eb6bb388a1c6ffab81caef32cfd88`：8 种发布形态、48 个 fresh/warm 启动样本，最终 job 成功。
- benchmark artifact `cold-start-packaging-benchmark`：`summary.csv` / `startup-samples.csv` / `publish-results.csv`。
- `feb311cdf712d24f5b7cefb023a0f7d87150004d`：历史上因单文件体积膨胀关闭 ReadyToRun。
- `.github/workflows/release.yml`：当前正式 self-contained / framework-dependent 单文件发布参数。
- #255 补测：Actions run `34728040332`（启动/工作集）与 `34728463445`（未插桩 R2R ZIP 打包验证）；原始打包 PR 在数据吸收进 E-001 后关闭，不进入正式分发。
- FD Windows SDK 定向压缩补测：Actions run `34758652475`，实验 HEAD `7f33460c11f99ed87074b270144aa484366b92d7`；12 轮/形态交错 A/B，原始 samples/summary/publish CSV 长期保存在 `doc/experiments/E-001-fd-sdk-compression-*.csv`。

---

## D-037 — 可浏览队列提前接管并保留已验证的 live authority

**Status:** Deferred（实验已归档，未成为当前产品实现）

### Context

该候选从 #258 `37fcf9b` 独立审查，目标是通过静态提前接管、长期保留和 source/output 容量复用减少反复浏览的准备成本。原始性能证据见 E-005～E-016；后续 #260 / #269 / #271 / #291 把完整控件输入、预热协调、源生命周期与视觉/输入时序问题推进到实证层面。2026-11-04 按用户要求收束旧实验 PR，将知识纳入主线；归档不代表采用候选代码。

### Decision / Why

现有短时动画代理、successor 接续和显式交接继续保留；长期保留代理、静态接管与新输入 owner 不因历史局部收益自动进入当前架构。资源预热不等于长期接管输入，既有 D-023 一次性 Lightweight Prewarm 不被本次归档推翻。

#260 通过有限输入 HWND、逐卡真实 WPF 交还和隐藏输出 BeginPaint/EndPaint 修正了实验分支中的明确问题；#269 验证了跨队列失效隔离、持续移动下第一击、退休 predecessor 托管存活、空启动收尾及预热唯一入口。这些是可复用实现经验，但不能脱离其依赖组直接当作当前主线需要搬运的修复。

长期保留的成本包括 source/output 驻留、容量失效、常驻采样、显示环境撤销和真实输入交还。H7 容量恢复候选最终专项失败且没有提升成产品提交；H10 空闲/规模成本未量化；#291 独立 input owner 有生产边界和连续浏览证据，但 capture/drag/handoff、平台环境与物理显示验收仍未完成。关闭 PR 只收束工作，不将这些未完成项写成路线已失败或已完成。

### Rejected candidates / Boundaries

- dormant cache 的合格重入 13/13 命中没有省去主要交接等待；额外 Commit completion 等待也没有取得可采用收益。不以命中率或“多一次同步”代替用户路径证据。
- 按背景输入需求保留的方法没有有效覆盖；不能通过删除 hover、tooltip、完整手势或插件输入契约来制造收益。
- 异步首段接管 v3 虽缩短同步事务，prepare→animation-clock 却变慢，因此当时不采用。结论仅针对该实现与实验，不是永久否定异步调度。
- UI stall 下的视觉/输入时序、普通 worker 失败和独立 owner 证据见 D-065；不通过扩大透明输入范围、迟到重放点击或删除 cover/terminal 验证绕过问题。
- #291 与历史 main 的真浏览对照是分支整体差异，不是独立线程的单变量因果证明；其“current main”固定为 `c10837b`，不是未来主线。
- 本次按用户要求不重新运行云端性能 A/B；旧数字保留固定版本、分母和环境，不提升为当前性能承诺。

### Evidence

- [E-017 / E-018](EXPERIMENTS.md)：#260 输入修复、缓存/额外等待、按输入需求保留和异步 admission 的方法及样本。
- [E-019 详细归档](experiments/edge-retained-proxy-archive-20261104.md)：四个固定 HEAD、H1～H11、H7 最终 CI 与候选状态、#291 夹具纠错和连续浏览数据、日志可用性。
- [#260](https://github.com/snownico0722/PaperTodo/pull/260)、[#269](https://github.com/snownico0722/PaperTodo/pull/269)、[#271](https://github.com/snownico0722/PaperTodo/pull/271)、[#291](https://github.com/snownico0722/PaperTodo/pull/291)：原提交、讨论与阶段证据；远程实验分支保留。

---

## D-038 — 活动就绪动画使用可撤销 render demand，Rendering 保留唯一推进权

**Status:** Accepted

### Context

D-032 建立了 owner 分组屏障并移除直接补帧，但仅靠 activation/阻挡解除请求 WPF，未达到连续浏览的更新节奏目标。E-012 确认旧 watchdog 确实贡献过动画状态更新，不能因其来自 timer 就抹去收益；E-015 又把唤醒 UI、请求 WPF 和直接推进拆开，证明收益不必依赖第二个状态推进入口。E-016 在保留队列和 native 屏障的前提下，继续验证仅请求 WPF 的独立实现及正式整合产物。

### Decision

- `EdgeCapsuleFrameScheduler` 仍是同 Dispatcher 的唯一动画推进入口，只有真实 `CompositionTarget.Rendering` 回调推进 Presenter。`EdgeCapsuleRenderDemand` 只协调工作请求，不持有 desired model、frame、surface 或 pointer truth，不调用 Presenter 来补帧。
- 每个仍有活动 transition 且就绪的 native batch group 独立持有截止时间；以该组实际采样使用的共享 QPC 更新，避免无关组的活动掩盖另一组的迟到。请求延迟是实现参数，不是显示周期或固定 FPS 合同。
- 共享的可重设单次 timer 只投递一个带 generation 的 Dispatcher 请求。UI 执行时再次核对就绪资格，通过公开 Rendering add 路径请求 WPF，并在 `finally` 删除临时空 handler；一次只请求当前工作，不追补历史帧，也不改变系统计时精度设置。
- 组不再活动、reconcile/transaction 阻挡、外部 native apply、取消或 shutdown 必须撤销旧资格与待执行请求；恢复后重新核对。工作线程只访问截止/generation/投递槽，Presenter/WPF 就绪状态仍由 UI 线程读取。Abort、operation 发布和 Dispatcher Hooks 的同步重入不能让旧代覆盖新代或占用第二个投递槽。
- shutdown 在事件入口先锁存，然后停止 demand 和订阅；不能只依赖稍后才更新的 Dispatcher shutdown 属性。普通 reconcile 保持 Render 优先级，真实 Host 输入可将同一个 pending operation 提升到 Send，原 owner registration 继续由该操作完成并释放。
- 正式运行启用上述请求协调；实验选择器不成为长期产品配置。不恢复旧直接补状态的 watchdog，不取消 native batch group/visual transaction 屏障，也不把请求计时器当作 real/WPF 端点或 compositor 已显示的证明。

### Why / Rejected / Pitfalls

E-016 的同包对照及去除实验开关后的整合回放支持应用端 owner 更新间隔改善；深层观察还支持提交前最近形状记录更及时。这些量都不是物理显示帧率，不证明该记录已被序列化并显示，也不代表 WPF/MIL 下游等待或所有输入延迟已经解决。活动请求有额外调度与 CPU 成本，应保留无工作时撤销和有界投递，而不是扩大为常驻高频轮询。

本轮 source-anchor 与 retained 期间提前移动源 HWND 的实验未通过最终 authority 交接：几何验证正确、提前移动完成后，真实点击仍能出现 peer 短暂缺失；另一次交接路径存在边缘叠加，因此这些候选未采用。collection 没有消除本次回放中的原生写入；初轮同步耗时下降的信号在追加同包 ABBA 中未呈稳定方向，因此也保留为隔离候选。原生调用次数相同不能单独否定提交时机收益，采用判断需包括实际耗时与行为。代理自主 shape 路线仍封存。各路线的局部验证不能合并成整条交接路线已通过，也不能作为 render-demand 收益的归因；保留 E-016 的正反证据，不将具体候选未采用扩大成永久否决所有后续方案。

### Consequences / Evidence

请求发生与动画推进分开计量；Render handler 执行、观察到 precommit、DWM/物理显示以及输入到达都是不同边界。功能检查覆盖请求合并、按组截止、取消重启、跨线程发布和 shutdown 同步重入；真实回放记录动作公共前缀和更新间隔，不能用通过断言数或请求次数替代呈现证据。

- `src/EdgeCapsuleRenderDemand.cs`：每组截止、单槽跨线程投递、取消重启与 shutdown 生命周期。
- `src/EdgeCapsuleFrameScheduler.cs`：活动/就绪组准入、Rendering 唯一推进与公开 WPF 请求入口。
- `src/EdgeCapsulePresenter.cs`：native apply 就绪变化、普通 reconcile 和真实输入优先级。
- `tests/PaperTodo.EdgeTitleChecks/RenderDemandChecks.cs` / `SharedFrameRenderingChecks.cs`：请求、屏障、取消重启和真实 Dispatcher 事件顺序检查。
- `doc/EXPERIMENTS.md` E-016：独立及组合对照、最终整合验证、source-anchor 未采用及 collection 评估的证据与测量限制。


---

## D-039 — 插件 API 采用向后兼容的 major.minor 演进

**Status:** Accepted

### Context

Protocol 2.1 发布后，宿主继续加入了新的插件可见契约。如果仍把 `apiVersion` 固定写成 2.1，manifest/API 的真实能力会持续增长，但插件作者无法从版本号判断哪些能力可用；反过来，如果宿主每次只接受一个精确版本，简单把当前版本改成 2.2 又会让已有 2.1 插件全部拒载。

### Decision

插件协议使用 major.minor 版本演进：

- 当前最新版本为 **2.2**，最低继续兼容 **2.1**。
- 2.1 插件继续加载并保持 2.1 已发布语义；声明 2.2-only 能力时必须把 manifest 的 `apiVersion` 提升到 2.2。
- 2.2 首批显式版本化能力包括 `startupPaper.presentation: hidden`、settings `type: action`、公共 Application Settings API，以及 `settings.read` / `settings.update` 权限。
- 同一未发布 minor 内可以合并多项向后兼容的新契约，不要求每增加一个字段就连续制造 2.3、2.4；一旦 2.2 成为已发布稳定合同，下一批新的插件可见契约使用 2.3。
- 仅宿主内部实现、性能优化、bugfix，或完全复用既有通用合同而没有新增插件可观察语义时，不提升协议版本。
- 删除/改名公开字段、改变既有调用语义或其他无法保持旧插件行为的修改，提升 major，例如 3.0。

宿主拒绝低于最低兼容版本以及高于当前实现的未来版本，避免插件在未知合同上静默运行。

### Why

`version` 是插件自身发布版本，`apiVersion` 是宿主与插件之间的合同版本，两者必须独立。minor 表达向后兼容的合同扩展，major 表达破坏兼容；这样版本号能够真实说明能力边界，同时不因为宿主发布新协议就强迫所有旧插件立即重建。

### Consequences

- Registry 需要保留一个最低兼容版本和一个当前最新版本，而不是单一精确版本。
- 新能力必须在 manifest 校验或权限边界上声明其最低协议版本，避免 2.1 插件“偷用”2.2-only manifest 能力。
- CI 必须同时保留至少一个 2.1 compatibility sample 和一个 2.2 sample。
- 文档默认示例面向当前 2.2；历史 2.1 专项文档需要明确哪些部分属于 2.1、哪些是后加的 2.2。
- 插件自身 semantic version 不跟随宿主 API version 自动变化。

### Evidence

- `src/PaperBodyPluginRegistry.cs`：最低/当前协议版本和版本比较。
- `src/PaperBodyPluginRegistry.Settings.cs`、`Startup.cs`、`Permissions.cs`：2.2-only manifest 能力门槛。
- `tests/PaperTodo.ProtocolPolicyChecks/Program.cs`：2.1/2.2 接受范围及 2.2-only 能力拒绝测试。
- `plugin-samples/PaperTodo.Plugin.Protocol21Web/`：2.1 向后兼容样例。
- `plugin-samples/PaperTodo.Plugin.TopBarWeb/` 与 Codex CLI Bridge：2.2 样例。


---

## D-040 — 插件基础读写不承担业务恢复，查询与普通通知不扩大副作用

**Status:** Accepted

### Context

协议 1.2 的恢复分流在读取错误后生成空文档、改写另一条文件路径，并把恢复标记传播到插件页与后来的 MCP 启用条件。共享外部操作准备又让只读查询提交所有正文；复盘插件的提交会写入整个记录池。为小操作追加这些职责，会扩大正常调用和失败的影响范围。

### Decision

- 保留插件数据与核心数据分域及一次保存的临时文件替换；删除宿主 `.json.recovered` 路径、恢复标记和基于它的权限阻断。不存在的文件可默认初始化；已有文件读不出来就报告读取失败，不以空数据继续。旧恢复文件保留在磁盘但不自动选择、迁移或删除。
- 插件自己的长期业务数据、备份与恢复由插件负责。复盘示例移除自己的 `.bak` 回退和复制，使用原来的临时文件替换；只有明确不存在的记录文件才初始化为空，已有文件损坏、不可读或版本不受支持时直接失败，不用空记录覆盖原文件。
- Paper/Todo/Note/图片查询不触发正文提交或强制同步，接受模型相对实时编辑的短暂延迟；外部 mutation 只有写同一内置 Markdown 时才先提交该目标的用户文字。为提交一次外部 mutation 做的同步落盘只序列化当前模型，不顺带结算其他 Markdown 编辑器；其他 Markdown 已有的 dirty 状态和正常保存计时继续保留。普通应用保存仍按正常规则同步全部内置 Markdown，不把第三方 Body `Commit()` 当作全局保存钩子；回滚和事件来源处理保持不变。
- 普通正文通知异常不升级成正文销毁；新建待办的初始属性属于创建/追加权限；轻弹窗外链复用正文已有系统打开，不新增权限或桥接接口。
- 首次后台启动失败不重试；Web 后台在首次成功前遇到 renderer 故障同样按启动失败处理，不先做内部 reload。实际成功运行后，renderer 最多沿 WebView2 当前页面直接 reload 一次；若必须重建整个 Runtime，宿主每个进程生命周期也只立即重建一次，再失败进入 `Failed`。不维护 1/3/10 秒 Backoff、失败次数或稳定期重置。

### Why

宿主负责稳定接口与当前操作，不替每个插件定义业务数据恢复策略。删除扩大职责的分支，比在恢复文件、读取同步和失败补偿上继续加状态更可控。参数有效性、已有内容修改权限和一次保存的完整性不是本次删除对象。

### Evidence

- `src/PaperBodyPluginDataStore.cs`、`src/AppController.Mcp.cs`：单路径读写与当前有效设置。
- `src/PaperCommandService.cs`、`src/PaperCommandService.NoteAssets.cs`：纯读取；mutation 仍保留原准备。
- `src/PaperWindow.PluginBodies.cs`、`src/AppController.PluginRuntime.cs`：普通通知与首次启动失败。
- `tests/PaperTodo.PersistenceChecks/Program.cs`、`tests/PaperTodo.SettingsApiChecks/PluginBoundaryChecks.cs`：真实文件、调用次数、初始属性和后台生命周期回归。

---

## D-041 — 普通窗口原生 Mica 与 layered 胶囊边界

**Status:** Superseded by D-042（替代外框/裁切实现，保留原生材质与 Edge 边界）

### Context

PR #191 最初在现有透明 WPF 窗口上采样静态壁纸，生成类似云母的背景。用户随后明确要求原生 DWM Mica，壁纸模拟不再满足本次皮肤需求。与此同时，Edge bounded HWND 仍依赖 WPF alpha/shape 和 DComp translation-only 的已确定边界，不能为了皮肤把胶囊改成整窗原生背景，覆盖容量空白或打断 handoff。

### Decision

- 展开的普通纸片与设置窗口在 Windows 11 22H2+ 使用官方 `DWMWA_SYSTEMBACKDROP_TYPE` / `DWMSBT_MAINWINDOW`，不使用 undocumented 22000 属性，不引入 Windows App SDK 运行时。
- 普通窗口的 non-layered 模式只在启动时根据已保存的配色确定。由其他皮肤切入时提示重启，并先显示实色；不关闭重建正在编辑的窗口，不迁移光标或撤销栈。退出保存仍经过现有生命周期。
- DWM、glass、dark-mode 和窗口区域设置都成功后才让 WPF chrome 透明。正文和插件仍获得实色 `Theme.PaperBrush`，原生背景失败时不留透明正文壳。
- 原生背景区域取自既有 chrome 的最终布局，按当前 DPI 更新裁切；同一几何不重复设置。裁切期间不使用会给文字投影的 WPF 外壳阴影，也不承诺自定义窗口区域具有系统阴影。
- 折叠形态、形态动画与部分透明时关闭原生背景并恢复 WPF alpha 绘制；完成边界恢复 Mica。所有贴边、拖动、主和系绳胶囊保留原 layered 路线和实色背景，不接入原生适配器。
- 移除壁纸采样、模拟模糊、异步材质缓存。无后台 HWND 或逐帧截图。关闭透明效果、高对比度和接口失败使用实色；系统的材质节能/非活动回退仍由 DWM 决定。

### Why / Consequences

原生材质属于 HWND 合成，不是一个可放进所有 WPF Brush 槽位的画刷。把非矩形动态 Edge surface 强行挂到 full-HWND Mica 上会改变既有 shape authority；一次性重启普通窗口比重建用户正在编辑的所有对象更简单，也不会丢失未持久化的撤销状态。代价是首次换肤需要重启，胶囊不具备原生材质，真机视觉、跨 DPI 与 alpha fallback 仍需人工确认；这些限制在设置说明和 PR 中明确呈现。

### Evidence

- `src/NativeMicaBackdrop.cs`、`src/DwmMicaApi.cs`。
- `src/AppController.Settings.Skins.cs`、`src/AppController.Settings.cs`。
- `src/PaperWindow.cs`、`src/PaperWindow.Lifecycle.cs`。
- `tests/PaperTodo.MicaChecks/Program.cs`。
- PR #191 的原生替换提交；原始壁纸模拟仅保留在 git 历史中。


---

## D-042 — 原生云母使用单一窗口外框，验证最终桌面像素

**Status:** Partially superseded by D-057（仅 CI 桌面截图验收方式；单窗口与材质约束保留）

### Context

用户报告展开纸片出现白色外圈、内层纸面压暗，且明确未开启失焦半透明。旧适配器把带 8 DIP 阴影留白的 WPF Border 与全 HWND 原生背景并置，手动处理 NCCALCSIZE 并按内层圆角裁切；启动/形态动画又在 legacy blur-behind alpha 和系统背景之间切换。仅检查 HRESULT、背景属性与裁切坐标无法证明最终桌面图像正确，不能据此把压暗归因于用户设置或正常失焦行为。

### Decision

- 保留官方 DWM Mica 与启动时选择 non-layered 普通窗口的策略，不引入 Windows App SDK，不重建窗口、编辑器、光标或撤销栈。
- `WindowChrome` 是普通原生窗口唯一 non-client/glass 集成入口，移除适配器自己的 NCCALCSIZE 和 SetWindowRgn 路线。展开纸片在整个会话中填满 HWND，实色或动画回退时也不重新出现阴影外边距；圆角/外框由 DWM 处理，缩放命中保留现有实现。
- legacy blur-behind alpha 只用于折叠、形态动画和显式透明的 WPF 回退；恢复系统背景前明确停用它。启动淡入提交终值并清除 opacity 时钟，过期显示回调不得覆盖后续隐藏状态。
- 原生形态动画的系统缩放外框必须在动画入口关闭、目标形态完成或中断时恢复。不要在材质类的布局/宽高监听中反复设置 `ResizeMode` 或推算 HWND 尺寸：前者会覆盖结束状态，后者让旧的 16 DIP 外边距与原生展开态零外边距产生第二套尺寸口径。窗口动画直接应用同一进度对应的内外尺寸和外边距，反转与中断继续走同一个结束路径。
- 不把截图中的灰色直接判定为 DWM 非活动色。系统允许的材质回退仍由 DWM 管理；测试同时验证激活/失焦、浅/深色、启动淡入、折叠展开、隐藏显示、缩放和正文黑白色块的最终桌面像素。
- Edge、drag、master、tether 的 layered shape/translation-only ownership、数据持久化和正文编辑行为不变。

### Rejected / Why

在 Windows CI 上试验 `MicaController.SetTarget(WindowId, DesktopWindowTarget)` 直接挂到现有 WPF HWND：接口成功并不代表兼容，捕获到的结果是背景覆盖 WPF 正文。没有把这条试验路线或额外 SDK 运行时留在产品中；要避免再次为了一个皮肤增加平行内容宿主、窗口和打包路径。

原生系统圆角不承诺复刻旧皮肤的 16 DIP 轮廓。桌面捕获只属于测试，不是运行时生成材质的输入。CI 的 Windows Server 图形会话也不能替代用户 Windows 11 显卡、多屏 DPI 和系统材质策略的真机验证。

### Evidence

- `src/NativeMicaBackdrop.cs`、`src/DwmMicaApi.cs`、`src/PaperWindow.cs`。
- `src/AppController.cs` 的显示动画终点，`src/AppController.Settings.cs` 的窗口集成。
- 历史上 `tests/PaperTodo.MicaChecks/Program.cs`、`VisualChecks.cs` 的桌面/WPF 双通道捕获；此项 CI 验证方式于 D-057 移除，历史结论不再代表当前 CI 能自动证明最终桌面像素。


## D-043 — 透色亚克力试用可调色 accent，保留单窗口边界

**Status:** Experimental（仅透色模式；Windows 11 真机视觉与拖动性能待验）

### Context

标准和透色亚克力原先共享固定的系统 Acrylic；降低 WPF 白色覆盖层强度后，用户反馈透色模式明显发灰。用户授权试用社区 WPF 可调色接法。D-042 的单窗口和形态动画边界继续有效。

### Decision / Why

- 仅透色模式使用 `SetWindowCompositionAttribute` 的 `WCA_ACCENT_POLICY`，直接设置原生混合颜色与 alpha；WPF 外壳不再叠加底色。标准云母/亚克力保留官方系统 backdrop。
- accent 只保留顶部 1 DIP glass，系统 backdrop 使用 full glass；由现有 `WindowChrome` 和适配器统一切换。不能直接设为 zero glass：WPF 会在缩放时安装窗口 region，破坏系统圆角和阴影。 顶部 glass 必须显式使用纸片边框色；`DWMWA_COLOR_NONE` 只适用于边框，不能用它隐藏 caption，否则该区域可能露出系统强调色。进入动画、退出透色模式或释放时清除 accent，失败恢复实色。正文、HWND、编辑器和 Edge 胶囊不重建。
- 这是未公开保证兼容性的 accent policy，有版本与拖动/缩放性能代价；不能以接口成功或 CI 像素正确替代用户机器上的视觉和流畅度确认。暂不引入 Windows App SDK、第二个内容窗口或背景捕获。

### Evidence

- `src/DwmMicaApi.cs` 的 `SetClearAcrylic`、`src/NativeMicaBackdrop.cs` 的材质切换与清理。
- `tests/PaperTodo.MicaChecks/Program.cs` 的接法互斥/失败回退；`VisualChecks.cs` 的白底/彩色底和形态动画捕获。
- 社区接法：[SlimeNull 的 WPF 示例](https://slimenull.com/posts/20240530104846/)、[WindowEffectTest 源码](https://github.com/TwilightLemon/WindowEffectTest/blob/master/WindowEffectTest/WindowMaterial.cs)。


---

## D-044 — 自绘材质顶栏不再叠加 native caption，清透玻璃不用磨砂

**Status:** Superseded by D-045（仅纠正所有材质统一零 glass 的选择）。

日期：2026-09-10。补充 D-042 / D-043，替代其 full/top-1 glass margin 细节，不替代单窗口边界。

用户真机反馈暴露了 WPF-only 图像检查的盲区：透明 WPF 顶栏下仍有固定 CAPTION_COLOR 的实色 native 带；透色模式保留顶部 1 DIP glass 还可能露出亮线。Windows 独立探针对比确认固定 caption 色与最终桌面顶栏／正文色差有关。

当前选择：caption 使用 COLOR_DEFAULT，适配器刷新原生状态时把实际 DWM glass margin 归零；WindowChrome 的逻辑 glass 标志保持非零，仅用于留在无 HRGN 的管理路径。禁止通过裁窗口、负 margin 或新增 NCCALCSIZE 处理补洞。主题、DPI、composition 和形态终点沿用既有刷新入口。


验证必须包含最终桌面顶栏／正文像素和清透背景的高频条纹，而不仅仅是 WPF Background.A 或不同皮肤图像 hash；真实 Windows 11 主观材质与混合 DPI 仍需人工验收。

---

## D-045 — 系统材质保留 full glass，清透接法的零边距不通用

**Status:** Partially superseded by D-046（不支持现代 alpha 的系统继续使用此兼容路径）

**Context / Why:** `d36a4f47` 把全部材质的实际 DWM glass margin 归零，同时关闭 legacy alpha。用户反馈云母纯黑、带半透明画刷的亚克力／描图纸／Aero 为深灰：透明 WPF 像素没有系统材质承接，白色覆盖层只能把黑底混成灰底。原生 API 成功、顶栏与正文同色，都不能证明背景已正确合成。独立探针原本使用 full glass，不能据此推导所有接法都应清零。

**Decision:** 恢复系统 Mica/Acrylic 的 full glass，保持清理旧 alpha → 设置对应 glass → 启用系统 backdrop 的顺序；零实际边距只属于 accent 与清透 alpha 接法。caption 颜色仍用默认值，不恢复实色顶栏遮盖。窗口、编辑器、形态动画和 Edge authority 不变。

**Evidence:** `NativeMicaBackdrop.Refresh` 与 `PaperTodo.MicaChecks` 的 full-glass 互斥检查、浅色云母黑底拒绝检查及最终桌面捕获。Windows Server 无法显示真实 Acrylic 透色时仍记录 SKIP，不冒充 Windows 11 真机验收。


---

## D-046 — 显式 redirection alpha 消除材质下方原生 caption

**Status:** Experimental

**Context / Why:** full glass 保住了系统材质，但即使 WPF 顶栏完全透明，原生 extended caption 仍可盖住背景。均匀色的 Server 回退材质会隐藏这个错误；仅比较顶栏与正文同色不够。

**Decision:** Windows 11 26100+ 设置 `DWMWA_REDIRECTIONBITMAP_ALPHA`，成功后才将系统材质的实际 glass margin 归零。API 不支持时保留 D-045 的 full glass，绝不恢复无 alpha 的零 glass 黑底路线。仅改变现有 adapter 的合成参数，不创建第二个内容 HWND、负 margin 或窗口 region。释放时清理自己启用的属性。

**Evidence:** `NativeMicaBackdrop.Refresh`、`DwmMicaApi.SetRedirectionAlpha`；历史 `NativeSurfaceChecks.CheckCaptionSentinel` 用原生 caption 的紫红色正对照验证过此接法，但该 CI 桌面截图手段因不稳定在 D-057 中移除。能力失败／回退检查保留于材质行为用例。微软 `DWMWINDOWATTRIBUTE` 文档明确 alpha 通道要求 premultiplied 内容、最低 build 26100。旧 OS 的顶栏视觉与真实 Windows 11 多屏效果不能借用 Server 的结果作已验收结论。

---

## D-049 — Aero 独立透明合成与材质光照分层

**Status:** Partially superseded by D-051 / D-052（state=3 黑底禁区保留）

**Context / Why:** 用户反复反馈 Aero 与标准亚克力无区别或出现假的大片反光。系统 Acrylic 自带亮度／染色层，叠加另一层 WPF 染色不能得到清透玻璃；陶瓷的整面明暗渐变也不足以表达釉面。

**Decision:** Aero 的内部 `aeroGlass` recipe 在现有 adapter 内使用低中性色 alpha 的兼容 accent blur（state=4），不叠加 system backdrop，主要染色由 WPF 统一绘制并绘制固定逻辑尺寸、轻微位置视差的反光。与 Clear Acrylic 的 state=4 共享低层接口和清理，不复制状态 owner。接口不公开，任一步失败仍回退不透明表面；原标准云母／亚克力接法不改。陶瓷用不透明漫反射底、局部清釉反光和缓存的法线边缘照明，不新增采样或材质定时器。

**Rejected:** 在受控白色后窗上，旧 state=3 纯模糊 API 返回成功但最终桌面为固定黑底；不能以 HRESULT 成功认定有效。不将这条接法作为当前 Aero 后端。CI 若所有透明模糊均被系统抑制，只有独立的标准 Acrylic 后窗对照也失败时，才跳过透色比较；浅色不得黑底的检查始终执行。

**Evidence / Limits:** `Program` 验证 Aero／Acrylic 双向切换、失败清理和 alpha 互斥；`MaterialStudyChecks` 检查开口、视差生命周期和最终桌面截图。Aero 的反光与位置视差为独立实现，不声称 Windows 7 像素级复现。


---

## D-051 — Aero 清透合成与辅助材质强度

**Status:** Partially superseded by D-052（辅助表面开始处理真实局部背景；Aero alpha 保留）

**Context:** 用户反复反馈 Aero 过度磨砂，同时胶囊与菜单的材质强弱需要和正文／命中逻辑分离。

**Decision:** Aero 复用现有清透 alpha 接法，去掉 Acrylic 模糊，保留蓝色透光、柔化斜反光和移动视差；不恢复已失败的 state=3，也不为 Aero 新增采样和截图排除。所有配色对云母和亚克力开放，Neutral 不改变原系统色。胶囊、右键菜单及子菜单复用材质绘制，`MatchAuxiliaryMaterialStrength` 关闭时减弱材质并增加更接近普通纸片的底层，开启时使用完整强度。文字、图标、host 描边与命中不衰减。

**Validation / limits:** 原生互斥与失败回退、配色选择与旧配置、辅助表面强度及前景像素、菜单模板实例化、Aero 后窗响应和编辑器身份检查进入 `PaperTodo.MicaChecks`。Windows CI 不代替用户对真实 Windows 11、HDR、混合 DPI 和高刷新率流畅度的验收。

## D-052 · 实际辅助窗口背景处理与材质清理（2026-09-11）

**Status:** Partially superseded by D-053（资源与缓存边界）；保留辅助面真实背景与 Aero alpha 后端。

**Context / Why:** 用户要求胶囊与菜单的弱档也真实处理背景，而不是只给实色表面染色。

**Decision:** 分层云母／亚克力／透色亚克力／描图纸使用有限范围的局部 Gaussian 背景柔化；`SkinBorder.CaptureHost` 使用每个表面的实际 `HwndSource`，避免捕获／排除菜单 owner。辅助强度为完整或弱档，两者都使用同一正文、命中和资源 owner；不重建 HWND 或编辑器。Aero 使用既有透明通道，不增加捕获。已退役皮肤的运行时代码、资源、选项和专属测试删除，旧数据走通用未知 ID 回退。

**Lifetime / limits:** 背景处理沿用像素预算、单最新帧 mailbox 和逐源释放；监听源 HWND、祖先 opacity 与卸载。独立开关明确软件采样表面的截图／共享排除副作用。辅助 Mica/Acrylic 只是软件近似，SDR、混合 DPI 和主观审美边界不冒充原生或真人验收。

**Validation:** 实际 layered 窗口、生产 popup／submenu 模板测试两个强度档、前景不变、所有者隔离及隐藏／半透明／关闭恢复；同时保留主纸片与编辑回归。

---

## D-053 — 材质绘制、原生背景与可选采样职责收敛（2026-09-22）

**Status:** Partially superseded by D-054（BackgroundSession 的职责边界保留；持续采样与采样节拍由 D-054 替代）

**Context / Why:** #227 多轮材质实验后，功能已收敛，但绘制控件仍承担采样线程、HWND 观察、取消和缓存失效；普通原生窗口也会注册采样相关监听，辅助开关会重建无关顶栏图标，改变尺寸又重建不依赖尺寸的渐变。用户要求完整重构，同时必须理解旧修复的原因，不以减少代码行为为由恢复已解决的黑底、首帧闪烁、菜单打不开或编辑器重建。

**Decision:** 保留 NativeMicaBackdrop 的原生合成所有权，SkinBorder 保留绘制和轻量接入，将采样／位图／呈现资源收敛到可选 BackgroundSession，实际 HWND 与祖先透明度订阅收敛到 MaterialSurfaceHost。仅辅助采样或 Aero 透光／视差需要观察；不创建通用插件化材质框架、全局截图中心或额外窗口。设置变化沿现有共享事务发布，按画刷、几何、采样、动画分别失效。原生环境值缓存通过真实系统事件更新；激活外观独立于背景安装。

**Preserved historical fixes:**
- `37c10b27` 的真实右键回归：WPF ContextMenuService 使用 SetCurrentValue。异步预备完成后必须重放仍有效的请求，不能仅 CoerceValue 读回被强制为 false 的默认值。
- `8d22d040` 的 Clear Acrylic 首帧：accent 不能先于真正 ContentRendered 启用。重新请求重绘不等价于已经产生首张 redirected bitmap。
- `cabd99a` 的呈现与采样：预备首帧和映射变化必须冻结完成后发布，像素与世界坐标一起切换；同一区域保留可写位图复用；沿用 SRCCOPY，避免 CAPTUREBLT 扰动指针；实时 popup 的动画仍用本地值关闭，防止动态资源重新引入 Fade。
- D-045 / D-046 的 full glass 与现代 alpha 能力顺序不改。零 margin 不是适用于所有系统的通用修复。PaperWindow/Edge 的尺寸、形状、DComp translation-only、正文与撤销栈 owner 不改。

**Performance boundaries:** 菜单的采样余量独立于拖动胶囊，模糊半径、采样节拍与弱档真实背景语义不变。较小覆盖范围可能在高 DPI 下恢复原像素密度，因此不能把面积降幅冒充所有机器上的速度或内存降幅。Aero 仅缓存直边相同深度／法线的光照结果，以明暗、异形圆角、开口和分数 DPI 的逐字节对照约束。保留缓冲清零、零等待上传、背景与正文分离、每个 popup 独立释放和截图排除提示，不为了少几次拷贝削弱所有权。

**Research / alternatives:** 阅读 [WPF UI WindowBackdrop](https://github.com/lepoco/wpfui/blob/ffebacd61058170cf63864b7d5aa730cffff848a/src/Wpf.Ui/Controls/Window/WindowBackdrop.cs) 的窄原生适配边界；阅读 [dotnet/wpf WriteableBitmap](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/Imaging/WriteableBitmap.cs)、[issue 5816](https://github.com/dotnet/wpf/issues/5816) 的锁与缩放冻结讨论和 [BlurEffect 原生实现](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/WpfGfx/core/resources/BlurEffect.cpp)。这些支持不跨异步持锁、后台准备／UI 短上传、明确 native 与软件采样边界；不是把第三方库直接替换进本项目的理由。截图排除仍服从 [SetWindowDisplayAffinity](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity) 的本进程顶层窗口与 DWM 限制，并非安全／DRM 边界。未引入新的 capture 后端、降低应用帧率或用先开普通纸片再补材质掩饰首帧延迟。

**Validation:** MaterialRefactorChecks 检查并发最新帧交接／停止、缓存失效、主窗口无采样资源、Aero 像素等价、菜单取消／替换／迟到结果／卸载／超时。既有 MicaChecks 保留真实原生窗口、生产右键与子菜单、首帧素材、前景像素、位图复用、截图排除和设置切页。`tools/PaperTodo.MaterialBenchmarks` 为可选手动测量入口，使用同一 harness 在两个版本独立进程测 CPU 指令记录时间、线程分配、菜单打开延迟和真实鼠标拖动；不进入默认回归，也不是屏幕 FPS、GPU/DWM 占用或 Windows 11 人工视觉验收。

---

## D-054 — 辅助材质背景改为一次性静态快照，拖动复用虚拟桌面纹理（2026-09-23）

**Status:** Superseded by D-058（产品路径；历史采样协议和内部测试仍保留）

**Context / Why:** D-053 将背景处理收敛到可选 `BackgroundSession`，但当时仍保留持续采样、帧检测与采样节拍。实际产品不需要材质跟随桌面内容实时变化；持续截图、变化判断和后台 worker 增加了常驻职责、性能波动与测试复杂度。用户只需要打开菜单或停住胶囊时看起来与当前位置背景一致，拖动期间则需要连续的空间对应，而不是连续重新截图。

**Decision:** 菜单在打开前只准备一次局部背景快照，打开期间冻结；静止胶囊在稳定位置只读取一次局部背景，不再按 100/250ms 轮询桌面。胶囊开始拖动时只读取一次整个虚拟桌面，宽高各降至 50%，一次性应用轻微高斯模糊；拖动过程中只按屏幕坐标移动同一张纹理的裁剪，不再截图、不再模糊。贴边胶囊与 floating drag host 共用同一张拖动纹理，docking handoff 期间继续保留，避免中途闪回；拖动结束后清掉全桌面纹理，并在最终位置重新读取一次局部静态快照。Aero 不读取桌面背景。

**Ownership / settings:** 删除 `LiveBackgroundProcessing`、`appearance.live_background_processing` 与对应 UI 开关；静态快照是需要软件背景材质的实现细节，不再作为用户可切换的实时处理模式。截图只存在于本进程内存，不保存或上传。材质透明度是独立设置，只改变材质覆盖/染色强度，不使用 `Window.Opacity`，不让正文、控件、Aero 反光、relief 或描图纸纤维一起消失。

**Validation:** `DesktopBackgroundCapture` 必须是 one-shot capture，不存在 polling loop、motion wake-up 或 change detection；`MaterialDragChecks` 验证静止快照移动时只重投影、拖动纹理为 50% 虚拟桌面且已预模糊、拖动结束只补一次最终局部快照。真实鼠标拖动基准额外验证按键尚未释放时 sampled capsule 已进入 drag snapshot 状态，防止异步截图直到 `DragMove` 返回后才发布的假实现。


---

## D-055 — Aero 不采用 `ACCENT_ENABLE_BLURBEHIND` 原生模糊（2026-09-23）

**Status:** Rejected

**Context / Why:** Aero 清透路线在高背景复杂度下可读性有限，因此尝试避免重新引入截图 worker，优先让 Windows compositor 直接完成实时背景模糊。现有 `DwmMicaApi` 已经通过 `SetWindowCompositionAttribute` 使用 AccentPolicy state 4 实现 Clear Acrylic，因此实验复用同一封装，将 Aero 改为 `ACCENT_ENABLE_BLURBEHIND`（state 3），并保留 PaperTodo 自己的 tint、readability veil、reflection 与 relief。

**Experiment:** state 3 在接口层能够成功安装，Aero / Acrylic / Clear Acrylic 的切换、失败回退和同 HWND 热切换测试也能通过。随后又单独试过把 Aero 从 Windows 11 的 `DWMWA_REDIRECTIONBITMAP_ALPHA` 路径隔离，避免两种合成机制互相干扰。

**Result / Pitfall:** HRESULT 成功不代表真实桌面像素已经进入模糊背景。真实窗口像素验证中，Aero 后方分别放置白色与蓝色窗口时，state 3 路线得到的前景仍是近似相同的深灰底（实验记录中两种后景均约为 `Color [61,64,68]`），说明当前 **WPF + WindowChrome + 自定义透明内容** 组合没有可靠采样真实后方窗口。去掉 redirection alpha 后仍未通过真实像素验证，因此不能把“AccentPolicy 调用成功”当作可用材质证据。

**Decision:** 当前 PaperTodo 不采用 state 3 作为 Aero 背景模糊实现，恢复既有 clear-alpha Aero。若未来重新需要实时模糊，必须先在与 PaperTodo 相同的 HWND / WindowChrome / WPF 内容结构上通过“不同真实后景产生不同最终像素”的验收；否则优先使用 PaperTodo 自己显式拥有的静态/低频背景采样，而不是继续叠加未验证的 compositor recipe。

**Rejected / Do not reintroduce:**

- 不因为 `SetWindowCompositionAttribute` 返回成功就认定 BlurBehind 工作正常。
- 不在没有真实后景像素对照的情况下重新接入 state 3。
- 不把 state 3 与 `DWMWA_REDIRECTIONBITMAP_ALPHA` 的组合继续扩展成另一套恢复/自愈体系。
- 若重新实验，失败实现仍应撤回，只保留结论与最小证据。

**Evidence:**

- `c1e92b6413578971d4af690b435d215f907a9583` — 首次将 Aero 切到 AccentPolicy state 3。
- `903d3a4ec2a34656b8e4b9954455c2203bd203e7` / `21e09d4b30c6f72347597dc6582725eb98d87bf5` — 隔离 redirection alpha 并做真实材质验证。
- `b93efc3b369e231070198146a44468962427d5f0` — 撤回失败的 BlurBehind 产品实现。
- 历史 `tests/PaperTodo.MicaChecks/MaterialStudyChecks.cs` 的真实后景像素对照已按 D-057 退出 CI；不可靠的自动截图不能替代此历史实验结论或 Windows 11 真机验收。

---

## D-056 — 精确终帧与主胶囊纯视觉输入隔离（2026-10-07）

**Status:** Accepted

### Context / Evidence

PR #319 的初版把主胶囊完整材质收展后的卡死解释为终点迟到，并叠加两阶段 settle recovery 与强制 cover-loss。重新审查并等待真实队列事务提交后，Windows 日志记录到 applied opacity 为 `0.9994429137551172`，而 endpoint 为 `1`；几何一致，但严格 frame equality 持续拒绝 handoff。

`ResolveSettledFrame` 把动画准入使用的近似相等误用为终态，反复 Flush／ForceApply 仍保留该尾差。Windows A/B（PR #319，run `37529373611`）中，原版精确终帧测试失败；提交 canonical target 的同一测试在左右边缘 × 四档 DPI 下通过。实际完整材质收展对照中，修正后六次 proxy 启动均正常交接，没有 retry-exhausted／emergency-release。

### Decision

- timeline 结束或取消后，Presenter 提交 `TargetPresentation.ToFrame()`。近似比较只用于决定是否需要动画；handoff 保持精确一致性验证。
- 撤掉此次 PR 尚未合并的 stage-local settle recovery 和 synthetic cover-loss。它们未解决终帧尾差，还会把局部失败扩大为共享 compositor runtime 失效；保留既有真实设备／output 丢失恢复路径。
- 主胶囊收展 output 仍是纯视觉层：首次 publication 前进入 layered + transparent passthrough，完成后退休该 host；interactive proxy 使用未切入该模式的 host。同 HWND 反向切换不作为已验证能力。
- 输入测试同时检查真实 live DComp 像素与跨线程原生点击，不能把“不可见窗口让点击通过”当作有效视觉代理。生命周期测试必须等待已排队事务执行，并验证 applied/native 终态、capture/affinity 释放与恢复后真实点击；空代理字典不能替代“曾经成功接管”。

### Boundaries

此次审查确认的是精确终帧缺陷及原生 passthrough 行为，不声称复现了用户每一种显卡／显示器时序，也不声称任意持续 Win32 失败都能自动恢复。#227 新增材质采样与 #318 的采样隔离是另一条生命周期边界；不能仅按 PR 出现顺序证明所有卡死均由材质采样触发。

### Code

- `src/EdgeCapsulePresenter.cs` / `src/EdgeCapsuleTransitionPolicy.cs`
- `src/EdgeCapsuleQueueCompositionProxy.Runtime.cs` / `src/EdgeCapsuleQueueProxyWindow.cs`
- `tests/PaperTodo.EdgeTitleChecks/TerminalHandoffFrameChecks.cs` / `ProxyVisualEvidence.cs`
- `tests/PaperTodo.LifecycleChecks/MasterMaterialHandoffChecks.cs`

---

## D-057 — DWM 桌面截图退出 CI 自动验收（2026-10-12）

**Status:** Accepted

### Context / Evidence

`NativeSurfaceChecks.WaitForDesktopInk` 曾在 GitHub 托管 Windows 环境中要求真实纸片置顶图标的绿色像素连续两次出现在 `CopyFromScreen`；即使进程内 WPF 画面、HWND、窗口层级与原生材质属性均正常，也可能在 12 轮 × 200ms 后检测到零像素，从而把当前 PR 误判为失败。它没有提供确定性的 DWM 最终提交屏障。

历史 #227 的 [同机基线与候选对照](https://github.com/snownico0722/PaperTodo/actions/runs/35690637855) 已确认未修改的基线也失败；[ABBA 补绘实验](https://github.com/snownico0722/PaperTodo/actions/runs/35692739417) 中补绘方案 7/24、原方案 6/24 轮失败，证明增加 `ContentRendered` 补绘不能消除故障。PR #341 的 [运行 38213083862](https://github.com/snownico0722/PaperTodo/actions/runs/38213083862) 首轮在 Clear Acrylic 失去桌面像素而失败、完全相同的 SHA 重跑通过，进一步确认它不是当前业务改动的可靠回归信号。

### Decision / Why

- 从自动化 `MicaChecks` 中**删除** `NativeSurfaceChecks`、`VisualChecks` 的最终 DWM 桌面截图检查及对应辅助代码，不再通过 `PAPER_MICA_CAPTURE` / `PAPER_SKIN_CAPTURE` 触发桌面采样、上传数百张伪证据或延长重试。Aero 的素材采样试验同样移除实际 `CopyFromScreen`，保留快速的 WPF 控件级反光平移和材质 relief 检查。
- 保留可稳定判断的原生材质属性／失败回退、同一 HWND 与编辑器生命周期、激活层级、胶囊变化、内存中的 WPF 离屏像素、订阅释放、背景采样生命周期等现有用例，继续纳入同一 Release CI。MicaChecks 单步设置两分钟硬超时；正常目标显著短于上限。
- **不会**把上述检查的通过描述成真实桌面最终效果正确。Windows 11／多屏 DPI／HDR 的材质显示与体验仍需按涉及材质更改的发布场景进行人工验收，这也不意味着要保留一套长期依赖截图稳定性的 CI 脚手架。

### Rejected / Do not reintroduce

- 不把红灯归因于某台共享 CI 机器并改到另一台机器继续跑相同的 DWM 桌面截图用例。
- 不通过扩大 `WaitForDesktopInk` 等待次数、插入固定 `Sleep`、一遍遍重试或人工判定全白像素为“通过”继续维护该测试。
- 不把 `RenderTargetBitmap` 的成功冒充最终 DWM 桌面像素正确，也不把截图测试改名成可选 CI 的长期并行系统。

### Current code

- `.github/workflows/pull-request-build.yml`：仍执行材质行为检查，但不再输出桌面截图 artifact。
- `tests/PaperTodo.MicaChecks/Program.cs` 与 `MaterialStudyChecks.cs`：保留确定性渲染与运行时检查；历史屏幕采样源文件删除。
- `doc/experiments/pr227-drag-followup-20260922.md`：基线、故障证据与失败补绘实验。


## D-058 — 辅助表面统一轻量材质，退休完整材质设置（2026-11-03）

**Status:** Accepted

**Context:** 侧边胶囊和菜单的「完整材质」依赖一次性屏幕后景快照；后方窗口变化后不实时更新，造成用户对真实 Mica/Acrylic 的误解。完整与轻量两档带来独立设置、采样生命周期、拖动截屏和菜单延迟打开成本；产品决定侧边胶囊与菜单无需完整材质。

**Decision:** 设置 UI、公共 Settings API 移除 `appearance.match_auxiliary_material`；旧 `matchAuxiliaryMaterialStrength` 字段不反序列化且不再写回，安装与升级后统一使用原轻量材质。辅助胶囊和菜单不再进入桌面采样的生产路径；普通展开纸片／设置窗口的原生 DWM 材质、皮肤透明度和边框设置不受影响。

**Scope boundary:** 本次先关闭产品入口与持久化，不在同一提交删除 `DesktopBackgroundCapture`、`BackgroundSession`、`MaterialMenuOpening` 等旧实验的低层协议及其测试断言。内部测试仍可显式启用该测试路径，正常用户无法通过配置或 API 启用。后续若清理死代码，应独立核对 Edge 权限交接、捕获租约释放与 Popup 打开顺序，不把删除旧选项等同于已经删除所有旧实现。

**Validation:** Settings API 不再列出或接受旧 ID；旧 JSON 字段不会激活材质或重新序列化；原有静态采样协议测试继续约束兼容层，正式 GUI 默认为轻量且不会触发截图。


## D-059 — 删除辅助材质截图与离屏背景会话代码（2026-11-03）

**Status:** Accepted

**Context:** PR #387 已让辅助完整材质不可通过产品设置启用，但残留的 SRCCOPY 背景获取、模糊、会话缓存、拖动半分辨率桌面快照与菜单预采样仍与 Edge、Popup 和 UI 测试纠缠。该能力在边缘浏览中不连续，对动态背景存在滞后；为单一装饰效果保留复杂生命周期不再合理。

**Decision:** 删除 `DesktopBackgroundCapture`、`BackgroundCaptureLayout`、`SkinBorder.BackgroundSession` 和相关状态、租约、暂停回调；`MaterialContextMenu` 与子菜单保留 WPF 正常即时打开、焦点和关闭行为，不再预截图。移除主胶囊/纸片拖动快照与 Edge DComp 的采样保护调用。胶囊、边缘浏览和菜单统一使用原轻量材质；展开纸片/设置窗口的 DWM Mica/Acrylic 与 Aero 位置视差观察仍保留。

**外部设置契约：** `appearance.match_auxiliary_material` 从公开设置目录彻底删除；插件读写旧 ID 返回 `setting_not_found`，应删去旧调用，不再保留或补充一个无效的兼容项。`appearance.material_transparency` 保留五档，主要控制展开纸片与设置窗口的原生材质表现；胶囊与菜单仍是固定不透传桌面背景的轻量材质，不借此恢复截图或玻璃透传。

**Validation:** 删除纯截图专用测试，把真实 Edge 队列终态、反转、点击、窗口隐藏/恢复、ContextMenu 打开/关闭、Aero 光照复用和纸片收展测试从旧截图断言中拆出并保留。独立 Windows Release 编译、回归及材质行为 CI 验证。

---

## D-060 — data.json 仅显式重载，普通保存保持原路径

**Status:** Accepted, complemented by D-061 and restored by D-063（显式重载与普通保存原路径仍成立）

### Context

用户需要在 PaperTodo 运行期间由外部工具修改 `data.json`，并在需要时主动让宿主接受磁盘状态。早期候选实现使用常驻 FileSystemWatcher、历史版本快照、字段级三方合并与写前磁盘一致性检查；实测 4 MB 状态下正常保存的额外 JSON 解析、复制及历史维护带来明显成本。用户已明确接受：没有显式请求时，普通保存可覆盖外部编辑。

### Decision

仅保留 Native/Web Workspace 与 GUI MCP 的显式请求入口，统一经 `PaperCommandService` → `AppController.DataReload` → `StateStore.Reload`。读取并校验当前主文件，不自动监听或追踪修订元数据；磁盘内容作为唯一待导入结果，不做三方合并。当前运行的未保存修改可能被替换。无效输入只报告错误，不调用启动时的 backup 恢复，也不生成恢复/冲突文件。

重载使用原 `StateStore` 写锁和版本序号读取文件并淘汰尚未执行的旧异步保存；不把重载变成第二条写入路径。普通保存完整恢复为原有序列化、原子临时文件替换和备份语义，不添加重载专用磁盘检查、历史快照或修订字段。已验证的 ID 原位模型更新及下一 UI 调度轮次的窗口/插件/Edge 生命周期协调仍保留，以维护存活对象引用。

### Why / Consequences

功能按需付费：不使用重载时不付出历史追踪成本。直接编辑主文件与正常自动保存可以竞争，属于明确接受的结果；需要可控的外部编辑工具应自行协调文件写入并及时调用 `reload_data`。显式请求不会保留未提交用户编辑或自动识别冲突，不承诺文件监听及跨进程同步；第三方插件业务状态与核心 `data.json` 继续分域。

### Evidence

`src/StateStore.Reload.cs`、`src/AppController.DataReload.cs`、`src/StateReloadModels.cs`、`src/PaperCommandService.cs` 和 `tests/PaperTodo.DataReloadChecks`。


---

## D-061 — 显式合并由调用方提供真实原始版本

**Status:** Revised by D-063（保留真实原始基线与三方冲突处理；移除缺失基线时的整份选择）

### Context

#350 在 #340 的显式重载上吸收 #349 的 ID 感知三方合并与冲突选择。初版缓存最近一次成功加载/保存的 JSON，但外部工具可能仍在编辑更早读到的版本。如果把后一次保存当作共同基线，算法会把外部旧字段误判为新修改，撤回已经保存的本地工作；同字段竞争也可能被误判为单方修改。写入前确认磁盘没有再次变化，只能保护请求期间的输入，不能证明共同基线正确。

### Decision

- 保留直接采用磁盘的 `reload_data`；另提供按需 `merge_data`，全部经共享命令、controller 和 StateStore 写入边界。
- 冲突处理扩展为询问（默认）、外部优先、内部优先，三者仍共用同一个三方比较结果。缺失原始基线必须询问，不能把字段优先级偷偷升级为整份覆盖授权。请求前捕获当前策略，统一选择结果同时驱动数据和归档，避免日志仍写死内部优先。最终跨字段规范化必须在选择之后执行：待定的较短标题上限不能提前截断本应随较长上限保留的文本。归档在写盘前保护输入，不能把归档存在当作成功凭证。
- 外部工具保留开始编辑时实际读到的完整 JSON，调用时传 `baseline_json`（MCP）或 `baselineJson`（Native/Web）。基线作为单次操作输入，按主文件相同规则校验和规范化，不保存为宿主历史。调用方应传原始快照，不能补传之后重新读取的文件。
- 没有基线且双方不同，只提供整份当前/外部状态的明确选择；双方相同返回 `unchanged`。明确传入的非法基线返回 `invalid`，不能悄悄退回猜测或整状态导入。
- 原有 Native `MergeData()` 保持可调用；新增带基线重载；未实现该重载时由默认接口实现明确报告不支持，不能丢掉调用方的基线。
- 保持冲突选择、原件归档、提交前及替换重试时的源文件检查，成功写盘后才应用模型/窗口。普通保存不持有基线，不增加 JSON 解析、历史库、revision 字段或文件监听。

### Why / Consequences

合并所需的原始版本由实际读取它的编辑方持有，避免自动保存移动比较起点。代价是调用方需保留并传输一份完整状态；无法提供时，宿主不会声称能识别双方的独立修改。正常自动保存仍可能覆盖尚未显式导入的外部文件，外部编辑方仍需协调写入和请求。这不是跨进程事务或自动同步协议。

### Evidence

`src/StateStore.Merge.cs`、`src/McpTools.cs`、`src/PaperBodyPluginHostApi.cs`、`src/WebPluginWorkspaceRequests.cs`；`tests/PaperTodo.DataReloadChecks` 覆盖读取旧版本后同步/异步保存、同字段冲突、缺失/非法基线，以及 MCP/Native/Web 和窗口生命周期。


---

## D-062 — 写入准入、外部变化暂停与终止边界

**Status:** Partially superseded by D-063（普通保存指纹/暂停策略撤销；系统终止与原子写入保护仍保留）

### Context

关掉保存计时器不能撤销已经排队的任务。WPF 模态窗口在 Hide/关闭后会返回，若关机只设置顶层退出状态，旧合并调用仍可把默认结果提交。另一次修复在拒绝过期合并后恢复普通保存，虽保住了内存脏标记，却允许随后的普通保存覆盖刚检测到的新外部输入；测试只看拒绝瞬间而未继续执行保存与退出，不能证明安全。

用户这次把避免错误覆盖置于旧的无请求外部覆盖约定之上，但仍要求少副本、无常驻历史。因此不能恢复完整历史库，也不能在关机/崩溃时抢写内存状态。

### Decision / Why

- 在 StateStore 原写锁内保留最后接受文件的 SHA-256 内容指纹，只在写入边界检查；不增加 JSON 解析、文件时间猜测、revision 字段、轮询或常驻历史副本。显式导入先栅栏旧写入并暂停普通覆盖，只有成功接受输入才解除；普通版本递增不提供覆盖权限。
- 系统终止信号共享给全部已存在和未来打开的工作区存储以及宿主管理插件。在临时文件打开/替换重试、异步任务开始及冲突模态返回后检查；崩溃处理在可能泵消息的错误框之前发布信号。已进入 OS 的替换允许完成，不宣传绝对取消正在执行的系统调用。
- 用户主动退出只有同步保存和已脏插件数据刷新成功才进入不可逆拆除；Dispose/OnExit 不承接第二次保存。失败保留内存、磁盘与可用编辑器，关机和强杀仍不补最后强存。
- 现有冲突原件/差异归档先持久化，再替换主文件；引用保护包含原始、内部、外部冲突值和未完成临时文件。内容不完整时禁止 GC/编号复用。沿用两文件归档，不创建额外图片库、pending 副本或每次保存快照。
- 加入真实模态关机入口、拒绝后继续保存/普通退出、排队写入终止、各原子写阶段强杀子进程后精确内容重读，以及实际 LMDB 清理验证。时限只检测挂起，不作为性能或像素阈值。

### Consequences / Boundaries

每次写入多出内容哈希读取成本（与文件大小线性相关），换取不静默覆盖；指纹不是三方共同基线。没有合作锁的检查与替换仍有窄竞争窗口；未落盘 RAM、硬件断电、多文件事务不声称零丢失。未解决外部变化期间会暂停自动保存并提示、拒绝正常退出；用户必须显式处理，强杀依然可能丢掉未保存的本地编辑。原备份周期与正常文件数量不变。

### Evidence

`StateStore.WriteSafety`、`PersistenceWriteLifetime`、`AppController.PersistencePolicy`、`AppController.DataReload`、`StateStore.ConflictRetention`；`WriteSafetyChecks`、`KillSafetyChecks`、`ShutdownSafetyChecks` 通过实际 IO/进程/控件边界约束行为。


---

## D-063 — 仅显式热重载与有基线三方合并，普通保存不检测外部修改

**Status:** Accepted

### Context

此前 #340 将外部版本检测与暂停保存引入普通自动保存路径，并为缺少共同祖先的 `merge_data` 提供整份内存/磁盘选择。这使按需热重载与三方合并扩张成隐式外部变更监测和两方冲突恢复，超出了明确的产品需求，给普通保存额外增加读取和永久暂停状态。

### Decision

- `reload_data` 仅在明确调用时加载并校验当前磁盘文件，允许其替代正在运行的内存状态；不自动监听、轮询或比较普通保存前的外部文件变化。
- `merge_data` **必须**提供调用方实际开始编辑前读取的完整原始 JSON。没有 Baseline（包括内存与磁盘一致时）直接拒绝，无整份二选一或 `unknown_baseline` 分支。真正的三方冲突继续复用现有选择器与三种策略。
- 正常自动保存恢复原有版本化原子替换，可覆盖未显式导入的外部编辑。这是显式操作模型的已接受代价，不做自动停存。无效/取消的显式操作也不新增后续自动保存限制。
- **保留**显式操作的写锁和版本栅栏，确保旧的排队保存不能覆盖已接受的热重载；三方合并及工作区目录提交前仍核对其本次读取的输入。关机/崩溃写入停止信号、启动异常恢复源保护、先归档后合并、图片引用保守清理均不变。

### Consequences

删除普通保存读取整个文件指纹的常驻成本、无基线冲突 UI 和暂停恢复协议；调用方需要传真实基线才能自动合并。如果外部程序只直接编辑磁盘但不及时调用热重载，后续普通保存可能覆盖其修改。该功能不承诺多程序自动同步。

### Evidence

#340 / #351 的 `StateStore.WriteSafety.cs`、`StateStore.Merge.cs`、`AppController.DataReload.cs`、`McpTools.cs` 及 `PaperTodo.DataReloadChecks`；D-060/061/062 保留为路线演进的历史证据。
---

## D-064 — 固定编号工作区共用代码，不共用运行数据

**Status:** Accepted

### Context

#340 已有同一数据文件的显式重载，但其“纸片消失即删除附属状态”的语义、单一图片缓存和固定 Store 路径不能直接作为工作区切换。产品明确限定主工作区与 2～5 共五个固定槽位、顶栏循环按钮、编号放在扩展名前，以及全部工作区管理配置保存在主 data.json。

### Decision

- 新增 `WorkspaceCatalog` / `WorkspaceSession`，保持每个编号 Store 的不可变文件路径和既有原子写入/version fence；切换时捕获实际 writer，不临时重命名或覆盖主文件。
- 数据、图片、宿主管理插件配置/Runtime/per-paper state 按编号独立；安装代码和 Native assembly cache 共享。界面卸载不等于业务删除。
- 主 data.json 独占 catalog，副工作区只通过主 Store 更新该节点。减少数量/禁用不删除文件。恢复较旧的主配置时，用 2～5 号仍可按正常启动规则读取的主文件或固定备份补全遗漏的成员（#461）。这一步只恢复目录项，进入时才打开副区；孤立的临时文件、图片或插件数据不足以识别一个工作区。
- 默认跟随主软件设置，保存副工作区独立偏好的设置快照，在运行时覆盖而不持久化继承值。跟随期间公共设置只读，避免隐式反写主工作区。
- 复用既有窗口恢复、胶囊生命周期和设置生效函数，完整切换采用新窗口/缓存代次；不复用同 ID 的旧工作区窗口。
- 工作区打开仅根据核心 JSON 的实际读取结果判断：可用则加载；格式损坏才回退到备份，备份也不可用则重建；权限、占用与 I/O 错误不触发重建。图片、插件与历史文件不拦截进入，损坏原件在覆盖前尽量保留，沿用存储层的图片引用保护。

### Why / Rejected

共享 LMDB 会迫使图片回收扫描其他工作区，并使相同编号缓存含义不明确；独立 LMDB 与独立 StateStore 保持引用边界一致。额外 workspaces.json、目录式工作区容器、常驻监听和每次保存维护全状态历史均不符合本功能的固定槽位设计。普通 ReloadData 的删除与覆盖语义保持不变，不把跨工作区切换伪装为一次外部导入。

### Evidence

- `src/WorkspaceModels.cs` / `src/WorkspaceCatalog.cs` / `src/StateStore.Workspaces.cs`。
- `src/AppController.Workspaces.cs` / `src/PaperBodyPluginDataStore.Workspaces.cs`。
- `src/PaperWindow.Workspaces.cs` / `src/AppController.Settings.WorkspacePage.cs`。
- `tests/PaperTodo.DataReloadChecks/WorkspaceChecks.cs`：存储/版本/继承及隔离 WPF 往返测试。
- `WorkspaceFieldScopes` 显式列出 `AppState` 字段归属，缺失分类不自动继承且在持久化检查中失败；保留现有设置跟随和旧字段迁移行为，避免新增内容或布局字段被静默共享。

---

## D-065 — DComp 视觉与 Win32 输入提交的非原子边界

**Status:** Accepted（接受已验证的历史教训；独立 native input owner 仍是 Deferred 候选）

### Context

#260 试图让 DComp 队列代理长期保留，以有限 HRGN 的 input HWND 保护真实可交互区域。#271 在真实 WPF/live surface/DComp 与跨进程 OS 点击中确认：UI 停顿时画面仍动，UI-owned 输入区域却停住，导致可见前沿漏点和旧空白位置误挡。#291 又比较独立 native owner 与同一应用样本依次推进视觉/输入两种路线。

这些问题涉及两个系统的实际生效时机，不能只靠逻辑几何相等、线程名称、Rendering 回调或提交返回判断。归档时主线不是该常驻双 HWND / HRGN 实现；本条不宣称当前所有输入路径已复现同一种错误，也不改变当前 ownership。

### Decision / Why

- 不把 `worker → UI-owned HWND → SetWindowRgn` 当作解除 UI 阻塞依赖的修法。历史受控停顿中 worker 第一次 region 更新都未返回；窗口仍依赖其 owner 消息泵。真正独立的 owner 必须自己拥有窗口与原生消息循环。
- 同一 QPC 样本、相同 easing 或同一个调用线程，不保证 DComp visual 与 Win32 HRGN 原子生效。#291 的 `Commit → HRGN` 出现 input-ahead，`Commit → DwmFlush → HRGN` 改成 visual-ahead，真实点击确认新可见区漏点、旧空白区误挡。所测“只改顺序/多加固定等待”方案已被否定；未来不同 authority/协议需新的证据，不能沿用这个同步假设。
- 独立 native owner 已证明可在 UI stall 时继续发布 region，后续真浏览也有分支整体改善，但仍有相位差、业务 UI 不响应和集成边界。它不是零帧差证明，更不是当前产品已采用的架构。
- UI 不可用时保持有限输入保护并丢弃无法及时交还的按下，可以避免漏给下层或迟到重放；这不等于业务点击成功。不能把 `absorbed` 当作完整交互通过。
- cover 可见时清除输入区域、隐藏/关闭、DPI/source generation 改变，须与真实窗口恢复共同考虑；单个环境失效用例通过不代表完整 handoff 已验证。D-009 / D-013 / D-014 的既有交接与命中边界不被撤销。

### Pitfalls / Evidence limits

#291 R4/R5 一度把 production-boundary 失败归因于 native timer/publication；R5 机制诊断已证明 timer 正常，后续纵向 A/B 进一步确认旧横向 gate 不符合 queue 固定 wall X 的几何。保留失败历史，但撤回“独立 owner timer 失效”的结论。

#271 窄原型只有一个有效动态像素 sample，最终路由正确不能升级为全程零误差。#291 真浏览对照不只差一个 commit，改善不能全部归因于 dedicated owner。历史 hosted desktop 采样保留为研究证据；遵守后续 D-057，不恢复一次性 DWM 截图工作流作为长期自动门槛。未验证的高刷新率/混合 DPI/完整交接不通过反复云端性能对照补成“通过”。

### Evidence

- [#271 双向输入实验](https://github.com/snownico0722/PaperTodo/actions/runs/34935212192)、[普通 worker 反例](https://github.com/snownico0722/PaperTodo/actions/runs/34941737943)、[独立 owner 窄原型](https://github.com/snownico0722/PaperTodo/pull/271#issuecomment-5677045821)。
- [#291 R2 提交顺序反例](https://github.com/snownico0722/PaperTodo/actions/runs/35484858423)、[纵向纠错 A/B](https://github.com/snownico0722/PaperTodo/actions/runs/35515667098)、[真浏览 A/B](https://github.com/snownico0722/PaperTodo/actions/runs/35545416312)。
- [固定实验源码](https://github.com/snownico0722/PaperTodo/blob/5aa796befa944b53bd0e1191ded2bd4fe89b0246/src/EdgeCapsuleQueueDedicatedInputOwner.cs)；[归档时主线的命中入口](https://github.com/snownico0722/PaperTodo/blob/f6041ca6b5ebd787a02aa8158c6e67660b421be0/src/EdgeCapsuleQueueProxyWindow.cs)。
- [E-019 详细归档](experiments/edge-retained-proxy-archive-20261104.md)：固定版本、原始数值、纠正顺序、未完成项与过期日志的证据边界。



## D-066 - Free queues extend existing direct manipulation

**Status:** Partially superseded. [D-067](#d-067---free-queue-masters-follow-queue-identity-2026-11-04) changes master ownership, [D-068](#d-068---free-queue-drops-preview-independent-placement-and-prefer-downward-insertion-2026-11-05) revises insertion and drop feedback, and [D-072](#d-072--ctrl-整队拖拽归属胶囊自由队列) changes Ctrl-dragging when free queues are disabled. For independent landing placement, see [D-069](#d-069---independent-landing-ghosts-consume-the-adjacent-gap-before-moving-neighbours-2026-11-05). The original choices are recorded below.

The optional queue instance id extends `(monitor, edge)` and reuses the existing start-margin dictionary. This selectively incorporates Just1ceCATT's PR #354 (`b77ffdba`): identity encoding, persistent key normalization, passive spacing, numeric shortcut ordering, UI registration, native Ctrl state and physical cursor sampling. It does not adopt that PR's magnet engine, global insertion solver, marker window or master/free exclusivity.

Ctrl selects the payload, never the floating phase. Whole queues first slide along the edge; only the existing horizontal threshold or crossing a monitor enters the pooled floating host. Single-member sorting remains unchanged until the capsule is detached beyond the queue threshold. Prepending preserves existing target positions by growing upward, appending retains the head, and interior insertion moves the suffix and only intersected neighbours. An invalid independent drop returns to its origin rather than searching for another free position.

The controller owns one queue-level input snapshot and a prospective membership/anchor plan, not another per-paper state machine. All placements use the existing coordinator and typed reducer/presenter. Release reevaluates the same policy as preview. No member identity is written while dragging. Cancellation clears transient feedback rather than restoring stale identities over external operations. The selected destination and explicitly displaced anchors are persisted, not passive hover/display offsets.

Free queues and the master are independent settings. A single master per live edge collects/restores all groups while preserving their identities and anchors. Its docked movement previews an edge-wide rigid translation without writing intermediate positions; its floating transfer preserves grouping rather than flattening the destination. Ctrl works without a master and also when free queues are disabled (the disabled-mode choice is superseded by D-072). Existing overflow remains unpaged.

The native drop feedback is driven by the existing drag callbacks and pooled host movement, not an additional polling timer. The transparent landing marker draws exactly one normal capsule silhouette regardless of how many members Ctrl carries, using the visible target master's width only when the destination is collapsed. In free-queue mode the marker alone previews the prospective destination: unaffected queues and their masters do not shift with pointer movement. The actual local insertion and collision displacement happen on release. The final release samples the physical pointer before committing. The floating cover is established before peers retract; peers return via the existing placement/retraction transitions.


## D-067 - Free-queue masters follow queue identity (2026-11-04)

**Status:** Accepted

### Decision

When free queues are enabled, every non-empty independent queue owns its own master capsule. Clicking a master retracts only its members; moving it adjusts only its queue anchor; floating it transfers only its queue. Merging into another queue retains the destination master's identity, position and collapse choice, and retires the empty source master. Disabling free queues keeps the legacy one-master-per-physical-edge behavior.

### Why

Free queue identities already exist, so a side-wide master made independent groups behave as one for collapse and movement. The existing `MasterCapsuleWindow`, coordinator slots, identity keys, drag host and insertion policy suffice; no additional window type or master hierarchy is needed.

### Consequences

Collapse state and master lookup are keyed by the same queue instance identity as papers and saved anchors. Temporarily disabling free queues retains each instance's collapse choice, just as it retains its grouping and position. Each queue reserves its own master slot; when collapsed, only its visible master occupies space and accepts a merge. The invisible area where expanded members used to appear is never a hit target. This applies equally to master dragging and Ctrl whole-queue dragging. A collapsed-target merge appends members, keeps the target master and collapse choice, and previews over that one visible slot. Passive collision spacing still remains display-only. Previous side-wide collection semantics in D-066 are superseded by this decision; its direct-manipulation and no-global-solver rules remain accepted.

### Evidence

- `src/AppController.cs`, `src/AppController.EdgeCapsuleFreeQueueMaster.cs`, `src/AppController.EdgeCapsuleFreeQueues.cs` and `src/MasterCapsuleWindow.cs`.
- PR #400 (superseding the master-ownership choice in D-066).



## D-068 - Free-queue drops preview independent placement and prefer downward insertion (2026-11-05)

**Status:** Accepted for downward insertion and shared preview/commit. Independent positioning is superseded by D-069. Supersedes D-066's upward prepend and insertion-only feedback choices; D-067's per-queue master ownership remains unchanged.

### Context

Dropping an independent group above another group already displaced the lower group on release, but omitted that displacement and the independent landing marker during dragging. Inserting into the first member slot also lifted the head while the other slots pushed their suffix down, so adjacent slots behaved inconsistently despite enough space below.

### Decision

All accepted free-queue placements preview the same local displacement used on release. An independent landing stack includes its own master; a merge previews only the carried members under the destination master. All insertion slots prefer downward displacement, lifting the merged queue only by the space missing below it. Oversized queues retain the existing unpaged, first-slot-visible rule. Ctrl and direct master dragging share this behavior in docked and floating phases. The preview cache compares the drop kind and displaced queue positions as well as the slot, so changing edges or independent positions restores the previous preview without accumulating movement.

The existing anchor conversion also covers independent drops, preserving the chosen spatial order when saved preferences differ from displayed positions. No new persistence format, window type, timer or global free-space search is introduced. Cancellation still restores the resting layout without writing anchors.

### Evidence

- `EdgeCapsuleFreeQueuePolicy.Insert`, `PreviewFreeQueueDropSlot`, `BuildFreeQueueDropAnchors` and the native/master drag paths.
- `NativeFreeQueuePolicyChecks` and `NativeFreeQueueReviewChecks`: first/interior slots with room below and near the bottom, independent-group ghosts, cancellation, release and saved-position reconstruction.

## D-069 - Independent landing ghosts consume the adjacent gap before moving neighbours (2026-11-05)

**Status:** Accepted. Supersedes D-068's pointer-following independent collision displacement; its downward insertion and shared preview/commit remain accepted.

### Context

Reserving the entire carried block at every pointer height pushed a prospective target away before the held capsule reached its merge entrance. The neighbouring queue then returned when insertion replaced independent placement. Keeping the full block as the docked Ctrl hit probe also let its tail trigger a merge ahead of the held capsule.

### Decision

The held capsule selects a merge in both docked and floating free-queue drags. For independent placement, the existing drop policy fits the landing stack into the immediately selected gap: above a neighbour the ghost moves upward first, and below one it clears that neighbour's tail. Only a gap's missing space displaces neighbours, by one fixed amount calculated from resting geometry. Leaving that gap restores its previewed displacement. Work-area clamping and unpaged oversized queues remain unchanged; legacy Ctrl placement is unchanged. The selected landing, not the raw pointer height, is committed through the existing anchor conversion.

The same passive ghost window distinguishes an independent stack's short master from its ordinary members, including compact masters and either screen edge. A folded source shows only its short master; merging shows members only. No timer, extra preview state machine, global free-space search or persistence format is added.

### Why

The preview should show an available landing rather than make a target continuously retreat. Using the adjacent resting gap gives stable feedback without feeding last frame's temporary displacement into the next calculation.

### Evidence

- `EdgeCapsuleFreeQueuePolicy.Place`, `EvaluateNativeEdgeQueueDrop`, `PreviewFreeQueueDropSlot` and `EdgeCapsuleQueueDropGhost.ShowAt`.
- `NativeFreeQueuePolicyChecks` and `NativeFreeQueueReviewChecks`: continuous approach, enough/insufficient top space, below/merge/return, actual ghost widths, cancellation, release and persisted anchor reconstruction.


## D-070 — 完整快照恢复顺序与显式重建 (2026-11-05)

**Status:** Accepted

### Context

原先主文件及固定备份损坏后可能在未获得明确同意时初始化空工作区，用户也无法直接选择已有历史备份；临时写入可能保存了比固定备份更新的完整数据。

### Decision

健康主文件优先于健康固定备份；只有二者不可用时才检查完整的写入临时文件与孤立临时文件，按修改时间选最新完整来源，不拼接不同版本。所有自动来源不可用时寻找当前工作区最近的有效历史 ZIP；恢复历史或清空当前编号必须由用户明确选择，关闭提示不表示同意。真正全新、没有旧核心文件的工作区仍自动创建。读取占用、权限等故障不能当作损坏；固定备份读不到时仅由用户选择重试或明确重建，不自动绕过故障搜索更深来源。历史恢复确认前暂停本进程的历史备份计时器并等待已运行的一轮结束，提交或放弃后恢复，不引入长期固定归档。恢复仍使用现有原子写入、提交前来源验证及提交复读；恢复范围限核心 JSON，不恢复图片或插件数据。设置跟随只读已提交的健康主文件，不隐式触发主区恢复。

### Why

让日常启动尽可能自动恢复完整数据，同时把不可逆的数据损失决定留给用户；不引入第二套文件数据库、碎片拼接或无限重试。

### 主工作区缺少全部核心文件

主工作区的 `data.json`、`data.backup.json` 和写入临时文件（含孤立临时文件）均不存在时，按新工作区启动。即使历史 ZIP 或 `note-assets.lmdb` 仍在，也沿用空工作区初始化和常规图片清理。若图片没有其他受保护的引用，启动清理可能删除库中全部图片，之后即使从 ZIP 手动还原正文也找不回这些图片。项目接受这一后果，不为此场景增加恢复提示或暂停清理。

## D-071 — 有界冲突归档与孤立临时文件生命周期 (2026-11-05)

**Status:** Accepted

### Context

三方合并留下成对的原件与差异记录；长期无限保留没有用户价值。临时文件若在正式文件损坏时被抢先清理，可能失去最后一份完整快照。

### Decision

只对通过校验的完整冲突记录计数，按时间保留最近五组；不再叠加保留天数门槛，不自动生成新的永久救援副本。健康主文件且没有待完成恢复时，才清理本工作区的孤立主数据及备份临时文件；失败不推翻正常保存。固定临时路径要复用时，先移动保存仍不同于已提交数据的完整候选，移动失败不得直接截断。主文件损坏或缺失时不执行孤立临时清理。

### Why

只为可恢复的数据支付存储与代码成本，保留真实的未提交快照而不积累无界防御文件。


## D-072 — Ctrl 整队拖拽归属胶囊自由队列

**Status:** Accepted; supersedes D-066 only for Ctrl while free queues are disabled.

**Context / Decision:** Ctrl 整队搬运属于可选的胶囊自由队列功能。关闭后，普通胶囊上的 Ctrl 与普通单颗拖动相同；整侧队列仍由主胶囊搬运。主胶囊保留独立的队列迁移事务，所有模式的浮动移动均刷新同一投影窗口。

**Why:** 功能关闭时不留下另一条隐含整队操作；保留主胶囊和真实纸片各自的状态归属，不为统一手势重建呈现或落位系统。

**Evidence:** `PaperWindow.NativeQueueInteraction.LatchNativeQueueControl`、`AppController.BeginNativeEdgeQueueDrag`、`MasterCapsuleWindow.OnFloatingDragHostLocationChanged`。

---

## D-073 — 默认纸片缩放不再对整块 WPF 内容实时做阴影模糊（2026-11-05；2026-11-18 归档）

**Status:** Accepted（主线采用 PR #386 的预计算高斯九宫格；PR #307 五层软边环仅保留为对照历史）

### Context / Root cause

默认 Paper 皮肤拖动改变窗口大小时，即使是空纸片，也曾出现明显的 CPU 占用和缩放节拍恶化。最初怀疑布局、`SkinBorder` 几何重建与整容器 `DropShadowEffect`，不在未采样时把其中任何一项直接定为根因。

2026-09-24 在同一个默认 paper HWND 上做了原有阴影 / 完全无阴影的同窗 A/B：GitHub Windows Server runner 的 `DragFullWindows=false` 使真实鼠标拖边框只产生一次最终尺寸变化，所以基准使用**相同的 160 步 `SetWindowPos` 原生尺寸轨迹**，仍经过 WPF 布局、重绘、Effect 与 DWM，但不把它描述成真人鼠标拖拽。三轮交替采样中，进程 CPU 中位数 **10968.75 → 1468.75 ms（-86.61%）**，缩放消息间隔 P95 中位数 **35.07 → 14.11 ms（-59.76%）**；两侧均有 160 次 Layout，默认 Paper 的 `SkinBorder` 几何重建均为 0。至此可将整块 `DropShadowEffect` 判断为**该受控连续缩放路径的主要瓶颈**，而不是继续归因于几何反复重建。[原始诊断 run](https://github.com/snownico0722/PaperTodo/actions/runs/35968460608)。

### Decision

主线于 2026-11-05 合并 [PR #386](https://github.com/snownico0722/PaperTodo/pull/386)：默认 `paper` 皮肤的普通浮动纸片及其普通胶囊，使用**预计算高斯 Alpha 九宫格阴影**，不再给整个 paper chrome 挂 `DropShadowEffect`。

- `NineSlicePaperShadow` 为指定模糊、偏移、透明度、圆角、DPI 与胶囊形态预先生成高斯遮罩，冻结并缓存八块角/边切片；窗口缩放只拉伸直边，四角不重复模糊，也不绘制会覆盖正文的中心切片。现有 8-DIP 透明留白内绘制，不增加 HWND、后台调度或整窗截图缓存。
- 折叠/展开仍连续插值真实 WPF 圆角；阴影贴图圆角复用 12/14/16 DIP 三档模板，以避免动画每帧制造冷缓存。胶囊使用适配短形态的独立配方；按 DPI 与配方复用，不把阴影位图当成随窗口尺寸变化的整窗缓存。
- Snap／最大化继续抑制外围阴影；原生材质与其他皮肤遵循各自现有绘制路径，不把默认 Paper 的优化无限扩张到所有窗口。切皮肤只更新阴影配方，不重写形态动画拥有的 `Margin` / `CornerRadius`；“隐藏外轮廓”只影响描边，不应把阴影一起隐藏。

### Why / A/B trade-off

[PR #307](https://github.com/snownico0722/PaperTodo/pull/307) 先用最多五层轻量圆角软边环证实：无需整窗模糊便能大幅降低缩放开销，并修复了皮肤切换覆盖动画几何、隐藏外轮廓时丢失阴影等边界；但 **#307 最终关闭且未合并**。后续 #386 独立建立在 `main` 上，用保留高斯柔和边缘的九宫格方案替代五层环，最终合并。以下是 #386 记录的**另一轮同窗四模式、160 步轨迹**对照（不是与 9 月结果跨运行拼接）：

| 方案 | 进程 CPU 中位数 | 缩放消息间隔 P95 中位数 | DWM CPU 中位数 |
| --- | ---: | ---: | ---: |
| 原版整块 WPF `DropShadowEffect` | 8656 ms | 30.02 ms | 484 ms |
| #307 五层软边环 | 1547 ms | 14.04 ms | 281 ms |
| **#386 预计算高斯九宫格（采用）** | **1438 ms** | **14.03 ms** | **328 ms** |
| 完全无阴影 | 1172 ms | 13.58 ms | 422 ms |

相对旧 Effect，九宫格在此基准下进程 CPU **-83.4%**、消息间隔 P95 **-53.3%**。与五层环相比，CPU 中位数虽低约 7.1%，但轮次波动明显、P95 近似，**不能断言九宫格稳定更快**；采用它还考虑高斯阴影的视觉外观以及可复用的边/角模板。[四模式原始 CI](https://github.com/snownico0722/PaperTodo/actions/runs/41667076571)、[PR #386 原始记录](https://github.com/snownico0722/PaperTodo/pull/386#issuecomment-6608512896)。

### Pitfalls / Verification boundary

- 整窗 `BitmapCache` 不是等价替代：尺寸持续变化时缓存可能频繁失效或重新栅格化；要缓存的是**与窗口宽高解耦的阴影配方和角/边素材**，不是整张可变尺寸的纸。
- 冷缓存成本也要测。#386 曾观察到 0.5 DIP 一档的模板随圆角动画反复冷生成；改为 12/14/16 DIP 后，重复动画不再持续产生新模板。贴图离散并不意味着纸片真正的圆角动画离散。
- 合并后的 [PR #407](https://github.com/snownico0722/PaperTodo/pull/407) 对 100%、125%、150%、200% DPI 的八切片接缝、窄纸片、普通胶囊、收展过渡及 8-DIP gutter 的 Alpha 做了离屏 WPF 像素回归；它**不能代替** Windows 桌面、HDR、真实混合 DPI 和用户手动持续缩放的视觉验收。
- 基准的 CPU 毫秒和消息间隔 P95 不等于真实拖拽 FPS；DWM CPU 不等于 GPU 占用或 GPU Present 时间。不要把 -83.4% 当作整体软件 CPU 降幅，也不要以跑分推断所有皮肤均已优化。
- 一次性四模式性能基准、临时 CI 和诊断绘制已从最终产品 diff 删除；历史可从 PR / Actions 追溯。后续若要修改该路径，优先保持轻量阴影、切肤/收展 ownership 和多 DPI 接缝的正式行为保护。

### Evidence

- 现行实现：`src/NineSlicePaperShadow.cs`、`src/PaperChromeBorder.NineSliceShadow.cs`、`src/PaperChromeBorder.cs`、`src/PaperWindow.cs`、`src/SkinBorder.cs`。
- 正式回归：`tests/PaperTodo.MicaChecks/MaterialPresentationChecks.cs`、`tests/PaperTodo.MicaChecks/NineSliceShadowSeamChecks.cs`。
- 历史排查：Issue [#36](https://github.com/snownico0722/PaperTodo/issues/36)；未合并的实验 [#307](https://github.com/snownico0722/PaperTodo/pull/307)；主线实现 [#386](https://github.com/snownico0722/PaperTodo/pull/386)；多 DPI 补测 [#407](https://github.com/snownico0722/PaperTodo/pull/407)。

---

## D-074 — 背景偏好并入工作区设置

**Status:** Accepted

**Context:** [PR #270](https://github.com/snownico0722/PaperTodo/pull/270) 把混色与位置存到用户级目录，以避免在 EXE 旁写标记文件。便携版整目录复制时会漏掉这些偏好，同一 Windows 用户下的不同程序目录也会共用设置。

**Decision:** 背景混色、拉伸与位置交给 `AppState` 和 `StateStore`，随工作区配置一起保存、备份和迁移。旧的单独偏好无需导入。

**Evidence:** `src/Models.cs`、`src/AppController.SettingsApi.Catalog.cs`、[PR #481](https://github.com/snownico0722/PaperTodo/pull/481)。

---

## D-075 — 用纸片底边浮层承载插件底栏

**Status:** Accepted

### Decision

待办和笔记共用原比例控件风格的浮层。布局由宿主负责。插件声明目标类型（待办、笔记或两者），自行决定向哪些匹配纸片发布轻量项。用户只在插件管理启停整个插件。排序控制摆放，优先级控制空间不足时的取舍。两侧撞上时合并到右侧，无法保留的项目由非交互省略号提示。

### Why

底栏能给已有笔记和待办补充上下文状态和操作，保留完整正文空间和已有编辑交互。同一个 provider Runtime 处理当前工作区内全部匹配纸片；无需为每张纸片做选择，也不把插件绑定写入纸片。多个 provider 独立发布和撤回自己的贡献。顶栏和快捷键继续由它们原有的纸片归属条件控制。

### Evidence

- `src/PaperBottomBarLayout.cs`、`src/PaperWindow.PluginBottomBar.cs`、`src/AppController.PluginBottomBar.cs`。
- `tests/PaperTodo.LifecycleChecks/PaperBottomBarChecks.cs`、`plugin-samples/PaperTodo.Plugin.BottomBarWeb/`。

---

## D-076 — 可编辑无限工作台与单正文租借

**Status:** Superseded by D-078（保留 paper 和 session 的单正文归属，内容与关系范围转由 D-078 约束）。

### Context

新的交互目标是在同一空间内俯瞰多个工作区，并在当前工作区长期直接工作；强自动整理代替用户手工维护大量位置，不增加项目中心或另一套内容管理制度。

### Decision / Why

使用普通全屏 WPF 工作台，继续保留原桌面纸片模式。当前工作区租借原有正文 visual，而不是复制可写 ViewModel 或插件会话；其他工作区只读预览。这样正文、撤销和插件生命周期保持唯一 owner，代价是必须明确迁移输入根、焦点和关闭时的交接。

选择 .NET MSAGL 的关系布局与路由算法，不引入 Java/JavaScript 布局运行时。产品所需的增量稳定性、用户位置偏好和硬锁定由独立几何层处理，不把第三方算法的交互参数当作这些承诺。通常新增纸片保留无冲突旧位置；整体整理才主动重排，硬锁定冲突明确反馈。

虚线区域表达自动布局的关系邻域，而非内容归属；跨工作区查看不迁移纸片。关联仅采用既有待办条目到纸片的绑定，直接从纸片菜单选择具体待办条目并调用原生绑定逻辑，不引入任意纸片之间的新关联模型。采用标题栏直接拖动（无位移不生成撤销或重排）、双击改名；纸片左下角眼睛仅作为桌面可见状态指示，不具有命中区域或点击行为。搜索框与双击改名输入使用设置页「外部打开后缀」的圆角透明输入框样式。浮动顶栏左侧布局、中央搜索、右侧新建与缩放，不提供冗余的当前/全部工作区取景按钮。单击正文临时聚焦放大，点击空白画布返回进入聚焦前的视角；全部使用原相机变换，不写入纸片位置。工作台 UI 采用 `Theme` 语义画刷并支持热更新；全局搜索遍历核心笔记和待办的完整文本，预览仅用于卡片摘要。工作台坐标属于本地空间元数据，与原窗口坐标分离。切换到其他应用不会关闭工作台；主动退出时归还正文并恢复主胶囊。模式无需绑定系统壁纸层；没有建立第二套全局写入或插件运行时。

### Evidence

- `src/Workbench/WorkbenchLayoutEngine.cs`、`WorkbenchState.cs`、`WorkbenchWindow.cs`。
- `src/PaperWindow.Workbench.cs`、`src/AppController.Workbench.cs`、`src/StateStore.Workbench.cs`。
- `tests/PaperTodo.WorkbenchLayoutChecks` 与 `tests/PaperTodo.LifecycleChecks/Workbench`：几何约束、单正文身份、桌面还原和工作区切换隔离。
- 算法来源：https://github.com/microsoft/automatic-graph-layout；备选评估：https://eclipse.dev/elk/reference/algorithms/org-eclipse-elk-layered.html。

## D-077 — 可编辑灵感空间与单正文租借

**Status:** Superseded by D-078（内容归属与关系范围）；单正文租借和 paper/session ownership 继续有效。

### Context

新的交互目标是在同一空间内俯瞰多个工作区，并在当前工作区长期直接工作；强自动整理代替用户手工维护大量位置，不增加项目中心或另一套内容管理制度。

### Decision / Why

使用普通全屏 WPF 灵感空间，继续保留原桌面纸片模式。当前工作区租借原有正文 visual，而不是复制可写 ViewModel 或插件会话；其他工作区只读预览。这样正文、撤销和插件生命周期保持唯一 owner，代价是必须明确迁移输入根、焦点和关闭时的交接。

选择 .NET MSAGL 的关系布局与路由算法，不引入 Java/JavaScript 布局运行时。产品所需的增量稳定性、用户位置偏好和硬锁定由独立几何层处理，不把第三方算法的交互参数当作这些承诺。通常新增纸片保留无冲突旧位置；整体整理才主动重排，硬锁定冲突明确反馈。

虚线区域表达自动布局的关系邻域，而非内容归属；跨工作区查看不迁移纸片。关联仅采用既有待办条目到纸片的绑定，直接从纸片菜单选择具体待办条目并调用原生绑定逻辑，不引入任意纸片之间的新关联模型。采用标题栏直接拖动（无位移不生成撤销或重排）、双击改名；纸片左下角眼睛仅作为桌面可见状态指示，不具有命中区域或点击行为。搜索框与双击改名输入使用设置页「外部打开后缀」的圆角透明输入框样式。浮动顶栏左侧布局、中央搜索、右侧新建与缩放，不提供冗余的当前/全部工作区取景按钮。单击正文临时聚焦放大，点击空白灵感空间返回进入聚焦前的视角；全部使用原相机变换，不写入纸片位置。灵感空间 UI 采用 `Theme` 语义画刷并支持热更新；全局搜索遍历核心笔记和待办的完整文本，预览仅用于卡片摘要。灵感空间坐标属于本地空间元数据，与原窗口坐标分离。切换到其他应用不会关闭灵感空间；主动退出时归还正文并恢复主胶囊。模式无需绑定系统壁纸层；没有建立第二套全局写入或插件运行时。

### Evidence

- `src/Workbench/WorkbenchLayoutEngine.cs`、`WorkbenchState.cs`、`WorkbenchWindow.cs`。
- `src/PaperWindow.Workbench.cs`、`src/AppController.Workbench.cs`、`src/StateStore.Workbench.cs`。
- `tests/PaperTodo.WorkbenchLayoutChecks` 与 `tests/PaperTodo.LifecycleChecks/Workbench`：几何约束、单正文身份、桌面还原和工作区切换隔离。
- 算法来源：https://github.com/microsoft/automatic-graph-layout；备选评估：https://eclipse.dev/elk/reference/algorithms/org-eclipse-elk-layered.html。

## D-078 — 灵感空间素材 Note、手动分组与跨纸内容搬运

**Status:** Accepted；扩展 D-077 的灵感空间内容与关系范围，保留普通纸片的单正文 ownership。

### Context

最初灵感空间只整理已有纸片，布局另存 `AppState.Workbench`，关系限于待办条目绑定。随后确定的新需求包括把外部素材直接放进灵感空间、快速编辑导图节点、手动成组以及在纸片间拆分和合并内容。只有位置和自动关系布局已不足以承载这些操作；新内容仍需明确的保存归属，并能在离开灵感空间后找到和编辑。

### Decision

- 每个工作区用一张初始名为「灵感空间素材」的内置 Note 持有 `WorkspaceMaterialsDocument`。素材项保存唯一正文，布局保存纸片/素材的位置、组和连线；普通纸片正文不复制进素材 Note。归属独立于标题，素材 Note 不再作为自身灵感空间中的卡片。
- 旧布局在加载规范化时迁入该 Note，继续通过 `StateStore` 保存。素材图片使用现有图片库与引用保护；文件/文件夹保留原路径，不隐式复制文件或随卡片删除原文件。
- 素材笔记采用直接编辑素材项的列表；搜索、外部读取和导出按需生成只读 Markdown 投影。通用 `notes.write` 拒绝该结构化 Note，专用界面直接编辑素材项与说明，避免外部读后回写造成重复正文。普通 Note 继续租借原编辑器，不能把生成的汇总正文与素材项都变成可写来源。
- 手动组属于灵感空间布局，可整体移动、折叠和临时只看这一组，不改变桌面窗口或胶囊队列。自由连线和导图分支属于视觉关系，不复用待办完成或窗口绑定语义。
- 同类型普通纸片之间的搬运先校验、后一次提交两侧变化。原生编辑撤销栈保留共享事务边界；两侧同时回到边界后才共同撤销/重做，避免单侧撤销把已移动内容复制回来。保留搬运前的历史和留空的原纸片。

### Why / Consequences

素材 Note 给灵感空间新内容提供普通笔记入口和统一保存位置，同时让每张图片、每段文字和每个节点继续独立摆放。用结构化素材项保存正文与布局能保留稳定 ID、自由连接和独立编辑；代价是素材 Note 需要专用列表及只读导出投影，不能直接把普通 Markdown 文本当成可任意回写的等价表示。跨纸搬运牵涉两份既有编辑历史，共享边界比清空历史或仅撤销一侧更符合移动语义；后续编辑须先按各自历史撤回，才能跨过该边界。永久删除、外部正文替换或重载已经破坏原生历史时，单纯移除共享标记会使另一侧单独撤销并重复内容；因此结束涉及纸片的相连历史，同时移除灵感空间搬运记录，保留无关编辑与布局历史。

### Evidence

- `src/Workbench/WorkspaceMaterials.cs`、`WorkspaceMaterialsDocument.cs`、`WorkbenchState.cs`：归属、迁移、素材与空间元数据。
- `src/AppController.WorkspaceMaterials.cs`、`src/PaperWindow.WorkspaceMaterials.cs`：导入、素材编辑与笔记入口。
- `src/Workbench/WorkbenchWindow.Selection.cs`、`WorkbenchWindow.Materials.cs`：手动组、节点与自由连线。
- `src/Workbench/WorkbenchContentTransfer.cs`、`src/AppController.WorkbenchTransfer.cs`、`src/PaperWindow.WorkbenchTransfer.cs`：两侧校验、提交与撤销边界。
- `tests/PaperTodo.WorkbenchLayoutChecks`、`tests/PaperTodo.LifecycleChecks/Workbench`、`tests/PaperTodo.DataReloadChecks/WorkspaceMaterialsChecks.cs`：模型、交互与持久化回归。

# PaperTodo 架构

> 本文记录 **PaperTodo 当前已核实的技术选型、职责、数据流与运行边界**，不自行定义或授权产品需求。
>
> - 它回答“系统现在如何组织、各层由谁负责、哪些已验证的技术边界需要保留”；产品要求须有独立的确认来源。
> - 它不是代码目录、历史日志、PR 复盘或未来路线草案；任务入口与阅读顺序见 [`AGENTS.md`](../AGENTS.md)，历史取舍和踩坑见 [`DECISIONS.md`](DECISIONS.md)。
> - 代码和可观察行为用于核对实现事实；产品要求按用户明确要求及已确认决策核对。本文或旧测试不能反过来证明用户要求保留某个行为。文档冲突按证据修正，不靠追加例外维持旧叙述。

## 1. 架构目标与当前方向

PaperTodo 是 Windows 桌面“纸片”应用。当前技术路线围绕几个长期方向组织：

- **paper 是主要对象和交互边界。** Todo、Markdown/Note、插件正文和 Edge Capsule 都围绕 `PaperData` / `PaperWindow` 组合；应用级能力由 `AppController` 协调，而不是默认把所有行为收束成一个中心主界面。
- **每个职责尽量只有一个 authority。** 状态、几何、队列 placement、presentation、持久化和外部 mutation 不各自复制第二套“近似真相”。
- **复杂 UI 状态优先走显式状态与单通道 reconcile。** Edge Capsule 使用 Intent → Reducer → Presenter；窗口和 controller 不通过并行 bool/临时 setter 绕过它。
- **WPF 是主 UI / shape owner，native/DirectComposition 只承担确有必要的 Windows 边界能力。** 不把 compositor 扩成第二套 UI renderer。
- **插件贡献内容/动作意图，宿主持有产品 chrome 与关键生命周期 authority。** Capsule、Edge Mini、Top Bar 都沿用这一方向；插件不能因为获得扩展点就接管 PaperWindow、Edge HWND 或顶栏 WPF tree。
- **持久化按数据生命周期和失败语义分域。** 核心状态、图片资产、插件状态分别由各自 store 管理；破坏性恢复/回收采用保守策略。
- **失败尽量留在受影响的范围内。** 功能不支持、资源缺失或操作失败时，优先保留已有数据和仍可用的功能。能独立完成的部分继续完成，无法安全提交的部分保留原状，并在结果发生变化时给出清楚的反馈。
- **当前 Architecture 只记录已经确立的方向。** 未确认的未来方案、实验候选和一次性 workaround 不写成当前架构。

技术基础：

- .NET 10，目标 `net10.0-windows10.0.17763.0`。
- WPF 是主 UI；Windows Forms 只作为兼容依赖。
- 进程 DPI 策略：`PerMonitorV2,PerMonitor`。
- 主项目入口为根目录 `PaperTodo.csproj`。

## 2. 系统形态与 ownership

正常 GUI 模式由 `App` 建立一个单实例 WPF 主宿主；`AppController` 是应用级协调器。相同的 `PaperTodo.exe` 还支持独立 `--mcp` bridge 和 `--import-note-image` 单次图片导入模式，两者在 GUI 单实例协议之前分流，不拥有第二份 `AppState`。

高层关系：

```text
PaperTodo.exe
├─ --mcp
│   └─ McpBridge
│       └─ stdio MCP ↔ GUI-side MCP runtime
└─ GUI App
    └─ AppController
        ├─ AppState / StateStore
        ├─ NoteImageStore (LMDB)
        ├─ PaperBodyPluginRegistry / PaperBodyPluginDataStore
        ├─ PaperCommandService
        ├─ plugin Runtime[providerId] → logical Paper instances / Global Top Bar
        ├─ paper Top Bar session registry
        ├─ PaperWindow[paperId]
        │   ├─ paper shell / Todo / built-in Note
        │   ├─ PaperBodyHost
        │   ├─ host-owned Top Bar renderer
        │   └─ EdgeCapsulePresenter + EdgeCapsuleHost
        ├─ MasterCapsuleWindow[queue]
        ├─ EdgeCapsuleDragWindow (process-global pooled host)
        ├─ tray / hotkeys / reminders / fullscreen runtime
        └─ edge queue coordination / preview session / visual transaction /
           DirectComposition proxy lifecycle
```

主要 authority：

| 领域 | 当前 authority | 结构性职责 |
| --- | --- | --- |
| GUI 启动与进程生命周期 | `App` + `SingleInstanceHelper` | GUI 单实例、启动命令转发、全局异常边界、创建 `AppController` |
| 应用级业务协调 | `AppController` | `AppState`、窗口集合、保存调度、托盘、全局 runtime、跨纸片协调 |
| 核心持久化 | `StateStore` | `data.json` / backup 的加载、恢复和版本化写入 |
| 图片资产 | `NoteImageStore` | LMDB 生命周期、串行访问、图片编号、缓存和回收 |
| 插件状态 | `PaperBodyPluginDataStore` | provider settings、provider Runtime state 与 per-paper frontend state 的独立读写 |
| 外部 Paper/Todo/Note 命令 | `PaperCommandService` | 插件/MCP 共用的验证、mutation、同步提交/回滚和事件发布 |
| 单纸片 UI | `PaperWindow` | paper WPF shell、普通交互、provider 选择、子系统适配 |
| paper-body session | `PaperBodyHost` | 当前 `IPaperBodySession` 的 attach / invoke / commit / dispose |
| plugin Runtime | `AppController.PluginRuntime` | 每 provider 最多一个后端 Runtime；0→1 张实体插件 Paper 时启动、1→0 时释放，按 `paperId` 管理逻辑实例、后端 state、长期 presentation、Global Top Bar/Shortcuts、Todo actions、Top Bar labels 与 Workspace |
| 插件发现与合同 | `PaperBodyPluginRegistry` | builtin / Native / Web provider 发现、校验、激活 |
| 插件 Top Bar 注册 | `AppController.PluginTopBar` | Paper session action 与 Runtime Global action 的分域注册、输入校验 |
| 插件 Top Bar 绘制 | `PaperWindow.PluginTopBar` | 宿主按钮、字符/SVG 图标、主题/字体/响应式与 suppression reconcile |
| Edge 单纸片业务状态 | `EdgeCapsuleReducer` + `EdgeCapsuleModel` | 单纸片 typed intent 到完整 model 的原子变化 |
| Edge 单纸片呈现 | `EdgeCapsulePresenter` | desired model、target plan、transition、applied frame、reconcile |
| Edge 队列级协调 | `AppController` edge partials | preview owner/corridor、arrange、visual transaction、proxy lifecycle |
| Edge 队列 placement | `EdgeCapsuleQueueCoordinator` | queue index、master offset、slot count |
| Edge 物理几何 | `EdgeCapsuleGeometry` | monitor/edge/DIP 到 wall-pinned physical rectangles |
| docked Edge surface | `EdgeCapsuleHost` | 每纸片 bounded HWND 和完整 WPF visual tree |
| 同队列 compositor translation | `EdgeCapsuleQueueCompositionProxy` | live HWND surface 的 X/Y translation 与 visual-authority handoff |
| floating drag | `EdgeCapsuleDragWindow` | 独立 floating pill HWND |
| 同 Dispatcher 动画节拍 | `EdgeCapsuleFrameScheduler` + `EdgeCapsuleRenderDemand` | Rendering 唯一推进、共享 pointer/time sample、按组更新屏障；demand 只拥有就绪组的请求截止与取消 |

## 3. 进程与运行时边界

### 3.1 GUI 单实例

正常 GUI 启动使用 `SingleInstanceHelper` 的 Mutex + named pipe。只有主 GUI 实例建立 `AppController`；后续 GUI 启动只把参数转发给主实例后退出。每个连接传一行命令，编码后的上限为 512 KiB（含可选的 `RESULT ` 前缀）。主实例丢弃超限命令后继续接受连接。

`AppController` 尚未完成启动时收到的单实例命令先排队，待 controller 可用后再执行。普通纸片窗口全部关闭不等于退出应用，进程使用显式 shutdown 生命周期。

启动恢复以 Windows 当前报告的显示器拓扑为准。普通纸片如果坐标本身有效、但启动瞬间不属于任何已报告显示器，只做一次很短的一次性宽限：其他纸片先正常恢复，宽限后刷新一次显示器事实，再决定保留原坐标还是执行既有离屏救援；不恢复 150ms 轮询、5 秒等待或第二套拓扑状态机。Edge Host 和其余可见纸片按当前拓扑恢复。`AppController.StartupPrewarm` 先等待既有 Markdown 预热队列的首轮完成，再在 UI Dispatcher 的低优先级短批次补建折叠纸片的完整 Shell；提前展开仍由 `EnsureShellBuilt` 当场完成所选纸片，不另建备用路径。Shell 完成 Task 供插件 startupPaper 等待，不使用 Shell-ready 轮询；插件初始化本身仍在 idle 阶段，不同步阻挡 StartAsync 返回。DComp 与拖拽的一次性可选预热保留，但不排在启动主流程返回之前。

用户主动退出先提交当前编辑、完成同步核心保存并确认当前脏插件数据已落盘；失败则取消退出并保留可编辑运行态，成功后才撤下可见 surface；撤下界面不改变持久化 IsVisible。WPF/插件 UI 仍由原 Dispatcher 释放，脚本进程的停止请求和限时等待在非 UI 任务中并发执行，与界面清理重叠，最终统一等待完成。退出不为即将销毁的图片缓存执行额外回收，也不重复提交已由 controller 保存的编辑内容。普通主实例退出在已停止 owned work 后调用 `Application.Shutdown` 并让 Dispatcher 完成 `App.OnExit`、单实例监听和应用资源清理，不再紧接着调用 `Environment.Exit` 截断 WPF 生命周期；崩溃边界和次实例转发退出保持独立。

### 独立文件工作台

`--studio --standalone [--file <path>]` 在正常 GUI 的 Mutex 和 `AppController` 创建之前分流，使用独立的 Mutex/命名管道，允许与正常 PaperTodo 同时运行。进程只有一个 `StandaloneStudioWindow` 和一个 `StandaloneStudioDocument`；重复启动只唤醒窗口并排队处理文件请求，窗口关闭即退出。文件路径在发起进程中转为绝对路径，模态打开/保存期间不会阻塞后续管道接收。

普通工作台与独立工作台共享 `MarkdownTextBox`、`StudioMarkdownToolbar` 和 `StudioIcons`，分别拥有外围生命周期。独立文档不是 `PaperData`，不创建隐藏纸片、工作区、提醒、插件、MCP 或后台备份。`.md` 使用现有语义编辑/渲染；`.txt` 和 `.html` / `.htm` 使用同一控件编辑原始文字，不运行 Markdown 转 HTML 导出。文件来源保留可识别的编码、BOM 与原有换行；新文件默认 UTF-8。打开候选先读取，替换确认后安装；保存使用现有通用原子文件写入，失败保留原文件和当前修改。

已有文件无本地改动时跳过保存。独立文档记录打开或上次保存的原始字节摘要，并随恢复快照保存。临时文件落盘后、发布前比对目标内容。外部修改、删除、首次保存覆盖已有文件或旧恢复快照缺少摘要时，由工作台确认，默认取消。确认仅适用于提示前读取的版本；等待选择期间内容再次变化时重新确认。只有发布成功才更新文档基线和提交配套图片。

`IMarkdownImageSource` 只描述编辑器需要的图片解析、导入和读取。普通纸片用 `NoteMarkdownImageSource` 适配既有 `NoteImageStore`；独立文件用 `StandaloneStudioImages` 解析文档目录下的本地相对路径，将新图片暂存于自己的恢复目录，明确保存时复制到文档旁的资源目录并更新相对引用。独立模式不打开默认 LMDB。`StandaloneStudioRecovery` 以一份原子快照保存文档、路径、编码和清洁基线，图片留在同一临时目录；异常后的启动提供恢复选择，正常关闭在用户完成保存/丢弃决定后清理。

`StandaloneStudioSettings` 只读取主区已提交 JSON 的软件设置字段，不反序列化纸片或执行状态恢复。设置进入独立进程的内存副本；`Theme.SettingsOverride` 与现有字体配置读取该副本，界面仅开放本次运行可生效的适用选项，关闭后不写回。

### 3.2 MCP

`--mcp` 是同一可执行文件的独立 bridge 模式。它在 GUI Mutex 之前分流，通过 stdio 暴露 MCP server；GUI 主宿主内部的 MCP runtime 由 `AppController` 管理。

`--import-note-image --paper-id <id> [--image-name <name>]` 由 `McpImageImportCommand` 在独立进程中接收有界的原始二进制 stdin，编码后复用 `McpPipeClient` 调用 `insert_note_image`。它先查询目标以绑定当前工作区，再读取输入并使用同一 client 提交；接收期间工作区变化直接拒绝，不自动重绑或重放写入。原始数据只在程序间流转，stdout 仅输出图片 ID 与引用。内部 `insert_note_image` 命名管道操作不作为公开 MCP 工具；MCP 只公开 `read_note_image` 供视觉读取。此入口不读取外部文件/网址、不启动 GUI、不自行开启权限；GUI 侧继续统一检查 MCP 权限，并通过 `PaperCommandService` / `NoteImageStore` 保存。

Codex CLI Bridge 通过单次 CLI 配置连接同一可执行文件的 stdio bridge；勾选 `allowMcp` 后，任务需要 MCP 且 MCP 或所需权限未开启时可发送 `--enable-mcp-for-codex` 单实例命令。GUI 主宿主重新检查插件实际运行状态和当前设置后，一次性开启 MCP 总开关、空白/追加写入、完整写入和直接删除权限。该命令等待主实例的实际执行结果：退出码 0 表示宿主执行成功，1 表示宿主拒绝或执行失败，2 表示主实例不存在或未收到确认；传输失败不重放已经发送的命令。没有现成 GUI 主实例时不启动或恢复纸片；普通 PaperTodo 功能开关（例如待办关联纸片）不由该命令自动修改。

MCP 的 transport、权限策略和 bridge 生命周期不拥有 Paper/Todo/Note 的第二套业务写入逻辑；真正的业务 mutation 仍回到 GUI 主宿主和共享命令边界。

公共软件设置由 `PaperSettingsService` 与显式的 `AppController.SettingsApi` 类型化目录统一处理；MCP、Native、Web 只适配参数、调用方权限和生命周期。`context.SettingsApi` 与插件私有 `context.Settings` 分离，不向 Workspace 必需接口加入 AppState 字段读写。普通 UI 设置值（主题、字体、显示、脚本、MCP、启动项和背景偏好等）与 API 共用此服务及生效函数；快捷键录制草稿、批量恢复默认和退出时收集输入仍属于各自的交互/命令流程。普通设置变化通过既有 live region 更新对应区域；主题、字体与设置模式才重建整页，外部后缀编辑器保持原实例并同步成功提交的值。核心设置提交到 StateStore 后再发布 UI/Runtime 生效，失败恢复原值及联动状态；Windows 启动项由系统管理。插件 List/Get 使用 `settings.read`，Set 使用 `settings.update`；MCP Set 继续使用完整写入授权。MCP 关闭自己时停止接收新连接，但保留当前响应及既有超时/退出取消边界。

跨纸片显示控制由插件可选 `IPaperWorkspacePresentationApi` 与 MCP 适配器进入共享 `AppController.PresentWorkspacePaper` / `ApplyPaperPresentation`，不将窗口请求塞入正文业务事务。2.1 自身纸片控制也复用同一 controller dispatch，但保留 session/provider 范围。窗口、焦点、胶囊资格、动画及常规保存仍由既有 `ShowPaper` / `HidePaper` / `SetPaperCollapsedRuntime` 等流程拥有，不另存显隐状态；返回值只承诺处理后的逻辑状态，不承诺动画完成或同步落盘。内容写入的同步提交/回滚语义不因此改变。展示请求只建立事件来源边界，不预先提交其他纸片的内容；Paper/Todo/Note 内容 mutation 仍统一走 `PaperCommandService` 的同步提交/回滚路径。外部写入只有在目标本身是正在编辑的内置 Markdown 时，才先把该目标的待提交文字写回模型，再执行插件/MCP 修改；修改其他目标不会调用无关第三方正文的 `Commit()`。后续核心保存仍按正常规则同步 PaperTodo 自己的内置 Markdown。该能力属于 API 2.2，但不新增插件 permission 或 MCP 完整写入门槛；MCP 仍受总开关控制。

### 3.3 辅助进程与插件 Runtime

Web 插件使用 WebView2；Native 插件可以自行创建线程、Worker、子进程或第三方运行环境。这些实现细节属于插件内部，不成为 PaperTodo 的第二套 `AppState` authority。

插件协议当前最新为 **2.4**，最低兼容 **2.1**；2.0 及更早版本不再加载，高于当前实现的未来版本也拒绝加载。`apiVersion` 表示插件最低依赖的宿主 API：2.1～2.3 插件可继续运行，使用新能力的插件必须声明提供该能力的最低版本。需要在可见 Body/Mini 不存在时仍持续工作的插件声明 `runtime`：PaperTodo 对每个 provider **最多只创建一个 Runtime 后端**。`startupPaper` 先处理真实 Paper；之后只要最终至少有一张 `Note` Paper 的 `BodyProviderId` 指向该 provider，Runtime 就存在。0→1 启动，1→0 释放；隐藏、折叠、Body 重建、Mini 回收和当前没有 `PaperWindow` 都不改变 Runtime lifetime。

一张 Paper 不再对应一个后台 Runtime。多开插件仍然只有一个 provider Runtime，Runtime 通过 `PaperId` 管理 N 个逻辑实例；需要额外线程、Web Worker、子进程或隔离域时，由插件在自己的 Runtime 内部创建和回收，宿主不提供第二种“每 Paper 后台”协议。

Native 与 Web 使用同一生命周期语义：Native Runtime 是一个长期 C# 对象；Web Runtime 是一个隐藏 WebView/JS 页面。实现载体不同，但 `Settings`、provider `State`、`Papers`、Workspace、Global Top Bar/Shortcuts 和失败重启边界保持一致。

Runtime 的 provider `State` 与 Body/Mini 的 per-paper frontend state 分开保存。Runtime 可以在一份后端 JSON 中按 `paperId` 保存自己的业务实例；Body/Mini 的 `StateJson` 只保存前端/纸片 UI 状态。这样后台和前端不会争抢同一个持久化 writer。

当 provider 声明 Runtime 时，**长期 Paper presentation 由 Runtime 唯一负责**：标题、Header、胶囊通过 `Papers` 按 `paperId` 发布。Body/Mini 负责可见 UI，并通过 `Runtime.Post(...)` 发送用户操作；Runtime 可以通过 `Papers.PostToBody(...)` 向当前存在的 Body 前端推送消息。2.1 的 Todo actions 与 Top Bar labels 同样属于 Runtime 生命周期内的易失宿主 presentation。宿主只保证薄路由和明确失败，不提供业务消息总线、ACK、exactly-once、自动 retry 或状态冲突合并。

### Web 生命周期边界

**PaperTodo 管 Web Surface，不管 Web App。** 宿主负责单个 provider Runtime WebView、Body/Mini WebView 的创建/销毁、local origin 与 bridge、renderer 失败后的 surface 恢复以及粗粒度资源预算；插件负责 timer、网络连接、业务任务、内部并发和重试。

Body/Mini 是 Paper 的前端 surface，可以被隐藏、重建或回收；Web Mini 在离开预览一段时间后可由宿主释放并在下次使用时重建。Web Runtime 是 provider 的唯一后台 surface，不随某张 Paper 的 UI 生命周期创建第二份后台 WebView。

可见前端与后台 Runtime 不依赖共享 localStorage/cookie 作为业务协议；跨 surface 协作走 Runtime/Papers bridge。`commitRequested` 仍只是前端 best-effort 生命周期通知，可靠状态应在业务变化时及时保存。

PaperTodo 不提供插件热重载入口。插件 manifest、DLL、Web body/mini/runtime 等文件的安装、删除或修改统一在下次启动 PaperTodo 时重新发现并生效。

### Plugin Runtime 2.1 最终边界

- 一个插件最多只有一个 `PluginRuntime` 后台；真实 Paper 通过 `paperId` 作为逻辑实例接入。Runtime 是否存在只取决于是否至少有一张真实 Note Paper 使用该 provider，与 Paper 当前隐藏、折叠、Body/Mini 是否存活无关。
- `Body` / `Mini` 是前端 surface。声明 `runtime` 后，长期后台状态和动态 Header/Capsule presentation 由 PluginRuntime 持有；宿主不创建 per-Paper 后台 Runtime。
- 每张 Paper 的 frontend/body state 写入上限是 **10 MiB**；整个 provider 的 PluginRuntime state 写入上限是 **20 MiB**。二者是独立额度。既有超限数据仍可读取，宿主不会截断；只有新的写入会按所属层级拒绝。
- Runtime state 若来自高于当前插件 `stateVersion` 的版本，宿主拒绝启动该 Runtime，保留原数据并把插件标记为 Issue；旧版本 state 可以由插件读取后自行迁移。
- Body/Mini -> Runtime 消息不跨 Runtime interruption 排队。Web renderer 暂不可接收时 `runtime.post(...)` 明确失败为 `runtime_unavailable`，绝不返回成功后静默丢消息。业务重试、去重和时效判断属于插件。
- 首次 Runtime 启动失败直接进入 `Failed`，不自动重试；修改设置或下次正常启动可再尝试。已经成功运行后的 Web renderer 最多先就地 reload 一次；需要宿主重建整个 Runtime 时，每个进程生命周期也只给一次立即重建机会，不使用 Backoff、失败计数或定时重试。重建期间保留最后一次 Runtime presentation，再失败则进入 `Failed` 并清除动态展示。
- `Papers.List()` 是 Runtime 启动时的全量快照；`Papers.Subscribe(...)` 只报告订阅后的增量，不为启动前已存在的 Paper 重放 `PaperAdded`。删除 provider 最后一张 Paper 时，若当前仍有存活且可投递的 Runtime lease，宿主在撤销 lifetime 前先 reconcile 并投递最终 `PaperRemoved`；启动/重建中、`Failed` 或 Web document 不可投递期间不承诺该事件必达。
- Todo actions、Top Bar labels 及跨纸片胶囊覆盖都是 Runtime contribution，随 Runtime/目标对象生命周期撤销，不进入长期业务持久化。胶囊覆盖按目标 Paper ID 保存一份，后发布者取得覆盖归属。标准内容和 Native 工厂均由发起 Runtime 发布，Web 文档替换时收回。普通与贴边胶囊复用现有内容渲染和尺寸路径，外壳、输入及队列仍由宿主持有。覆盖清除后恢复目标现有的正文插件胶囊或宿主默认胶囊。

## 4. 状态与持久化架构

### 4.1 三个数据域

当前长期数据按语义拆成三个主要域：

| 数据域 | 当前存储 | authority | 方向 |
| --- | --- | --- | --- |
| 核心应用与纸片状态 | `data.json` + `data.backup.json` | `StateStore` | 保持可迁移、可恢复的结构化业务状态 |
| Note 图片二进制 | `note-assets.lmdb` | `NoteImageStore` / `LmdbImageDatabase` | 大体积二进制与 JSON 分离，独立做引用/容量管理 |
| 插件 settings / Runtime state / per-paper frontend state | `plugins/data/*.json` | `PaperBodyPluginDataStore` | 插件后端、前端与核心状态解耦，提供单文件读写 |

这三类数据不能因为“都属于一张纸”就合并成一个写入协议。核心状态保存、图片回收和插件状态读写具有不同失败语义，因此保持各自 authority。

### 4.2 核心状态

`AppState` 是核心持久化根；`PaperData` 是单纸片模型；Todo 行使用 `PaperItem`。

背景混色、拉伸和位置属于 `AppState` 的工作区设置，应用现有的主工作区跟随规则。纸片显示时从当前工作区的生效设置取值，背景图片从程序目录加载。

常规与实验室的恢复默认和其他设置页面一样，从 `new AppState()` 取得字段默认值，并由各页显式列出重置范围。页面恢复、公共设置 API 与数据重载复用现有生效动作；重复的单窗口更新由 `ApplyWindowSettingEffects` 按调用方给定的顺序执行。保存时点、编辑器同步、托盘刷新和运行时交接仍由各入口持有，不把恢复默认转换成逐项 API 写入或新的批量事务。

删除、隐藏、折叠是不同语义：

- 删除从 `State.Papers` 移除对象。
- 隐藏保留对象，仅改变可见性。
- 折叠仍是可见纸片，只切换到 capsule presentation。

普通窗口 `X/Y/Width/Height` 与 Edge Capsule 的 queue / expanded recovery geometry 不是同一套状态，不能由 parked/hidden shell 相互覆盖。

Edge 展开记忆保留原有窗口 DIP 字段，并用可选 `DeepCapsuleExpandedDpiScale` 记录捕获时的 HWND 缩放；队列 monitor/side 只标识记忆归属。恢复先还原物理矩形选屏，再以目标屏 DPI 计算尺寸，通过原生窗口边界和既有布局确认完成回位。旧数据缺少缩放信息时沿用系统 DPI 的兼容解释，不猜测其原屏幕；下一次真实展开窗口保存后补齐。

`StateStore` 的方向是保守恢复与版本化写入：主文件失败后可从 backup 恢复；需要保护失败源时先保留证据再允许正常保存覆盖。保存阶段只修复序列化无效值，不重新解释业务不变量。

全局 crash boundary 不执行普通“最后强行保存”。正常 durability 由常规保存、同步退出保存和 backup 提供。

界面删除、插件/MCP 删除和跨工作区移出共用源工作区的纸片移除操作。它负责清理待办关联、在最后一张纸片移除后补默认待办，并记录回滚所需的原位置和关联。界面负责关窗，外部命令在同步保存成功后通知删除，跨工作区移动先提交目标再提交源。

待办行的删除、末行空占位和连续 `Order` 由 `TodoRules.RemoveItems` 统一处理，界面与外部命令复用同一模型规则。界面保留编辑提交、撤销、焦点和动画职责，外部命令保留同步保存及失败回滚；仅用于判断关联变化的比较保存旧关联 ID 集合，撤销历史和事务回滚仍使用完整快照。

待办编辑器的事件处理器持有对应的 `PaperItem`。展开纸片时，行顺序、ID 和绑定对象均匹配才复用现有编辑器。内容变化由修改入口同步，关联纸片的显示和收展只更新已注册的按钮。

主数据写入成功后，由保存完成路径分别触发图片缓存回收、已删除纸片的插件文件清理和 Runtime 成员同步；后两者不再借用对方的入口。这些后续操作失败不得将已成功的主数据写入改判为保存失败。删除纸片后清除 Todo 撤销/重做历史中的关联，属于实体删除边界，不属于插件文件删除队列；用户删除、外部命令删除及成功应用的显式重载/合并共用此边界。

主胶囊窗口的销毁只退出当前呈现，不清空队列的持久化收起选择。隐藏队列后再显示保留该选择；显式关闭胶囊/主胶囊功能及清理已不存在的队列，仍由相应的设置和队列逻辑修改持久化状态。

系统关机、崩溃与被动 Dispose 共用 `PersistenceWriteLifetime` 的单向停止信号。先封闭所有核心/宿主管理插件存储（工作区之间共享），再允许窗口清理或崩溃提示框；排队任务、打开临时文件、替换重试与模态返回后重新核对。不等待 UI 来决定是否还能写，不增加终止阶段最后保存。已经进入 OS 的单次替换可能完成；不宣称可取消任意时刻已经执行的文件系统调用。普通用户 Exit 与该终止路径分开，OnExit/Dispose 不重新执行一遍保存。

保护范围是显式数据操作的版本边界、原子写入、恢复来源、图片引用和系统终止写入准入；普通保存不主动检测外部编辑。强杀前尚未落盘的 RAM 编辑、未合作外部进程与普通保存的写入竞争、硬件断电持久性和跨 JSON/LMDB/插件文件事务不作绝对保证。普通保存的短期 backup 仍遵循原有六小时策略，不增加 journal 或 pending 副本。独立的核心 JSON 梯度历史 ZIP 在应用启动约一分钟后第一次扫描，之后每十分钟由单独的计时器检查磁盘上已落盘的 data.json～data5.json；归档不由保存事件或工作区切换触发；工作区进入前暂停计时器并等待已运行的一轮结束，直到加载、恢复确认与提交完成（或取消、失败）后再恢复，避免弹窗提供的来源被本进程轮换删除。暂停保留单调时钟记录的原定到期时间，恢复只等待剩余时间，已到期则立即安排检查，不因普通切换重置整个间隔。只复制原始字节，不解析 JSON；单个文件读取失败会在后台短暂重试，仍失败则本轮跳过该文件，下轮继续尝试；如果所有工作区都不可读或不存在则不创建空 ZIP。最多四份恢复点，目标接近最新、6 小时、3 天、1 个月；更新长期档时允许中间档暂时偏离。ZIP 完整生成、落盘及字节核对成功后才发布；轮换时校验旧 ZIP CRC，不包含图片或插件数据。

#### data.json 按需显式重载

只有 Native / Web Workspace API 或 GUI MCP 显式调用 `reload_data` 时，`PaperCommandService` 才请求 `AppController.DataReload` 读取当前活动工作区文件（`data.json` / `dataN.json`）；不注册文件监听，不做定时文件检查，也不维护持久化修订字段/文件历史。未请求时，外部修改不会自动进入运行态。普通保存保持原来的版本化原子写入，**不会读取文件指纹识别外部修改或因此暂停保存**，因此仍可能覆盖没有显式导入的外部编辑。源文件哈希校验只属于已发起的显式三方合并及工作区目录写入等提交事务，不构成后台文件监控。

默认的 `reload_data` 显式请求以经过校验的**当前活动工作区文件**为准：可以覆盖尚未保存的内存／编辑器修改，不逐字段合并、不生成冲突归档。文件无效或缺失则原样报告，不在运行时套用启动备份恢复或默认空数据。读取与正常保存共用当前工作区 `StateStore` 的写锁和版本序号；接受文件后使较旧的排队异步保存失效，且重载过程不再次写主文件。正常退出、备份与崩溃路径维持既有协议。

显式 `merge_data`（Native `MergeData(string baselineJson)` / Web `data.merge`）是可选三方合并入口：调用方保留开始外部编辑前实际读到的完整原始 JSON，并以 `baseline_json` / `baselineJson` 传回。**缺少、空白或无效的 Baseline 一律返回 `invalid`，即使两份数据相同也不进入无基线合并**。宿主校验并规范化原始、当前内存与当前磁盘数据，按 Paper/Todo ID 合并互不冲突的修改。设置中的「数据合并冲突」提供 `ask`（默认）、`external`、`internal` 三种策略，仅决定真正冲突的字段，不覆盖独立修改。策略由请求开始时的有效设置决定；`StateMergeResolution` 同时生成最终候选与逐冲突归档，依赖设置的规范化在冲突裁决完成之后进行。最近一次保存不是外部编辑器的共同基线，普通保存不维护任何合并历史。合并确认与提交前核对本次读取的外部文件没有再次变化，再通过既有原子写入器提交；原件与差异归档保护相关图片引用。显式请求只使更早排队的旧保存失效；失败的显式操作不额外锁住后续普通保存。冲突原件与差异记录仍使用既有两文件结构，先完成归档再替换主文件。当前选择依据 D-060、D-061 和 D-063；D-062 中普通保存内容指纹/暂停机制已撤销。

`AppState` / `PaperData` / `PaperItem` 按 ID 原位更新存活实体，必要时通过既有窗口、插件 Runtime 和 Edge presentation 路径协调；如果调用者当前插件纸片被删除，实际 session 释放延迟到本次 API 返回后。状态与 UI 的短暂交接期拒绝重入共享命令或保存。界面语言变化及首次启用原生 HWND 材质仍须重启；不对插件 DLL / manifest 做代码热替换。取舍见 D-060。

### 4.3 图片资产

图片二进制不进入 `data.json`。`NoteImageStore` 统一串行化 LMDB 访问，外部业务代码不直接拥有 LMDB transaction authority。

笔记复制和剪切通过剪贴板携带图片来源和可用的编码数据。跨工作区粘贴由目标图片库分配编号。无法导入的引用降级为普通文字，其余内容照常粘贴。正文长度校验与编辑器共用末尾图片锚点换行的豁免，目录更新、重载和恢复可读取编辑器在上限处保存的完整笔记。

Markdown 中的 Note 图片只通过 PaperTodo 内部 `i:` asset URI 引用宿主管理的图片；网络图片或任意外部图片不是当前 Note 图片资产协议的一部分。

图片 GC / id reuse 是破坏性操作，因此 reachability 采用 fail-closed：无法可靠证明当前状态和需要保护的 recovery snapshot 都可扫描时，本轮不回收。

显式重载或合并接受新状态后，复查当前正文、备份、临时文件和冲突归档的图片引用。缺库时据此更新建库准入；已加载的库保留扫描到的悬空编号，扫描失败时停用本会话的空洞编号复用。该复查不触发 GC。首次写入时，`NoteImageStore` 只对仍缺失的文件执行建库，已有文件必须经正常加载建立索引后才可写入。

### 4.4 插件状态

插件 settings、Runtime state 与 per-paper state 由 `PaperBodyPluginDataStore` 独立保存在每个 provider 的普通 JSON 文件，不塞回 `data.json`。文件不存在才使用默认状态；已有文件读取失败则原样报告失败，不缓存空数据、不切换恢复文件。保存沿用写临时文件再替换的一次写入完整性。后台保存只在数据锁内捕获各 provider 的版本与独立快照，序列化和写盘在锁外由单一写入通道串行完成；旧快照的完成或失败不清除后续修改，也不消耗后续修改的重试预算。删除纸片时立即移除内存中的插件附属状态，再进入相同的延迟保存流程。普通用户退出在拆除运行态前检查已脏插件数据是否能保存；失败保留缓存并取消退出。系统退出/崩溃先发布共享停止信号，后续排队/最终刷新不得发起写入；现有正在持有写入门的调用可结束清理。插件自己的备份、恢复或数据库由插件管理，宿主不为其维护第二数据路径。旧恢复文件不再自动选用，也不自动删除或迁移。插件页和快捷键注册使用已有的局部错误展示/失败状态，不让单个插件的数据错误终止其他插件配置。
核心 `data.json` 保存只同步 PaperTodo 自己的内置 Markdown 编辑状态；第三方 `IPaperBodySession.Commit()` 仍是正文生命周期的 best-effort 回调，不作为核心保存或其他纸片外部写入的全局保存钩子。


### 4.5 固定编号工作区

`WorkspaceCatalog` 从主 `data.json` 的可选 `workspaces` 对象解析总开关、实际工作区编号列表（最多五个，默认仅主工作区）、自定义名称、最后激活编号、副工作区设置跟随开关及顶栏选择模式。启动、显式接受主数据重载或新建工作区时，以 `Slots` 为基础，按正常读取规则只读校验缺少的 2～5 号主文件及固定备份，将可用编号补入列表。未记录工作区配置时，发现有效副区即启用工作区；已有的关闭选择继续有效。扫描不打开副区会话，编号随正常目录保存写回。旧版 `Count` 不参与判断。

每个固定编号拥有不可变的 `WorkspacePaths` 与复用的 `StateStore` writer：1 使用 `data.json` / `data.backup.json` / `note-assets.lmdb` / `plugins/data`；2～5 使用 `data2.json` / `data2.backup.json` / `note-assets2.lmdb` / `plugins/data2` 等。备份、失败恢复源及冲突归档的图片引用扫描只保护对应工作区；未激活工作区不维持窗口、LMDB 连接或插件 Runtime。图片缺失或读取损坏不阻止工作区启动和切换，也不额外弹出预检查提示；图片读取按原有局部失败处理。图片库加载失败时禁止危险写入。缺失库可在核心恢复提交前只读扫描引用，扫描完整且无旧引用时允许首次写入建库。若缺库因待恢复的引用扫描而被保护，核心恢复提交、复读和临时清理成功后重新扫描引用。核心恢复待提交时跳过图片 GC 和旧编号复用。插件代码发现与 Native assembly 缓存仍属于进程，不随切换重新发现。

`AppController.Workspaces` 协调显式切换：先提交原编辑器并同步保存以淘汰旧异步快照，再加载目标核心数据与图片库，结束旧窗口、胶囊与插件 session/runtime。设置跟随只读取已提交的健康主区数据，不自行恢复或初始化主区。核心数据按健康主文件、健康固定备份、最新完整临时快照依次恢复；旧核心文件仍存在但所有来源不可用时，寻找当前工作区最近的有效历史 ZIP，由用户明确选择历史恢复、重建、回退到可用工作区或退出，绝不隐式创建空白内容。真正没有旧核心文件的新工作区正常初始化。占用、权限或 I/O 读取异常不等同于损坏，不自动覆盖；固定备份读取失败时明确提供重试或重建，重试仅重新读取该备份，显式重建沿用正常提交检查，不自动继续搜索其他来源。恢复与重建沿用原子写入器，写入前校验来源，提交成功后复读；复用固定 `.tmp` 前保护不同版本的完整快照，不拼接片段，不另建重复损坏副本。只有主文件健康且没有未完成恢复时才清理该工作区的孤立临时文件；冲突归档仅保留最近五组完整记录。临时文件、冲突归档及其图片引用按工作区保护，无法可靠扫描时不进行破坏性图片清理；图片、插件目录及历史归档不参与创建准入。启动时目标副工作区不可用时，可回退到已加载的健康主区；切换失败统一提供本地化原因与重试/退出，取消时保持原工作区，不重复弹普通保存失败。插件 datastore 的严格 detach 会等待当前写入、保存最新状态并报告失败；切换失败可恢复原缓存。切换不是删除，不发送永久纸片删除清理。目标使用新窗口及对应图片缓存，目标保存成功后才提交主文件中的活动编号。副工作区运行时更新主 catalog，必须通过主 `StateStore` 的锁与版本序号只替换 `workspaces` 节点，不能将当前副工作区 AppState 写入主文件。普通异步保存捕获具体 store 和界面代次，晚到的回调不能操作另一个工作区。成功切换清空旧工作区的重载结果；切换失败回滚则保留旧结果。目标已安装后失败时，先结束目标脚本进程，再按目标到原工作区的设置差异恢复运行时。MCP adapter 也绑定工作区代次：旧请求可完成已提交响应，但不得在新工作区执行；状态查询返回当前编号、数据文件名及设置跟随状态。缓存 writer 的保存投影只持有设置快照，不持有整份未激活 AppState。

`AppController.WorkspaceTransfer` 协调单纸片移动，复用工作区交接门控、版本化保存与各资源 owner。先提交源纸片编辑；活动插件正文沿现有 detach 边界提交、释放并排空已接收状态，捕获最终保存并使旧 context 失效。若目标已有待提交的恢复，先按目标的保存投影提交并验证恢复基准，再由 `NoteImageStore` 复制实际引用的编码图片并重映射编号，由 `PaperBodyPluginDataStore` 复制宿主管理的 per-paper state；目标设置、Runtime 及其他纸片不随源迁移。目标核心数据保存成功后才移除源纸片、清理本工作区内的纸片关联并保存源数据，两个保存均成功后才关闭源窗口。源保存失败保留源对象及窗口并回滚目标核心数据；已释放的插件正文沿既有重建入口恢复，Markdown 编辑实例保持不变。回滚失败明确报告目标可能留有副本。纸片 ID 冲突时生成新 ID，插件私有状态同步使用新 ID；自由队列和启动归属不跨工作区继承。移动不切换当前工作区，不建立跨 JSON/LMDB 的第二套事务或后台同步。

副工作区默认继承主工作区 AppState 的软件设置。`WorkspaceFieldScopes` 对每个 `AppState` 可写字段显式声明归属（主设置、独立内容、独立布局、主区专属或旧版迁移）；只有列入主设置及保留兼容语义的旧版迁移字段才参与 `WorkspaceSettingsSnapshot`。新增字段未登记时默认不继承，工作区持久化 CI 必须检查全部字段均已分类，不能靠排除少数属性而隐式共享。MCP 权限、全局快捷键、插件启用状态等仍按原有主设置继承语义处理。`WorkspaceSettingsSnapshot` 不继承 Papers、胶囊位置、队列折叠记忆与布局；副工作区自己的设置保留在自身 JSON。加载时先按有效设置规范化纸片，再保留独立设置，避免用休眠偏好提前截短标题或改变折叠状态。保存时投影独立设置而不回写继承值；正常单工作区不启用投影。设置 UI / Native / Web / MCP 的公共设置目录在继承期间为只读；普通设置页面（包括插件页）禁用并降低亮度；「工作区与数据」页的工作区管理仍可用，数据处理与 MCP 设置单独只读，MCP 状态和复制连接信息仍可用，插件私有数据仍按工作区独立。关闭继承恢复自己的设置，再开启时读取当前主设置。不进行持续文件监听或后台同步。

普通设置修改仍沿用既有重启约定；完整工作区交接已销毁旧 HWND，因此可以在新窗口构造前应用目标语言和原生窗口类型。已发现插件的文字从原始标签重新本地化，不热重载代码。

新建工作区只选取目录外且没有该编号核心 JSON、固定备份或恢复用临时文件的编号，只更新主目录，内容在首次进入时初始化；重命名不改变固定数据文件名。删除副工作区先完成必要的工作区交接并提交主目录，再清理其核心文件、图片库和宿主管理的插件数据；主工作区不可删除，关闭功能不删除数据。文件清理失败报告错误，不额外建立恢复流程。

菜单和设置页复用 `AppController` 的创建、切换和单纸片移动入口，不分别拥有数据交接逻辑。入口呈现与菜单构建归属见 7.1；具体标签、排列和操作步骤由中英文用户指南维护。

宿主管理之外、由第三方插件自行决定路径的文件不由工作区系统重定向；这种插件需自行定义跨工作区数据策略。Windows 启动项、独立背景文件等不属于 AppState 的既有外部 owner，不因本功能建立第二套存储。

## 5. Paper 与 paper-body 插件

### 5.1 Paper shell

`PaperWindow` 是单纸片 UI owner，负责普通 paper shell、Todo/Note 交互、标题/工具栏、窗口行为和各子系统适配。

窗口交接的同步 Render 等待和正文回调允许同一 Dispatcher 上的外部命令重入。`AppController` 的批量隐藏与浮层 z-order 更新只遍历本次入口的窗口集合；隐藏复用既有逐纸片 visibility version，后到的显示／删除命令使旧目标失效，旧淡出回调也不能再修改新显示的 opacity 或图像资源。关闭过程由 `PaperWindow.CloseForReal` 的调用范围防重入，但在 compositor 交接完成前仍保持 Alive、接受精确端点；交接或正文回调返回后复核生命周期，Closed 不得回退到 Closing。

Edge Capsule 启用后，一张纸的可见 surface 不再等价于一个 `PaperWindow` HWND：docked capsule 由 `EdgeCapsuleHost` 提供，跨队列/脱墙拖拽可以临时使用 `EdgeCapsuleDragWindow`；这些 surface 仍引用同一 `PaperData`，不复制业务对象。

内置 Markdown Note 的编辑态和浏览态复用同一个 `MarkdownTextBox`，通过 interaction/presentation 状态切换，而不是维护两套正文 surface。

`AppState.PaperSkin` 保存表面材质，与 `ColorScheme` 的不透明语义配色分开。缺失字段时 `PaperSkins.Resolve` 从旧 `colorScheme=mica` 与 `MicaBackdropType` 迁移；显式未知皮肤回退默认纸片，旧配色 ID `mica` 保留为「素灰」，不再单独决定是否开启原生背景。`StateStore` 的既有规范化与保存路径持有新字段，不新增状态文件。所有皮肤读取保存的 `ColorScheme`，包含云母与两种亚克力。`MaterialPalette` 独立持有按材质调校的表面色、透光密度、原生 tint、柔化与固定浏览态预设；`Theme` 的正文和插件语义画刷保持不透明且不改写配色选择。Neutral 保留系统材质的原生颜色。

三种装饰皮肤由 `SkinBorder` 绘制：描图纸固定纤维、Aero 和像素风。材质不管理布局、命中或窗口；Edge shape/layout 与 DComp translation-only 边界不变。`MaterialRelief` 仅为 Aero 缓存预算内的边缘高光，`SkinBorder.Aero` 只按宿主位置更新 Aero 的视差，不运行空闲动画。侧边胶囊与菜单固定使用原「轻量材质」：较实的可读性底层，不启用完整材质或软件背景采样，正文、外轮廓与整窗 opacity 不受影响。五档材质透明度主要调节展开纸片与设置窗口的原生材质；它不为胶囊或菜单重新启用桌面背景透传。原 `MatchAuxiliaryMaterialStrength` 状态与设置入口彻底删除；旧配置中的未知字段自动忽略。专用背景采样、拖动截图、会话缓存和菜单预处理均已删除。展开纸片的 DWM 原生材质不变。Aero 小窗口直接使用既有 alpha。失效、高对比度、系统禁用透明或部分透明时保留实色回退。已删除的皮肤 ID 由通用 Normalize 回退 paper，没有保留旧材质绘制。

配色由 `Theme` 提供实色语义；原生皮肤只让成功启用原生背景的窗口外壳透明，不把透明画刷传入正文、菜单或插件颜色协议。启动时 `AppController.UsesNativeMicaWindows` 根据已保存的皮肤选择和系统支持决定普通纸片与设置窗口是否使用 non-layered HWND；同一会话不重建编辑器或修改 `AllowsTransparency`。`WindowChrome` 单独负责 non-client/glass 集成；`NativeMicaBackdrop` 在窗口所属 Dispatcher 上管理 DWM 材质与系统事件，`DwmMicaApi` 封装 DWM API，并将透色亚克力的旧版 accent 接法隔离在单一方法内。普通纸片的动画宽高、外边距和缩放能力统一由 `PaperWindow` 的形态动画管理，材质适配器不监听布局或反向改写窗口尺寸。原生窗口在形态动画入口暂时关闭系统缩放外框并固定动画所需的最小尺寸，完成或中断时恢复目标形态的尺寸与缩放能力；每帧先更新内层纸面，再一次提交 HWND 的宽高，不通过两次 WPF 尺寸属性写入制造中间矩形。`PaperFormContentHost` 在形态过渡中按展开尺寸测量和排列现有正文，避免缩小的布局槽在 RenderTransform 之前产生隐式裁切；终点恢复普通伸展，不重建或迁移正文。原生材质退出时先在现有 `SkinBorder` 记录不透明替代绘制，再于该 WPF 渲染操作之后执行一次原生回退并同时启动各动画时钟；准备、取消与关闭由原形态生命周期收束，不新增补帧定时器，也不把此提交边界称为物理显示确认。材质形态动画和普通材质胶囊使用受当前留白限制的缓存软边绘制，避免整块内容阴影；Aero 过渡只复用现有光照绘制的八块素材，终点恢复完整光照，不截图或建立长期素材池。内层纸面和外层 HWND 使用同一进度，展开态零外边距与胶囊阴影外边距连续过渡。主纸片形态动画无需暂停或恢复背景截图，反转、隐藏与关闭沿现有形态生命周期收束。原生会话中的展开纸片填满 HWND，不保留 8 DIP 阴影外边距或 WPF 外壳阴影，不使用 `SetWindowRgn` 裁成内层纸片；系统圆角与外框交给 DWM，并使用纸片边框色；原生材质生效时隐藏 WPF 外壳描边，保留其布局厚度，避免两套圆角描边重叠。顶栏与设置外壳采用对应的内外圆角。原生 HWND 的 caption 恢复 COLOR_DEFAULT，不再给透明自绘顶栏下方盖一条实色 native caption；材质皮肤的 WPF 顶栏本身不再画独立底色、分隔描边或外边距，由唯一外壳材质连续绘制其下方；默认纸片仍沿用主线轻 tint，不改真实激活状态。纸片缩放命中仍由原有窗口消息逻辑处理。描图纸复用标准 Acrylic 原生背景。Aero 的内部 `aeroGlass` recipe 改为既有清透 alpha composition，不调用 state=3 或 state=4 模糊；蓝色透光与柔化斜反光由 WPF 绘制。它不读取桌面、不启动采样，也不改变截图可见性；原生 alpha 不可用时保留静态不透明表面。透色亚克力的 state=4 与其清理路径保持独立。见 D-051。标准云母与标准亚克力先关闭 legacy alpha，安装系统 backdrop。Windows 11 26100+ 成功启用 `DWMWA_REDIRECTIONBITMAP_ALPHA` 后采用零实际 glass margin，不再留下单独的 native caption 底板；能力调用失败时保留 full glass（-1），禁止仅清零而不提供 alpha 通道。透色亚克力试用零物理 glass margin 加 `SetWindowCompositionAttribute` 的可调色 accent policy，关闭原生 border 避免最顶端亮线，关闭系统 backdrop 且不再叠加 WPF 底色；两条接法只有全部设置成功后才让外壳透明。离开透色模式、动画回退和释放时清除 accent，再进入目标材质；`WindowChrome` 保留非零 glass 标志，避免其零值分支安装窗口 HRGN；透色 accent 与 aeroGlass 使用零实际 glass，系统 Mica/Acrylic 仅在显式 redirection alpha 成功后使用零实际 glass，否则保留 full glass；不增加第二套 NCCALCSIZE 或形状修改。原生材质、清透 alpha 与 accent 仍互斥。“材质始终显示激活效果”由适配器在原生材质生效时通过 `WM_NCACTIVATE` 保持活动外观，不改真实焦点、`WM_ACTIVATE` 或交互状态；关闭勾选或材质回退时恢复实际激活外观。失败/关闭效果恢复实色，但不恢复展开纸片的外层留白。普通纸片折叠、形态动画或部分透明时关闭原生背景并使用 WPF alpha 绘制，恢复 Mica 前先清除 legacy blur-behind alpha；显示动画提交不透明终点后移除整窗 opacity 时钟。Edge、drag、master 胶囊仍是原有 layered HWND，不进入这个原生适配器；原软件辅助采样实现和截图会话已删除；DComp translation-only ownership 不变。原生云母不读取壁纸、截屏或维护背景纹理缓存；自动化测试的桌面截图仅用于验证正文未被遮盖或压暗（见 D-042）。


`SkinBorder` 只负责表面绘制，画刷与几何缓存分开：配色只使画刷失效，尺寸只使几何失效，形态动画不重建编辑器与顶栏图标。`Theme.MaterialColors` 缓存当前材质配色。软件背景截图和 `SkinBorder.BackgroundSession` 已删除；普通纸片、菜单和胶囊均不再创建采样会话。`MaterialSurfaceHost` 仅为启用动态反光的 Aero 表面观察自己的 `HwndSource`、窗口位置、DPI、显示与系统环境变化，不再订阅祖先透明度；仅平移时更新反光画刷变换，不额外要求整个表面重绘。观察器不接管输入或窗口几何，窗口销毁／源释放／卸载时解除 Hook。`DwmMicaApi` 的透明效果和 composition 状态由系统事件使缓存失效，不在移动热路径反复读注册表；仅切换“保持激活外观”不重新安装原生背景。

辅助完整材质曾使用 `DesktopBackgroundCapture` 的一次性 SRCCOPY 快照、拖动半分辨率桌面纹理和 `BackgroundSession` 发布/释放机制。此系统现已删除，侧边、主胶囊和菜单统一使用无需采样的轻量材质。原生纸片的 DWM Mica/Acrylic 不受影响。Aero 的 `MaterialSurfaceHost` 只观察位置与可见性来更新反光视差，不再与截图生命周期绑定。

菜单直接走 WPF 的打开、放置、焦点和关闭路径；历史 `MaterialMenuOpening` 的异步首帧截图、超时及取消分支已经移除。设置切页继续保留原生外壳和同一编辑器；首次 Clear Acrylic 仍等待实际 ContentRendered。`MaterialRelief` 只复用相同深度／法线的 Aero 直边照明，圆角仍解析计算，逐像素结果与未缓存算法对照。历史一次性静态快照决策见 D-054，设置退休见 D-058，代码清理见 D-059；真实 Windows 11、HDR、混合 DPI 和高刷新率观感仍需人工验收。

普通浮动纸片的失焦标题栏由 `PaperWindow.ExperimentalFocusPresentation` 管理：保留原始 HWND 和 shell 布局，`PaperChromeBorder` 只将无内容的背景 Border 收短，并在阴影生成之前裁剪标题内容，形成完整的圆角、描边和阴影。正文保持原位置与尺寸；完全透明区由分层窗口命中机制允许点击穿透，原窗口边缘的缩放区域不会移入正文。此路径仅适用于 `AllowsTransparency` 窗口，折叠、隐藏和 Snap 等边界会恢复完整外框。
装饰性 `SkinBorder`（描图纸、Aero、像素风）暂不参与失焦标题栏裁切；这些自绘材质继续保持完整表面，避免缩短 helper surface 与完整材质绘制叠加。默认纸片及可走基类绘制的表面沿用 `PaperChromeBorder`。

### 5.2 Provider / session 分层

Provider 当前分三类：

- Built-in Markdown。
- fully trusted / unsandboxed Native .NET/WPF plugin。
- 本地 Web plugin，通过宿主 WebView2 运行。

`PaperBodyPluginRegistry` 负责 provider 发现和合同校验；`PaperBodyHost` 负责一张纸当前 session 的 attach / invoke / commit / dispose；`PaperWindow` 仍拥有窗口 placement、paper chrome 和 provider 选择。

插件文件不在当前进程中做热重载。安装、删除或修改插件目录后统一重启 PaperTodo，让下一进程重新完成 manifest discovery 和所需 runtime/DLL 激活。

正文创建失败仍显示已有错误页；主题、字号、激活、失活、缩放等普通会话通知失败只记录本次错误，不提交或销毁现有正文。

### 5.3 外部读写

插件 `Workspace` 与 GUI 侧 MCP 对 Paper/Todo/Note 的共享业务 mutation 统一进入 `PaperCommandService`。该边界负责：

- 参数和类型约束；
- mutation 前提交仍停留在 UI/provider session 的待提交内容；
- 保存成功才完成外部 mutation；
- 保存失败回滚内存状态；
- 提交后刷新必要 UI 并发布外部变更事件。

Paper/Todo/Note 及笔记图片查询只读取当前模型/资产，不提交任何正文、不主动同步编辑器。查询可能暂时落后于正在输入的文字，由原编辑/保存流程正常同步；内容 mutation 的准备、同步保存和失败回滚边界不变。

跨纸片 show/hide/expand 等展示请求只建立事件来源边界并调用既有展示入口，不预先提交其他纸片的内容。公共设置不再在保存前额外提交一遍所有编辑器；序列化时所需的同步仍由保存入口负责。提交后的 UI 刷新只执行一次，异常记录日志，不整段重试。

transport 权限、Web/Native surface 生命周期、Top Bar presentation 和 MCP protocol 不下沉到 `PaperCommandService`；反过来，transport/presentation 层也不建立另一套核心 mutation 实现。

待办提醒的计时与默认展示仍由 `AppController.TodoReminders` 拥有。原先为了补发待办修改事件而在提醒前同步调用插件的隐式钩子已移除：事件 hub 在展示前只冻结尚未发送的用户事件，宿主做完展示/确认后才按用户变化→系统提醒变化顺序分发。新增独立的提前五秒 `TodoReminderUpcoming` 前置事件（Web `todo.reminderUpcoming`），只向显式订阅且具有 `todos.read` 的插件发送；插件如有 `todos.update`，可用一次性 notificationId 在到期前取消本次默认通知。已取消默认展示的提醒仍正常记为已触发并发出 System `TodoChanged`，以免进入重复重试；插件不修改待办状态，也不要求宿主等待 Web 插件回调。无响应则由宿主默认展示，通知失败延用原有重试。事件仍实时尽力投递，无重放/离线队列；Web Runtime 订阅绑定文档 token 并在导航时回收。

### 5.4 Plugin Protocol 2.x

当前最新插件协议是 **2.4**，宿主继续加载 **2.1～2.3** 插件。已有能力保持原语义；使用新增 manifest/API 契约时，插件需声明首次提供该能力的 API 版本或更高版本。宿主不接受 2.0 及更早版本，也不接受高于当前实现的未来版本。

- 2.1 保留 Top Bar、provider Runtime、快捷键、自定义 shortcut action、Mini / Workspace 等既有合同。
- 2.2 新增 `startupPaper.presentation: hidden`、settings `type: action`、公共 Application Settings API 及 `settings.read/update` 权限、提醒已触发状态/事件和 Web Runtime 宿主事件订阅。
- 2.3 为 Paper／Global Top Bar action 增加 `MenuOnly`（Web `menuOnly`）：只进入既有插件操作菜单，不创建顶栏按钮或占据其空间，默认 false 保持原行为；沿用原 scope 的 callback、replace 和生命周期清理。
- 2.4 新增 `NoteAssets.AppendImage`（Web `noteAssets.appendImage`），沿用 `notes.append` 权限。Runtime 的 `Papers.SetCapsulePresentation` 可按 ID 定制工作区任意纸片，Native Runtime 可通过 `CapsuleViews.SetCapsuleView` 为目标提供自绘。
- 新增宿主内部行为、bugfix 或复用既有通用协议原语时不升版本；新增插件可观察的字段、类型、权限、事件、API surface 或新语义时升 minor。破坏既有插件合同才升 major。

#### Protocol 2.1 Top Bar

Top Bar 是宿主 chrome/presentation capability，不是 Workspace 数据 API，而且 **Paper 与 Global 有不同 owner**：

- **Paper scope**：属于当前 `PaperBodyContext.TopBar` / paper-body session，只作用于承载该 session 的纸片。
- **Global scope**：属于 `PaperPluginRuntimeContext.GlobalTopBar` / provider Runtime。该 runtime 只在 provider 当前至少有一张实体插件 paper 时存在；它不属于其中任意一张具体 paper，也不依赖 paper 的可见性、展开状态或 body session。

当前稳定边界：

- `startupPaper` 在启动阶段先决定是否创建/恢复真实插件 paper；之后才按最终实体 paper 集合 reconcile Global Runtime。Protocol 2.2 的 `presentation: hidden` 仍创建真实 Runtime-owner Paper，但普通启动恢复不创建可见 surface；显式宿主 paper action 仍可随后显示/展开它.
- Protocol 2.2 插件 settings 的 `action` 是无持久化值的命令按钮：`paper.*` 复用已有目标选择与 presentation 路径，自定义 ID 复用 provider Runtime 的 GlobalShortcuts handler / Web `shortcutInvoked` 投递，不要求配置热键。可用性由现有实体 Paper / Runtime handler lease 决定，点击时再次核验；不另建 callback、任务或重试协议。隐藏 startupPaper 只在普通启动恢复前归一化，延迟 startupPaper 阶段不再覆盖用户刚刚发出的显示/展开操作。
- 运行中 provider 从 0→1 张实体插件 paper 时启动 Runtime，从 1→0 时 Dispose；删除、隐藏、折叠非最后一张不会撤销 Global action。
- `PaperWindow` 始终拥有顶栏 WPF tree、按钮尺寸/位置、主题、Hover、DPI、字体缩放和 responsive layout；插件只提交 action descriptor。
- 图标只接受短字符或受限 SVG/WPF Path Data；Path 可以按宿主前景色 Fill 或 Stroke，不接受完整 SVG document、WebView 或任意 WPF tree。
- Paper scope 只作用于承载当前 session 的纸片；插件只能请求隐藏 `NewTodoPaper` / `NewNotePaper`，关闭、置顶、标题拖动和窗口生命周期不属于插件可删减区域。
- Global scope 每 provider 只有一个 Runtime owner；仅安装插件、但没有实体插件 paper 时不产生 Global UI。
- Global 点击带目标 `PaperId` / `Type` / `BodyProviderId`；需要读取或修改目标正文时仍走 Runtime Workspace → `PaperCommandService`，Top Bar 不复制业务 mutation。
- Runtime Workspace / GlobalTopBar facade 会把 Native 后台线程调用 marshal 回宿主 UI Dispatcher；paper session presentation 仍沿用自己的 WPF Dispatcher 生命周期。
- 用户设置决定宿主按钮 base visibility，插件 suppression 是最终 paper-local reconcile 层。
- Paper session Dispose 自动回收 Paper contribution。Web body 的 Paper contribution 进一步绑定当前 body document generation；导航、renderer failure 或 body document replacement 会撤销旧 Paper contribution。
- Web Global action 由独立 `runtime.html` app surface 注册。runtime document 导航、renderer failure、最后一张实体插件 paper 消失或 Runtime Dispose 都会撤销 Global contribution；Web Mini 不拥有 Top Bar 注册权。

为什么选择 host-rendered descriptor、Paper/session 与 Global/Runtime 分域，而不是插件直接拥有顶栏控件或把 Top Bar 塞进 Workspace，见 D-022。

#### Protocol 2.5 Bottom Bar

展开的待办与笔记共用宿主绘制的正文底边浮层。声明 `runtime`、`bottomBar`、`papers.read` 和 `bottomBarTargets` 的插件沿用插件管理页的启停状态，无需实体插件纸片。宿主从当前工作区匹配声明的纸片类型，不持久化逐纸片绑定。多个 provider 可分别发布项目；目标移除、插件禁用或 Runtime 结束会撤下相应贡献。全局顶栏与全局快捷键仍依赖实体插件纸片，读写正文仍检查原 Workspace 权限。Web 注册还随 Runtime 文档重置而清除。

每项独立声明侧边、显隐、点击、排序与优先级。排序值越大越靠组外侧，优先级越大越晚省略。两组放不下先合并靠右，仍放不下再从最低优先级省略并在最右显示不可点击的省略号。排序与优先级相同的项目保持稳定顺序。浮层沿用笔记底部比例控件的交互，底距 4 DIP、侧距 12 DIP。比例控件占用宿主保留值 999。取舍见 D-075。

### 5.5 Edge mini

插件可以提供专属 mini、允许迁移的纯 WPF 正文 View、custom/standard capsule presentation 或 plain-text fallback，但 **Edge 的窗口、queue placement、外层尺寸会话和输入 authority 始终属于宿主**。

当前技术方向是“插件贡献内容能力，宿主决定如何安全呈现”：

- Native mini 只接纳 fresh / unparented / pure-WPF tree。
- Web `miniEntry` 使用独立 Web mini surface；它自己的 ready/publication 时序属于 Web session 实现，不把 WebView2 当作可迁移 WPF child。
- 正文 View migration 只对 provider 明确声明且宿主可以安全接管的纯 WPF View 启用。
- 没有专属能力时由宿主降级到 capsule/plain text。

具体 fallback 次序、尺寸和 ready 时序属于当前 contract/代码实现；为什么形成这些边界见 D-018。

### 5.6 插件右键入口、笔记图片与临时弹窗

`PluginPaperActionRegistry` 只拥有 Runtime 对指定纸片的文字菜单贡献；`PaperWindow` 在既有右键菜单中呈现并分发，注册替换、目标删除与 Runtime 结束撤销旧回调。它不构建第二套顶栏，也不改变胶囊呈现或命中机制。

图片读取由 session / Runtime facade 检查 `notes.read`，进入 `PaperCommandService.ReadNoteImage` → `NoteImageStore.TryReadOwnedImage`，在既有存储锁内检查笔记归属与编码大小并返回独立字节，不复制持久化 authority。

图片追加由 Native / Web Body 和 Runtime 的 facade 检查 `notes.append`，与 AI 图片导入共用 `PaperCommandService.InsertNoteImage`。命令向内置 Markdown 笔记末尾添加引用，经 `NoteImageStore` 保存编码图像，同步提交正文后刷新界面并发布带来源的事件。Web 弹窗仍通过创建它的 Body 或 Runtime 写入。

`PluginPopupHost` 为既有 session / Runtime 承载一个临时、可交互窗口。右键与原有顶栏点击传递一次性的屏幕位置；宿主只在显示时约束到工作区，以窗口失活作为关闭边界，不监视原控件或来源窗口的位置。窗口内容与主题由插件处理，壳和释放由宿主处理；它不是 Paper，不延长 provider Runtime 存活，也没有常驻独立窗口入口。

Web 弹窗复用可见 WebView 环境及本地 origin。普通网页/邮件链接交给与正文共用的系统外部打开入口，弹窗自身不导航；下载限制和消息作用域不变。独立文档消息校验仅服务于主题、初始数据、只读图片、向创建者发消息及关闭；不复制通用 Workspace 写入桥。Body / Runtime 网页导航回收对应弹窗和菜单贡献，进程故障分类与现有 Web Runtime 共用。API 用法以 `plugin-samples/README.md` 为准。

### 内置笔记的边缘预览

边缘预览是有界导航内容，不是第二个可编辑正文。`MarkdownEdgeCapsulePreviewRenderer` 捕获一次受限文本，尺寸估算与显示使用相同内容预算；行内语法复用正文的 `MarkdownSemanticSnapshot`，块级保留现有有限预览语义，不解析预算外正文或引用定义。

冷渲染与预热共用唯一的 `PrepareArtifactAsync`：UI 捕获内容、样式、字体、DPI 和资源冻结副本，共享 `MarkdownLayoutWorker` STA 完成 `TextFormatter` 排版，UI 校验外观后组合冻结 Drawing、尺寸、截断状态与全局链接矩形。普通短行也走这条路径，不保留 WPF block renderer、重段落控件或同步渲染退路。保留的短/长行装饰差异只用于兼容既有画面，不再决定 renderer。Worker 不持有 UI 控件、可变语义缓存或业务回调；需求优先于预热，按可见行短批次让出并检查取消，空闲时等待 Dispatcher。

`MarkdownEdgePreviewPreload` 只筛选、排队并缓存合格来源的完整 artifact。边缘浏览开启时，保留全部重内容；不足目标数量时按三档逐步放宽，从后续档位补足，跨档只取缺额。同档优先保留已入选来源，再按稳定注册顺序选择，空内容不占名额。候选只包含当前存活、可见且已进入边缘队列的内置 Markdown 纸片；弱 reader 与有界内容由同一预热队列保留，内容未变时复用分类，扫描逐来源让出 UI。删除、离队或内容变化通过原合并延迟重新选取并补位，不增加轮询或第二套调度。启动恢复直接唤醒首批工作，使用现有 Edge Host 和模型生成预览，不等待折叠纸片的完整 Shell。队列暴露本轮完成 Task 供可选 Shell 预建排序，日常失效与调度仍由队列自身拥有。首次标题和胶囊 UI 初始化不把未变化的 Markdown 内容当成编辑作废；实际文本规范化、编辑及资源变更仍走原失效路径，后续编辑保留一次性合并延迟。每来源最多一份当前结果，不做鼠标邻居预测或固定数量淘汰；内容版本、摘要、宽度、字体、缩放、DPI 和资源必须匹配。预热准备到卡片高度上限，较矮 viewport 本地裁剪；冷 miss 只准备实际可见范围，不把不完整的短结果冒充通用预热。缓存不构造或保留隐藏 View/Body，不借出或归还控件。

`MarkdownEdgeCapsulePreviewViewport` 是唯一的准备、取消和发布 owner：命中取 artifact，未命中异步调用同一个 builder，两者都进入 `Publish`，挂载一个正文绘制面及原生链接控件。只有完整结果发布后才启用正文输入；链接的捕获、释放、焦点和键盘由 `MarkdownPreviewLinkHit` 保留 WPF 行为，完全裁掉的链接禁用，背景仍交给打开纸片手势。同一视图、内容和尺寸可短暂收起后复用；内容、外观、DPI 或尺寸失效重新准备，卸载释放挂载元素。

需求的源版本与可选预热缓存资格分开：清空缓存不能阻止当前预览正常生成，但源已失效、上层刷新尚未送达时，旧版本仍不得准备或发布。关闭、移出队列和清空撤销缓存资格；有效预热请求被需求打断后可重新排队。Host 尚未就绪或尺寸暂不可用的 reader 休眠保留，只由 Host Loaded/Visible 或容量恢复唤醒；菜单、输入锁和手势不再被当作 artifact 准备资格。恢复一个来源不会打断另一个来源正在进行的预热，失败或永久失效目标不持续轮询。Host 仍提供资源、DPI、尺寸和实际输入边界，`Describe` 仍在 UI；正文等待不持有动画/窗口交接屏障，不改变 D-027 的编辑正文语义。当前选择及历史取舍见 D-035。

## 6. Edge Capsule V3 Lite

V3 Lite 的当前方向不是“再叠一个更聪明的代理”，而是保持 **单一 per-paper presentation authority + 极薄 native/compositor 边界**。

### 6.1 单纸片状态与呈现

主链：

```text
OS / WPF / controller event
        ↓
EdgeCapsuleIntent
        ↓
EdgeCapsuleReducer
        ↓
EdgeCapsuleModel
        ↓
EdgeCapsuleTargetPlanner
        ↓
EdgeCapsulePresentationPlan
        ↓
EdgeCapsulePresenter reconcile / transition
        ↓
EdgeCapsulePresentationFrame
        ↓
EdgeCapsuleHost.Apply(frame)
```

`EdgeCapsuleReducer` 决定单纸片业务状态；`EdgeCapsulePresenter` 是该纸 desired model、target、transition、applied presentation 和 dirty/deferred work 的唯一 presentation authority。

Pointer intent 先服从 model 的逻辑准入：`Slot=None` 或 `PeerReorderActive` 时，`SamplePointer` 不得恢复 `PointerOverSurface`。Detach 可以先于旧可见 frame 的清理，旧 `InteractiveBounds` 仍命中不能重新建立已经撤销的逻辑归属。合法 docked/floating 手势仍保留 attached slot，重新 Attach 后恢复正常采样；结构断言和正常物理命中规则不放宽。

`EdgeCapsuleTargetPlanner` 是纯 desired-model → shape/layout planner，一次生成完整 `EdgeCapsulePresentationPlan`。关闭悬停预览时的完整标题宽度和零字标题可见性也进入同一 layout/target/frame 合同；host capacity 提前覆盖标题展开宽度，普通悬停不反复缩放 HWND。Docked surface 与 `FloatingFree` 是互斥外形；floating 的宽度、圆角、关闭区和其他 shape 语义不由窗口构造参数或拖拽路径另行拼装。

`AppController` 可以协调跨纸片 session、向多张纸 dispatch intent、捕获事务 frame，但不维护第二份 per-paper desired model。

Measure / display-metrics 也是同一 presentation reconcile 的输入，而不是第二套状态入口：非拖拽时更新 layout snapshot 并从当前已呈现帧 retarget；正在 docked/floating drag 时相关 refresh 延后到 gesture 边界后处理，不反向改写 Hover / Active / slot / gesture 语义。

### 6.2 Queue placement 与 geometry

默认队列由 monitor + edge 标识。启用自由队列后，同一边缘的队列通过可选的实例 ID 区分。`EdgeCapsuleQueueCoordinator` 只负责 index、master offset 和 slot count；`EdgeCapsuleGeometry` 只负责 monitor/edge/DIP 到物理像素矩形。

`EdgeCapsuleLayoutSnapshot` 捕获的是**目标 monitor** 的 `MonitorGeometry` 与 DPI；docked 物理矩形必须基于这份目标显示器事实计算，不能退回主 `PaperWindow` 的当前 DPI 或在动画/measure 路径重新复制一套换算。共享 capsule 尺寸和队列布局参数从 `PaperLayoutDefaults` / `EdgeCapsuleLayout` 等统一来源进入 layout/planner。

队列保持完整顺序，不引入分页/自动隐藏 overflow。分页会把 placement 问题升级成另一套 visibility/state ownership，因此当前方向仍是连续完整队列。

Presentation contract 区分：

- `Bounds`：当前真正可见的 capsule rectangle。
- `HostBounds`：bounded docked HWND 的 native capacity。
- `InteractiveBounds`：当前真实输入区域。

透明 capacity 不属于交互区域。

Free queues extend the existing queue identity with an optional persisted instance id. While free queues are enabled, Ctrl chooses a whole queue but does not change its drag phase: it slides along the edge until the normal sideways threshold or monitor crossing. The held capsule, rather than the full carried block, selects the merge entrance. All insertion slots, including the first member slot, retain the target head and move the suffix down; the merged queue moves upward only as far as needed to fit above the work-area bottom. Independent placement and insertion both preview a landing stack; independent stacks distinguish their short master from ordinary members. An independent drop fits into its selected adjacent gap before moving neighbours. A short gap previews only the fixed space deficit, based on resting positions; moving below or away withdraws that displacement. It never searches a different queue gap. Passive monitor/mini-preview spacing is derived and is not persisted. Preview and commit share the same prospective membership/anchor plan and the existing coordinator, reducer and presenter. That plan also closes a detached member's source gap; returning to the source reopens its selected slot through the same preview cache and cancellation lifecycle. In free-queue mode each instance owns its own master: clicking collapses only that queue, dragging its master moves only that group, and merging keeps the destination master. A collapsed queue's hit-test and collision footprint is only its visible master; its hidden expanded slots cannot accept a drop. Switching to legacy mode retains the instance identities, anchors and collapse memory; legacy mode itself uses one master per physical edge. Ctrl then follows ordinary single-capsule dragging; the master remains the whole-edge transfer entry. Both free and legacy master transfers refresh the landing ghost from the shared floating host movement callback. For the original design and later placement changes, see D-066 through D-069. For Ctrl-dragging in legacy mode, see [D-072](DECISIONS.md#d-072--ctrl-整队拖拽归属胶囊自由队列).

### 6.3 Surface 切分

每张 docked capsule 由独立 `EdgeCapsuleHost` 长期拥有真实 HWND 和完整 WPF visual tree。Host 是 **bounded live host**：native capacity 稳定且有限，可见 shape 在其中由 WPF 变化。

跨队列/脱墙拖拽使用独立、进程级复用的 `EdgeCapsuleDragWindow`，不把 docked host 变形成自由 floating pill。

开启 collapse-all master 时，每个队列的 `MasterCapsuleWindow` 占 slot 0，只拥有自身 presentation/gesture，不持有真实 paper 的第二套 presenter state。主胶囊纵向拖动仍只改变该队列的起始高度；横向脱墙后由 controller 建立一次 queue transfer，成员临时 retract，并租用同一个进程级 `EdgeCapsuleDragWindow` 作为普通 `FloatingFree` 外观。普通胶囊与主胶囊共用浮层的 Render 准备、原生拖动及目标就绪后的 flush/cover 释放；各自 owner 保留单纸片 presenter 或整队业务。队列提交先完成当前布局计划与旧 master 清理，再进入可重入的目标呈现边界；已提交事务不再取消仍由调用方持有的浮层 lease。松手只原子更新起拖时实际占槽成员的 monitor/edge、队列起始高度与 collapse 状态，再回到正常 arrange；隐藏或不占槽的纸片保留原队列身份与配置。事务捕获源队列的持久 monitor 别名，提交前重新核对逻辑成员和顺序；成员变化则取消，不把显示器断连后的 live fallback 或临时 retract 当成成员变化。取消恢复手势按下时起始高度的数值与缺省状态；master 本身不变成 Paper，也不新增 presenter authority。

### 6.4 WPF 与 DirectComposition

当前明确的职责切分：

**WPF / bounded host owns shape；DirectComposition owns translation。**

WPF / Presenter 负责：

- Resting / Hover / Active / Preview 的可见宽高；
- rounded geometry；
- 内容布局与 opacity；
- `InteractiveBounds` 等 presentation contract。

DirectComposition queue proxy 负责：

- 从真实 HWND 建立 live surface；
- 保持 surface identity / size；
- 只做 X/Y translation；
- 在真实 HWND 已受 cover 保护时帮助 queue 成员完成位置移动和 visual-authority handoff。

边缘浏览材质由已呈现帧的 `DockedPreview` 标记选择：`EdgeCapsuleHost.Apply` 在几何更新前让 `SkinBorder` 使用同材质固定色调与 alpha 的静态表面和细高光，展开／收回期间不随大小、强弱档或采样准备状态改变底色，不进行桌面采样、像素着色、法线条纹重建或指针光效订阅。退出浏览的形态过渡仍保持此路径，回到紧凑胶囊终态后恢复普通材质；不改变 frame、内容、命中或 HWND ownership。

当 queue proxy 保留真实胶囊 HWND 作为 live source 时，不再存在辅助材质采样、截图租约、静态场景缓存或终点补采样。Proxy 继续负责队列成员的可视遮盖和平移，compositor handoff 在归还真实 HWND 的 visual authority 后才解除 cover / cloak；原有代理边界、输入区域、反转与取消收束协议保持不变。

Production translation backend 不承担 snapshot、clip/scale/effect resize 或另一套 deferred-resize presentation model。需要 shape/size 变化时，回到 WPF bounded host 或明确 native fallback 边界。

### 6.5 Visual authority 与 handoff

真实 docked HWND、queue compositor cover、floating drag HWND 是显式 visual authority。任何 publication、successor、handoff 或 rollback 边界都必须保证至少有一个可见 authority。

同队列 successor 继承 predecessor 当前 live authority 和可见 sample，而不是 dispose 后冷启动另一套互不相关 proxy。端点提交期间 predecessor 仍可继续移动；successor 校准起点后，显示取样、输入命中、点击坐标转交和下一代临时 cover 均使用本代 `VisualState` 实际提交给 DComp 的起止偏移及同一动画时钟，不能继续沿用较早捕获的 plan 起点。该校准只调整平移，WPF 的形状、内容、opacity 和真实端点容量仍沿用原有 presentation contract。

普通排序、自由队列独立落位／插入／合并及源组补位均消费当前落位计划，按队列分别提交 translation，不把彼此独立的位移合成跨队列 ownership 事务。相邻队列的 master 作为真实 HWND source 与成员共享 cover、动画时钟和输入交接；它仍只拥有自身 slot 0 几何，不创建 PaperData 或 per-paper presenter。被拖动的 capsule／master／整队继续直接跟手；单颗拖出后留在源组的成员及被动让位的源组 master 仍参与动画。保留落位类型、位置及邻组位移的现有缓存判断，相同落位不重新启动；落点虚影保持即时反馈。source 集合、尺寸、输入角色和 output 容量兼容时，在现有 cover 下提交新端点，再从当前可见位置重设同一批 visual 的平移；无需重建 surface 或重复 cloak／uncloak。成员变化仍走既有 successor 交接，环境不兼容时安全退回真实窗口。 output HWND 发布、successor 接替和原地 retarget 时，由 controller 从同队仍直接呈现的 capsule／master、当前携带组及有效 floating lease 的真实 HWND 解析 Z-order 上界；proxy 排在这些可见置顶窗口之后，收起成员始终从 master 下方经过。层级只在这些发布边界提交，不激活窗口、不在动画帧中反复置顶。浮动主胶囊接管前先提交源组收起事务，避免其 Snap 请求覆盖下一次落位的让位动画。

代理收到按下消息时保存原始客户区坐标转换得到的屏幕位置和按键状态。只有这次按下触发的同步 authority handoff 当场成功，才把该按下消息转交给真实端点；一旦需要 completion retry、cover 丢失或目标已失效，就直接丢弃该按下，不跨重试保存或迟到重放。该路径只转交原始按下消息，不承诺合成完整按下—抬起手势；正常 Windows 输入仍由真实端点接管。

Proxy 动画逻辑结束不等于 real WPF 已经可以接管。只有 terminal real/WPF presentation 已完成必要的 apply/layout/render/verify 边界后才撤 cover；completion timer 只负责发起完成尝试，不作为 correctness proof。动画准入可使用近似帧比较，但结束或取消 timeline 后必须提交精确的 target frame，不能沿用仅在容差内相等的 opacity／材质状态，否则会与 handoff 的精确一致性验证永久冲突。真实失败仍走既有有界 retry 与 cover-loss 生命周期，不把普通终帧不一致伪装成 compositor 丢失，也不通过新增恢复层或放宽 verify 掩盖它。

Display/DPI、z-order、drag 结束、隐藏/关闭 Edge 模式等生命周期边界如果会让现有 surface/queue 失效，先结束或恢复当前 visual authority，再清理 preview、retraction、临时 placement/transaction 等 transient state；这些临时状态不能跨失效边界残留到下一次显示或重新启用。

### 6.6 Pointer、Preview corridor 与帧节拍

Hover/Preview 的最终物理 truth 来自当前 presented/applied `InteractiveBounds`。WPF/native enter/leave 主要负责唤醒采样，透明 `HostBounds` 和 proxy envelope 不能扩大 hit area。进入／离开 `DockedRetracted` 的主胶囊整队 proxy 是纯视觉 authority，output HWND 在 cold stage 之前一次性切到原生 layered + transparent passthrough；该 native 模式不在同一 HWND 上反向恢复。master generation 释放后直接退休这一 output host，后续 interactive proxy 使用新的／未进入 passthrough 的 host；同一 host 的 successor 不能跨越 master/interactive 输入角色。不能只依赖 envelope 内的 `HTTRANSPARENT` 来承担跨应用穿透。

Preview session 建立后，当前 owner 是 queue-wide 的 pointer arbiter：owner、候选 target、transfer corridor 和 outside 都由同一 controller 路径解析，host/WPF 输入适配层只提供物理采样，不复制另一套 preview 状态机。owner 与可浏览候选的 `InteractiveBounds` 是真实命中区；连续可交互成员之间的 transfer corridor 只是允许指针跨空白移动的临时连续区域，不是新的 capsule hit area。指针真实离开合法 transfer region 时属于硬边界，预测逻辑不能把 outside 改写成 inside；pointer capture 期间则暂停这类离场判断，避免正在进行的交互被 corridor watcher 抢走。

首次没有 preview session 时，经过验证的真实物理命中可以直接建立 owner；仅在单颗、整组或主胶囊拖动结束后，首次候选复用现有 activation intent 的短暂驻留与稳定判定，浮动回落在最终恢复输入时重新开始该判定。计时回调重新验证当前 InteractiveBounds，指针转向其他胶囊或离开即取消旧候选，不延迟 visual authority 交接。已有 session 内的 A→B transfer 继续使用当前 residence/stability/predictor policy。具体毫秒数和灵敏度属于实现参数，留在代码。

同一 Dispatcher 的 presenters 共用 `EdgeCapsuleFrameScheduler`，transition 只由 `CompositionTarget.Rendering` 推进。每次合法通知按共享 QPC 时间推进；`RenderingTime` 是 WPF 的预计呈现时间，可以被不同通知复用，不用它充当唯一帧编号去重。待处理 reconcile 与 visual transaction deferral 只阻挡所属 native batch group，其他就绪队列继续逐帧推进；跨队列事务仍按同一 transaction group 原子处理，原生 apply 重入保护不变。没有就绪队列时暂停 Rendering 订阅，更新或事务的最后一个 owner 释放后重新检查并恢复订阅；全部结束后取消订阅。

`EdgeCapsuleRenderDemand` 为仍有活动 transition 且当前就绪的 native batch group 保存独立请求截止，以该组实际采样使用的 QPC 刷新。共享的可重设单次 timer 只将一个带 generation 的请求送回 UI Dispatcher；执行时重新核对组的就绪状态，通过公开 Rendering add 路径请求 WPF 工作，并在 `finally` 移除临时空 handler。它不采样 pointer、不推进 frame、不补算错过的历史帧，也不承诺固定帧率；具体请求延迟留在代码。

组失去活动动画或受到 reconcile、transaction、外部 native apply 阻挡时，撤销其旧截止；无就绪组、取消或 shutdown 时撤下待执行请求。组恢复后重新建立请求资格，无关组的合法采样不延后另一组的截止。工作线程只接触截止、generation 和单个投递槽，不访问 Presenter/WPF 状态；取消或重启可同步进入 Dispatcher Hooks，旧回调不得覆盖新代。shutdown 在事件入口先锁存，再撤销 demand 与订阅，避免后续事件处理器在 Dispatcher 状态字段更新前重新激活。

普通 reconcile 使用 Render 优先级并保留原有 owner registration；真实 Host 输入需要提前处理时，将同一待执行操作提升到 Send，完成后释放原 registration，不另建一套输入或帧状态。上述 demand 已用于正常运行，Debug 观察开关不决定其是否启用。

Debug 包可显式启用内存诊断：`EdgeDiagnosticObservation` 观察既有输入、调度、presentation 与 native 调用，使用独立的观察编号关联事件，不拥有或推进 transition，也不额外订阅 Rendering。`EdgeDiagnosticJournal` 在有界内存中保存 QPC 事件和原有调试文本，退出时封存为独立进程/session 的日志；采集期不启动日志写盘计时器。容量耗尽明确记丢弃数，异常退出尽力封存，强制终止不保证保留。调度回调和 WPF applied frame 仍不是物理显示帧，测量方法及开销对照见 E-006。

定位等待可在上述 Debug 采集之上显式开启 `PAPERTODO_EDGE_DEEP_OBSERVATIONS=1`：`EdgeDispatcherLatencyObservation` 通过现有 Dispatcher hooks 和提交前通知读取已经存在的 WPF MediaContext；私有字段缺失只降低可观察能力，不成为运行依赖。`EdgeNativeLatencyObservation` 检查进程和线程归属，仅对当前 UI 线程自有 HWND 建立 subclass，在原生几何批次内记录下游消息耗时，原参数和返回值原样转发一次。两者退出时解除观察，不新增 Rendering 订阅、调度操作或补帧计时器；Release 不编入。深层采集有成本，仅用于诊断，不能据其回调/消息耗时声称物理帧率；同包关闭对照、实际 WPF 调用点和边界见 E-008。

进一步显式开启 `PAPERTODO_EDGE_MESSAGE_OBSERVATIONS=1` 时，`EdgeMessageLatencyObservation` 观察现有 Dispatcher/MIL/WM_TIMER 的队列时间，只对当前进程 UI 线程自有的 MIL 通知 HWND 建立有界 subclass，保留原消息链和返回值；可再以 `PAPERTODO_EDGE_DWM_OBSERVATIONS=1` 读取公开 DWM 时钟。队列年龄用 Win32 `GetTickCount` 与 `MSG.time` 的同一时钟域，毫秒单位不代表毫秒精度；它不能测量定时器应到未到的时间。观察器不提交渲染或请求高精度计时，随既有深层观察解除，Release 不编入；同包开销对照和证据边界见 E-013。

这些原则的历史原因、失败路线和不可回退点见 D-005～D-014；当前可撤销 render demand 见 D-038，D-032 保留此前移除直接补帧与建立 owner 屏障的历史。

## 7. OS 与全局集成

`AppController` 还协调：

- Hardcodet tray icon / context menu；
- 全局快捷键；
- foreground fullscreen 检测和 topmost avoidance；
- display metrics / DPI 更新；
- Todo reminders；
- virtual desktop integration；
- 可选窗口 magnetism / tether 等实验 runtime；
- GUI 侧 MCP runtime。

全局 watcher 可以触发 visibility、z-order、monitor placement 等变化，但进入具体 Paper/Edge surface 后，仍应回到对应 subsystem authority，而不是在 watcher 中复制 geometry 或 presentation state。

全局快捷键由 `GlobalHotkeyBroker` 统一注册和分发。只有已生效的侧边胶囊快捷键使用小键盘时，才启动独立消息线程 `PaperTodo.Keypad` 承载 `WH_KEYBOARD_LL`，用于区分小键盘产生的导航键与独立导航键。钩子只读取已提交的按键映射快照，匹配后向宿主隐藏窗口投递 `WM_HOTKEY`，由界面线程分发命令。该线程收到 `EVENT_SYSTEM_DESKTOPSWITCH` 时清除按键和临时 Shift 状态。最后一组相关快捷键停用后，线程解除监听并退出。

`GlobalHotkeys` 中已有启动序列但缺少对应 `*.digits` 的配置沿用旧版主键盘 1～9。新增的 0 仅在空闲时生效，显式绑定和暂停期间保留的插件快捷键优先。规范化及保存时保留这一缺省状态，直到用户重设该序列或选择数字键来源，此后十个键都参与冲突检查。

托盘当前基于仓库固定的 `vendor/wpf-notifyicon` 和 WPF `IconSource`；选择该路线的历史原因见 D-017。

外部窗口绑定仍由同一 `ExperimentalWindowAttachmentSession` 持有会话状态。目标最小化、隐藏或被系统 cloak 时固定隐藏真实纸片，目标恢复后沿同一会话恢复；不再保留替身胶囊或可选的跟随显隐／最小化行为设置。目标关闭时清除失效 HWND/PID 身份，保留程序路径、目标标题及贴靠关系，并恢复可操作的纸片；已有 `ExternalWindowTracker` 的窗口显示/前台事件负责发现重新运行的目标，不新增轮询或核心数据字段。关联图标的双击与右键取消共用解绑入口；打开程序优先恢复既有窗口，未找到时按记录的程序路径启动。已关联待办的纸片从同一图标打开所属纸片，批量取消关联沿各待办纸片已有撤销边界完成。

纸片名称的输入限制与显示投影分开：`PaperTitleText` 保留完整有效名称供编辑、导出和外部读取，`PaperDisplayTitle` / `PaperCapsuleTitle` 按当前长度限制显示内置标题。调整限制、恢复默认和读取持久化数据不按用户显示上限改写已有名称；未修改的改名提交也不截断原名。

### 7.1 单纸片菜单与顶栏快捷操作

展开纸片的 `···` 与外框右键复用 `PaperWindow.BuildPaperContextMenu`，边缘胶囊通过同一构建器的 surface 参数进入。纸片收展时沿用各自的菜单实例，打开时按当前形态和顶栏可见状态刷新。正文、图片及插件可提供自己的上下文菜单，插件只贡献 descriptor，不持有宿主菜单生命周期。

`PaperTopBarShortcuts` 解释全局 `TopBarShortcutOrder`、`TopBarPinnedCount` 和 `HiddenTopBarShortcuts`。适用性与显式隐藏只在呈现时过滤，不改写排序或关闭功能；Todo 与 Note 共用配置。旧列表和布尔字段仅参与已有迁移，运行时读取当前配置。内置顶栏按钮整组显示或整组临时收纳；插件动作及状态文字使用剩余空间。 工作台也使用这套顺序；首次升级仅将工作台固定到顶栏、外部编辑移入菜单，之后保留用户配置。

普通纸片菜单按按钮**实际是否可见**去重，不只检查固定配置。边缘胶囊没有顶栏，因此保留工作区入口，即使该快捷项被配置为显示在顶栏；功能关闭和用户显式隐藏仍由原有条件处理。普通折叠胶囊和窄窗口收纳同样不依赖不可见的顶栏入口，工作区没有单独的重复显示例外。

`PaperWindow.Workspaces` 的 `PopulateWorkspaceMenu` 统一生成切换、移动到和新建内容；顶栏名称菜单和纸片／胶囊子菜单只提供不同容器，不维护不同功能清单。`TopBarNamePicker` 只决定顶栏左键展开名称菜单还是调用既有循环切换，不改变其他菜单的内容，顶栏右键没有单独的工作区菜单处理分支。关联拖拽仍复用原有 drag handler。

「运行脚本」使用工作区级 `TopBarScript` 配置，和快捷显隐一起按既有设置跟随主工作区规则继承。编辑窗口只保存配置；未配置时运行入口打开编辑窗口，有内容时才执行。`ScriptExecutionService` 由脚本胶囊与快捷入口共用，统一首行前缀解析、引擎选择、窗口显示、常驻／单次进程、临时脚本文件及退出清理；调用方只提供正文和失败提示，不创建临时纸片。无前缀的快捷脚本按默认引擎解释，不改写输入；脚本胶囊仍要求独立首行前缀。主动停止沿用现有进程登记撤销执行归属，迟到的非零退出不再报告执行失败；工作区成功交接后才按实际停止的单次进程／常驻会话类别汇总告知，退出与回滚不告知。

### 7.1.1 Studio 编辑窗口

工作台是可同时打开多个窗口的 presentation：`ExpandedEditorWindow` 提供可在任务栏/Alt+Tab 出现的标准 WPF HWND、外框和单一正文插槽，不负责另一份 Paper 数据或编辑会话。选中纸片时，`PaperWindow.ExpandedEditorVisualLease` 将原有 `PaperWindow` 的 `_shell`（包含该纸片的原生顶栏、内置 Note/Todo 或插件 Body）临时借入插槽，并隐藏原 PaperWindow；启用侧边胶囊时保留原有边缘入口，借用期间独立于普通展开纸片的胶囊显示偏好，点击或边缘快捷键直接唤回工作台；纸片自身仍拥有 MarkdownTextBox、待办输入与插件会话。左侧列表由每个 `ExpandedEditorWindow` 单独拥有一份，使用回收式虚拟列表并按条目更新；切换时将同一侧栏挂到新 shell 的正文行，保留列表和滚动位置，仅归还上一份正文 visual、借入下一份，工作台 HWND 不变；原有输入坐标、焦点、弹窗与插件可见回调使用当前承载窗口。归还时提交当前编辑并恢复原 PaperWindow/胶囊形态，工作台 HWND 的尺寸不能写入 PaperData 普通窗口几何。工作区结束、删除纸片、关闭或退出前必须解除借用。工作台外壳使用不透明 `PaperBrushKey`，不继承普通 Mica HWND 才能合成的透明底色；原 WPF 顶栏和用户快捷键顺序保留，不增加第二条原生标题栏。

工作台与普通纸片共用全局 `PaperTopBarShortcuts` 排序及溢出菜单：工作台入口只是可排序快捷键，退出状态使用不同的居中矢量图标；原有关闭按钮仍在最右侧，工作台中显示 × 并遵循折叠成胶囊的交互（胶囊功能关闭时退回隐藏）。工作台（含空白窗口）与长图预览各自的 HWND 在创建和设置变更时应用 `HidePapersInCapture`。工作台宿主继承当前纸片的置顶偏好，正文切换不改变宿主 HWND 和 Alt+Tab 入口。借出正文后，顶栏本身显式拥有纸片右键菜单，避免菜单仍只挂在未借走的 `PaperChrome` 上。桌面纸片初始只创建工作台入口，首次借入工作台时创建窗口按钮，首次在工作台显示内置 Markdown 正文时再创建格式工具栏与统计控件，后续复用。侧栏覆盖正文行完整高度，Markdown 工具栏仅占右侧正文宽度；选中项与悬停采用圆角。切换或关闭工作台时先归还正文，按 `PaperData.IsVisible` 判断桌面可见性。隐藏纸片保持隐藏，桌面可见的纸片收成胶囊（不支持胶囊时隐藏）。显式返回纸片可恢复桌面显示。归还过程不能抢占焦点或覆盖工作台。内置 Markdown 编辑区通过 AvalonEdit 原生 gutter 显示实际行号，归还普通纸片时关闭行号。工作台外框去掉第二条描边，WPF 内容和实际 HWND 都执行圆角约束，最大化时去掉装饰圆角。

工作台宿主是系统关闭的唯一入口：Alt+F4/任务栏关闭只能完成一次 WPF 关闭流程，释放正文后再折叠原纸片，不能在 `OnClosing` 中同步再次调用 `Close()`；Ctrl+W 和顶栏中键借由 `_shell` 的输入转发复用纸片已有关闭动作。宿主最小化时，外部激活操作先恢复工作台；外部折叠操作应通过宿主归还 `_shell` 后再折叠原纸片。侧栏内容来自当前工作区的权威 Paper 集合，在新建、删除、改名和外部提交/回滚后刷新。导出与 Markdown 提示对话框必须以实际承载窗口为 owner，而不是隐藏的原 `PaperWindow`。

工作台的整篇图片导出从当前 `MarkdownTextBox.Text` 捕获只读快照，`NoteImageExport` 用 Markdig 和共享图片标记预处理生成冻结的 WPF Drawing；不创建第二个编辑会话，也不更改源码、撤销或选区。行内 HTML 仅消费既有 `MarkdownSemanticSnapshot` 验证后的格式与标记范围，未支持的标签保留为文字；图片尺寸由 `MarkdownImageDisplayOptions` 提供编辑器与导出共用的计算，解码降采样不改变原始尺寸语义。专用短生命周期 STA 负责排版和分条绘制，预览与 JPG/PNG 使用同一冻结结果。图片预览复用普通导出的工作区门控；关闭预览取消排版，并等待正在进行的图片读取结束后释放门控，避免旧导出访问已切换的图片库。预览窗口沿用 PaperTodo 的主题色、圆角按钮和自绘标题栏；底部单按钮切换 JPG/PNG，体积估算复用排版过程：`NoteImageSizeEstimate` 统计实际输出文字的字符类型、字号与代码字体，分别累计汉字、假名、韩文和窄字符，并计入引用框与复选框的固定开销，并使用图片已读取的编码字节数、原始尺寸、格式和最终绘制尺寸计算经验值；JPEG 另从现有字节的文件头读取量化表与采样比例；PNG 按块长度读取颜色类型、位深、调色板与透明标记，并累计 IDAT 长度，按原图颜色模式改善粗估。两者均跳过附加元数据及编码图像正文；不额外光栅化、不读取或抽样像素、不调用编码器、不创建文件。冻结 artifact 只携带两个预测值，预览出现时直接显示，格式切换不再计算。以常见笔记的约 50% 误差为目标，不保证任意图片的误差上限；原图元数据无法完整描述图片内容，跨格式及缩放时尤其可能偏离。该选择只改变 Windows 文件保存对话框的初始格式，用户仍可在保存窗口中切换；超过 JPG 高度上限时，预览立即提示并选择 PNG，保存窗口只提供 PNG。实际 JPG 编码仍固定质量 90。两个格式共享分条渲染，不创建整篇超高位图。`NoteImagePngWriter` 按扫描行写入同一 PNG，`NoteImageJpegWriter` 将固定内存的 BGR24 像素条带直接写入 Windows WIC 编码器；两者均通过临时文件原子保存，失败或关闭预览不覆盖已有文件。

每张纸的可选 `PaperData.ExpandedEditor` 只保存编辑器普通窗口边界、最大化与侧栏状态，随工作区核心状态进入既有 `StateStore` 保存流程；不覆盖桌面或胶囊几何，也不在程序启动时自动弹出编辑器。正常保存和正文归还前采集窗口状态，显式外部重载及终止阶段不反向提交旧状态。光标、选区和正文滚动由同一存活编辑器自然维护，不再保存或重放文档坐标，旧 `NotePosition` 字段按未知 JSON 字段忽略。内置笔记的右下角统计由 `PaperWindow.EditorStatistics` 管理，可打开位于借出 shell 内部、无阴影和描边且不接管输入焦点的同主题统计浮层；浮层随编辑区布局约束，不创建独立 Popup HWND，按全文与当前选区显示物理行数、正文字数及原文字符数。`NoteTextStatistics` 复用共享 Markdig pipeline，后台从一个不可变正文版本生成源坐标计数索引；正文字数排除语法、目标地址、内部图片尺寸标记与空白，原文字符数只排除空白，均按 Unicode 字符计数。输入与选区通知合并更新，每张当前编辑纸片最多一次计算在途；正文未变时选区直接查询索引，选中的语法或地址不会被当作独立正文重新解析。返回结果核对正文版本，并读取最新选区；切换纸片、归还正文或宿主失活时关闭弹窗。

`AppController.OpenStudio()` 是 `--studio` 与托盘入口的打开语义：已有窗口时激活最近使用的一扇并恢复最小化，没有窗口时打开真实空白工作台，默认展开左侧列表并提供新建笔记／待办。空白界面不持有或创建 Paper；用户选择或新建时才借入正文。普通冷启动按原规则显示纸片，最后激活工作台，不修改其他纸片的可见／置顶状态。`StudioIcons` 与 `StudioMarkdownToolbar` 只共享矢量与正文编辑命令，不接管文档、图片、设置来源及宿主生命周期。

工作台入口参与同一顶栏顺序。`TopBarDefaultsVersion` 与顺序、固定数量一同作为可继承设置保存；本次升级仅执行一次，将工作台固定到顶栏、外部编辑移到菜单，包括已有这两个操作的旧测试版配置。其他操作顺序保持不变，之后用户调整的布局不会在重启时再次覆盖。

### 7.2 单窗口交互手势

单张展开纸片的窗口级关闭手势由 `PaperWindow` 接入，但**不复制关闭业务语义**：

- `Ctrl+W` 在 HWND 边界注册，使纸片已经成为前台窗口但 WPF 暂时没有 keyboard-focus target 时仍能响应；`PreviewKeyDown` 只保留为 WPF routed-key fallback。
- 标题区中键采用 mouse-down / mouse-up 同区确认，只在展开且未进入高级交互锁定时触发。
- 两种手势最终都向现有 `_closeButton` 发送同一个 routed `Click`，因此“关闭按钮此刻意味着折叠、隐藏还是其他既有策略”仍只有一个 owner，不在快捷手势中复制。
- 从 `NOACTIVATE` 胶囊显式打开纸片时，在初始形状就绪后、边缘队列交接和展开动画启动前请求激活，以 OS foreground HWND 为最终 truth；必要时补 `Activate` / foreground 请求后再 `Focus`，避免 WPF `IsActive` / focus 状态残留在旧窗口。鼠标事件后的焦点修复只在同代纸片仍拥有前台时执行，不排队重试激活；同步激活引发的回调若取消、反转或关闭纸片，不再启动旧动画。

纸片实际隐藏与销毁前共用 `PaperWindow` 的前台交接入口，以当前 OS foreground 和实时 Z-order 选择仍可操作的下一窗口；批量隐藏已标记不可见的纸片不参与接替。业务关闭语义、数据删除与辅助 owner 生命周期不由此入口改变。后台撤下、退出和用户已切走时不主动激活；不保留旧前台窗口、不排队重试抢焦点。

### 7.3 匿名使用统计

`TelemetryService` 是可关闭的独立统计子系统：只聚合每日使用计数和粗粒度运行环境，不上传纸片/待办/Markdown 正文、图片、路径、剪贴板或机器/硬件标识；crash 只保留计数与粗粒度签名。关闭后停止采集并清除未发送统计。

每次保存先在统计状态锁内生成完整 JSON 快照，再由单个后台写入器顺序替换 `telemetry.json`；尚未开始写的快照只保留最新一份。定时采样不等待磁盘，关闭统计及正常退出会等最后一次写入尝试完成。

上传是异步 best-effort 的 `daily_usage` 批次，不影响产品正常行为。客户端使用随机安装 ID 和确定性 `report_id`；接收端只接受白名单字段，原始日志允许 at-least-once，分析时按 `report_id` 保留最新记录去重。

## 8. 仓库结构

- `src/`：主程序 C# 源码。
- `Resources/` 的 `Strings.resx` 是中文原文，en、ja、ko 各有一份对应的 `Strings.<语言>.resx`。`Strings` 在进程内只读取一次程序目录中的可选 `Strings.resx`，仅接受已知键的纯文本。设置界面与 API 共享 `UiLanguages` 的可用选项。选择 `custom` 后，缺失或无效的词条回退到英文，系统区域设置仍负责排版、日期、数字及插件语言。文件整体不可用时，已保存的 `custom` 按英文处理。
- `PaperTodo.Plugin.Abstractions/`：插件 ABI / host contract。
- `plugins/`：可直接加载的插件产物；`plugins/data/` 保存宿主管理的插件状态。
- `plugin-samples/`：插件源码、示例和构建说明。
- `native/`：PaperTodo 自有 native 组件，例如 LMDB bridge。
- `vendor/`：固定版本 vendored dependency / submodule。
- `assets/`：图标和静态资源。
- `doc/`：当前架构与历史决策文档。
- `website/`：GitHub Pages 站点资源。
- `.github/workflows/`：CI / Release / Pages 部署。

根目录保留项目入口和仓库级入口：`README`、`CHANGELOG`、`AGENTS.md`。

---

## Built-in Note Markdown semantic / presentation

内置 Markdown Note 只有一份 `MarkdownTextBox` / AvalonEdit `TextDocument`。编辑态与浏览态不创建第二份 rendered document，也不走 HTML/WebView。

```text
MarkdownTextBox
    ├─ input / caret / selection / undo / paste / image interaction
    │
    └─ TextDocument
         ↓
MarkdownSemanticDocument
    └─ same-thread full/small + best-effort local publication
         ↓
MarkdownSemanticSnapshot
    └─ PaperTodo-owned source spans / line traits / links / compact line indexes
         ↓
MarkdownSemanticPresentation
         ↓
same AvalonEdit TextView
```

- **Markdig 是内置 Note 的唯一 Markdown 语义 authority。** renderer、链接交互、列表 Enter、code/fence 判断和图片是否位于 code 区都使用 MarkdownSemanticSnapshot 的 Markdig 语义，不保留第二套手写 Markdown parser/fallback。
- `MarkdownSemanticDocument` 与 AvalonEdit `TextDocument` 保持同线程、单一当前语义。Basic / Full 在挂载时同步取得完整语义，单次变更通过 AvalonEdit 的修改范围跳过已知相同的前后缀，复合编辑仍比较最终正文。正文少于 8000 字符时，每次完整 `TextChanged` 也直接同步全文 parse。较大 Note 的普通编辑先取一次约 1K 的行对齐局部窗口，并依据上一份 snapshot 中已知的跨行 span/link 自动扩到必要的已有 semantic container。若本次修改可能新建、删除或改变顶层 ``` / ~~~ fenced-code 状态，则只用轻量 `MarkdownFencedCodeScanner` 比较旧/新状态，并沿未修改后缀扩窗直到状态重新一致或到达 EOF，再把最终窗口交给 Markdig；scanner 只发现边界，不发布正文语义。明显涉及 reference definition / reference use 的全局依赖直接拒绝局部路径，由 caller 同步全文 parse。其他新产生的超远距离 Markdown 结构仍属于编辑期 best-effort，不承诺每个按键后整个文档立即与一次全文 Markdig parse 全局等价。没有 guard proof、1K→16K retry、per-editor parser worker、pending/stale generation 或并发 publication。
- Markdig AST 解析后立即压平为 PaperTodo 自己的 `MarkdownSemanticSnapshot`；snapshot 持有当前 lines / spans / links 和连续 buffer + per-line range 的 compact span/link 行索引。快照保留 `lineStarts` 供折叠与容器定位复用，空语义集合共享空行索引；live editor 也不长期持有 AST。
- pipeline 刻意保持最小：precise source location + strikethrough + task list；PaperTodo 既有 bare HTTP(S)、inline HTML 白名单、图片协议等兼容边界在 snapshot/host 层显式处理，不直接启用整包 advanced extensions。
- Off 在文字变化时丢弃旧语义和当前行的网址前缀判断，不发布渲染更新。列表续写和裸链接命中按需取得全文快照，正文未变时复用。长文中仅有两种经上下文检查的例外，文首独立成段的简单裸网址和文末平级的简单短横线列表可只解析当前行。仍由同一 Markdig 管线判定，单行结果不作为全文快照发布。重新进入 Basic 或 Full 时同步恢复完整快照。
- `MarkdownSemanticPresentation` 在 Basic / Full 挂载着色与背景，只有 Full 挂载标记槽、折叠及光标跟踪。Full 编辑态保留增量语义和折叠表。普通文本输入（含一次提交多个字符）或退格，只有在修改前后均位于同一正文行、格式和链接仅限本行、其他行语义不变，且命令结束和刷新时均已核对光标与显灵状态时，才局部重绘。符合这些条件时，本行光标显灵与文字共用一次重绘，淡入仍按原有动画更新。其他文本变化回退全视图。单纯移动光标保留原有局部刷新。Basic 和 Full 预览态下，单行修改且解析窗口内其他行的语义、标记和链接按位移对齐后均未变化时，只刷新修改行。其他局部变化重绘解析窗口。局部文本刷新须确认解析窗口覆盖原始修改范围，重复文本导致差异位置偏移、复合修改无法确认范围、同帧已排队的旧范围、查找显灵和无法局部更新的变化均采用全视图刷新。图片引用和容器前缀只在一次视觉行构建中共享。
- syntax fading 不修改源码或撤销记录。Basic 保持源码布局；Full 的布局由元素层控制，普通正文仍走 AvalonEdit 原生文本排版。
- **Full 档 = 编辑器内 WYSIWYG 块级编辑态**：`MarkdownSemanticPresentation` 在 Full 下把块级装饰「常开」与控制符「按活动块显灵」结合。无需留白/缩进的控制符（ATX 标题 `#`、行内 `**`/`*`/`~~`/反引号、链接 `[]()` 非 label 部分、HTML 标签、转义反斜杠）由 `SyntaxCollapseElementGenerator` 在元素层塌缩为 ~0 宽单列（源码仍留在 Document/undo，不参与排版、内容紧凑重排）；任务 `[ ]`/`[x]`、无序列表 `-`/`*`/`+`、引用 `>` 由 `MarkerSlotElementGenerator` 持有稳定槽位，前缀空白和有序列表仍按原生文本排版；围栏等整行标记保留行高。光标所在块的控制符依 `MarkdownSemanticReveal` 纯判定显灵供源编辑；失焦进入整篇只读渲染。不建第二份 rendered document、不做 HTML/DOM/WebView，也不建 source→rendered offset mapping，仍受 D-019 / D-026 约束。Markdown 表格不在当前语法面内。
- Full 固定槽位对应的引用竖线直接读取 TextView 的实际坐标；有序列表的续行对齐及 Basic 定位保持原行为。省略 `>` 的惰性续行由 `QuoteIndentElement` 占位，并与真实引用共用“引用槽宽 + 原生空格宽”；该元素仍可合并消费同偏移的塌缩语法，保持一份源码和光标边界。
- 图片 `i:` 协议、URL 打开白名单、原生保存仍属于 PaperTodo host concern；图片是否位于 code/container 等 Markdown 语义由同一 Markdig snapshot 决定。启动图片 GC 额外采用保守保护扫描，允许多保留但不因 parser 分歧误删 blob。
- `MarkdownFencedCodeScanner` 只保留在“边界发现/受限预览”角色：Edge Mini 的有限导航近似以及大 Note incremental fence-window discovery 可以使用；它不是正文、持久化或数据回收的 Markdown authority，也不扩展成第二套 container-aware Markdown parser。

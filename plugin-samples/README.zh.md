# PaperTodo 插件开发

工作区状态还包含 `WorkspaceNumber`、`DataFileName` 和 `FollowsMainSettings`。获准外部编辑前先查询活动文件名：`data.json` 始终是主工作区，`reload_data` / `merge_data` 只处理当前活动工作区，不负责切换。


**语言：简体中文 | [English](README.md)**

本文是 **当前 PaperTodo 插件开发手册**。以当前可用的插件合同、运行边界、构建方式和示例为主，并提供精简的 API 版本历史与兼容摘要；完整历史取舍仍以 `doc/DECISIONS.md` 为准。

新插件使用：

```json
"apiVersion": "2.6"
```

当前宿主最新协议为 `2.6`，并继续兼容 `2.1`～`2.5`。实验性 `2.0` 及更早 manifest 不再兼容加载。新插件应以 `2.6` 为目标；已有插件只要不使用其声明版本之后新增的能力仍可继续运行。

### 插件 API 版本历史

`apiVersion` 表示**这个插件最低需要哪一版 PaperTodo 插件 API**，不是插件自己的发布版本。宿主只在下面条件成立时加载：

```text
MinimumSupportedApiVersion <= plugin.apiVersion <= CurrentApiVersion
```

因此新宿主可以继续加载仍在兼容范围内的旧插件；旧宿主遇到依赖更高 API 的新插件则必须拒绝加载。当前 PaperTodo 支持 **2.1～2.6**。

| API | 状态 | 主要合同里程碑 |
| --- | --- | --- |
| 1.x | 旧版 / 不再兼容 | 早期 paper-body 合同。已确认的里程碑包括：1.2 将插件 settings/state 移入独立插件数据域；1.8 加入由宿主持有窗口/队列/输入 authority 的 Edge Mini。 |
| 2.0 | 实验过渡 / 不再兼容 | 引入宿主绘制 Top Bar 等方向，但仍同时存在 provider app Runtime 与 per-Paper Web Runtime；后续被 2.1 收敛路线替代，没有保留加载兼容。 |
| 2.1 | 当前最低兼容 | 后台统一为单 provider Runtime，Body/Mini 只做前端；包括 Workspace 的 Paper/Todo/Note、Runtime state/Papers、宿主绘制 Top Bar/Todo contribution、全局快捷键与自定义 shortcut action、纸片菜单、笔记图片读取和临时弹窗。 |
| 2.2 | 继续支持 | 新增跨纸片显示控制、公共软件 Settings API（`settings.read/update`）、settings `type: "action"` 命令按钮、`startupPaper.presentation: "hidden"`、提醒触发状态/事件及 Web Runtime 宿主事件订阅。 |
| 2.3 | 继续支持 | 顶栏操作新增 `MenuOnly` / `menuOnly`，可仅显示在插件操作菜单。 |
| 2.4 | 继续支持 | 支持通过 `notes.append` 向内置 Markdown 笔记追加图片，并开放 Runtime 跨纸片定制胶囊。 |
| 2.5 | 继续支持 | 开放按声明类型作用于笔记或待办的插件底栏。 |
| 2.6 | 当前最新 | Native Body 和 Runtime 可查询与应用全局 `user.json`，可请求建议和正常重启。 |

**升版规则：**当前 minor 正式发布后，只要新增向后兼容、插件可观察的新合同（manifest 字段/类型、permission、事件、公开 API surface 或新语义），下一批就升 minor；纯宿主内部实现、性能优化和 bugfix 不升。破坏已有插件合同才升 major。同一个尚未发布的 minor 可以一起收纳多项兼容新增，不需要每加一个字段就连续制造多个版本号。

插件公开类型以 [`../PaperTodo.Plugin.Abstractions/`](../PaperTodo.Plugin.Abstractions/) 为编译期合同；宿主实际校验和运行行为以当前代码为准。需要理解 PaperTodo 内部 ownership 时再看 [`../doc/ARCHITECTURE.md`](../doc/ARCHITECTURE.md)，插件作者不需要先阅读主程序架构才能开始开发。

> **信任边界：PaperTodo 不为插件提供安全沙箱。** Native 与 Web 插件都应视为可信代码，只安装可信来源的插件。

## 1. 快速开始

PaperTodo 支持两种插件：

| 类型 | 适合 | 入口 | 构建 |
| --- | --- | --- | --- |
| Web | HTML/CSS/JS、本地状态面板、轻量交互 | 本地 `entry` 页面；可选 Runtime 后台入口（manifest `runtime`，省略时默认 `entry` 同目录 `runtime.html`） | 不需要编译 |
| Native | .NET/WPF、复杂本地 UI、原生依赖、自定义 WPF capsule/mini | 实现 `IPaperBodyPlugin` 的 DLL；可选 `IPaperPluginRuntimeProvider`（单 provider Runtime） | `dotnet publish`，推荐使用仓库脚本 |

两种插件最终都安装到：

```text
plugins/<插件 ID>/
```

目录名必须与 `plugin.json` 的 `id` 一致。

### 1.1 最小 Web 插件

目录：

```text
plugins/com.example.hello/
├─ plugin.json
└─ web/
   └─ index.html
```

`plugin.json`：

```json
{
  "kind": "web",
  "id": "com.example.hello",
  "name": "Hello",
  "version": "1.0.0",
  "apiVersion": "2.4",
  "stateVersion": 1,
  "entry": "web/index.html"
}
```

页面在 PaperTodo 的本地顶层 origin 中运行时会获得 `window.papertodo`：

```html
<!doctype html>
<meta charset="utf-8">
<button id="hello">Hello</button>
<script>
  papertodo.paper.setTitle('Hello');
  papertodo.paper.setHeaderText('Hello 插件');
  papertodo.paper.setCapsulePresentation({
    preferredWidth: 0,
    plainText: 'Hello',
    components: [{ kind: 'text', text: 'Hello', fill: true }]
  });

  document.querySelector('#hello').addEventListener('click', () => {
    papertodo.saveState({ clickedAt: Date.now() });
  });
</script>
```

开发时把 `plugin.json` 和 `web/` 复制到对应 `plugins/<id>/`。**PaperTodo 不提供插件级热重载；安装、删除或修改插件文件后统一重启 PaperTodo 生效。** `PaperBodyContext.Body.RequestReload()` 只重建当前 Body session，不会重新扫描 manifest、替换 Native DLL 或重启 provider Runtime。

### 1.2 最小 Native 插件

Native 项目使用 .NET 10 + WPF，并引用：

```text
PaperTodo.Plugin.Abstractions/PaperTodo.Plugin.Abstractions.csproj
```

示例项目配置：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\PaperTodo.Plugin.Abstractions\PaperTodo.Plugin.Abstractions.csproj" />
  </ItemGroup>
</Project>
```

入口程序集必须包含且只包含一个公开、非抽象、带 public 无参构造函数的 `IPaperBodyPlugin` 实现：

```csharp
using System.Windows;
using System.Windows.Controls;
using PaperTodo.Plugin;

public sealed class HelloPlugin : IPaperBodyPlugin
{
    public IPaperBodySession Create(PaperBodyContext context) =>
        new Session(context);

    private sealed class Session : IPaperBodySession
    {
        public Session(PaperBodyContext context)
        {
            View = new TextBlock
            {
                Text = "Hello PaperTodo",
                Margin = new Thickness(16)
            };
            context.Paper.SetCapsulePresentation(new PaperCapsulePresentation
            {
                PreferredWidth = PaperCapsulePresentation.AutomaticWidth,
                PlainText = "Hello",
                Components =
                [
                    new PaperCapsuleComponent
                    {
                        Kind = PaperCapsuleComponentKind.Text,
                        Text = "Hello",
                        Fill = true
                    }
                ]
            });
        }

        public FrameworkElement View { get; }
        public void Dispose() { }
    }
}
```

Native `plugin.json`：

```json
{
  "kind": "native",
  "id": "com.example.hello-native",
  "name": "Hello Native",
  "version": "1.0.0",
  "apiVersion": "2.4",
  "stateVersion": 1,
  "entry": "HelloPlugin.dll"
}
```

`plugin.json` 是 Native 插件元数据的唯一来源；入口 DLL 不再重复声明 ID、名称、版本、协议版本、状态版本、能力或后台需求，只实现插件行为。

### 1.3 构建并安装 Native 插件

仓库提供统一脚本：

```powershell
.\plugin-samples\Build-And-Install-NativePlugin.ps1 `
  -ProjectPath .\plugin-samples\PaperTodo.Plugin.SampleClock\PaperTodo.Plugin.SampleClock.csproj
```

脚本会：

- 执行 Release / `win-x64` / framework-dependent publish；
- 把同目录 `plugin.json` 放入最终包；
- 移除 PDB、XML、WebView2 loader 以及宿主已经提供的共享程序集；
- 保留目标插件现有 `.runtime/`；
- 安装到 `plugins/<插件 ID>/`。

替换 Native 插件前必须退出 PaperTodo。已经载入 CLR 的 Native 插件不会在当前进程中安全热替换，修改或删除后应重启 PaperTodo。

## 2. 目录与部署边界

仓库中的目录职责：

- `plugin-samples/`：插件源码、源码侧 `plugin.json`、示例和构建脚本；
- `plugins/`：已经构建、可由 PaperTodo 直接加载的最终插件；
- `plugins/data/`（主工作区）、`plugins/data2/`～`plugins/data5/`（工作区 2～5）：PaperTodo 代管的插件 settings、provider Runtime state 与 per-paper frontend state，按工作区隔离；
- `plugins/<id>/.runtime/`：插件自己管理的缓存或独立长期数据。

PaperTodo 的本地 publish 和 GitHub Release 都不捆绑插件，插件独立分发。

典型目录：

```text
plugins/
├─ data/
│  └─ com.example.weather.json
└─ com.example.weather/
   ├─ plugin.json
   ├─ web/
   │  ├─ index.html
   │  ├─ mini.html
   │  └─ runtime.html       # provider Runtime 默认入口；manifest runtime 可改名
   ├─ WeatherPlugin.dll
   ├─ WeatherPlugin.deps.json
   ├─ 插件私有依赖 / 原生库
   └─ .runtime/
```

宿主保留插件 ID `builtin.markdown`，以及不区分大小写的目录名 `data`、`data1` 至 `data5`。插件 ID 必须由 3～120 个 ASCII 字母、数字、`.`、`_`、`-` 组成；以 `.` 或 `_` 开头的目录不会被 discovery。

Native 最终目录只保留运行所需内容。不要分发无必要的 PDB/XML，也不要重复携带宿主共享的 `PaperTodo.Plugin.Abstractions`、Windows SDK / WinRT 或 WebView2 共享程序集。

## 3. `plugin.json`

当前 manifest 支持：

| 字段 | 说明 |
| --- | --- |
| `kind` | `web` 或 `native` |
| `id` | 插件唯一 ID；目录名必须一致 |
| `name` | 显示名称；为空时回退到 ID |
| `description` | 插件说明 |
| `locales` | 可选；覆盖宿主绘制的 manifest/settings 多语言文案，见 §3.4 |
| `version` | 插件版本，必须能解析为 `Version` |
| `apiVersion` | 新插件使用 `"2.6"`，兼容 `"2.1"`～`"2.4"` |
| `stateVersion` | 宿主代管 JSON 的目标版本；同时用于 per-paper frontend state 和 provider Runtime state，至少为 1 |
| `maxPaperInstances` | 可选；同一 Provider 最多允许存在的真实 Paper 数。省略默认 `1`，`0` 表示不限制；隐藏/折叠 Paper 仍计数 |
| `entry` | Web 主页面或 Native 入口 DLL，必须位于插件目录内 |
| `miniEntry` | 可选，仅 Web；专属 Edge Mini 页面 |
| `miniSize` | 可选，仅与 `miniEntry` 一起使用；Mini 首选尺寸 |
| `miniMaxSize` | 可选；插件承诺的 Mini 最大容量，用于宿主 bounded capacity 规划 |
| `runtime` | 可选，仅 Web `runtime`；一个 provider 最多一个 Runtime，省略时默认 `entry` 同目录 `runtime.html` |
| `capabilities` | 可选：`textZoom`、`noteLinks`、`runtime` 和 API 2.5 的 `bottomBar` |
| `bottomBarTargets` | 声明 `bottomBar` 时必填；非空数组，取值为 `"note"`、`"todo"` 或两者，限定可显示底栏项的纸片类型，不授予创建纸片权限 |
| `permissions` | 可选；Paper/Todo/Note Workspace 权限 |
| `advancedSettings` | 可选，默认 `false`；声明 `true` 后启用独立完整设置页 |
| `primarySettings` | 可选；仅 `advancedSettings: true` 时有效，插件卡片直接显示前 1～3 个设置，省略时默认 3 |
| `settingCategories` | 可选；仅 `advancedSettings: true` 时有效，声明完整设置页分类及可选 `left` / `right` 列位置 |
| `settings` | 可选；由宿主绘制和保存、在当前工作区内共享的插件设置；高级模式下设置项可写 `category` |
| `startupPaper` | 可选；按用户设置自动创建/恢复一张插件纸片 |

`maxPaperInstances` 是 Paper/provider 级产品约束，对 Native 与 Web 一致生效；插件更新后如果已有实例超过新上限，宿主不会删除现有 Paper，只会阻止继续新增。

未知 `capabilities` 或 `permissions` 会拒绝加载。`runtime` 是 provider 的单后台生命周期声明，不会变成 `PaperBodyCapabilities` 的 body flag。

### 3.1 Web `entry` / `miniEntry`

`entry` 和 `miniEntry` 都必须留在插件目录中；`miniEntry` 还必须位于 Web `entry` 所在静态目录内。

```json
{
  "kind": "web",
  "id": "com.example.weather",
  "name": "天气",
  "version": "1.0.0",
  "apiVersion": "2.4",
  "stateVersion": 1,
  "entry": "web/index.html",
  "miniEntry": "web/mini.html",
  "miniSize": { "width": 300, "height": 190 },
  "miniMaxSize": { "width": 360, "height": 240 }
}
```

没有 `miniEntry` 时不能声明 `miniSize`；Web 插件声明 `miniMaxSize` 时也必须有 `miniEntry`。`miniSize` 不能超过 `miniMaxSize`。

### 3.2 `startupPaper`

插件可以让一个 boolean setting 控制“启动后自动创建或恢复一张插件纸片”：

```json
{
  "startupPaper": {
    "enabledSetting": "autoStart",
    "instanceKey": "main",
    "presentation": "capsule",
    "title": "天气"
  },
  "settings": [
    {
      "id": "autoStart",
      "type": "boolean",
      "name": "启动后自动显示",
      "default": false
    }
  ]
}
```

约束：

- `enabledSetting` 必须引用同一 manifest 中的 boolean setting；
- `instanceKey` 为 1～80 个 ASCII 字母、数字、`.`、`_`、`-`；
- `presentation` 可为 `capsule`、`expanded` 或 `hidden`；`hidden` 属于 Protocol 2.2，会创建/恢复真实插件 Paper 作为 Runtime owner，但正常启动时不显示它的窗口；
- `title` 最长 120 个字符；
- 创建时机、去重和恢复由宿主管理；插件只声明意图；
- 如果用户已经把原自动创建纸片改造成其他 provider/type，宿主不会强行接管或偷偷再创建副本。

`enabledSetting` 只控制自动创建/恢复纸片。关闭它不会删除已有纸片或停止其 Runtime；「设置 → 插件」中的宿主启用/禁用开关才控制整个插件是否允许运行。

### 3.3 `runtime`（2.1）

插件需要脱离 Body/Mini UI 生命周期持续运行时声明：

```json
"capabilities": ["runtime"]
```

规则只有一套：

- 正常可见启动时，`startupPaper` 先按设置创建/恢复真实插件 Paper，前提是宿主已启用该插件；
- 已启用的 provider 出现首张实体插件纸片时启动 **一个** Runtime；声明 API 2.5 底栏的插件无需等待纸片，即使没有匹配目标也会运行。禁用插件会结束 Runtime；
- 隐藏、折叠、Body 重建、Mini 回收以及当前没有 `PaperWindow` 都不影响 Runtime；
- 不存在“每 Paper 后台”协议；多开仍然共用这一个 Runtime，通过 `PaperId` 区分逻辑实例；
- 插件如果确实需要多个 Worker、线程、子进程或隔离域，自己在 Runtime 内管理；
- Native 声明后实现 `IPaperPluginRuntimeProvider`；Web 使用 manifest `runtime` 指定后台入口，省略时默认 `entry` 同目录 `runtime.html`；
- 修改插件文件后统一重启 PaperTodo 生效。

禁用插件会释放其 Body/Mini session、Runtime、快捷键和宿主 UI contribution。宿主保留纸片的 provider 绑定及全部宿主管理的插件数据，已有窗口显示禁用占位页；重新启用后，按当前纸片重建所需 session 和 Runtime。禁用再启用不等于 Native DLL 热重载：插件页的重启/扫描按钮会重启 **PaperTodo 主程序**，重新发现新增、删除或修改的插件文件。

### 3.4 界面语言与多语言

manifest `locales` 用于翻译宿主绘制的插件名称、说明、设置、分类、select 标签及启动纸片标题；插件自行绘制的内容仍需自己提供翻译资源。

Native Body 和 Runtime 通过 `context.UiLanguage` 读取宿主语言，`PaperPluginEnvironment.UiLanguage` 提供当前实际生效的宿主语言。Web Body、Mini、Runtime 和 Popup 的 `initialize` 均含 `uiLanguage`，Popup 通过 `await window.papertodo.ready` 获取。应在每次新建 session/初始化时读取：普通语言修改重启后生效，但完整工作区切换可能在同一进程中应用另一种语言。manifest 匹配、回退规则和 Native/Web 示例见[插件多语言协议](https://github.com/snownico0722/PaperTodo/blob/main/plugin-samples/PROTOCOL-2.1-LOCALIZATION.md)。

## 4. 插件运行模型

Native 与 Web 使用同一概念：

```text
Plugin provider
├─ Runtime ×0/1                 # 唯一后端
│  ├─ Settings
│  ├─ provider State
│  ├─ Papers[paperId]           # N 个逻辑实例
│  ├─ Workspace
│  └─ Global Top Bar / Shortcuts
└─ Paper ×N
   ├─ Body                      # 完整前端
   └─ Mini                      # 轻量前端
```

Runtime 是后端，Paper 是逻辑实例，Body/Mini 是同一 Paper 的两种前端。Body 与 Mini 之间不需要直接互相拥有状态；需要改变长期业务时向 Runtime 发消息。

### 4.1 `PaperBodyContext.Paper`

未声明 Runtime 的简单插件可以直接通过 `Paper` 设置标题/Header/胶囊。声明 `runtime` 后，长期 presentation 由 Runtime 的 `context.Papers` 唯一发布，Body/Mini 对这些长期 presentation 的写入不再成为 authority。

### 4.2 `PaperBodyContext.Body`

属于完整正文 surface：`Controls`、`Theme`、`SetInputClaims(...)`、`MarkDirty()`、`OpenExternal(...)`、`RequestReload()`。Body 是前端，折叠/隐藏后不应承担后台业务生命周期。

### 4.3 `PaperBodyContext.Runtime`

Body/Mini 使用同一条薄命令通道向 provider Runtime 发业务消息：

```csharp
context.Runtime.Post(message);
```

Web 对应：

```js
await papertodo.runtime.post(message);
```

调用只表示当前 Runtime 是否接受了消息。PaperTodo 不提供业务 ACK、持久消息总线、自动 retry 或 exactly-once。

### 4.4 `PaperBodyContext.TopBar` / `Workspace`

Paper Top Bar 属于当前 Body session；Global Top Bar 属于 provider Runtime。Workspace 是两边共用的受控 Paper/Todo/Note API，按 manifest `permissions` 授权。

### 4.5 Body/Mini 生命周期

Body/Mini 是前端，可以反复创建、隐藏、重建和销毁。Native `IPaperBodySession` 的 `OnVisibilityChanged` / `OnPresentationChanged` 只描述前端 surface，不再是后台保活协议。需要在 UI 不存在时继续工作的逻辑放进 Runtime。

### 4.6 Provider Runtime

Native：

```csharp
public sealed class MyPlugin : IPaperBodyPlugin, IPaperPluginRuntimeProvider
{
    public IPaperBodySession Create(PaperBodyContext context) => new Body(context);

    public IPaperPluginRuntime CreatePluginRuntime(PaperPluginRuntimeContext context) =>
        new Runtime(context);
}
```

`PaperPluginRuntimeContext` 提供：

- `Settings`：插件在当前工作区内共享的设置 + 变更订阅；
- `State`：provider Runtime 自己的一份持久 JSON；
- `Papers`：列出当前 provider 的逻辑 Paper，按 `paperId` 设置长期 presentation、向 Body 发消息、接收 Paper 增删/前端消息。API 2.4 的 `SetCapsulePresentation` 也可作用于当前工作区的任意纸片。Runtime 启动时先 `List()` 取快照，再 `Subscribe(...)` 接收增量，订阅不会补发既有 Paper；
- `Workspace`：按权限访问当前活动工作区；
- `GlobalTopBar` / `GlobalShortcuts`；
- `TodoActions` / `TopBarLabels`：Protocol 2.1 的宿主绘制 contribution。

Web Runtime 获得对应的 `papertodo.settings`、`papertodo.state`、`papertodo.papers`、`papertodo.workspace` 和 root `papertodo.request(method, params)`。`state` 读写 provider Runtime state，`papers` 管理当前 provider 的逻辑 Paper 并提供胶囊定制，`workspace` 按权限访问当前活动工作区的数据。一个 provider 只创建一个隐藏 Runtime WebView。

因此两个 `papers.list` 含义不同：`papertodo.papers.list()` 只返回当前 provider 的 Runtime Paper 快照，`papertodo.workspace.request('papers.list')` 返回当前权限可见的 Workspace Paper。root `papertodo.request(...)` 是底层 Runtime transport；日常代码优先使用上面的分组 API，避免同名 method 混淆。

Runtime state 与 Body/Mini 的 per-paper frontend state 是不同数据：Runtime 可以自己在 provider state 中维护 `instances[paperId]`；Body 的 `saveState` 只保存该 Paper 前端状态，不与 Runtime 抢 writer。

完整切换工作区会结束旧 Body/Mini session 和 provider Runtime，替换宿主管理的插件数据存储，再按需创建目标工作区的 session 和 Runtime。这是生命周期边界，不是显隐切换，也不是永久删除纸片；task/subscription 应随所属 session 或 Runtime 结束，新实例从目标工作区的 settings/state 初始化。

## 5. 状态、设置与 `.runtime`

后台首次启动失败不自动重试；修改设置或下次正常启动可再尝试。已经成功运行后的网页后台故障仍沿用有界恢复。正文的普通主题、字体、激活等通知失败只记录错误，不替换当前正文；真正创建正文失败仍显示原有错误页。


### 5.1 宿主代管状态

每个插件的宿主管理状态按工作区分别存储：

| 工作区 | 路径 |
| --- | --- |
| 主工作区（1） | `plugins/data/<插件 ID>.json` |
| 工作区 2～5 | `plugins/data2/<插件 ID>.json` 至 `plugins/data5/<插件 ID>.json` |

每个工作区的文件分别包含：

- `settings`：该工作区内属于该插件的纸片共享；
- `runtime`：provider Runtime 的一份后端 state；
- `papers`：按 Paper ID 保存 Body/Mini 前端 state；
- 每张纸片 state 的保存上限是 **10 MiB UTF-8 JSON**，整个 provider Runtime state 的上限是 **20 MiB UTF-8 JSON**。

manifest 的一个 `stateVersion` 同时是这两个独立状态域的目标版本，但两者不共享 JSON，也不互相覆盖。

`settings`、`runtime`、`papers` 三个域均按工作区隔离；副工作区跟随主工作区的软件设置，不代表共享这些插件私有数据。插件安装文件由各工作区共用，插件自行管理的 `.runtime/` 另见 §5.4。

Native Body session 使用：

```csharp
context.StateJson
context.StateVersion
context.TargetStateVersion
context.SaveStateJson(json)
```

状态变化后应立即提交给宿主，不要只依赖 session `Commit()`。Native Body 的已保存版本低于 manifest `stateVersion` 时，宿主会在创建 session 前调用 `IPaperBodyPlugin.MigrateState(...)`。

Web Body/Mini 使用：

```js
papertodo.saveState(nextState);
papertodo.registerStateProvider(() => currentState);
```

Body、Mini 和 Web Runtime 的 `initialize` 都提供各自状态域的 `state`、`stateVersion`、`targetStateVersion`。Web 插件自己负责把旧 shape 归一化为当前 shape，并在真实迁移后保存。Native Runtime 不调用 Body 的 `MigrateState(...)`，而是比较 `context.State.StateVersion` / `TargetStateVersion` 并在迁移后显式调用 `State.Save(...)`。已保存版本高于目标版本时，Body 不会创建、Runtime 不会启动，宿主也不会猜测降级；不要因为解析失败直接用空对象覆盖旧状态。

### 5.2 基础存储与读取失败

宿主只读写普通的 `<插件 ID>.json`。文件不存在才采用默认状态；已有文件无法读取就报告错误，不假装是空数据，也不改写另一条路径。一次保存保留原有临时文件替换方式。旧 `.json.recovered` 文件不再自动选用，也不自动迁移或删除。

插件自己的业务数据备份、恢复或数据库由插件负责。单个插件的数据错误不会使核心 `data.json` 无法读取；不要另造一份与宿主管理状态竞争写入的副本。

### 5.3 全局 settings

宿主支持：`boolean`、`string`、`number`、`select`、`shortcut`，以及 Protocol 2.2 新增的 `action`。`action` 是宿主绘制的命令按钮，不写入 settings 持久化数据；`paper.*` 由宿主直接执行，自定义动作需要声明 `runtime`，并复用已有 Runtime action handler 投递，无需配置快捷键。其余设置类型仍共用一份存储和读写协议，下面两种只是宿主展示方式。

Protocol 2.1 的 `shortcut` 与 Protocol 2.2 的 `action` 按钮、宿主 `paper.*` 动作、自定义 Runtime action 规则见 [`PROTOCOL-2.1-SHORTCUTS.md`](PROTOCOL-2.1-SHORTCUTS.md)。

默认不声明 `advancedSettings`（或为 `false`）时，行为保持原样：最多三个 `quick: true` 设置直接显示在插件卡片上，其余设置通过“更多设置”在**当前卡片内**展开/收起。没有 `quick` 时不会自动猜主要设置。

声明 `"advancedSettings": true` 后才启用新的高级设置模式：插件卡片自动直接显示 `settings` 前 3 项，超过后“更多设置”打开独立完整设置页；可用 `primarySettings: 1..3` 覆盖直接显示数量。完整页的设置项可写 `category`，同名分类自动归组；顶层 `settingCategories` 可以给分类指定 `column: "left"` 或 `"right"`，不写列就交给宿主自动安排。宿主先尝试单列，纵向放不下且确实有多个可分配块时才自动分成左右两列；同一分类不会被拆开。

```json
{
  "advancedSettings": true,
  "primarySettings": 2,
  "settingCategories": [
    { "name": "常规", "column": "left" },
    { "name": "网络", "column": "right" },
    { "name": "调试" }
  ],
  "settings": [
    { "id": "enabled", "type": "boolean", "name": "启用", "category": "常规" },
    { "id": "mode", "type": "select", "name": "模式", "category": "常规", "options": [
      { "value": "auto", "name": "自动" },
      { "value": "manual", "name": "手动" }
    ] },
    { "id": "timeout", "type": "number", "name": "超时", "category": "网络" },
    { "id": "debug", "type": "boolean", "name": "调试日志", "category": "调试" }
  ]
}
```

Native paper session 从 `SettingsJson` 读取初始设置，并通过 `OnSettingsChanged` 接收更新。Web body 从 `initialize.settings` 读取，并接收 `settingsChanged`。

Runtime 不借用 paper-session settings 生命周期：Native 随时读取 `PaperPluginRuntimeContext.Settings.Json` 或订阅 `Settings.Subscribe(...)`；Web Runtime 的 `initialize.settings` 提供启动快照，后续变更会收到 `settingsChanged`，也可调用 `await papertodo.settings.get()` 主动读取最新值。

### 5.4 `.runtime/`

`.runtime/` 不属于宿主管理的 per-paper state 协议。它适合：

- WebView2 Profile；
- 可重建缓存；
- 大型本地索引；
- 必须独立于单张 paper 生命周期的插件私有数据。

插件自己负责 `.runtime/` 的格式版本、原子写入、损坏恢复和容量控制。这个目录位于共用的插件安装目录中，不会自动按工作区隔离。普通单纸片 UI/业务状态不要同时写进 `.runtime/` 和当前工作区的宿主代管插件数据文件，否则会产生两份 authoritative state。

### 5.5 公共软件 Settings API

这是操作 **PaperTodo 面向用户的设置** 的可选能力，不是插件私有的 `context.Settings`、`SettingsJson`、State 或 `.runtime/`。Native Body / provider Runtime 使用 `context.SettingsApi`（`IPaperSettingsApi`）；Web Body / Mini / Runtime 使用 `papertodo.settingsApi`。没有向 `IPaperTodoHostApi` 增加必需方法。

List/Get 需要声明 `settings.read`，Set 需要 `settings.update`；调用方权限在修改前校验。

```csharp
var links = context.SettingsApi.Get("todo.paper_links");
var todoSettings = context.SettingsApi.List("todo");
// 仅在任务明确要求修改设置时：
context.SettingsApi.Set("todo.paper_links", true);
```

```javascript
const links = await papertodo.settingsApi.get('todo.paper_links');
const catalog = await papertodo.settingsApi.list('todo');
await papertodo.settingsApi.set('todo.paper_links', true);
```

MCP 提供 `list_settings(category?)`、`get_setting(id)`、`set_setting(id, value)`。查询需要 MCP 总开关；修改需要完整写入。另行获准的 Codex 自动开启路径可以开启现有写入和删除权限。关闭 `mcp.enabled` 时先返回本次结果，再停止传输。

List 返回数组。每项包含稳定的 `id`、`category`、本地化 `title`、`type`、当前 `value`、针对调用方权限的 `writable`、`requires_restart`，以及适用时的 `unavailable_reason`、`min`、`max`、`step`、`max_length`、`options`。Set 返回 `setting`、`previous_value`、`changed`；设置为当前值不会重复保存或刷新。应先查询目录，不能猜内部字段名。

目录覆盖一般/语言/开机启动、隐私、外观/字体/背景偏好、笔记/待办/标题/胶囊、边缘浏览、提醒、窗口/专注/交互、脚本、MCP 和全局快捷键。返回的是保存的偏好：从属选项可能保持勾选，但要等主功能开启才生效。快捷键提供 `.gesture` 和 `.enabled`。左右启动与浏览序列（`shortcuts.edge_left`、`shortcuts.edge_right`、`shortcuts.preview_left`、`shortcuts.preview_right`）还提供 `.digits`（`Main`、`Numpad` 或 `Both`）。用两个或三个修饰键加 `1` 或 `NumPad1` 设置 `.gesture`，同组修饰键应用到 1～9、0，0 对应第十个胶囊。数字键来源只由 `.digits` 决定。旧版启动序列沿用主键盘，0 仅在空闲时生效，直到用户更改组合或数字键来源。快捷键录制/未提交草稿以及系统注册冲突会明确报错，不静默覆盖。语言标记 `requires_restart: true`，接口不强制退出重启。

已退役的 `window.tether_visibility_link`、`window.tether_minimized` 不再列入目录，Get/Set 返回 `setting_not_found`。窗口绑定始终随目标隐藏和恢复实际纸片；旧配置中的这两个值会被忽略，`window.tether_enabled`、`window.tether_edge`、`window.tether_gap` 继续支持。

目录是显式注册的类型化设置集合。纸片正文/几何、实时队列状态、迁移字段、插件私有设置、文件内容及导入/导出/重置等一次性命令不是设置值，继续由原 API/owner 管理；不提供反射读写 `AppState` 的通道。新增公开设置须明确登记校验与生效处理。

三种入口共用一个服务。核心设置同步通过 `StateStore` 保存，保存失败恢复原值及联动状态；提交成功后再刷新对应界面/Runtime。Windows 启动项、背景偏好沿用各自的持久化 owner。错误包括 `setting_not_found`、`invalid_setting_value`、`setting_dependency`、`settings_busy`、`setting_read_only`、`shortcut_conflict`、`save_failed`。已提交的数据不会因后续界面刷新异常被误报为写入失败。

待办关联沿用 Workspace 更新请求：`UpdateLinkedPaper=true`、`LinkedPaperId=null` 表示解绑。MCP 增加 `update_todo(clear_linked_paper=true)`，与非空 `linked_paper_id` 互斥；两者都省略表示不改关联。准备为长待办创建详细 Note 前，应先查询 `todo.paper_links`；关闭或未知时跳过该方案，除非用户明确要求先改设置。


### 5.6 全局 `user.json` 注入（API 2.6）

可选能力 `IPaperInjectionApi` 管理宿主全局覆盖文件，与工作区普通偏好、插件私有状态分开。Native Body 和 provider Runtime 通过 `context.InjectionApi` 使用。不安装 Good Lock 也能手改同一份 `user.json`，重启 PaperTodo 后采用。内部注入键可能随模块改写而调整或退役；先查询目录，不猜内部字段名。

`Read` / `Suggest` 需要 `settings.read`，`Apply` / `Restart` 需要 `settings.update`。

```csharp
var api = context.InjectionApi;
var before = api.Read(); // 读取最新文件，但不采用文件中的新修改。
var result = api.Apply(new PaperInjectionPatch
{
    ExpectedRevision = before.Revision,
    Set = new Dictionary<string, JsonElement>
    {
        ["fullscreen.pollIntervalMs"] = JsonSerializer.SerializeToElement(100)
    }
});
// 外部编辑器保存后，只采用最新文件，不重写整份文档：
api.Apply();
```

快照包含文件路径、修订号、稀疏覆盖项和参数说明。每项区分文件中的覆盖与运行中已采用的覆盖，提供 `status`（`default`、`pending`、`applied`、`restart`）和生效时机（`live`、`next_use`、`restart`）。默认值可以是一个数、计算方式的简短说明或空；不需要追踪整条动态计算链。建议上下界只用于提示，不会拒绝技术上可接受的值。

`PaperInjectionPatch.Set` 设置指定键，`Remove` 删除指定覆盖，`ResetAll` 先清空覆盖再合入本批设置。未涉及的键以及未知键均保留。提交本页草稿时携带 `Read` 得到的修订号；文件被外部编辑后返回 `injection_conflict`，应重新读取，让用户检查待应用项后再提交。空 patch 只采用最新文件。显式写入与当前默认相同的值仍算覆盖；删除键才恢复原取值来源。

`Suggest(id, value, draftOverrides)` 返回可选的单值建议与说明。规则可以参考相关草稿值，不是通用优化器，也不保存或自动采用建议。`Restart()` 走正常保存退出与重启；Body 会话调用后回到该纸片，provider Runtime 没有可返回的当前纸片。它不会替插件提交私有草稿，应先调用 `Apply`。

[Good Lock](PaperTodo.Plugin.GoodLock/README.md) 是官方 Native 使用例：页面只列修改，常规编辑使用外部编辑器；重置与优化形成待应用 patch。返回纸片时刷新文件，不使用后台文件监听。源码放在 `plugin-samples/`，独立安装的编译产物放在 `plugins/official.good-lock.native/`。

## 6. Workspace 权限与数据 API

Workspace API 按调用方权限操作**当前活动工作区**，不能通过同一个 session 或 Runtime context 跨工作区访问数据。

manifest 可声明：

```text
papers.read
papers.create
papers.delete

todos.read
todos.append
todos.update
todos.delete

notes.read
notes.append
notes.replace
```

Native paper session 使用 `PaperBodyContext.Workspace`；Native Runtime 使用 `PaperPluginRuntimeContext.Workspace`；Web body/mini/Runtime 都通过各自 bridge 的 `papertodo.workspace.request(method, params)`。

Web 数据 method：

```text
papers.list
papers.get
papers.create
papers.delete

todos.list
todos.append
todos.update
todos.setReminder
todos.delete

notes.get
notes.write
```

几个容易遗漏的权限组合：

- 创建带正文的 Note：除了 `papers.create` 还需要 `notes.append`；
- 新建/追加待办的初始完成状态、提醒与 `linkedPaperId` 属于创建/追加权限；修改已有待办仍需要 `todos.update`；
- `todos.setReminder` 使用 `todos.update`；
- `notes.write` 的 append/fill-blank 使用 `notes.append`，replace 使用 `notes.replace`；
- paper session 插件不能删除承载当前 active session 的 paper；Runtime 没有 host paper，因此不受这条单纸片自删除限制。

读取权限允许查询同类数据，也允许订阅对应事件。旧插件的 `papers.observe`、`todos.observe` 和 `notes.observe` 声明仍然有效，但仅保留事件订阅能力，不授予主动查询权限，事件中缺少 read 权限的敏感内容继续被脱敏。

Native paper session：

```csharp
using var subscription = context.Workspace.Subscribe(
    new PaperTodoEventFilter
    {
        Kinds = new HashSet<PaperTodoEventKind>
        {
            PaperTodoEventKind.TodoChanged
        },
        ExcludeOwnOperations = true
    },
    evt => { /* refresh model */ });
```

Web body：

```js
const dispose = papertodo.onHostEvent(
  ['todo.changed'],
  event => console.log(event),
  { excludeOwnOperations: true }
);
```

可订阅：`paper.created`、`paper.changed`、`paper.deleted`、`todo.created`、`todo.changed`、`todo.deleted`、`note.changed`，以及 API 2.2 的 `todo.reminderUpcoming` 前置事件；提醒实际触发通过已有的 `todo.changed` 表达。会话失效或销毁后订阅自动失效；插件自己也应及时 unsubscribe 不再需要的监听。

### 提醒 API（2.2）

PaperTodo 在到期前**约 5 秒**发出一次前置事件（Upcoming 与防抖后的用户变更事件不保证全局严格顺序；快照反映通知时的当前状态，用户事件的 `occurredAt` 不一定是实际编辑时间），插件可取消本次默认展示；到期后的状态变化仍由普通 `TodoChanged` 表达。

- `todos.read` 允许查询待办与订阅 Native `PaperTodoEventKind.TodoReminderUpcoming`（Web：`todo.reminderUpcoming`）。新事件包含 `todo` 快照、一次性的 `notificationId` 及 System 来源的 `metadata`，不是提醒已触发的通知；旧的 `todos.observe` 仅保留旧事件兼容，不能订阅这个新前置事件。
- 宿主在预定时间前 5 秒尝试发送前置事件。若创建/改期时剩余不到 5 秒，会尽快发送；启动恢复时已过期的提醒直接进入宿主默认处理，不保证补发前置事件。同一轮提醒最多发一次，改期后旧 `notificationId` 失效。
- 要接管默认展示，插件还需 `todos.update`，在到期前调用 Native `(context.Workspace as IPaperReminderNotificationControl)?.SuppressDefaultReminderNotification(notificationId)` 或 Web `papertodo.workspace.request('reminders.suppressDefault', { notificationId })`。成功返回 `true`；过期/无效返回 `false`。取消只跳过本次 PaperTodo 默认纸片/托盘通知与提示音，**不会删除、改期或反复重试这条待办**。多个插件都能收到事件，但宿主不协调它们自己的提示。
- PaperTodo 不会阻塞 UI 线程等待插件应答：五秒窗口允许 Web 插件异步回复；插件未回复、崩溃或未取消时，宿主照常提示。用户停用提醒、完成/取消/改期待办时，旧取消令牌自动无效。
- 提醒被宿主展示成功或被插件取消默认展示后，`reminderTriggered` 都变为 `true`，并发送 System 来源的 `TodoChanged`。按 `!before.reminderTriggered && after.reminderTriggered` 过滤本次触发；仅凭 `changedFields.Reminder` 不够，因为修改时间也会变化。
- 普通用户修改事件在宿主完成本轮提醒之后再通知插件，**不是前置拦截钩子**。提醒事件尽力实时投递，无离线重放和跨重启的恰好一次保证；插件展示自己的通知失败后，宿主不会重新弹窗。
- 长期通知集成放在插件 Runtime；Web Body 和 Runtime 可用 `onHostEvent`，Web Mini 不支持。Native 回调应避免阻塞 UI 线程。

Native Runtime 前置钩子示例（需 `todos.read` + `todos.update`）：

```csharp
var stop = context.Workspace.Subscribe(
    new PaperTodoEventFilter { Kinds = new HashSet<PaperTodoEventKind>
        { PaperTodoEventKind.TodoReminderUpcoming } },
    evt =>
    {
        if (evt is TodoReminderUpcomingEvent upcoming &&
            context.Workspace is IPaperReminderNotificationControl control)
        {
            // 启动桌宠自己的提示流程；只有决定接管时才取消默认通知。
            control.SuppressDefaultReminderNotification(upcoming.NotificationId);
        }
    });
```

Web Runtime 示例（需 `permissions: ["todos.read", "todos.update"]`）：

```js
const stop = papertodo.onHostEvent(['todo.reminderUpcoming'], async event => {
  const { notificationId, todo } = event;
  // 插件决定负责展示这条 todo 后，抢在到期前取消默认通知：
  const suppressed = await papertodo.workspace.request(
    'reminders.suppressDefault', { notificationId });
  if (suppressed) {
    // 桌宠展示自己的提示；宿主不再显示默认通知。
  }
});
// 不再监听时调用 stop()。
```

纸片、待办、笔记与图片查询不提交编辑器或强制保存。读取内置 Markdown 笔记时直接包含尚未保存的实时编辑内容；没有活动编辑器时读取当前模型内容。自定义插件正文仍遵循下文的 state/capability 边界。外部写入如果目标就是同一张内置 Markdown，会先提交这张纸片尚未写回模型的用户文字，再执行插件/MCP修改；修改其他纸片不会因此调用无关第三方 Body 的 `Commit()`。核心 `data.json` 保存仍按正常规则同步内置 Markdown，不把第三方 Body `Commit()` 当作全局保存钩子。MCP 新建/追加同样允许设置新待办的初始属性，不额外要求完整写入；修改已有内容的权限不变。

### 6.1 正文读写边界

Top Bar 不提供另一套 `GetBodyText/SetBodyText`。需要读写目标纸片时继续使用 Workspace：

- Markdown Note：`notes.get` + `notes.write`，受 `notes.read` / `notes.append` / `notes.replace` 权限约束；
- Todo：使用结构化 `todos.*` API，不把 Todo 伪装成 Markdown 字符串；
- 自定义插件正文：正文数据仍由对应 provider 的 state/capability 拥有，宿主不会假装所有正文都是文本。

插件 Workspace 与 MCP 共用 `PaperCommandService` 业务边界，因此保存、失败回滚、UI reconcile 和事件顺序不因为入口不同而复制第二套实现。

### 跨纸片显示控制（API 2.2）

使用 `apiVersion: "2.2"` 即可按准确 ID 操作任意已有纸片，包括 Todo、Markdown 和其他插件的纸片，不需要额外的展示权限。查询 ID 另需 `papers.read`；显示控制结果不返回标题或正文。

Native Body 和 Runtime 都通过可选能力 `context.WorkspacePresentation`（`IPaperWorkspacePresentationApi`）调用，不向旧 Workspace 接口添加必实现方法：

```csharp
context.WorkspacePresentation.ShowPaper(paperId, activate: false);
context.WorkspacePresentation.HidePaper(paperId);
context.WorkspacePresentation.TogglePaperVisibility(paperId, activate: false);
context.WorkspacePresentation.ExpandPaper(paperId, activate: false);
context.WorkspacePresentation.CollapsePaper(paperId);
context.WorkspacePresentation.TogglePaperCollapsed(paperId, activate: false);
context.WorkspacePresentation.ActivatePaper(paperId);
```

Web Body、Mini、Runtime 沿用 Workspace 请求通道：

```js
await papertodo.workspace.request('papers.show', { paperId, activate: false });
await papertodo.workspace.request('papers.hide', { paperId });
await papertodo.workspace.request('papers.toggle', { paperId, activate: false });
await papertodo.workspace.request('papers.expand', { paperId, activate: false });
await papertodo.workspace.request('papers.collapse', { paperId });
await papertodo.workspace.request('papers.toggleCollapsed', { paperId, activate: false });
await papertodo.workspace.request('papers.activate', { paperId });
```

显示保留当前折叠状态；展开同时显示纸片；折叠保留可见性，不会把隐藏纸片弹出。激活会显示隐藏纸片并请求焦点，但不强制展开。显示、展开和两种切换操作的 `activate` 默认是 `true`。仍遵守宿主的胶囊资格检查：无法折叠时返回 `presentation_unavailable`，不偷偷打开功能开关；ID 不存在返回 `paper_not_found`，不会创建新纸片。

结果为 `{ paper_id, is_visible, is_collapsed }`，表示请求处理后的逻辑状态，**不表示动画已完成，也不承诺同步落盘**。窗口、动画和常规保存调度仍归已有宿主流程。隐藏不删除内容，也不移除维持插件 Runtime 的实体 Paper。toggle 会反转状态，结果不明时先查询，不要盲目重试。Native Runtime 后台调用会切回 UI Dispatcher，已销毁的上下文会被拒绝。

2.1 的 `context.Presentation` / `papertodo.paper.*` 不变：仍只操作承载自己的纸片，仍保持自身作用域。Web popup 不获得通用 Workspace 能力。

MCP 对应提供 `show_paper`、`hide_paper`、`toggle_paper_visibility`、`expand_paper`、`collapse_paper`、`toggle_paper_collapsed`、`activate_paper`，参数使用 `paper_id` 和同义的可选 `activate`。只要求 MCP 总开关，不额外要求完整写入或删除权限。`list_papers` / `get_paper` 同时返回 `is_visible`、`is_collapsed`。

## 7. Top Bar 扩展（2.1）

**PaperTodo 始终拥有顶栏 WPF tree、按钮尺寸、位置、主题、Hover、DPI 和 responsive layout；插件只贡献 action descriptor。** 不接受插件直接塞 `FrameworkElement`、Button、WebView 或任意顶栏控件。

Top Bar 有两个明确 owner：

- **Paper**：`PaperBodyContext.TopBar` / body session；只显示在承载当前 session 的插件纸片，每 session 最多 4 个；
- **Global**：`PaperPluginRuntimeContext.GlobalTopBar` / provider Runtime；显示在所有 PaperTodo 纸片，每个 provider Runtime 最多声明 256 个 Global action。Global runtime 要求 provider 已启用，且在当前工作区至少有一张实体插件 paper，但不要求任何 paper 可见、展开或拥有 live body session。

Global action 使用 `Priority` 排序，数值越大越靠前；同优先级先按 provider runtime 注册顺序，再按插件声明顺序，保证稳定。**PaperTodo 自己的宿主 action 不进入这个数值空间，拥有不可被插件覆盖的最高优先级。** 窗口宽度不足时插件 contribution 先让位，不会因为插件声明很多 Global action 而先把宿主 action 挤掉。

正常可见启动时先处理已启用插件的 `startupPaper`。它可能先创建/恢复实体插件 paper；随后宿主按最终实体 paper 集合启动对应 Global runtime。首张实体插件纸片使 Global action 可用，最后一张被删除或切换 provider 时撤下这些动作。即使 API 2.5 底栏维持 Runtime 也不例外；宿主禁用插件和切换工作区也会释放 Runtime 及其 Global action。删除/隐藏/折叠非最后一张不会撤销 Global action。

Global 点击包含：`TargetPaperId`、`TargetPaperType`、`TargetBodyProviderId`。`TargetBodyProviderId` 只对 Note 有意义；Todo 等非 Note 目标返回空字符串。插件据此通过 Runtime Workspace 读取或修改目标 Markdown/Todo；Top Bar 自己不拥有业务数据接口。

### 7.1 图标

支持两类宿主绘制图标：

1. `Character`：1～8 个 UTF-16 字符，不允许控制字符；
2. `SvgPath`：单份 SVG/WPF Path Data，最长 4096 字符。

不接受完整 `<svg>`、`filter`、`image`、脚本或任意 SVG DOM。

SVG 有两种绘制模式：

- `Fill`：宿主用当前按钮前景色填充；
- `Stroke`：宿主用当前按钮前景色描边，`strokeWidth` 允许 0.1～4.0。

按钮外框、点击区域、Hover、Disabled、主题色和响应式收起始终由 PaperTodo 控制。

### 7.2 Native Paper action

```csharp
context.TopBar.SetActionHandler(invocation =>
{
    // 当前 paper 的按钮回调。
});

context.TopBar.SetPaperActions(
    [
        new PaperTopBarAction
        {
            Id = "refresh",
            Icon = PaperTopBarIcon.Character("↻"),
            ToolTip = "刷新"
        }
    ],
    PaperHostTopBarActions.NewNotePaper);
```

自己的插件纸片只允许请求隐藏：

```text
NewTodoPaper
NewNotePaper
```

这两个值表示宿主的“创建 Todo / 创建 Note”动作，不要求未来永远对应两枚独立物理按钮。关闭、置顶、标题拖动、窗口生命周期等宿主生命线不能被插件删除。

### 7.3 Native Global action

Global 不从 `PaperBodyContext` 注册。声明 `runtime` 后：

```csharp
public IPaperPluginRuntime CreatePluginRuntime(PaperPluginRuntimeContext context)
{
    context.GlobalTopBar.SetActionHandler(invocation =>
    {
        var target = context.Workspace.GetPaper(invocation.TargetPaperId);
        // 根据目标 paper 执行操作。
    });

    context.GlobalTopBar.SetActions([
        new PaperTopBarAction
        {
            Id = "inspect-current",
            Icon = PaperTopBarIcon.SvgPath(
                "M3,3 L13,3 13,13 3,13 Z M6,8 L10,8",
                PaperTopBarSvgRenderMode.Stroke,
                1.5),
            ToolTip = "读取当前纸片",
            Priority = 100
        }
    ]);

    return new Runtime();
}
```

`SetPaperActions(...)` / `GlobalTopBar.SetActions(...)` 都是 replace 语义；传空数组得到空 action set。Paper session Dispose 自动撤掉 Paper contribution；provider Runtime Dispose 自动撤掉 Global contribution。

### 7.4 Web Paper action

Web body 只注册 Paper scope：

```js
await papertodo.request('topbar.paper.set', {
  actions: [
    {
      id: 'refresh',
      icon: { kind: 'character', value: '↻' },
      toolTip: '刷新'
    }
  ],
  hiddenHostActions: ['newNotePaper']
});
```

当前 ready body document 才能注册；贡献绑定 document generation。页面导航、renderer failure、body WebView 被替换或 session Dispose 时旧 Paper contribution 自动撤销。Body 调用 `topbar.global.set` 会得到 `global_topbar_app_runtime_only`。

### 7.5 Web Global Runtime

manifest：

```json
{
  "apiVersion": "2.3",
  "entry": "web/index.html",
  "runtime": "web/background.html",
  "capabilities": ["runtime"]
}
```

`runtime` 可省略；省略时默认使用 `entry` 同目录的 `runtime.html`。显式路径仍以插件目录为基准，并且必须位于 Web `entry` 的静态目录内。

当 provider 已启用且在当前工作区至少有一张实体插件 paper 时，该 Runtime 页面获得：

```js
papertodo.surface;                    // 'runtime'
papertodo.workspace.request(method, params);
papertodo.settings.get();
papertodo.state.get();
papertodo.state.save(state);
papertodo.papers.list();
papertodo.papers.setTitle(paperId, title);
papertodo.papers.setHeaderText(paperId, text);
papertodo.papers.setCapsulePresentation(paperId, presentation);
papertodo.papers.postBody(paperId, message);
papertodo.globalTopBar.setActions(actions);
papertodo.request(method, params);    // root transport
papertodo.onEvent(listener);
```

示例：

```js
const settings = await papertodo.settings.get();

await papertodo.globalTopBar.setActions([
  {
    id: 'inspect-current',
    icon: {
      kind: 'svgPath',
      value: 'M3,3 L13,3 13,13 3,13 Z M6,8 L10,8',
      renderMode: 'stroke',
      strokeWidth: 1.5
    },
    toolTip: '读取当前纸片',
    priority: 100
  }
]);

papertodo.onEvent(async message => {
  if (message.type !== 'topBarActionInvoked') return;
  const paper = await papertodo.workspace.request('papers.get', {
    paperId: message.action.targetPaperId
  });
});
```

Runtime 是独立 backend surface，不获得 `paper`、`body`、`mini` presentation API。runtime document 导航、renderer failure、最后一张实体插件 paper 消失或 Runtime Dispose 都会撤掉 Global action。Web Mini 也不能注册 Global Top Bar。

完整可运行示例见 `PaperTodo.Plugin.TopBarWeb`。

### 仅菜单操作（API 2.3）

`TopBar.SetPaperActions(...)` 与 `GlobalTopBar.SetActions(...)` 都可以在操作描述上设置 `MenuOnly = true`；Web 对应 `menuOnly: true`。默认是 `false`，保留已有顶栏与空间不足时移入菜单的行为。使用该字段的插件声明 `apiVersion: "2.3"`。

```csharp
context.GlobalTopBar.SetActions([
    new PaperTopBarAction { Id = "inspect", ToolTip = "查看纸片信息", MenuOnly = true }
]);
```

```js
await papertodo.globalTopBar.setActions([
  { id: 'inspect', toolTip: '查看纸片信息', menuOnly: true }
]);
```

仅菜单操作不需要图标、不创建顶栏按钮、不占顶栏空间；`ToolTip` 用作菜单文字，为空时显示 `Id`。`Visible`、`Enabled`、排序、数量限制、点击事件及 owner 失效清理沿用原来的规则。它们仍在现有插件操作菜单中，未加入内置快捷的排序／隐藏设置。指定纸片的纯文字 `PaperActions.SetActions(paperId, ...)` 接口保持不变。


**插件底栏（API 2.5）**。声明 `runtime`、`bottomBar` 和 `papers.read`。声明 `"bottomBarTargets": ["note", "todo"]` 或只写一种。用户只在「设置 → 插件」启停整个插件。启用后即使没有插件自己的纸片或尚无匹配目标，Runtime 也会启动；已有和新建的匹配纸片都可收到贡献，多个插件可同时作用于同一张纸片，没有逐纸片开关。Native 使用 `context.BottomBar`，Web Runtime 使用 `papertodo.bottomBar`。启动和收到 `TargetsChanged` / `bottomBarTargetsChanged` 时调用 `ListTargets()` / `listTargets()`。用 `SetItems(paperId, items)` / `setItems(paperId, items)` 为任意匹配纸片发布最多八项，传空数组可撤下该纸片的贡献。仅可点击项支持提示文字（`toolTip`）；只读标签忽略该字段，不拦截鼠标。

每项声明 `id`、文字和／或现有顶栏图标、`side`（`left` 或 `right`）、`order`、`priority`、`visible` 与 `clickable`。排序值越大越靠外，优先级越大越晚省略，两项均最高为 998。Native 用 `SetActionHandler` 接收点击，Web 接收 `bottomBarItemInvoked` 的 `message.item`。回调提供项目 ID、当前纸片与点击位置，可以打开插件弹窗。[底栏示例](PaperTodo.Plugin.BottomBarWeb/) 展示笔记字数和可点击的待办进度。

### 7.6 Protocol 2.1 Todo 与顶栏展示扩展

Protocol 2.1 的 provider Runtime 还可以向宿主发布两类轻量 contribution：

- `TodoActions`：给现有 Todo 行发布宿主绘制的操作按钮；点击时插件收到目标 Paper/Todo 和最新 `TodoSnapshot`；
- `TopBarLabels`：给现有 Paper 顶栏发布不可点击的宿主绘制标签。

Web Runtime 对应：

```js
papertodo.todoActions.set(paperId, todoId, actions);
papertodo.topBarLabels.set(paperId, labels);
```

这两类内容只在当前 Runtime 生命周期内存在，不成为长期业务状态。完整示例见 `PaperTodo.Plugin.Protocol21Web`。

### 7.7 纸片右键菜单与轻量弹窗

这组能力只补充现有入口：**纸片右键菜单的文字动作、笔记图片读取、点击处的临时弹窗**。仍使用 Protocol 2.1 的可选接口；不会仅因安装插件而启动 Runtime。

| Native 入口 | Web 入口 | 边界 |
| --- | --- | --- |
| `runtimeContext.PaperActions` | Runtime `papertodo.paperActions` | `papers.read`；给指定纸片注册文字菜单项 |
| `context.NoteAssets` | `papertodo.noteAssets` | `notes.read` 读取指定笔记的图片，`notes.append` 支持 Body / Runtime 追加图片（API 2.4） |
| `context.Popups` | Body / Runtime `papertodo.popups` | 内容由插件绘制，宿主负责一次定位和失焦关闭 |

这里的 `context` 可以是 `PaperBodyContext` 或 `PaperPluginRuntimeContext`。右键菜单入口仅由现有 provider Runtime 注册，使用 `SetActionHandler` / `SetActions(paperId, actions)`；Web 对应 `paperActions.set(paperId, actions)` 和 `paperActionInvoked` 事件。菜单项只包含 `Id` 和 `Text`，按声明顺序显示；不要求图标、不提供菜单提示、排序优先级或新的顶栏能力。替换、清除注册后旧菜单回调失效，Runtime 结束时清理所有注册。

右键点击返回 `PaperActionInvocation`：动作编号、当前纸片快照以及 `Position`。**已有的顶栏点击事件也增加可选 `Position` 属性，但保留原五参数构造与解构方法**，已编译的旧插件不需要使用新能力。位置是点击时的物理屏幕像素快照，不是控件引用或长期定位凭证；传回宿主即可，不应自行当成 WPF 逻辑坐标。

Native 用法（在现有 Runtime 的初始化中注册；示例内容类由插件实现）：

```csharp
var menus = context.PaperActions!;
var popups = context.Popups!;
menus.SetActionHandler(action =>
    popups.Open(action.Position, new() { Width = 320, Height = 240 },
        popup => new MyPanel(popup, action.Paper.Id)));
menus.SetActions(paperId, [new() { Id = "details", Text = "查看详情" }]);
```

`MyPanel` 实现 `IPaperPluginPopupContent`，返回工厂所在线程创建的全新、未挂载 WPF `View`。宿主不接收另一个 `Window`，不迁移已经挂在正文上的控件。工厂收到当前主题、现有 `Controls.ApplySelectStyle` 和关闭回调；内容被接管后，宿主在正常关闭或创建失败时释放一次。主题变化通过 `OnThemeChanged` 通知。

弹窗尺寸使用 WPF 逻辑像素，宿主首次显示时换算到目标显示器并约束在工作区内。每个 session / Runtime 只有一个弹窗，后一次打开替换前一个。**弹窗取得焦点；切到弹窗外关闭，在内部点击输入框、按钮或下拉列表不关闭。** 显示后不再跟随来源控件或窗口；宿主不额外接管 Esc，内容自己处理。插件结束或创建者网页导航时回收。没有独立常驻窗口、多窗口编号、嵌套开窗或长期锚点接口。

Web 在创建者页面中使用（`panel.html` 相对于 manifest `entry` 所在目录）：

```javascript
papertodo.onEvent(event => {
  if (event.type === 'paperActionInvoked') {
    const action = event.action;
    papertodo.popups.open(action.position, {
      entry: 'panel.html', width: 320, height: 240,
      data: { paperId: action.paper.id }
    }).catch(console.error);
  }
});
await papertodo.paperActions.set(paperId, [{ id: 'details', text: '查看详情' }]);
```

已有顶栏的 `topBarActionInvoked` 事件同样可以把 `event.action.position` 传给 `popups.open`。普通 Body 没有 `paperActions` 注册权，但有 `popups` 和 `noteAssets`。创建者可调用 `popups.close()`。

弹窗自身是小型前端，不是第二个 Runtime，其页面只得到以下能力：

```javascript
const { data, theme } = await papertodo.ready;
// 需要图片时传编号读取，不把大块 Base64 塞进初始 data。
const image = await papertodo.noteAssets.readImage(data.paperId, imageId);
document.querySelector('img').src = `data:${image.mime};base64,${image.bytes}`;
await papertodo.popup.post({ selected: imageId }); // 创建者收到 popupMessage
papertodo.popup.close();
```

弹窗可读取初始数据、接收主题事件、读取有权限的笔记图片、给创建者发消息和关闭自己；**不直接获得通用 Workspace 写入、菜单注册或再次开窗能力**。业务写入交给创建者处理。初始数据与单条消息上限 64 KiB；入口只接收本地 HTML，普通网页/邮件链接和外部新窗口请求交给系统默认程序打开，弹窗自身不导航；下载仍取消。页面导航会撤销旧消息凭证；可自动恢复的网页辅助进程故障不会关闭弹窗，主渲染或浏览器故障则关闭并向创建者报告 `popupError`。

`NoteAssets.ReadImage(paperId, imageId)` 返回 `PaperNoteImage` 的 MIME 和独立编码字节；Web 的 `bytes` 为 Base64。沿用 `notes.read`，只读内置 Markdown 笔记拥有的图片，单次上限 16 MiB。缺失、损坏或归属错误报告 `asset_not_found`，超限报告 `asset_too_large`。

#### 追加图片（API 2.4）

在 `plugin.json` 中声明 `apiVersion: "2.4"` 和 `notes.append` 权限。Native Body / Runtime 调用 `context.NoteAssets.AppendImage(paperId, imageBytes, imageName)`，Web Body / Runtime 调用 `await papertodo.noteAssets.appendImage(paperId, imageBase64, imageName)`。单次最多传入 8 MiB 编码图片，Web 使用无 data URL 前缀的 Base64。图片名可省略，仅用于元数据，最多 200 字符。Web Mini 使用 `papertodo.workspace.request('noteAssets.appendImage', {paperId, imageBase64, imageName})`。

宿主沿用正常的图片校验和压缩规则，保留目标内置 Markdown 笔记的待保存编辑，并在末尾追加图片。成功返回 `PaperId`、`ImageId` 和 `MarkdownReference`（Web 为小驼峰命名），返回时引用已写入正文。无效图片报告 `image_import_failed`，笔记末尾存在未闭合的代码块时报告 `image_reference_not_renderable`。Web 弹窗可向创建它的页面发送消息，请其写入。

## 8. 胶囊 presentation

### 8.1 宿主绘制的标准胶囊

插件可以提交 `PaperCapsulePresentation`。外壳、关闭区、Hover、拖动、贴边、跨屏、DPI 和输入始终由 PaperTodo 管理。

标准组件最多三个，按声明顺序排列：

- `text`
- `glyph`
- `statusDot`
- `progressRing`
- `progressBar`

组件支持 `fill`、固定 `width`、`tone` 和自定义 `color`。

宽度：

- Native：`PreferredWidth = PaperCapsulePresentation.AutomaticWidth`
- Web：`preferredWidth: 0`

表示让宿主按内容测量自然宽度。正数表示插件希望的完整内容段宽度（DIP），宿主仍会限制到合法范围。

`plainText` 应始终提供有意义的纯文字表示，用于只接受文本的临时 surface 和安全回退。

### 8.2 Native 自定义 WPF 胶囊

Native session 可实现 `IPaperCapsuleViewProvider`，由 `CreateCapsuleView(PaperCapsuleViewContext)` 分别为 `Regular`、`Docked` 创建 WPF 内容 View。

规则：

- 两种 surface 必须返回不同的 WPF 对象；
- View 必须 fresh、未挂载、pure-WPF；
- 不接受 `Window`、`HwndHost`、`WindowsFormsHost`、WebView2 或已有 parent 的控件；
- 自定义胶囊内容本身不拥有鼠标输入；
- 宿主仍拥有外壳、关闭区、点击、右键、拖动、Hover、贴边和 DPI；
- 创建失败或返回 `null` 时回退到标准胶囊；
- 自动宽度先由标准 presentation 解析，再把最终槽尺寸传给自定义 View；
- 同一 session/geometry 下宿主缓存 View，实时状态应原地刷新，不要靠持续重建 View。

Web 插件不提供 WPF 自定义胶囊，只使用宿主绘制的标准 presentation。

### 8.3 定制任意纸片的胶囊（API 2.4）

插件 Runtime 可以按 ID 定制现有待办、Markdown 笔记或其他插件纸片的胶囊。Native 调用 `context.Papers.SetCapsulePresentation(paperId, presentation)`，Web 调用 `await papertodo.papers.setCapsulePresentation(paperId, presentation)`。有 `papers.read` 权限时，可以用 `Workspace.ListPapers()` 或 `papertodo.workspace.request('papers.list')` 查工作区纸片 ID。

Native 自绘调用 `context.CapsuleViews.SetCapsuleView(paperId, presentation, createView)`。工厂在 UI Dispatcher 上收到目标胶囊的 surface、尺寸和主题，沿用上面的 WPF 视图规则。连续更新时可以复用同一个工厂，尺寸相同的视图会保持缓存。标准 presentation 仍用于尺寸计算和渲染回退。

每张纸片同时生效一份覆盖，由最后发布的 Runtime 持有。通过同一接口传入 `null` 可以清除自己的覆盖，Runtime 结束或 Web 文档被替换时也会清除，恢复目标原有胶囊。覆盖仅存在于当前运行期间，不写入目标的标题、正文或插件状态。

## 9. Edge Mini

Edge Mini 是快速浏览 surface。**插件贡献内容，PaperTodo 始终拥有 Edge 窗口、队列 placement、卡片外框、尺寸归一化和输入路由。** 插件不要创建自己的 Edge HWND，也不要复制宿主 queue/geometry 算法。

当前路径：

1. Native dedicated mini：`IPaperMiniViewProvider`；
2. Web dedicated mini：manifest `miniEntry`；
3. 没有 dedicated mini 时，宿主根据 custom/standard capsule 或 `plainText` 构造只读 preview。

### 9.1 Mini 尺寸

`PaperMiniViewSize` / `miniSize` 描述**包含宿主外框和关闭区的完整卡片尺寸**，单位 DIP。

协议没有固定的 120×90 下限或 480×420 上限。插件声明的 `width` / `height` 必须是**正且有限的数值**；宿主只按当前显示器可用工作区约束最终尺寸。

`miniMaxSize` 是可选的**容量上界声明**：插件承诺该 Mini 在当前协议下不会请求超过它的宽高，宿主可据此准备 bounded host，而不是无理由预留一个很大的 WebView/HWND/承载面。它不是插件取得窗口尺寸 authority；最终尺寸仍由 PaperTodo 的显示器工作区和宿主规则限制。Web 插件声明 `miniMaxSize` 时必须有 `miniEntry`，且 `miniSize` 不能大于它。Native 也可以在 manifest 中声明同一上界；省略时宿主使用兼容容量策略。

默认首选尺寸：

```text
320 × 220 DIP
```

内置 Todo / Markdown 可以继续使用自己的 renderer envelope 和视觉默认尺寸；这些值不是插件协议限制。Native `PreferredMiniViewSize` 可以随会话状态变化；宿主在没有活动 queue-proxy 事务时可以直接调整 bounded host，如果尺寸变化正好发生在 queue translation 中，增长可能短暂延后到该事务结束。**不推荐在 Mini 已显示时高频改变尺寸，也不要把 Preferred Size 当作动画参数**，因为尺寸变化可能触发宿主/native 重新布局并造成短暂卡顿。

### 9.2 Native dedicated mini

实现 `IPaperMiniViewProvider`。dedicated mini 与正文可以共享同一业务 model，但必须是不同 WPF 控件实例。

规则：

- `CreateMiniView` 必须返回 fresh / unparented / pure-WPF tree；
- 不接受 `Window`、`HwndHost`、WindowsFormsHost、WebView2；
- 返回 `null` 或创建失败不会让正文 session 失败；
- `OnMiniViewVisibilityChanged(false)` 从收起开始发送；可暂停刷新和输入，但保留最后绘制内容完成离场；
- Edge host 不取得键盘焦点，mini 不应依赖文本输入。

标准 WPF Button、选择器、滚动条、Thumb、Hyperlink 等可以取得 pointer input。其他自定义元素可声明：

```csharp
PaperMiniViewInteraction.SetConsumesPointer(element, true);
```

### 9.3 Web dedicated mini

Web manifest：

```json
{
  "entry": "web/index.html",
  "miniEntry": "web/mini.html",
  "miniSize": { "width": 300, "height": 190 },
  "miniMaxSize": { "width": 360, "height": 240 }
}
```

`miniEntry` 使用独立 WebView2，应保持本地、轻量，不要再次加载完整远程应用。

publication 流程：透明内容占位 → 延后 cold WebView2 初始化 → 当前 document `initialize` → 页面首轮真实布局后 `papertodo.mini.ready()` → 当前 generation challenge → `CompositionTarget.Rendering` publication boundary → generation/visibility 仍匹配才发布 Web surface。

因此不要假设 `mini.ready()` 一调用就同步可见，也不要依赖旧胶囊替 Web 页面占位。

Web Mini 的 pointer 默认属于 PaperTodo。局部控件确实需要网页自己处理点击/按下/拖动时声明：

```html
<button type="button" data-papertodo-interactive>暂停</button>
```

宿主把这些元素的当前 DOM 矩形镜像到 WPF 输入层；未标记区域继续用于打开完整 paper、拖动 Edge Mini 等宿主交互。不要把整个页面根节点无差别标记为 interactive。

正文与 mini 获得同一个宿主管理 state/settings。任一 surface `saveState` 后，另一侧收到 `stateChanged`；接收方不要原样再次 `saveState`，避免回声。

Web mini 不取得键盘焦点，也**不拥有 Top Bar 注册权**。

## 10. Web 插件

### 10.1 本地 origin 与 bridge

Web `entry` 所在目录是本地静态根，建议固定为 `web/`，避免把 `.runtime/` 暴露进页面资源映射。

插件自己的本地顶层页面运行在：

```text
https://<plugin-id>.papertodo.local/
```

只有该插件的本地 **top-level document** 获得 `window.papertodo`。远程页面、iframe 或其他 origin 不获得宿主 bridge。

PaperTodo 把 Web 插件视为可信内容；同源 frame/popup 和 permission 保持 WebView2 默认行为，外部顶层导航及外部新窗口请求交给系统默认程序。普通 HTTP/HTTPS 下载优先交给系统默认浏览器；`blob:`、`data:` 等 session-local download 保留 WebView2 默认行为。

### 10.2 Body bridge

正文页可用：

```js
papertodo.surface;                    // 'body'
papertodo.saveState(state);
papertodo.registerStateProvider(fn);
papertodo.paper.setTitle(text);
papertodo.paper.setHeaderText(text);
papertodo.paper.setCapsulePresentation(value);
papertodo.body.setInputClaims(['escapeKey', 'contextMenu']);
papertodo.body.markDirty();
papertodo.body.openExternal(url);
papertodo.runtime.post(message);
papertodo.workspace.request(method, params);
papertodo.request(method, params);           // Paper Top Bar 使用 root transport
papertodo.onHostEvent(types, listener, options);
papertodo.onEvent(listener);
```

宿主会发送：

```text
initialize
stateChanged
settingsChanged
activated
deactivated
visibilityChanged
presentationChanged
themeChanged
typographyChanged
dpiChanged
commitRequested
cancelInteractions
hostResponse
hostEvent
hostSubscriptionError
topBarActionInvoked
runtimeMessage
```

`initialize` 包含当前 surface、paper/provider ID、API/state 版本、state、settings、permissions、theme、`uiLanguage`、runtime visibility 和 presentation visibility。插件翻译接入见 §3.4。

### 10.3 Mini bridge

`miniEntry` 页可用：

```js
papertodo.surface;                    // 'mini'
papertodo.mini.ready();
papertodo.saveState(state);
papertodo.registerStateProvider(fn);
papertodo.paper.setTitle(text);
papertodo.paper.setHeaderText(text);
papertodo.paper.setCapsulePresentation(value);
papertodo.body.markDirty();
papertodo.body.openExternal(url);
papertodo.runtime.post(message);
papertodo.workspace.request(method, params);
papertodo.onEvent(listener);
```

Mini 没有正文的 `setInputClaims`，也不能注册 Top Bar。键盘焦点始终不属于 Edge Mini；pointer 默认归宿主，只有 `data-papertodo-interactive` 局部区域交给网页。Mini 的 host-request 路由只接受当前列出的 Workspace 数据方法，不按方法名前缀自动继承未来宿主能力。

Body/Mini 的 `runtime.post(...)` 只表示当前 provider Runtime 是否接受消息，不是业务 ACK 或持久消息队列。

### 10.4 Plugin runtime bridge

声明 `runtime` 的 Web 插件在 provider 已启用且当前工作区至少有一张实体插件 paper 时创建独立 Runtime surface。manifest 的 `runtime` 可自定义入口；省略时默认 `entry` 同目录 `runtime.html`：

```js
papertodo.surface;                    // 'runtime'
papertodo.workspace.request(method, params);
papertodo.settings.get();
papertodo.state.get();
papertodo.state.save(state);
papertodo.papers.list();
papertodo.papers.setTitle(paperId, title);
papertodo.papers.setHeaderText(paperId, text);
papertodo.papers.setCapsulePresentation(paperId, presentation);
papertodo.papers.postBody(paperId, message);
papertodo.globalTopBar.setActions(actions);
papertodo.todoActions.set(paperId, todoId, actions);
papertodo.todoActions.clear(paperId, todoId);
papertodo.todoActions.clearAll();
papertodo.topBarLabels.set(paperId, labels);
papertodo.topBarLabels.clear(paperId);
papertodo.topBarLabels.clearAll();
papertodo.request(method, params);    // root transport
papertodo.onEvent(listener);
```

Runtime 的 `initialize` 包含 `settings`、`uiLanguage`、provider Runtime `state` 及其版本、当前 provider `papers` 快照；后续设置变更会收到 `settingsChanged`，Paper 增删和 Body 消息会收到 `paperEvent`。API 2.2 另提供 `papertodo.onHostEvent(types, listener, options)` 订阅 Workspace 事件，复用 Native 的 observe/read 权限。它没有 `paper`、`body`、`mini`、`saveState` 等 paper-session API。

`papertodo.papers.postBody(...)` / Native `Papers.PostToBody(...)` 只尝试交给当前 live Body，返回值表示该 Body 当前是否接受（Web Body 可能暂存至 document ready）；它不是持久消息队列，也不是业务 ACK 或最终送达保证。

### 10.5 状态写入

每次真实 paper-session state mutation 后尽快 `saveState`。`registerStateProvider` 只是让宿主在 `commitRequested`、页面隐藏/卸载等边界尽量 flush 当前状态，不应被当作唯一 durability 机制。

Runtime state mutation 后则尽快调用 Native `context.State.Save(json)` 或 Web `papertodo.state.save(state)`。Runtime 没有 `registerStateProvider` / `commitRequested` flush。

## 11. Native 插件

Native 插件是 fully trusted / unsandboxed .NET/WPF 代码，与 PaperTodo 当前用户权限一致。

关键规则：

- `IPaperBodyPlugin` 是 factory，不保存某一张 paper 的 session state；
- 每个 paper body session 使用新的 plugin object / `IPaperBodySession`；
- 没有 `runtime` 时，manifest-only discovery 不会仅因启动而加载 Native DLL；
- 声明 `runtime` 时，只有 provider 已启用且在当前工作区至少有一张实体插件 paper 才会创建 provider runtime；
- Runtime 与 paper session 是不同对象/lifetime，不能把某张具体 paper session 当作 Global runtime authority；
- entry assembly 必须只有一个有效 `IPaperBodyPlugin` 实现；
- 插件文件变化/删除统一重启 PaperTodo 生效；
- 私有依赖和 native library 放在插件自包含目录；
- 不重复携带宿主共享程序集；
- timer、task、subscription、Top Bar contribution、外部资源都必须跟随各自 session/runtime 生命周期结束。

需要宿主统一视觉的 select 可使用 `PaperBodyContext.Body.Controls`，不要复制 PaperTodo 内部 popup/theme/DPI 细节。

## 12. 示例项目怎么选

| 示例 | 重点 |
| --- | --- |
| `PaperTodo.Plugin.Protocol21Web` | **Protocol 2.1 contribution 专项示例**：Todo 行操作、顶栏标签、最新 TodoSnapshot |
| `PaperTodo.Plugin.TopBarWeb` | **Protocol 2.3 Top Bar/action 专项示例**：body Paper action + 仅菜单 Web Runtime Global action、目标 Paper context、Workspace 复用 |
| `PaperTodo.Plugin.SampleClock` | Native 主示例：settings、background updates、标准 capsule、自定义 WPF capsule、dedicated WPF mini |
| `PaperTodo.Plugin.OfficialClockWeb` | Web 主示例：body/mini 双页面、`miniEntry`、state/settings 同步、startup paper、background updates |
| `PaperTodo.Plugin.FocusTimer` | Native 有状态交互：正文与 dedicated mini 共享计时 model，mini 内直接开始/暂停/继续 |
| `PaperTodo.Plugin.ReviewArchive` | Workspace 数据读取/observe、插件 state 与长期数据的组合使用 |
| [PaperTodo.Plugin.Webhook](https://github.com/snownico0722/PaperTodo/blob/main/plugin-samples/PaperTodo.Plugin.Webhook/README.md) | 按事件类型向 HTTP(S) 接收端转发宿主事件，展示 Runtime 事件订阅、路由设置即时生效和后台 JSON POST 发送 |
| `PaperTodo.Plugin.CloudGenshin` | 正文含 WebView2/native child 时：完整远程应用留正文，Edge Mini 使用独立 pure-WPF 状态面板 |

开发新插件时优先从与目标最接近的示例复制最小结构，不要一次合并所有示例能力。

## 13. 常见错误

### Manifest / Runtime

- 新插件仍以 `apiVersion: "2.0"` 或更早版本为目标；新开发应使用 `2.6`，已有 `2.1`～`2.5` 插件继续兼容；
- 插件目录名和 `id` 不一致；
- `id` 使用非法字符或宿主保留 ID `data` / `data1`–`data5` / `builtin.markdown`；
- Web 声明 `runtime`，但默认 `runtime.html` 不存在，或显式 `runtime` 路径不存在/跑出 Web `entry` 静态目录；
- Native 声明 `runtime` 却没有实现 `IPaperPluginRuntimeProvider`；
- 以为只安装插件、零实体插件 paper 时也会启动 Runtime；
- 把 `runtime` 当成 `startupPaper`；前者不负责创建 paper，后者才负责自启动实体 paper；
- 修改插件文件后期待当前进程自动重新扫描/热替换；当前规则是重启 PaperTodo；
- `miniSize` 没有对应 `miniEntry`；
- `miniSize` 超过 `miniMaxSize`，或 Web 声明 `miniMaxSize` 却没有 `miniEntry`；
- Web `miniEntry` 跑出 `entry` 静态目录；
- 还在入口 DLL 中维护另一份 id/version/API/state/runtime metadata；`plugin.json` 才是唯一 authority；
- `quick: true` 超过三个；
- `startupPaper.enabledSetting` 没有指向 boolean setting；
- 声明未知 `capabilities` / `permissions`。

### Top Bar

- 把 Top Bar 当 Workspace 数据 API；
- 给 PaperTodo 传 `FrameworkElement` / Button / 完整 SVG，而不是 action descriptor；
- action ID 重复、超过 64 字符或含非法字符；
- 一个 session 超过 4 个 Paper action；每个 provider Runtime 最多 256 个 Global action；
- 误以为插件 `Priority` 可以超过宿主按钮；宿主 action 永远拥有更高优先级；
- SVG 传完整 `<svg>` 而不是 Path Data；
- `Stroke` 使用非有限或 0.1～4.0 之外的 `strokeWidth`；
- 想隐藏关闭/置顶/拖动等宿主生命线；
- 为 Top Bar 另写正文 mutation，而不是复用 Workspace；
- 从 paper body / Web Mini 注册 Global action，而不是 Runtime；
- 把 Global contribution 绑到某个具体 body session、paper 可见性或展开状态，而不是 provider 的实体 paper 存在性；
- Web body reload 后仍假设上一 document 的 Paper contribution 有效。

### WPF surface

- 把同一个 WPF 元素同时返回给正文、Regular capsule、Docked capsule 或 mini；
- 返回已有 parent 的控件；
- 把 `Window`、`HwndHost`、WindowsFormsHost、WebView2 当成可迁移/custom mini tree；
- 在只读 custom capsule 中放需要点击的按钮；
- 让 Edge Mini 依赖键盘焦点。

### Web Mini

- 认为 `miniSize` 仍有固定 120×90～480×420 协议范围；
- 把 `miniMaxSize` 当成插件取得窗口最终尺寸控制权；
- 需要网页处理点击的局部控件没有 `data-papertodo-interactive`；
- 为接管输入把整个页面根节点无差别标记 interactive；
- 假设 `mini.ready()` 后 Web surface 同步立即显示。

### 状态

- 只在 `Commit()` 或页面卸载时保存；
- 收到 `stateChanged` 后原样 `saveState` 造成 body/mini 回声；
- 把普通 per-paper state 同时写进 `plugins/data` 和 `.runtime/`；
- state 迁移失败时写空对象覆盖旧数据；
- 单张 paper state 超过 10 MiB。

### Workspace / 生命周期

- 没 permission 就调用 Workspace；
- 用 observe 权限误当 read 权限；
- paper session 尝试删除承载自己的 active paper；
- 不需要后台运行却声明 `runtime`；
- session/runtime Dispose 后仍让 timer/task/subscription 继续；
- 在 Native Runtime 顶栏回调里直接长时间阻塞 UI 线程；
- 让插件自己接管 Edge HWND、queue placement、外框或 geometry。

## 14. 提交插件前

- 新 `plugin.json` 使用当前目标 `apiVersion: "2.6"`，需要兼容旧宿主时声明对应版本；
- 所有 metadata 只在 `plugin.json` 中声明，Native 入口 DLL 只提供行为实现；
- 声明 `runtime` 时：Native 实现 `IPaperPluginRuntimeProvider`；Web 默认提供 `entry` 同目录 `runtime.html`，或用 `runtime` 指定同一 Web 静态目录内的其他入口；
- Runtime 需要插件设置时使用自己的 `context.Settings.Json` + `Settings.Subscribe(...)` / `papertodo.settings.get()` + `settingsChanged`，不借用隐藏 paper session；
- 正常可见启动时 startupPaper 先决定是否创建/恢复实体插件 paper；Runtime 按宿主启用状态及当前工作区的最终实体 paper 数量启动；
- Global Top Bar 只由 Runtime 注册：删除非最后一张不应消失，删除/改造最后一张必须撤销；Global action 用 `Priority` 表达插件内部优先级，宿主 action 始终更高；
- Native 使用统一 build/install 脚本跑通；
- 最终 `plugins/<id>/` 不包含 PDB/XML/重复 shared assemblies；
- `.runtime/` 不被构建脚本误删；
- Web body 与 mini 的 state/settings 同步没有回声；
- Web mini 只有真正需要 pointer 的局部元素声明 `data-papertodo-interactive`；
- `miniMaxSize` 如声明，应真实覆盖 Mini 可能请求的最大尺寸，且 `miniSize` 不超过它；
- Top Bar 只提交 host-rendered descriptor；Paper contribution 随 session 撤销，Global contribution随 Runtime 撤销；
- capsule 提供合理 `plainText`；
- custom WPF surface 均为 fresh / unparented / pure-WPF；
- Edge Mini 不依赖键盘输入；
- 只声明实际需要的 permissions / `runtime`；
- 切换 provider、删除 paper 时 0↔1 Runtime ownership 正确；宿主禁用插件、切换工作区和退出 PaperTodo 都完整撤销旧 Runtime 与 Global Top Bar。重新启用或新建的 session 使用当前工作区的数据及界面语言。

## data.json 显式重载（宿主 2.2 能力）

Native Body / Runtime 使用 `Workspace.ReloadData()` / `Workspace.GetDataReloadStatus()`；Web Body / Mini / Runtime 使用 `papertodo.workspace.request('data.reload', {})` 和 `papertodo.workspace.request('data.status', {})`。MCP 工具对应 `reload_data`（需要完整写入权限）和只读的 `get_data_reload_status`。

插件侧调用 `ReloadData()` / `MergeData()` 或 Web 的 `data.reload` / `data.merge` 必须在插件清单声明高权限 `data.import`；`data.status` 无需此权限。MCP 仍使用原有完整写入权限控制。

宿主**不监听或轮询磁盘文件，也不在普通自动保存时比较外部文件指纹**。`reload_data` 主动接受校验后的活动工作区数据，可能覆盖尚未保存的内存修改；无效或缺失输入直接报告错误。没有显式请求时，普通保存保持原行为，可能覆盖外部编辑。显式重载会使此前已排队的旧保存失效，关机/崩溃仍不会执行最后强存。

可选的 `merge_data`（需要 MCP 完整写入权限）仅提供**有真实原始基线的三方合并**。外部工具必须保留开始编辑时实际读到的完整 JSON，传给 MCP `merge_data(baseline_json: originalJson)`、Native `Workspace.MergeData(originalJson)` 或 Web `papertodo.workspace.request('data.merge', { baselineJson: originalJson })`；参数是 JSON 字符串，不是路径或后来重新读取的文件。缺少、空白或无效的基线一律返回 `invalid`，不存在两方整份选择。`general.data_merge_conflicts` 的 `ask`（默认）、`external`（外部优先）、`internal`（内部优先）只处理真正冲突的字段，保留其他独立修改；正文按字段而不是逐行合并。MCP 的请求仍受 8,000,000 字符上限约束。

对真正的三方冲突选择后，宿主会核对本次读取的外部文件未再次变化，再通过原子写入器提交；冲突归档在提交前完成。合并操作返回 `pending` 时通过 `get_data_reload_status` 查询最终结果；请求失败不改变已验证的内存状态，也不额外暂停普通保存。无插件 DLL 热替换；正常 Todo / Note 编辑仍优先用领域 API。技术选型见 D-060、D-061 和 D-063；D-062 中关于普通保存暂停/指纹的选择已废止。系统终止不执行最后保存，普通用户主动退出若必要保存失败则取消退出。

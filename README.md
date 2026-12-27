<p align="center">
  <img src="Assets/app256.png" width="128" alt="FoldDesktop 图标" />
</p>

<h1 align="center">FoldDesktop</h1>

<p align="center">把散乱的 Windows 桌面图标，收进一枚枚可展开的毛玻璃堆叠卡片。</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%2B%20x64-0078D6?logo=windows" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet" alt=".NET 8" />
  <img src="https://img.shields.io/badge/UI-WPF-0A84FF" alt="WPF" />
  <img src="https://img.shields.io/badge/version-0.0.3-informational" alt="Version" />
  <img src="https://img.shields.io/badge/language-简体中文-34C759" alt="Language" />
</p>

FoldDesktop 是一款运行在 Windows 桌面上的开源桌面整理工具：它不接管系统桌面图标，而是在桌面图标层之上放置若干独立的「堆叠」卡片。把桌面文件、文件夹、快捷方式或系统图标拖进卡片即可收纳；平时卡片收起成三层扇形图标，单击即在原地展开成网格，双击成员直接打开。

## 目录

- [功能特性](#功能特性)
- [运行环境](#运行环境)
- [安装与运行](#安装与运行)
- [快速上手](#快速上手)
- [命令行参数](#命令行参数)
- [数据与配置](#数据与配置)
- [从源码构建](#从源码构建)
- [测试](#测试)
- [打包安装程序](#打包安装程序)
- [项目结构](#项目结构)
- [实现要点](#实现要点)
- [已知限制](#已知限制)
- [参与贡献](#参与贡献)
- [致谢](#致谢)
- [许可证](#许可证)

## 功能特性

- **桌面堆叠卡片**：每个堆叠是一张 84×96 DIP 的无边框分层窗口，带超椭圆（squircle）圆角、毛玻璃背景与描边；收起态显示三层扇形真图标、堆叠名与成员数量。
- **原地展开**：单击卡片在框内展开成员网格，可滚动查看；展开面板优先落在整行卡片的上方或下方空位，自动避开其它堆叠并保持在当前显示器工作区内；同一时刻仅展开一个堆叠，再次点击空白处、收起按钮或桌面空白处即可收回。
- **可拖动、可吸附**：拖动卡片自由摆放，位置以物理像素持久化；拖动结束自动贴齐 / 避让其它堆叠，启动时自动让位避免重叠，多显示器与 PerMonitorV2 DPI 下自动夹进最近的工作区。
- **实时毛玻璃**：卡片与展开面板使用独立的高斯模糊遮罩。拖动滑块可实时调整 0–64 px 的模糊半径，调至 0 时背景透明，卡片仍可点击。描边宽度为 0–6 px，可选 8 种颜色。
- **单堆独立外观**：在「设置 → 外观」的下拉框选择堆叠，直接调整模糊度、描边宽度或颜色即可启用独立外观。勾选「跟随全局默认」可清除该堆叠的独立设置。
- **拖入即收纳**：
  - 桌面上的文件、文件夹、快捷方式拖入堆叠后会被**真实移动**到受管目录，桌面图标随之消失，可随时还原回原位置。
  - 非桌面文件拖入只登记引用（`ref`），原文件保持不动。
  - 支持「此电脑」「回收站」「网络」「控制面板」「库」等系统虚拟图标的拖入。
- **安全还原**：移出成员、删除堆叠、一键还原全部已收纳文件；原路径被占用时自动改名，不覆盖已有文件；还原失败绝不删除受管目录里的文件，并明确提示文件留存路径。
- **设置窗口**：
  - **堆叠管理**：新建 / 重命名 / 删除堆叠，管理成员移出，从开始菜单与桌面扫描应用（带搜索），或浏览选择 `.lnk` / `.exe` 加入当前堆叠。
  - **外观**：设置全局模糊度与描边宽度，也可为各堆叠单独调整模糊度、描边宽度和颜色。
  - **通用**：开机自动启动、桌面右键菜单开关、打开应用后自动收起、检查更新、还原所有已收纳的桌面文件。
- **软件更新**会在启动时和每 6 小时检查一次 GitHub 正式版。发现新版后，点击设置窗口版本号旁的「有新版本」或「通用」中的「下载更新」，选择保存位置。安装包优先通过 gh-proxy.com 加速下载，校验大小和 SHA-256 后由用户运行安装。若无法直接从 GitHub 取得版本信息，会通过加速站查询并从 GitHub 直下载安装包。缺少匹配的安装包或校验值时可前往发布页。
- **快捷方式图标**支持读取 Windows 快捷方式的自定义图标、目标程序的图标，以及 Steam 等平台在 .url 文件中指定的游戏图标。
- **系统集成**：常驻托盘（新建堆叠 / 设置 / 退出）；桌面空白处右键出现「新建堆叠」「FoldDesktop 设置」；单实例运行，再次启动时把请求转发给已有实例；开机自启时静默驻留。
- **流畅的展开动画**：图标沿曲线从堆叠飞向网格、收起时反向飞回；由原生 DirectComposition 合成层驱动，缺少 `FoldMotion.dll` 时自动回退为 WPF 动画。
- **失效项容错**：成员原路径失效时可右键「重新指定启动文件…」（保留原收纳文件），也可恢复原启动文件；快捷方式优先交给 Shell 解析，保留启动参数与 URL 协议。

## 运行环境

| 项目 | 要求 |
| --- | --- |
| 操作系统 | Windows 10 1809（17763）或更新版本，Windows 11 亦可 |
| 架构 | x64 |
| 运行时 | 安装包已自带 .NET 8 运行时；从源码运行需 .NET SDK 8.0 |
| 界面语言 | 简体中文 |

## 安装与运行

### 使用安装包

运行 `public\FoldDesktop-Setup-0.0.3.exe`，按向导完成安装（默认安装到当前用户的 `%LOCALAPPDATA%\Programs\FoldDesktop`，无需管理员权限）。

> `public\` 目录已写入 `.gitignore`，不随仓库提交；如本地没有安装包，请参照[打包安装程序](#打包安装程序)自行生成。

卸载程序只移除程序文件，不会删除已收纳的桌面文件、堆叠配置与个人设置。若不再使用，建议先在「设置 → 通用」中点击「还原所有已收纳的桌面文件」再卸载。

### 从源码运行

```powershell
dotnet run --project FoldDesktop.csproj
```

## 快速上手

1. **首次启动**：程序自动创建一个「堆叠 1」并打开设置窗口；屏幕上方会出现一枚堆叠卡片。
2. **收纳图标**：把桌面图标直接拖到堆叠卡片上。来自当前用户桌面的项目会被移入受管目录；其它位置的文件只做引用。
3. **展开堆叠**：单击卡片，成员在框内网格展开；再次点击卡片空白处、右上角收起按钮或桌面空白处收回。
4. **打开成员**：在展开的网格中单击选中成员，双击打开；右键成员可选择「打开」「重新指定启动文件…」「移出堆叠」「打开文件所在位置」。
5. **管理堆叠**：右键卡片可「新建堆叠…」「重命名…」「展开 / 收起」「删除堆叠…」；托盘图标左键打开设置，右键提供「新建堆叠」「设置…」「退出」。
6. **桌面右键**：在桌面或文件夹空白处右键，选择「新建堆叠」或「FoldDesktop 设置」（Windows 11 中位于「显示更多选项」）。

> **收纳说明**：`moved` 成员的文件实体位于 `%LOCALAPPDATA%\FoldDesktop\store\<stackId>\`，`stacks.json` 中记录其 `originalPath`。即使程序未运行，也可以按该映射手动把文件移回桌面。

## 命令行参数

| 参数 | 行为 |
| --- | --- |
| （无参数） | 显示所有堆叠并打开设置窗口；若已有实例在运行，则唤起该实例的设置窗口 |
| `--silent` | 仅驻留托盘与堆叠，不打开设置窗口（开机自启使用） |
| `--new-stack` | 弹出命名框新建一个堆叠 |

## 数据与配置

所有数据默认保存在 `%LOCALAPPDATA%\FoldDesktop\`，可通过环境变量 `FOLDDESKTOP_DATA` 覆盖根目录（便于便携使用或测试）。

```text
%LOCALAPPDATA%\FoldDesktop\
├─ settings.json          # 全局设置
├─ stacks.json            # 堆叠、位置与成员
└─ store\
   └─ <stackId>\           # moved 成员的物理文件
```

### `settings.json`

| 字段 | 类型 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `blurRadius` | number | `20` | 全局背景模糊半径（0–64 px） |
| `borderWidth` | number | `1.5` | 全局描边宽度（0–6 px） |
| `autostart` | boolean | `false` | 是否开机自动启动 |
| `shellMenu` | boolean | `true` | 是否注册桌面右键菜单 |
| `autoCollapseOnOpen` | boolean | `false` | 打开成员后是否自动收起当前堆叠 |

### `stacks.json`

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `id` | string | 堆叠唯一标识 |
| `name` | string | 堆叠名称 |
| `x` / `y` | number | 窗口左上角物理像素坐标（虚拟屏绝对坐标） |
| `monitor` | string | 所在显示器设备名，如 `\\.\DISPLAY1` |
| `members[].kind` | `"moved"` \| `"ref"` | 真实收纳或仅引用 |
| `members[].path` | string | 当前路径（`moved` 指向 store 内文件）；系统虚拟项形如 `::{CLSID}` |
| `members[].originalPath` | string \| null | `moved` 成员的还原目标路径 |
| `members[].launchPath` | string \| null | 用户重新指定的启动文件（可选，不改动收纳与还原路径） |
| `blurRadius` / `borderWidth` / `borderColor` | 可选 | 单堆外观覆盖，缺省 `null` 表示跟随全局 |

配置采用「写临时文件再替换」的原子写入方式，降低异常退出导致配置损坏的风险。

## 从源码构建

### 前置条件

- Windows 10 1809+ x64
- [.NET SDK 8.0](https://dotnet.microsoft.com/download/dotnet/8.0)
- 可选：Visual Studio 2022 生成工具（MSVC v143 x64 C++ 工具链及含 C++/WinRT 的 Windows SDK），用于编译原生动画与实时模糊组件

### 构建与运行

```powershell
# 还原并构建（Release）
dotnet build FoldDesktop.csproj -c Release

# 直接运行
dotnet run --project FoldDesktop.csproj -c Release
```

项目默认会在检测到 Visual Studio 生成工具时自动编译 `FoldMotion.dll`；未安装 C++ 工具链时构建目标会跳过它，程序自动回退到 WPF 动画与壁纸模糊，也可以显式关闭：

```powershell
dotnet build FoldDesktop.csproj -c Release -p:BuildMotion=false
```

若只需生成可分发的便携目录：

```powershell
dotnet publish FoldDesktop.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## 测试

单元测试基于 xUnit，覆盖配置读写、收纳 / 还原、同名冲突、布局吸附与展开避让、动画曲线、系统虚拟图标、堆叠交互和外观页选择、预览与保存：

```powershell
dotnet test FoldDesktop.Tests\FoldDesktop.Tests.csproj -c Release
```

以下依赖真实 GUI 的行为无法完全自动化，发布前建议手动回归：展开 / 收起动画观感、真实拖放、托盘与右键菜单、设置窗口各操作、圆角外区域点击穿透。

测试项目的嵌套路径已通过 `Compile Remove` 从主项目中排除，无需单独处理。

## 打包安装程序

安装包使用 [Inno Setup 6](https://jrsoftware.org/isinfo.php) 制作。脚本会先执行自包含单文件发布，再调用 `ISCC.exe` 生成安装包：

```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
# 或指定 ISCC 路径
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1 -IsccPath "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
```

产物输出到 `public\FoldDesktop-Setup-<版本>.exe`（当前为 `0.0.3`）。安装脚本仅使用当前用户权限写入 `HKCU`，卸载时会清理指向本安装目录的开机启动项与桌面右键菜单注册表项。

发布更新时，请使用 `v<版本>` 标签创建 GitHub 正式 Release，并上传同版本的 `FoldDesktop-Setup-<版本>.exe`。应用会忽略草稿和预发布版本。

## 项目结构

```text
FoldDesktop/
├─ App.xaml / App.xaml.cs         # 应用入口：单实例、IPC、启动参数分发、托盘
├─ FoldDesktop.csproj             # 项目文件（net8.0-windows，WPF + WinForms 托盘）
├─ app.manifest                   # PerMonitorV2 DPI、Windows 10/11 兼容声明
├─ Core/
│  ├─ ConfigStore.cs              # settings.json / stacks.json 读写与变更广播
│  ├─ StoreManager.cs             # moved 成员收纳、还原、跨卷回退、安全删除
│  ├─ AppScanner.cs               # 扫描开始菜单与桌面的应用
│  ├─ ShortcutResolver.cs         # 快捷方式解析与失效启动路径修复
│  ├─ VirtualShellItems.cs        # 系统虚拟图标（此电脑 / 回收站等）识别
│  ├─ DesktopLayer.cs             # 跟随桌面宿主、维护窗口层级与所有者
│  ├─ LayoutSnapper.cs            # 堆叠吸附、防重叠、展开态避让（纯函数）
│  ├─ LiveBackdrop.cs             # 实时遮罩的裁剪、定位与生命周期
│  ├─ BackdropCapture.cs          # 兼容模式下的壁纸读取与裁剪
│  ├─ StackMotion.cs              # 展开 / 收起动画曲线
│  ├─ MotionCompositor.cs         # DirectComposition 原生动画调用封装
│  ├─ MotionMember.cs             # 动画成员数据
│  ├─ IconCache.cs                # 图标提取与缓存
│  ├─ UpdateClient.cs             # GitHub 正式版查询、加速下载与校验
│  ├─ UpdateService.cs            # 定时检查与更新状态
│  ├─ ScreenUtil.cs               # 多显示器物理像素坐标工具
│  ├─ ShellMenu.cs                # HKCU 桌面右键静态动词注册
│  ├─ Superellipse.cs             # squircle 超椭圆几何
│  ├─ Ipc.cs                      # 单实例命名事件 IPC
│  └─ NativeMethods.cs            # Win32 P/Invoke 封装
├─ Windows/
│  ├─ StackWindow.xaml(.cs)       # 堆叠卡片与展开面板
│  ├─ StackWindow.Motion.cs       # 展开 / 收起动画编排
│  ├─ SettingsWindow.xaml(.cs)    # 设置窗口（堆叠管理 / 外观 / 通用）
│  ├─ SettingsWindow.Updates.cs   # 版本提示与下载操作
│  └─ PromptDialog.xaml(.cs)      # 新建 / 重命名命名弹窗
├─ Tray/TrayIcon.cs               # 托盘图标与菜单
├─ Native/
│  ├─ FoldMotion.cpp              # C++17 DirectComposition 动画层（可选组件）
│  ├─ Backdrop.cpp                # Windows 合成器高斯模糊画刷
│  └─ BuildMotion.cmd             # 调用 MSVC 编译 FoldMotion.dll
├─ Assets/                        # 应用图标资源
├─ FoldDesktop.Tests/             # xUnit 单元测试
└─ installer/                     # Inno Setup 脚本与打包脚本
```

## 实现要点

| 主题 | 做法 |
| --- | --- |
| 窗口层级 | 不创建全屏覆盖层；每个堆叠是独立分层窗口，位于桌面图标层之上、普通窗口之下。把桌面图标宿主（`Progman` / `WorkerW`）设为堆叠与面板的 Win32 所有者，按 Win+D 显示桌面时跟随移动；设置 `WS_EX_NOACTIVATE`，点击与激活都不会把卡片抬到普通窗口之上。 |
| 点击穿透 | `WM_NCHITTEST` 用与描边一致的超椭圆几何 `FillContains` 判定，轮廓外返回 `HTTRANSPARENT`，不遮挡下层桌面。 |
| 毛玻璃 | 每个可见卡片或展开面板下方的遮罩按相同的超椭圆裁剪，使用 Windows 合成器的 `CreateBackdropBrush` 和 Direct2D 高斯模糊。调整半径时复用画刷，保留清晰的图标与文字。外观预览独立于成员刷新，连续调整合并写盘。 |
| 布局 | `LayoutSnapper` 为无副作用的纯函数（物理像素）：收起态先保证严格不相交再做贴边吸附；展开态根据成员数量计算列数与尺寸，优先落在整行卡片上方或下方的空位，避开相邻堆叠与工作区边缘；空间不足时选最近空位并启用滚动。 |
| 动画 | `StackMotion` 用同一条曲线计算展开与反向收起；优先通过 `FoldMotion.dll`（D3D11 + DirectComposition）在独立合成层渲染图标飞行，未加载时回退 WPF 逐帧动画。 |
| 文件安全 | 同卷移动直接重命名；跨卷先复制再删除，删除失败会回滚已复制文件；还原遇同名自动追加序号，不覆盖；删除堆叠前先还原，全部成功才清理 store。 |
| 单实例 | 命名互斥量保证唯一主实例；后续实例不读写任何配置，仅通过命名事件通知主实例打开设置或新建堆叠。 |

## 已知限制

- 仅支持 Windows 10 1809 及以上 x64 系统，界面仅提供简体中文。
- 堆叠是桌面图标层之上的浮层，**不接管、不隐藏**原生桌面图标；卡片可被普通应用窗口正常遮挡。
- Windows 11 x64 优先使用实时模糊。Windows 10、高对比度模式或原生合成器不可用时使用静态壁纸模拟，无法读取壁纸时显示半透明底色。
- 公共桌面（`C:\Users\Public\Desktop`）与桌面子文件夹中的项目按引用（`ref`）处理，不移动实体文件。
- 暂不支持自动分类规则、堆叠内拖拽排序、堆叠间移动成员、云同步与静默安装更新。
- 桌面右键菜单通过 `HKCU` 静态动词注册，在 Windows 11 中位于经典菜单 /「显示更多选项」内。

## 参与贡献

欢迎提交 Issue 与 Pull Request：

1. 先搜索是否已有相同 Issue，避免重复。
2. 从主分支创建功能分支，保持每次改动聚焦。
3. 涉及核心逻辑的改动请补充或更新 `FoldDesktop.Tests` 中的单元测试，并确认 `dotnet test` 通过。
4. 提交 PR 时说明改动动机、实现方式与验证步骤；涉及界面行为的改动请附上手动验证说明。

代码风格与现有文件保持一致；新增 P/Invoke 请集中放在 `Core/NativeMethods.cs`，新增纯逻辑优先写成可单测的静态方法。

## 致谢

- 交互形态参考了 macOS 桌面堆叠与 MacDesk 的扇形图标堆设计。

## 许可证

本仓库当前未包含 `LICENSE` 许可证文件，默认保留所有权利。若计划以开源许可证发布，请先补充 `LICENSE` 并在本节说明。

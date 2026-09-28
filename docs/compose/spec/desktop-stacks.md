---
feature: desktop-stacks
status: in-progress
updated: 2026-09-28
branch: feature/desktop-stacks
commits: # in progress
---

# FoldDesktop 桌面堆叠整理

## Report

（交付时填写）

## [S1] Problem

Windows 桌面图标只能平铺，无法按用途分类收纳。MacDesk 的自动分组堆叠（按类型/日期/大小）不能让用户自定义分类。用户需要：手动创建多个堆叠对桌面图标分类；点击堆叠原地展开、完整展示成员；堆叠是带高斯模糊+描边的可挪动浮层框（模糊度、描边宽度可在设置中调整）；通过设置窗口管理堆叠数量与堆内应用；右键即可新建堆叠；图标可直接拖入堆叠，也可在设置里添加应用。

已确认的决策（Grill 记录）：

- 架构：桌面浮层堆叠窗口（不接管原生桌面图标层，每个堆叠是独立浮层窗口）。
- 技术栈：WPF / .NET 8（`net8.0-windows`，本机已装 SDK 8.0.421）。
- 展开形态：框内展开——模糊描边框常驻可见，点击后框体放大、成员在框内网格展开。
- 右键入口：右键已有堆叠 + 托盘图标菜单提供「新建堆叠」，不拦截系统桌面右键菜单。
- 拖入语义：桌面文件拖入 = 移入受管收纳目录（图标从桌面消失），可按原路径还原；非桌面文件拖入 = 仅登记引用。
- 应用来源：设置里「开始菜单/桌面扫描列表（带搜索）+ 浏览文件」双入口。

## [S2] Design

### 总体架构

- 单进程 WPF 应用 `FoldDesktop`（`net8.0-windows`、`UseWPF`、`app.manifest` 声明 PerMonitorV2 DPI）。
- **每堆叠 = 一个独立无边框分层窗口**（`WindowStyle=None`、`AllowsTransparency=true`），窗口即堆叠框本体；不设全屏覆盖窗口，框外区域天然不拦截鼠标。
- 命名互斥量单实例；第二实例启动即退出。
- 托盘图标常驻（Windows Forms `NotifyIcon`），托盘菜单：`新建堆叠` / `设置` / `退出`。
- 界面语言：简体中文。

### 窗口层级（桌面定位）

- 启动与显示时用经典 WorkerW 技法：`FindWindow("Progman")` → `SendMessage(0x052C)` 创建承载 `SHELLDLL_DefView` 的 WorkerW，再 `SetWindowPos(stackHwnd, workerW, …)` 将每个堆叠窗口插到**桌面图标层之上、普通应用窗口之下**（Rainmeter 同款层级）。
- 圆角矩形外的透明像素：`WM_NCHITTEST` 返回 `HTTRANSPARENT`，保证不吞边缘点击。
- 堆叠窗口可被正常窗口覆盖（桌面上的窗口语义，预期行为）。

### 数据模型与持久化（`%LOCALAPPDATA%\FoldDesktop\`）

- `settings.json`：`blurRadius`（0–64 px，默认 20）、`borderWidth`（0–6 px，默认 1.5）、`autostart`（bool）。
- `stacks.json`：`[{ id, name, x, y, monitor, members[] }]`，`x/y` 为虚拟屏绝对坐标，`monitor` 为设备名（如 `\\.\DISPLAY1`）。
- 成员 `member = { kind: "moved" | "ref", path, originalPath? }`：
  - `moved`：文件实体已被移入 `store\<stackId>\`，`path` 指向 store 内当前位置，`originalPath` 为还原目标。
  - `ref`：仅登记启动路径（`.lnk`/`.exe`），原文件不动。
- `store\<stackId>\`：收纳的物理文件；同名冲突时追加 ` (2)`、` (3)` 序号。
- 配置读写集中在 `ConfigStore` 静态类；写入为「写临时文件 + 替换」防半截文件。

### 堆叠窗口视觉

- **收起态**：圆角矩形（半径 14px）。背景 = 对窗口背后屏幕区域截屏 + 高斯模糊（半径 = `settings.blurRadius`）+ 半透明黑叠加（`#40000000`）；描边 = `borderWidth` 宽、颜色固定 `#99FFFFFF`。内容为 MacDesk 式三层扇形真图标（前/中/后尺寸 60/53/46 相对缩放，后两层向右上偏移），下方标签两行：堆叠名 + `N 项`。空堆叠显示 `+` 占位与「拖入图标或右键管理」提示。
- **展开态**：框体平滑放大（200ms ease-out）到包住成员网格（每行最多 4 列，图标 48px + 单行截断名），成员在框内网格完整展示；左上/右上提供收起 chevron，再次单击框体空白处也收起。背景模糊随尺寸更新：动画结束时重新截屏模糊，动画中复用拉伸快照。
- 图标提取：`SHGetFileInfoW` → `HICON` → `BitmapSource`，按路径缓存。

### 交互契约

- **单击 vs 拖动**：按下后移动 ≤ 4px 松开 = 单击（切换展开/收起）；超过 = 拖动框体移动窗口。展开态在成员图标上的按下不触发框体拖动。
- **双击成员** = `Process.Start(path, UseShellExecute=true)` 启动。
- **右键堆叠窗口**菜单：`新建堆叠` / `重命名…` / `展开|收起` / `删除堆叠…`。
- **右键托盘**菜单：`新建堆叠` / `设置…` / `退出`。
- **右键成员**（展开态）菜单：`打开` / `移出堆叠`（`moved`→按 `originalPath` 还原；`ref`→仅移除登记）/ `打开文件所在位置`。
- **拖入**：堆叠窗口 `AllowDrop`，接受 `CF_HDROP`。逐个文件：位于当前用户桌面目录 → `moved` 语义（移入 store，桌面图标随之消失）；否则 → `ref` 语义。已存在的路径去重跳过。移动失败先回退「复制+删除」，仍失败则弹错误框且不登记。
- **移动持久化**：拖动结束写 `stacks.json`；启动时恢复，`monitor` 缺失则 clamp 进主屏工作区。
- **设置窗口**（独立 WPF 窗口，关闭=隐藏不退出）：
  - `堆叠管理`：堆叠列表（新建/重命名/删除；删除前确认并还原全部 `moved` 成员）；选中堆叠的成员列表（移出选中）；`添加应用` = 扫描列表（用户/公共开始菜单 + 桌面的 `.lnk`，带搜索框，勾选/双击加入）+ `浏览…`（选 `.lnk`/`.exe`）。桌面目录内被选中的文件按 `moved` 语义处理，其余按 `ref`。
  - `外观`：模糊度滑块（0–64）、描边宽度滑块（0–6），变更即时应用到所有堆叠窗口。
  - `通用`：开机自启（`HKCU\…\CurrentVersion\Run`）；`还原所有已收纳的桌面文件` 按钮。
- 配置变更经 `ConfigStore` 事件广播，堆叠窗口实时刷新。

### 错误与边界

- 还原时原路径被占用/已存在同名文件：目标改名 `名称 (副本).ext` 或序号后缀，不覆盖。
- 跨盘移动：`File.Move` 抛 `IOException` 时回退 `File.Copy` + `File.Delete`。
- 缺失监视器、被拔显示器：窗口位置 clamp 到主屏工作区。
- store 内文件被外部删除：成员启动失败时弹提示并允许移除该成员（`ref` 语义容错）。

### 测试边界

- 单元测试（xunit）覆盖纯逻辑：`ConfigStore` 读写 round-trip、`moved`/`ref` 移动与还原（临时目录内真实文件）、同名冲突后缀、跨盘回退路径用注入的 FS 抽象或直接对临时目录验证。
- 窗口层级、拖放、动画等 UI 行为以手动验证清单确认（无法无头自动化），验证记录写入 Report。

## [S3] Out of Scope

- 拦截/劫持系统桌面右键菜单；接管原生桌面图标层；隐藏系统图标开关。
- 英文等多语言（v1 仅简体中文）。
- 堆叠内成员拖拽排序、堆叠间拖拽移动成员。
- 自动分类规则、按类型/日期自动分组（MacDesk 式 Use Stacks）。
- Wallpaper Engine、多显示器独立配置面板、云同步、自动更新、安装器打包（v1 以 `dotnet publish` 便携运行交付）。

## Tasks

- [ ] T1: WPF 脚手架 + 单实例 + 托盘菜单 + PerMonitorV2 manifest — acceptance: `dotnet build` 通过；运行出现托盘图标，菜单含「新建堆叠/设置/退出」；二次启动直接退出 (covers: S2 总体架构)
- [ ] T2: 配置持久化 ConfigStore（settings/stacks/store manifest 读写）+ xunit 单测 — acceptance: round-trip 与原子写单测通过；`dotnet test` 绿 (covers: S2 数据模型; depends: T1)
- [ ] T3: 堆叠窗口收起态渲染（模糊描边框、扇形图标、标签、拖动移动、位置持久化） — acceptance: 新建堆叠出现符合规格的框；拖动后重启位置恢复 (covers: S2 堆叠窗口视觉/交互; depends: T2)
- [ ] T4: 桌面层级挂载与 DPI — acceptance: 堆叠窗口位于壁纸之上、普通窗口之下，透明边缘不拦截点击 (covers: S2 窗口层级; depends: T3)
- [ ] T5: 展开/收起动画与双击启动 — acceptance: 单击展开、框内网格完整展示、双击成员启动、再点收起，动画流畅 (covers: S2 展开态; depends: T4)
- [ ] T6: 右键菜单（堆叠/托盘）+ 重命名/删除（删除还原 moved 成员） — acceptance: 菜单各项可用；删除后成员文件回原路径 (covers: S2 交互契约; depends: T5)
- [ ] T7: OLE 拖入 + moved/ref 语义 + 还原 — acceptance: 桌面图标拖入后从桌面消失并入堆、移出回原路径；非桌面文件拖入仅引用；相关单测通过 (covers: S2 拖入/错误与边界; depends: T6)
- [ ] T8: 设置窗口（堆叠管理/添加应用扫描+浏览/外观滑块/通用） — acceptance: 各页操作立即生效并反映到堆叠窗口 (covers: S2 设置窗口; depends: T7)
- [ ] T9: 边界打磨：跨盘回退、缺失显示器 clamp、空堆叠视觉、占用冲突提示 — acceptance: 各边界行为符合 S2 错误与边界 (covers: S2 错误与边界; depends: T8)

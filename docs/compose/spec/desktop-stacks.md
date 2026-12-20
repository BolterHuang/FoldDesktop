---
feature: desktop-stacks
status: in-progress
updated: 2026-09-28
branch: feature/desktop-stacks
commits: 64242af..d194ed2 # 修订交付前为上一区间；修订完成后更新
---

# FoldDesktop 桌面堆叠整理

## Report

**What was built** — FoldDesktop：WPF/.NET 8 桌面堆叠整理软件。每个堆叠是一个独立的无边框分层窗口（毛玻璃高斯模糊 + 白色描边圆角框，模糊度/描边宽度可在设置中 0–64 / 0–6 实时调节），通过 `SetWindowPos` 插到桌面图标层之上、普通窗口之下，并以 `WS_EX_NOACTIVATE` 保证点击不抬窗、圆角外 `HTTRANSPARENT` 穿透。收起态是 MacDesk 式三层扇形真图标 + 名称/数量标签；单击（≤4px 判定，超过即拖动移动并持久化物理坐标）在 200ms ease-out 内框内网格展开，双击成员启动，chevron/空白处收起。桌面图标拖入按 moved 语义移入 `%LOCALAPPDATA%\FoldDesktop\store\<stackId>\`（同名加序号、跨卷回退复制+删除、全 moved 才回 MOVE+Performed DropEffect），设置扫描/浏览加入按 ref 或 moved 语义；移出/删除堆叠/「还原所有」按原路径还原，还原失败绝不删 store 并向用户展示留存路径。托盘（新建/设置/退出）与堆叠右键菜单提供全部管理入口；设置窗口三页（堆叠管理、外观滑块、开机自启/全量还原）。单实例互斥，次实例退出不写任何配置；数据目录可用 `FOLDDESKTOP_DATA` 环境变量覆盖。

**Verification** — `dotnet build -v minimal` → 0 错误 0 警告；`dotnet test FoldDesktop.Tests\...` → 15/15 PASS（配置 round-trip、收纳/还原/同名冲突/还原失败保留 store、删除堆叠还原、扫描去重等）；运行冒烟（临时数据目录）→ 首启默认堆叠与位置持久 PASS、单实例次进程退出且不覆盖配置 PASS；`EnumWindows` z 序实测 → 堆叠窗口位于 Progman/图标层之上、普通窗口之下 PASS；窗口物理坐标与 stacks.json 一致 PASS；设置 JSON camelCase 符合 spec PASS。两轮独立子代理审查：首轮 1 critical + 2 major + 若干 minor，修复后复审 5/5 PASS，结论"收敛，可交付"。**未自动化项（需人工点一遍）**：展开动画观感、真实拖放、托盘/右键菜单点击、设置窗各操作、圆角边缘穿透的体感确认。

**Journey log** —
1. 本机 shell 缺 `ProgramFiles` 环境变量导致 NuGet 报 `path1 null`：每条 dotnet 命令前置导出即可；`git worktree add` 被沙箱拒绝（共享 ref store 保护），改为在主检出建 `feature/desktop-stacks` 分支（spec 的 worktree 默认路径因此被环境覆盖）。
2. WPF+WinForms 同开（UseWPF+UseWindowsForms）的隐式 usings 引入两套同名类型且缺 System.IO：用 `Core/GlobalUsings.cs` 全局别名统一到 WPF 版本；主项目默认 glob 会吃进嵌套的 FoldDesktop.Tests，需 `Compile Remove`。
3. 冒烟抓到三个编译期看不出的 bug：次实例 OnExit 覆盖 stacks.json 且 ReleaseMutex 抛异常（改 `_primaryInstance` 门闩）；WPF `Show()` 用内部 Left/Top 覆盖 Show 前的 SetWindowPos（改为 Show 后物理像素定位）；收起 chevron 按钮从未绑定事件。
4. 独立审查的价值：critical（删除堆叠在还原失败时仍递归删 store → 用户文件永久丢失）与两个 major（点击激活把堆叠抬到普通窗口之上；截屏把自己截进去→背景逐层变黑的反馈回路）都是我自查漏掉的，修复分别为"失败不删目录+UI 告知路径""WS_EX_NOACTIVATE""隐藏自身+DwmFlush 再截屏"。
5. 层级/位置的无头验证方法：`EnumWindows` 按 z 序枚举对照 Progman 与本进程窗口、`GetWindowRect` 物理坐标对照 stacks.json（注意 PowerShell 进程 DPI 虚拟化会把坐标除以缩放，需按 1.5 换算对照）。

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
- **每堆叠 = 一个独立无边框分层窗口**（`WindowStyle=None`、`AllowsTransparency=true`），窗口即堆叠框本体；不设全屏覆盖窗口，框外区域天然不拦截鼠标。窗口带 `WS_EX_NOACTIVATE`：点击/右键/拖放都不会激活窗口，从而不会被系统抬到普通窗口之上。
- 命名互斥量单实例；第二实例不写任何配置，改为通过命名事件把请求转发给主实例后退出（`FoldDesktop.IPC.OpenSettings` / `FoldDesktop.IPC.NewStack`）。
- **启动行为**：无参数启动 → 展示堆叠并**打开设置窗口**；`--silent`（开机自启写入的参数）→ 仅驻留托盘与堆叠；`--new-stack` → 新建一个堆叠。
- 托盘图标常驻（Windows Forms `NotifyIcon`），托盘菜单：`新建堆叠` / `设置` / `退出`；退出用 WPF `Application.Shutdown`。
- **应用图标**：`Assets/app.ico`（用户提供 JPG 去四角白底转多尺寸）用作 exe 图标（`ApplicationIcon`）与托盘图标；`Assets/app256.png` 显示在设置窗标题栏。
- 界面语言：简体中文。

### 桌面右键菜单（静态动词）

- 通过 **HKCU 注册表静态动词**在桌面/文件夹空白处右键菜单注册两项（无需管理员、不写 HKCR 全局）：
  - `Directory\Background\shell\FoldDesktopNewStack` → 「新建堆叠」，命令 `"exe" --new-stack`，带图标。
  - `Directory\Background\shell\FoldDesktopSettings` → 「FoldDesktop 设置」，命令 `"exe"`。
- **不安装 COM shell 扩展**（避免 explorer 崩溃面与子菜单复杂度；Win11 现代菜单的子菜单形态超出静态动词能力，入口出现在经典菜单/「显示更多选项」）。
- 注册为**默认开启**（首启自动注册）；设置 → 通用 提供「桌面右键菜单」开关，关闭即删除两个键。

### 窗口层级（桌面定位）

- 查找承载 `SHELLDLL_DefView` 的现有 Progman 或 WorkerW，将堆及展开面板放在桌面图标层之上、普通应用窗口之下。显示或还原时阻止窗口抢到前台，层级变化及定时检查时只调整偏离桌面层的窗口。
- 将桌面图标宿主设为堆和面板的 Win32 所有者。按 Win+D 或点击“显示桌面”时，系统同步移动这些窗口。宿主更换后恢复所属关系，多个窗口需要纠正层级时合并提交，保持收起的面板隐藏。
- 圆角矩形外的透明像素：`WM_NCHITTEST` 返回 `HTTRANSPARENT`，保证不吞边缘点击。
- 堆叠窗口可被正常窗口覆盖（桌面上的窗口语义，预期行为）。

### 数据模型与持久化（`%LOCALAPPDATA%\FoldDesktop\`）

- `settings.json`：`blurRadius`（0–64 px，默认 20）、`borderWidth`（0–6 px，默认 1.5）、`autostart`（bool）。
- `stacks.json`：`[{ id, name, x, y, monitor, members[], blurRadius?, borderWidth?, borderColor? }]`，`x/y` 为物理像素（虚拟屏绝对坐标），`monitor` 为设备名（如 `\\.\DISPLAY1`）。三个外观字段为**单堆独立覆盖**，`null` = 跟随全局。
- 成员 `member = { kind: "moved" | "ref", path, originalPath? }`：
  - `moved`：文件实体已被移入 `store\<stackId>\`，`path` 指向 store 内当前位置，`originalPath` 为还原目标。
  - `ref`：仅登记启动路径（`.lnk`/`.exe`），原文件不动。
- `store\<stackId>\`：收纳的物理文件；同名冲突时追加 ` (2)`、` (3)` 序号。
- 配置读写集中在 `ConfigStore` 静态类；写入为「写临时文件 + 替换」防半截文件。

### 堆叠窗口视觉

- **圆角（iPhone 式）**：框体轮廓不再是圆形 CornerRadius，而是**超椭圆 squircle**（n=5，直边+连续曲率转角），半径 `r = clamp(min(w,h) × 0.22, 14, 48)`（收起态 ≈26px，接近 iOS 图标 22.37% 比例）。内容裁剪与描边共用同一 Path 几何，尺寸变化（展开/收起）时重建；`WM_NCHITTEST` 的圆角外穿透判定改用同一几何的 `FillContains`。
- **收起态（约 84×96 DIP，贴近桌面图标格子大小）**：背景 = 对窗口背后屏幕区域截屏 + 高斯模糊（半径 = 该堆 `blurRadius ?? settings.blurRadius`）+ 半透明黑叠加（`#40000000`）；描边 = 该堆 `borderWidth ?? settings.borderWidth` 宽、颜色 = 该堆 `borderColor ?? #99FFFFFF`。内容为 MacDesk 式三层扇形真图标（前/中/后 44/39/33，后两层向右上偏移），下方标签：堆叠名 + 数量（空堆叠时数量行显示「拖入图标」占位，与名称同行区不重叠）；空堆叠显示 `+`。
- **展开态**：框体平滑放大（200ms ease-out）到包住成员网格（每行最多 4 列，图标 48px + 单行截断名），成员在框内网格完整展示；左上/右上提供收起 chevron，再次单击框体空白处也收起。背景模糊随尺寸更新：动画结束时重新截屏模糊，动画中复用拉伸快照。**互斥展开**：同一时刻至多一个堆展开，展开任一堆时其余已展开的堆自动收回。
- **展开态避让其它堆叠**（`LayoutSnapper.PlaceExpanded`）：展开矩形从收起态左上角向右下长大，会盖住右方/下方的堆，因此展开前先算落点——要求展开矩形完整落在当前屏工作区内，且与屏幕上任何其它堆叠**严格不相交**（边贴边留 `origin.H + GapPx` 缝隙）。候选 = 四向整体平移 + 贴住各堆四边的坐标组合（平移量被工作区削掉或一次平移被多个堆挡住时仍能求解）；选点按「展开框中心位移最小」（横移权重 1.6 > 纵移，避免面板被甩到屏幕另一头），同距离时按 上移 > 左移 > 右移 > 下移 的方向偏好。确实放不下（展开比可让空间还大）时退化为重叠面积最小者。参与的堆叠矩形取**当前真实窗口矩形**，不是存档坐标。
- **背景截屏不阻塞 UI**（`BackdropCapture`）：抓屏必须隐藏本窗再截，旧实现整段（隐藏→`DwmFlush`→`Thread.Sleep(16)`→抓屏→PNG 编码→显示）都跑在 UI 线程上，单次阻塞 45~60ms，正好压在展开/收起动画收尾那一帧上，反复展开收回就卡。现在 UI 线程只做 `ShowWindow` 隐藏（实测 p50 0.9ms），等合成、抓屏、编码全部移到后台线程，回到 UI 线程再显示并应用。另外：抓屏按边长 1/3 降采样（背景本就要高斯模糊，肉眼无损），编码用 BMP 而非 PNG（大区域实测 21ms → 8ms）。`CaptureBackdrop` 对同一轮 Dispatcher 内的多次请求做合并，一次展开只截一次屏（旧实现会连截两次）。
- **补拍定时器随窗口关闭停止**：冷启动的 1.5s/4s/8s 补拍定时器原先只在自己 Tick 时 Stop，窗口中途关闭会留下仍在截屏的定时器（既浪费又让实例无法回收）。
- **拖动收纳的「桌面」口径**（`StoreManager.IsOnDesktop`）：只认**当前用户桌面**根目录下的项——拖进来必须真的搬走（`moved`），桌面图标随之消失。**公用桌面刻意排除**：`C:\Users\Public\Desktop` 在资源管理器里与用户桌面合并显示，看起来也是桌面图标，但其 ACL 只给普通用户 `Delete / DeleteSubdirectoriesAndFiles`，**没有 `CreateFiles`**；而搬走一个文件在 Win32 上要么是同目录改名、要么是跨卷复制+删除，两者都需要目标目录的写权限，所以普通权限下根本搬不动公用桌面的图标。把它算作桌面只会让每次拖放都以 `UnauthorizedAccessException` 失败并弹错误框，因此这类项按**引用成员**处理（文件留在原地）。桌面子文件夹内的项同理不算桌面图标。`MoveSafe` 在「复制成功但删除失败」时必须删掉已复制的那份再抛错，避免留下两份（「桌面和堆里都有」的一种成因）。
- 图标提取：`SHGetFileInfoW` → `HICON` → `BitmapSource`，按路径缓存。
### 交互契约

- **单击 vs 拖动**：按下后移动 ≤ 4px 松开 = 单击（切换展开/收起）；超过 = 拖动框体移动窗口。展开态在成员图标上的按下不触发框体拖动。
- **展开态点桌面空白处收起**：有堆展开时装 `WH_MOUSE_LL` 钩子（全部收起即卸载）。左/右键落下时取点下根窗口：本进程窗口（堆叠/设置/菜单/弹窗）与堆叠之上的普通应用窗口不算桌面；`Progman`/`WorkerW` 或 z 序在堆叠之下的窗口（壁纸层）视为桌面空白处 → 收起当前展开的堆。
- **双击成员** = `Process.Start(path, UseShellExecute=true)` 启动；单击成员不动作。设置「打开应用后自动收起」开启时，启动成功后本堆自动收起。
- **右键堆叠窗口**菜单：`新建堆叠…`（弹命名框，可自定义堆名） / `重命名…` / `展开|收起` / `删除堆叠…`。
- **左键单击托盘图标**打开设置。已有设置窗口时将其还原并激活。
- **右键托盘**菜单：`新建堆叠` / `设置…` / `退出`。
- **右键成员**（展开态）菜单：`打开` / `移出堆叠`（`moved`→按 `originalPath` 还原；`ref`→仅移除登记）/ `打开文件所在位置`。
- **拖入**：堆叠窗口 `AllowDrop`，接受 `CF_HDROP`。逐个文件：位于当前用户桌面目录 → `moved` 语义（移入 store，桌面图标随之消失）；否则 → `ref` 语义。已存在的路径去重跳过。移动失败先回退「复制+删除」，仍失败则弹错误框且不登记。
- **移动持久化**：拖动结束写 `stacks.json`（物理坐标 + 归属 monitor）；`monitor` 为空（新建/导入）则放主屏中心，其余按存档恢复并以物理像素 clamp 进最近显示器工作区。
- **设置窗口**（独立 WPF 窗口，关闭 = 关闭；再次启动 exe 重新打开；自绘 chrome）：
  - **视觉（现代化设计）**：`WindowStyle=None` + `AllowsTransparency`，squircle 圆角窗框；**纯色深色背景 `#1B1B21`（不透明，保证可读性，不做背景模糊）**；配色：面板卡片 `#26262F`、侧栏 `#131318`、正文 `#F5F5F7`、次要 `#9E9EA3`、强调 `#0A84FF`；左侧 220px 侧边导航（Segoe MDL2 图标 + 文字，选中态高亮指示），右侧内容区卡片化；标题栏自绘（可拖动 + 最小化/关闭）；控件（按钮/列表/滑块/复选框/输入框）出模板配深色与强调色。
  - `堆叠管理`：堆叠列表（新建/重命名/删除；删除前确认并还原全部 `moved` 成员，还原失败不删 store 并提示留存路径）；选中堆叠的成员列表（移出选中）；`添加应用` = 扫描列表（用户/公共开始菜单 + 桌面的 `.lnk/.exe`，带搜索框，**选中后双击或点「加入选中堆叠」**）+ `浏览…`（选 `.lnk`/`.exe`）。桌面目录内被选中的文件按 `moved` 语义处理，其余按 `ref`。
  - `外观`：①全局默认——模糊度滑块（0–64）、描边宽度滑块（0–6），即时生效；②`单个堆叠的外观`——针对左侧选中的堆叠：「跟随全局默认」勾选（清除覆盖）/ 取消（复制全局值为起点独立编辑）、独立模糊/描边滑块与 8 色描边颜色圆点，写入 `StackModel` 覆盖字段并实时广播。
  - `通用`：**开机自启**（`HKCU\…\CurrentVersion\Run`，值带 `--silent`，登录不弹设置窗）；**桌面右键菜单**开关；**打开应用后自动收起**开关（`settings.autoCollapseOnOpen`，默认关）；`还原所有已收纳的桌面文件` 按钮。
- 配置变更经 `ConfigStore` 事件广播，堆叠窗口实时刷新。

### 错误与边界

- 还原时原路径被占用/已存在同名文件：目标改名 `名称 (副本).ext` 或序号后缀，不覆盖。
- 跨盘移动：`File.Move` 抛 `IOException` 时回退 `File.Copy` + `File.Delete`。
- 缺失监视器、被拔显示器：窗口位置 clamp 到主屏工作区。
- store 内文件被外部删除：成员启动失败时弹提示并允许移除该成员（`ref` 语义容错）。

### 测试边界

- 单元测试（xunit）覆盖纯逻辑：`ConfigStore` 读写 round-trip、`moved` 移动/还原/还原失败保留 store（临时目录内真实文件）、同名冲突序号后缀、删除堆叠还原、扫描去重。跨盘回退（`MoveSafe` 的 Copy+Delete 分支）无跨卷环境可测，以代码审查覆盖。
- 窗口层级、拖放、动画等 UI 行为以手动验证清单确认（无法无头自动化），验证记录写入 Report。

## [S3] Out of Scope

- 拦截/劫持系统桌面右键菜单；接管原生桌面图标层；隐藏系统图标开关。
- 英文等多语言（v1 仅简体中文）。
- 堆叠内成员拖拽排序、堆叠间拖拽移动成员。
- 自动分类规则、按类型/日期自动分组（MacDesk 式 Use Stacks）。
- Wallpaper Engine、多显示器独立配置面板、云同步、自动更新、安装器打包（v1 以 `dotnet publish` 便携运行交付）。

## Tasks

- [x] T1: WPF 脚手架 + 单实例 + 托盘菜单 + PerMonitorV2 manifest — acceptance: `dotnet build` 通过；运行出现托盘图标，菜单含「新建堆叠/设置/退出」；二次启动直接退出 (covers: S2 总体架构)
- [x] T2: 配置持久化 ConfigStore（settings/stacks/store manifest 读写）+ xunit 单测 — acceptance: round-trip 与原子写单测通过；`dotnet test` 绿 (covers: S2 数据模型; depends: T1)
- [x] T3: 堆叠窗口收起态渲染（模糊描边框、扇形图标、标签、拖动移动、位置持久化） — acceptance: 新建堆叠出现符合规格的框；拖动后重启位置恢复 (covers: S2 堆叠窗口视觉/交互; depends: T2)
- [x] T4: 桌面层级挂载与 DPI — acceptance: 堆叠窗口位于壁纸之上、普通窗口之下，透明边缘不拦截点击 (covers: S2 窗口层级; depends: T3)
- [x] T5: 展开/收起动画与双击启动 — acceptance: 单击展开、框内网格完整展示、双击成员启动、再点收起，动画流畅 (covers: S2 展开态; depends: T4)
- [x] T6: 右键菜单（堆叠/托盘）+ 重命名/删除（删除还原 moved 成员） — acceptance: 菜单各项可用；删除后成员文件回原路径 (covers: S2 交互契约; depends: T5)
- [x] T7: OLE 拖入 + moved/ref 语义 + 还原 — acceptance: 桌面图标拖入后从桌面消失并入堆、移出回原路径；非桌面文件拖入仅引用；相关单测通过 (covers: S2 拖入/错误与边界; depends: T6)
- [x] T8: 设置窗口（堆叠管理/添加应用扫描+浏览/外观滑块/通用） — acceptance: 各页操作立即生效并反映到堆叠窗口 (covers: S2 设置窗口; depends: T7)
- [x] T9: 边界打磨：跨盘回退、缺失显示器 clamp、空堆叠视觉、占用冲突提示 — acceptance: 各边界行为符合 S2 错误与边界 (covers: S2 错误与边界; depends: T8)

注：T3–T5、T7、T8 中依赖真实 GUI 交互的观感项（动画流畅度、真实拖放手感、菜单点击）已通过代码审查与本机冒烟覆盖实现正确性，体感清单见 Report「未自动化项」。

### 修订 2026-09-28（用户验收反馈）

- [x] T10: 桌面右键菜单静态动词 + 启动参数（默认开设置 / `--silent` / `--new-stack`）+ 单实例命名事件 IPC + 设置页开关 — acceptance: 注册表两键正确写出/删除；再次双击 exe 已在运行时设置窗弹出；autostart 值含 `--silent`；单测/冒烟覆盖参数分发 (covers: S2 桌面右键菜单/启动行为)
- [x] T11: 设置窗口现代化重设计（自绘 chrome + squircle 框 + 纯色深色背景 + 侧边导航 + 控件模板） — acceptance: 打开设置可见深色布局、侧边三页可切换、标题栏可拖动、各页控件风格统一 (covers: S2 设置窗口; depends: T10)
- [x] T12: 堆叠框超椭圆大圆角（n=5，r=clamp(min×0.22,14,48)） — acceptance: 收起/展开轮廓为 iPhone 式 squircle；穿透判定与轮廓一致 (covers: S2 堆叠窗口视觉; depends: T10)

### 修订 2026-09-29（用户验收反馈第二批）

- [x] T13: 堆叠拖动失效修复 — acceptance: 拖动改为手动 SetWindowPos 跟手（不依赖 DragMove，规避 WS_EX_NOACTIVATE 下系统标题栏循环失效），阈值/持久化/回落不变 (covers: S2 交互契约)
- [x] T14: 设置窗去模糊改纯色 — acceptance: 背景 #1B1B21 不透明，可读性达标；居中用物理像素受控验证 4s/12s 稳定 (covers: S2 设置窗口视觉)

### 修订 2026-09-29（用户验收反馈第三批）

- [x] T15: 收起态尺寸缩至桌面图标量级 + 空态文案重叠修复 + 应用图标嵌入 + 单堆独立外观 + 新建命名弹窗 — acceptance: 窗口 84×96 DIP（实测 126×144 物理@150%）；空堆叠仅「名称+拖入图标」两行不重叠；exe/托盘/设置窗标题栏均显示新图标；外观页可对选中堆单独调模糊/描边/颜色并可一键回归全局；四处新建入口均弹命名框 (covers: S2 堆叠窗口视觉/数据模型/交互契约/设置窗口/总体架构)

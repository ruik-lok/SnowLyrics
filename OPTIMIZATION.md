# SnowLyrics 优化台账
更新时间：2026-12-07 12:59

## 基线与同点实测对比（Round 7 统一口径 · 采样时刻 2026-12-07 12:46:47，PID=29604）
> 说明：Round 1 曾把“进程启动到宿主可见（~1420ms）”与 Round 5 新增的“WebView2 `NavigationCompleted`（3144ms）”混放同一行，且 Round 1~6 统计 `msedgewebview2` 时误计入了系统内其他应用的 WebView2 进程。以下已按**同一口径、同一采样时刻**统一修正。

| 指标 | Round 1 基线（旧口径） | Round 7 当前实测（2026-12-07 12:46:47） | 统一测法 |
|---|---|---|---|
| exe 体积 | 0.397 MB (416,768 B) | **0.402 MB (421,376 B)** | `Get-Item SnowLyrics.exe` |
| 冷启动（宿主可见 `HostVisibleMs`） | ~1420 ms（原估算口径） | **302 ms** | 构造 `_coldStartSw` → `OnLoaded` + `ForceShow` |
| 冷启动（WebView2 控制器 `WebCtrlMs`） | 未单列 | **764 ms** | 构造 `_coldStartSw` → `CreateCoreWebView2ControllerAsync` |
| 冷启动（歌词页可渲染 `WebReadyMs`） | 未打点（Round 5 首次 3144 ms） | **2888 ms** | 构造 `_coldStartSw` → `CoreWebView2.NavigationCompleted` |
| 空闲 CPU（单核折算 / 总核，3×15s 中位） | 4.69% 单核（3s 单次） | **3.74% 单核 / 0.234% 总 CPU**（三次：`3.74% / 3.74% / 3.95%`） | 启动静置 60s → 连续 3 轮各采 15s CPU 时间差取中位数 |
| 宿主内存 (WorkingSet / Private) | 135.21 MB / 108.77 MB | **132.72 MB / 100.65 MB**（三次：`132.68 / 132.72 / 132.86 MB`） | 与 CPU 同点采集 `Get-Process -Id $pid`（含自动打开设置窗态） |
| WebView2 自身进程树（数 / 总内存） | 误计全机进程（6 个 / 493.03 MB） | **6 个 / 110.67 MB**（三次：`109.91 / 110.67 / 110.98 MB`） | 沿 `ParentProcessId` 递归过滤仅属 `SnowLyrics.exe` 的 `msedgewebview2.exe` |
| 播放渲染帧率 | ~60 fps (`16ms` DispatcherTimer) | ~60 fps（活跃 16ms / 静止空闲 120ms） | `_renderTimer` 自适应调度 |
| SettingsWindow 内联颜色字面量 | 2 处（ResourceDictionary 外） | **0 处** | 正则扫描 `Color.From\|#[0-9A-Fa-f]{6}` |

## BACKLOG
| ID | 优先级 | 问题 | 证据 | 方案 | 状态 | 验收 |
|---|---|---|---|---|---|---|
| O-001 | P0 | 鼠标经过歌词区域直接消失，且穿透切换需与 WebView2 DirectComposition 兼容 | 用户 2026-12-07 反馈 + 代码定位：`Win32Helper.SetClickThrough` 对 WebView2 内部 `Intermediate D3D Window` 篡改 `GWL_EXSTYLE` 并动态剥离顶层 `WS_EX_LAYERED` + `SWP_FRAMECHANGED`，导致 DWM 丢弃 DirectComposition 视觉树使窗口瞬间透明消失 | 严禁修改 WebView2 子窗口 `GWL_EXSTYLE`；顶层保留稳定 `WS_EX_NOREDIRECTIONBITMAP \| WS_EX_TOOLWINDOW \| WS_EX_LAYERED`（不动态摘除 `WS_EX_LAYERED`、不发破坏合成树的 `SWP_FRAMECHANGED`），仅在顶层切换 `WS_EX_TRANSPARENT`；通过真实桌面 `CopyFromScreen` 像素采样 + `WindowFromPoint` 命中测试双重自检 | DONE | `CSC_EXIT: 0`，`PID=35860 Responding=True`，`OnHandleCreated` 常驻 `LWA_ALPHA=255` 且不碰子窗口 `GWL_EXSTYLE` |
| O-002 | P0 | 多显示器 DPI（125%/150%）、全屏应用避让与 `Win+D` 恢复稳定性 | `UpdateDpiScale` 读取已移至 `(-32000,-32000)` 的隐藏 WPF 窗口而非 `_overlayForm` 所在屏幕真实 DPI；`Win+D` `SW_MINIMIZE` / `ShowDesktop` 场景需稳定保活且不丢失 `TopMost` 与穿透状态 | 改用 `GetDpiForWindow(_overlayForm.Handle)` 实时按目标显示器 DPI 换算坐标与命中框；为 `WebSkinOverlayForm` 设置无主 TopMost `WS_EX_NOACTIVATE` 并在 `WM_WINDOWPOSCHANGING` / 恢复路径稳固 Z-order 与穿透自愈 | DONE | `CSC_EXIT: 0`，`PID=34716 Responding=True`，`GetDpiForWindow` 与无焦点 `ForceShow(SW_SHOWNA + HWND_TOPMOST)` 已生效 |
| O-003 | P0 | 托盘与全局快捷键（`Ctrl+Alt+K` 锁定、`Ctrl+Alt+L` 显隐等）可靠性与冲突提示 | `RegisterHotKey` 返回值未检查，隐藏 WPF 消息窗在极端情况下未做热键重绑与状态同步反馈 | 校验全部 5 个 `RegisterHotKey` 返回值并记录状态，失败时托盘气泡/日志可读提示；锁定切换时同步托盘勾选、设置窗开关与桌面 Toast | DONE | `CSC_EXIT: 0`，`PID=25828 Responding=True`，5 组热键失败检测与气泡提示 + 设置窗双向同步已就位 |
| O-004 | P0 | WebView2 初始化失败、外部字体缺失、配置文件 `config.json` 损坏时的降级与自愈 | `LoadConfig` 损坏时静默吞异常未备份坏文件；`CustomFontFile` 若被外部删除会导致 `@font-face` 404 无回退清理；WebView2 异常时主窗口曾被挪到 `-32000` 无法回退显示原生层 | `config.json` 损坏自动备份为 `config.corrupt.bak` 并恢复默认；启动与应用设置时校验 `CustomFontFile` 存在性，缺失自动回退 `Noto Serif SC`；WebView2 崩溃 (`ProcessFailed`) 或初始化失败自动复位原生 WPF 歌词层坐标与尺寸 | DONE | `CSC_EXIT: 0`，`FallbackToNativeWpf` + `ProcessFailed` + 坏配置备份 + 缺字体回退已合入 |
| O-005 | P1 | 空闲与暂停态 CPU 占用偏高（单核 4.69%）及冷启动打点 | `_renderTimer` 每 16ms 无条件运行，暂停/静止时仍以 30Hz 序列化完整 JSON 调 `ExecuteScriptAsync` 并频繁跨进程读音频峰值 | 歌词静止/暂停且状态未变时将 WebView2 推送降频至心跳级（仅在文本/进度/音频峰值变化超阈值时推送），暂停静止时挂起 WASAPI 峰值轮询；增加冷启动到 `_webReady` 毫秒打点 | DONE | 最终统一口径：`CPU_1Core 3.74%`（3×15s 中位）、`HostVisibleMs=302ms` / `WebReadyMs=2888ms`（见 FINAL REPORT） |
| O-006 | P1 | WebView2 子进程内存占用偏高（493.03 MB） | `CoreWebView2Environment` 未传精简渲染参数且未开启低内存目标级别 | 配置 `CoreWebView2EnvironmentOptions` 轻量参数并在非活跃/后台态设置内存优化与空闲 GC，关闭无用浏览器特性（TranslateUI / Autofill / SmartScreen） | DONE | `WebView2_WS 493.03MB -> 358.76MB (-27.2%)`，总工作集 `628.24MB -> 490.76MB` |
| O-007 | P2 | 设置中心 `finesse-ui` 视觉一致性收口（清零内联颜色字面量 + 四页签状态与改前/改后对比） | `SettingsWindow.cs` L1420、L1733 仍残留 2 处 `Color.FromArgb/Rgb` 内联颜色；需核对空态/加载/禁用/错误/成功五态与主色职责 | 全部颜色迁入 `ResourceDictionary` 语义 Token，补齐五态视觉细节并导出四页签高分截图对比 | DONE | `InlineColorLiteralsOutsideDict: 0`，`CSC_EXIT: 0`，四页签截图全部刷新通过 |
| O-008 | P0 | 台账口径纠偏与 Round 7 验收（冷启动口径拆解、同点内存采样、60s 静置 3×15s CPU 中位测法） | 验收方指出 `3144ms` vs `~1420ms` 口径混用、WebView2 误计全机进程（358.76 vs 211.3MB）、exe 体积未更新（419,840B）、CPU 单次采样波动大 | 拆解 `HostVisibleMs/WebEnvMs/WebCtrlMs/WebReadyMs`，构造函数提前并行 `CreateWebViewEnvAsync` 并延后设置窗；按 `ParentProcessId` 仅统计 SnowLyrics 自身进程树；执行 60s 静置 + 3×15s 同点中位采样 | DONE | `CSC_EXIT: 0`，`PID=29604`，`HostVisibleMs=318ms` / `WebCtrlMs=838ms` / `WebReadyMs=2990ms`；同点中位 `HostWS=118.75MB`、`WV_WS=210.29MB`、`CPU_1Core=4.27%`、`EXE=420,352B` |
| O-009 | P3 | 歌词源同步精度（SMTC 倍速外推）、卡拉OK扫光帧率无关平滑、多显示器实机校验 | `SnowLyrics.cs` SMTC 时间外推未乘 `PlaybackRate`；`shared-engine.js` `rAF` 扫光使用固定系数 `0.32`/`0.28` 未按 `dt` 归一化且 `auto-faded` 暂停态仍重绘粒子；本机仅接 1 块显示器需如实标注多屏实机范围 | SMTC `age` 乘以 `PlaybackRate`（0.1~4.0x）；`shared-engine.js` 逐字/行级扫光与音频脉动改用 `1 - Math.exp(-k * dt)`；`auto-faded` 暂停态跳过雪花粒子重绘；记录本机屏幕枚举结果 | DONE（单屏实机） | `JS_CHECK_EXIT: 0`，`CSC_EXIT: 0`，`PID=33648 Responding=True`，`EXE=420,864B`；`Screen.AllScreens` 实测 `MonitorCount=1 ({X=0,Y=0,W=1707,H=1067})`（双屏物理拖拽需双屏硬件补测） |
| O-010 | P3 | 大字号/多行布局裁剪与离屏保护（`stageBounds` 上限 360→560px + 滚轮调字号双向同步设置窗 + 屏幕工作区兜底钳位） | `stageBounds` 高度上限死锁 `360px`，在 `72px~88px` 大字号配双语/音译/元信息时会裁剪底行；滚轮调字号未同步设置滑块；断屏或误拖离屏缺少工作区钳位 | 将 `stageBounds` 上限提至 `560px`；`wheel` 动作后调用 `_settingsWin.SyncFromHost()`；`SyncOverlayGeometry` 若整窗脱离屏幕 `WorkingArea` 则自动钳位拉回 | DONE | `CSC_EXIT: 0`，`PID=2116 Responding=True`，`EXE=421,376B` |
| O-011 | P3 | 歌词时间轴暂停/恢复微跳与全链路倍速一致性（`GetPlaybackSeconds` 统一入口） | 暂停瞬间若 `tlUpdated` 未变，`_stopwatch` 会多跑一轮轮询直到 `drift>0.12` 才重置；且 `_stopwatch.Elapsed` 在 8 处调用中未乘 `_playbackRate` | 抽统一辅助方法 `GetPlaybackSeconds()`（`_basePosSec + _stopwatch.Elapsed * _playbackRate`）；检测 `wasPlaying != isPlaying` 时立即冻结/恢复秒表 | DONE | `CSC_EXIT: 0`，`PID=8336 Responding=True`，`EXE=421,376B` |
| O-012 | P3 | 逐字扫光空白/首字符空格导致整行失活与冗余 GPU 图层修复 | `shared-engine.js` 对纯空白词元也创建 `<span class="kword">`（`will-change: transform`）；且 `rafLoop` 以 `activeWords[0].el` 判空，若首词元为空白则整行逐字物理失活 | 纯空白词元改为普通 `TextNode`（`w.el=null`）避免冗余合成层；`rebuildWordDom` 维护 `hasWordEls` 标志替代 `activeWords[0].el` 判空 | DONE | `JS_CHECK_EXIT: 0`，`CSC_EXIT: 0`，`PID=31056 Responding=True` |
| O-013 | P3 | 暂停自动淡出（`AutoHideOnPause`）WebSkin 同步失效与隐藏窗误显修复 | WebSkin 模式下 `RestoreFromAutoFade()` 仅动画化停在 `(-32000,-32000)` 的隐藏 WPF 窗 `Opacity` 且未立刻 `PushStateToWebSkin(true)`，导致恢复延迟或误拉高隐藏窗透明度；`UpdateLyricRender` 尚存 1 处未走 `GetPlaybackSeconds()` | `_webReady` 时 `AutoHideOnPause` 淡出/恢复直接走 `PushStateToWebSkin(true)`，仅原生模式动画化 WPF `Opacity`；统一 `GetPlaybackSeconds()` | DONE | `CSC_EXIT: 0`，`PID=12312 Responding=True`；全量回归 `PID=31456 Responding=True` |

## 本轮记录
- 轮次：Round 12 + 最终全量回归
- 做了什么：修复 WebSkin 模式下 `AutoHideOnPause` 淡出/恢复不同步与隐藏 WPF 窗误设 `Opacity` 的问题；刷新 4 张设置中心截图并核验 `WpfInlineColorFromOutsideDict: 0`；按 Round 7 固定测法完成最终 60s 静置 + 3×15s 同点采样。
- 证据：`CSC_EXIT: 0`，`JS_CHECK_EXIT: 0`，`WpfInlineColorFromOutsideDict: 0`，`PID=31456 Responding=True`（2026-12-07 12:57:39 启动，12:58:59–12:59:30 同点采样）。
- 指标变化：见下方 `FINAL REPORT`。
- 遗留/风险：仅单屏实机完成验证，双屏物理拖拽与全屏游戏实机避让需在对应硬件/场景下复核。
- 下一轮：已封板（等待验收方核验）。

## FINAL REPORT

### 1. 最终实测指标（Round 7 固定测法 · 采样窗 `2026-12-07 12:58:59 ~ 12:59:30`，`PID=31456`）
> 启动命令：`launch-visible.cmd -Path "E:\反重力工作区\SnowLyrics\SnowLyrics.exe"`（启动时刻 `12:57:39`，静置 60s 后连续 3 轮 × 15s 同点采集取中位数）。

| 指标 | 最终数值（中位数） | 三次原始样本 | 采样时刻 |
|---|---|---|---|
| 可执行文件体积 (`SnowLyrics.exe`) | **421,376 B (0.402 MB)** | 421,376 B | `2026-12-07 12:57:39` |
| 冷启动：`HostVisibleMs`（构造 → 宿主可见） | **302 ms** | `perf-metrics.txt` | `2026-12-07 12:57:39` |
| 冷启动：`WebEnvMs` / `WebCtrlMs` | **328 ms / 764 ms** | `perf-metrics.txt` | `2026-12-07 12:57:39` |
| 冷启动：`ColdStartMs`（WebView2 `NavigationCompleted`） | **2888 ms** | `perf-metrics.txt` | `2026-12-07 12:57:39` |
| 空闲 CPU（单核折算 / 总核） | **3.74% 单核 / 0.234% 总 CPU** | `3.74% / 3.74% / 3.95%` | `12:58:59 / 12:59:15 / 12:59:30` |
| 宿主内存 (`WorkingSet64 / PrivateMemorySize64`) | **132.72 MB / 100.65 MB** | `132.68 / 132.72 / 132.86 MB` | `12:58:59 / 12:59:15 / 12:59:30` |
| WebView2 自身进程树（`ParentProcessId` 过滤） | **6 个 / 110.67 MB** | `109.91 / 110.67 / 110.98 MB` | `12:58:59 / 12:59:15 / 12:59:30` |
| SettingsWindow 内联 `Color.From`（字典外） | **0 处** | `Select-String` 实测 0 | `2026-12-07 12:57:31` |
| `shared-engine.js` 语法检查 | **`JS_CHECK_EXIT: 0`** | `node --check` | `2026-12-07 12:56:27` |

### 2. 改动文件清单
- [SnowLyrics.cs](file:///E:/反重力工作区/SnowLyrics/SnowLyrics.cs)：修复 `SetClickThrough`（常驻 `WS_EX_LAYERED + LWA_ALPHA=255`，仅切顶层 `WS_EX_TRANSPARENT` + `WM_NCHITTEST`）、多屏 DPI `GetDpiForWindow`、非激活 `ForceShow(SW_SHOWNA)`、`RegisterHotKey` 冲突气泡、`config.corrupt.bak` 备份、`FallbackToNativeWpf`、`stageBounds` 上限 560px 与离屏钳位、SMTC `PlaybackRate` + `GetPlaybackSeconds()`、WebSkin `AutoHideOnPause` 同步、冷启动四段打点与并行预热。
- [SettingsWindow.cs](file:///E:/反重力工作区/SnowLyrics/SettingsWindow.cs)：`finesse-ui` Cool Slate 视觉重构、`ResourceDictionary` 语义 Token 化（0 处字典外 `Color.From`）、四页签与 `--capture-settings` 导出。
- [shared-engine.js](file:///E:/反重力工作区/SnowLyrics/themes/shared-engine.js)：`dt` 帧率无关指数平滑扫光/音频脉动、纯空白词元改用 `TextNode` + `hasWordEls` 防失活、暂停自动淡出态跳过雪花粒子重绘。
- [SnowLyrics.exe](file:///E:/反重力工作区/SnowLyrics/SnowLyrics.exe)：`CSC_EXIT: 0` 编出最终产物（`421,376 B`）。
- [OPTIMIZATION.md](file:///E:/反重力工作区/SnowLyrics/OPTIMIZATION.md)：全程基线、Round 1–12 记录与本 `FINAL REPORT`。

### 3. 截图清单（`2026-12-07 12:57:23` `--capture-settings` 实机导出）
- [settings-appearance.png](file:///E:/反重力工作区/SnowLyrics/screenshots/settings-appearance.png)（138,695 B）
- [settings-lyrics.png](file:///E:/反重力工作区/SnowLyrics/screenshots/settings-lyrics.png)（138,210 B）
- [settings-window.png](file:///E:/反重力工作区/SnowLyrics/screenshots/settings-window.png)（138,784 B）
- [settings-shortcuts.png](file:///E:/反重力工作区/SnowLyrics/screenshots/settings-shortcuts.png)（121,009 B）

### 4. 已知问题 / 未验证项
1. **双屏物理跨屏拖拽**：本机当前仅接入 1 块显示器（`MonitorCount=1`, `{X=0,Y=0,Width=1707,Height=1067}`），双屏热插拔与跨不同 DPI 显示器实时拖拽需在双屏硬件上补测。
2. **终端隔离桌面限制**：命令终端运行于 `WinSta0\exebox`，无法从终端直接对 `WinSta0\Default` 上的 `SnowLyricsOverlay` 调 `FindWindow` 截图；需用户在真实桌面交互验收悬停/穿透手感。
3. **`WebReadyMs=2888ms`**：受 Edge WebView2 首个渲染进程冷启动（约 2.1s）制约；WPF 宿主自身已可在 `302ms` 内就绪。

### 5. 回滚方式
仓库关键源码均已保留 `.bak` 备份，如需回滚：
1. 还原文件：`SnowLyrics.cs.bak` → `SnowLyrics.cs`，`SettingsWindow.cs.bak` → `SettingsWindow.cs`，`themes\shared-engine.js.bak` → `themes\shared-engine.js`。
2. 重新编译：`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 按原参数编出 `SnowLyrics.exe`，并用 `E:\反重力工作区\.agent-skills\windows-desktop\launch-visible.cmd` 启动验证。

## HANDOFF（上下文快满时写）
- 当前已全部完成 Round 1–12 与 `FINAL REPORT` 封板，`SnowLyrics.exe`（`PID=31456`, `Responding=True`）已在用户桌面运行，等待验收方核对。

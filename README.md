<p align="center">
  <img src="SnowLyrics.png" width="96" alt="SnowLyrics Logo" />
</p>

<h1 align="center">SnowLyrics v9.2</h1>

<p align="center">
  Windows 11 桌面悬浮歌词应用 — 基于 .NET Framework 4.8 WPF + WebView2 DirectComposition 无窗口合成架构
</p>

---

## 下载与快速使用

- **思齐下载中心（国内高速直链 · 推荐）**：https://xz.saisqi.xyz/ （[Windows 绿色便携包直链](https://xz.saisqi.xyz/files/SnowLyrics-win-x64.zip)）
- **GitHub Releases（`v9.2`）**：https://github.com/ruik-lok/SnowLyrics/releases/latest （[GitHub 直链](https://github.com/ruik-lok/SnowLyrics/releases/download/v9.2/SnowLyrics-v9.2-win64.zip)）

> 解压至非 `C:` 盘任意目录，直接运行 `SnowLyrics.exe` 即可使用（无需额外安装）。Folia 播放器用户可在 **「设置 → 系统与维护 → Folia 播放器联动」** 一键安装桥接模组，实现打开 Folia 自启、关闭同步退出与进度条快捷按钮。

---

## 核心特性

- **3D 空间透视与 5 种投影风格**：支持横向偏角、纵向俯仰与平面倾斜整体变换（支持桌面 `Alt + 左键拖拽` 直觉旋转与水平居中磁吸），内置 **悬浮投射（Float）/ 立体浮雕（Extrude）/ 斜投长影（Floor）/ 柔光倒影（Mirror）/ 光学色散（Chroma）** 5 种投影风格，可配合深度滑块与对齐参考线微调。
- **实时壁纸与封面流光适配**：后台局部 `BitBlt` 采样歌词下方桌面壁纸亮度与主色，支持「明暗自适应」「壁纸取色融合」与 **「专辑封面流光」**（提取当前曲目封面双主色），晴朗浅底自动切换高对比天青投影，并可选 **雪夜微尘 / 晴空浮光 / 夏夜萤火 / 落樱花瓣** 四主题氛围粒子。
- **高流畅歌词动效、逐字扫光与双人合唱分轨**：内置 Apple Music 风格五轨滚轴推进、Folia 弹簧/莫奈/绘光/镜台动效、KRC/YRC 毫秒级逐字丝绒扫光、前奏/长间奏 **3-2-1 进唱倒计时圆点**，以及自动识别 `男:/女:/A:/B:/v1:/v2:` 标记的 **双人合唱左右分轨**。
- **四源并行搜词、预览与导出**：支持 Folia 本地直连、酷狗逐字 KRC、QQ 音乐、网易云、LRCLIB 多源并行检索候选，可在列表内直接展开预览前几句歌词特征后再「选用」永久绑定（托盘右键菜单与悬浮胶囊 **「换词」** 按钮一键直达），支持一键导出当前双语 `.lrc`，并提供副行字号比例、行间距与设置预览「暗夜 / 晴空」双底板切换。
- **应用内自动检查更新与热替换**：启动后静默检测思齐下载中心（`xz.saisqi.xyz`）版本清单，发现新版轻提示直达设置页一键校验 SHA256 并无缝热替换重启升级（完整保留本地配置与歌词缓存）。
- **模块化设置中心与悬浮播控**：6 大 `partial class` 模块化纯矢量高 DPI 设置中心（0 位图模糊），搭配 10 套场景校色预设（总计 13 套内置 `.snowtheme` 方案）；桌面悬停胶囊支持 **⏮ / ▶⏸ / ⏭** 迷你播控、投影快切、壁纸适配快切、单曲偏移自动记忆，以及 **锁定态按住 `Alt` 临时拖拽**。
- **竖排诗词、动态黑胶封面与流光频谱条**：支持古风/留白壁纸专属的 **竖排诗词模式**（纵向直立排版 + 自上而下卡拉 OK 扫光）、Folia / SMTC 双通道实时 **迷你封面与旋转黑胶角标**，以及与文字跳动解耦的 **24 柱极简流光频谱细条**。
- **三种显示形态无缝切换（`Ctrl+Alt+M`）**：支持 **宽屏舞台**、**灵动胶囊迷你唱机**（旋转小黑胶 + 单行滚词 + 10 柱迷你频谱）与 **Windows 11 任务栏嵌入歌词**（自动适配浅/深色任务栏、逐字扫光双色裁剪与左键微调位置）。
- **WASAPI 真实 24 频段 FFT 频谱 & 进度发丝线**：通过系统音频回环实时 512 点汉宁窗 FFT 采样驱动 24 频段对数频谱（暂停自动零占用回落），搭配切歌光晕脉冲与可选 1.5px 极细播放进度发丝线。
- **零遮挡防打扰与金句卡片导出**：支持 **锁定态鼠标靠近自动渐隐**、**全屏放行白名单**、**按壁纸明暗迟滞自动切预设**、`.krc/.lrc` 本地拖拽导入，以及一键复制当前句与生成 `1080×560` 圆角 **歌词金句 PNG 卡片**（自动写入剪贴板并保存至 `exports/`）。
- **自定义全局热键、低功耗诊断与多屏位置记忆**：支持 6 组全局快捷键可视化录制、暂停 60 秒自动低功耗休眠与系统页实时运行诊断、一键「当前屏居中」、防 `Win+D` 最小化与 **多显示器拓扑位置自动记忆**；核心层模块化拆分为 12 个独立 `Core/*.cs` 文件零依赖一键构建。
- **Folia 播放器原生联动 `v1.2.0`**：提供 Folium 2 桥接模组 `v1.2.0`（`folia-mod/snowlyrics-bridge`）实现打开 Folia 自启、关闭同步退出、命令面板锁定/校偏/切形态/切预设与悬浮胶囊红心收藏联动，并直连 `Stage API` 获取毫秒时钟与高清封面。
- **本机字库中文检测与直连**：系统字库选择器支持真实汉字字形检测、常用精选中文置顶、实时样句预览、静态秒开缓存，以及 `%LOCALAPPDATA%\Microsoft\Windows\Fonts` 用户字体只读 `@font-face` 直连渲染。

---

## 界面与效果预览

### 模块化设置中心（壁纸与 3D 空间透视）
![设置中心 - 壁纸与空间](screenshots/settings-scene.png)

### 3D 空间投影 5 模式暗夜 / 晴空对比渲染
![3D 空间投影 5 模式核验](screenshots/shadow3d-modes-verify.png)

---

## 快速构建

### 环境要求
- Windows 10 / Windows 11
- 系统自带 `.NET Framework 4.8`（包含 `csc.exe`）
- 本机已安装 Microsoft Edge WebView2 Runtime（仓库 `lib/` 目录已附带托管桥接库与 `WebView2Loader.dll`）

### 一键编译

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\build.ps1
```

编译成功后将在根目录生成 `SnowLyrics.exe`。

### 一键打包绿色发布包

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\pack-release.ps1
```

将在 `dist/` 目录生成包含完整运行库、皮肤、内置预设与 Folia 联动模组的 `SnowLyrics-v8.0-win64.zip`。

### 关于自定义字体
- 为控制仓库体积，`.gitignore` 已忽略 `themes/fonts/*.ttf` 与 `themes/fonts/*.otf`。
- 如需使用内置推荐手写/衬线字体（如霞鹜文楷、得意黑、朱雀仿宋、小赖手写等），可将开源 `.ttf`/`.otf` 字体文件放入 `themes/fonts/`，或在设置中心直接选择本机已安装字体。

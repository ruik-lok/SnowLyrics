<p align="center">
  <img src="SnowLyrics.png" width="96" alt="SnowLyrics Logo" />
</p>

<h1 align="center">SnowLyrics v8.0</h1>

<p align="center">
  Windows 11 桌面悬浮歌词应用 — 基于 .NET Framework 4.8 WPF + WebView2 DirectComposition 无窗口合成架构
</p>

---

## 核心特性

- **3D 空间透视与 5 种投影风格**：支持横向偏角、纵向俯仰与平面倾斜整体变换（支持桌面 `Alt + 左键拖拽` 直觉旋转与水平居中磁吸），内置 **悬浮投射（Float）/ 立体浮雕（Extrude）/ 斜投长影（Floor）/ 柔光倒影（Mirror）/ 光学色散（Chroma）** 5 种投影风格，可配合深度滑块与对齐参考线微调。
- **实时壁纸与封面流光适配**：后台局部 `BitBlt` 采样歌词下方桌面壁纸亮度与主色，支持「明暗自适应」「壁纸取色融合」与 **「专辑封面流光」**（提取当前曲目封面双主色），晴朗浅底自动切换高对比天青投影，并可选 **雪夜微尘 / 晴空浮光 / 夏夜萤火 / 落樱花瓣** 四主题氛围粒子。
- **高流畅歌词动效与逐字扫光**：内置 Apple Music 风格五轨滚轴推进、Folia 弹簧/莫奈/绘光/镜台动效、KRC/YRC 毫秒级逐字丝绒扫光，以及前奏/长间奏 **3-2-1 进唱倒计时圆点**。
- **多源抓词、导出与细粒度排版**：支持 Folia 本地直连、酷狗逐字 KRC、QQ 音乐、网易云、LRCLIB 多源检索绑定，外文自动跨源补全双语与罗马音，支持一键导出当前双语 `.lrc`，并提供副行字号比例、行间距与设置预览「暗夜 / 晴空」双底板切换。
- **模块化设置中心与悬浮播控**：6 大 `partial class` 模块化纯矢量高 DPI 设置中心（0 位图模糊），搭配 11 套精选 `.snowtheme` 主题预设；桌面悬停胶囊支持 **⏮ / ▶⏸ / ⏭** 迷你播控、投影快切、壁纸适配快切及单曲专属时间偏移自动记忆。
- **自定义全局热键与防遮挡**：支持 5 组全局快捷键可视化录制与实时冲突状态检测，配合鼠标点击穿透锁定、滚轮调字号、全屏游戏/视频自动避让、防 `Win+D` 最小化与多屏 DPI 动态自适应。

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

### 关于自定义字体
- 为控制仓库体积，`.gitignore` 已忽略 `themes/fonts/*.ttf` 与 `themes/fonts/*.otf`。
- 如需使用内置推荐手写/衬线字体（如霞鹜文楷、得意黑、朱雀仿宋、小赖手写等），可将开源 `.ttf`/`.otf` 字体文件放入 `themes/fonts/`，或在设置中心直接选择本机已安装字体。

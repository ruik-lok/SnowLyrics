# SnowLyrics DIY 皮肤制作说明

每个子目录都是一套独立皮肤，只要包含 `index.html`（和可选的 `style.css` / `script.js`）即可在设置页一键切换。

- **实时热重载**：修改任意皮肤里的 `.html` / `.css` / `.js` 并 `Ctrl+S` 保存，桌面歌词会在 ~150ms 内自动刷新生效，无需重启程序。
- **新建皮肤**：直接复制 `snow-night` 文件夹改个名字（例如 `my-neon`），编辑里面的 `style.css` 即可。
- **JS 接口**：
  - 宿主每帧调用 `window.onLyricState(state)` 传入当前歌词、进度（`0~1`）、翻译、间奏状态等。
  - 皮肤可调用 `window.chrome.webview.postMessage({ action, value })`，支持 `drag` / `wheel` / `offset` / `reset` / `settings` / `lock`。

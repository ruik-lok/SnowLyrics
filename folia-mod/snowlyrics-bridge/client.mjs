const DEFAULT_EXE_PATH = 'E:\\反重力工作区\\SnowLyrics\\SnowLyrics.exe';

const t = (zh, en) => ({
    'zh-CN': zh,
    en,
});

function disposeHandle(handle) {
    try {
        if (typeof handle === 'function') {
            handle();
        } else if (handle && typeof handle.dispose === 'function') {
            handle.dispose();
        } else if (handle && typeof handle.unregister === 'function') {
            handle.unregister();
        }
    } catch (_) {
        // Ignore teardown errors
    }
}

async function runBridgeAction(folium, cmd, { notifySuccess = false, successText = '' } = {}) {
    try {
        const res = await folium.rpc.call('action', cmd);
        if (res && res.ok === false) {
            const msg = res.error === 'exe-not-found'
                ? `未找到 SnowLyrics.exe：${res.exePath || ''}`
                : `雪夜歌词操作失败：${res.error || 'unknown'}`;
            folium.ui?.toast?.(msg, { type: 'error' });
            return res;
        }
        if (notifySuccess && successText) {
            folium.ui?.toast?.(successText);
        }
        return res;
    } catch (error) {
        folium.log?.warn?.('[SnowLyricsBridge] RPC action failed', error);
        return { ok: false, error: String(error) };
    }
}

function createIconButton(title, svgMarkup, onClick) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.title = title;
    btn.setAttribute('aria-label', title);
    btn.setAttribute('data-folium-kind', 'progress-button');
    btn.style.display = 'inline-flex';
    btn.style.alignItems = 'center';
    btn.style.justifyContent = 'center';
    btn.style.width = '28px';
    btn.style.height = '28px';
    btn.style.borderRadius = '9999px';
    btn.style.border = 'none';
    btn.style.background = 'transparent';
    btn.style.color = 'currentColor';
    btn.style.opacity = '0.82';
    btn.style.cursor = 'pointer';
    btn.style.transition = 'opacity 150ms ease, transform 150ms ease, background-color 150ms ease';
    btn.innerHTML = svgMarkup;

    const onEnter = () => {
        btn.style.opacity = '1';
        btn.style.backgroundColor = 'rgba(255, 255, 255, 0.12)';
    };
    const onLeave = () => {
        btn.style.opacity = '0.82';
        btn.style.backgroundColor = 'transparent';
    };
    btn.addEventListener('mouseenter', onEnter);
    btn.addEventListener('mouseleave', onLeave);
    btn.addEventListener('click', onClick);

    return {
        element: btn,
        cleanup: () => {
            btn.removeEventListener('mouseenter', onEnter);
            btn.removeEventListener('mouseleave', onLeave);
            btn.removeEventListener('click', onClick);
            btn.remove();
        },
    };
}

export function activate(folium) {
    if (folium.env?.context && folium.env.context !== 'main') {
        return () => {};
    }

    const disposers = [];

    // 1. 进度条旁快捷按钮：显隐切换 + 打开设置中心
    try {
        if (folium.registries?.progressButtons) {
            const toggleBtnHandle = folium.registries.progressButtons.register({
                id: 'snowlyrics-toggle',
                slot: 'progress.trailing',
                order: 610,
                hideWhenCollapsed: false,
                mount: (container) => {
                    const ui = createIconButton(
                        '雪夜桌面歌词：显示 / 隐藏',
                        '<svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="14" rx="3"/><path d="M7 10h10M9 14h6M8 21h8"/></svg>',
                        () => { runBridgeAction(folium, 'toggle'); }
                    );
                    container.appendChild(ui.element);
                    return ui.cleanup;
                },
            });
            disposers.push(toggleBtnHandle);

            const settingsBtnHandle = folium.registries.progressButtons.register({
                id: 'snowlyrics-settings',
                slot: 'progress.trailing',
                order: 611,
                hideWhenCollapsed: true,
                mount: (container) => {
                    const ui = createIconButton(
                        '打开雪夜歌词设置中心',
                        '<svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9c.26.6.77 1 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/></svg>',
                        () => { runBridgeAction(folium, 'settings'); }
                    );
                    container.appendChild(ui.element);
                    return ui.cleanup;
                },
            });
            disposers.push(settingsBtnHandle);
        }
    } catch (error) {
        folium.log?.warn?.('[SnowLyricsBridge] progressButtons register failed', error);
    }

    // 2. 注册 Folia 命令面板指令
    try {
        if (folium.registries?.commands) {
            const cmds = [
                {
                    id: 'toggle',
                    label: t('雪夜桌面歌词：显示 / 隐藏', 'SnowLyrics: Toggle Desktop Lyrics'),
                    description: t('快速显示或隐藏 3D 桌面悬浮歌词', 'Show or hide the SnowLyrics 3D desktop overlay'),
                    keywords: ['snowlyrics', '雪夜', '歌词', '显示', '隐藏'],
                    run: () => runBridgeAction(folium, 'toggle'),
                },
                {
                    id: 'settings',
                    label: t('雪夜桌面歌词：打开设置中心', 'SnowLyrics: Open Settings'),
                    description: t('打开雪夜歌词完整排版、3D 投影与主题设置窗口', 'Open SnowLyrics settings window'),
                    keywords: ['snowlyrics', '雪夜', '设置', 'settings'],
                    run: () => runBridgeAction(folium, 'settings'),
                },
                {
                    id: 'launch',
                    label: t('雪夜桌面歌词：启动 / 唤醒', 'SnowLyrics: Launch'),
                    description: t('若雪夜歌词未启动则立即静默启动', 'Start SnowLyrics quietly if not running'),
                    keywords: ['snowlyrics', '雪夜', '启动', 'launch'],
                    run: () => runBridgeAction(folium, 'start', { notifySuccess: true, successText: '已尝试唤醒雪夜桌面歌词' }),
                },
                {
                    id: 'quit',
                    label: t('雪夜桌面歌词：关闭进程', 'SnowLyrics: Quit'),
                    description: t('优雅退出独立的雪夜桌面歌词程序', 'Gracefully quit the SnowLyrics companion process'),
                    keywords: ['snowlyrics', '雪夜', '退出', 'quit'],
                    run: () => runBridgeAction(folium, 'quit', { notifySuccess: true, successText: '已发送退出指令至雪夜桌面歌词' }),
                },
                {
                    id: 'preset-aurora',
                    label: t('雪夜歌词：切换莫奈极光无框', 'SnowLyrics Preset: Aurora Monet'),
                    description: t('一键切换至经典的青紫极光无底框预设', 'Switch SnowLyrics to Aurora Monet preset'),
                    keywords: ['snowlyrics', 'preset', '预设', '极光', '莫奈'],
                    run: () => folium.rpc.call('preset', '莫奈极光无框').then(() => folium.ui?.toast?.('已切换预设：莫奈极光无框')).catch(() => {}),
                },
                {
                    id: 'preset-vertical',
                    label: t('雪夜歌词：切换青绿竖排诗词', 'SnowLyrics Preset: Vertical Poetry'),
                    description: t('切换至古风竖排诗词卷轴与樱花粒子预设', 'Switch SnowLyrics to Vertical Poetry preset'),
                    keywords: ['snowlyrics', 'preset', '预设', '竖排', '诗词'],
                    run: () => folium.rpc.call('preset', '青绿竖排诗词').then(() => folium.ui?.toast?.('已切换预设：青绿竖排诗词')).catch(() => {}),
                },
                {
                    id: 'preset-vinyl',
                    label: t('雪夜歌词：切换黑胶频谱流光', 'SnowLyrics Preset: Vinyl Spectrum'),
                    description: t('切换至旋转黑胶唱片封面与 24 柱流光频谱条预设', 'Switch SnowLyrics to Vinyl Spectrum preset'),
                    keywords: ['snowlyrics', 'preset', '预设', '黑胶', '频谱'],
                    run: () => folium.rpc.call('preset', '黑胶频谱流光').then(() => folium.ui?.toast?.('已切换预设：黑胶频谱流光')).catch(() => {}),
                },
                {
                    id: 'toggle-lock',
                    label: t('雪夜歌词：锁定 / 解锁点击穿透', 'SnowLyrics: Toggle Lock / Click-through'),
                    description: t('切换雪夜桌面歌词鼠标点击穿透锁定状态', 'Toggle SnowLyrics desktop overlay click-through lock'),
                    keywords: ['snowlyrics', '雪夜', '锁定', '穿透', 'lock'],
                    run: () => runBridgeAction(folium, 'togglelock'),
                },
                {
                    id: 'cycle-mode',
                    label: t('雪夜歌词：切换显示形态（宽屏/胶囊/任务栏）', 'SnowLyrics: Cycle Display Mode'),
                    description: t('在宽屏舞台、灵动胶囊与任务栏嵌入形态间循环切换', 'Cycle between Stage, Capsule, and Taskbar display modes'),
                    keywords: ['snowlyrics', '雪夜', '形态', '胶囊', '任务栏', 'mode'],
                    run: () => runBridgeAction(folium, 'cyclemode'),
                },
                {
                    id: 'offset-minus',
                    label: t('雪夜歌词：时间提前 0.5 秒', 'SnowLyrics: Offset -0.5s'),
                    description: t('将当前歌曲桌面歌词提前 0.5 秒显示', 'Shift SnowLyrics timing earlier by 0.5s'),
                    keywords: ['snowlyrics', '雪夜', '提前', '校偏', 'offset'],
                    run: () => runBridgeAction(folium, 'offsetminus'),
                },
                {
                    id: 'offset-plus',
                    label: t('雪夜歌词：时间延后 0.5 秒', 'SnowLyrics: Offset +0.5s'),
                    description: t('将当前歌曲桌面歌词延后 0.5 秒显示', 'Shift SnowLyrics timing later by 0.5s'),
                    keywords: ['snowlyrics', '雪夜', '延后', '校偏', 'offset'],
                    run: () => runBridgeAction(folium, 'offsetplus'),
                },
            ];
            for (const cmd of cmds) {
                disposers.push(folium.registries.commands.register(cmd));
            }
        }
    } catch (error) {
        folium.log?.warn?.('[SnowLyricsBridge] commands register failed', error);
    }

    // 3. 在 Folia「设置 -> 模组」注册联动配置并双向同步到 main 进程
    try {
        if (folium.registries?.settingsSections) {
            const section = folium.registries.settingsSections.register({
                id: 'snowlyrics-bridge-prefs',
                label: t('SnowLyrics 联动设置', 'SnowLyrics Integration'),
                description: t(
                    '配置 Folia 与雪夜 3D 桌面歌词伴侣进程的生命周期联动。',
                    'Configure lifecycle synchronization between Folia and SnowLyrics.'
                ),
                settings: [
                    {
                        key: 'autoStart',
                        type: 'boolean',
                        label: t('打开 Folia 时自动启动雪夜歌词', 'Auto-start SnowLyrics with Folia'),
                        description: t('启用模组或启动 Folia 时静默拉起 SnowLyrics（已在运行则不弹窗）。', 'Launch SnowLyrics silently when Folia starts.'),
                        defaultValue: true,
                    },
                    {
                        key: 'autoQuitOnExit',
                        type: 'boolean',
                        label: t('关闭 Folia 或停用模组时同步退出', 'Quit SnowLyrics when Folia exits'),
                        description: t('退出 Folia 或停用本模组时自动保存并优雅关闭 SnowLyrics。', 'Gracefully close SnowLyrics on Folia exit or mod disable.'),
                        defaultValue: true,
                    },
                    {
                        key: 'exePath',
                        type: 'text',
                        label: t('SnowLyrics.exe 路径', 'SnowLyrics.exe Path'),
                        description: t('雪夜桌面歌词主程序绝对路径。', 'Absolute path to SnowLyrics.exe.'),
                        placeholder: DEFAULT_EXE_PATH,
                        defaultValue: DEFAULT_EXE_PATH,
                    },
                ],
            });
            disposers.push(section);

            const paramList = Array.isArray(section?.settings)
                ? section.settings
                : Array.isArray(section?.params)
                    ? section.params
                    : [];

            const pushPatch = (key, val) => {
                folium.rpc.call('setConfig', { [key]: val }).catch(() => {});
            };

            let hydrating = true;
            for (const param of paramList) {
                const sub = typeof param.onChange === 'function'
                    ? param.onChange((val) => { if (!hydrating) pushPatch(param.key, val); })
                    : typeof param.subscribe === 'function'
                        ? param.subscribe((val) => { if (!hydrating) pushPatch(param.key, val); })
                        : null;
                if (sub) disposers.push(sub);
            }

            folium.rpc.call('getConfig').then((cfg) => {
                if (!cfg || typeof cfg !== 'object') return;
                try {
                    for (const param of paramList) {
                        if (Object.prototype.hasOwnProperty.call(cfg, param.key) && typeof param.set === 'function') {
                            param.set(cfg[param.key]);
                        }
                    }
                } finally {
                    hydrating = false;
                }
            }).catch(() => {
                hydrating = false;
            });
        }
    } catch (error) {
        folium.log?.warn?.('[SnowLyricsBridge] settingsSections register failed', error);
    }

    return () => {
        for (const h of disposers) {
            disposeHandle(h);
        }
    };
}

export default activate;

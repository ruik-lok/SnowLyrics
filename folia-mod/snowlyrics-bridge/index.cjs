'use strict';

const fs = require('fs');
const { spawn } = require('child_process');

const CONFIG_KEY = 'config';
const DEFAULT_CONFIG = {
    autoStart: true,
    autoQuitOnExit: true,
    exePath: 'E:\\反重力工作区\\SnowLyrics\\SnowLyrics.exe',
};

const VALID_COMMANDS = {
    start: ['--silent-start'],
    toggle: ['--toggle'],
    show: ['--show'],
    hide: ['--hide'],
    settings: ['--settings'],
    quit: ['--quit'],
    togglelock: ['--toggle-lock'],
    offsetminus: ['--offset-minus'],
    offsetplus: ['--offset-plus'],
    cyclemode: ['--cycle-mode'],
};

function sanitizeConfig(raw) {
    const next = Object.assign({}, DEFAULT_CONFIG);
    if (raw && typeof raw === 'object') {
        if (typeof raw.autoStart === 'boolean') next.autoStart = raw.autoStart;
        if (typeof raw.autoQuitOnExit === 'boolean') next.autoQuitOnExit = raw.autoQuitOnExit;
        if (typeof raw.exePath === 'string' && raw.exePath.trim()) {
            next.exePath = raw.exePath.trim();
        }
    }
    return next;
}

function spawnSnowLyrics(exePath, args) {
    const target = typeof exePath === 'string' && exePath.trim() ? exePath.trim() : DEFAULT_CONFIG.exePath;
    if (!fs.existsSync(target)) {
        return { ok: false, error: 'exe-not-found', exePath: target };
    }
    try {
        const child = spawn(target, args, {
            detached: true,
            stdio: 'ignore',
            windowsHide: true,
        });
        child.unref();
        return { ok: true, exePath: target };
    } catch (error) {
        return {
            ok: false,
            error: error instanceof Error ? error.message : String(error),
            exePath: target,
        };
    }
}

async function activate(api) {
    let cfg = Object.assign({}, DEFAULT_CONFIG);

    try {
        const saved = await api.storage.get(CONFIG_KEY);
        cfg = sanitizeConfig(saved);
    } catch (error) {
        api.log.warn('Failed to load SnowLyrics bridge config; using defaults.', error);
    }

    api.rpc.handle('getConfig', async () => cfg);

    api.rpc.handle('setConfig', async (patch) => {
        cfg = sanitizeConfig(Object.assign({}, cfg, patch && typeof patch === 'object' ? patch : {}));
        try {
            await api.storage.set(CONFIG_KEY, cfg);
        } catch (error) {
            api.log.warn('Failed to persist SnowLyrics bridge config.', error);
        }
        return cfg;
    });

    api.rpc.handle('action', async (cmd) => {
        const key = typeof cmd === 'string' ? cmd.trim().toLowerCase() : '';
        const args = VALID_COMMANDS[key];
        if (!args) {
            return { ok: false, error: 'unknown-command', cmd: key };
        }
        return spawnSnowLyrics(cfg.exePath, args);
    });

    api.rpc.handle('preset', async (name) => {
        const clean = typeof name === 'string' ? name.trim() : '';
        if (!clean) {
            return { ok: false, error: 'empty-preset' };
        }
        return spawnSnowLyrics(cfg.exePath, [`--preset=${clean}`]);
    });

    api.onDispose(() => {
        if (cfg.autoQuitOnExit) {
            try {
                spawnSnowLyrics(cfg.exePath, VALID_COMMANDS.quit);
            } catch (_) {
                // Ignore cleanup spawn errors during shutdown
            }
        }
    });

    if (cfg.autoStart) {
        const res = spawnSnowLyrics(cfg.exePath, VALID_COMMANDS.start);
        if (!res.ok) {
            api.log.warn('Auto-start SnowLyrics failed.', res);
        } else {
            api.log.info('SnowLyrics auto-started.', res.exePath);
        }
    }
}

module.exports = activate;

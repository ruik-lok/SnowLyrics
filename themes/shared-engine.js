// SnowLyrics Shared DIY Skin Engine (v7.4 - Zero-Idle rAF + Clean IPC + Multi-Skin Compat)
// 支持：逐字物理微抬升与长音呼吸 · 罗马音/粤拼注音行 · 进出双轨退场 · 按需休眠 rAF · 7种电影级切句动效 · 动效节奏 DIY
(function () {
  const $ = id => document.getElementById(id);
  let lastLine = "";
  let lastPrev = "";
  let lastTrans = "";
  let lastRomaji = "";
  let lastNext = "";
  let lastMeta = "";
  let lastTimerText = "";
  let metaFlashUntil = 0;
  let lastMetaVisible = null;
  let particlesEnabled = true;

  // 60fps/120fps smooth sweep & per-word physics state
  let targetSweep = 100;
  let displaySweep = 100;
  let sweepKaraoke = true;
  let wordLiftEnabled = true;
  let activeWords = []; // [{ o, d, t, el, _k, _st, y, vy, sc, vs, bloom }]
  let hasWordEls = false;
  let lastWordsKey = "";
  let targetElapsed = 0;
  let targetElapsedAt = performance.now();
  let displayElapsed = 0;
  let lastRafNow = performance.now();
  let rafId = 0;
  let isPlayingState = true;
  let autoFadedState = false;
  let inInterludeState = false;
  let lastInterludeStep = -1;
  let lockedState = false;
  let lockedHoverFadeState = false;
  let hoveringState = false;
  let lastTiltKey = "0.0|0.0|0.0";
  let currentAnim = "risefade";
  let motionSpeedMul = 1.0;
  let lastCustomFontFile = "";
  let lastUserFontFile = "";
  let preSongState = false;
  let gradStartHex = "#F2F8FF";
  let gradEndHex = "#F2F8FF";
  let useGrad = false;
  let lastGradKey = "";
  let targetAudio = 0;
  let displayAudio = 0;
  let isVerticalLayout = false;
  let showCoverArtState = false;
  let coverStyleState = "vinyl";
  let coverUriState = "";
  let spectrumEnabled = false;
  let audioReactiveEnabled = false;
  const SPEC_BAR_COUNT = 24;
  const specBars = new Array(SPEC_BAR_COUNT).fill(0.06);
  const targetBands = new Array(SPEC_BAR_COUNT).fill(0.06);
  let hasRealBands = false;
  let displayModeState = "stage";
  let showProgressLineState = false;
  let songProgressState = 0;
  let specPhase = 0;
  let lastCoverKey = "";

  const rootVarCache = Object.create(null);
  function setRootVar(k, v) {
    if (rootVarCache[k] !== v) {
      rootVarCache[k] = v;
      document.documentElement.style.setProperty(k, v);
    }
  }
  function removeRootVar(k) {
    if (k in rootVarCache) {
      delete rootVarCache[k];
      document.documentElement.style.removeProperty(k);
    }
  }
  const bodyDataCache = Object.create(null);
  function setBodyData(k, v) {
    if (bodyDataCache[k] !== v) {
      bodyDataCache[k] = v;
      document.body.dataset[k] = v;
    }
  }

  function parseHexRgb(hex) {
    if (!hex || typeof hex !== 'string') return null;
    const s = hex.trim();
    if (s.startsWith('rgb')) {
      const m = s.match(/rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/i);
      return m ? [parseInt(m[1], 10), parseInt(m[2], 10), parseInt(m[3], 10)] : null;
    }
    const h = s.replace('#', '');
    if (h.length === 3 || h.length === 4) {
      const off = h.length === 4 ? 1 : 0;
      return [
        parseInt(h[off] + h[off], 16),
        parseInt(h[off + 1] + h[off + 1], 16),
        parseInt(h[off + 2] + h[off + 2], 16)
      ];
    }
    if (h.length === 6) {
      return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
    }
    if (h.length === 8) {
      return [parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16), parseInt(h.slice(6, 8), 16)];
    }
    return null;
  }

  function lerpHex(c1, c2, t) {
    const a = parseHexRgb(c1), b = parseHexRgb(c2);
    if (!a || !b) return c1 || '#F2F8FF';
    const r = Math.round(a[0] + (b[0] - a[0]) * t);
    const g = Math.round(a[1] + (b[1] - a[1]) * t);
    const bl = Math.round(a[2] + (b[2] - a[2]) * t);
    return `rgb(${r}, ${g}, ${bl})`;
  }

  const initCompStyle = getComputedStyle(document.documentElement);
  const baseSkinOffRgb = parseHexRgb(initCompStyle.getPropertyValue('--lyric-off')) || [168, 202, 236];
  const baseParticleRgbStr = initCompStyle.getPropertyValue('--particle-rgb').trim() || '230, 243, 255';
  let cachedRgb = baseParticleRgbStr;
  let ambientHaloState = false;
  let guide3dState = false;
  let cast3dState = false;
  let shadow3dStyle = "float";
  let particleStyle = "snow";
  let curTiltY = 0;
  let curTiltX = 0;
  let curTiltZ = 0;
  let tiltDrag = null;
  let lastReflectKey = "";
  let lastCastKey = "";
  let lastBackdropKey = "off";
  let tempAltDragState = false;

  window.send = function (action, value) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ action, value: value ?? 0 });
    }
  };

  const stage = $('stage');
  function postTilt3d(ty, tx, isFinal) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({
        action: 'setTilt3d',
        tiltY: Number(ty.toFixed(1)),
        tiltX: Number(tx.toFixed(1)),
        final: !!isFinal
      });
    }
  }
  if (stage) {
    stage.addEventListener('mousedown', e => {
      if (e.button === 0 && !e.target.closest('.toolbar')) {
        if (e.altKey && !lockedState && !tempAltDragState) {
          e.preventDefault();
          tiltDrag = {
            startX: e.clientX,
            startY: e.clientY,
            baseTy: curTiltY,
            baseTx: curTiltX,
            lastTy: curTiltY,
            lastTx: curTiltX,
            lastSent: 0
          };
          document.body.classList.add('has-3d', 'show-3d-guide');
        } else {
          window.send('drag');
        }
      }
    });
  }
  window.addEventListener('mousemove', e => {
    if (!tiltDrag) return;
    const nextTy = Math.max(-35, Math.min(35, tiltDrag.baseTy + (e.clientX - tiltDrag.startX) * 0.24));
    const nextTx = Math.max(-25, Math.min(25, tiltDrag.baseTx - (e.clientY - tiltDrag.startY) * 0.22));
    tiltDrag.lastTy = nextTy;
    tiltDrag.lastTx = nextTx;
    curTiltY = nextTy;
    curTiltX = nextTx;
    setRootVar('--tilt-y', nextTy.toFixed(1) + 'deg');
    setRootVar('--tilt-x', nextTx.toFixed(1) + 'deg');
    const nowMs = performance.now();
    if (nowMs - tiltDrag.lastSent >= 45) {
      tiltDrag.lastSent = nowMs;
      postTilt3d(nextTy, nextTx, false);
    }
  });
  window.addEventListener('mouseup', () => {
    if (!tiltDrag) return;
    const td = tiltDrag;
    tiltDrag = null;
    postTilt3d(td.lastTy, td.lastTx, true);
  });
  // Auto-inject #metaRow (#coverBadge + #meta), #romaji phonetic line, #spectrumBar, and #currentShadow/#currentReflect
  const metaOrig = $('meta');
  let metaRowEl = $('metaRow');
  let coverBadgeEl = $('coverBadge');
  let coverImgEl = $('coverImg');
  if (stage && metaOrig && !metaRowEl) {
    metaRowEl = document.createElement('div');
    metaRowEl.id = 'metaRow';
    metaRowEl.className = 'meta-row';
    coverBadgeEl = document.createElement('div');
    coverBadgeEl.id = 'coverBadge';
    coverBadgeEl.className = 'cover-badge hidden';
    coverImgEl = document.createElement('img');
    coverImgEl.id = 'coverImg';
    coverImgEl.alt = '';
    const holeEl = document.createElement('span');
    holeEl.className = 'vinyl-hole';
    coverBadgeEl.appendChild(coverImgEl);
    coverBadgeEl.appendChild(holeEl);
    stage.insertBefore(metaRowEl, metaOrig);
    metaRowEl.appendChild(coverBadgeEl);
    metaRowEl.appendChild(metaOrig);
  }
  const toolbarInit = $('toolbar');
  let spectrumEl = $('spectrumBar');
  const specCols = [];
  if (stage && !spectrumEl) {
    spectrumEl = document.createElement('div');
    spectrumEl.id = 'spectrumBar';
    spectrumEl.className = 'spectrum-bar hidden';
    spectrumEl.setAttribute('aria-hidden', 'true');
    for (let i = 0; i < SPEC_BAR_COUNT; i++) {
      const col = document.createElement('span');
      col.className = 'spec-col';
      col.style.transform = 'scaleY(0.06)';
      spectrumEl.appendChild(col);
      specCols.push(col);
    }
    if (toolbarInit && toolbarInit.parentNode === stage) {
      stage.insertBefore(spectrumEl, toolbarInit);
    } else {
      stage.appendChild(spectrumEl);
    }
  }
  let songProgEl = $('songProgressBar');
  let songProgFillEl = $('songProgressFill');
  if (stage && !songProgEl) {
    songProgEl = document.createElement('div');
    songProgEl.id = 'songProgressBar';
    songProgEl.className = 'song-progress hidden';
    songProgEl.setAttribute('aria-hidden', 'true');
    songProgFillEl = document.createElement('span');
    songProgFillEl.id = 'songProgressFill';
    songProgFillEl.className = 'fill';
    songProgEl.appendChild(songProgFillEl);
    if (toolbarInit && toolbarInit.parentNode === stage) {
      stage.insertBefore(songProgEl, toolbarInit);
    } else {
      stage.appendChild(songProgEl);
    }
  }
  let romajiEl = $('romaji');
  const curWrapInit = $('currentWrap');
  if (!romajiEl && stage && curWrapInit) {
    romajiEl = document.createElement('div');
    romajiEl.id = 'romaji';
    romajiEl.className = 'line romaji hidden';
    stage.insertBefore(romajiEl, curWrapInit);
  }
  let curReflectEl = $('currentReflect');
  let curShadowEl = $('currentShadow');
  const curTextInit = $('currentText');
  if (!curReflectEl && curWrapInit && curTextInit) {
    curReflectEl = document.createElement('span');
    curReflectEl.id = 'currentReflect';
    curReflectEl.className = 'line current-reflect hidden';
    curReflectEl.setAttribute('aria-hidden', 'true');
    curWrapInit.insertBefore(curReflectEl, curShadowEl || curTextInit);
  }
  if (!curShadowEl && curWrapInit && curTextInit) {
    curShadowEl = document.createElement('span');
    curShadowEl.id = 'currentShadow';
    curShadowEl.className = 'line current-shadow';
    curShadowEl.setAttribute('aria-hidden', 'true');
    curShadowEl.textContent = curTextInit.textContent || '';
    curWrapInit.insertBefore(curShadowEl, curTextInit);
  }
  function syncReflectEl(text) {
    if (!curReflectEl) return;
    const t = text || '';
    const key = `${shadow3dStyle}|${t}`;
    if (key === lastReflectKey) return;
    lastReflectKey = key;
    const needReflect = (shadow3dStyle === 'floor' || shadow3dStyle === 'mirror') && !!t;
    if (needReflect) {
      curReflectEl.textContent = t;
      curReflectEl.classList.remove('hidden');
    } else {
      curReflectEl.classList.add('hidden');
      curReflectEl.textContent = '';
    }
  }
  function updateInterludeVisual(active, remainSec) {
    const step = !active ? 0 : (remainSec > 3.15 ? 1 : (remainSec > 2.10 ? 2 : (remainSec > 1.05 ? 3 : 4)));
    if (step === lastInterludeStep) return;
    lastInterludeStep = step;
    inInterludeState = active;
    const interlude = $('interlude');
    if (!interlude) return;
    interlude.classList.toggle('hidden', step === 0);
    interlude.classList.toggle('countdown', step >= 2);
    interlude.classList.toggle('ready', step === 4);
    const spans = interlude.querySelectorAll('span');
    if (spans.length >= 3) {
      spans[0].classList.toggle('lit', step >= 2);
      spans[1].classList.toggle('lit', step >= 3);
      spans[2].classList.toggle('lit', step >= 4);
    }
  }
  // Toolbar playback & quick action controls
  let btnMediaPrev = $('btnMediaPrev');
  let btnMediaPlay = $('btnMediaPlay');
  let btnMediaNext = $('btnMediaNext');
  if (toolbarInit && !btnMediaPrev) {
    btnMediaPrev = document.createElement('button');
    btnMediaPrev.id = 'btnMediaPrev';
    btnMediaPrev.className = 'media-btn';
    btnMediaPrev.textContent = '⏮';
    btnMediaPrev.title = '上一首';
    btnMediaPrev.addEventListener('click', () => window.send('mediaPrev'));

    btnMediaPlay = document.createElement('button');
    btnMediaPlay.id = 'btnMediaPlay';
    btnMediaPlay.className = 'media-btn';
    btnMediaPlay.textContent = '⏸';
    btnMediaPlay.title = '播放 / 暂停';
    btnMediaPlay.addEventListener('click', () => window.send('mediaPlayPause'));

    btnMediaNext = document.createElement('button');
    btnMediaNext.id = 'btnMediaNext';
    btnMediaNext.className = 'media-btn media-end';
    btnMediaNext.textContent = '⏭';
    btnMediaNext.title = '下一首';
    btnMediaNext.addEventListener('click', () => window.send('mediaNext'));

    const btnMediaFav = document.createElement('button');
    btnMediaFav.id = 'btnMediaFav';
    btnMediaFav.className = 'media-btn';
    btnMediaFav.textContent = '♥';
    btnMediaFav.title = '在 Folia 中红心收藏当前歌曲';
    btnMediaFav.addEventListener('click', () => window.send('mediaFavorite'));

    const firstChild = toolbarInit.firstChild;
    toolbarInit.insertBefore(btnMediaPrev, firstChild);
    toolbarInit.insertBefore(btnMediaPlay, firstChild);
    toolbarInit.insertBefore(btnMediaNext, firstChild);
    toolbarInit.insertBefore(btnMediaFav, firstChild);
  }
  let btnClearOffset = $('btnClearOffset');
  if (!btnClearOffset && toolbarInit) {
    btnClearOffset = document.createElement('button');
    btnClearOffset.id = 'btnClearOffset';
    btnClearOffset.className = 'offset-pill hidden';
    btnClearOffset.textContent = '偏移 0.0s ×';
    btnClearOffset.title = '点击一键归零本曲专属时间偏移';
    btnClearOffset.addEventListener('click', () => window.send('clearOffset'));
    const resetBtn = toolbarInit.querySelector('button[onclick*="reset"]');
    if (resetBtn && resetBtn.nextSibling) toolbarInit.insertBefore(btnClearOffset, resetBtn.nextSibling);
    else toolbarInit.appendChild(btnClearOffset);
  }
  let btnAdaptCycle = $('btnAdaptCycle');
  if (!btnAdaptCycle && toolbarInit) {
    btnAdaptCycle = document.createElement('button');
    btnAdaptCycle.id = 'btnAdaptCycle';
    btnAdaptCycle.textContent = '壁纸:关';
    btnAdaptCycle.title = '循环切换壁纸智能适配（关 / 智能对比 / 全彩融合）';
    btnAdaptCycle.addEventListener('click', () => window.send('cycleAdapt'));
    const settingsBtn = toolbarInit.querySelector('button[onclick*="settings"]');
    if (settingsBtn) toolbarInit.insertBefore(btnAdaptCycle, settingsBtn);
    else toolbarInit.appendChild(btnAdaptCycle);
  }
  let btnShadowCycle = $('btnShadowCycle');
  if (!btnShadowCycle && toolbarInit) {
    btnShadowCycle = document.createElement('button');
    btnShadowCycle.id = 'btnShadowCycle';
    btnShadowCycle.textContent = '投影:悬浮';
    btnShadowCycle.title = '循环切换 3D 空间投影风格（悬浮 / 浮雕 / 长影 / 倒影 / 色散 / 关闭）';
    btnShadowCycle.addEventListener('click', () => window.send('cycleShadow3d'));
    const settingsBtn = toolbarInit.querySelector('button[onclick*="settings"]');
    if (settingsBtn) toolbarInit.insertBefore(btnShadowCycle, settingsBtn);
    else toolbarInit.appendChild(btnShadowCycle);
  }
  let btnSearchLyrics = $('btnSearchLyrics');
  if (!btnSearchLyrics && toolbarInit) {
    btnSearchLyrics = document.createElement('button');
    btnSearchLyrics.id = 'btnSearchLyrics';
    btnSearchLyrics.textContent = '换词';
    btnSearchLyrics.title = '打开四源搜词与候选歌词预览';
    btnSearchLyrics.addEventListener('click', () => window.send('searchLyrics'));
    const settingsBtn = toolbarInit.querySelector('button[onclick*="settings"]');
    if (settingsBtn) toolbarInit.insertBefore(btnSearchLyrics, settingsBtn);
    else toolbarInit.appendChild(btnSearchLyrics);
  }
  let btnCopyLine = $('btnCopyLine');
  if (!btnCopyLine && toolbarInit) {
    btnCopyLine = document.createElement('button');
    btnCopyLine.id = 'btnCopyLine';
    btnCopyLine.textContent = '复制';
    btnCopyLine.title = '复制当前歌词到剪贴板';
    btnCopyLine.addEventListener('click', () => window.send('copyLine'));
    const settingsBtn = toolbarInit.querySelector('button[onclick*="settings"]');
    if (settingsBtn) toolbarInit.insertBefore(btnCopyLine, settingsBtn);
    else toolbarInit.appendChild(btnCopyLine);
  }
  let btnQuoteCard = $('btnQuoteCard');
  if (!btnQuoteCard && toolbarInit) {
    btnQuoteCard = document.createElement('button');
    btnQuoteCard.id = 'btnQuoteCard';
    btnQuoteCard.textContent = '金句图';
    btnQuoteCard.title = '生成歌词金句 PNG 卡片并复制';
    btnQuoteCard.addEventListener('click', () => window.send('quoteCard'));
    const settingsBtn = toolbarInit.querySelector('button[onclick*="settings"]');
    if (settingsBtn) toolbarInit.insertBefore(btnQuoteCard, settingsBtn);
    else toolbarInit.appendChild(btnQuoteCard);
  }
  let btnModeCycle = $('btnModeCycle');
  if (!btnModeCycle && toolbarInit) {
    btnModeCycle = document.createElement('button');
    btnModeCycle.id = 'btnModeCycle';
    btnModeCycle.textContent = '形态';
    btnModeCycle.title = '切换显示形态（宽屏舞台 / 灵动胶囊 / 任务栏嵌入）';
    btnModeCycle.addEventListener('click', () => window.send('cycleDisplayMode'));
    const settingsBtn = toolbarInit.querySelector('button[onclick*="settings"]');
    if (settingsBtn) toolbarInit.insertBefore(btnModeCycle, settingsBtn);
    else toolbarInit.appendChild(btnModeCycle);
  }

  function rebuildWordDom(curText, cur) {
    if (!curText) return;
    hasWordEls = false;
    if (sweepKaraoke && activeWords.length > 0) {
      curText.classList.add('word-mode');
      curText.classList.toggle('static-word', !wordLiftEnabled);
      curText.removeAttribute('data-t');
      if (curShadowEl) {
        if (wordLiftEnabled) {
          curShadowEl.classList.add('hidden');
          curShadowEl.textContent = '';
        } else {
          curShadowEl.classList.remove('hidden');
          curShadowEl.textContent = cur;
        }
      }
      syncReflectEl(cur);
      curText.textContent = '';
      const frag = document.createDocumentFragment();
      const total = activeWords.length;
      const allowSpringEntry = wordLiftEnabled && currentAnim !== 'still';
      for (let i = 0; i < total; i++) {
        const w = activeWords[i];
        if (!w.t || !w.t.trim()) {
          w.el = null;
          w._k = '';
          w._st = 0;
          frag.appendChild(document.createTextNode(w.t || ''));
          continue;
        }
        const sp = document.createElement('span');
        sp.className = w.d >= 0.75 ? 'kword long-note' : 'kword';
        sp.textContent = w.t;
        sp.setAttribute('data-t', w.t);
        sp.style.setProperty('--char-i', String(i));
        if (useGrad) {
          const ratio = total > 1 ? (i / (total - 1)) : 0;
          sp.style.setProperty('--w-on', lerpHex(gradStartHex, gradEndHex, ratio));
        }
        w.el = sp;
        w._k = '';
        w._st = 0;
        w.soulFired = false;
        w.vx = 0;
        if (!allowSpringEntry) {
          w.x = 0; w.y = 0; w.sc = 1;
        } else if (currentAnim === 'foliamonet') {
          w.y = 14 + Math.min(10, i * 0.9);
          w.sc = 0.88;
          w.x = 0;
        } else if (currentAnim === 'folialumiere') {
          w.x = (i - (total - 1) * 0.5) * 3.0;
          w.y = 10 + Math.min(6, i * 0.5);
          w.sc = 0.95;
        } else if (currentAnim === 'foliadiorama') {
          w.y = 6 + Math.min(5, i * 0.4);
          w.sc = 0.96;
          w.x = 0;
        } else {
          const springEntry = (currentAnim === 'foliaspring' || currentAnim === 'cascadewave');
          w.y = springEntry ? (9 + Math.min(7, i * 0.65)) : 0;
          w.sc = springEntry ? 0.94 : 1;
          w.x = 0;
        }
        w.vy = 0;
        w.vs = 0;
        w.bloom = 0;
        hasWordEls = true;
        frag.appendChild(sp);
      }
      curText.appendChild(frag);
    } else {
      curText.classList.remove('word-mode');
      curText.classList.remove('static-word');
      curText.removeAttribute('data-t');
      curText.textContent = cur;
      if (curShadowEl) {
        curShadowEl.classList.remove('hidden');
        curShadowEl.textContent = cur;
      }
      syncReflectEl(cur);
      for (let i = 0; i < activeWords.length; i++) {
        activeWords[i].el = null;
        activeWords[i]._st = 0;
      }
    }
  }
  window.addEventListener('wheel', e => {
    window.send('wheel', e.deltaY < 0 ? 2 : -2);
  }, { passive: true });

  function spawnExitGhost(curWrap, oldText, wasWordMode) {
    if (!curWrap || !oldText || currentAnim === 'still') return;
    const oldGhosts = curWrap.querySelectorAll('.lyric-ghost');
    oldGhosts.forEach(g => g.remove());

    const ghost = document.createElement('span');
    ghost.className = 'line lyric-ghost';
    ghost.textContent = oldText;
    ghost.setAttribute('aria-hidden', 'true');
    curWrap.insertBefore(ghost, curWrap.firstChild);

    const ms = Math.round(540 * motionSpeedMul);
    const cleanup = () => { if (ghost.parentNode) ghost.parentNode.removeChild(ghost); };
    ghost.addEventListener('animationend', cleanup, { once: true });
    setTimeout(cleanup, ms + 80);
  }

  let lastBoundsKey = "";
  function reportStageBounds() {
    if (!stage) return;
    const r = stage.getBoundingClientRect();
    const needReflectPad = shadow3dStyle === 'floor' || shadow3dStyle === 'mirror';
    const basePad = document.body.classList.contains('has-3d') ? 26 : 10;
    const padBottom = needReflectPad ? Math.max(basePad, 38) : basePad;
    const h = Math.ceil(r.bottom) + padBottom;
    const l = Math.floor(r.left);
    const t = Math.floor(r.top);
    const rt = Math.ceil(r.right);
    const b = Math.ceil(r.bottom);
    const key = `${l},${t},${rt},${b},${h}`;
    if (h >= 40 && key !== lastBoundsKey) {
      lastBoundsKey = key;
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage({
          action: 'stageBounds',
          left: l, top: t, right: rt, bottom: b, value: h
        });
      }
    }
  }
  if (stage && typeof ResizeObserver !== 'undefined') {
    new ResizeObserver(() => reportStageBounds()).observe(stage);
  }
  window.addEventListener('resize', () => {
    reportStageBounds();
    if (lastFitArgs) {
      updateLineAutoFit(lastFitArgs.text, lastFitArgs.fontSize, lastFitArgs.fontWeight, lastFitArgs.fontStack, lastFitArgs.letterSpacing);
    }
  });
  if (document.fonts && document.fonts.ready) {
    document.fonts.ready.then(() => {
      reportStageBounds();
      if (lastFitArgs) {
        updateLineAutoFit(lastFitArgs.text, lastFitArgs.fontSize, lastFitArgs.fontWeight, lastFitArgs.fontStack, lastFitArgs.letterSpacing);
      }
    });
  }

  function resolveFontStack(family) {
    const raw = (family || 'Noto Serif SC').replace(/["\\\r\n\0<>]/g, '').trim() || 'Noto Serif SC';
    if (raw === 'Noto Serif SC') return `"Noto Serif SC", "SnowLatinClean", "Songti SC", "SimSun", "STSong", serif`;
    if (raw === 'Noto Sans SC') return `"Noto Sans SC", "SnowLatinClean", "Microsoft YaHei UI", "PingFang SC", sans-serif`;
    if (raw === 'KaiTi') return `"KaiTi", "STKaiti", "楷体", serif`;
    if (raw === 'FangSong') return `"FangSong", "STFangsong", "仿宋", serif`;
    if (raw.includes(',')) {
      const parts = raw.split(',').map(p => p.trim()).filter(Boolean).map(p => `"${p}"`);
      if (parts.length > 0) return `${parts.join(', ')}, "Microsoft YaHei UI", sans-serif`;
    }
    return `"${raw}", "Microsoft YaHei UI", sans-serif`;
  }

  let fitMeasureCtx = null;
  let lastFitKey = '';
  let lastFitArgs = null;
  function updateLineAutoFit(text, fontSize, fontWeight, fontStack, letterSpacing) {
    const t = String(text || '');
    const fs = Number(fontSize) || 36;
    const fw = Number(fontWeight) || 500;
    const ls = Number(letterSpacing) || 0;
    const stack = fontStack || resolveFontStack('Noto Serif SC');
    lastFitArgs = { text: t, fontSize: fs, fontWeight: fw, fontStack: stack, letterSpacing: ls };
    const winW = window.innerWidth || 720;
    const has3d = document.body.classList.contains('has-3d');
    const key = `${t}|${fs}|${fw}|${stack}|${ls}|${winW}|${has3d ? 1 : 0}|${isVerticalLayout ? 1 : 0}`;
    if (key === lastFitKey) return;
    lastFitKey = key;

    if (isVerticalLayout || !t || t.length <= 2) {
      setRootVar('--line-fit-scale', '1');
      return;
    }
    if (!fitMeasureCtx) {
      const mc = document.createElement('canvas');
      fitMeasureCtx = mc.getContext('2d');
    }
    if (!fitMeasureCtx) return;
    fitMeasureCtx.font = `${fw} ${fs}px ${stack}`;
    const textW = fitMeasureCtx.measureText(t).width + Math.max(0, t.length - 1) * ls;
    const availW = Math.max(240, winW - (has3d ? 156 : 68));
    const safeW = availW * (has3d ? 0.90 : 0.94);
    const scale = textW > safeW ? Math.max(0.74, Math.min(1, safeW / textW)) : 1;
    setRootVar('--line-fit-scale', scale === 1 ? '1' : scale.toFixed(3));
  }

  const c = $('snow');
  const ctx = c ? c.getContext('2d') : null;
  const flakes = c ? Array.from({ length: 18 }, () => ({
    x: Math.random(), y: Math.random(),
    r: 0.9 + Math.random() * 1.6,
    vy: 0.0008 + Math.random() * 0.0014,
    vx: (Math.random() - 0.5) * 0.0005,
    phase: Math.random() * Math.PI * 2,
    rot: Math.random() * Math.PI * 2,
    vrot: (Math.random() - 0.5) * 0.032,
    a: 0.14 + Math.random() * 0.32
  })) : [];

  function ensureRafRunning() {
    if (!rafId && !autoFadedState) {
      lastRafNow = performance.now();
      rafId = requestAnimationFrame(rafLoop);
    }
  }

  window.onLyricState = function (s) {
    if (!s || typeof s !== 'object') return;
    const nowPerf = performance.now();

    // Fast path for 32ms playback frames (time, sweep progress, audio peak, play state)
    if (s.fast === true) {
      const nextPlaying = s.isPlaying !== false;
      if (nextPlaying !== isPlayingState) {
        isPlayingState = nextPlaying;
        document.body.classList.toggle('paused', !isPlayingState);
        if (btnMediaPlay) btnMediaPlay.textContent = isPlayingState ? '⏸' : '▶';
      }
      if ('inInterlude' in s) {
        updateInterludeVisual(!!s.inInterlude, Number(s.interludeRemain) || 0);
      }
      if ('preSong' in s) {
        const nextPre = !!s.preSong;
        if (nextPre !== preSongState) {
          preSongState = nextPre;
          document.body.classList.toggle('pre-song', preSongState);
        }
      }

      if (currentAnim === 'still' && !spectrumEnabled) {
        targetAudio = 0;
        displayAudio = 0;
        hasRealBands = false;
      } else {
        targetAudio = Math.max(0, Math.min(1, Number(s.audioLevel) || 0));
        if (Array.isArray(s.bands) && s.bands.length === SPEC_BAR_COUNT) {
          for (let i = 0; i < SPEC_BAR_COUNT; i++) {
            targetBands[i] = Math.max(0.04, Math.min(1, Number(s.bands[i]) || 0.04));
          }
          hasRealBands = true;
        } else {
          hasRealBands = false;
        }
      }
      if (typeof s.songProgress === 'number' && songProgFillEl && showProgressLineState) {
        songProgressState = Math.max(0, Math.min(1, s.songProgress));
        songProgFillEl.style.transform = `scaleX(${songProgressState.toFixed(4)})`;
      }

      targetElapsed = typeof s.lineElapsed === 'number' ? s.lineElapsed : 0;
      targetElapsedAt = nowPerf;
      if (targetElapsed < displayElapsed - 0.45 || targetElapsed > displayElapsed + 1.2) {
        displayElapsed = targetElapsed;
      }

      const nextTarget = sweepKaraoke ? Math.max(0, Math.min(100, (s.progress ?? 1) * 100)) : 100;
      if (nextTarget < displaySweep - 8) {
        displaySweep = nextTarget;
      }
      targetSweep = nextTarget;
      if (!sweepKaraoke || currentAnim === 'still') {
        displaySweep = targetSweep;
        setRootVar('--sweep', displaySweep.toFixed(2) + '%');
      }

      const timer = $('timer');
      const tStr = s.timeText || '00:00';
      if (timer && tStr !== lastTimerText) {
        lastTimerText = tStr;
        timer.textContent = tStr;
      }
      ensureRafRunning();
      return;
    }

    // Full sync path (track change, line change, settings update, lock/fade toggle)
    setRootVar('--font-size', (s.fontSize || 36) + 'px');
    setRootVar('--sub-font-scale', String(Math.max(0.35, Math.min(0.70, Number(s.subFontScale) || 0.48))));
    setRootVar('--line-gap-scale', String(Math.max(0.60, Math.min(1.60, Number(s.lineGapScale) || 1.0))));

    const cf = s.customFontFile || "";
    const uf = (!cf && s.userFontFile) ? s.userFontFile : "";
    if (cf !== lastCustomFontFile) {
      lastCustomFontFile = cf;
      let fontTag = document.getElementById('user-custom-font');
      if (!fontTag) {
        fontTag = document.createElement('style');
        fontTag.id = 'user-custom-font';
        document.head.appendChild(fontTag);
      }
      fontTag.textContent = cf
        ? `@font-face { font-family: "SnowImportedFont"; src: url("https://snowlyrics.local/fonts/${encodeURIComponent(cf)}"); font-display: swap; }`
        : "";
    }
    if (uf !== lastUserFontFile) {
      lastUserFontFile = uf;
      let uTag = document.getElementById('user-local-font');
      if (!uTag) {
        uTag = document.createElement('style');
        uTag.id = 'user-local-font';
        document.head.appendChild(uTag);
      }
      uTag.textContent = uf
        ? `@font-face { font-family: "SnowUserLocalFont"; src: url("https://snowuserfonts.local/${uf.split('/').map(encodeURIComponent).join('/')}"); font-display: swap; }`
        : "";
    }
    const baseFontStack = resolveFontStack(s.fontFamily);
    const activeFontStack = cf
      ? `"SnowImportedFont", ${baseFontStack}`
      : (uf ? `"SnowUserLocalFont", ${baseFontStack}` : baseFontStack);
    setRootVar('--font-family', activeFontStack);
    setRootVar('--font-weight', String(s.fontWeight || 500));
    setRootVar('--letter-spacing', (s.letterSpacing ?? 1.0) + 'px');
    setRootVar('--glow-scale', String(s.glowScale ?? 1.0));
    setRootVar('--stage-opacity', String(s.opacity ?? 0.95));

    const speedKey = (s.motionSpeed || 'Normal').toLowerCase();
    motionSpeedMul = speedKey === 'slow' ? 1.6 : (speedKey === 'snappy' ? 0.55 : 1.0);
    setRootVar('--motion-speed', String(motionSpeedMul));

    const unsungAlpha = Math.max(0.20, Math.min(0.96, s.unsungOpacity ?? 0.72));
    const isLightAdapt = ((s.backdropAdapt || 'off').toLowerCase() !== 'off') && ((s.backdropTone || 'dark').toLowerCase() === 'light');
    useGrad = !!(s.useCustomColors && s.useGradient && s.customOn && s.customOnEnd);
    gradStartHex = s.customOn || '#F2F8FF';
    gradEndHex = useGrad ? s.customOnEnd : gradStartHex;

    if (s.useCustomColors) {
      if (s.customOn) setRootVar('--lyric-on', s.customOn);
      else removeRootVar('--lyric-on');
      setRootVar('--lyric-on-end', useGrad ? s.customOnEnd : (s.customOn || 'var(--lyric-on)'));
      const rawOffRgb = parseHexRgb(s.customOff || '#C4DEFA') || baseSkinOffRgb;
      const offRgb = isLightAdapt
        ? [
            Math.round(rawOffRgb[0] * 0.12 + 224),
            Math.round(rawOffRgb[1] * 0.12 + 224),
            Math.round(rawOffRgb[2] * 0.12 + 224)
          ]
        : [
            Math.round(rawOffRgb[0] * 0.65 + 89),
            Math.round(rawOffRgb[1] * 0.65 + 89),
            Math.round(rawOffRgb[2] * 0.65 + 89)
          ];
      const effAlpha = isLightAdapt ? Math.max(0.76, Math.min(0.96, unsungAlpha)) : Math.max(0.62, unsungAlpha);
      setRootVar('--lyric-off', `rgba(${offRgb[0]}, ${offRgb[1]}, ${offRgb[2]}, ${effAlpha.toFixed(2)})`);
      if (s.customGlow) setRootVar('--glow-color', s.customGlow);
      else removeRootVar('--glow-color');
    } else {
      removeRootVar('--lyric-on');
      removeRootVar('--lyric-on-end');
      if (isLightAdapt) {
        // Pure soft mist-white on bright daylight skies avoids muddy grey cast
        const lightAlpha = Math.max(0.76, Math.min(0.96, unsungAlpha));
        setRootVar('--lyric-off', `rgba(255, 255, 255, ${lightAlpha.toFixed(2)})`);
      } else {
        const brightOff = [
          Math.round(baseSkinOffRgb[0] * 0.70 + 76),
          Math.round(baseSkinOffRgb[1] * 0.70 + 76),
          Math.round(baseSkinOffRgb[2] * 0.70 + 76)
        ];
        const darkAlpha = Math.max(0.62, unsungAlpha);
        setRootVar('--lyric-off', `rgba(${brightOff[0]}, ${brightOff[1]}, ${brightOff[2]}, ${darkAlpha.toFixed(2)})`);
      }
      removeRootVar('--glow-color');
    }

    const nextPreSong = !!s.preSong;
    if (nextPreSong !== preSongState) {
      preSongState = nextPreSong;
      document.body.classList.toggle('pre-song', preSongState);
    }

    const nextPlaying = s.isPlaying !== false;
    if (nextPlaying !== isPlayingState) {
      isPlayingState = nextPlaying;
      document.body.classList.toggle('paused', !isPlayingState);
      if (btnMediaPlay) btnMediaPlay.textContent = isPlayingState ? '⏸' : '▶';
    }
    const nextLocked = !!s.locked;
    if (nextLocked !== lockedState) {
      lockedState = nextLocked;
      document.body.classList.toggle('locked', lockedState);
    }
    const nextLockedHoverFade = !!(s.lockedHoverFade && lockedState);
    if (nextLockedHoverFade !== lockedHoverFadeState) {
      lockedHoverFadeState = nextLockedHoverFade;
      document.body.classList.toggle('locked-hover-fade', lockedHoverFadeState);
    }
    const nextTempAlt = !!s.tempAltDrag;
    if (nextTempAlt !== tempAltDragState) {
      tempAltDragState = nextTempAlt;
      document.body.classList.toggle('temp-alt-drag', tempAltDragState);
    }
    if (s.duetActive) {
      setBodyData('voice', String(s.voicePart || 0));
    } else if ('voice' in bodyDataCache) {
      delete bodyDataCache.voice;
      delete document.body.dataset.voice;
    }
    const nextAutoFaded = !!s.autoFaded;
    if (nextAutoFaded !== autoFadedState) {
      autoFadedState = nextAutoFaded;
      document.body.classList.toggle('auto-faded', autoFadedState);
    }
    if ((lockedState || autoFadedState) && hoveringState) {
      hoveringState = false;
      document.body.classList.remove('hovering');
    }

    currentAnim = (s.animStyle || 'RiseFade').toLowerCase();
    setBodyData('anim', currentAnim);
    setBodyData('align', (s.textAlign || 'Center').toLowerCase());
    setBodyData('shadow', (s.shadowStyle || 'Soft').toLowerCase());

    const ty = Number(s.tiltY) || 0;
    const tx = Number(s.tiltX) || 0;
    const tz = Number(s.tiltZ) || 0;
    if (!tiltDrag) {
      curTiltY = ty;
      curTiltX = tx;
      curTiltZ = tz;
    }
    const tiltKey = `${ty.toFixed(1)}|${tx.toFixed(1)}|${tz.toFixed(1)}`;
    if (tiltKey !== lastTiltKey) {
      lastTiltKey = tiltKey;
      const has3d = Math.abs(ty) > 0.05 || Math.abs(tx) > 0.05 || Math.abs(tz) > 0.05;
      document.body.classList.toggle('has-3d', has3d);
      setRootVar('--tilt-y', ty.toFixed(1) + 'deg');
      setRootVar('--tilt-x', tx.toFixed(1) + 'deg');
      setRootVar('--tilt-z', tz.toFixed(1) + 'deg');
      requestAnimationFrame(reportStageBounds);
    }

    const nextHalo = !!s.ambientHalo;
    if (nextHalo !== ambientHaloState) {
      ambientHaloState = nextHalo;
      document.body.classList.toggle('ambient-halo', ambientHaloState);
    }
    const nextGuide3d = !!s.show3dGuide;
    if (nextGuide3d !== guide3dState) {
      guide3dState = nextGuide3d;
      document.body.classList.toggle('show-3d-guide', guide3dState);
    }

    const nextStyle = String(s.shadow3dStyle || (s.enable3dShadow === false ? 'off' : 'float')).toLowerCase();
    const castOn = nextStyle !== 'off';
    if (nextStyle !== shadow3dStyle || castOn !== cast3dState) {
      shadow3dStyle = nextStyle;
      cast3dState = castOn;
      setBodyData('shadow3d', shadow3dStyle);
      document.body.classList.toggle('cast-3d', cast3dState);
      requestAnimationFrame(reportStageBounds);
    }
    if (btnShadowCycle) {
      const sMap = { float: '投影:悬浮', extrude: '投影:浮雕', floor: '投影:长影', mirror: '投影:倒影', chroma: '投影:色散', off: '投影:关' };
      btnShadowCycle.textContent = sMap[shadow3dStyle] || '投影:悬浮';
    }
    if (castOn) {
      const depth = Math.max(0.2, Math.min(2.2, Number(s.shadow3dDepth) || 1.0));
      const fSize = Number(s.fontSize) || 36;
      const castKey = `${shadow3dStyle}|${ty.toFixed(1)}|${tx.toFixed(1)}|${depth.toFixed(2)}|${fSize.toFixed(0)}`;
      if (castKey !== lastCastKey) {
        lastCastKey = castKey;
        const castX = Math.max(-11.0, Math.min(11.0, (-ty * 0.30))) * depth;
        const castY = (8.0 + Math.max(-3.0, Math.min(4.0, tx * 0.22))) * depth;
        const castBlur = Math.min(7.2, 3.4 + Math.abs(ty) * 0.05 + Math.max(0, depth - 0.8) * 1.6);
        setRootVar('--cast-x', castX.toFixed(1) + 'px');
        setRootVar('--cast-y', castY.toFixed(1) + 'px');
        setRootVar('--cast-blur', castBlur.toFixed(1) + 'px');
        setRootVar('--cast-far-x', (castX * 1.35).toFixed(1) + 'px');
        setRootVar('--cast-far-y', (castY * 1.35).toFixed(1) + 'px');
        setRootVar('--cast-far-blur', (castBlur * 2.2).toFixed(1) + 'px');

        const sizeScale = Math.max(0.85, Math.min(1.35, fSize / 38));
        const dirX = Math.abs(ty) < 3 ? 0.72 : Math.max(-1.15, Math.min(1.15, -ty * 0.048));
        const dirY = 0.82 + Math.max(-0.25, Math.min(0.35, tx * 0.022));
        const extScale = (0.42 + 0.52 * depth) * sizeScale;
        setRootVar('--ext-dx', (dirX * extScale).toFixed(2) + 'px');
        setRootVar('--ext-dy', (dirY * extScale).toFixed(2) + 'px');

        const floorSkew = Math.abs(ty) < 3 ? 18 : Math.max(-24, Math.min(24, -ty * 0.72));
        const floorScaleY = -0.46 - 0.14 * depth;
        const floorAlpha = Math.min(0.76, 0.38 + 0.20 * depth);
        const floorBlur = 0.8 + 0.55 * depth;
        setRootVar('--floor-skew', floorSkew.toFixed(1) + 'deg');
        setRootVar('--floor-scale-y', floorScaleY.toFixed(3));
        setRootVar('--floor-alpha', floorAlpha.toFixed(2));
        setRootVar('--floor-blur', floorBlur.toFixed(1) + 'px');

        const mirrorGap = 2.0 + 1.5 * depth;
        const mirrorScaleY = -0.48 - 0.12 * depth;
        const mirrorOpacity = Math.min(0.76, 0.34 + 0.22 * depth);
        const mirrorBlur = 0.5 + 0.40 * depth;
        setRootVar('--mirror-gap', mirrorGap.toFixed(1) + 'px');
        setRootVar('--mirror-scale-y', mirrorScaleY.toFixed(3));
        setRootVar('--mirror-opacity', mirrorOpacity.toFixed(2));
        setRootVar('--mirror-blur', mirrorBlur.toFixed(1) + 'px');

        const chromaX = (2.2 + Math.min(2.0, Math.abs(ty) * 0.08)) * depth;
        const chromaY = (1.0 + Math.max(0, tx * 0.05)) * depth;
        setRootVar('--chroma-x', chromaX.toFixed(1) + 'px');
        setRootVar('--chroma-y', chromaY.toFixed(1) + 'px');
        setRootVar('--chroma-blur', '0.8px');
      }
    }

    const adaptMode = (s.backdropAdapt || 'off').toLowerCase();
    if (btnAdaptCycle) {
      btnAdaptCycle.textContent = adaptMode === 'album'
        ? '壁纸:封面'
        : (adaptMode === 'harmony' ? '壁纸:全彩' : (adaptMode === 'contrast' ? '壁纸:对比' : '壁纸:关'));
    }
    const bdTone = (s.backdropTone || 'dark').toLowerCase();
    const bdRgb = s.backdropRgb || '64,148,226';
    const bdShadowRgb = s.backdropShadowRgb || '14,34,64';
    const albumFlag = s.albumHasColors ? 1 : 0;
    const albumOn = s.albumOn || '';
    const albumEnd = s.albumEnd || '';
    const albumGlow = s.albumGlow || '';
    const albumPrgb = s.albumParticleRgb || '';
    const bdKey = `${adaptMode}|${bdTone}|${bdRgb}|${bdShadowRgb}|${s.useCustomColors ? 1 : 0}|${s.customGlow || ''}|${albumFlag}|${albumOn}|${albumEnd}|${albumGlow}`;
    if (bdKey !== lastBackdropKey) {
      lastBackdropKey = bdKey;
      if (adaptMode === 'contrast' || adaptMode === 'harmony' || adaptMode === 'album') {
        setBodyData('backdrop', bdTone);
        setRootVar('--backdrop-rgb', bdRgb);
        setRootVar('--backdrop-shadow-rgb', bdShadowRgb);
        const sParts = bdShadowRgb.split(',').map(n => Math.max(0, Math.min(255, parseInt(n, 10) || 0)));
        if (sParts.length === 3) {
          setRootVar('--backdrop-extrude-dark-rgb', `${Math.round(sParts[0] * 0.58)}, ${Math.round(sParts[1] * 0.58)}, ${Math.round(sParts[2] * 0.58)}`);
        }
        setRootVar('--halo-rgb', bdShadowRgb);
        if (adaptMode === 'album') {
          if (albumFlag && albumOn && albumEnd) {
            setRootVar('--lyric-on', albumOn);
            setRootVar('--lyric-on-end', albumEnd);
            if (albumGlow) setRootVar('--glow-color', albumGlow);
            if (albumPrgb) {
              setRootVar('--particle-rgb', albumPrgb);
              cachedRgb = albumPrgb;
            }
            gradStartHex = albumOn;
            gradEndHex = albumEnd;
            useGrad = true;
          } else {
            removeRootVar('--particle-rgb');
            cachedRgb = baseParticleRgbStr;
          }
        } else if (adaptMode === 'harmony') {
          const parts = bdRgb.split(',').map(n => Math.max(0, Math.min(255, parseInt(n, 10) || 0)));
          if (parts.length === 3) {
            if (!s.useCustomColors || !s.customGlow) {
              const isLightBd = bdTone === 'light';
              const hr = isLightBd
                ? Math.min(255, Math.round(parts[0] * 0.65 + 80))
                : Math.min(255, Math.round(parts[0] * 0.78 + 46));
              const hg = isLightBd
                ? Math.min(255, Math.round(parts[1] * 0.65 + 80))
                : Math.min(255, Math.round(parts[1] * 0.78 + 50));
              const hb = isLightBd
                ? Math.min(255, Math.round(parts[2] * 0.65 + 80))
                : Math.min(255, Math.round(parts[2] * 0.78 + 54));
              setRootVar('--glow-color', `rgba(${hr}, ${hg}, ${hb}, ${isLightBd ? '0.42' : '0.78'})`);
            }
            const pr = Math.min(255, Math.round(parts[0] * 0.45 + 140));
            const pg = Math.min(255, Math.round(parts[1] * 0.45 + 140));
            const pb = Math.min(255, Math.round(parts[2] * 0.45 + 140));
            const prStr = `${pr}, ${pg}, ${pb}`;
            setRootVar('--particle-rgb', prStr);
            cachedRgb = prStr;
          }
        } else {
          if (s.useCustomColors && s.customGlow) setRootVar('--glow-color', s.customGlow);
          else removeRootVar('--glow-color');
          removeRootVar('--particle-rgb');
          cachedRgb = baseParticleRgbStr;
        }
      } else {
        if ('backdrop' in bodyDataCache) {
          delete bodyDataCache.backdrop;
          delete document.body.dataset.backdrop;
        }
        removeRootVar('--backdrop-rgb');
        removeRootVar('--backdrop-shadow-rgb');
        removeRootVar('--backdrop-extrude-dark-rgb');
        removeRootVar('--halo-rgb');
        removeRootVar('--particle-rgb');
        cachedRgb = baseParticleRgbStr;
      }
    } else if (adaptMode === 'album' && albumFlag && albumOn && albumEnd) {
      setRootVar('--lyric-on', albumOn);
      setRootVar('--lyric-on-end', albumEnd);
      if (albumGlow) setRootVar('--glow-color', albumGlow);
      gradStartHex = albumOn;
      gradEndHex = albumEnd;
      useGrad = true;
    }

    audioReactiveEnabled = !!s.enableAudioReactive;
    spectrumEnabled = !!s.enableSpectrumBar;
    if (spectrumEl) {
      spectrumEl.classList.toggle('hidden', !spectrumEnabled);
    }
    const nextDisplayMode = String(s.displayMode || 'stage').toLowerCase();
    if (nextDisplayMode !== displayModeState) {
      displayModeState = nextDisplayMode;
      document.body.classList.toggle('mode-capsule', displayModeState === 'capsule');
      requestAnimationFrame(reportStageBounds);
    }
    const nextShowProg = !!s.showProgressLine;
    if (nextShowProg !== showProgressLineState) {
      showProgressLineState = nextShowProg;
      if (songProgEl) songProgEl.classList.toggle('hidden', !showProgressLineState);
      requestAnimationFrame(reportStageBounds);
    }
    if (typeof s.songProgress === 'number' && songProgFillEl) {
      songProgressState = Math.max(0, Math.min(1, s.songProgress));
      songProgFillEl.style.transform = `scaleX(${songProgressState.toFixed(4)})`;
    }
    if (!audioReactiveEnabled || currentAnim === 'still') {
      setRootVar('--audio-pulse', '0');
    }
    if (currentAnim === 'still' && !spectrumEnabled) {
      targetAudio = 0;
      displayAudio = 0;
      hasRealBands = false;
    } else {
      targetAudio = Math.max(0, Math.min(1, Number(s.audioLevel) || 0));
      if (Array.isArray(s.bands) && s.bands.length === SPEC_BAR_COUNT) {
        for (let i = 0; i < SPEC_BAR_COUNT; i++) {
          targetBands[i] = Math.max(0.04, Math.min(1, Number(s.bands[i]) || 0.04));
        }
        hasRealBands = true;
      } else {
        hasRealBands = false;
      }
    }

    let diyStyle = document.getElementById('user-diy-css');
    if (!diyStyle) {
      diyStyle = document.createElement('style');
      diyStyle.id = 'user-diy-css';
      document.head.appendChild(diyStyle);
    }
    const cssText = s.customCss || '';
    if (diyStyle.textContent !== cssText) {
      diyStyle.textContent = cssText;
      cachedRgb = getComputedStyle(document.documentElement).getPropertyValue('--particle-rgb').trim() || cachedRgb;
    }

    const layout = (s.lyricLayout || 'Dual').toLowerCase();
    isVerticalLayout = (layout === 'vertical');
    document.body.classList.toggle('layout-vertical', isVerticalLayout);
    const showPrevEffective = !!s.showPrev;
    const showNextEffective = !!s.showNext;

    showCoverArtState = !!s.showCoverArt;
    coverStyleState = String(s.coverStyle || 'vinyl').toLowerCase() === 'rounded' ? 'rounded' : 'vinyl';
    if (typeof s.coverUri === 'string') {
      coverUriState = s.coverUri;
    }

    const nextParticleStyle = String(s.particleStyle || 'snow').toLowerCase();
    if (nextParticleStyle !== particleStyle) {
      particleStyle = nextParticleStyle;
    }

    const nextParticles = s.enableParticles !== false;
    const snowCanvas = $('snow');
    if (snowCanvas && nextParticles !== particlesEnabled) {
      particlesEnabled = nextParticles;
      snowCanvas.style.display = particlesEnabled ? 'block' : 'none';
      if (!particlesEnabled && ctx) ctx.clearRect(0, 0, snowCanvas.width, snowCanvas.height);
    } else {
      particlesEnabled = nextParticles;
    }

    const retriggerList = [];

    const metaEl = $('meta');
    let showMetaNow = false;
    if (metaEl) {
      const mText = s.meta || '';
      const metaChanged = mText !== lastMeta;
      if (metaChanged) {
        lastMeta = mText;
        metaEl.textContent = mText;
        if (mText) metaFlashUntil = Date.now() + 3500;
      }
      showMetaNow = !!(s.showMeta && mText && (layout !== 'single' || Date.now() < metaFlashUntil));
      if (showMetaNow !== lastMetaVisible) {
        lastMetaVisible = showMetaNow;
        metaEl.classList.toggle('hidden', !showMetaNow);
      }
      if (metaChanged && mText && showMetaNow && currentAnim !== 'still') {
        retriggerList.push([metaEl, 'meta-reveal']);
        if (metaRowEl) retriggerList.push([metaRowEl, 'track-flash']);
      }
    }
    const showCoverNow = !!(showCoverArtState && coverUriState);
    if (coverBadgeEl) {
      const covKey = `${showCoverNow ? 1 : 0}|${coverStyleState}|${coverUriState}`;
      if (covKey !== lastCoverKey) {
        lastCoverKey = covKey;
        coverBadgeEl.classList.toggle('hidden', !showCoverNow);
        coverBadgeEl.classList.toggle('vinyl', coverStyleState === 'vinyl');
        coverBadgeEl.classList.toggle('rounded', coverStyleState === 'rounded');
        if (coverImgEl) {
          if (coverUriState) {
            if (coverImgEl.getAttribute('src') !== coverUriState) {
              coverImgEl.src = coverUriState;
            }
          } else {
            coverImgEl.removeAttribute('src');
          }
        }
      }
    }
    if (metaRowEl) {
      metaRowEl.classList.toggle('hidden', !showMetaNow && !showCoverNow);
    }

    const cur = s.current || '等待播放音乐...';
    const curText = $('currentText');
    const curWrap = $('currentWrap');
    const lineChanged = !!(curText && cur !== lastLine);

    const nextWordLift = s.enableWordLift !== false;
    const nextKaraoke = !!s.karaokeSweep;
    const gradKey = `${useGrad}|${gradStartHex}|${gradEndHex}`;
    const modeChanged = (nextWordLift !== wordLiftEnabled) || (nextKaraoke !== sweepKaraoke) || (gradKey !== lastGradKey);
    lastGradKey = gradKey;
    wordLiftEnabled = nextWordLift;
    sweepKaraoke = nextKaraoke;

    const hasWordsArray = Array.isArray(s.words);
    const wordsKey = (hasWordsArray && s.words.length > 0)
      ? `${cur}|${s.words.length}|${s.words[0].o}|${s.words[s.words.length - 1].o}`
      : "";
    const wordsActuallyChanged = hasWordsArray && (wordsKey !== lastWordsKey);

    if (lineChanged || wordsActuallyChanged) {
      if (hasWordsArray) {
        lastWordsKey = wordsKey;
        activeWords = s.words.map(w => ({
          o: Number(w.o) || 0,
          d: Math.max(0.04, Number(w.d) || 0.2),
          t: String(w.t || ''),
          el: null,
          _k: '',
          _st: 0,
          y: 0, vy: 0, sc: 1, vs: 0, bloom: 0
        }));
      } else {
        lastWordsKey = "";
        activeWords = [];
      }
    }

    if (lineChanged) {
      const prevCur = lastLine;
      const prevWordMode = hasWordEls;
      lastLine = cur;
      if (prevCur && curWrap) {
        spawnExitGhost(curWrap, prevCur, prevWordMode);
      }
      rebuildWordDom(curText, cur);
      if (curWrap && currentAnim !== 'still') {
        retriggerList.push([curText, 'enter']);
        if (curShadowEl && (!hasWordEls || !wordLiftEnabled)) {
          retriggerList.push([curShadowEl, 'enter']);
        }
        if (curReflectEl && (shadow3dStyle === 'floor' || shadow3dStyle === 'mirror') && cur) {
          retriggerList.push([curReflectEl, 'reflect-enter']);
        }
      }
      const initPct = Math.max(0, Math.min(100, (s.progress ?? 0) * 100));
      displaySweep = sweepKaraoke ? initPct : 100;
      displayElapsed = typeof s.lineElapsed === 'number' ? s.lineElapsed : 0;
    } else if (wordsActuallyChanged || modeChanged) {
      rebuildWordDom(curText, cur);
    }
    updateLineAutoFit(cur, s.fontSize || 36, s.fontWeight || 500, activeFontStack, s.letterSpacing ?? 1.0);
    syncReflectEl(cur);

    targetElapsed = typeof s.lineElapsed === 'number' ? s.lineElapsed : 0;
    targetElapsedAt = nowPerf;
    if (targetElapsed < displayElapsed - 0.45 || targetElapsed > displayElapsed + 1.2) {
      displayElapsed = targetElapsed;
    }

    if (romajiEl) {
      const rText = s.showRomaji ? (s.romaji || '') : '';
      const rChanged = rText !== lastRomaji;
      if (rChanged) {
        lastRomaji = rText;
        romajiEl.textContent = rText;
        romajiEl.classList.toggle('hidden', !rText);
      }
      if ((rChanged || lineChanged) && rText && currentAnim !== 'still') {
        retriggerList.push([romajiEl, 'stagger-in']);
      }
    }

    const prev = $('prev');
    if (prev) {
      const pText = showPrevEffective ? (s.prev || '') : '';
      const pChanged = pText !== lastPrev;
      if (pChanged) {
        lastPrev = pText;
        prev.textContent = pText;
        prev.classList.toggle('hidden', !pText);
      }
      if ((pChanged || lineChanged) && pText && currentAnim !== 'still') {
        retriggerList.push([prev, 'stagger-in']);
      }
    }

    const trans = $('trans');
    if (trans) {
      const tText = s.showTrans ? (s.translation || '') : '';
      const tChanged = tText !== lastTrans;
      if (tChanged) {
        lastTrans = tText;
        trans.textContent = tText;
        trans.classList.toggle('hidden', !tText);
      }
      if ((tChanged || lineChanged) && tText && currentAnim !== 'still') {
        retriggerList.push([trans, 'stagger-in']);
      }
    }

    const next = $('next');
    if (next) {
      const nText = showNextEffective ? (s.next || '') : '';
      const nChanged = nText !== lastNext;
      if (nChanged) {
        lastNext = nText;
        next.textContent = nText;
        next.classList.toggle('hidden', !nText);
      }
      if ((nChanged || lineChanged) && nText && currentAnim !== 'still') {
        retriggerList.push([next, 'stagger-in']);
      }
    }

    // Batch all animation retriggers with a single layout reflow
    if (retriggerList.length > 0) {
      for (let i = 0; i < retriggerList.length; i++) {
        retriggerList[i][0].classList.remove(retriggerList[i][1]);
      }
      void (stage ? stage.offsetWidth : document.body.offsetWidth);
      for (let i = 0; i < retriggerList.length; i++) {
        retriggerList[i][0].classList.add(retriggerList[i][1]);
      }
    }

    const nextTarget = sweepKaraoke ? Math.max(0, Math.min(100, (s.progress ?? 1) * 100)) : 100;
    if (nextTarget < displaySweep - 8) {
      displaySweep = nextTarget;
    }
    targetSweep = nextTarget;
    if (!sweepKaraoke || currentAnim === 'still') {
      displaySweep = targetSweep;
      setRootVar('--sweep', displaySweep.toFixed(2) + '%');
    }

    updateInterludeVisual(!!s.inInterlude, Number(s.interludeRemain) || 0);
    if (btnClearOffset) {
      const offVal = Number(s.offsetSec) || 0;
      if (Math.abs(offVal) >= 0.05) {
        btnClearOffset.textContent = `偏移${offVal > 0 ? '+' : ''}${offVal.toFixed(1)}s ×`;
        btnClearOffset.classList.remove('hidden');
      } else {
        btnClearOffset.classList.add('hidden');
      }
    }

    const timer = $('timer');
    const tStr = s.timeText || '00:00';
    if (timer && tStr !== lastTimerText) {
      lastTimerText = tStr;
      timer.textContent = tStr;
    }

    ensureRafRunning();
  };

  let toastEl = $('snowToast');
  if (!toastEl && document.body) {
    toastEl = document.createElement('div');
    toastEl.id = 'snowToast';
    toastEl.className = 'snow-toast';
    toastEl.setAttribute('aria-live', 'polite');
    document.body.appendChild(toastEl);
  }
  let toastTimer = 0;
  window.showSnowToast = function (msg) {
    if (!toastEl || !msg) return;
    toastEl.textContent = String(msg);
    toastEl.classList.add('visible');
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(() => {
      toastEl.classList.remove('visible');
      toastTimer = 0;
    }, 1750);
  };

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', function (e) {
      if (e && e.data && typeof e.data === 'object') {
        if (typeof e.data.toast === 'string') {
          window.showSnowToast(e.data.toast);
        } else if (typeof e.data.hover === 'boolean') {
          const nextHover = e.data.hover && !lockedState && !autoFadedState;
          if (nextHover !== hoveringState) {
            hoveringState = nextHover;
            document.body.classList.toggle('hovering', hoveringState);
          }
        } else if (!e.data.action) {
          window.onLyricState(e.data);
        }
      }
    });
  }

  function rafLoop(now) {
    const dt = Math.min(0.05, Math.max(0, (now - lastRafNow) / 1000));
    lastRafNow = now;
    let anyWordAnimating = false;

    // 1. Per-word precise sweep (decoupled from physical lift/bounce when wordLiftEnabled is false)
    if (sweepKaraoke && hasWordEls) {
      const liveTarget = targetElapsed + (isPlayingState ? Math.min(0.25, (now - targetElapsedAt) / 1000) : 0);
      const alphaWord = 1 - Math.exp(-20 * dt);
      displayElapsed += (liveTarget - displayElapsed) * alphaWord;
      const isStill = currentAnim === 'still';
      const allowLift = wordLiftEnabled && !isStill;
      const isMonet = currentAnim === 'foliamonet';
      const isLumiere = currentAnim === 'folialumiere';
      const isDiorama = currentAnim === 'foliadiorama';
      const sdt = Math.min(0.033, dt);
      const kY = isMonet ? 173.2 : (isLumiere ? 210 : (isDiorama ? 260 : 250));
      const cY = isMonet ? 34.1 : (isLumiere ? 24 : (isDiorama ? 21 : 20));
      const kS = isMonet ? 192.3 : (isLumiere ? 220 : (isDiorama ? 240 : 230));
      const cS = isMonet ? 38.5 : (isLumiere ? 24 : 20);
      const alphaBloom = 1 - Math.exp(-11 * dt);
      if (isPlayingState) anyWordAnimating = true;

      for (let i = 0; i < activeWords.length; i++) {
        const w = activeWords[i];
        if (!w.el) continue;
        let p = 0, targetY = 0, targetSc = 1, targetBloom = 0;
        let nextSt = 0;
        const endT = w.o + w.d;
        let frac = 0;

        if (displayElapsed <= w.o) {
          nextSt = 0;
        } else if (displayElapsed >= endT) {
          nextSt = 2;
          p = 100;
          const postAge = displayElapsed - endT;
          if (!allowLift) {
            targetBloom = isStill ? 0.14 : Math.max(0.10, 0.34 * Math.exp(-postAge * 2.4));
          } else if (isMonet) {
            const dur = Math.max(0.001, w.d);
            const riseDur = dur * 1.18;
            const ageFromStart = displayElapsed - w.o;
            if (ageFromStart <= riseDur) {
              const u = Math.max(0, Math.min(1, ageFromStart / riseDur));
              targetBloom = u * u * (3 - 2 * u) * 0.92;
            } else {
              const fallDur = 1.05;
              const c = 1 - Math.max(0, Math.min(1, (ageFromStart - riseDur) / fallDur));
              targetBloom = c * c * (3 - 2 * c) * 0.92;
            }
          } else if (isLumiere) {
            targetBloom = Math.max(0.18, 0.62 * Math.exp(-postAge * 1.45));
          } else {
            targetBloom = Math.max(0.14, 0.36 * Math.exp(-postAge * 2.8));
          }
        } else {
          nextSt = 1;
          frac = (displayElapsed - w.o) / Math.max(0.001, w.d);
          p = frac * 100;
          const arc = Math.sin(frac * Math.PI);
          if (!allowLift) {
            targetY = 0;
            targetSc = 1;
            targetBloom = isStill ? 0.14 : (0.36 + 0.28 * arc);
          } else if (isMonet) {
            targetY = -2.8 * arc - 0.5 * frac;
            targetSc = 1 + 0.045 * arc;
            const dur = Math.max(0.001, w.d);
            const riseDur = dur * 1.18;
            const u = Math.max(0, Math.min(1, (displayElapsed - w.o) / riseDur));
            targetBloom = Math.min(0.95, u * u * (3 - 2 * u) * (0.82 + displayAudio * 0.25));
          } else if (isLumiere) {
            targetY = -3.4 * arc - 0.55 * frac;
            targetSc = 1 + 0.052 * arc;
            targetBloom = Math.min(1.0, (0.62 + 0.36 * arc) * (1 + displayAudio * 0.25));
          } else if (isDiorama) {
            targetY = -3.0 * arc - 0.5 * frac - displayAudio * 3.8;
            targetSc = 1 + 0.044 * arc + displayAudio * 0.055;
            targetBloom = Math.min(1.0, (0.50 + 0.42 * arc) * (1 + displayAudio * 0.35));
          } else {
            targetY = -3.2 * arc - 0.65 * frac;
            targetSc = 1 + 0.048 * arc;
            targetBloom = (w.d >= 0.75)
              ? Math.min(1.0, (0.55 + 0.35 * (0.5 + 0.5 * Math.sin(displayElapsed * 7.2))) * (1 + displayAudio * 0.35))
              : Math.min(0.92, (0.46 + 0.36 * arc) * (1 + displayAudio * 0.25));
          }
        }

        if (w._st !== nextSt) {
          w._st = nextSt;
          w.el.classList.toggle('singing', nextSt === 1);
          w.el.classList.toggle('sung', nextSt === 2);
        }
        if (allowLift && isDiorama && !w.soulFired && ((nextSt === 1 && frac >= 0.65) || nextSt === 2)) {
          w.soulFired = true;
          w.el.classList.add('soul-burst');
        }

        if (!allowLift) {
          w.x = 0; w.vx = 0; w.y = 0; w.vy = 0; w.sc = 1; w.vs = 0;
          w.bloom = isStill ? targetBloom : ((w.bloom || 0) + (targetBloom - (w.bloom || 0)) * alphaBloom);
          if (!anyWordAnimating && !isStill && Math.abs(w.bloom - targetBloom) > 0.01) {
            anyWordAnimating = true;
          }
        } else {
          const ax = -kY * (w.x || 0) - cY * (w.vx || 0);
          w.vx = (w.vx || 0) + ax * sdt;
          w.x = (w.x || 0) + w.vx * sdt;
          const ay = -kY * (w.y - targetY) - cY * w.vy;
          w.vy += ay * sdt;
          w.y += w.vy * sdt;
          const aS = -kS * (w.sc - targetSc) - cS * w.vs;
          w.vs += aS * sdt;
          w.sc += w.vs * sdt;
          w.bloom = (w.bloom || 0) + (targetBloom - (w.bloom || 0)) * alphaBloom;
          if (!anyWordAnimating && (Math.abs(w.x) > 0.04 || Math.abs(w.vx) > 0.05 || Math.abs(w.y - targetY) > 0.04 || Math.abs(w.vy) > 0.05 || Math.abs(w.sc - targetSc) > 0.002 || Math.abs(w.bloom - targetBloom) > 0.01)) {
            anyWordAnimating = true;
          }
        }

        const stKey = allowLift
          ? `${p.toFixed(1)}|${(w.x || 0).toFixed(2)}|${w.y.toFixed(2)}|${w.sc.toFixed(3)}|${w.bloom.toFixed(2)}`
          : `${p.toFixed(1)}|${w.bloom.toFixed(2)}`;
        if (w._k !== stKey) {
          w._k = stKey;
          const st = w.el.style;
          if (nextSt === 1) st.setProperty('--w-sweep', p.toFixed(1) + '%');
          if (allowLift) {
            if (isLumiere || Math.abs(w.x || 0) > 0.04) st.setProperty('--w-x', (w.x || 0).toFixed(2) + 'px');
            st.setProperty('--w-lift', w.y.toFixed(2) + 'px');
            st.setProperty('--w-scale', w.sc.toFixed(3));
          }
          st.setProperty('--w-bloom', w.bloom.toFixed(2));
        }
      }
    } else if (sweepKaraoke && currentAnim !== 'still') {
      const diff = targetSweep - displaySweep;
      if (Math.abs(diff) > 0.04) {
        const alphaSweep = 1 - Math.exp(-16 * dt);
        displaySweep += diff * alphaSweep;
        setRootVar('--sweep', displaySweep.toFixed(2) + '%');
      } else if (diff !== 0) {
        displaySweep = targetSweep;
        setRootVar('--sweep', displaySweep.toFixed(2) + '%');
      }
    }

    // 1.5 Smooth WASAPI audio-reactive pulse & minimal spectrum bar
    let audioActive = false;
    if (audioReactiveEnabled || spectrumEnabled) {
      const aDiff = targetAudio - displayAudio;
      if (Math.abs(aDiff) > 0.004) {
        const alphaAudio = 1 - Math.exp(-(aDiff > 0 ? 22 : 10) * dt);
        displayAudio += aDiff * alphaAudio;
        audioActive = true;
      } else if (displayAudio !== targetAudio) {
        displayAudio = targetAudio;
      }
      if (audioReactiveEnabled && currentAnim !== 'still' && (hasWordEls || inInterludeState || (c && particlesEnabled))) {
        setRootVar('--audio-pulse', displayAudio.toFixed(3));
      }
    }

    let spectrumActive = false;
    if (spectrumEnabled && spectrumEl && specCols.length === SPEC_BAR_COUNT && !autoFadedState) {
      const beat = isPlayingState ? Math.max(0, targetAudio - displayAudio) * 2.2 : 0;
      if (isPlayingState) {
        specPhase += dt * (2.6 + displayAudio * 5.2);
      }
      const rateUp = 1 - Math.exp(-26 * dt);
      const rateDown = 1 - Math.exp(-12 * dt);
      for (let i = 0; i < SPEC_BAR_COUNT; i++) {
        let targetH = 0.06;
        if (isPlayingState) {
          if (hasRealBands) {
            targetH = targetBands[i];
          } else {
            const env = Math.sin(((i + 0.5) / SPEC_BAR_COUNT) * Math.PI);
            const wave = 0.54 + 0.46 * Math.sin(specPhase * (1.05 + (i % 5) * 0.24) + i * 0.62);
            targetH = Math.min(1, Math.max(0.06, (0.08 + displayAudio * 0.94 + beat * 0.34) * (0.42 + 0.58 * env) * wave));
          }
        }
        const diffH = targetH - specBars[i];
        if (Math.abs(diffH) > 0.004) {
          specBars[i] += diffH * (diffH > 0 ? rateUp : rateDown);
          specCols[i].style.transform = `scaleY(${specBars[i].toFixed(3)})`;
          spectrumActive = true;
        } else if (specBars[i] !== targetH) {
          specBars[i] = targetH;
          specCols[i].style.transform = `scaleY(${targetH.toFixed(3)})`;
        }
        if (isPlayingState) spectrumActive = true;
      }
    }

    // 2. Ambient particles (active during playback when not auto-faded)
    const particlesActive = !!(c && ctx && particlesEnabled && isPlayingState && !autoFadedState);
    if (particlesActive) {
      const dpr = Math.min(2.5, window.devicePixelRatio || 1);
      const targetW = Math.max(1, Math.round(window.innerWidth * dpr));
      const targetH = Math.max(1, Math.round(window.innerHeight * dpr));
      if (c.width !== targetW || c.height !== targetH) {
        c.width = targetW;
        c.height = targetH;
      }
      ctx.clearRect(0, 0, c.width, c.height);
      const moodBoost = displayAudio > 0.35 ? (1 + (displayAudio - 0.35) * 1.45) : (0.78 + displayAudio * 0.6);
      const isLumiereAnim = currentAnim === 'folialumiere';
      const activePStyle = isLumiereAnim && particleStyle === 'snow' ? 'firefly' : particleStyle;
      const isLightBd = document.body.dataset.backdrop === 'light';
      const particleRgb = activePStyle === 'firefly'
        ? '255, 232, 133'
        : (activePStyle === 'sakura'
          ? '255, 198, 222'
          : (activePStyle === 'sunbeam'
            ? (isLightBd ? '255, 255, 255' : '226, 244, 255')
            : (isLightBd ? '255, 255, 255' : cachedRgb)));

      for (const f of flakes) {
        f.phase += (activePStyle === 'firefly' ? 0.032 : 0.016) * moodBoost;
        f.rot = (f.rot || 0) + (f.vrot || 0.015) * moodBoost;
        if (activePStyle === 'firefly') {
          f.y -= f.vy * 0.55 * moodBoost;
          f.x += (f.vx + Math.sin(f.phase * 1.35) * 0.00065) * moodBoost;
          if (f.y < -0.02) { f.y = 1.02; f.x = Math.random(); }
        } else if (activePStyle === 'sunbeam') {
          f.y -= f.vy * 0.38 * moodBoost;
          f.x += (Math.abs(f.vx) + 0.00032 + Math.sin(f.phase) * 0.00018) * moodBoost;
          if (f.y < -0.04) { f.y = 1.04; f.x = Math.random(); }
        } else if (activePStyle === 'sakura') {
          f.y += f.vy * 0.92 * moodBoost;
          f.x += (f.vx * 1.15 + Math.sin(f.phase * 0.9) * 0.00072) * moodBoost;
          if (f.y > 1.04) { f.y = -0.04; f.x = Math.random(); }
        } else {
          f.y += f.vy * moodBoost;
          f.x += (f.vx + Math.sin(f.phase) * 0.00026) * moodBoost;
          if (f.y > 1.02) { f.y = -0.02; f.x = Math.random(); }
        }
        if (f.x < -0.02) f.x = 1.02;
        if (f.x > 1.02) f.x = -0.02;

        const px = f.x * c.width;
        const py = f.y * c.height;
        const rad = f.r * (1 + displayAudio * 0.28) * dpr;
        const rawAlpha = f.a * (0.9 + displayAudio * 0.65);

        if (activePStyle === 'sunbeam') {
          const bRad = rad * 4.4;
          const bAlpha = Math.min(0.32, rawAlpha * (0.34 + 0.18 * Math.sin(f.phase)));
          const grad = ctx.createRadialGradient(px, py, 0, px, py, bRad);
          grad.addColorStop(0, `rgba(${particleRgb}, ${bAlpha.toFixed(3)})`);
          grad.addColorStop(0.55, `rgba(${particleRgb}, ${(bAlpha * 0.36).toFixed(3)})`);
          grad.addColorStop(1, `rgba(${particleRgb}, 0)`);
          ctx.beginPath();
          ctx.arc(px, py, bRad, 0, Math.PI * 2);
          ctx.fillStyle = grad;
          ctx.fill();
        } else if (activePStyle === 'firefly') {
          const pulse = 0.35 + 0.65 * (0.5 + 0.5 * Math.sin(f.phase * 1.8));
          const fAlpha = Math.min(0.92, rawAlpha * 1.45 * pulse);
          const haloRad = rad * 2.8;
          const grad = ctx.createRadialGradient(px, py, 0, px, py, haloRad);
          grad.addColorStop(0, `rgba(255, 248, 198, ${fAlpha.toFixed(3)})`);
          grad.addColorStop(0.4, `rgba(${particleRgb}, ${(fAlpha * 0.55).toFixed(3)})`);
          grad.addColorStop(1, `rgba(${particleRgb}, 0)`);
          ctx.beginPath();
          ctx.arc(px, py, haloRad, 0, Math.PI * 2);
          ctx.fillStyle = grad;
          ctx.fill();
        } else if (activePStyle === 'sakura') {
          const pAlpha = Math.min(0.76, rawAlpha * 1.15);
          const pw = rad * 2.2;
          const ph = rad * 1.25;
          ctx.save();
          ctx.translate(px, py);
          ctx.rotate(f.rot);
          ctx.beginPath();
          ctx.moveTo(-pw, 0);
          ctx.quadraticCurveTo(0, -ph, pw, 0);
          ctx.quadraticCurveTo(0, ph, -pw, 0);
          ctx.closePath();
          ctx.fillStyle = `rgba(${particleRgb}, ${pAlpha.toFixed(3)})`;
          ctx.fill();
          ctx.restore();
        } else {
          const alpha = Math.min(isLightBd ? 0.64 : 0.85, isLightBd ? rawAlpha * 0.82 : rawAlpha);
          ctx.beginPath();
          ctx.arc(px, py, rad, 0, Math.PI * 2);
          ctx.fillStyle = `rgba(${particleRgb}, ${alpha.toFixed(3)})`;
          ctx.fill();
        }
      }
    }

    const sweepActive = (!hasWordEls && sweepKaraoke && currentAnim !== 'still' && Math.abs(targetSweep - displaySweep) > 0.04);
    const needMore = !autoFadedState && (anyWordAnimating || sweepActive || audioActive || particlesActive || spectrumActive);
    if (needMore) {
      rafId = requestAnimationFrame(rafLoop);
    } else {
      rafId = 0;
    }
  }
  rafId = requestAnimationFrame(rafLoop);
})();

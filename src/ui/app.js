(() => {
  'use strict';
  const $ = id => document.getElementById(id);
  const bridge = window.aragonite;
  let state = null, logLines = [], toastTimer, activeView = 'home', skinViewer = null, currentSkin = null, customSkin = null, skinLookupName = '';
  const labels = { home: 'Accueil', profile: 'Mon profil', settings: 'Paramètres', logs: 'Journal' };
  const phaseLabels = { idle: 'État du jeu', java: 'Java', game: 'Minecraft', loader: 'Modloader', mods: 'Modpack', launch: 'Démarrage', running: 'En jeu', error: 'Une erreur est survenue' };
  const overlayPhaseTitles = { java: 'Préparation de Java', game: 'Préparation de Minecraft', loader: 'Installation du modloader', mods: 'Synchronisation du modpack' };
  const overlayHints = [
    'Minecraft démarre — préparation des ressources et des mods…',
    'Chargement des modules NeoForge et des ressources du jeu…',
    'La fenêtre de Minecraft va bientôt s’ouvrir…'
  ];
  const overlayHintDelay = 1800, overlayLoadingGrace = 5400;
  let overlayMode = 'hidden', overlayLoadingTimer, overlayHintTimer, overlayCloseTimer, overlayHideTimer, overlayHintIndex = 0, overlayDotsIndex = 0;
  const setText = (id, value) => { $(id).textContent = value; };
  const cleanError = message => String(message).replace(/^Error invoking remote method '[^']+': Error: /, '');
  function toast(message) { setText('toast', cleanError(message)); $('toast').classList.add('visible'); clearTimeout(toastTimer); toastTimer = setTimeout(() => $('toast').classList.remove('visible'), 5000); }
  function invoke(fn) { return Promise.resolve().then(fn).catch(error => toast(error.message || error)); }
  function show(view) {
    activeView = view; document.querySelectorAll('.view').forEach(section => section.classList.toggle('active', section.id === view)); document.querySelectorAll('.nav-link').forEach(button => button.classList.toggle('active', button.dataset.view === view)); setText('page-title', labels[view]);
    if (view === 'profile') { initializeSkinViewer(); loadProfileSkin().catch(error => setText('skin-status', error.message || 'Impossible de charger ce skin.')); }
  }
  function resizeSkinViewer() {
    if (!skinViewer || activeView !== 'profile') return;
    const stage = $('skin-viewer').parentElement;
    skinViewer.width = Math.max(220, stage.clientWidth);
    skinViewer.height = Math.max(320, stage.clientHeight);
  }
  function applySkin(skin) {
    currentSkin = skin;
    $('skin-empty').hidden = Boolean(skin);
    $('skin-model').disabled = !skin;
    $('skin-reset').disabled = !customSkin || Boolean(state.preview);
    if (!skin) {
      if (skinViewer) skinViewer.loadSkin(null);
      setText('skin-status', 'Aucun skin chargé.');
      return Promise.resolve();
    }
    if (!skinViewer) return Promise.resolve();
    return skinViewer.loadSkin(skin.dataUrl, { model: $('skin-model').value }).then(() => {
      setText('skin-status', `${skin.name} · ${skin.width} × ${skin.height} pixels`);
    });
  }
  function initializeSkinViewer() {
    if (!skinViewer) {
      const library = window.skinview3d;
      if (!library?.SkinViewer) { setText('skin-status', 'L’aperçu 3D du skin est indisponible.'); return; }
      const stage = $('skin-viewer').parentElement;
      skinViewer = new library.SkinViewer({ canvas: $('skin-viewer'), width: Math.max(220, stage.clientWidth), height: Math.max(320, stage.clientHeight), background: 0x101729, enableControls: true, zoom: 0.76 });
      skinViewer.autoRotate = $('skin-auto-rotate').checked;
    }
    resizeSkinViewer();
    if (currentSkin) applySkin(currentSkin).catch(error => setText('skin-status', error.message || 'Impossible de charger ce skin.'));
  }
  async function loadProfileSkin() {
    if (customSkin) { if (currentSkin !== customSkin) await applySkin(customSkin); return; }
    if (state.preview) { setText('skin-status', 'La recherche du skin public est disponible dans le launcher installé.'); return; }
    const username = state.settings.offlineUsername;
    const lookupName = username.toLowerCase();
    if (skinLookupName === lookupName) return;
    skinLookupName = lookupName;
    setText('skin-status', `Recherche du skin public associé à ${username}…`);
    try {
      const skin = bridge.getAccountSkin ? await bridge.getAccountSkin() : null;
      if (state.settings.offlineUsername !== username || customSkin) return;
      if (!skin) {
        await applySkin(null);
        setText('skin-status', `Aucun skin Minecraft public trouvé pour ${username}.`);
        return;
      }
      await applySkin(skin);
      setText('skin-status', `Skin public associé à ${username} · ${skin.width} × ${skin.height} pixels`);
    } catch (error) {
      if (state.settings.offlineUsername !== username || customSkin) return;
      skinLookupName = '';
      setText('skin-status', `Impossible de charger le skin du compte : ${cleanError(error.message || error)}`);
    }
  }
  function gameBusy() { return state && !['idle','error'].includes(state.game.phase); }
  function renderControls() {
    $('play-button').disabled = !state || gameBusy();
    $('sync-mods').disabled = !state?.config.manifestConfigured || gameBusy();
  }
  function renderConfig() {
    const config = state.config; const brand = config.brand || {}; const mc = config.minecraft || {}; const server = config.server || {};
    if (/^#[0-9a-f]{6}$/i.test(brand.accent || '')) document.documentElement.style.setProperty('--accent', brand.accent);
    if (/^#[0-9a-f]{6}$/i.test(brand.accentStrong || '')) document.documentElement.style.setProperty('--accent-strong', brand.accentStrong);
    setText('brand-name', (brand.name || 'Aragonite').toUpperCase()); setText('tagline', brand.tagline || 'Ton aventure commence ici.');
    const address = server.host ? `${server.host}${server.port !== 25565 ? `:${server.port}` : ''}` : 'Adresse à configurer';
    setText('server-address', address); setText('game-version', mc.version ? `Minecraft ${mc.version}` : 'Minecraft');
    const loader = mc.loader ? mc.loader[0].toUpperCase() + mc.loader.slice(1) : 'Vanilla';
    setText('loader-name', mc.version ? `${loader}${mc.loaderVersion ? ` ${mc.loaderVersion}` : ''}` : 'Version à configurer');
    setText('config-address', address); setText('config-version', mc.version || 'Non renseignée'); setText('config-loader', `${loader}${mc.loaderVersion ? ' ' + mc.loaderVersion : ''}`); setText('config-updates', config.updateConfigured ? 'Activées' : 'À configurer');
    setText('modpack-title', config.manifestConfigured ? 'Synchronisation auto' : mc.loader === 'vanilla' ? 'Vanilla' : 'Aucun modpack publié');
    setText('modpack-status', config.manifestConfigured ? 'Prêt à vérifier' : mc.loader === 'vanilla' ? '' : 'Non disponible');
    setText('modpack-detail', config.manifestConfigured ? 'Vérification et téléchargement automatiques avant chaque lancement.' : mc.loader === 'vanilla' ? 'Minecraft démarre sans modpack.' : 'Minecraft peut démarrer sans les mods Aragonite. Le serveur peut refuser la connexion.');
    setText('launcher-version', 'v' + state.version); setText('update-title', 'Version ' + state.version); setText('footer-version', state.version);
    setText('profile-name', state.account?.name || state.settings.offlineUsername || 'Joueur');
    setText('notice', state.preview ? 'Aperçu de l’interface.' : state.issues.length ? `Configuration nécessaire : ${state.issues.join(', ')}.` : config.manifestConfigured ? 'Les fichiers du modpack seront vérifiés avant le lancement.' : 'Aucun modpack publié : Minecraft démarrera sans les mods Aragonite.');
    $('check-updates').disabled = !config.updateConfigured;
    renderControls();
  }
  function renderSettings() {
    const settings = state.settings; $('ram').max = state.maxRamMb; $('ram').value = settings.ramMb; $('close-on-launch').checked = settings.closeOnLaunch; $('offline-name').value = settings.offlineUsername || '';
    setText('ram-max', `${(state.maxRamMb / 1024).toLocaleString('fr-FR')} Go`); displayRam(); setText('java-path', settings.javaPath || 'Sélection automatique');
  }
  function displayRam() { const input = $('ram'); const min = Number(input.min), max = Number(input.max); const ratio = max > min ? ((Number(input.value) - min) / (max - min)) * 100 : 0; input.style.setProperty('--fill', `${Math.max(0, Math.min(100, ratio))}%`); setText('ram-value', `${(Number(input.value) / 1024).toLocaleString('fr-FR')} Go`); }
  function clearOverlayTimers() { clearTimeout(overlayLoadingTimer); clearTimeout(overlayHintTimer); clearTimeout(overlayCloseTimer); clearTimeout(overlayHideTimer); overlayLoadingTimer = overlayHintTimer = overlayCloseTimer = overlayHideTimer = 0; }
  function setOverlayPercent(percent) {
    const numeric = Number.isFinite(percent), value = numeric ? Math.max(0, Math.min(100, percent)) : null;
    $('launch-track').classList.toggle('indeterminate', !numeric); $('launch-bar').style.width = numeric ? `${value}%` : '0';
    setText('launch-value', numeric ? `${Math.round(value)} %` : '—');
  }
  function openLaunchOverlay() {
    clearOverlayTimers(); overlayMode = 'prep';
    const overlay = $('launch-overlay'), mc = state?.config?.minecraft || {};
    const loader = mc.loader ? mc.loader[0].toUpperCase() + mc.loader.slice(1) : 'NeoForge';
    overlay.classList.remove('leaving', 'is-loading', 'is-error'); overlay.hidden = false;
    setText('launch-game', `${mc.version ? `Minecraft ${mc.version}` : 'Minecraft Java Edition'}  ·  ${loader}${mc.loaderVersion ? ` ${mc.loaderVersion}` : ''}`);
    setText('launch-phase', 'Préparation du jeu'); setText('launch-detail', 'Initialisation de la session Aragonite…'); setText('launch-return', 'Retour au launcher');
    setOverlayPercent(null); $('launch-return').focus({ preventScroll: true });
  }
  function beginOverlayLoading() {
    if (overlayMode !== 'prep') return;
    overlayMode = 'loading'; overlayHintIndex = overlayDotsIndex = 0;
    const dots = ['•', '•  •', '•  •  •'];
    $('launch-overlay').classList.add('is-loading');
    setText('launch-phase', 'Chargement de Minecraft'); setText('launch-detail', overlayHints[0]); setText('launch-value', dots[0]);
    $('launch-track').classList.add('indeterminate'); $('launch-bar').style.width = '0';
    overlayLoadingTimer = setInterval(() => { if (overlayMode !== 'loading') return; overlayDotsIndex = (overlayDotsIndex + 1) % dots.length; setText('launch-value', dots[overlayDotsIndex]); }, 420);
    overlayHintTimer = setInterval(() => { if (overlayMode !== 'loading') return; overlayHintIndex = (overlayHintIndex + 1) % overlayHints.length; setText('launch-detail', overlayHints[overlayHintIndex]); }, overlayHintDelay);
    overlayCloseTimer = setTimeout(() => { if (overlayMode === 'loading') hideLaunchOverlay(); }, overlayLoadingGrace);
  }
  function showOverlayError(detail) {
    if (overlayMode === 'hidden') return;
    clearOverlayTimers(); overlayMode = 'error';
    const overlay = $('launch-overlay'); overlay.classList.remove('is-loading', 'leaving'); overlay.classList.add('is-error');
    const message = cleanError(detail || 'Minecraft n’a pas pu être lancé.').replace(/\s+/g, ' ').replace(/[.\s]+$/, '');
    setText('launch-phase', 'Lancement interrompu'); setText('launch-detail', `${message}. Tu peux consulter le journal du launcher et réessayer.`); setText('launch-value', '');
    $('launch-track').classList.remove('indeterminate'); $('launch-bar').style.width = '0'; setText('launch-return', 'Revenir à l’accueil');
  }
  function hideLaunchOverlay(immediate = false) {
    if (overlayMode === 'hidden') return;
    overlayMode = 'hidden'; clearOverlayTimers();
    const overlay = $('launch-overlay'); overlay.classList.remove('is-loading', 'is-error');
    if (immediate) { overlay.classList.remove('leaving'); overlay.hidden = true; return; }
    overlay.classList.add('leaving');
    overlayHideTimer = setTimeout(() => { overlay.hidden = true; overlay.classList.remove('leaving'); }, 300);
  }
  function updateLaunchOverlay(progress) {
    if (overlayMode === 'hidden' || overlayMode === 'error' || !progress) return;
    if (progress.phase === 'error') { showOverlayError(progress.detail); return; }
    if (progress.phase === 'idle') { hideLaunchOverlay(); return; }
    if (progress.phase === 'running') { if (overlayMode === 'prep') beginOverlayLoading(); return; }
    if (overlayMode !== 'prep') return;
    const percent = Number.isFinite(progress.percent) ? Math.max(0, Math.min(100, progress.percent)) : null;
    setText('launch-phase', progress.phase === 'launch' ? 'Démarrage de Minecraft' : overlayPhaseTitles[progress.phase] || 'Préparation du jeu');
    setText('launch-detail', progress.detail || 'Initialisation de la session Aragonite…');
    setOverlayPercent(percent);
  }
  function renderProgress(progress) {
    state.game = progress; const active = !['idle','error','running'].includes(progress.phase);
    setText('progress-label', phaseLabels[progress.phase] || 'État du jeu'); setText('progress-detail', progress.phase === 'idle' && state.issues.length && progress.percent !== 100 && !state.preview ? 'Configuration du launcher requise' : progress.detail || 'Prêt');
    const numeric = Number.isFinite(progress.percent); setText('progress-value', numeric ? `${Math.max(0, Math.min(100, Math.round(progress.percent)))} %` : '—');
    $('progress-bar').style.width = numeric ? `${Math.max(0, Math.min(100, progress.percent))}%` : active ? '28%' : '0'; $('progress-bar').parentElement.classList.toggle('indeterminate', active && !numeric);
    if (progress.phase === 'mods') { setText('modpack-status', progress.percent === 100 ? 'Vérifié' : 'Synchronisation'); }
    if (progress.phase === 'error') setText('notice', progress.detail); else if (!state.issues.length && progress.phase === 'idle') setText('notice', state.config.manifestConfigured ? 'Les fichiers du modpack seront vérifiés avant le lancement.' : 'Aucun modpack publié : Minecraft démarrera sans les mods Aragonite.');
    $('save-settings').disabled = gameBusy(); $('choose-java').disabled = gameBusy() || Boolean(state.preview); $('open-folder').disabled = Boolean(state.preview); $('reset-java').disabled = gameBusy(); renderControls();
    updateLaunchOverlay(progress);
  }
  function renderUpdate(info) { state.updater = info; setText('update-detail', info.detail); $('check-updates').disabled = !state.config.updateConfigured || ['checking','downloading'].includes(info.state); $('install-update').classList.toggle('hidden', info.state !== 'downloaded'); }
  async function refreshServer() {
    $('refresh').disabled = true;
    try { const result = await bridge.server(); const labels = { online: 'Serveur en ligne', offline: 'Serveur indisponible', unconfigured: 'Serveur à configurer' }; setText('top-status', labels[result.state] || 'Statut inconnu');
      const style = ['online','offline'].includes(result.state) ? result.state : 'neutral'; for (const id of ['top-status-dot','server-dot']) $(id).className = `status-dot ${style}`;
      const count = result.online ?? '—'; const max = result.max ?? '—'; $('players').replaceChildren(document.createTextNode(String(count) + ' '), Object.assign(document.createElement('small'), {textContent: '/ ' + max}));
      setText('latency', Number.isFinite(result.latency) ? `${result.latency} ms` : '— ms'); $('capacity-bar').style.width = Number.isFinite(result.online) && result.max > 0 ? `${Math.min(100, 100 * result.online / result.max)}%` : '0%';
    } finally { $('refresh').disabled = false; }
  }
  function updateLogs(line) { if (typeof line === 'string') logLines.push(line); if (logLines.length > 300) logLines.splice(0, logLines.length - 300); setText('log-output', logLines.join('\n') || 'Aucun lancement enregistré.'); if (activeView === 'logs') $('log-output').scrollTop = $('log-output').scrollHeight; }
  document.querySelectorAll('.nav-link').forEach(button => button.addEventListener('click', () => show(button.dataset.view)));
  $('ram').addEventListener('input', displayRam);
  $('refresh').addEventListener('click', () => invoke(refreshServer));
  $('play-button').addEventListener('click', () => invoke(async () => {
    if (state.preview) { toast('Aperçu : le lancement de Minecraft sera disponible lorsque le serveur sera prêt.'); return; }
    if (state.issues.length) { toast(`Aragonite n’est pas encore prêt : ${state.issues.join(', ')}.`); return; }
    if (!bridge) { toast('Ouvre le launcher installé pour jouer.'); return; }
    openLaunchOverlay();
    try { await bridge.play(); }
    catch (error) { if (overlayMode === 'prep' || overlayMode === 'loading') showOverlayError(error.message || error); throw error; }
  }));
  $('launch-return').addEventListener('click', () => hideLaunchOverlay());
  document.addEventListener('keydown', event => { if (event.key === 'Escape' && overlayMode !== 'hidden') hideLaunchOverlay(); });
  $('sync-mods').addEventListener('click', () => invoke(async () => { const result = await bridge.syncMods(); setText('modpack-status', 'À jour'); setText('modpack-detail', `${result.total} fichiers vérifiés, ${result.downloaded} téléchargés.`); toast('Modpack Aragonite à jour.'); }));
  $('save-settings').addEventListener('click', () => invoke(async () => {
    const previousUsername = state.settings.offlineUsername;
    state.settings = await bridge.saveSettings({ ramMb: Number($('ram').value), closeOnLaunch: $('close-on-launch').checked, offlineUsername: $('offline-name').value });
    renderSettings(); setText('profile-name', state.settings.offlineUsername);
    if (previousUsername !== state.settings.offlineUsername && !customSkin) { skinLookupName = ''; currentSkin = null; if (activeView === 'profile') await loadProfileSkin(); }
    toast(state.preview ? 'Paramètres d’aperçu enregistrés pour cette session.' : 'Paramètres enregistrés.');
  }));
  $('skin-import').addEventListener('click', () => invoke(async () => { const skin = await bridge.chooseSkin(); if (!skin) return; customSkin = skin; await applySkin(skin); toast('Skin importé et enregistré sur cet appareil.'); }));
  $('skin-reset').addEventListener('click', () => invoke(async () => { await bridge.resetSkin(); customSkin = null; currentSkin = null; skinLookupName = ''; await loadProfileSkin(); }));
  $('skin-model').addEventListener('change', () => invoke(() => applySkin(currentSkin)));
  $('skin-auto-rotate').addEventListener('change', () => { if (skinViewer) skinViewer.autoRotate = $('skin-auto-rotate').checked; });
  window.addEventListener('resize', resizeSkinViewer);
  $('choose-java').addEventListener('click', () => invoke(async () => { state.settings = await bridge.chooseJava(); renderSettings(); }));
  $('reset-java').addEventListener('click', () => invoke(async () => { state.settings = await bridge.saveSettings({ ramMb: Number($('ram').value), closeOnLaunch: $('close-on-launch').checked, offlineUsername: $('offline-name').value, resetJava: true }); renderSettings(); toast('Java automatique activé.'); }));
  $('open-folder').addEventListener('click', () => invoke(() => bridge.openFolder()));
  $('check-updates').addEventListener('click', () => invoke(async () => renderUpdate(await bridge.checkUpdates())));
  $('install-update').addEventListener('click', () => invoke(() => bridge.installUpdate()));
  $('copy-log').addEventListener('click', () => invoke(async () => { await navigator.clipboard.writeText(logLines.join('\n')); toast('Journal copié.'); }));
  function initAmbient() {
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)');
    const layers = [
      { canvas: $('ambient-canvas'), count: 46, seed: 9127, hero: false },
      { canvas: $('hero-canvas'), count: 26, seed: 4171, hero: true }
    ].filter(layer => layer.canvas && layer.canvas.getContext);
    const tones = ['232,222,255', '165,230,255', '190,155,255'];
    for (const layer of layers) {
      const ctx = layer.canvas.getContext('2d');
      if (!ctx) continue;
      let seed = layer.seed;
      const random = () => { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; return seed / 4294967296; };
      const motes = Array.from({ length: layer.count }, (_, index) => {
        const x = random(), y = random();
        return {
          x: layer.hero && index % 5 !== 0 && x < 0.44 ? 0.46 + random() * 0.54 : x, y,
          speed: layer.hero ? 0.02 + random() * 0.04 : 0.008 + random() * 0.02,
          size: layer.hero ? 0.9 + random() * 2.1 : 1.1 + random() * 2.7,
          phase: random() * Math.PI * 2, tone: tones[Math.floor(random() * 3)], diamond: index % 5 === 0
        };
      });
      let width = 0, height = 0, time = 0, raf = 0, last = 0, started = 0;
      const draw = t => {
        if (!width || !height) return;
        ctx.clearRect(0, 0, width, height);
        for (const m of motes) {
          let y = (m.y - t * m.speed) % 1; if (y < 0) y += 1;
          const x = Math.min(1, Math.max(0.01, m.x + Math.sin(t * 0.32 + m.phase) * 0.018));
          const twinkle = 0.35 + 0.65 * (0.5 + 0.5 * Math.sin(t * (0.9 + (m.phase % 0.9)) + m.phase));
          const alpha = ((layer.hero ? 0.8 : 0.52) * twinkle).toFixed(3);
          const px = x * width, py = y * height, s = m.size;
          ctx.fillStyle = `rgba(${m.tone},${alpha})`;
          ctx.beginPath();
          if (m.diamond) { ctx.moveTo(px, py - s * 1.9); ctx.lineTo(px + s * 1.18, py); ctx.lineTo(px, py + s * 1.9); ctx.lineTo(px - s * 1.18, py); ctx.closePath(); }
          else ctx.arc(px, py, s, 0, Math.PI * 2);
          ctx.fill();
        }
      };
      const resize = () => {
        const rect = layer.canvas.getBoundingClientRect();
        const dpr = Math.min(2, window.devicePixelRatio || 1);
        width = Math.max(1, Math.round(rect.width)); height = Math.max(1, Math.round(rect.height));
        layer.canvas.width = Math.round(width * dpr); layer.canvas.height = Math.round(height * dpr);
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        draw(time);
      };
      const frame = now => {
        raf = 0;
        if (reduce.matches || document.hidden) { draw(time); return; }
        if (now - last >= 30) { last = now; time = (now - started) / 1000; draw(time); }
        raf = requestAnimationFrame(frame);
      };
      const sync = () => {
        if (raf) { cancelAnimationFrame(raf); raf = 0; }
        if (reduce.matches || document.hidden) { draw(time); return; }
        started = performance.now() - time * 1000; last = 0; raf = requestAnimationFrame(frame);
      };
      window.addEventListener('resize', resize);
      document.addEventListener('visibilitychange', sync);
      if (reduce.addEventListener) reduce.addEventListener('change', sync);
      resize();
      draw(0);
      sync();
    }
  }
  async function init() {
    if (!bridge) {
      // Static preview only: no game actions or fabricated live statistics.
      state = { config: { brand: {name:'Aragonite'}, server: {host:'play.aragonite.fr',port:25565}, minecraft:{loader:'neoforge'}, manifestConfigured:false, updateConfigured:false }, settings:{ramMb:4096,javaPath:'',closeOnLaunch:false,offlineUsername:'Joueur'}, account:{name:'Joueur'}, maxRamMb:8192, version:'0.6.8', game:{phase:'idle',detail:'Aperçu de l’interface',percent:null}, updater:{state:'disabled',detail:'Aperçu statique'}, issues:['version Minecraft','version NeoForge'] };
      renderConfig(); renderSettings(); renderProgress(state.game); renderUpdate(state.updater); for (const id of ['refresh','save-settings','choose-java','reset-java','open-folder','copy-log']) $(id).disabled = true; return;
    }
    bridge.onProgress(info => { if (state) renderProgress(info); });
    bridge.onLog(updateLogs); bridge.onUpdate(info => { if (state) renderUpdate(info); });
    state = await bridge.state(); logLines = state.logs || []; customSkin = bridge.getSkin ? await bridge.getSkin() : null; currentSkin = customSkin; renderConfig(); renderSettings(); renderProgress(state.game); renderUpdate(state.updater); updateLogs();
    if (!state.preview && state.game && ['java','game','loader','mods','launch'].includes(state.game.phase)) { openLaunchOverlay(); updateLaunchOverlay(state.game); }
    await refreshServer(); setInterval(() => invoke(refreshServer), 30000);
  }
  init().catch(error => toast(error.message || error));
})();

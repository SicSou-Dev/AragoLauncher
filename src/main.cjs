const { app, BrowserWindow, ipcMain, dialog, shell, nativeImage } = require('electron');
const fs = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
const crypto = require('node:crypto');
const { offlineSession } = require('./services/offline.cjs');
const { pingServer } = require('./services/server.cjs');
const { prepareGame, launchGame, configurationIssues, errorDetails } = require('./services/game.cjs');
const { httpsUrl, loadManifest, syncManifest } = require('./services/manifest.cjs');
const { inspectSkinPng, maxSkinBytes } = require('./services/skin.cjs');
const { fetchAccountSkin } = require('./services/skin-profile.cjs');

let win, config, settings, dataDir, gameDir, settingsFile, skinFile, child, busy = false, autoUpdater;
let updaterState = { state: 'disabled', detail: 'Canal de mise à jour non configuré' };
let gameState = { phase: 'idle', detail: 'Prêt', percent: null };
const logs = [];
const maxRamMb = Math.max(1024, Math.floor(os.totalmem() / 1024 / 1024 * .75 / 512) * 512);
function send(channel, payload) { if (win && !win.isDestroyed()) win.webContents.send(channel, payload); }
function progress(payload) { gameState = payload; send('game:progress', payload); }
function updateState(payload) { updaterState = payload; send('update:state', payload); }
function log(message) { const line = String(message).slice(0, 10000); logs.push(line); if (logs.length > 300) logs.shift(); send('game:log', line); }
function validateSkinImage(bytes) {
  const dimensions = inspectSkinPng(bytes);
  const image = nativeImage.createFromBuffer(bytes);
  const decoded = image.getSize();
  if (image.isEmpty() || decoded.width !== dimensions.width || decoded.height !== dimensions.height) throw new Error('Le fichier PNG du skin est illisible ou endommagé.');
  return dimensions;
}
async function loadConfig() {
  const raw = JSON.parse(await fs.readFile(path.join(__dirname, '../config/aragonite.json'), 'utf8'));
  raw.server ||= {}; raw.minecraft ||= {}; raw.brand ||= {};
  if (raw.server.host && (typeof raw.server.host !== 'string' || /[\s\/#?]/.test(raw.server.host))) throw new Error('Adresse serveur invalide dans config/aragonite.json.');
  raw.server.port = Number(raw.server.port || 25565);
  if (!Number.isInteger(raw.server.port) || raw.server.port < 1 || raw.server.port > 65535) throw new Error('Port serveur invalide.');
  if (raw.githubRepository) {
    if (!/^[a-zA-Z0-9_.-]+\/[a-zA-Z0-9_.-]+$/.test(raw.githubRepository)) throw new Error('Le dépôt GitHub doit être au format propriétaire/dépôt.');
    if (!raw.updateUrl) raw.updateUrl = `https://github.com/${raw.githubRepository}/releases/latest/download`;
  }
  for (const key of ['manifestUrl', 'updateUrl']) if (raw[key]) raw[key] = httpsUrl(raw[key]);
  return raw;
}
function defaultOfflineName() {
  const name = String(os.userInfo().username || '').replace(/[^A-Za-z0-9_]/g, '').slice(0, 16);
  return name || 'Joueur';
}
function offlineUsername() {
  return /^[A-Za-z0-9_]{1,16}$/.test(settings?.offlineUsername || '') ? settings.offlineUsername : defaultOfflineName();
}
function offlineAccount() {
  const session = offlineSession(offlineUsername());
  return { id: session.id, name: session.name, offline: true };
}
function publicConfig() {
  return { brand: config.brand, server: config.server, minecraft: config.minecraft, manifestConfigured: Boolean(config.manifestUrl), updateConfigured: Boolean(config.updateUrl) };
}
function configIssues() { return configurationIssues(config); }
async function saveSettings() { const tmp = `${settingsFile}.tmp`; await fs.writeFile(tmp, JSON.stringify(settings, null, 2)); await fs.rename(tmp, settingsFile); }
async function setup() {
  config = await loadConfig(); dataDir = app.getPath('userData'); gameDir = path.join(dataDir, 'instance'); settingsFile = path.join(dataDir, 'settings.json'); skinFile = path.join(dataDir, 'skin.png');
  await fs.mkdir(dataDir, { recursive: true });
  let saved = {}; try { saved = JSON.parse(await fs.readFile(settingsFile, 'utf8')); } catch {}
  settings = { ramMb: Math.min(maxRamMb, Math.max(1024, Number(saved.ramMb) || 4096)), javaPath: typeof saved.javaPath === 'string' ? saved.javaPath : '', closeOnLaunch: Boolean(saved.closeOnLaunch), offlineUsername: /^[A-Za-z0-9_]{1,16}$/.test(saved.offlineUsername || '') ? saved.offlineUsername : defaultOfflineName() };
}
function registerIPC() {
  const handle = (channel, callback) => ipcMain.handle(channel, async (event, ...args) => { if (!win || event.sender !== win.webContents || event.senderFrame !== win.webContents.mainFrame) throw new Error('Opération non autorisée.'); return callback(...args); });
  handle('app:state', () => ({ config: publicConfig(), settings, account: offlineAccount(), version: app.getVersion(), game: gameState, updater: updaterState, maxRamMb, issues: configIssues(), logs: [...logs] }));
  handle('server:status', () => pingServer(config.server.host, config.server.port));
  handle('settings:save', async input => {
    if (busy || child) throw new Error('Impossible de modifier les paramètres pendant le jeu.');
    const ram = Number(input?.ramMb); if (!Number.isFinite(ram) || ram < 1024 || ram > maxRamMb) throw new Error('Quantité de mémoire invalide.');
    settings.ramMb = Math.round(ram / 512) * 512; settings.closeOnLaunch = Boolean(input.closeOnLaunch);
    if (input.resetJava === true) settings.javaPath = '';
    if (input.offlineUsername !== undefined) {
      const name = String(input.offlineUsername ?? '').trim();
      if (!/^[A-Za-z0-9_]{1,16}$/.test(name)) throw new Error('Pseudo hors-ligne invalide : 1 à 16 caractères (lettres, chiffres ou _).');
      settings.offlineUsername = name;
    }
    await saveSettings(); return settings;
  });
  handle('settings:choose-java', async () => {
    if (busy || child) throw new Error('Ferme le jeu avant de changer Java.');
    const selection = await dialog.showOpenDialog(win, { title: 'Sélectionner l’exécutable Java', properties: ['openFile'], filters: process.platform === 'win32' ? [{ name: 'Java', extensions: ['exe'] }] : undefined });
    if (!selection.canceled) { settings.javaPath = selection.filePaths[0]; await saveSettings(); } return settings;
  });
  handle('profile:skin:get', async () => {
    try {
      const stat = await fs.stat(skinFile);
      if (stat.size > maxSkinBytes) throw new Error('Le skin enregistré dépasse la limite de 1 Mo.');
      const bytes = await fs.readFile(skinFile);
      return { dataUrl: `data:image/png;base64,${bytes.toString('base64')}`, name: 'skin.png', ...validateSkinImage(bytes) };
    } catch (error) { if (error.code === 'ENOENT') return null; throw error; }
  });
  handle('profile:skin:account', async () => {
    const bytes = await fetchAccountSkin(settings.offlineUsername);
    if (!bytes) return null;
    return { dataUrl: `data:image/png;base64,${bytes.toString('base64')}`, name: `Skin du compte ${settings.offlineUsername}`, ...validateSkinImage(bytes) };
  });
  handle('profile:skin:choose', async () => {
    if (busy || child) throw new Error('Ferme Minecraft avant de changer de skin.');
    const selection = await dialog.showOpenDialog(win, { title: 'Sélectionner un skin Minecraft', properties: ['openFile'], filters: [{ name: 'Skin PNG', extensions: ['png'] }] });
    if (selection.canceled) return null;
    const selectedFile = selection.filePaths[0];
    const stat = await fs.stat(selectedFile);
    if (stat.size > maxSkinBytes) throw new Error('Le fichier du skin dépasse la limite de 1 Mo.');
    const bytes = await fs.readFile(selectedFile);
    const dimensions = validateSkinImage(bytes);
    const temporaryFile = `${skinFile}.${crypto.randomUUID()}.tmp`;
    try { await fs.writeFile(temporaryFile, bytes, { flag: 'wx' }); await fs.rename(temporaryFile, skinFile); }
    finally { await fs.rm(temporaryFile, { force: true }); }
    return { dataUrl: `data:image/png;base64,${bytes.toString('base64')}`, name: path.basename(selectedFile), ...dimensions };
  });
  handle('profile:skin:reset', async () => {
    if (busy || child) throw new Error('Ferme Minecraft avant de changer de skin.');
    await fs.rm(skinFile, { force: true });
  });
  handle('app:folder', async () => { await fs.mkdir(gameDir, { recursive: true }); const err = await shell.openPath(gameDir); if (err) throw new Error(err); });
  handle('mods:sync', async () => {
    if (busy || child) throw new Error('Une opération est déjà en cours.');
    if (!config.manifestUrl) throw new Error('Le modpack Aragonite n’est pas encore publié.');
    busy = true;
    try {
      progress({ phase: 'mods', detail: 'Vérification du modpack Aragonite', percent: null });
      const result = await syncManifest(gameDir, await loadManifest(config.manifestUrl), progress);
      progress({ phase: 'idle', detail: 'Modpack à jour', percent: 100 });
      return result;
    } catch (error) { progress({ phase: 'error', detail: error.message, percent: null }); throw error; }
    finally { busy = false; }
  });
  handle('game:play', async () => {
    if (busy || child) throw new Error('Minecraft est déjà en cours.');
    const issues = configIssues(); if (issues.length) throw new Error(`Configuration requise : ${issues.join(', ')}.`);
    busy = true;
    try {
      progress({ phase: 'game', detail: 'Préparation du profil de jeu', percent: null });
      const session = offlineSession(offlineUsername());
      log(`Mode hors-ligne actif, pseudo : ${session.name}, UUID : ${session.id}`);
      const prepared = await prepareGame({ config, settings, gameDir, dataDir, progress });
      progress({ phase: 'launch', detail: 'Démarrage de Minecraft', percent: null });
      child = await launchGame({ prepared, config, settings, gameDir, session, onLog: log, onExit: (code, error) => {
        child = null; busy = false; if (win && !win.isDestroyed()) win.show();
        progress({ phase: code === 0 ? 'idle' : 'error', detail: code === 0 ? 'Prêt à jouer' : `Minecraft s’est arrêté${error ? ` : ${error}` : ` (code ${code})`}`, percent: null });
      } });
      progress({ phase: 'running', detail: 'Minecraft est lancé', percent: 100 });
      if (settings.closeOnLaunch && win) win.hide();
    } catch (error) {
      progress({ phase: 'error', detail: error.message, percent: null });
      for (const detail of errorDetails(error)) log(`Erreur de téléchargement : ${detail}`);
      throw error;
    }
    finally { busy = false; }
  });
  handle('update:check', async () => { if (!autoUpdater) return updaterState; await autoUpdater.checkForUpdates(); return updaterState; });
  handle('update:install', () => { if (busy || child) throw new Error('Ferme Minecraft avant de mettre à jour le launcher.'); if (updaterState.state !== 'downloaded') throw new Error('Aucune mise à jour prête.'); autoUpdater.quitAndInstall(); });
}
function createWindow() {
  win = new BrowserWindow({ width: 1280, height: 820, minWidth: 1050, minHeight: 720, backgroundColor: '#070A14', title: 'Aragonite Launcher', show: false, autoHideMenuBar: true, webPreferences: { preload: path.join(__dirname, 'preload.cjs'), contextIsolation: true, sandbox: true, nodeIntegration: false } });
  win.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  win.webContents.on('will-navigate', event => event.preventDefault());
  win.once('ready-to-show', () => win.show());
  win.on('closed', () => { win = null; });
  win.loadFile(path.join(__dirname, 'ui', 'index.html'));
}
function setupUpdates() {
  if (!config.updateUrl) return;
  if (!app.isPackaged) { updateState({ state: 'disabled', detail: 'Mises à jour disponibles dans la version installée' }); return; }
  autoUpdater = require('electron-updater').autoUpdater;
  autoUpdater.setFeedURL({ provider: 'generic', url: config.updateUrl });
  autoUpdater.autoDownload = true; autoUpdater.autoInstallOnAppQuit = true;
  autoUpdater.on('checking-for-update', () => updateState({ state: 'checking', detail: 'Recherche de mises à jour' }));
  autoUpdater.on('update-available', info => updateState({ state: 'available', detail: `Version ${info.version} disponible` }));
  autoUpdater.on('update-not-available', () => updateState({ state: 'current', detail: 'Launcher à jour' }));
  autoUpdater.on('download-progress', info => updateState({ state: 'downloading', detail: `Téléchargement de la mise à jour : ${Math.round(info.percent)} %`, percent: info.percent }));
  autoUpdater.on('update-downloaded', info => updateState({ state: 'downloaded', detail: `Version ${info.version} prête à installer` }));
  autoUpdater.on('error', () => updateState({ state: 'error', detail: 'Vérification des mises à jour indisponible' }));
  autoUpdater.checkForUpdates().catch(() => {});
  const interval = setInterval(() => autoUpdater.checkForUpdates().catch(() => {}), 30 * 60 * 1000); interval.unref();
}
if (!app.requestSingleInstanceLock()) app.quit();
else {
  app.on('second-instance', () => { if (win) { if (win.isMinimized()) win.restore(); win.show(); win.focus(); } });
  app.whenReady().then(async () => { await setup(); registerIPC(); createWindow(); setupUpdates(); app.on('activate', () => { if (!win) createWindow(); }); }).catch(error => { dialog.showErrorBox('Aragonite', error.message); app.quit(); });
  app.on('window-all-closed', () => { if (process.platform !== 'darwin') app.quit(); });
}

const fs = require('node:fs/promises');
const path = require('node:path');
const { ensureJava } = require('./java.cjs');
const { loadManifest, syncManifest } = require('./manifest.cjs');
const fsSync = require('node:fs');
const manifestUrl = 'https://piston-meta.mojang.com/mc/game/version_manifest_v2.json';
async function fetchJSON(url) { const result = await fetch(url, { signal: AbortSignal.timeout(30000) }); if (!result.ok) throw new Error(`Téléchargement impossible (${result.status}).`); return result.json(); }
function errorDetails(error) {
  const lines = [], seen = new Set(), visited = new Set(), pending = [error];
  while (pending.length && lines.length < 20) {
    const current = pending.shift();
    if (!current || visited.has(current)) continue;
    visited.add(current);
    const message = `${current.name || 'Error'}: ${current.message || String(current)}`;
    if (!seen.has(message)) { seen.add(message); lines.push(message); }
    if (Array.isArray(current.urls) && current.urls.length) lines.push(`URLs: ${current.urls.join(', ')}`);
    if (current.destination) lines.push(`Fichier : ${current.destination}`);
    if (current.errors && Symbol.iterator in Object(current.errors)) pending.push(...current.errors);
    if (current.cause) pending.push(current.cause);
    if (current.error) pending.push(current.error);
  }
  return lines;
}
async function installWithRetries(runInstall, onRetry = () => {}) {
  const maxAttempts = 3;
  for (let attempt = 1; ; attempt++) {
    try { return await runInstall(); }
    catch (error) {
      const isAggregateDownload = error?.name === 'DownloadAggregateError' || error instanceof AggregateError;
      if (!isAggregateDownload || attempt >= maxAttempts) {
        if (isAggregateDownload) {
          const details = errorDetails(error).slice(0, 5).join(' · ');
          throw new Error(`Échec du téléchargement des fichiers Minecraft après ${attempt} tentatives. Vérifie ta connexion et l’accès aux serveurs de téléchargement. ${details}`, { cause: error });
        }
        throw error;
      }
      onRetry(attempt + 1, maxAttempts);
      await new Promise(resolve => setTimeout(resolve, attempt * 1500));
    }
  }
}
function safeVersion(value) { if (typeof value !== 'string' || !/^[a-zA-Z0-9._+-]{1,80}$/.test(value) || value === '.' || value === '..') throw new Error('Version Minecraft ou du modloader invalide.'); return value; }
function configurationIssues(config) {
  const issues = [];
  if (!config.server?.host) issues.push('adresse du serveur');
  if (!config.minecraft?.version) issues.push('version Minecraft');
  if (config.minecraft?.loader !== 'vanilla' && !config.minecraft?.loaderVersion) issues.push('version du modloader');
  return issues;
}
async function prepareGame({ config, settings, gameDir, dataDir, progress }) {
  const mc = config.minecraft;
  const version = safeVersion(mc.version);
  if (!['vanilla', 'forge', 'fabric', 'neoforge'].includes(mc.loader)) throw new Error('Modloader non pris en charge.');
  if (mc.loader !== 'vanilla') safeVersion(mc.loaderVersion);
  await fs.mkdir(gameDir, { recursive: true });
  progress({ phase: 'game', detail: `Vérification de Minecraft ${version}`, percent: null });
  const list = await fetchJSON(manifestUrl); const meta = list.versions.find(item => item.id === version);
  if (!meta) throw new Error(`Version Minecraft inconnue : ${version}`);
  const versionJson = await fetchJSON(meta.url);
  const javaMajor = mc.javaMajor || versionJson.javaVersion?.majorVersion || 8;
  const javaPath = await ensureJava(path.join(dataDir, 'runtimes'), javaMajor, settings.javaPath, progress);
  const core = require('@xmcl/core'); const installer = require('@xmcl/installer');
  progress({ phase: 'game', detail: 'Installation et vérification des fichiers Minecraft', percent: null });
  await installWithRetries(
    () => installer.install(meta, gameDir, { librariesDownloadConcurrency: 4, assetsDownloadConcurrency: 4 }),
    (attempt, total) => progress({ phase: 'game', detail: `Échec temporaire du téléchargement, nouvelle tentative ${attempt}/${total}`, percent: null })
  );
  let versionId = version;
  if (mc.loader === 'forge') {
    progress({ phase: 'loader', detail: `Installation de Forge ${mc.loaderVersion}`, percent: null });
    versionId = await installer.installForge({ version: mc.loaderVersion, mcversion: version }, gameDir, { java: javaPath });
  } else if (mc.loader === 'neoforge') {
    progress({ phase: 'loader', detail: `Installation de NeoForge ${mc.loaderVersion}`, percent: null });
    versionId = await installer.installNeoForged('neoforge', mc.loaderVersion, gameDir, { java: javaPath });
  } else if (mc.loader === 'fabric') {
    progress({ phase: 'loader', detail: `Installation de Fabric ${mc.loaderVersion}`, percent: null });
    const profile = await fetchJSON(`https://meta.fabricmc.net/v2/versions/loader/${encodeURIComponent(version)}/${encodeURIComponent(mc.loaderVersion)}/profile/json`);
    versionId = safeVersion(profile.id); if (profile.inheritsFrom !== version) throw new Error('Le profil Fabric ne correspond pas à Minecraft.');
    const dir = path.join(gameDir, 'versions', versionId); await fs.mkdir(dir, { recursive: true }); await fs.writeFile(path.join(dir, `${versionId}.json`), JSON.stringify(profile));
  }
  if (versionId !== version) {
    const resolved = await core.Version.parse(gameDir, versionId);
    await installWithRetries(
      () => installer.installDependencies(resolved, { librariesDownloadConcurrency: 4, assetsDownloadConcurrency: 4 }),
      (attempt, total) => progress({ phase: 'loader', detail: `Échec temporaire du téléchargement, nouvelle tentative ${attempt}/${total}`, percent: null })
    );
  }
  let modPack = { release: '', total: 0, downloaded: 0 };
  if (config.manifestUrl) { progress({ phase: 'mods', detail: 'Vérification du modpack', percent: null }); modPack = await syncManifest(gameDir, await loadManifest(config.manifestUrl), progress); }
  return { core, javaPath, versionId, modPack };
}
function connectionArgs(version, server) {
  const [major, minor] = version.split('.').map(Number);
  const modern = major > 1 || major === 1 && minor >= 20;
  if (modern) { const host = server.host.includes(':') ? `[${server.host}]` : server.host; return { extraMCArgs: ['--quickPlayMultiplayer', `${host}:${server.port || 25565}`] }; }
  return { server: { ip: server.host, port: server.port || 25565 } };
}
async function launchGame({ prepared, config, settings, gameDir, session, onExit, onLog }) {
  const server = config.server;
  if (!server.host) throw new Error('Adresse du serveur non configurée.');
  const child = await prepared.core.launch({ gamePath: gameDir, resourcePath: gameDir, javaPath: prepared.javaPath, version: prepared.versionId, gameProfile: { id: session.id, name: session.name }, accessToken: session.accessToken, userType: 'legacy', ...connectionArgs(config.minecraft.version, server), launcherName: 'Aragonite', launcherBrand: 'Aragonite', minMemory: 1024, maxMemory: settings.ramMb, features: { is_demo_user: false }, extraExecOption: { detached: false } });
  const log = fsSync.createWriteStream(path.join(gameDir, 'aragonite-launch.log'), { flags: 'a' });
  log.on('error', () => {});
  const emit = data => { const line = String(data); log.write(line); onLog(line); };
  child.stdout?.on('data', emit); child.stderr?.on('data', emit);
  let finished = false;
  const finish = (code, message) => { if (finished) return; finished = true; log.end(); onExit(code, message); };
  child.once('error', error => finish(-1, error.message));
  child.once('close', code => finish(code));
  return child;
}
module.exports = { prepareGame, launchGame, safeVersion, connectionArgs, configurationIssues, errorDetails, installWithRetries };

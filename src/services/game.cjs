const fs = require('node:fs/promises');
const path = require('node:path');
const crypto = require('node:crypto');
const { createReadStream } = require('node:fs');
const { ensureJava } = require('./java.cjs');
const { loadManifest, syncManifest } = require('./manifest.cjs');
const fsSync = require('node:fs');
const manifestUrl = 'https://piston-meta.mojang.com/mc/game/version_manifest_v2.json';
async function fetchJSON(url) { const result = await fetch(url, { signal: AbortSignal.timeout(30000) }); if (!result.ok) throw new Error(`Téléchargement impossible (${result.status}).`); return result.json(); }
function errorDetails(error) {
  const lines = [], visited = new Set();
  function visit(current) {
    if (!current || visited.has(current) || lines.length >= 5) return;
    visited.add(current);
    const children = [];
    if (current.errors && Symbol.iterator in Object(current.errors)) children.push(...current.errors);
    if (current.cause) children.push(current.cause);
    if (current.error) children.push(current.error);
    if (children.length) {
      for (const child of children) visit(child);
      return;
    }
    const message = String(current.message || current.name || current).split(/\r?\n/)[0].slice(0, 300);
    const parts = [`${current.name || 'Error'}: ${message}`];
    if (current.code) parts.push(`code ${current.code}`);
    if (current.statusCode) parts.push(`HTTP ${current.statusCode}`);
    if (current.url) parts.push(`URL ${current.url}`);
    if (current.destination) parts.push(`fichier ${current.destination}`);
    lines.push(parts.join(' · '));
  }
  visit(error);
  return lines;
}
async function fileMatchesAsset(file, asset) {
  try {
    const stat = await fs.stat(file);
    if (!stat.isFile() || stat.size !== asset.size) return false;
    const hash = crypto.createHash('sha1');
    for await (const chunk of createReadStream(file)) hash.update(chunk);
    return hash.digest('hex') === asset.hash;
  } catch (error) {
    if (error.code === 'ENOENT') return false;
    throw error;
  }
}
async function downloadAsset(asset, destination, fetcher = fetch) {
  const url = `https://resources.download.minecraft.net/${asset.hash.slice(0, 2)}/${asset.hash}`;
  let lastError;
  for (let attempt = 1; attempt <= 3; attempt++) {
    const temporary = `${destination}.${crypto.randomUUID()}.tmp`;
    try {
      const response = await fetcher(url, { signal: AbortSignal.timeout(30000) });
      if (!response.ok || !response.body) throw new Error(`Téléchargement de l’asset impossible (${response.status}).`);
      if (response.url) {
        const finalUrl = new URL(response.url);
        if (finalUrl.protocol !== 'https:' || finalUrl.hostname !== 'resources.download.minecraft.net' || finalUrl.username || finalUrl.password) {
          throw new Error('Le téléchargement de l’asset a été redirigé vers un hôte non autorisé.');
        }
      }
      const bytes = Buffer.from(await response.arrayBuffer());
      if (bytes.length !== asset.size || crypto.createHash('sha1').update(bytes).digest('hex') !== asset.hash) {
        throw new Error(`La vérification SHA-1 de l’asset a échoué (${bytes.length}/${asset.size} octets).`);
      }
      await fs.writeFile(temporary, bytes, { flag: 'wx' });
      await fs.rename(temporary, destination);
      return;
    } catch (error) {
      lastError = error;
      if (attempt < 3) await new Promise(resolve => setTimeout(resolve, attempt * 1000));
    } finally {
      await fs.rm(temporary, { force: true }).catch(() => {});
    }
  }
  throw new Error(`Échec de récupération de l’asset ${asset.hash} : ${lastError.message}`, { cause: lastError });
}
async function repairMissingAssets(gameDir, assetIndex, progress = () => {}, fetcher = fetch) {
  if (!assetIndex || typeof assetIndex !== 'object' || !assetIndex.objects || typeof assetIndex.objects !== 'object') {
    throw new Error('Index des ressources Minecraft invalide.');
  }
  const assets = Object.values(assetIndex.objects);
  const pending = [];
  for (const asset of assets) {
    if (!/^[a-f0-9]{40}$/i.test(asset?.hash || '') || !Number.isSafeInteger(asset.size) || asset.size < 0) {
      throw new Error('Un asset de l’index Minecraft est invalide.');
    }
    const destination = path.join(gameDir, 'assets', 'objects', asset.hash.slice(0, 2), asset.hash);
    if (!await fileMatchesAsset(destination, asset)) pending.push({ ...asset, destination });
  }
  if (!pending.length) return 0;
  let next = 0, completed = 0, firstError;
  const worker = async () => {
    while (true) {
      const index = next++;
      if (index >= pending.length || firstError) return;
      const asset = pending[index];
      await fs.mkdir(path.dirname(asset.destination), { recursive: true });
      try { await downloadAsset(asset, asset.destination, fetcher); }
      catch (error) { firstError = error; return; }
      completed++;
      progress({ phase: 'game', detail: `Réparation des ressources Minecraft (${completed}/${pending.length})`, percent: Math.round(completed / pending.length * 100) });
    }
  };
  await Promise.all(Array.from({ length: Math.min(4, pending.length) }, worker));
  if (firstError) throw firstError;
  return completed;
}
async function isAssetInstallFailure(error) {
  const pending = [error], visited = new Set();
  while (pending.length) {
    const current = pending.shift();
    if (!current || visited.has(current)) continue;
    visited.add(current);
    if (/errors during install minecraft .*'s assets/i.test(current.message || '')) return true;
    if (current.errors && Symbol.iterator in Object(current.errors)) pending.push(...current.errors);
    if (current.cause) pending.push(current.cause);
    if (current.error) pending.push(current.error);
  }
  return false;
}
function minecraftLibraryPath(gameDir, coordinate) {
  const match = /^\[([A-Za-z0-9_.-]+):([A-Za-z0-9_.-]+):([A-Za-z0-9_.+-]+)(?::([A-Za-z0-9_.+-]+))?(?:@([A-Za-z0-9]+))?\]$/.exec(coordinate || '');
  if (!match) throw new Error('Un artefact NeoForge requis est invalide.');
  const [, group, artifact, version, classifier, extension = 'jar'] = match;
  const groupParts = group.split('.');
  if (groupParts.some(part => !part || part === '.' || part === '..')) throw new Error('Un groupe Maven NeoForge est invalide.');
  const filename = `${artifact}-${version}${classifier ? `-${classifier}` : ''}.${extension}`;
  return path.join(gameDir, 'libraries', ...groupParts, artifact, version, filename);
}
async function fileSha1OrEmpty(file) {
  try {
    const hash = crypto.createHash('sha1');
    for await (const chunk of createReadStream(file)) hash.update(chunk);
    return hash.digest('hex');
  } catch (error) {
    if (error.code === 'ENOENT') return '';
    throw error;
  }
}
async function installNeoForgeWithRecovery(installer, version, gameDir, javaPath, progress = () => {}) {
  try {
    return await installer.installNeoForged('neoforge', version, gameDir, { java: javaPath });
  } catch (error) {
    if (!/Input file not found: .*client-.*-slim\.jar/i.test(error.message || '')) throw error;
    const profilePath = path.join(gameDir, 'versions', `neoforge-${version}`, 'install_profile.json');
    let profile;
    try { profile = JSON.parse(await fs.readFile(profilePath, 'utf8')); }
    catch (profileError) { throw new Error(`Le profil NeoForge à reprendre est illisible : ${profileError.message}`, { cause: error }); }
    const splitter = profile.processors?.find(processor =>
      processor.jar?.includes('jarsplitter') && processor.args?.includes('{MC_SLIM}') && processor.args?.includes('{MC_EXTRA}') &&
      (!processor.sides || processor.sides.includes('client'))
    );
    if (!splitter || typeof installer.installByProfile !== 'function') throw error;
    splitter.outputs = { ...splitter.outputs };
    for (const key of ['MC_SLIM', 'MC_EXTRA']) {
      const notation = profile.data?.[key]?.client;
      const output = minecraftLibraryPath(gameDir, notation);
      splitter.outputs[`{${key}}`] = await fileSha1OrEmpty(output);
    }
    progress({ phase: 'loader', detail: 'Reprise de la génération des fichiers NeoForge manquants', percent: null });
    try { await installer.installByProfile(profile, gameDir, { java: javaPath }); }
    catch (recoveryError) { throw new Error(`Impossible de générer les fichiers client NeoForge : ${recoveryError.message}`, { cause: error }); }
    const versionId = safeVersion(profile.version);
    for (const key of ['MC_SLIM', 'MC_EXTRA', 'MC_SRG']) {
      const output = minecraftLibraryPath(gameDir, profile.data?.[key]?.client);
      if (!await fileSha1OrEmpty(output)) throw new Error(`NeoForge n’a pas généré le fichier requis : ${path.basename(output)}`);
    }
    return versionId;
  }
}
async function installWithRetries(runInstall, onRetry = () => {}) {
  const maxAttempts = 3;
  for (let attempt = 1; ; attempt++) {
    try { return await runInstall(); }
    catch (error) {
      const isAggregateDownload = error?.name === 'DownloadAggregateError' || error instanceof AggregateError;
      const assetFailure = await isAssetInstallFailure(error);
      if (!isAggregateDownload || assetFailure || attempt >= maxAttempts) {
        if (assetFailure) throw error;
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
  try {
    await installWithRetries(
      () => installer.install(meta, gameDir, { librariesDownloadConcurrency: 4, assetsDownloadConcurrency: 4 }),
      (attempt, total) => progress({ phase: 'game', detail: `Échec temporaire du téléchargement, nouvelle tentative ${attempt}/${total}`, percent: null })
    );
  } catch (error) {
    if (!await isAssetInstallFailure(error)) throw error;
    let assetIndex;
    try {
      const indexPath = path.join(gameDir, 'assets', 'indexes', `${versionJson.assets}.json`);
      assetIndex = JSON.parse(await fs.readFile(indexPath, 'utf8'));
    } catch (indexError) {
      throw new Error(`L’index des ressources Minecraft est illisible : ${indexError.message}`, { cause: error });
    }
    const repaired = await repairMissingAssets(gameDir, assetIndex, progress);
    if (!repaired) throw error;
    progress({ phase: 'game', detail: `${repaired} ressources Minecraft réparées`, percent: 100 });
  }
  let versionId = version;
  if (mc.loader === 'forge') {
    progress({ phase: 'loader', detail: `Installation de Forge ${mc.loaderVersion}`, percent: null });
    versionId = await installer.installForge({ version: mc.loaderVersion, mcversion: version }, gameDir, { java: javaPath });
  } else if (mc.loader === 'neoforge') {
    progress({ phase: 'loader', detail: `Installation de NeoForge ${mc.loaderVersion}`, percent: null });
    versionId = await installNeoForgeWithRecovery(installer, mc.loaderVersion, gameDir, javaPath, progress);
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
module.exports = { prepareGame, launchGame, safeVersion, connectionArgs, configurationIssues, errorDetails, installWithRetries, repairMissingAssets, installNeoForgeWithRecovery };

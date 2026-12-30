const fs = require('node:fs/promises');
const path = require('node:path');
const crypto = require('node:crypto');
const { createReadStream, createWriteStream } = require('node:fs');
const { Readable } = require('node:stream');
const { pipeline } = require('node:stream/promises');

const allowedRoots = new Set(['mods', 'config', 'resourcepacks', 'shaderpacks']);
function safeRelative(value) {
  if (typeof value !== 'string' || value.includes('\\') || value.includes(':') || value.includes('\0')) throw new Error('Chemin invalide dans le manifeste.');
  const parts = value.split('/');
  if (parts.length < 2 || !allowedRoots.has(parts[0]) || parts.some(p => !p || p === '.' || p === '..' || /[<>"|?*\x00-\x1f]/.test(p) || /[. ]$/.test(p) || /^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i.test(p))) throw new Error(`Chemin interdit : ${value}`);
  return parts.join('/');
}
function httpsUrl(value) {
  const url = new URL(value);
  if (url.protocol !== 'https:' || url.username || url.password) throw new Error('Une URL HTTPS est nécessaire.');
  return url.href;
}
function validateManifest(manifest) {
  if (manifest?.schemaVersion !== 1 || typeof manifest.release !== 'string' || !Array.isArray(manifest.files)) throw new Error('Manifeste Aragonite invalide.');
  const seen = new Set();
  const files = manifest.files.map(file => {
    const relative = safeRelative(file.path);
    const key = relative.toLowerCase();
    if (seen.has(key)) throw new Error(`Fichier en double : ${relative}`);
    seen.add(key);
    if (!/^[a-f0-9]{64}$/i.test(file.sha256 || '') || !Number.isSafeInteger(file.size) || file.size < 0) throw new Error(`Intégrité invalide : ${relative}`);
    return { path: relative, url: httpsUrl(file.url), sha256: file.sha256.toLowerCase(), size: file.size };
  });
  return { schemaVersion: 1, release: manifest.release, files };
}
async function digest(file) {
  const hash = crypto.createHash('sha256');
  for await (const chunk of createReadStream(file)) hash.update(chunk);
  return hash.digest('hex');
}
async function fileMatches(file, expected) {
  try { const stat = await fs.lstat(file); return stat.isFile() && stat.size === expected.size && await digest(file) === expected.sha256; }
  catch { return false; }
}
async function ensureSafePath(root, relative) {
  const parts = safeRelative(relative).split('/');
  let current = root;
  for (const part of parts.slice(0, -1)) {
    current = path.join(current, part);
    await fs.mkdir(current, { recursive: false }).catch(error => { if (error.code !== 'EEXIST') throw error; });
    const stat = await fs.lstat(current);
    if (!stat.isDirectory() || stat.isSymbolicLink()) throw new Error(`Dossier non autorisé : ${part}`);
  }
  const dest = path.join(root, ...parts);
  const stat = await fs.lstat(dest).catch(error => { if (error.code === 'ENOENT') return null; throw error; });
  if (stat && (!stat.isFile() || stat.isSymbolicLink())) throw new Error(`Fichier non autorisé : ${relative}`);
  return dest;
}
async function downloadVerified(file, dest, onBytes = () => {}, fetcher = fetch) {
  const temp = `${dest}.${crypto.randomUUID()}.part`;
  try {
    const result = await fetcher(httpsUrl(file.url), { redirect: 'follow', signal: AbortSignal.timeout(600000) });
    if (!result.ok || !result.body) throw new Error(`Téléchargement impossible (${result.status}).`);
    if (result.url) httpsUrl(result.url);
    let bytes = 0;
    const stream = Readable.fromWeb(result.body);
    stream.on('data', chunk => { bytes += chunk.length; onBytes(bytes); if (bytes > file.size) stream.destroy(new Error('Taille supérieure au manifeste.')); });
    await pipeline(stream, createWriteStream(temp, { flags: 'wx' }));
    if (!await fileMatches(temp, file)) throw new Error(`Vérification SHA-256 échouée : ${file.path || path.basename(dest)}`);
    await fs.rename(temp, dest);
  } finally { await fs.rm(temp, { force: true }).catch(() => {}); }
}
async function loadManifest(url) {
  const response = await fetch(httpsUrl(url), { signal: AbortSignal.timeout(20000), redirect: 'follow' });
  if (!response.ok) throw new Error(`Manifeste indisponible (${response.status}).`);
  httpsUrl(response.url);
  return validateManifest(await response.json());
}
async function syncManifest(root, manifest, progress = () => {}, fetcher = fetch) {
  const checked = validateManifest(manifest);
  await fs.mkdir(root, { recursive: true });
  const statePath = path.join(root, '.aragonite-manifest.json');
  let previous = [];
  try { previous = JSON.parse(await fs.readFile(statePath, 'utf8')).files || []; } catch {}
  const pending = [];
  for (const file of checked.files) {
    const dest = await ensureSafePath(root, file.path);
    if (!await fileMatches(dest, file)) pending.push({ ...file, dest });
  }
  const total = pending.reduce((sum, item) => sum + item.size, 0);
  let complete = 0;
  for (const file of pending) {
    progress({ phase: 'mods', detail: file.path, percent: total ? Math.round(100 * complete / total) : 100 });
    let last = 0;
    await downloadVerified(file, file.dest, bytes => {
      last = bytes;
      progress({ phase: 'mods', detail: file.path, percent: total ? Math.round(100 * (complete + last) / total) : 100 });
    }, fetcher);
    complete += file.size;
  }
  const current = new Set(checked.files.map(f => f.path.toLowerCase()));
  for (const old of previous) {
    if (!old || typeof old.path !== 'string' || current.has(old.path.toLowerCase())) continue;
    const obsolete = await ensureSafePath(root, old.path);
    if (await fileMatches(obsolete, old)) await fs.rm(obsolete, { force: true });
  }
  const temp = `${statePath}.${crypto.randomUUID()}.tmp`;
  await fs.writeFile(temp, JSON.stringify(checked, null, 2));
  await fs.rename(temp, statePath);
  progress({ phase: 'mods', detail: 'Mods vérifiés et à jour', percent: 100 });
  return { release: checked.release, total: checked.files.length, downloaded: pending.length };
}
module.exports = { safeRelative, httpsUrl, validateManifest, digest, fileMatches, downloadVerified, loadManifest, syncManifest };

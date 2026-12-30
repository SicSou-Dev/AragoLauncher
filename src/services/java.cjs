const fs = require('node:fs/promises');
const path = require('node:path');
const { execFile } = require('node:child_process');
const { promisify } = require('node:util');
const { downloadVerified } = require('./manifest.cjs');
const run = promisify(execFile);
const command = process.platform === 'win32' ? 'java.exe' : 'java';
async function javaVersion(exe) {
  try { const { stdout, stderr } = await run(exe, ['-version'], { timeout: 10000, windowsHide: true }); const version = (stdout + stderr).match(/version\s+"(?:1\.)?(\d+)/); return version ? Number(version[1]) : null; } catch { return null; }
}
async function findJava(root, depth = 0) {
  if (depth > 5) return null;
  const direct = path.join(root, 'bin', command);
  try { if ((await fs.stat(direct)).isFile()) return direct; } catch {}
  for (const e of await fs.readdir(root, { withFileTypes: true }).catch(() => [])) if (e.isDirectory()) { const hit = await findJava(path.join(root, e.name), depth + 1); if (hit) return hit; }
  return null;
}
async function ensureJava(root, major, customPath, progress) {
  if (!Number.isInteger(major) || major < 8 || major > 30) throw new Error('Version Java non valide.');
  if (customPath) { if (await javaVersion(customPath) === major) return customPath; throw new Error(`Le Java sélectionné doit être Java ${major}.`); }
  const installed = path.join(root, `java-${major}`);
  const bundled = await findJava(installed);
  if (bundled && await javaVersion(bundled) === major) return bundled;
  if (await javaVersion(command) === major) return command;
  const architecture = { x64: 'x64', arm64: 'aarch64' }[process.arch]; const os = { win32: 'windows', darwin: 'mac', linux: 'linux' }[process.platform];
  if (!architecture || !os) throw new Error('Architecture Java non prise en charge.');
  progress({ phase: 'java', detail: `Téléchargement de Java ${major}`, percent: 0 });
  const url = `https://api.adoptium.net/v3/assets/latest/${major}/hotspot?architecture=${architecture}&image_type=jre&os=${os}&vendor=eclipse`;
  const res = await fetch(url, { signal: AbortSignal.timeout(25000) });
  if (!res.ok) throw new Error('Java automatique indisponible. Installe Java manuellement, puis sélectionne-le dans les paramètres.');
  const data = await res.json(); const archive = data?.[0]?.binary?.package;
  if (!archive?.link || !archive?.checksum || !Number.isSafeInteger(archive.size)) throw new Error('Aucun Java compatible disponible.');
  await fs.mkdir(root, { recursive: true });
  const archivePath = path.join(root, `java-${major}.${os === 'windows' ? 'zip' : 'tar.gz'}`);
  const staging = await fs.mkdtemp(path.join(root, `java-${major}-tmp-`));
  try {
    await downloadVerified({ url: archive.link, size: archive.size, sha256: archive.checksum.toLowerCase(), path: archive.name }, archivePath, bytes => progress({ phase: 'java', detail: `Téléchargement de Java ${major}`, percent: Math.round(bytes / archive.size * 100) }));
    progress({ phase: 'java', detail: 'Installation de Java', percent: 100 });
    await run('tar', ['-xf', archivePath, '-C', staging], { timeout: 180000, windowsHide: true });
    const exe = await findJava(staging);
    if (!exe || await javaVersion(exe) !== major) throw new Error('Installation Java non valide.');
    const relative = path.relative(staging, exe);
    if (await fs.stat(installed).catch(() => null)) throw new Error(`Dossier Java existant mais incompatible : ${installed}. Supprime uniquement ce dossier ou sélectionne un Java valide.`);
    await fs.rename(staging, installed);
    return path.join(installed, relative);
  } finally { await fs.rm(archivePath, { force: true }).catch(() => {}); await fs.rm(staging, { recursive: true, force: true }).catch(() => {}); }
}
module.exports = { ensureJava, javaVersion };

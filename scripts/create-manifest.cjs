const fs = require('node:fs/promises');
const path = require('node:path');
const { validateManifest, digest, httpsUrl } = require('../src/services/manifest.cjs');
async function main() {
  const [folder, baseUrl, release = '1.0.0', output = 'manifest.json'] = process.argv.slice(2);
  if (!folder || !baseUrl) throw new Error('Usage : npm run manifest -- <dossier> <url-HTTPS-des-fichiers> <version> [output.json]');
  const root = path.resolve(folder); const base = httpsUrl(baseUrl).replace(/\/$/, ''); const files = [];
  async function walk(dir, relative) {
    const entries = await fs.readdir(dir, { withFileTypes: true });
    for (const entry of entries.sort((a,b) => a.name.localeCompare(b.name))) {
      const p = path.join(dir, entry.name); const r = `${relative}/${entry.name}`;
      if (entry.isSymbolicLink()) throw new Error(`Lien symbolique refusé : ${r}`);
      if (entry.isDirectory()) await walk(p, r);
      else if (entry.isFile()) { const stat = await fs.stat(p); files.push({ path: r, url: `${base}/${r.split('/').map(encodeURIComponent).join('/')}`, size: stat.size, sha256: await digest(p) }); }
    }
  }
  for (const rootName of ['mods','config','resourcepacks','shaderpacks']) {
    const folderPath = path.join(root, rootName); const stat = await fs.lstat(folderPath).catch(error => { if (error.code === 'ENOENT') return null; throw error; });
    if (stat) { if (!stat.isDirectory() || stat.isSymbolicLink()) throw new Error(`Dossier non autorisé : ${rootName}`); await walk(folderPath, rootName); }
  }
  const result = validateManifest({ schemaVersion: 1, release, files });
  await fs.writeFile(output, JSON.stringify(result, null, 2));
  console.log(`${result.files.length} fichiers vérifiés. Manifeste écrit : ${output}`);
}
main().catch(error => { console.error(error.message); process.exitCode = 1; });

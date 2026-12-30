const fs = require('node:fs/promises');
const path = require('node:path');
const { createHash } = require('node:crypto');
const { digest, validateManifest, safeRelative } = require('../src/services/manifest.cjs');
async function main() {
  const [source, repo, tag, output = 'release-modpack'] = process.argv.slice(2);
  if (!source || !/^[\w.-]+\/[\w.-]+$/.test(repo || '') || !/^[\w.-]+$/.test(tag || '')) throw new Error('Usage : npm run manifest:github -- <dossier-modpack> <propriétaire/dépôt> <tag> [dossier-sortie]');
  const root = path.resolve(source), out = path.resolve(output);
  if (out === root || out.startsWith(root + path.sep)) throw new Error('Le dossier de sortie doit être distinct du dossier du modpack.');
  await fs.mkdir(out, { recursive: false }).catch(error => { if (error.code !== 'EEXIST') throw error; });
  if ((await fs.readdir(out)).length) throw new Error('Le dossier de sortie doit être vide.');
  const files = [];
  async function walk(dir, relative) {
    for (const entry of (await fs.readdir(dir, { withFileTypes: true })).sort((a,b) => a.name.localeCompare(b.name))) {
      const location = path.join(dir, entry.name), logical = `${relative}/${entry.name}`;
      if (entry.isSymbolicLink()) throw new Error(`Lien symbolique refusé : ${logical}`);
      if (entry.isDirectory()) await walk(location, logical);
      else if (entry.isFile()) {
        safeRelative(logical);
        const sha256 = await digest(location), size = (await fs.stat(location)).size;
        const pathHash = createHash('sha256').update(logical).digest('hex').slice(0, 16);
        const assetName = `${pathHash}-${sha256.slice(0, 12)}-${entry.name.replace(/[^\w.-]/g, '_').slice(-80)}`;
        await fs.copyFile(location, path.join(out, assetName), require('node:fs').constants.COPYFILE_EXCL);
        files.push({ path: logical, url: `https://github.com/${repo}/releases/download/${encodeURIComponent(tag)}/${encodeURIComponent(assetName)}`, size, sha256 });
      }
    }
  }
  for (const name of ['mods','config','resourcepacks','shaderpacks']) {
    const dir = path.join(root, name); const stat = await fs.lstat(dir).catch(error => { if (error.code === 'ENOENT') return null; throw error; });
    if (stat) { if (!stat.isDirectory() || stat.isSymbolicLink()) throw new Error(`Dossier non autorisé : ${dir}`); await walk(dir, name); }
  }
  await fs.writeFile(path.join(out, 'manifest.json'), JSON.stringify(validateManifest({ schemaVersion: 1, release: tag, files }), null, 2));
  console.log(`${files.length} fichiers prêts à publier avec manifest.json dans ${output}.`);
}
main().catch(error => { console.error(error.message); process.exitCode = 1; });

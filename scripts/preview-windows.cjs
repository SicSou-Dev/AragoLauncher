const http = require('node:http');
const fs = require('node:fs');
const fsp = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
const { spawn } = require('node:child_process');
const { pingServer } = require('../src/services/server.cjs');

const root = path.resolve(__dirname, '..');
const ui = path.join(root, 'src', 'ui');
const config = require('../config/aragonite.json');
const pkg = require('../package.json');
const maxRamMb = Math.max(1024, Math.floor(os.totalmem() / 1024 / 1024 * .75 / 512) * 512);
const types = { '/': ['index.html', 'text/html; charset=utf-8'], '/styles.css': ['styles.css', 'text/css; charset=utf-8'], '/app.js': ['app.js', 'text/javascript; charset=utf-8'], '/preview-bridge.js': ['preview-bridge.js', 'text/javascript; charset=utf-8'], '/hero-image.png': ['hero-image.png', 'image/png'], '/node_modules/skinview3d/bundles/skinview3d.bundle.js': ['../../node_modules/skinview3d/bundles/skinview3d.bundle.js', 'text/javascript; charset=utf-8'] };

function sendJson(res, data) { res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' }); res.end(JSON.stringify(data)); }
function previewState() {
  const { brand, server, minecraft } = config;
  const issues = [];
  if (!server.host) issues.push('adresse du serveur');
  if (!minecraft.version) issues.push('version Minecraft');
  if (minecraft.loader !== 'vanilla' && !minecraft.loaderVersion) issues.push('version du modloader');
  return { preview: true, config: { brand, server, minecraft, manifestConfigured: false, updateConfigured: false }, settings: { ramMb: Math.min(4096, maxRamMb), javaPath: '', closeOnLaunch: false, offlineUsername: 'Joueur' }, account: { name: 'Joueur', offline: true }, version: pkg.version, game: { phase: 'idle', detail: 'Aperçu interactif du launcher', percent: null }, updater: { state: 'disabled', detail: 'Mises à jour disponibles dans l’application complète' }, maxRamMb, issues, logs: [] };
}
const server = http.createServer(async (req, res) => {
  try {
    if (req.method !== 'GET' || !req.url) { res.writeHead(405); res.end(); return; }
    if (req.url === '/api/state') return sendJson(res, previewState());
    if (req.url === '/api/server') return sendJson(res, await pingServer(config.server.host, config.server.port || 25565));
    const file = types[req.url];
    if (!file) { res.writeHead(404); res.end(); return; }
    const data = await fsp.readFile(path.join(ui, file[0]));
    res.writeHead(200, { 'Content-Type': file[1], 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' }); res.end(data);
  } catch { if (!res.headersSent) res.writeHead(500); res.end(); }
});

function findBrowser() {
  const locations = [process.env.PROGRAMFILES, process.env['PROGRAMFILES(X86)'], process.env.LOCALAPPDATA].filter(Boolean);
  const candidates = locations.flatMap(base => [path.join(base, 'Google', 'Chrome', 'Application', 'chrome.exe'), path.join(base, 'Microsoft', 'Edge', 'Application', 'msedge.exe')]);
  return candidates.find(file => fs.existsSync(file));
}
server.on('error', error => { console.error(error.message); process.exitCode = 1; });
server.listen(0, '127.0.0.1', async () => {
  const url = `http://127.0.0.1:${server.address().port}/`;
  console.log(`Apercu Aragonite : ${url}`);
  const browser = findBrowser();
  if (!browser) { console.log('Copie cette adresse dans ton navigateur pour ouvrir le launcher.'); return; }
  const profile = await fsp.mkdtemp(path.join(os.tmpdir(), 'aragonite-preview-'));
  const child = spawn(browser, [`--app=${url}`, '--window-size=1280,820', `--user-data-dir=${profile}`, '--no-first-run', '--disable-default-apps', '--disable-extensions', '--no-default-browser-check'], { stdio: 'ignore', windowsHide: false });
  child.on('error', error => console.error(`Impossible d’ouvrir la fenêtre : ${error.message}\nAdresse : ${url}`));
  child.on('close', code => { if (code === 0) server.close(); else console.log(`Ouvre l’adresse ${url} dans ton navigateur.`); });
});

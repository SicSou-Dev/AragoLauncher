const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
const net = require('node:net');
const { createHash } = require('node:crypto');
const { execFile } = require('node:child_process');
const { promisify } = require('node:util');
const { safeRelative, validateManifest, syncManifest } = require('../src/services/manifest.cjs');
const { varint, readVarint, packet, pingServer } = require('../src/services/server.cjs');
const { connectionArgs, safeVersion, configurationIssues, errorDetails, installWithRetries, repairMissingAssets, installNeoForgeWithRecovery } = require('../src/services/game.cjs');
const { offlineSession } = require('../src/services/offline.cjs');
const { inspectSkinPng, maxSkinBytes } = require('../src/services/skin.cjs');
const { fetchAccountSkin } = require('../src/services/skin-profile.cjs');
function item(filename, content) { const bytes = Buffer.from(content); return { path: filename, url: `https://example.test/${filename}`, sha256: createHash('sha256').update(bytes).digest('hex'), size: bytes.length }; }
test('manifest: reject traversal, duplicate paths and insecure URLs', () => {
  assert.equal(safeRelative('mods/test.jar'), 'mods/test.jar');
  for (const filename of ['../test.jar','mods/../test.jar','mods\\test.jar','mods/CON.txt','mods/foo.','mods//file.jar','/mods/file.jar','saves/test.dat']) assert.throws(() => safeRelative(filename));
  assert.throws(() => validateManifest({ schemaVersion: 1, release: 'x', files: [item('mods/file.jar','a'), item('mods/FILE.jar','b')] }));
  assert.throws(() => validateManifest({ schemaVersion: 1, release: 'x', files: [{ ...item('mods/file.jar','a'), url: 'http://example.test/file' }] }));
});
test('manifest: synchronize changed files only, preserve personal files, remove obsolete managed files', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'aragonite-test-')); t.after(() => fs.rm(root, { recursive: true, force: true }));
  let downloads = 0;
  const data = new Map([['mods/a.jar','a1'],['mods/b.jar','b1']]);
  const fakeFetch = async url => { downloads++; return new Response(data.get(new URL(url).pathname.slice(1))); };
  const initial = { schemaVersion: 1, release:'1', files:[item('mods/a.jar','a1'),item('mods/b.jar','b1')] };
  assert.equal((await syncManifest(root, initial, () => {}, fakeFetch)).downloaded, 2);
  await fs.writeFile(path.join(root,'mods','personal.jar'),'user');
  assert.equal((await syncManifest(root, initial, () => {}, fakeFetch)).downloaded, 0);
  data.set('mods/a.jar','a2');
  const updated = { schemaVersion: 1, release:'2', files:[item('mods/a.jar','a2')] };
  assert.equal((await syncManifest(root, updated, () => {}, fakeFetch)).downloaded, 1);
  assert.equal(await fs.readFile(path.join(root,'mods','a.jar'),'utf8'),'a2');
  assert.equal(await fs.readFile(path.join(root,'mods','personal.jar'),'utf8'),'user');
  await assert.rejects(fs.stat(path.join(root,'mods','b.jar')), { code:'ENOENT' });
  assert.equal(downloads, 3);
});
test('manifest: corrupted download cannot replace an existing verified file', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'aragonite-test-')); t.after(() => fs.rm(root,{ recursive:true, force:true }));
  await fs.mkdir(path.join(root,'mods')); await fs.writeFile(path.join(root,'mods','a.jar'),'good');
  await assert.rejects(syncManifest(root,{schemaVersion:1,release:'bad',files:[item('mods/a.jar','new!')]},()=>{}, async()=>new Response('evil')), /SHA-256/);
  assert.equal(await fs.readFile(path.join(root,'mods','a.jar'),'utf8'),'good');
});
test('Minecraft ping packet VarInt', () => {
  for (const value of [0,1,127,128,255,25565,2147483647]) assert.equal(readVarint(varint(value)).value,value);
  assert.equal(readVarint(Buffer.from([128])),null);
});
test('Minecraft status reports the actual player counts', async t => {
  const server = net.createServer(socket => {
    socket.once('data', () => {
      const json = Buffer.from(JSON.stringify({version:{name:'1.21.1'},players:{online:7,max:100}}));
      socket.end(packet(Buffer.concat([varint(0), varint(json.length), json])));
    });
  });
  try { await new Promise((resolve,reject) => { server.once('error',reject); server.listen(0,'127.0.0.1',resolve); }); }
  catch(error) { if (['EACCES','EPERM'].includes(error.code)) return t.skip('Local TCP binding unavailable in sandbox'); throw error; }
  t.after(() => new Promise(resolve => server.close(resolve)));
  const status = await pingServer('127.0.0.1',server.address().port,{srv:false});
  assert.equal(status.state,'online'); assert.equal(status.online,7); assert.equal(status.max,100);
});
test('Server unavailable or unconfigured never displays invented counts', async () => {
  assert.deepEqual(await pingServer(''),{state:'unconfigured',online:null,max:null});
});
test('Direct connection options use Quick Play for recent Minecraft versions', () => {
  const server = {host:'play.aragonite.fr',port:25565};
  assert.deepEqual(connectionArgs('1.21.1',server), { extraMCArgs:['--quickPlayMultiplayer','play.aragonite.fr:25565'] });
  assert.deepEqual(connectionArgs('1.19.4',server), {server:{ip:server.host,port:25565}});
  assert.throws(() => safeVersion('../bad'));
});
test('NeoForge can launch without a modpack manifest', () => {
  const config = { server: { host:'play.aragonite.fr' }, minecraft: { version:'1.21.1', loader:'neoforge', loaderVersion:'21.1.218' } };
  assert.deepEqual(configurationIssues(config), []);
  assert.deepEqual(configurationIssues({ ...config, minecraft: { ...config.minecraft, loaderVersion:'' } }), ['version du modloader']);
});
test('NeoForge retries the client JAR splitter when its slim JAR was skipped', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'aragonite-neoforge-test-')); t.after(() => fs.rm(root, { recursive: true, force: true }));
  const profile = {
    version: 'neoforge-21.1.218',
    data: {
      MC_SLIM: { client: '[net.minecraft:client:1.21.1-20240808.144430:slim]' },
      MC_EXTRA: { client: '[net.minecraft:client:1.21.1-20240808.144430:extra]' },
      MC_SRG: { client: '[net.minecraft:client:1.21.1-20240808.144430:srg]' }
    },
    processors: [{
      jar: 'net.neoforged:mergetool:1.0:jarsplitter',
      args: ['--slim', '{MC_SLIM}', '--extra', '{MC_EXTRA}'],
      sides: ['client']
    }]
  };
  await fs.mkdir(path.join(root, 'versions', profile.version), { recursive: true });
  await fs.writeFile(path.join(root, 'versions', profile.version, 'install_profile.json'), JSON.stringify(profile));
  const generated = [];
  const installer = {
    installNeoForged: async () => { throw new Error('Input file not found: C:\\instance\\libraries\\net\\minecraft\\client\\client-1.21.1-slim.jar'); },
    installByProfile: async (recoveredProfile, gameDir, options) => {
      assert.equal(options.java, 'java.exe');
      const step = recoveredProfile.processors[0];
      assert.deepEqual(Object.keys(step.outputs).sort(), ['{MC_EXTRA}', '{MC_SLIM}']);
      assert.equal(step.outputs['{MC_SLIM}'], '');
      for (const [key, classifier] of [['MC_SLIM', 'slim'], ['MC_EXTRA', 'extra'], ['MC_SRG', 'srg']]) {
        const output = path.join(gameDir, 'libraries', 'net', 'minecraft', 'client', '1.21.1-20240808.144430', `client-1.21.1-20240808.144430-${classifier}.jar`);
        await fs.mkdir(path.dirname(output), { recursive: true });
        await fs.writeFile(output, `${key} generated`);
        generated.push(output);
      }
    }
  };
  const updates = [];
  assert.equal(await installNeoForgeWithRecovery(installer, '21.1.218', root, 'java.exe', update => updates.push(update)), 'neoforge-21.1.218');
  assert.equal(generated.length, 3);
  assert.equal(updates[0].phase, 'loader');
});
test('NeoForge does not retry unrelated installation failures', async () => {
  const failure = new Error('Network unavailable');
  let retries = 0;
  await assert.rejects(installNeoForgeWithRecovery({
    installNeoForged: async () => { throw failure; },
    installByProfile: async () => { retries++; }
  }, '21.1.218', os.tmpdir(), 'java.exe'), error => error === failure);
  assert.equal(retries, 0);
});
test('Minecraft downloads retry aggregate network failures and preserve their underlying detail', async () => {
  let attempts = 0, retries = 0;
  const result = await installWithRetries(async () => {
    attempts++;
    if (attempts === 1) {
      const cause = Object.assign(new Error('HTTP 503'), { urls: ['https://resources.download.minecraft.net/test'] });
      const error = new AggregateError([cause], 'Multiple errors occurred during download process');
      error.name = 'DownloadAggregateError';
      throw error;
    }
    return 'installed';
  }, () => { retries++; });
  assert.equal(result, 'installed');
  assert.equal(attempts, 2);
  assert.equal(retries, 1);

  let assetAttempts = 0;
  await assert.rejects(installWithRetries(async () => {
    assetAttempts++;
    throw new AggregateError([], "Errors during install Minecraft 1.21.1's assets");
  }), /Errors during install Minecraft/);
  assert.equal(assetAttempts, 1);

  const cause = Object.assign(new Error('Connection reset'), { code: 'ECONNRESET', url: 'https://resources.download.minecraft.net/test' });
  const failure = new Error('Installation failed', { cause: new AggregateError([cause]) });
  assert.ok(errorDetails(failure).some(detail => detail.includes('ECONNRESET') && detail.includes('resources.download.minecraft.net')));
});
test('Minecraft asset recovery downloads only missing or corrupt objects and verifies SHA-1', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'aragonite-assets-test-')); t.after(() => fs.rm(root, { recursive: true, force: true }));
  const valid = Buffer.from('cached asset');
  const missing = Buffer.from('download this asset');
  const corrupt = Buffer.from('verified replacement');
  const asset = bytes => ({ hash: createHash('sha1').update(bytes).digest('hex'), size: bytes.length });
  const index = { objects: { valid: asset(valid), missing: asset(missing), corrupt: asset(corrupt) } };
  const objectPath = item => path.join(root, 'assets', 'objects', item.hash.slice(0, 2), item.hash);
  for (const item of Object.values(index.objects)) await fs.mkdir(path.dirname(objectPath(item)), { recursive: true });
  await fs.writeFile(objectPath(index.objects.valid), valid);
  await fs.writeFile(objectPath(index.objects.corrupt), Buffer.alloc(0));
  const requested = [];
  const byHash = new Map([[index.objects.missing.hash, missing], [index.objects.corrupt.hash, corrupt]]);
  const repaired = await repairMissingAssets(root, index, () => {}, async url => {
    const hash = new URL(url).pathname.split('/').pop();
    requested.push(hash);
    return new Response(byHash.get(hash));
  });
  assert.equal(repaired, 2);
  assert.deepEqual(new Set(requested), new Set([index.objects.missing.hash, index.objects.corrupt.hash]));
  assert.deepEqual(await fs.readFile(objectPath(index.objects.valid)), valid);
  assert.deepEqual(await fs.readFile(objectPath(index.objects.missing)), missing);
  assert.deepEqual(await fs.readFile(objectPath(index.objects.corrupt)), corrupt);
  assert.equal(await repairMissingAssets(root, index, () => {}, async () => { throw new Error('Already valid objects must not be downloaded again.'); }), 0);
});
test('Minecraft asset recovery refuses a response with the wrong official hash', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'aragonite-assets-test-')); t.after(() => fs.rm(root, { recursive: true, force: true }));
  const expected = Buffer.from('expected');
  const asset = { hash: createHash('sha1').update(expected).digest('hex'), size: expected.length };
  await assert.rejects(repairMissingAssets(root, { objects: { test: asset } }, () => {}, async () => new Response('tampered')), /SHA-1/);
  const target = path.join(root, 'assets', 'objects', asset.hash.slice(0, 2), asset.hash);
  await assert.rejects(fs.stat(target), { code: 'ENOENT' });
});
test('Offline Minecraft session uses a deterministic UUID without official account', () => {
  const session = offlineSession('Steve');
  assert.equal(session.id, '5627dd98e6be3c21b8a8e92344183641');
  assert.equal(session.name, 'Steve');
  assert.equal(session.accessToken, '0');
  assert.equal(session.offline, true);
  assert.throws(() => offlineSession('nom invalide!'));
  assert.throws(() => offlineSession(''));
});
test('skin import accepts standard Minecraft PNG dimensions only', () => {
  const skin = (width, height) => {
    const bytes = Buffer.alloc(33);
    Buffer.from([0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a]).copy(bytes);
    bytes.writeUInt32BE(13, 8); bytes.write('IHDR', 12); bytes.writeUInt32BE(width, 16); bytes.writeUInt32BE(height, 20);
    return bytes;
  };
  assert.deepEqual(inspectSkinPng(skin(64,64)), { width:64, height:64 });
  assert.deepEqual(inspectSkinPng(skin(64,32)), { width:64, height:32 });
  assert.throws(() => inspectSkinPng(skin(128,128)), /64/);
  assert.throws(() => inspectSkinPng(Buffer.from('not png')), /PNG/);
  assert.throws(() => inspectSkinPng(Buffer.alloc(maxSkinBytes + 1)), /PNG/);
});
test('account skin lookup resolves the public Mojang skin for a Minecraft username', async () => {
  const png = Buffer.alloc(33);
  Buffer.from([0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a]).copy(png);
  png.writeUInt32BE(13, 8); png.write('IHDR', 12); png.writeUInt32BE(64, 16); png.writeUInt32BE(64, 20);
  const encoded = Buffer.from(JSON.stringify({ textures: { SKIN: { url: 'http://textures.minecraft.net/texture/testhash' } } })).toString('base64');
  const responses = [
    new Response(JSON.stringify({ id: 'a'.repeat(32) })),
    new Response(JSON.stringify({ properties: [{ name: 'textures', value: encoded }] })),
    new Response(png)
  ];
  const urls = [];
  const result = await fetchAccountSkin('Steve', async url => { urls.push(url); return responses.shift(); });
  assert.deepEqual(urls, [
    'https://api.mojang.com/users/profiles/minecraft/Steve',
    `https://sessionserver.mojang.com/session/minecraft/profile/${'a'.repeat(32)}`,
    'https://textures.minecraft.net/texture/testhash'
  ]);
  assert.deepEqual(result, png);
});
test('account skin lookup skips unknown or invalid usernames and rejects untrusted texture hosts', async () => {
  let requests = 0;
  assert.equal(await fetchAccountSkin('xy', async () => { requests++; }), null);
  assert.equal(await fetchAccountSkin('Missing', async () => new Response(null, { status: 404 })), null);
  assert.equal(requests, 0);

  const encoded = Buffer.from(JSON.stringify({ textures: { SKIN: { url: 'https://textures.minecraft.net.evil.test/texture/test' } } })).toString('base64');
  const responses = [new Response(JSON.stringify({ id: 'b'.repeat(32) })), new Response(JSON.stringify({ properties: [{ name: 'textures', value: encoded }] }))];
  await assert.rejects(fetchAccountSkin('Steve', async () => responses.shift()), /non autorisée/);
});
test('GitHub release manifest stages flat, collision-resistant assets', async t => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'aragonite-github-test-')); t.after(() => fs.rm(root,{recursive:true,force:true}));
  const source = path.join(root,'modpack'), output = path.join(root,'assets');
  await fs.mkdir(path.join(source,'mods'),{recursive:true}); await fs.mkdir(path.join(source,'config'),{recursive:true});
  await fs.writeFile(path.join(source,'mods','same name.jar'),'mod'); await fs.writeFile(path.join(source,'config','same name.jar'),'cfg');
  await promisify(execFile)(process.execPath,[path.join(__dirname,'../scripts/create-github-modpack.cjs'),source,'test/aragonite-mods','modpack-v1',output]);
  const manifest = validateManifest(JSON.parse(await fs.readFile(path.join(output,'manifest.json'),'utf8')));
  assert.equal(manifest.files.length,2);
  const filenames = (await fs.readdir(output)).filter(name=>name!=='manifest.json'); assert.equal(filenames.length,2);
  for (const file of manifest.files) { assert.match(file.url,/^https:\/\/github\.com\/test\/aragonite-mods\/releases\/download\/modpack-v1\//); assert.ok(filenames.includes(new URL(file.url).pathname.split('/').pop())); }
});

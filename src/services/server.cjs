const net = require('node:net');
const dns = require('node:dns/promises');
function varint(value) {
  let n = value >>> 0; const bytes = [];
  do { bytes.push((n & 127) | (n > 127 ? 128 : 0)); n >>>= 7; } while (n);
  return Buffer.from(bytes);
}
function readVarint(buffer, start = 0) {
  let value = 0;
  for (let i = 0; i < 5; i++) {
    if (start + i >= buffer.length) return null;
    const b = buffer[start + i]; value |= (b & 127) << (7 * i);
    if (!(b & 128)) return { value: value >>> 0, bytes: i + 1 };
  }
  throw new Error('Réponse serveur invalide');
}
function packet(data) { return Buffer.concat([varint(data.length), data]); }
async function pingServer(host, port = 25565, { timeout = 5000, srv = true } = {}) {
  if (!host) return { state: 'unconfigured', online: null, max: null };
  let target = host, targetPort = port;
  if (srv && port === 25565 && !net.isIP(host)) {
    try { const records = await Promise.race([dns.resolveSrv(`_minecraft._tcp.${host}`), new Promise(resolve => setTimeout(() => resolve([]), 1000))]); if (records.length) { const record = records.sort((a,b) => a.priority-b.priority)[0]; target = record.name; targetPort = record.port; } } catch {}
  }
  return new Promise(resolve => {
    const start = Date.now(); let buffer = Buffer.alloc(0); let done = false;
    const socket = net.createConnection({ host: target, port: targetPort });
    const finish = result => { if (done) return; done = true; socket.destroy(); resolve(result); };
    socket.setTimeout(timeout, () => finish({ state: 'offline', online: null, max: null }));
    socket.on('error', () => finish({ state: 'offline', online: null, max: null }));
    socket.on('close', () => finish({ state: 'offline', online: null, max: null }));
    socket.on('connect', () => {
      const address = Buffer.from(host, 'utf8'); const portBytes = Buffer.alloc(2); portBytes.writeUInt16BE(targetPort);
      const handshake = Buffer.concat([varint(0), varint(47), varint(address.length), address, portBytes, varint(1)]);
      socket.write(Buffer.concat([packet(handshake), packet(varint(0))]));
    });
    socket.on('data', chunk => {
      buffer = Buffer.concat([buffer, chunk]);
      if (buffer.length > 1024 * 1024) return finish({ state: 'offline', online: null, max: null });
      try {
        const length = readVarint(buffer); if (!length || buffer.length < length.bytes + length.value) return;
        const body = buffer.subarray(length.bytes, length.bytes + length.value);
        const type = readVarint(body); if (!type || type.value !== 0) throw new Error('Type');
        const size = readVarint(body, type.bytes); if (!size) throw new Error('Length');
        const offset = type.bytes + size.bytes; if (offset + size.value > body.length) throw new Error('Truncated');
        const status = JSON.parse(body.subarray(offset, offset + size.value).toString('utf8'));
        finish({ state: 'online', online: Number.isInteger(status.players?.online) ? status.players.online : null, max: Number.isInteger(status.players?.max) ? status.players.max : null, version: status.version?.name || '', latency: Date.now() - start });
      } catch { finish({ state: 'offline', online: null, max: null }); }
    });
  });
}
module.exports = { pingServer, varint, readVarint, packet };

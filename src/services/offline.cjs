const crypto = require('node:crypto');
const offlineNamePattern = /^[A-Za-z0-9_]{1,16}$/;
// Offline-only session: no Microsoft, Xbox or Minecraft service login is used.
function offlineSession(name) {
  if (typeof name !== 'string' || !offlineNamePattern.test(name)) throw new Error('Le pseudo hors-ligne doit contenir 1 à 16 caractères : lettres, chiffres ou tiret bas.');
  // Same deterministic offline UUID as Java's UUID.nameUUIDFromBytes("OfflinePlayer:" + name).
  const hash = crypto.createHash('md5').update(`OfflinePlayer:${name}`, 'utf8').digest();
  hash[6] = (hash[6] & 0x0f) | 0x30;
  hash[8] = (hash[8] & 0x3f) | 0x80;
  return { id: hash.toString('hex'), name, accessToken: '0', offline: true };
}
module.exports = { offlineSession, offlineNamePattern };

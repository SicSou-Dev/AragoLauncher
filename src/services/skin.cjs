'use strict';

const signature = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);
const maxSkinBytes = 1024 * 1024;

function inspectSkinPng(bytes) {
  if (!Buffer.isBuffer(bytes) || bytes.length < 33 || bytes.length > maxSkinBytes ||
      !bytes.subarray(0, 8).equals(signature) || bytes.readUInt32BE(8) !== 13 ||
      bytes.toString('ascii', 12, 16) !== 'IHDR') {
    throw new Error('Sélectionne un fichier PNG de skin valide (1 Mo maximum).');
  }
  const width = bytes.readUInt32BE(16);
  const height = bytes.readUInt32BE(20);
  if (width !== 64 || (height !== 64 && height !== 32)) {
    throw new Error('Le skin doit mesurer 64 × 64 ou 64 × 32 pixels.');
  }
  return { width, height };
}

module.exports = { inspectSkinPng, maxSkinBytes };

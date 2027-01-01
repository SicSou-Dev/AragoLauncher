'use strict';

const { inspectSkinPng, maxSkinBytes } = require('./skin.cjs');

const usernamePattern = /^[A-Za-z0-9_]{3,16}$/;
const profileUrl = 'https://api.mojang.com/users/profiles/minecraft/';
const sessionUrl = 'https://sessionserver.mojang.com/session/minecraft/profile/';

async function fetchAccountSkin(username, fetcher = fetch) {
  if (!usernamePattern.test(username || '')) return null;
  const options = { signal: AbortSignal.timeout(10000) };
  const lookup = await fetcher(`${profileUrl}${encodeURIComponent(username)}`, options);
  if (lookup.status === 204 || lookup.status === 404) return null;
  if (!lookup.ok) throw new Error(`Recherche du profil Minecraft impossible (${lookup.status}).`);
  const profile = await lookup.json();
  const id = String(profile.id || '').replace(/-/g, '').toLowerCase();
  if (!/^[a-f0-9]{32}$/i.test(id)) throw new Error('Le profil Minecraft renvoyé est invalide.');

  const sessionResponse = await fetcher(`${sessionUrl}${id}`, options);
  if (!sessionResponse.ok) throw new Error(`Skin du profil Minecraft indisponible (${sessionResponse.status}).`);
  const session = await sessionResponse.json();
  const texturesProperty = session.properties?.find(property => property.name === 'textures')?.value;
  if (!texturesProperty) return null;
  if (texturesProperty.length > 65536) throw new Error('Les informations du skin Minecraft sont trop volumineuses.');

  let textures;
  try { textures = JSON.parse(Buffer.from(texturesProperty, 'base64').toString('utf8')); }
  catch { throw new Error('Les informations du skin Minecraft sont illisibles.'); }
  const textureAddress = textures.textures?.SKIN?.url;
  if (!textureAddress) return null;
  const textureUrl = new URL(textureAddress);
  if (!['http:', 'https:'].includes(textureUrl.protocol) || textureUrl.hostname !== 'textures.minecraft.net' || textureUrl.username || textureUrl.password) {
    throw new Error('Le profil contient une adresse de skin non autorisée.');
  }
  textureUrl.protocol = 'https:';

  const imageResponse = await fetcher(textureUrl.href, options);
  if (!imageResponse.ok) throw new Error(`Téléchargement du skin Minecraft impossible (${imageResponse.status}).`);
  const finalUrl = imageResponse.url ? new URL(imageResponse.url) : textureUrl;
  if (finalUrl.protocol !== 'https:' || finalUrl.hostname !== 'textures.minecraft.net' || finalUrl.username || finalUrl.password || finalUrl.port) {
    throw new Error('Le téléchargement du skin a été redirigé vers une adresse non autorisée.');
  }
  const contentLength = Number(imageResponse.headers?.get('content-length'));
  if (Number.isFinite(contentLength) && contentLength > maxSkinBytes) throw new Error('Le skin du compte dépasse la limite de 1 Mo.');
  if (!imageResponse.body) throw new Error('Le téléchargement du skin est vide.');
  const chunks = [];
  let totalBytes = 0;
  for await (const chunk of imageResponse.body) {
    const bytes = Buffer.from(chunk);
    totalBytes += bytes.length;
    if (totalBytes > maxSkinBytes) throw new Error('Le skin du compte dépasse la limite de 1 Mo.');
    chunks.push(bytes);
  }
  const bytes = Buffer.concat(chunks, totalBytes);
  inspectSkinPng(bytes);
  return bytes;
}

module.exports = { fetchAccountSkin };

const core = require('@xmcl/core');
const installer = require('@xmcl/installer');
for (const [moduleName, mod, functions] of [['@xmcl/core', core, ['launch']], ['@xmcl/installer', installer, ['install','installForge','installNeoForged','installDependencies']]]) {
  for (const name of functions) if (typeof mod[name] !== 'function') throw new Error(`${moduleName}.${name} indisponible`);
}
if (typeof core.Version?.parse !== 'function') throw new Error('@xmcl/core.Version.parse indisponible');
console.log('API du moteur Minecraft validée.');

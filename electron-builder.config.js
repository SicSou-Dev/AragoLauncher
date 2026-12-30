const pkg = require('./package.json');
const config = require('./config/aragonite.json');
const repository = config.githubRepository;
if (repository && !/^[a-zA-Z0-9_.-]+\/[a-zA-Z0-9_.-]+$/.test(repository)) throw new Error('githubRepository doit être au format propriétaire/dépôt.');
const url = config.updateUrl || (repository ? `https://github.com/${repository}/releases/latest/download` : '');
module.exports = { ...pkg.build, ...(url ? { publish: [{ provider: 'generic', url }] } : {}) };

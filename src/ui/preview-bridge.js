// Connect the visual preview to a local, dependency-free development server.
// Electron has its own secure bridge, so this module does nothing there.
if (!window.aragonite && location.protocol === 'http:' && location.hostname === '127.0.0.1') {
  (() => {
    let previewState;
    const request = async resource => {
      const response = await fetch(`/api/${resource}`, { cache: 'no-store' });
      if (!response.ok) throw new Error('Aperçu indisponible.');
      return response.json();
    };
    const unavailable = async () => { throw new Error('Action disponible dans l’application complète uniquement.'); };
    const noop = () => () => {};
    window.aragonite = {
      async state() { previewState = await request('state'); return previewState; },
      server: () => request('server'),
      async saveSettings(input) {
        const ramMb = Number(input?.ramMb);
        if (!Number.isFinite(ramMb) || ramMb < 1024 || ramMb > previewState.maxRamMb) throw new Error('Quantité de mémoire invalide.');
        previewState.settings = { ...previewState.settings, ramMb, closeOnLaunch: Boolean(input.closeOnLaunch), ...(typeof input.offlineUsername === 'string' && /^[A-Za-z0-9_]{1,16}$/.test(input.offlineUsername.trim()) ? { offlineUsername: input.offlineUsername.trim() } : {}), ...(input.resetJava ? { javaPath: '' } : {}) };
        return previewState.settings;
      },
      chooseJava: unavailable, openFolder: unavailable,
      play: unavailable, syncMods: unavailable, checkUpdates: unavailable, installUpdate: unavailable,
      getSkin: async () => null, getAccountSkin: async () => null, chooseSkin: unavailable, resetSkin: unavailable,
      onProgress: noop, onLog: noop, onUpdate: noop
    };
  })();
}

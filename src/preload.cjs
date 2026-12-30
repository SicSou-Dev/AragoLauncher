const { contextBridge, ipcRenderer } = require('electron');
const listen = channel => callback => { const handler = (_event, data) => callback(data); ipcRenderer.on(channel, handler); return () => ipcRenderer.removeListener(channel, handler); };
contextBridge.exposeInMainWorld('aragonite', {
  state: () => ipcRenderer.invoke('app:state'), server: () => ipcRenderer.invoke('server:status'),
  saveSettings: input => ipcRenderer.invoke('settings:save', input), chooseJava: () => ipcRenderer.invoke('settings:choose-java'), openFolder: () => ipcRenderer.invoke('app:folder'),
  play: () => ipcRenderer.invoke('game:play'), syncMods: () => ipcRenderer.invoke('mods:sync'), checkUpdates: () => ipcRenderer.invoke('update:check'), installUpdate: () => ipcRenderer.invoke('update:install'),
  onProgress: listen('game:progress'), onLog: listen('game:log'), onUpdate: listen('update:state')
});

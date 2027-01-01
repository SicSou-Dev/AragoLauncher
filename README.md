# Aragonite Launcher

Launcher desktop pour Minecraft Java Edition, destiné au serveur **play.aragonite.fr**.

## Version Windows native 0.6.2

Ouvre directement `AragoniteLauncher.exe`, à la racine du dossier. Cette application Windows native WPF ne requiert ni Node.js, ni npm, ni aucun autre launcher. Le moteur Minecraft se trouve dans l'exécutable Aragonite lui-même. L'interface « Édition Cristal » s'inspire des launchers gaming premium : fond vectoriel bleu nuit (grille technique, treillis de cristal, halos et poussières lumineuses), illustration géométrique maison (cristaux facettés et terrain voxel), barre latérale et cartes en verre, titre géant en dégradé, bouton Jouer lumineux, fiche personnage holographique, profil 3D, réglages et console enrichis. La version Electron reprend la même direction artistique. L'exécutable n'est pas encore signé pour une distribution publique ; l'installation automatique des mises à jour du launcher reste à raccorder.

### Cinématique de lancement

Le clic sur Jouer affiche une cinématique WPF intégrée : décor cristallin animé, caméra, logo et particules, ainsi que l'état réel du téléchargement ou de la préparation. Dès que Minecraft est lancé, l'écran passe en mode « Chargement de Minecraft » : anneau et points lumineux en orbite autour du logo, points animés, messages qui défilent et barre de progression en mouvement. Cette phase reste affichée jusqu'à l'apparition de la fenêtre du jeu (au moins 2,8 s et au plus 20 s), puis s'efface sans retarder Minecraft. En cas d'échec, la cause reste affichée dans l'écran de lancement. Le bouton Retour au launcher ou Échap ferme l'introduction sans interrompre une opération en cours. Dans Paramètres, Voir la cinématique permet un aperçu sans téléchargement. Les préférences Windows de réduction des animations sont respectées. La version Electron reproduit le même écran de lancement.

### Jouer sous Windows

Le profil de test est Minecraft **1.21.1** + **NeoForge 21.1.218**. Le bouton Jouer télécharge et vérifie Java 21 64 bits, le client et les bibliothèques officiels de Minecraft, l'installateur officiel de NeoForge et les ressources du jeu. L'installateur NeoForge est exécuté en arrière-plan. Le modpack est synchronisé si `manifestUrl` est renseigné; sans manifeste, le jeu démarre avec NeoForge mais sans les mods Aragonite, et le serveur peut refuser la connexion. Une fois les fichiers prêts, le jeu est lancé directement via Java avec `--quickPlayMultiplayer play.aragonite.fr:25565`.

**Mode hors-ligne uniquement : aucun compte Microsoft n'est requis et aucune vérification Microsoft n'est effectuée.** Le launcher utilise un pseudo hors-ligne modifiable dans **Mon profil** (1 à 16 caractères : lettres, chiffres ou `_`) et calcule l'UUID hors-ligne standard (`OfflinePlayer:<pseudo>`). Les variables `--username`, `--uuid`, `--accessToken 0` et `--userType legacy` sont transmises à Java. Il permet de lancer le jeu et de rejoindre un serveur configuré en mode hors-ligne ou hors connexion ; un serveur en `online-mode=true` refusera la connexion.

Le launcher n'effectue aucune connexion à un compte Microsoft, Xbox ou Minecraft : pas d'OAuth, pas de jeton, pas de stockage de compte. Dans **Mon profil**, il recherche le skin public associé au pseudo auprès des API Mojang (le pseudo leur est transmis, sans authentification) et l'affiche en 3D. Un skin PNG personnalisé peut remplacer cet aperçu; il reste enregistré localement sur cet appareil et n'est jamais envoyé à Minecraft. Cela ne connecte pas le compte et ne modifie pas le skin en jeu. L'instance est située dans `%LOCALAPPDATA%\AragoniteLauncher\instance`. Ni l'installation `.minecraft` habituelle ni d'éventuels profils tiers existants ne sont modifiés. Les fichiers Java et Minecraft sont obtenus auprès des sources de distribution officielles et contrôlés par empreinte.

**Validation :** les tests locaux de fusion des métadonnées, des arguments, des chemins, de l'extraction d'archives et de la session hors-ligne passent. Le lancement réel hors-ligne avec Minecraft 1.21.1 + NeoForge 21.1.218 a été vérifié sur Windows.

Pour reconstruire la version native : `Construire-Windows.cmd` ou `native-windows/Build-Windows.ps1`. Le projet Electron ci-dessous conserve la voie multiplateforme et son propre moteur Minecraft.
## Démarrer l'interface

Prérequis de développement : Node.js 22 ou supérieur et npm, connexion Internet pour les dépendances.

```bash
npm install
npm run check
npm test
npm run check:dependencies
npm start
```

Il est aussi possible d'ouvrir `src/ui/index.html` dans un navigateur pour voir un aperçu statique sans installer Electron. Dans cet aperçu, le jeu et les mises à jour sont désactivés.

Sous Windows, `Ouvrir-Aragonite.cmd` lance en priorité l'exécutable natif. `Demarrer-Aragonite.cmd` démarre ou compile la version native, et `Construire-Windows.cmd` génère son exécutable. Pour démarrer le projet Electron, utiliser les commandes npm ci-dessus.

## Configuration du serveur

Modifier `config/aragonite.json` **avant de publier** le launcher :

| Clé | Rôle |
| --- | --- |
| `server.host` | `play.aragonite.fr` |
| `server.port` | `25565` par défaut, DNS SRV pris en charge pour le compteur |
| `minecraft.version` | Version exacte de Minecraft, à confirmer |
| `minecraft.loader` | `neoforge` envisagé; aussi `forge`, `fabric`, `vanilla` |
| `minecraft.loaderVersion` | Version exacte de NeoForge/Forge/Fabric |
| `minecraft.javaMajor` | `null` pour utiliser la version Java de Minecraft automatiquement |
| `manifestUrl` | URL HTTPS publique du manifeste du modpack |
| `githubRepository` | Dépôt public du launcher au format `proprietaire/nom-du-depot` |
| `updateUrl` | Facultatif : URL HTTPS personnalisée pour les métadonnées et fichiers de mise à jour |
| `discordApplicationId` | Application ID public de l'application Discord nommée « Aragonite Launcher » (Rich Presence) |
| `discordAssetKey` | Clé de l'image Rich Presence (`aragolauncher-discord` par défaut) |
| `brand` | Identité graphique provisoire, à remplacer avec les couleurs et logo officiels |

Le profil de test Windows peut démarrer sans manifeste. Pour la production, publier le modpack puis renseigner son URL exacte dans `manifestUrl`. Le bouton « Vérifier les mods » permet de synchroniser le modpack indépendamment d'un compte dès que le manifeste est publié. Les valeurs d'exemple ne sont pas un serveur de démonstration ni de faux chiffres.

## Publier le modpack sur GitHub Releases

Préparer un dossier `modpack` contenant `mods/` et, si nécessaire, `config/`, `resourcepacks/` et `shaderpacks/`. N'inclure que les fichiers dont la redistribution est autorisée. Un dépôt GitHub public distinct pour le modpack est préférable au dépôt du launcher afin que leurs publications `latest` restent indépendantes.

```bash
npm run manifest:github -- ./modpack PROPRIETAIRE/DEPOT-MODS modpack-1.0.0 ./release-modpack
```

La commande calcule les SHA-256, copie chaque fichier sous un nom d'asset unique compatible avec GitHub et produit un `manifest.json`. Créer la release correspondant exactement au tag `modpack-1.0.0`, puis y téléverser tous les fichiers du dossier de sortie. Placer l'URL suivante dans `manifestUrl` :

```text
https://github.com/PROPRIETAIRE/DEPOT-MODS/releases/latest/download/manifest.json
```

Pour chaque évolution, choisir un nouveau tag, utiliser un nouveau dossier de sortie vide et publier la release comme version latest. Les joueurs récupèrent automatiquement le nouveau manifeste au prochain clic sur Jouer. Les fichiers identiques ne sont pas téléchargés de nouveau; les anciens fichiers gérés et inchangés sont supprimés. Les mods personnels non gérés sont conservés (ils peuvent toutefois provoquer des conflits : l'équipe Aragonite peut décider d'une règle de compatibilité différente). Chaque URL, taille et empreinte est vérifiée. Le générateur `npm run manifest` convient également à un serveur web HTTPS qui conserve l'arborescence des sous-dossiers.

## Mode hors-ligne (moteur Electron)

Le moteur Electron fonctionne lui aussi **uniquement en mode hors-ligne** avec le pseudo défini dans les paramètres : aucun compte Microsoft n'est requis et aucune vérification Microsoft n'est effectuée. Le lancement transmet `userType: 'legacy'` et un jeton factice `0` au moteur Minecraft.

## Activité Discord (Rich Presence)

Pour que « Aragonite Launcher » apparaisse sur le profil Discord (section « Activité » / « Playing ») :

1. Créer une application sur https://discord.com/developers/applications et la nommer **Aragonite Launcher** (ce nom est celui affiché sur le profil).
2. Copier son **Application ID** dans `discordApplicationId` de `config/aragonite.json`.
3. Dans **Rich Presence → Art Assets**, ajouter l'image `AragoLauncher-Discord.png` sous la clé `aragolauncher-discord` (ou adapter `discordAssetKey`).
4. Sur ce PC, ouvrir **Discord de bureau** (pas le navigateur) et activer **Paramètres → Activité de jeu → Afficher l'activité en cours comme message de statut**.
5. Lancer Aragonite Launcher et cocher **Afficher mon activité sur Discord** dans **Paramètres** (activé par défaut). Garder le launcher ouvert pendant le jeu.

Aucun bot ni jeton Discord n'est nécessaire : le launcher communique avec Discord en local via son canal RPC. L'état affiche le serveur visé (« play.aragonite.fr ») et le temps écoulé ; il ne prétend pas confirmer une connexion réseau au serveur. Tant que `discordApplicationId` est vide, le statut indique « Application Discord à configurer ».

## Installateurs et mises à jour du launcher

Dans un environnement avec Internet, sur chaque système cible :

```bash
npm run dist:win
npm run dist:mac
npm run dist:linux
```

Les cibles sont Windows NSIS `.exe`, macOS `.dmg` et `.zip`, Linux `.AppImage` (x64 et ARM64). Les fichiers sont générés sous `dist/`. Le workflow GitHub Actions `.github/workflows/release.yml` utilise un runner natif par système et publie les fichiers et métadonnées de mise à jour lors de la création d'un tag `v*`. Pour publier cette version, la version de `package.json` (`0.6.9`) doit correspondre au tag `v0.6.9`.

Le launcher interroge automatiquement son canal de mise à jour au démarrage puis toutes les 30 minutes. Une version téléchargée peut être installée depuis l'interface ou lors de la fermeture. Pour macOS, les mises à jour automatiques demandent une signature valide et une distribution signée/notarisée; configurer les secrets Apple dans GitHub Actions. La signature Windows est également recommandée pour une distribution publique. Ne pas publier des installateurs non testés.

## Architecture

- Electron : application desktop, interface isolée du processus système.
- XMCL : téléchargement officiel et lancement de Minecraft Java, NeoForge, Forge et Fabric.
- Adoptium : Java adapté automatiquement si une version locale compatible n'est pas présente.
- Instance et mods isolés de l'installation Minecraft habituelle.
- Ping TCP Minecraft direct toutes les 30 secondes, sans service tiers de statistiques.
- Synchronisation SHA-256 des fichiers gérés, téléchargement HTTPS.
- electron-updater et GitHub Releases pour le canal de mise à jour.

## État de cette version

Le serveur n'étant pas encore prêt, sa version exacte, les mods, l'identité visuelle officielle et les dépôts GitHub restent à fournir. Les tests locaux vérifient les mécanismes indépendants du serveur. Le lancement complet et les installateurs doivent être testés sur les trois systèmes après installation des dépendances et configuration définitive.

### Version 0.6.5 — profil et aperçu des skins
- Ajout de **Mon profil** avec import local de skin PNG, aperçu 3D rotatif, sélection du modèle de bras et suppression du skin importé.

### Version 0.6.6 — skin public du compte
- Recherche et aperçu automatiques du skin public Mojang correspondant au pseudo Minecraft, avec import local facultatif en remplacement.

### Version 0.6.7 — téléchargements Minecraft plus fiables
- Réduction des téléchargements simultanés des fichiers du jeu et nouvelle tentative automatique en cas d’échec agrégé.
- Les erreurs détaillées de téléchargement sont maintenant consignées dans le journal du launcher.

### Version 0.6.8 — réparation des ressources incomplètes
- Si le téléchargement des ressources audio/visuelles échoue, le launcher vérifie le cache et retélécharge les fichiers manquants ou incomplets, avec vérification SHA-1.

### Version 0.6.9 — reprise de l’installation NeoForge
- Si l’installateur NeoForge saute le processeur Jarsplitter et échoue sur le fichier `slim.jar` manquant, le launcher reprend ce processeur et vérifie la génération des fichiers client requis.

### Version 0.6.4 — démarrage sans manifeste de mods
- Le profil NeoForge peut démarrer lorsque le modpack n’est pas encore publié; l’interface indique que le jeu sera lancé sans les mods Aragonite.

### Version 0.6.3 — icône Windows
- Icône Aragonite intégrée à l’application, à l’installateur et au raccourci de bureau Windows.

### Version 0.6.2 — publication corrigée
- Correction du build macOS sans certificat de signature configuré.

### Version 0.6.1 — interface et lancement
- Restauration du fond illustré derrière le titre Aragonite sur l’accueil.
- Suppression des mentions « profil local » et amélioration de l’animation et de la progression au lancement.

### Version Windows 0.6.0 — profil hors-ligne, skins et activité Discord
- Profil hors-ligne : le pseudo est modifiable dans **Mon profil** et dans **Paramètres** (côté Electron). L'UUID hors-ligne déterministe (`OfflinePlayer:<pseudo>`) est utilisé pour le lancement.
- Le personnage de démonstration est original et explicitement indiqué. Aucune connexion Microsoft n'est effectuée et aucun compte n'est stocké.
- Aperçu WPF 3D interactif : PNG 64×64 (classique / slim), ancien PNG 64×32 (classique), couches externes transparentes et rotation. L'import de skin reste local (aperçu uniquement), sans envoi vers Minecraft.
- Discord : voir la section « Activité Discord (Rich Presence) » ci-dessus. L'application Discord du launcher est déjà renseignée dans `config/aragonite.json` (`discordApplicationId` et clé d'asset `aragolauncher-discord`) ; si `discordApplicationId` est vide, l'interface indique « Application Discord à configurer ».

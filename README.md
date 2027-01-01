# Scarlett Launcher

Petit launcher Windows pour lancer un jeu moderne en monde ouvert (build Xbox Series « Scarlett ») sur PC avec [larp](https://github.com/larpcity/larp), la couche de compatibilité qui fait tourner le jeu.

Un accueil commun à trois moteurs, **larp** (cartes AMD), **WingVIn** (Radeon RX 6000, 7000 et 9000) et **Suspect** (cartes NVIDIA) : Scarlett conseille le bon pour ton PC, l'installe et le met à jour. Aucun fichier du jeu n'est inclus : il faut sa propre copie.

![icône](scarlett.ico)

## Ce qu'il fait

- **Accueil commun** : les moteurs pour ta carte graphique d'abord, les autres sous un lien ; sur chaque carte, la version, la mise à jour et la partie en cours, et pourquoi choisir le moteur conseillé ; le choix du moteur retenu si on veut (Maj au démarrage pour revenir à l'accueil).
- **WingVIn et Suspect dans la fenêtre de Scarlett** : « Retour au menu » les laisse ouverts, leur carte ramène à la même session. « Ouvrir séparément » leur rend leur propre fenêtre. Fermer Scarlett les ferme aussi, sauf pendant une partie.
- **La sauvegarde suit** d'un moteur à l'autre : la plus récente est copiée, l'ancienne est mise de côté avant. Scarlett retient la lignée de chaque partie : dès qu'il n'est pas sûr que l'une est la suite de l'autre, il demande laquelle garder.
- **Jouer / Fermer le jeu** avec larp, avec l'état en direct (préparation des shaders, manette détectée).
- **Carte graphique détectée** (AMD / NVIDIA) : la bonne version de larp est prise sur les releases officielles.
- **Suspect pour NVIDIA** : son launcher est installé en un clic depuis la page de son auteur (empreinte SHA-256 vérifiée), dans `Suspect\`, à côté des versions de larp. Il installe ensuite lui-même son moteur et ses mises à jour, et range ses données dans `%LOCALAPPDATA%\Suspect`. La sauvegarde suit, que ce soit avec Suspect Classic ou Suspect Native.
- **VODKA, pour qui l'a déjà** : il n'est plus développé, Suspect le remplace. Sa carte reste si VODKA est installé. Sa dernière version est la 0.9.2, dans une [copie modifiée sans mises à jour](https://dl.ashenone.fr/vodka/0.9.2/vodka-win64-scarlett.zip). Scarlett propose de remplacer une version plus ancienne ou la 0.9.2 officielle, et retient un refus. Il vérifie le SHA-256 du ZIP, garde les fichiers remplacés à côté du dossier VODKA, les remet en place si ça échoue, et répare un dossier abîmé sans toucher aux mods. Voir [Licence](#licence).
- **WingVIn pour les Radeon récentes** : installé en un clic depuis la page de son auteur, dans `WingVIn\`, à côté des versions de larp. Ensuite, il propose et installe lui-même ses mises à jour. Sa carte n'apparaît que si la carte graphique lui convient, et c'est alors lui que Scarlett conseille : il y est nettement plus rapide que larp.
- **Mises à jour à côté** : chaque version de larp s'installe dans son propre dossier (empreinte SHA-256 vérifiée), avec les saves, les réglages et le chemin du jeu reportés. On revient à une version précédente en un clic.
- **L'image et les touches se règlent dans le jeu** (menu F10 de larp, ou launcher de chaque moteur) : Scarlett n'y touche pas. Seule une version de larp jamais lancée reçoit un départ adapté au PC.
- **Pour le reste, larp décide lui-même** (processeur, shaders, manette). Les options que Scarlett ajoutait à `bin\launch.ps1` jusqu'à la 1.8.1 sont retirées au premier lancement.
- **Ce que le menu de larp n'a pas** : Series X ou Series S, images par seconde visées et version de la génération d'images FSR (`options.ini`).
- **Aucun chemin en dur** : on sélectionne l'exécutable du jeu ; la config (`launcher.json`) reste à côté de l'exe, en chemins relatifs.
- Mettre ses saves de côté pour recommencer une partie (déplacées, jamais supprimées).
- **Se met à jour tout seul** depuis les releases de ce dépôt (empreinte SHA-256 vérifiée) : un clic, il se ferme et se rouvre. Sans fenêtre : `"Scarlett Launcher.exe" --update-now`.

## Si larp s'arrête sur une erreur

Scarlett le dit sur la page de larp, avec le code de l'erreur. **Voir le journal** ouvre les derniers messages du jeu, de quoi créer un rapport de bug, et le [guide de dépannage de larp](https://git.larpcity.xyz/larpcity/larp/src/branch/main/docs/troubleshooting-and-crashes.md), toujours à jour. Les autres moteurs ont le leur dans leur propre fenêtre.

## Compiler

Windows 10/11 avec .NET Framework 4.8 (déjà présent) et le compilateur C# de Visual Studio Build Tools 2022 :

```
build.cmd
```

Produit `Scarlett Launcher.exe`, un seul fichier. `make-icon.ps1` redessine `scarlett.ico`.

Vérifier l'interface sans l'afficher : `"Scarlett Launcher.exe" --capture <dossier>` enregistre chaque page en PNG, plus l'accueil et la page larp dans plusieurs tailles de fenêtre (`Home-780x700-150.png` = fenêtre de 780 × 700, Windows à 150 %).

## Tester

```
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1
```

Compile et joue tous les tests, en quelques minutes. Le détail est dans [tests/README.md](tests/README.md). WingVIn, Suspect, VODKA, larp et le jeu y sont simulés : avant de publier, il reste à essayer les vrais à la main.

Compilé avec `-define:TEST`, le launcher s'ouvre hors écran et ne voit que les faux moteurs du dossier `SCARLETT_TEST_HOME`. `SCARLETT_TEST_GPU` (`amd` ou `nvidia`) et `SCARLETT_TEST_SHIFT=1` simulent la carte et la touche Maj, `SCARLETT_TEST_ZIP` le ZIP de VODKA, `SCARLETT_TEST_WINGVIN` le paquet de WingVIn et `SCARLETT_TEST_SUSPECT` le programme de Suspect. Rien de tout ça n'existe dans la version normale.

## Carte du projet

| Fichier | Rôle |
|---|---|
| `Navigation.cs` | Règles sans fenêtre : pages, chemin de retour, état de chaque moteur |
| `Menu.cs` | Accueil commun, cartes des moteurs, passage d'une page à l'autre |
| `MainWindow.cs` | Démarrage, mise en page, page larp, versions, réglages |
| `Features.cs` | Assistant, journal, sauvegardes, stockage, raccourci |
| `Presets.cs` | Profil du PC, réglages de départ de larp, préparation des shaders |
| `Core.cs` | Configuration, matériel, installation et lancement de larp, mise à jour du launcher |
| `GuestPage.cs`, `EngineHost.cs` | Moteurs qui ont leur propre launcher (WingVIn, Suspect, VODKA) : passage de l'un à l'autre, ouverture, fenêtre intégrée à celle de Scarlett |
| `Saves.cs` | Copie des sauvegardes d'un moteur à l'autre, sans jamais en perdre une |
| `GuestEngine.cs`, `Download.cs` | Ce que ces moteurs ont en commun, téléchargement |
| `Vodka.cs`, `VodkaPage.cs` | VODKA : installation, remplacement, réglages repris, statut Discord |
| `WingVin.cs`, `Suspect.cs`, `SelfUpdatingPage.cs` | WingVIn et Suspect : à qui les conseiller, installation, première configuration, sauvegardes |
| `Live.cs`, `Presence.cs` | Statut Discord |
| `tests/` | Règles, installation des moteurs, fenêtre intégrée et parcours complets |

Raisons des choix principaux :

- Trois pages principales (accueil, larp, moteur intégré). Un seul moteur intégré à la fois. Les autres s'ouvrent par-dessus et « Retour » ramène à la page d'où elles viennent, sans jamais tourner en rond.
- Ce qui vaut pour tous les moteurs (carte graphique, mise à jour, raccourci, Discord) est dans l'onglet **Scarlett** des réglages, accessible même sans larp.
- Pendant qu'un moteur s'installe ou s'ouvre, l'accueil est verrouillé : sa fenêtre doit arriver sur une page connue.
- La fenêtre du moteur est vraiment placée dans celle de Scarlett (`SetParent`). Fermer Scarlett demande au moteur de se fermer, comme avec son propre bouton. Pendant une partie, pendant une mise à jour de Scarlett, après un plantage, ou s'il ne s'est pas fermé au bout de 5 secondes, sa fenêtre lui est rendue. Si Scarlett est tué de force, Windows la détruit avec lui : c'est la limite de cette méthode, « Ouvrir séparément » l'évite.
- VODKA peut réécrire le style de sa fenêtre, la déplacer ou se figer : `EngineHost.Check` la remet en place chaque seconde, et vérifie que VODKA répond avant tout appel qui l'attendrait.
- VODKA vérifie ses mises à jour à une adresse abandonnée : celui qui la reprendrait fournirait à la fois un faux programme et son empreinte. La copie de Scarlett n'y va plus. Elle porte le même numéro 0.9.2 et se reconnaît à son fichier `MODIFICATIONS.md`, copié en dernier : un remplacement coupé est donc reproposé.
- WingVIn est publié en morceaux, décrits par une liste signée. Scarlett fige l'empreinte de la liste d'une version vérifiée, et la liste donne celle de chaque fichier : pas besoin de vérifier la signature (.NET Framework ne sait pas le faire), ni de faire confiance au serveur. Pour passer à une version plus récente : changer `Version`, `Package`, `ListSha256` et `ListSize` dans `WingVin.cs`.
- Le launcher et le jeu de WingVIn sont le même programme : c'est le verrou posé sur ses sauvegardes (`instance.lock`) qui dit que le jeu tourne. Scarlett le lit sans jamais le prendre.
- WingVIn se rouvre tout seul sans console au démarrage, dans un autre processus. Scarlett l'ouvre directement sous cette forme (`PENGVIN_NO_CONSOLE`), sinon il perdrait sa fenêtre de vue.
- `TargetFramework` 4.8 est écrit dans `Core.cs` : sans lui, WPF ne suit pas l'échelle de chaque écran et laisse les pages cachées visibles aux lecteurs d'écran.

## Publier une version

1. Changer `VersionText` dans `Core.cs` (par exemple `1.0.1`).
2. `build.cmd`
3. `gh release create v1.0.1 "Scarlett Launcher.exe" --notes "…"`

Les launchers installés proposent la mise à jour au prochain démarrage.

## Installation

Mettre l'exe dans son propre dossier, à côté des dossiers de larp :

```
D:\Jeux\
  Scarlett Launcher\Scarlett Launcher.exe
  larp v1.2.4-amd\        (une version de larp : bin\larp.exe, data\, cache\…)
```

Au premier lancement, choisir l'exécutable du jeu dans les réglages ; le dossier des versions de larp se change aussi là.

## Licence

Code du launcher : MIT. larp est un projet séparé, sous sa propre licence.

VODKA est aussi un projet séparé, sous GPLv3. Scarlett installe une copie modifiée le 24/12/2026 : seul son launcher change (recherche et installation des mises à jour retirées, page Benchmark masquée car elle dépendait de la même adresse). Les auteurs de VODKA n'en sont pas responsables. [Sources de cette copie](https://dl.ashenone.fr/vodka/0.9.2/vodka-v0.9.2-scarlett-source.tar.gz), les détails sont dans son fichier `MODIFICATIONS.md`.

WingVIn est aussi un projet séparé, sous GPLv3 ou ultérieure. Scarlett télécharge la version publiée par son auteur, sans la modifier. [Page et sources de WingVIn](https://radicle.network/nodes/oak.radicle.garden/rad:z3LpR11DDTA6XyYrPfBAXGt4DGCho).

Suspect est aussi un projet séparé, sous GPLv3 ou ultérieure. Scarlett télécharge le launcher publié par son auteur, sans le modifier. [Page et sources de Suspect](https://github.com/DKSus17/Suspect).

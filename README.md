# Scarlett Launcher

Petit launcher Windows pour lancer un jeu moderne en monde ouvert (build Xbox Series « Scarlett ») sur PC avec [larp](https://github.com/larpcity/larp), la couche de compatibilité qui fait tourner le jeu.

Une seule fenêtre : **Jouer**, **mises à jour** de larp, **réglages**. Aucun fichier du jeu n'est inclus : il faut sa propre copie.

![icône](scarlett.ico)

## Ce qu'il fait

- **Jouer / Fermer le jeu**, avec l'état en direct (préparation des shaders, manette détectée).
- **Carte graphique détectée** (AMD / NVIDIA) : la bonne version de larp est prise sur les releases officielles.
- **VODKA pour NVIDIA** : Scarlett installe la [version 0.9.2](https://dl.ashenone.fr/vodka/0.9.2/vodka-win64.zip) ou propose de mettre à jour une version antérieure à son ouverture. Il vérifie le SHA-256 du ZIP et sauvegarde les fichiers remplacés à côté du dossier VODKA. Les [sources de VODKA 0.9.2](https://dl.ashenone.fr/vodka/0.9.2/vodka-v0.9.2-source.tar.gz) sont disponibles sous GPLv3.
- **Mises à jour à côté** : chaque version de larp s'installe dans son propre dossier (empreinte SHA-256 vérifiée), avec les saves, les réglages et le chemin du jeu reportés. On revient à une version précédente en un clic.
- **Préréglages** Bas / Moyen / Élevé / Ultra / Personnalisé, construits uniquement sur les réglages testés par larp.
- **Tous les réglages du menu F10** de larp (image, fluidité, rendu, affichage), lus depuis les descriptions que larp écrit lui-même : les nouvelles options apparaissent toutes seules. Les réglages non testés ne sont pas proposés.
- **Options de larp** : manette seule, icônes PlayStation / Xbox, vibrations des gâchettes DualSense, un cœur par processeur console, compilation des shaders, écrites dans un bloc de `bin\launch.ps1` (l'original est sauvegardé).
- **Aucun chemin en dur** : on sélectionne l'exécutable du jeu ; la config (`launcher.json`) reste à côté de l'exe, en chemins relatifs.
- Mettre ses saves de côté pour recommencer une partie (déplacées, jamais supprimées).
- **Se met à jour tout seul** depuis les releases de ce dépôt (empreinte SHA-256 vérifiée) : un clic, il se ferme et se rouvre. Sans fenêtre : `"Scarlett Launcher.exe" --update-now`.

## Dépannage

Dans **Réglages → Dépannage**, choisis un correctif conseillé pour ton PC ou cherche un symptôme du [guide officiel de larp](https://github.com/larpcity/larp/blob/main/docs/troubleshooting-and-crashes.md). Après un arrêt inattendu, **Voir le diagnostic** ouvre le même onglet et présélectionne le cas identifié à partir du code de sortie et des journaux.

Les boutons appliquent les correctifs à la demande. Les modifications d’INI conservent une copie initiale. Les tests de diagnostic s’appliquent au prochain lancement de la version sélectionnée. Les correctifs automatiques après un crash se règlent dans **Installation et outils** et le profil NVIDIA demande une confirmation administrateur.

## Compiler

Windows 10/11 avec .NET Framework 4.8 (déjà présent) et le compilateur C# de Visual Studio Build Tools 2022 :

```
build.cmd
```

Produit `Scarlett Launcher.exe`, un seul fichier. `make-icon.ps1` redessine `scarlett.ico`.

Vérifier l'interface sans l'afficher : `"Scarlett Launcher.exe" --capture <dossier>` enregistre chaque page en PNG.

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

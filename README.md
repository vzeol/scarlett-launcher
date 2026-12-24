# Scarlett Launcher

Petit launcher Windows pour lancer un jeu moderne en monde ouvert (build Xbox Series « Scarlett ») sur PC avec [larp](https://github.com/larpcity/larp), la couche de compatibilité qui fait tourner le jeu.

Un accueil commun aux deux moteurs, **larp** (cartes AMD) et **VODKA** (cartes NVIDIA) : Scarlett conseille le bon pour ton PC, l'installe et le met à jour. Aucun fichier du jeu n'est inclus : il faut sa propre copie.

![icône](scarlett.ico)

## Ce qu'il fait

- **Accueil commun** : une carte par moteur (version, mise à jour, partie en cours), le matériel du PC comparé à la configuration conseillée, le choix du moteur retenu si on veut (Maj au démarrage pour revenir à l'accueil).
- **VODKA dans la fenêtre de Scarlett** : « Retour au menu » le laisse ouvert, sa carte ramène à la même session. « Ouvrir séparément » lui rend sa propre fenêtre.
- **Jouer / Fermer le jeu** avec larp, avec l'état en direct (préparation des shaders, manette détectée).
- **Carte graphique détectée** (AMD / NVIDIA) : la bonne version de larp est prise sur les releases officielles.
- **VODKA pour NVIDIA** : Scarlett installe la version 0.9.2, la dernière (VODKA n'est plus développé), dans une [copie modifiée sans mises à jour](https://dl.ashenone.fr/vodka/0.9.2/vodka-win64-scarlett.zip). Il propose de remplacer une version plus ancienne ou la 0.9.2 officielle, et retient un refus. Il vérifie le SHA-256 du ZIP, garde les fichiers remplacés à côté du dossier VODKA, les remet en place si ça échoue, et répare un dossier abîmé sans toucher aux mods. Voir [Licence](#licence).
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

Vérifier l'interface sans l'afficher : `"Scarlett Launcher.exe" --capture <dossier>` enregistre chaque page en PNG, plus l'accueil et la page larp dans plusieurs tailles de fenêtre (`Home-780x700-150.png` = fenêtre de 780 × 700, Windows à 150 %).

## Tester

```
powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1
```

Compile et joue tous les tests, en quelques minutes. Le détail est dans [tests/README.md](tests/README.md). VODKA, larp et le jeu y sont simulés : avant de publier, il reste à essayer les vrais à la main.

Compilé avec `-define:TEST`, le launcher s'ouvre hors écran et ne voit que les faux moteurs du dossier `SCARLETT_TEST_HOME`. `SCARLETT_TEST_GPU` (`amd` ou `nvidia`) et `SCARLETT_TEST_SHIFT=1` simulent la carte et la touche Maj, `SCARLETT_TEST_ZIP` le ZIP de VODKA. Rien de tout ça n'existe dans la version normale.

## Carte du projet

| Fichier | Rôle |
|---|---|
| `Navigation.cs` | Règles sans fenêtre : pages, chemin de retour, état de chaque moteur |
| `Menu.cs` | Accueil commun, cartes des moteurs, passage d'une page à l'autre |
| `MainWindow.cs` | Démarrage, mise en page, page larp, versions, réglages |
| `Features.cs` | Assistant, journal, touches, sauvegardes, stockage, raccourci |
| `Presets.cs` | Préréglages, configuration conseillée, préparation des shaders |
| `Troubleshooting.cs`, `LarpCrash.cs` | Diagnostic des arrêts et correctifs |
| `Core.cs` | Configuration, matériel, installation et lancement de larp, mise à jour du launcher |
| `VodkaPage.cs` | Passage d'un moteur à l'autre ; page de VODKA : installation, ouverture, intégration, fermeture |
| `Vodka.cs`, `VodkaHost.cs` | Installation de VODKA et copie des sauvegardes ; sa fenêtre dans celle de Scarlett |
| `Live.cs`, `Presence.cs` | Statut Discord |
| `tests/` | Règles, installation de VODKA, fenêtre intégrée et parcours complets |

Raisons des choix principaux :

- Trois pages principales (accueil, larp, VODKA). Les autres s'ouvrent par-dessus et « Retour » ramène à la page d'où elles viennent, sans jamais tourner en rond.
- Ce qui vaut pour les deux moteurs (carte graphique, mise à jour, raccourci, Discord) est dans l'onglet **Scarlett** des réglages, accessible même sans larp.
- Pendant que VODKA s'installe ou s'ouvre, l'accueil est verrouillé : sa fenêtre doit arriver sur une page connue.
- La fenêtre de VODKA est vraiment placée dans celle de Scarlett (`SetParent`). Fermer Scarlett, ou un plantage, la lui rend. Si Scarlett est tué de force, Windows la détruit avec lui : c'est la limite de cette méthode, « Ouvrir séparément » l'évite.
- VODKA peut réécrire le style de sa fenêtre, la déplacer ou se figer : `VodkaHost.Check` la remet en place chaque seconde, et vérifie que VODKA répond avant tout appel qui l'attendrait.
- VODKA vérifie ses mises à jour à une adresse abandonnée : celui qui la reprendrait fournirait à la fois un faux programme et son empreinte. La copie de Scarlett n'y va plus. Elle porte le même numéro 0.9.2 et se reconnaît à son fichier `MODIFICATIONS.md`, copié en dernier : un remplacement coupé est donc reproposé.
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

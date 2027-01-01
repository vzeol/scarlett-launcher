# Tests de Scarlett Launcher

    powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1

Compile et joue tout : d'abord les tests sans l'interface (`unit`), puis les scénarios dans une version de test de Scarlett
(`-define:TEST`). Code de sortie 0 si tout passe.

- Sans l'interface seulement : `-Only unit` (règles de navigation, copie des sauvegardes, réglages de départ de larp, installation et réparation de VODKA, de WingVIn et de Suspect, fenêtre intégrée)
- Un seul scénario ou un groupe : `-Only BUG1`, `-Only D` (D à D8), `-Only A,G`
- Avec les deux vrais ZIP de VODKA : `$env:SCARLETT_TEST_PACKAGES = "<officiel>|<copie de Scarlett>"` avant `-Only unit`
- Sans recompiler : `-NoBuild`
- Banc rangé hors du dépôt : `-Source <dossier de build.cmd>`
- Vérifier le banc lui-même, sans le launcher : `-Mock`

Prérequis : Windows, .NET Framework 4.8, le compilateur C# indiqué dans `build.cmd`.

| Scénario | Comportement vérifié |
|---|---|
| A | aucun moteur : accueil, assistant, réglages, journal |
| A2 | nouvelle version de larp : proposée sur sa page, jamais sur l'accueil |
| A3 | larp s'arrête sur une erreur : message et journal |
| B | larp seul : navigation, chaque retour revient à la page d'origine |
| C, C2 à C6 | VODKA seul : intégration, session gardée, séparation, fermeture de Scarlett (il se ferme avec, sauf pendant une partie, s'il refuse ou se cache) |
| M1, M2 | VODKA s'agrandit depuis sa propre barre de titre (Scarlett passe un instant à l'écran) |
| BUG1 | bug de la 1.7.0 : « Retour au menu » depuis VODKA mène à l'accueil, jamais à la page de larp |
| D à D8 | sauvegardes : copie dans les deux sens, à l'ouverture comme à la reprise d'une session, plus récente gardée, copie désactivée, copie impossible ; deux parties qui ne se suivent pas (question posée) ; anciens réglages conservés |
| E1 à E7 | moteur retenu, Maj au démarrage, cases à cocher |
| F, F2 | VODKA fermé par l'utilisateur |
| G, G2 | un jeu tourne déjà |
| H1, H2, H3 | VODKA retenu mais absent ; VODKA qui plante, ou lent à répondre, au démarrage |
| W1, W2, W3 | WingVIn : installation, intégration et sauvegarde qui suit entre les trois moteurs ; retenu au démarrage ; partie déjà en cours |
| S1, S2, S3 | Suspect sur une carte NVIDIA : installation, intégration et sauvegarde qui suit avec ses deux moteurs ; retenu au démarrage ; partie déjà en cours |
| R1, R2 | VODKA officiel : remplacement refusé (retenu), impossible, puis accepté avec un téléchargement local |

Fichiers : `unit/` (tests sans l'interface), `runner/Tests.cs` (scénarios et pilotage), `fake/FakeVodka.cs` (faux launcher des trois moteurs), `fake/WingVinPackage.cs` (faux paquet WingVIn, et le serveur local des faux téléchargements), `fake/Idle.cs`
(faux larp et faux VODKA en jeu), `fake/MockLauncher.cs` (imitation de Scarlett pour `-Mock`),
`runner/launcher-1.7.0.json` (configuration de départ). `bin`, `src` et `runs` sont recréés.

Le banc tourne sur un bureau Windows à part, invisible (`fake/HiddenDesktop.cs`) : on peut travailler pendant ce temps, aucune fenêtre ne prend la main. Le vrai Scarlett doit rester fermé : il verrait les faux moteurs comme des vrais. Il n'utilise ni souris ni clavier. Il écrit dans `bin`, `src`, `runs` et le dossier temporaire de Windows, et ne ferme que les programmes lancés depuis ce
dossier. VODKA, WingVIn, Suspect, larp et le jeu sont simulés : les vrais programmes restent à essayer à la main avant une publication.

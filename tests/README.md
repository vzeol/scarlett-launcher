# Tests de Scarlett Launcher

    powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1

Compile et joue tout : d'abord les tests sans l'interface (`unit`), puis les scénarios dans une version de test de Scarlett
(`-define:TEST`). Code de sortie 0 si tout passe.

- Sans l'interface seulement : `-Only unit` (règles de navigation, installation et réparation de VODKA, fenêtre intégrée)
- Un seul scénario ou un groupe : `-Only BUG1`, `-Only D` (D à D5), `-Only A,G`
- Avec les deux vrais ZIP de VODKA : `$env:SCARLETT_TEST_PACKAGES = "<officiel>|<copie de Scarlett>"` avant `-Only unit`
- Sans recompiler : `-NoBuild`
- Banc rangé hors du dépôt : `-Source <dossier de build.cmd>`
- Vérifier le banc lui-même, sans le launcher : `-Mock`

Prérequis : Windows, .NET Framework 4.8, le compilateur C# indiqué dans `build.cmd`.

| Scénario | Comportement vérifié |
|---|---|
| A | aucun moteur : accueil, assistant, réglages, journal |
| B | larp seul : navigation, chaque retour revient à la page d'origine |
| C, C2, C3 | VODKA seul : intégration, session gardée, séparation, fermeture de Scarlett |
| M1, M2 | VODKA s'agrandit depuis sa propre barre de titre (Scarlett passe un instant à l'écran) |
| BUG1 | bug de la 1.7.0 : « Retour au menu » depuis VODKA mène à l'accueil, jamais à la page de larp |
| D à D5 | sauvegardes : copie dans les deux sens, à l'ouverture comme à la reprise d'une session, plus récente gardée, copie désactivée, copie impossible ; anciens réglages conservés |
| E1 à E7 | moteur retenu, Maj au démarrage, cases à cocher |
| F, F2 | VODKA fermé par l'utilisateur |
| G, G2 | un jeu tourne déjà |
| H1, H2, H3 | VODKA retenu mais absent ; VODKA qui plante, ou lent à répondre, au démarrage |
| R1, R2 | VODKA officiel : remplacement refusé (retenu), impossible, puis accepté avec un téléchargement local |

Fichiers : `unit/` (tests sans l'interface), `runner/Tests.cs` (scénarios et pilotage), `fake/FakeVodka.cs` (faux launcher de VODKA), `fake/Idle.cs`
(faux larp et faux VODKA en jeu), `fake/MockLauncher.cs` (imitation de Scarlett pour `-Mock`),
`runner/launcher-1.7.0.json` (configuration de départ). `bin`, `src` et `runs` sont recréés.

Le banc n'utilise ni souris ni clavier. Il écrit dans `bin`, `src`, `runs` et le dossier temporaire de Windows, et ne ferme que les programmes lancés depuis ce
dossier. VODKA, larp et le jeu sont simulés : les vrais programmes restent à essayer à la main avant une publication.

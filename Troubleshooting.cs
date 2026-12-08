using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ScarlettLauncher;

public partial class MainWin
{
    static readonly Dictionary<CrashKind, (string title, string steps)> Help = new()
    {
        [CrashKind.Unknown] = ("Arrêt inattendu", "Ouvre le journal pour relever les dernières erreurs. Le rapport ZIP de larp rassemble les journaux et la configuration pour aider à trouver la cause. Relis le contenu du ZIP avant de le partager."),
        [CrashKind.DeviceRemoved] = ("Pilote graphique réinitialisé", ""),
        [CrashKind.DeviceHung] = ("Carte graphique bloquée", ""),
        [CrashKind.AmdShader] = ("Compilation des shaders AMD", "Le journal nomme amdxc64.dll. Dans les versions de larp, sélectionne la version de test Windows AMD la plus récente. Une fois la version activée, mets son cache de shaders de côté, puis relance en Series S."),
        [CrashKind.AccessViolation] = ("Violation d’accès", "Ouvre le journal et vérifie le module fautif dans crashes.log. Le correctif AMD s’applique si amdxc64.dll est en cause pendant la compilation des shaders. Pour les autres modules, crée un rapport ZIP avec les journaux."),
        [CrashKind.WaterTarget] = ("Allocation de la texture WaterTarget impossible", "Dans les paramètres graphiques de Windows, ajoute bin\\larp.exe et choisis Haute performance pour utiliser le GPU dédié. Sur une carte de 6 à 8 Go, essaie Series S avec 2 000 Mo de streaming et ferme les applications qui utilisent beaucoup de VRAM.\n\nVérifie aussi la mémoire virtuelle de Windows. Le guide préconise une taille gérée par le système sur un SSD avec suffisamment d’espace libre."),
        [CrashKind.Aborted] = ("Arrêt déclenché par le moteur", "Cherche WaterTarget dans le journal. Ce message indique une allocation de texture impossible et son guide détaille les réglages GPU, VRAM et mémoire virtuelle."),
        [CrashKind.UnsupportedGpu] = ("Fonctionnalités DirectX manquantes", "Le journal indique si le GPU actif prend en charge le ray tracing DirectX et les mesh shaders. Si le PC a deux GPU, vérifie que Windows utilise la carte dédiée pour bin\\larp.exe. Un GPU dépourvu des fonctionnalités requises peut s’arrêter ou afficher des zones noires."),
        [CrashKind.MissingShaders] = ("Shaders de remplacement introuvables", "Installe un paquet Windows complet via les versions de larp. Vérifie que bin\\larp.exe se trouve à côté de shader-replace, dlss et fsr dans le dossier bin, puis lance depuis Scarlett Launcher."),
        [CrashKind.BadOptions] = ("Valeur invalide dans options.ini", "Le journal indique la clé qui bloque le démarrage. Pour frame_rate, utilise 30, 40 ou 60. Si la clé game_dir est rejetée, retire-la d’options.ini puis sélectionne l’exécutable dans le launcher. Le chemin du jeu est enregistré dans game-dir.txt."),
        [CrashKind.GamePath] = ("Chemin du jeu invalide", "Sélectionne game_scarlett_master.exe dans son dossier d’origine, au même niveau que les archives .rpf. Scarlett Launcher met game-dir.txt à jour au prochain lancement."),
        [CrashKind.Breakpoint] = ("Assertion du moteur", "Dans crashes.log, relève le décalage +0x… de l’image du jeu sur la ligne de l’exception ou à la pile #0. Sélectionne le symptôme correspondant ci-dessous ou crée un rapport ZIP si le décalage est inconnu."),
        [CrashKind.TextureDatabase] = ("Base de textures manquante · +0x3e42541", "Vérifie data\\ttdb\\graphics\\ttdb_graphics.ttpf dans le dossier du jeu. Larp attend 34 411 776 octets. S’il manque ou si sa taille diffère, restaure le fichier depuis ta copie du jeu et sélectionne l’exécutable de ce dossier."),
        [CrashKind.Resolution] = ("Résolution de sortie · +0x247af2d", "Mets larp à jour ou rétablis la résolution par défaut. Les versions récentes acceptent aussi les résolutions prises en charge par larp, dont 2560×1440 et 3440×1440. Pour réduire le coût du rendu interne, ajuste le mode de l’upscaler dans F10."),
        [CrashKind.SeriesSNative] = ("DLAA natif en Series S · +0x2219650", "Choisis Qualité ou Performance pour le mode de l’upscaler en Series S. Pour conserver le mode natif, utilise Series X."),
        [CrashKind.ArchiveMount] = ("Montage des archives · +0x2237178 / +0x2237320", "Vérifie qu’appdata0.rpf porte ce nom exact et se trouve dans le même dossier que game_scarlett_master.exe. Restaure les fichiers manquants ou endommagés depuis ta copie puis sélectionne à nouveau l’exécutable."),
        [CrashKind.ArchiveCopy] = ("Archives de jeu endommagées · +0x1ce6e13 / +0x29defb1", "Vérifie l’intégrité des archives, en particulier levels.rpf et pack\\story000_restofworld\\story000_restofworld.rpf. Une archive de taille correcte peut être incomplète. Recopie les fichiers endommagés depuis ta sauvegarde d’origine."),
        [CrashKind.Audio] = ("Sortie audio au démarrage · +0x4dcbc9d", "Mets larp à jour pour obtenir le correctif du démarrage sans sortie audio. Si le son reste absent, vérifie le périphérique de lecture par défaut. Dans les paramètres Son, essaie Windows Sonic pour casque sur ce périphérique, puis remets le réglage souhaité."),
        [CrashKind.Watchdog] = ("Blocage de 30 secondes · +0x2215c35 / +0x23cf683", "Relance le jeu pour reprendre avec les shaders déjà compilés. Si le blocage revient, capture les piles de threads au prochain essai et crée un ZIP de rapport."),
        [CrashKind.Controls] = ("Clavier, souris ou manette sans réponse", "Attends la fin de la compilation indiquée à l’écran. Si la manette reste inactive, ferme Steam Input et DS4Windows, puis réessaie avec la prise en charge native de larp."),
        [CrashKind.GreyScreen] = ("Écran gris après la compilation", "Appuie sur Entrée, Start ou A pour ouvrir le menu après la compilation. Si l’écran reste gris ou noir plusieurs minutes avec du son et sans menu, crée un ZIP de rapport."),
        [CrashKind.WhiteScreen] = ("Écran blanc en plein écran sur un moniteur 1440p", "Sur certaines configurations Series X, Alt+Entrée provoque un écran blanc. Reste en mode fenêtré ou essaie Series S."),
        [CrashKind.PhoneAudio] = ("Voix absentes pendant les appels", "Mets larp à jour vers v2026.12.05-enhanced-v5 ou une version ultérieure. Si les sous-titres ou l’icône d’appel scintillent avec FSR, essaie de désactiver la génération d’images dans F10."),
        [CrashKind.Defender] = ("Alerte de Windows Defender", "Consulte l’historique de protection de Windows. Vérifie que le paquet vient des versions officielles de larp et que son empreinte correspond. Le launcher vérifie l’empreinte des paquets qu’il télécharge."),
        [CrashKind.DisplaySignal] = ("Perte de signal en plein écran sans bordure", "Pour un moniteur DSC à 240 Hz ou plus, mets larp à jour vers v1.1.8 ou une version ultérieure."),
        [CrashKind.DualSense] = ("Gâchette R2 DualSense bloquée", "Mets larp à jour vers v1.1.8 ou une version ultérieure. Cette version corrige la libération des gâchettes à la fermeture."),
        [CrashKind.CustomControls] = ("Raccourcis controls.ini ignorés", "Place controls.ini à côté d’options.ini et cherche controls.ini dans le journal pour voir le chemin chargé. Le menu F10 → Controls permet aussi de vérifier et d’enregistrer les raccourcis."),
        [CrashKind.Cache] = ("Shaders recompilés à chaque lancement", "Vérifie que tu relances la même installation et que le cache reste présent. Certaines mises à jour changent le format du cache et nécessitent une recompilation. Si le dossier disparaît, vérifie les outils de nettoyage et l’historique de protection Windows."),
        [CrashKind.WarmManifest] = ("Saccades avec des shaders déjà compilés", "Pour tester l’index du cache, lance une fois avec LARP_WARM_MANIFEST=verify et cherche « pipeline warm manifest » dans le journal. En cas d’index incohérent, jeu fermé, mets seulement warm-manifest-v1.bin de côté dans cache\\pipelines\\blobs-…"),
        [CrashKind.FirstPerson] = ("Caméra bloquée en première personne", "Appuie sur F7 ou désactive Première personne dans F10 → Picture. Le jeu enregistre ce réglage dans settings.ini."),
        [CrashKind.Shadows] = ("Ombres pixellisées ou irrégulières", "Attends la fin de la compilation. Dans F10, baisse RT Local Shadows, rétablis le détail des textures et essaie Series S. Sur NVIDIA, les ombres directionnelles à l’écran et les ombres douces peuvent aussi être testées séparément."),
        [CrashKind.Stutter] = ("Saccades périodiques ou son qui craque", "Mets larp à jour vers v1.1.8 ou une version ultérieure. Pour les saccades liées aux shaders en roulant, essaie la pause de compilation de 8 ms dans les réglages du launcher et vérifie le graphique de fluidité avec F9."),
    };

    LarpRun lastRun;
    LarpCrash lastCrash;
    string lastRepair;
    readonly HashSet<string> triedRepairs = new(StringComparer.OrdinalIgnoreCase);
    ComboBox crashTopic;
    TextBlock repairStatus;
    string queuedRepairDir;
    (string key, string value) queuedRepair;
    bool nvProfileBusy;

    LarpCrash CurrentCrash => lastCrash != null && cur != null &&
        string.Equals(cur.Dir, lastCrash.VersionDirectory, StringComparison.OrdinalIgnoreCase) ? lastCrash : null;

    void BuildTroubleshooting()
    {
        crashTopic = F<ComboBox>("CrashTopic");
        foreach (var entry in Help)
            crashTopic.Items.Add(new ComboBoxItem { Content = entry.Value.title, Tag = entry.Key });
        crashTopic.SelectionChanged += (s, e) => RefreshTroubleshooting();
        repairStatus = F<TextBlock>("RepairStatus");
        var reports = F<WrapPanel>("CrashReportActions");
        SmallBtn("Ouvrir le journal", () => { Show("Journal"); RefreshJournal(true); }, reports);
        SmallBtn("Créer un rapport ZIP", async () =>
        {
            Show("Journal");
            RefreshJournal(true);
            await MakeReport();
        }, reports);
        F<Button>("CrashBtn").Click += (s, e) => OpenTroubleshooting();
        F<Button>("TroubleshootBack").Click += (s, e) => { Show("Home"); RefreshHome(); };
        crashTopic.SelectedIndex = 0;
    }

    void OpenTroubleshooting()
    {
        repairStatus.Text = CurrentCrash != null ? lastRepair ?? "" : "";
        var kind = CurrentCrash?.Kind ?? CrashKind.Unknown;
        crashTopic.SelectedItem = crashTopic.Items.Cast<ComboBoxItem>().First(item => (CrashKind)item.Tag == kind);
        RefreshTroubleshooting();
        Show("Troubleshoot");
    }

    async Task CollectCrash()
    {
        if (gameProc == null || !gameProc.HasExited || Running) return;
        var process = gameProc;
        var run = lastRun;
        gameProc = null;
        using (process)
        {
            LarpCrash result;
            try { result = run == null ? null : await Task.Run(() => run.Finish(process)); }
            catch (Exception ex) { if (lastRun == run) Error("Diagnostic du lancement : " + ex.Message); return; }
            if (lastRun != run) return;
            lastCrash = result;
        }
        lastRepair = null;
        if (CurrentCrash != null && cfg.AutoCrashRepair && !Running && !busy)
            lastRepair = ApplyKnownCrashFix(CurrentCrash);
        RefreshPlay();
        if (F<FrameworkElement>("Troubleshoot").IsVisible) OpenTroubleshooting();
        if (CurrentCrash != null && cfg.AutoCrashRepair && Vendor == "nvidia" && IsDeviceCrash(CurrentCrash.Kind))
            await OfferShaderHeap(run);
    }

    void RefreshTroubleshooting()
    {
        if (!(crashTopic.SelectedItem is ComboBoxItem item)) return;
        var kind = (CrashKind)item.Tag;
        var info = Help[kind];
        var detected = CurrentCrash;
        var summary = F<TextBlock>("CrashSummary");
        summary.Text = detected == null ? "Choisis le symptôme à examiner."
            : "Dernier lancement · " + Help[detected.Kind].title
                + (detected.Code.HasValue ? $" · 0x{unchecked((uint)detected.Code.Value):X8} ({detected.Code})" : "")
                + (detected.Evidence != null ? " · " + detected.Evidence : "");

        bool device = IsDeviceCrash(kind);
        var advice = F<TextBlock>("CrashAdvice");
        advice.Text = device ? DeviceAdvice() : info.steps;

        var actions = F<WrapPanel>("CrashActions");
        actions.Children.Clear();
        F<WrapPanel>("CrashReportActions").Children[1].IsEnabled = cur != null;
        if (kind == CrashKind.GamePath || kind == CrashKind.ArchiveMount || kind == CrashKind.TextureDatabase)
        {
            RepairButton("Choisir l’exécutable du jeu", PickGame, actions);
            if (kind != CrashKind.GamePath)
                SmallBtn("Vérifier le fichier du jeu", () => CheckCrashFile(kind), actions);
        }
        if (cur != null)
        {
            if (device)
            {
                if (Vendor == "nvidia")
                {
                    int mb = ShaderHeapMb;
                    RepairButton($"Profil NVIDIA · {mb} Mo", async () => await SetShaderHeap(mb), actions);
                    RepairButton("Vérifier le profil NVIDIA", VerifyShaderHeap, actions);
                }
                RepairButton("Series S · streaming 2 500 Mo", () => ApplySeriesS(2500), actions);
                if (Vendor == "amd") RepairButton("Mettre le cache de côté", SetCacheAside, actions);
                TestButton("DRED", "LARP_D3D12_DRED", "1", actions);
                TestButton("Sans byte views", "LARP_BYTE_VIEWS", "0", actions);
                TestButton("Sans shaders de remplacement", "LARP_SHADER_REPLACE", "0", actions);
                TestButton("Sans Agility SDK", "LARP_AGILITY", "0", actions);
            }
            if (kind == CrashKind.AmdShader)
            {
                RepairButton("Mettre le cache de côté", SetCacheAside, actions);
                RepairButton("Passer en Series S", () => ApplySeriesS(), actions);
            }
            if (kind == CrashKind.WaterTarget)
            {
                RepairButton("Series S · streaming 2 000 Mo", () => ApplySeriesS(2000), actions);
                RepairButton("Paramètres de mémoire virtuelle", () => Process.Start("SystemPropertiesPerformance.exe"), actions);
            }
            if (kind == CrashKind.WaterTarget || kind == CrashKind.UnsupportedGpu)
                RepairButton("Paramètres graphiques Windows", OpenWindowsGraphics, actions);
            if (kind == CrashKind.Resolution)
                RepairButton("Rétablir la résolution de la console", () => RemoveSetting(cur.SettingsIni, "resolution"), actions);
            if (kind == CrashKind.SeriesSNative || kind == CrashKind.WhiteScreen || kind == CrashKind.Shadows)
                RepairButton("Series S · upscaler compatible", () => ApplySeriesS(), actions);
            if (kind == CrashKind.BadOptions)
            {
                var options = Path.Combine(cur.Dir, "options.ini");
                RepairButton("Retirer game_dir d’options.ini", () => RemoveSetting(options, "game_dir"), actions);
                RepairButton("Ouvrir options.ini", () => OpenText(Path.Combine(cur.Dir, "options.ini")), actions);
            }
            if (kind == CrashKind.Watchdog)
                TestButton("Piles du watchdog", "LARP_STACKS_AT_KILL", "1", actions);
            if (kind == CrashKind.WarmManifest)
                TestButton("Vérification du cache", "LARP_WARM_MANIFEST", "verify", actions);
            if (kind == CrashKind.AmdShader || kind == CrashKind.MissingShaders || kind == CrashKind.Resolution ||
                kind == CrashKind.Audio || kind == CrashKind.PhoneAudio || kind == CrashKind.DisplaySignal ||
                kind == CrashKind.DualSense || kind == CrashKind.Stutter || (device && Vendor == "amd"))
                SmallBtn("Versions de larp", OnUpdPill, actions);
            SmallBtn("Ouvrir crashes.log", () => OpenText(Path.Combine(cur.DataDir, "crashes.log")), actions);
        }
        if (queuedRepair.key != null && string.Equals(queuedRepairDir, cur?.Dir, StringComparison.OrdinalIgnoreCase))
            SmallBtn("Annuler le prochain test", () =>
            {
                queuedRepair = default;
                queuedRepairDir = null;
                repairStatus.Text = "Test annulé.";
                RefreshTroubleshooting();
            }, actions);
    }

    static bool IsDeviceCrash(CrashKind kind) => kind == CrashKind.DeviceRemoved || kind == CrashKind.DeviceHung;

    string ApplyKnownCrashFix(LarpCrash crash)
    {
        double vram = Math.Round(gpu.VramGb);
        string key = IsDeviceCrash(crash.Kind) ? "device" : crash.Kind.ToString();
        if (!triedRepairs.Add(cur.Dir + "|" + key)) return null;
        try
        {
            if (IsDeviceCrash(crash.Kind) && (Vendor == "nvidia" || Vendor == "amd") && vram >= 8 && vram <= 12)
                return ApplySafeMemoryFix(2500);
            if (crash.Kind == CrashKind.WaterTarget && vram >= 6 && vram <= 8)
                return ApplySafeMemoryFix(2000);
            if (crash.Kind == CrashKind.Resolution && TryRemoveSetting(cur.SettingsIni, "resolution"))
                return "Correctif appliqué · résolution par défaut de la console.";
            if (crash.Kind == CrashKind.BadOptions && crash.Evidence == "game_dir" &&
                TryRemoveSetting(Path.Combine(cur.Dir, "options.ini"), "game_dir"))
                return "Correctif appliqué · game_dir retiré d’options.ini. Le launcher utilisera le jeu sélectionné.";
            if (crash.Kind == CrashKind.SeriesSNative && cfg.SeriesS && cfg.Upscale == "native")
            {
                cfg.Upscale = "quality";
                Custom();
                return "Correctif appliqué · mode Qualité pour l’upscaler au prochain démarrage.";
            }
        }
        catch (Exception ex) { return "Le correctif n’a pas pu être appliqué entièrement. " + ex.Message; }
        return null;
    }

    string ApplySafeMemoryFix(int limit)
    {
        string path = Path.Combine(cur.Dir, "options.ini");
        string current = Ops.ReadFlat(path, "stream_budget");
        bool lowerBudget = !int.TryParse(Regex.Split(current ?? "", "[;#]")[0], out int mb) || mb <= 0 || mb > limit;
        if (lowerBudget)
            EditIni(path, copy => Ops.WriteFlat(copy, "stream_budget", limit.ToString()));
        bool changeMode = !cfg.SeriesS || cfg.Upscale == "native";
        if (changeMode)
        {
            cfg.SeriesS = true;
            if (cfg.Upscale == "native") cfg.Upscale = "quality";
            Custom();
        }
        return lowerBudget || changeMode
            ? $"Correctif appliqué · Series S et streaming à {(lowerBudget ? limit : mb)} Mo au prochain démarrage."
            : null;
    }

    async Task OfferShaderHeap(LarpRun run)
    {
        var install = cur;
        if (!triedRepairs.Add(install.Dir + "|nv-profile")) return;
        try
        {
            var profile = await ReadShaderHeap(install);
            if (lastRun != run || CurrentCrash == null || Running || busy || nvProfileBusy || !IsActive) return;
            var value = Regex.Match(profile, @"(?im)^\s*larp\.exe:.*shader heap[^\r\n]*?\b(\d+)\s+MiB");
            int target = ShaderHeapMb;
            if (value.Success && int.TryParse(value.Groups[1].Value, out int mb) && mb < target)
                await SetShaderHeap(target);
        }
        catch (Exception ex)
        {
            if (lastRun != run || CurrentCrash == null) return;
            lastRepair = (lastRepair == null ? "" : lastRepair + "\n") + "Vérification du profil NVIDIA indisponible. " + ex.Message;
            if (F<FrameworkElement>("Troubleshoot").IsVisible) repairStatus.Text = lastRepair;
        }
    }

    int ShaderHeapMb => gpu.VramGb > 0 && Math.Round(gpu.VramGb) < 12 ? 1024 : 2048;

    string DeviceAdvice()
    {
        string steps = Vendor == "nvidia"
            ? $"Applique le profil de shaders NVIDIA de {ShaderHeapMb} Mo, puis vérifie la valeur. Si le PC dispose de 8 à 12 Go de VRAM, essaie aussi Series S avec 2 500 Mo de streaming. Vérifie Resizable BAR dans le BIOS et la planification GPU accélérée dans Windows."
            : "Essaie Series S. Avec 8 à 12 Go de VRAM, limite le streaming à 2 500 Mo. Sur AMD, essaie une version de test récente et mets le cache de côté après un changement de pilote ou de version.";
        return steps + "\n\nSi le problème revient, lance un seul test à la fois. DRED enrichit le journal sans changer le rendu. Les autres tests isolent les vues de buffers, les shaders de remplacement ou le runtime Direct3D. Relance le jeu après avoir choisi un test.";
    }

    void RepairButton(string label, Action fix, Panel panel) => SmallBtn(label, () =>
    {
        if (Running || busy) { repairStatus.Text = "Ferme le jeu et attends la fin de l’installation avant d’appliquer un correctif."; return; }
        fix();
    }, panel);

    void TestButton(string label, string key, string value, Panel panel)
    {
        RepairButton("Tester · " + label, () =>
        {
            queuedRepairDir = cur.Dir;
            queuedRepair = (key, value);
            repairStatus.Text = label + " sera activé pour le prochain lancement de cette version.";
            RefreshTroubleshooting();
        }, panel);
    }

    void ApplySeriesS(int budget = 0)
    {
        if (budget != 0)
            EditIni(Path.Combine(cur.Dir, "options.ini"), path => Ops.WriteFlat(path, "stream_budget", budget.ToString()));
        cfg.SeriesS = true;
        if (cfg.Upscale == "native") cfg.Upscale = "quality";
        Custom();
        ApplyGraphicsNow();
        repairStatus.Text = budget == 0 ? "Mode Series S sélectionné."
            : $"Mode Series S sélectionné avec un budget de streaming de {budget} Mo dans options.ini.";
    }

    static bool TryRemoveSetting(string path, string key)
    {
        if (!File.Exists(path)) return false;
        var active = new Regex(@"^\s*" + Regex.Escape(key) + @"\s*=", RegexOptions.IgnoreCase);
        if (!File.ReadLines(path).Any(line => active.IsMatch(line))) return false;
        EditIni(path, copy =>
        {
            var lines = File.ReadAllLines(copy);
            File.WriteAllLines(copy, lines.Where(line => !active.IsMatch(line)), new UTF8Encoding(false));
        });
        return true;
    }

    void RemoveSetting(string path, string key)
    {
        if (!TryRemoveSetting(path, key)) { repairStatus.Text = "Ce réglage est déjà absent."; return; }
        RebuildGame();
        repairStatus.Text = key == "resolution" ? "La résolution par défaut sera utilisée au prochain lancement."
            : "game_dir retiré d’options.ini. Le launcher utilisera le chemin du jeu sélectionné.";
    }

    static void EditIni(string path, Action<string> edit)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string backup = path + ".avant-depannage";
        try
        {
            bool exists = File.Exists(path);
            if (exists) File.Copy(path, temp);
            edit(temp);
            if (exists) File.Replace(temp, path, File.Exists(backup) ? null : backup);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    void SetCacheAside()
    {
        string path = Path.Combine(cur.Dir, "cache");
        if (!System.IO.Directory.Exists(path)) { repairStatus.Text = "Cette version n’a pas encore de cache."; return; }
        string saved = path + ".avant-depannage-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff");
        System.IO.Directory.Move(path, saved);
        repairStatus.Text = "Cache déplacé vers " + Path.GetFileName(saved) + ". Larp reconstruira ses shaders au lancement.";
    }

    void OpenWindowsGraphics()
    {
        string exe = Path.Combine(cur.Dir, "bin", "larp.exe");
        System.Windows.Clipboard.SetText(exe);
        Process.Start(new ProcessStartInfo("ms-settings:display-advancedgraphics") { UseShellExecute = true });
        repairStatus.Text = "Chemin de larp.exe copié. Ajoute-le aux préférences graphiques et choisis Haute performance.";
    }

    void CheckCrashFile(CrashKind kind)
    {
        if (string.IsNullOrEmpty(cfg.GameExe)) { repairStatus.Text = "Sélectionne d’abord l’exécutable du jeu."; return; }
        bool texture = kind == CrashKind.TextureDatabase;
        var path = Path.Combine(Path.GetDirectoryName(cfg.GameExe),
            texture ? @"data\ttdb\graphics\ttdb_graphics.ttpf" : "appdata0.rpf");
        var file = new FileInfo(path);
        repairStatus.Text = !file.Exists ? file.Name + " est introuvable dans le dossier du jeu."
            : texture && file.Length != 34411776 ? $"Taille trouvée : {file.Length:N0} octets. Larp attend 34 411 776 octets."
            : texture ? "La base de textures est présente et sa taille correspond."
            : "appdata0.rpf est présent à côté de l’exécutable. Vérifie son intégrité si le problème persiste.";
    }

    void OpenText(string path)
    {
        if (!File.Exists(path)) { repairStatus.Text = "Fichier introuvable pour cette version."; return; }
        Process.Start("notepad.exe", $"\"{path}\"");
    }

    async Task SetShaderHeap(int mb)
    {
        if (cur == null || Running || busy || nvProfileBusy) return;
        var ok = MessageBox.Show(this, $"Attribuer {mb} Mo au profil de shaders NVIDIA de larp ? Windows demandera l’accès administrateur.",
            "Profil NVIDIA", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;
        nvProfileBusy = true;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(cur.Dir, "bin", "larp.exe"), $"nv-profile --mb {mb}")
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = cur.Dir, WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p == null) throw new InvalidOperationException("Impossible de lancer nv-profile.");
            await Task.Run(() => p.WaitForExit());
            MessageBox.Show(this, p.ExitCode == 0 ? "Profil NVIDIA mis à jour. Tu peux vérifier sa valeur avant de relancer."
                : $"nv-profile a renvoyé le code {p.ExitCode}.", "Profil NVIDIA");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            MessageBox.Show(this, "Demande administrateur annulée.", "Profil NVIDIA");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Profil NVIDIA"); }
        finally { nvProfileBusy = false; }
    }

    static async Task<string> ReadShaderHeap(Install install)
    {
        var psi = new ProcessStartInfo(Path.Combine(install.Dir, "bin", "larp.exe"), "nv-profile")
        {
            WorkingDirectory = install.Dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var p = Process.Start(psi);
        var text = await Task.WhenAll(p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        return string.Join("\n", text).Trim();
    }

    async void VerifyShaderHeap()
    {
        try
        {
            repairStatus.Text = await ReadShaderHeap(cur);
            if (repairStatus.Text == "") repairStatus.Text = "nv-profile n’a renvoyé aucun détail.";
        }
        catch (Exception ex) { repairStatus.Text = ex.Message; }
    }
}


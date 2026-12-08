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

internal static class HardwareFixes
{
    internal static int NvidiaShaderHeap(GpuInfo gpu) => gpu.VramGb > 0 && Math.Round(gpu.VramGb) <= 10 ? 1024 : 2048;

    internal static int StreamingLimit(GpuInfo gpu)
    {
        if (gpu.IsIntegrated == true || (gpu.Vendor != "amd" && gpu.Vendor != "nvidia")) return 0;
        double vram = Math.Round(gpu.VramGb);
        if (vram >= 8 && vram <= 12) return 2500;
        return vram >= 6 && vram < 8 ? 1500 : 0;
    }

    internal static bool NeedsLowerBudget(string current, int limit, out int mb) =>
        !int.TryParse(Regex.Split(current ?? "", "[;#]")[0], out mb) || mb <= 0 || mb > limit;
}

public partial class MainWin
{
    const string LarpGuide = "https://github.com/larpcity/larp/blob/main/docs/troubleshooting-and-crashes.md";
    static readonly Dictionary<CrashKind, (string title, string steps)> Help = new()
    {
        [CrashKind.Unknown] = ("Le jeu s’est arrêté sans raison connue", "Le launcher n’a pas reconnu la cause. Ouvre le journal pour voir les dernières erreurs, ou crée un rapport ZIP pour demander de l’aide (relis-le avant de le partager : il contient tes journaux et tes réglages)."),
        [CrashKind.DeviceRemoved] = ("La carte graphique a décroché", ""),
        [CrashKind.DeviceHung] = ("La carte graphique a cessé de répondre", ""),
        [CrashKind.AmdShader] = ("Plantage du pilote AMD pendant la préparation des shaders", "Installe la dernière version de test AMD de larp, mets le cache de côté, puis relance en mode Series S."),
        [CrashKind.AccessViolation] = ("Le jeu a planté (erreur de mémoire)", "Ouvre crashes.log pour voir quel module est en cause. Si c’est le pilote AMD, regarde le cas « Plantage du pilote AMD ». Sinon, crée un rapport ZIP pour demander de l’aide."),
        [CrashKind.WaterTarget] = ("Plus assez de mémoire sur la carte graphique", "Passe en mode Series S avec un streaming limité, ferme les applications gourmandes (navigateur, enregistrement vidéo) et vérifie que Windows utilise bien ta carte graphique dédiée pour larp."),
        [CrashKind.Aborted] = ("Le jeu s’est arrêté de lui-même", "Ouvre le journal : si tu vois « WaterTarget », c’est un manque de mémoire sur la carte graphique, regarde ce cas-là."),
        [CrashKind.UnsupportedGpu] = ("Carte graphique pas assez récente", "larp a besoin du ray tracing et des mesh shaders (cartes récentes uniquement). Sur un PC portable avec deux cartes, choisis la carte dédiée pour larp dans les paramètres graphiques de Windows."),
        [CrashKind.MissingShaders] = ("Fichiers de larp incomplets", "Réinstalle la version de larp depuis le launcher : il manque des dossiers à côté de larp.exe."),
        [CrashKind.BadOptions] = ("Un réglage d’options.ini bloque le démarrage", "Le journal indique le réglage en cause. Pour la limite d’images, seules 30, 40 et 60 sont acceptées. Le chemin du jeu se règle dans le launcher, pas dans options.ini."),
        [CrashKind.GamePath] = ("Le jeu est introuvable", "Indique au launcher le fichier game_scarlett_master.exe, dans le dossier d’origine du jeu (à côté des fichiers .rpf)."),
        [CrashKind.Breakpoint] = ("Le jeu s’est arrêté sur une erreur interne", "Choisis ci-dessous le problème qui ressemble le plus au tien, ou crée un rapport ZIP pour demander de l’aide."),
        [CrashKind.TextureDatabase] = ("Un fichier de textures du jeu manque", "Le fichier des textures du jeu est absent ou abîmé. Recopie-le depuis ta copie du jeu, puis indique à nouveau le jeu au launcher."),
        [CrashKind.Resolution] = ("Résolution non acceptée", "Remets la résolution par défaut, ou mets larp à jour : les versions récentes acceptent aussi le 1440p et l’ultra-large."),
        [CrashKind.SeriesSNative] = ("Mode d’image « natif » incompatible avec Series S", "En mode Series S, choisis Qualité ou Performance pour l’upscaler. Pour garder le mode natif, passe en Series X."),
        [CrashKind.ArchiveMount] = ("Des fichiers du jeu manquent", "Un fichier principal du jeu est absent ou mal nommé à côté de game_scarlett_master.exe. Recopie-le depuis ta copie du jeu."),
        [CrashKind.ArchiveCopy] = ("Des fichiers du jeu sont abîmés", "Un fichier du jeu est incomplet, même si sa taille paraît bonne. Recopie les fichiers du jeu depuis ta copie d’origine."),
        [CrashKind.Audio] = ("Plantage au démarrage à cause du son", "Mets larp à jour. Si ça continue, vérifie ta sortie audio par défaut dans Windows (casque ou haut-parleurs branchés)."),
        [CrashKind.Watchdog] = ("Le jeu s’est figé 30 secondes puis s’est fermé", "Relance : les shaders déjà préparés sont gardés, ça passe souvent au deuxième essai. Si ça recommence, crée un rapport ZIP."),
        [CrashKind.Controls] = ("Clavier, souris ou manette sans réponse", "Attends la fin de la préparation des shaders affichée à l’écran. Si la manette ne répond toujours pas, ferme Steam et DS4Windows puis réessaie."),
        [CrashKind.GreyScreen] = ("Écran gris après la préparation", "Appuie sur Entrée, Start ou A pour ouvrir le menu. Si l’écran reste gris plusieurs minutes avec du son, crée un rapport ZIP."),
        [CrashKind.WhiteScreen] = ("Écran blanc en plein écran", "Sur certains écrans 1440p, Alt+Entrée donne un écran blanc. Reste en fenêtré ou passe en Series S."),
        [CrashKind.PhoneAudio] = ("Pas de voix pendant les appels", "Mets larp à jour. Si les sous-titres clignotent avec FSR, désactive la génération d’images."),
        [CrashKind.Defender] = ("Alerte de l’antivirus Windows", "Vérifie que larp vient bien des versions officielles : le launcher contrôle l’empreinte de chaque version qu’il télécharge."),
        [CrashKind.DisplaySignal] = ("L’écran perd le signal en plein écran", "Arrive surtout sur les écrans 240 Hz : mets larp à jour."),
        [CrashKind.DualSense] = ("Gâchette R2 de la DualSense bloquée", "Mets larp à jour : les versions récentes relâchent les gâchettes à la fermeture du jeu."),
        [CrashKind.CustomControls] = ("Touches personnalisées ignorées", "Change tes touches directement en jeu avec F10 → Controls : larp les enregistre au bon endroit."),
        [CrashKind.Cache] = ("Les shaders se préparent à chaque lancement", "Lance toujours la même version depuis le launcher. Après certaines mises à jour, une nouvelle préparation est normale. Si ça arrive à chaque fois, un outil de nettoyage ou l’antivirus efface peut-être le cache."),
        [CrashKind.WarmManifest] = ("Saccades alors que les shaders sont prêts", "L’index du cache est peut-être abîmé. Mets-le de côté (le jeu doit être fermé) : larp le reconstruira au prochain lancement."),
        [CrashKind.FirstPerson] = ("Caméra bloquée à la première personne", "Appuie sur F7 en jeu, ou repasse à la troisième personne ci-dessous."),
        [CrashKind.Shadows] = ("Ombres pixelisées ou qui scintillent", "Attends la fin de la préparation des shaders. Sinon, baisse les ombres ci-dessous ou passe en Series S."),
        [CrashKind.Stutter] = ("Saccades régulières ou son qui craque", "Mets larp à jour, et active l’attente de compilation de 8 ms si les saccades arrivent en roulant."),
        [CrashKind.SaveMigration] = ("Récupérer des sauvegardes d’un autre projet", "Copie ensemble les dossiers saves et storage de l’ancien projet dans le profil larp (jeu fermé). Sauvegarde d’abord ton profil actuel."),
        [CrashKind.LinuxProton] = ("Problèmes sous Linux / Proton", "Utilise le paquet Linux de larp et ses scripts. Le guide de larp détaille les solutions."),
    };

    LarpRun lastRun;
    LarpCrash lastCrash;
    string lastRepair;
    readonly HashSet<string> triedRepairs = new(StringComparer.OrdinalIgnoreCase);
    ComboBox crashTopic;
    TextBlock crashSummary, crashAdvice, repairStatus;
    WrapPanel crashActions;
    Button crashReport;
    TextBlock hardwareSummary, hardwareStatus;
    StackPanel hardwareSuggestions;
    string queuedRepairDir;
    (string key, string value) queuedRepair;
    bool nvProfileBusy, showTests;

    LarpCrash CurrentCrash => lastCrash != null && cur != null &&
        string.Equals(cur.Dir, lastCrash.VersionDirectory, StringComparison.OrdinalIgnoreCase) ? lastCrash : null;

    void BuildTroubleshooting()
    {
        hardwarePanel.Children.Add(new TextBlock { Text = "Solutions par symptôme", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 6) });
        crashSummary = Muted("", hardwarePanel);
        crashSummary.TextWrapping = TextWrapping.Wrap;
        crashTopic = new ComboBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 8, 0, 0), IsTextSearchEnabled = true, MaxDropDownHeight = 340 };
        System.Windows.Automation.AutomationProperties.SetName(crashTopic, "Symptôme de larp");
        hardwarePanel.Children.Add(crashTopic);
        foreach (var entry in Help)
            crashTopic.Items.Add(new ComboBoxItem { Content = entry.Value.title, Tag = entry.Key });
        crashTopic.SelectionChanged += (s, e) => RefreshTroubleshooting();
        crashAdvice = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 12, 0, 10) };
        hardwarePanel.Children.Add(crashAdvice);
        crashActions = new WrapPanel();
        hardwarePanel.Children.Add(crashActions);
        repairStatus = Muted("", hardwarePanel, 4);
        repairStatus.TextWrapping = TextWrapping.Wrap;
        var reports = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        hardwarePanel.Children.Add(reports);
        SmallBtn("Ouvrir le journal", () => { Show("Journal"); RefreshJournal(true); }, reports);
        crashReport = SmallBtn("Créer un rapport ZIP", async () =>
        {
            Show("Journal");
            RefreshJournal(true);
            await MakeReport();
        }, reports);
        SmallBtn("Guide officiel de larp", () => OpenShell(LarpGuide), reports);
        F<Button>("CrashBtn").Click += (s, e) => OpenTroubleshooting();
        crashTopic.SelectedIndex = 0;
    }

    void BuildHardwareSupport()
    {
        hardwarePanel.Children.Add(new TextBlock { Text = "Correctifs pour mon PC", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        hardwareSummary = Muted("", hardwarePanel);
        hardwareSummary.TextWrapping = TextWrapping.Wrap;
        hardwareSuggestions = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        hardwarePanel.Children.Add(hardwareSuggestions);
        hardwareStatus = Muted("", hardwarePanel, 4);
        hardwareStatus.TextWrapping = TextWrapping.Wrap;
    }

    void RefreshSupportTab()
    {
        RefreshHardwareSupport();
        RefreshTroubleshooting();
    }

    void RefreshHardwareSupport()
    {
        hardwareSummary.Text = $"Processeur : {cpu.Name} · {cpu.Threads} threads";
        if (cpu.CoresDetected) hardwareSummary.Text += $" · {cpu.Cores} cœurs";
        hardwareSummary.Text += $"\nCarte retenue : {DescribeGpu(gpu)}";
        if (Pc.RamGb > 0) hardwareSummary.Text += $"\nRAM : {Math.Round(Pc.RamGb)} Go" + (Pc.RamMts > 0 ? $" à {Pc.RamMts} MT/s" : "") + (Pc.Laptop ? " · PC portable" : "");
        if (gpuAdapters.Count > 1 || (gpu.Vendor == "" && gpuAdapters.Count > 0))
            hardwareSummary.Text += "\nCartes détectées : " + string.Join(" · ", gpuAdapters.Select(DescribeGpu));

        hardwareSuggestions.Children.Clear();
        PcAdvice();
        if (cfg.FastCompile && !CpuInfo.FastCompileOk(gpu.Vendor, cpu))
        {
            string reason = gpu.Vendor == "amd" ? "Sur AMD, forcer davantage de threads peut rendre la compilation des shaders instable."
                : $"Avec {cpu.Threads} threads, laisser larp gérer la compilation des shaders limite les à-coups.";
            HardwareSuggestion(reason, "Désactiver la compilation rapide", () => ApplyHardwarePerformance(() => cfg.FastCompile = false));
        }
        if (cfg.CoresTitle && cpu.CoresDetected && !cpu.CoresTitleOk)
            HardwareSuggestion($"Avec {cpu.Cores} cœurs physiques, larp peut répartir lui-même les 8 cœurs de la console.",
                "Laisser larp répartir les cœurs", () => ApplyHardwarePerformance(() => cfg.CoresTitle = false));

        if (cur == null)
        {
            Muted("Installe une version de larp pour accéder aux correctifs graphiques.", hardwareSuggestions).TextWrapping = TextWrapping.Wrap;
            return;
        }

        if (gpu.Vendor == "nvidia" && gpu.VramGb > 0)
        {
            int mb = ShaderHeapMb;
            var actions = HardwareSuggestion("Le guide de larp conseille ce profil NVIDIA : il évite que la carte graphique décroche au chargement.",
                $"Régler le profil NVIDIA ({mb:N0} Mo)", async () => { var r = await SetShaderHeap(mb); if (r != null) hardwareStatus.Text = r; });
            RepairButton("Vérifier le profil NVIDIA", () => VerifyShaderHeap(hardwareStatus), actions, hardwareStatus);
        }

        int limit = HardwareFixes.StreamingLimit(gpu);
        if (limit > 0)
        {
            try
            {
                var options = Path.Combine(cur.Dir, "options.ini");
                if (!cfg.SeriesS || cfg.Upscale == "native" || HardwareFixes.NeedsLowerBudget(Ops.ReadFlat(options, "stream_budget"), limit, out _))
                    HardwareSuggestion($"Le mode Series S et un budget de streaming plafonné à {limit:N0} Mo réduisent la pression sur les {Math.Round(gpu.VramGb)} Go de VRAM.",
                        $"Series S et streaming limité à {limit:N0} Mo", () =>
                        {
                            hardwareStatus.Text = ApplySafeMemoryFix(limit) ?? "Ces réglages sont déjà appliqués.";
                            RefreshHardwareSupport();
                        });
            }
            catch (IOException) { Muted("Impossible de lire le budget de streaming de cette installation.", hardwareSuggestions).TextWrapping = TextWrapping.Wrap; }
            catch (UnauthorizedAccessException) { Muted("Accès refusé à options.ini pour cette installation.", hardwareSuggestions).TextWrapping = TextWrapping.Wrap; }
        }

        if (gpuAdapters.Count > 1)
            HardwareSuggestion("Plusieurs GPU sont disponibles. Dans les paramètres graphiques de Windows, associe larp au GPU haute performance.",
                "Paramètres graphiques Windows", () => OpenWindowsGraphics(hardwareStatus));

        if (hardwareSuggestions.Children.Count == 0)
            Muted("Aucun correctif à proposer avec le matériel et les réglages détectés.", hardwareSuggestions).TextWrapping = TextWrapping.Wrap;
    }

    static string DescribeGpu(GpuInfo adapter) => adapter.Name +
        (adapter.VramGb > 0 ? $" · {Math.Round(adapter.VramGb)} Go de VRAM" : "") +
        (adapter.IsIntegrated == true ? " · intégrée" : "");

    WrapPanel HardwareSuggestion(string reason, string label, Action fix)
    {
        Muted(reason, hardwareSuggestions).TextWrapping = TextWrapping.Wrap;
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        hardwareSuggestions.Children.Add(actions);
        RepairButton(label, fix, actions, hardwareStatus);
        return actions;
    }

    void ApplyHardwarePerformance(Action change)
    {
        change();
        cfg.Save();
        RefreshSettings();
        hardwareStatus.Text = "Réglage enregistré pour le prochain lancement.";
    }

    void OpenTroubleshooting()
    {
        Show("Set");
        ShowTab("hardware");
        ShowCrashDiagnosis();
        UpdateLayout();
        crashTopic.BringIntoView();
    }

    void ShowCrashDiagnosis()
    {
        repairStatus.Text = CurrentCrash != null ? lastRepair ?? "" : "";
        var kind = CurrentCrash?.Kind ?? CrashKind.Unknown;
        crashTopic.SelectedItem = crashTopic.Items.Cast<ComboBoxItem>().First(item => (CrashKind)item.Tag == kind);
        RefreshTroubleshooting();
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
        RefreshPlay();
        if (hardwarePanel.IsVisible) ShowCrashDiagnosis();
        if (CurrentCrash != null && cfg.AutoCrashRepair && !Running && !busy)
            await ProposeCrashFix(CurrentCrash);
    }

    // Apres un arret reconnu : une fenetre explique la cause en clair et propose, en un clic, ce que le
    // guide de larp conseille pour ce materiel. Rien n'est change sans l'accord du joueur ; une seule
    // proposition par cause et par version.
    async Task ProposeCrashFix(LarpCrash crash)
    {
        var install = cur;
        if (install == null) return;
        if (askOpen) { pendingProposal = crash; return; } // une autre fenetre est ouverte : on propose juste apres
        if (!triedRepairs.Add(install.Dir + "|" + (IsDeviceCrash(crash.Kind) ? "device" : crash.Kind.ToString()))) return;
        var (text, apply) = CrashFixPlan(crash, install, gpu, Vendor);
        // Cause inconnue et rien a proposer (ou jeu ferme de force) : la ligne de l'accueil suffit, pas de fenetre.
        if (apply.Count == 0 && (crash.Kind == CrashKind.Unknown || lastRun?.ForcedClose == true)) return;
        var buttons = apply.Count == 0 ? new[] { "Voir le dépannage", "Fermer" } : new[] { "Appliquer la solution", "Voir le détail", "Plus tard" };
        crashAsked = true;
        int pick = Ask("Le jeu s’est arrêté", text, buttons);
        if (apply.Count == 0) { if (pick == 0) OpenTroubleshooting(); return; }
        if (pick == 1) { OpenTroubleshooting(); return; }
        if (pick != 0 || cur != install || Running || busy) return;

        var done = new List<string>();
        bool failed = false;
        foreach (var step in apply)
        {
            // L'autorisation de Windows peut prendre du temps : on reverifie avant chaque etape.
            if (cur != install || Running || busy) { failed = true; done.Add("Arrêté : le jeu a été relancé ou la version a changé entre-temps."); break; }
            try { var (ok, msg) = await step(); if (!ok) failed = true; if (!string.IsNullOrEmpty(msg)) done.Add(msg); }
            catch (Exception ex) { failed = true; done.Add("Une étape n’a pas pu être appliquée : " + ex.Message); }
        }
        lastRepair = done.Count == 0 ? "Ces réglages étaient déjà en place." : string.Join("\n", done) + (failed ? "" : "\nRelance le jeu pour essayer.");
        RefreshAll();
        if (hardwarePanel.IsVisible) ShowCrashDiagnosis();
        Ask(failed ? "Solution appliquée en partie" : "Solution appliquée", lastRepair, "OK");
    }

    // Texte de la fenetre et etapes a appliquer, selon la cause et la carte graphique detectee.
    (string text, List<Func<Task<(bool ok, string msg)>>> apply) CrashFixPlan(LarpCrash crash, Install install, GpuInfo g, string vendor)
    {
        double vram = Math.Round(g.VramGb);
        var steps = new List<string>();
        var apply = new List<Func<Task<(bool ok, string msg)>>>();
        Func<string, Task<(bool, string)>> Done = m => Task.FromResult((true, m));
        string cause;

        if (IsDeviceCrash(crash.Kind))
        {
            cause = "La carte graphique a décroché pendant le jeu (le pilote s’est réinitialisé). C’est un problème connu de larp, que son guide sait corriger.";
            if (vendor == "nvidia")
            {
                int mb = HardwareFixes.NvidiaShaderHeap(g);
                steps.Add($"donner {mb:N0} Mo au profil de shaders NVIDIA de larp (Windows te demandera l’autorisation) ;");
                apply.Add(async () =>
                {
                    var r = await SetShaderHeap(mb, false);
                    return r != null && r.StartsWith("Profil NVIDIA réglé") ? (true, r) : (false, r ?? "Profil NVIDIA non modifié : réessaie depuis Réglages → Dépannage, jeu fermé.");
                });
            }
            int limit = HardwareFixes.StreamingLimit(g);
            if (limit > 0 && (vendor == "nvidia" || vendor == "amd") && NeedsMemoryFix(install, limit))
            {
                steps.Add($"passer en mode Series S avec un streaming limité à {limit:N0} Mo, plus léger pour les {vram} Go de ta carte ;");
                apply.Add(() => Done(ApplySafeMemoryFix(limit)));
            }
            if (vendor == "amd" && steps.Count == 0)
                cause += "\n\nSur AMD, le guide conseille d’essayer la dernière version de test de larp et de mettre le cache de côté après un changement de pilote. Les deux se font dans Réglages → Dépannage.";
        }
        else if (crash.Kind == CrashKind.WaterTarget)
        {
            cause = "La carte graphique n’avait plus assez de mémoire.";
            if (vram >= 6 && vram <= 8 && NeedsMemoryFix(install, 2000))
            {
                steps.Add("passer en mode Series S avec un streaming limité à 2 000 Mo ;");
                apply.Add(() => Done(ApplySafeMemoryFix(2000)));
            }
        }
        else if (crash.Kind == CrashKind.Resolution)
        {
            cause = "Cette version de larp n’accepte pas la résolution choisie.";
            steps.Add("remettre la résolution par défaut ;");
            apply.Add(() => Done(TryRemoveSetting(install.SettingsIni, "resolution") ? "Résolution par défaut rétablie." : null));
        }
        else if (crash.Kind == CrashKind.BadOptions && crash.Evidence == "game_dir")
        {
            cause = "Un ancien réglage du chemin du jeu dans options.ini empêche le démarrage.";
            steps.Add("retirer ce réglage : le launcher indique déjà le jeu à larp ;");
            apply.Add(() => Done(TryRemoveSetting(Path.Combine(install.Dir, "options.ini"), "game_dir") ? "Ancien chemin du jeu retiré." : null));
        }
        else if (crash.Kind == CrashKind.SeriesSNative && cfg.SeriesS && cfg.Upscale == "native")
        {
            cause = "Le mode d’image « natif » plante en mode Series S.";
            steps.Add("passer l’upscaler en Qualité ;");
            apply.Add(() => { cfg.Upscale = "quality"; Custom(); return Done("Upscaler en Qualité."); });
        }
        else cause = Help[crash.Kind].title + ".";

        string text = cause + (steps.Count == 0
            ? (cause.Contains("Dépannage") ? "" : "\n\nRien à corriger automatiquement. Les pistes de larp pour ce cas sont dans Réglages → Dépannage.")
            : "\n\nLe guide de larp conseille de :\n" + string.Join("\n", steps.Select(x => "•  " + x)).TrimEnd(';', ' ') + ".\n\nTu pourras changer ces réglages ensuite dans Réglages → Graphismes.");
        return (text, apply);
    }

    void RefreshTroubleshooting()
    {
        if (!(crashTopic.SelectedItem is ComboBoxItem item)) return;
        var kind = (CrashKind)item.Tag;
        var info = Help[kind];
        var detected = CurrentCrash;
        crashSummary.Text = detected == null ? "Choisis le symptôme à examiner."
            : "Dernier lancement : " + Help[detected.Kind].title
                + (detected.Code.HasValue ? $"  (code 0x{unchecked((uint)detected.Code.Value):X8})" : "");

        bool device = IsDeviceCrash(kind);
        crashAdvice.Text = device ? DeviceAdvice() : info.steps;

        var actions = crashActions;
        actions.Children.Clear();
        var tests = new List<(string label, string key, string value)>();
        crashReport.IsEnabled = cur != null;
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
                    RepairButton($"Régler le profil NVIDIA ({mb:N0} Mo)", async () => { var r = await SetShaderHeap(mb); if (r != null) repairStatus.Text = r; }, actions);
                    RepairButton("Vérifier le profil NVIDIA", () => VerifyShaderHeap(repairStatus), actions);
                }
                int limit = HardwareFixes.StreamingLimit(gpu);
                if (limit > 0) RepairButton($"Series S et streaming limité à {limit:N0} Mo", () => ApplySeriesS(limit), actions);
                else RepairButton("Passer en Series S", () => ApplySeriesS(), actions);
                if (Vendor == "amd") RepairButton("Mettre le cache de côté", SetCacheAside, actions);
                tests.Add(("Journal détaillé de la carte graphique", "LARP_D3D12_DRED", "1"));
                tests.Add(("Sans les vues d’octets", "LARP_BYTE_VIEWS", "0"));
                tests.Add(("Sans les shaders corrigés de larp", "LARP_SHADER_REPLACE", "0"));
                tests.Add(("Sans le runtime Direct3D fourni", "LARP_AGILITY", "0"));
            }
            if (kind == CrashKind.AmdShader)
            {
                SmallBtn("Ouvrir les versions AMD de larp", () => OpenShell("https://github.com/larpcity/larp/releases"), actions);
                RepairButton("Mettre le cache de côté", SetCacheAside, actions);
                RepairButton("Passer en Series S", () => ApplySeriesS(), actions);
            }
            if (kind == CrashKind.WaterTarget)
            {
                RepairButton("Series S et streaming limité à 2 000 Mo", () => ApplySeriesS(2000), actions);
                RepairButton("Paramètres de mémoire virtuelle", () => Process.Start("SystemPropertiesPerformance.exe"), actions);
            }
            if (kind == CrashKind.WaterTarget || kind == CrashKind.UnsupportedGpu)
                RepairButton("Paramètres graphiques Windows", () => OpenWindowsGraphics(repairStatus), actions);
            if (kind == CrashKind.Resolution)
                RepairButton("Rétablir la résolution de la console", () => RemoveSetting(cur.SettingsIni, "resolution"), actions);
            if (kind == CrashKind.SeriesSNative)
            {
                PictureFix("Passer l’upscaler en Qualité", actions, ("upscaler_mode", "quality"));
                PictureFix("Passer l’upscaler en Performance", actions, ("upscaler_mode", "performance"));
                RepairButton("Passer en Series X", () => { cfg.SeriesS = false; Custom(); repairStatus.Text = "Mode Series X sélectionné."; }, actions);
            }
            if (kind == CrashKind.WhiteScreen || kind == CrashKind.Shadows)
                RepairButton("Passer en Series S", () => ApplySeriesS(), actions);
            if (kind == CrashKind.BadOptions)
            {
                var options = Path.Combine(cur.Dir, "options.ini");
                RepairButton("Retirer l’ancien chemin du jeu", () => RemoveSetting(options, "game_dir"), actions);
                foreach (var rate in new[] { "30", "40", "60" })
                    RepairButton($"Limiter à {rate} images/s", () =>
                    {
                        EditIni(options, copy => Ops.WriteFlat(copy, "frame_rate", rate));
                        RebuildGame();
                        repairStatus.Text = $"Limite de {rate} i/s enregistrée pour le prochain lancement.";
                    }, actions);
                SmallBtn("Ouvrir options.ini", () => OpenText(options), actions);
            }
            if (kind == CrashKind.Watchdog)
            {
                tests.Add(("Noter l’état du jeu au moment du blocage", "LARP_STACKS_AT_KILL", "1"));
                tests.Add(("Sans la coupure au bout de 30 s", "LARP_TITLE_WATCHDOG", "0"));
            }
            if (kind == CrashKind.WarmManifest)
            {
                RepairButton("Mettre l’index du cache de côté", SetWarmManifestAside, actions);
                tests.Add(("Vérifier l’index du cache", "LARP_WARM_MANIFEST", "verify"));
                tests.Add(("Sans l’index du cache", "LARP_WARM_MANIFEST", "0"));
            }
            if (kind == CrashKind.Audio)
                SmallBtn("Paramètres audio de Windows", () => OpenShell("ms-settings:sound"), actions);
            if (kind == CrashKind.PhoneAudio)
                PictureFix("Désactiver la génération d’images", actions, ("frame_generation", "off"));
            if (kind == CrashKind.FirstPerson)
                PictureFix("Repasser en vue à la troisième personne", actions, ("first_person", "off"));
            if (kind == CrashKind.Shadows)
            {
                PictureFix("Passer les ombres locales en qualité basse", actions, ("rt_local_shadows", "low"));
                PictureFix("Rétablir le niveau de détail complet des textures", actions, ("texture_detail", "full"));
                if (gpu.Vendor == "nvidia")
                    PictureFix("Appliquer le réglage NVIDIA pour les ombres du soleil", actions,
                        ("directional_screen_space_shadow_quality", "0"), ("rt_directional_shadows", "low"), ("shadow_soft_shadows", "low"));
            }
            if (kind == CrashKind.Stutter)
            {
                if (!cfg.PipelineWait)
                    RepairButton("Activer l’attente de compilation de 8 ms", () =>
                    {
                        cfg.PipelineWait = true;
                        cfg.Save();
                        RefreshSettings();
                        repairStatus.Text = "L’attente de compilation sera active au prochain lancement.";
                    }, actions);
                SmallBtn("Paramètres de mémoire virtuelle", () => Process.Start("SystemPropertiesPerformance.exe"), actions);
            }
            if (kind == CrashKind.CustomControls)
            {
                var controls = Path.Combine(cur.Dir, "controls.ini");
                RepairButton("Créer ou ouvrir controls.ini", () => { EnsureControlsFile(controls); OpenText(controls); }, actions);
                if (File.Exists(controls))
                    tests.Add(("Forcer ce controls.ini", "LARP_CONTROLS_INI", controls));
            }
            if (kind == CrashKind.SaveMigration)
            {
                RepairButton("Sauvegarder le profil larp", () =>
                {
                    var zip = BackupSaves(false);
                    repairStatus.Text = zip == null ? "Aucune sauvegarde de jeu dans ce profil." : "Sauvegarde créée · " + zip;
                }, actions);
                SmallBtn("Ouvrir le profil larp", () => { Directory.CreateDirectory(cur.DataDir); OpenShell(cur.DataDir); }, actions);
            }
            if (kind == CrashKind.AmdShader || kind == CrashKind.MissingShaders || kind == CrashKind.Resolution ||
                kind == CrashKind.Audio || kind == CrashKind.PhoneAudio || kind == CrashKind.DisplaySignal ||
                kind == CrashKind.DualSense || kind == CrashKind.Stutter || (device && Vendor == "amd"))
                SmallBtn("Versions de larp", OnUpdPill, actions);
            if (kind != CrashKind.LinuxProton && kind != CrashKind.SaveMigration)
                SmallBtn("Ouvrir crashes.log", () => OpenText(Path.Combine(cur.DataDir, "crashes.log")), actions);
        }
        if (kind == CrashKind.SaveMigration)
            SmallBtn("Guide de transfert", () => OpenShell("https://github.com/larpcity/larp/blob/main/docs/setup-and-quickstart.md#4-migrating-game-saves-darner--victory--foxhound--larp"), actions);
        if (kind == CrashKind.LinuxProton)
            SmallBtn("Solutions Linux / Proton", () => OpenShell(LarpGuide + "#4-visual-audio--input-quirks"), actions);
        if (tests.Count > 0)
        {
            var box = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            actions.Children.Add(box);
            var toggle = new WrapPanel();
            box.Children.Add(toggle);
            SmallBtn(showTests ? "▴  Masquer les tests avancés" : "▾  Tests avancés (pour un rapport de bug)", () => { showTests = !showTests; RefreshTroubleshooting(); }, toggle);
            if (showTests)
            {
                Muted("Un seul test à la fois : il s’applique au prochain lancement de cette version, puis tu peux l’annuler. Utile surtout pour un rapport de bug.", box).TextWrapping = TextWrapping.Wrap;
                var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                box.Children.Add(row);
                foreach (var t in tests) TestButton(t.label, t.key, t.value, row);
            }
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

    bool crashAsked;
    LarpCrash pendingProposal;

    // Series S et streaming deja en place : rien a proposer de ce cote.
    bool NeedsMemoryFix(Install install, int limit)
    {
        try { return !cfg.SeriesS || cfg.Upscale == "native" || HardwareFixes.NeedsLowerBudget(Ops.ReadFlat(Path.Combine(install.Dir, "options.ini"), "stream_budget"), limit, out _); }
        catch { return true; }
    }

    static bool IsDeviceCrash(CrashKind kind) => kind == CrashKind.DeviceRemoved || kind == CrashKind.DeviceHung;

    string ApplySafeMemoryFix(int limit)
    {
        string path = Path.Combine(cur.Dir, "options.ini");
        string current = Ops.ReadFlat(path, "stream_budget");
        bool lowerBudget = HardwareFixes.NeedsLowerBudget(current, limit, out int mb);
        if (lowerBudget)
            EditIni(path, copy => Ops.WriteFlat(copy, "stream_budget", limit.ToString()));
        bool changeUpscaler = cfg.Upscale == "native";
        bool changeMode = !cfg.SeriesS || changeUpscaler;
        if (changeMode)
        {
            if (changeUpscaler && File.Exists(cur.SettingsIni))
                EditIni(cur.SettingsIni, copy => Ops.WritePicture(copy, new Dictionary<string, string> { ["upscaler_mode"] = "quality" }));
            cfg.SeriesS = true;
            if (changeUpscaler) cfg.Upscale = "quality";
            Custom();
        }
        return lowerBudget || changeMode
            ? $"Mode Series S et streaming limité à {(lowerBudget ? limit : mb):N0} Mo."
            : null;
    }

    int ShaderHeapMb => HardwareFixes.NvidiaShaderHeap(gpu);

    string DeviceAdvice()
    {
        int limit = HardwareFixes.StreamingLimit(gpu);
        string mem = limit > 0 ? $" Avec les {Math.Round(gpu.VramGb)} Go de ta carte, passe aussi en mode Series S avec un streaming limité à {limit:N0} Mo." : "";
        string steps = Vendor == "nvidia"
            ? $"Le guide de larp conseille de donner {ShaderHeapMb:N0} Mo au profil de shaders NVIDIA (Windows demande l’autorisation une fois).{mem} Vérifie aussi que Resizable BAR est activé dans le BIOS."
            : $"Le guide de larp conseille d’essayer la dernière version de test AMD et de mettre le cache de côté après un changement de pilote.{mem}";
        return steps + "\n\nSi le problème revient, les tests avancés aident à trouver la cause pour un rapport de bug.";
    }

    void RepairButton(string label, Action fix, Panel panel, TextBlock status = null) => SmallBtn(label, () =>
    {
        if (Running || busy) { (status ?? repairStatus).Text = "Ferme le jeu et attends la fin de l’installation avant d’appliquer un correctif."; return; }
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
        {
            repairStatus.Text = ApplySafeMemoryFix(budget) ?? "Ces réglages sont déjà appliqués.";
            return;
        }
        cfg.SeriesS = true;
        if (cfg.Upscale == "native") cfg.Upscale = "quality";
        Custom();
        ApplyGraphicsNow();
        repairStatus.Text = "Mode Series S sélectionné.";
    }

    void PictureFix(string label, Panel panel, params (string key, string value)[] settings)
    {
        RepairButton(label, () =>
        {
            var values = settings.ToDictionary(setting => setting.key, setting => setting.value);
            EditIni(cur.SettingsIni, copy => Ops.WritePicture(copy, values));
            Ops.ReadGraphicsInto(cur, cfg);
            cfg.Save();
            RefreshAll();
            repairStatus.Text = "Réglage enregistré pour le prochain lancement.";
        }, panel);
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

    static int MoveWarmManifests(string installation)
    {
        var cache = new DirectoryInfo(Path.Combine(installation, "cache"));
        var pipelines = new DirectoryInfo(Path.Combine(cache.FullName, "pipelines"));
        const FileAttributes link = FileAttributes.ReparsePoint;
        if (!cache.Exists || (cache.Attributes & link) != 0 || !pipelines.Exists || (pipelines.Attributes & link) != 0) return 0;

        int moved = 0;
        foreach (var folder in pipelines.EnumerateDirectories().Where(dir => dir.Name == "blobs" || dir.Name.StartsWith("blobs-", StringComparison.OrdinalIgnoreCase)))
        {
            if ((folder.Attributes & link) != 0) continue;
            var manifest = new FileInfo(Path.Combine(folder.FullName, "warm-manifest-v1.bin"));
            if (!manifest.Exists || (manifest.Attributes & link) != 0) continue;
            var backup = Path.ChangeExtension(manifest.FullName, ".bak");
            for (int copy = 1; File.Exists(backup) || Directory.Exists(backup); copy++)
                backup = Path.ChangeExtension(manifest.FullName, $".{copy:X3}");
            manifest.MoveTo(backup);
            moved++;
        }
        return moved;
    }

    void SetWarmManifestAside()
    {
        int moved = MoveWarmManifests(cur.Dir);
        repairStatus.Text = moved == 0 ? "Index introuvable dans le cache de cette installation. Vérifie l’emplacement personnalisé si tu en utilises un."
            : $"{moved} index mis de côté. Larp reconstruira l’index au prochain lancement.";
    }

    static void OpenShell(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    void OpenWindowsGraphics(TextBlock status)
    {
        string exe = Path.Combine(cur.Dir, "bin", "larp.exe");
        System.Windows.Clipboard.SetText(exe);
        OpenShell("ms-settings:display-advancedgraphics");
        status.Text = "Chemin de larp.exe copié. Ajoute-le aux préférences graphiques et choisis Haute performance.";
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

    async Task<string> SetShaderHeap(int mb, bool confirm = true)
    {
        if (cur == null || Running || busy || nvProfileBusy) return null;
        if (confirm && MessageBox.Show(this, $"Donner {mb} Mo au profil de shaders NVIDIA de larp ? Windows demandera ton autorisation.",
            "Profil NVIDIA", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return null;
        nvProfileBusy = true;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(cur.Dir, "bin", "larp.exe"), $"nv-profile --mb {mb}")
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = cur.Dir, WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p == null) throw new InvalidOperationException("Impossible de lancer nv-profile.");
            await Task.Run(() => p.WaitForExit());
            var msg = p.ExitCode == 0 ? $"Profil NVIDIA réglé sur {mb:N0} Mo." : $"Le profil NVIDIA n’a pas pu être réglé (code {p.ExitCode}).";
            if (confirm) MessageBox.Show(this, msg, "Profil NVIDIA");
            return msg;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            const string msg = "Profil NVIDIA non modifié : l’autorisation de Windows a été refusée.";
            if (confirm) MessageBox.Show(this, msg, "Profil NVIDIA");
            return msg;
        }
        catch (Exception ex) { if (confirm) MessageBox.Show(this, ex.Message, "Profil NVIDIA"); return "Profil NVIDIA : " + ex.Message; }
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

    async void VerifyShaderHeap(TextBlock status)
    {
        var install = cur;
        try
        {
            var profile = await ReadShaderHeap(install);
            if (cur == install) status.Text = profile == "" ? "nv-profile n’a renvoyé aucun détail." : profile;
        }
        catch (Exception ex) { if (cur == install) status.Text = ex.Message; }
    }
}


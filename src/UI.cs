using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodesysVersionFinder
{
    static class Theme
    {
        public static readonly Font Base = new Font("Segoe UI", 9.5f);
        public static readonly Font Small = new Font("Segoe UI", 8.75f);
        public static readonly Font Title = new Font("Segoe UI Semibold", 16f);
        public static readonly Font Heading = new Font("Segoe UI Semibold", 11f);
        public static readonly Color Muted = Color.FromArgb(96, 96, 96);
        public static readonly Color Ok = Color.FromArgb(16, 124, 16);
        public static readonly Color Warn = Color.FromArgb(157, 93, 0);
        public static readonly Color Bad = Color.FromArgb(196, 43, 28);
        public static readonly Color Band = Color.FromArgb(243, 243, 243);

        public static Icon AppIcon
        {
            get
            {
                try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                catch { return SystemIcons.Application; }
            }
        }

        public static Label Text(string text, Font font, Color color, int width)
        {
            return new Label
            {
                Text = text, Font = font, ForeColor = color, AutoSize = true,
                MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 6),
                UseMnemonic = false
            };
        }

        public static Button Button(string text, bool primary)
        {
            var b = new Button
            {
                Text = text, Font = Base, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(92, 30), Padding = new Padding(8, 0, 8, 0), Margin = new Padding(8, 0, 0, 0),
                UseVisualStyleBackColor = !primary
            };
            if (primary)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = Color.FromArgb(0, 95, 184);
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = Color.FromArgb(0, 84, 163);
            }
            return b;
        }
    }

    /// <summary>Fenêtre de base : contenu empilé en haut, bandeau de boutons en bas.</summary>
    class DialogBase : Form
    {
        protected readonly int ContentWidth;
        readonly int padH;
        protected readonly FlowLayoutPanel Content;
        protected readonly FlowLayoutPanel Buttons;

        public DialogBase()
        {
            Font = Theme.Base;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Icon = Theme.AppIcon;

            // Les polices (en points) suivent le DPI ; les largeurs en pixels sont mises à l'échelle à la main.
            float scale;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            ContentWidth = (int)(470 * scale);
            padH = (int)(22 * scale);
            int full = ContentWidth + 2 * padH;

            Content = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
                Padding = new Padding(padH, (int)(20 * scale), padH, (int)(10 * scale)),
                Location = Point.Empty, MinimumSize = new Size(full, 0), MaximumSize = new Size(full, 0)
            };
            Buttons = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false, AutoSize = true,
                Padding = new Padding((int)(14 * scale), (int)(12 * scale), (int)(14 * scale), (int)(12 * scale)),
                BackColor = Theme.Band, MinimumSize = new Size(full, 0), MaximumSize = new Size(full, 0)
            };
            Controls.Add(Content);
            Controls.Add(Buttons);
        }

        /// <summary>Recalcule la taille de la fenêtre après (re)construction du contenu.</summary>
        protected void Fit()
        {
            Content.PerformLayout();
            Buttons.PerformLayout();
            int h1 = Content.PreferredSize.Height;
            Buttons.Location = new Point(0, h1);
            ClientSize = new Size(ContentWidth + 2 * padH, h1 + Buttons.PreferredSize.Height);
        }

        protected void ClearAll()
        {
            Content.Controls.Clear();
            Buttons.Controls.Clear();
        }

        protected void Add(Control c) { Content.Controls.Add(c); }
    }

    /// <summary>Analyse d'un projet : progression puis résultat dans la même fenêtre.</summary>
    sealed class AnalysisForm : DialogBase
    {
        readonly string projectPath;
        readonly bool openDirectly;
        bool cancelled;
        bool useCache = true;
        DateTime started;
        System.Windows.Forms.Timer timer;
        Label elapsed;
        AnalysisResult result;

        public AnalysisForm(string projectPath, bool openDirectly)
        {
            this.projectPath = projectPath;
            this.openDirectly = openDirectly;
            Text = Setup.AppName;
            Shown += delegate { StartAnalysis(); };
            FormClosing += delegate { cancelled = true; };
        }

        void StartAnalysis()
        {
            cancelled = false;
            ClearAll();
            Add(Theme.Text(Path.GetFileName(projectPath), Theme.Small, Theme.Muted, ContentWidth));
            Add(Theme.Text("Analyse du projet…", Theme.Heading, ForeColor, ContentWidth));
            Add(Theme.Text("CODESYS lit le profil en arrière-plan, sur une copie du fichier. Comptez 10 à 40 secondes.", Theme.Base, Theme.Muted, ContentWidth));
            var bar = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = ContentWidth, Height = 8, Margin = new Padding(0, 6, 0, 6) };
            Add(bar);
            elapsed = Theme.Text("", Theme.Small, Theme.Muted, ContentWidth);
            Add(elapsed);
            var hint = Theme.Text("", Theme.Base, Theme.Ok, ContentWidth);
            hint.Visible = false;
            Add(hint);
            var cancel = Theme.Button("Annuler", false);
            cancel.Click += delegate { cancelled = true; cancel.Enabled = false; cancel.Text = "Annulation…"; };
            Buttons.Controls.Add(cancel);
            CancelButton = cancel;

            Fit();
            started = DateTime.Now;
            timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Tick += delegate { elapsed.Text = string.Format("{0:0} s", (DateTime.Now - started).TotalSeconds); };
            timer.Start();

            bool cache = useCache;
            var thread = new Thread(() =>
            {
                AnalysisResult r;
                Action<KnownProfile> onHint = k =>
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            hint.Text = string.Format("Version probable : {0}\r\n(comme « {1} »{2}). Vérification en cours…",
                                k.Profile, k.FileName, k.Date == DateTime.MinValue ? "" : ", analysé le " + k.Date.ToString("dd/MM/yyyy"));
                            hint.Visible = true;
                            Fit();
                        }));
                    }
                    catch { }
                };
                try { r = Analyzer.Analyze(projectPath, cache, () => cancelled, onHint); }
                catch (Exception ex) { r = new AnalysisResult { ProjectPath = projectPath, Error = ex.Message, Installations = new List<Installation>() }; }
                try { BeginInvoke(new Action(() => ShowResult(r))); } catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        void ShowResult(AnalysisResult r)
        {
            result = r;
            timer.Stop();
            if (r.Cancelled) { Close(); return; }
            if (openDirectly && r.Match != null && !r.OriginalChanged)
            {
                r.Match.OpenProject(r.ProjectPath);
                Close();
                return;
            }

            ClearAll();
            Add(Theme.Text(Path.GetFileName(r.ProjectPath), Theme.Small, Theme.Muted, ContentWidth));
            Add(Theme.Text(r.Profile ?? "Version non détectée", Theme.Title, r.Profile == null ? Theme.Bad : ForeColor, ContentWidth));

            if (r.Profile != null)
            {
                if (r.Match != null)
                {
                    Add(Theme.Text("✔  À ouvrir avec : " + r.Match.DisplayName, Theme.Base, Theme.Ok, ContentWidth));
                    if (r.Match.Info.Patch < r.Info.Patch)
                        Add(Theme.Text("Patch installé inférieur à celui du projet : CODESYS peut afficher un avertissement.", Theme.Small, Theme.Warn, ContentWidth));
                }
                else if (r.Info == null)
                    Add(Theme.Text("Profil non standard : choisissez l'installation à la main.", Theme.Base, Theme.Warn, ContentWidth));
                else
                {
                    Add(Theme.Text(string.Format("⚠  Aucune installation du SP{0} sur ce poste.", r.Info.SP), Theme.Base, Theme.Warn, ContentWidth));
                    Add(Theme.Text(string.Format(
                        "Pour l'ouvrir sans le modifier, installez CODESYS V{0}.{1} SP{2}{3} avec le CODESYS Installer, puis relancez l'analyse.",
                        r.Info.Major, r.Info.Minor, r.Info.SP, r.Info.Patch > 0 ? " Patch " + r.Info.Patch + " (ou un patch plus récent)" : ""),
                        Theme.Small, Theme.Muted, ContentWidth));
                    if (r.Newer != null)
                        Add(Theme.Text("Sinon, version plus récente disponible : " + r.Newer.DisplayName +
                            ". L'ouvrir avec elle proposera de mettre le projet à niveau, ce qui le rendra illisible pour les versions plus anciennes.",
                            Theme.Small, Theme.Muted, ContentWidth));
                    else
                        Add(Theme.Text("Ce projet a été enregistré avec une version plus récente que toutes celles installées sur ce poste.",
                            Theme.Small, Theme.Muted, ContentWidth));
                }
                string detail;
                if (r.Source == "cache") detail = string.Format("Résultat mémorisé (analyse du {0}).", r.CacheDate);
                else if (r.Source == "partage") detail = string.Format("Résultat de la mémoire partagée (analysé par {0}{1}).",
                    r.SharedBy, string.IsNullOrEmpty(r.CacheDate) ? "" : " le " + r.CacheDate);
                else
                {
                    detail = string.Format("Analysé en {0:0} s avec {1}.", r.Duration.TotalSeconds, r.Engine == null ? "CODESYS" : r.Engine.DisplayName);
                    if (r.Hint != null && !string.Equals(r.Hint.Profile, r.Profile, StringComparison.OrdinalIgnoreCase))
                        detail += string.Format(" Attention : « {0} » était en {1}, le projet a changé de version.", r.Hint.FileName, r.Hint.Profile);
                }
                Add(Theme.Text(detail, Theme.Small, Theme.Muted, ContentWidth));
            }
            else
            {
                Add(Theme.Text(r.Error ?? "Erreur inconnue.", Theme.Base, Theme.Muted, ContentWidth));
            }

            if (r.OriginalChanged)
                Add(Theme.Text("Le fichier a changé pendant l'analyse (modifié par un autre programme ou par une synchronisation cloud ?). Vérifiez-le avant de vous en servir.",
                    Theme.Base, Theme.Bad, ContentWidth));

            // Boutons (de droite à gauche)
            var close = Theme.Button("Fermer", r.Match == null);
            close.Click += delegate { Close(); };
            CancelButton = close;

            if (r.Match != null)
            {
                var open = Theme.Button("Ouvrir avec " + r.Match.Info.ShortName, true);
                open.Click += delegate { r.Match.OpenProject(r.ProjectPath); Close(); };
                Buttons.Controls.Add(open);
                AcceptButton = open;
            }
            Buttons.Controls.Add(close);
            if (r.Match == null && r.Newer != null)
            {
                var upgrade = Theme.Button("Ouvrir avec " + r.Newer.Info.ShortName + "…", false);
                upgrade.Click += delegate
                {
                    if (MessageBox.Show(this, "Ouvrir avec " + r.Newer.DisplayName + " ?\r\n\r\nCODESYS proposera de mettre le projet à niveau. Si vous acceptez et enregistrez, le projet ne pourra plus être ouvert avec SP" + r.Info.SP + ".",
                        Setup.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    { r.Newer.OpenProject(r.ProjectPath); Close(); }
                };
                Buttons.Controls.Add(upgrade);
            }
            if (r.Profile != null)
            {
                var copy = Theme.Button("Copier", false);
                copy.Click += delegate { try { Clipboard.SetText(r.Profile); copy.Text = "Copié ✔"; } catch { } };
                Buttons.Controls.Add(copy);
            }
            if (r.Profile == null || r.Source == "cache")
            {
                var retry = Theme.Button(r.Profile == null ? "Réessayer" : "Réanalyser", false);
                retry.Click += delegate { useCache = false; StartAnalysis(); };
                Buttons.Controls.Add(retry);
            }
            if (r.Profile == null && File.Exists(Log.FilePath))
            {
                var log = Theme.Button("Journal", false);
                log.Click += delegate { try { Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); } catch { } };
                Buttons.Controls.Add(log);
            }
            Fit();
        }
    }

    /// <summary>Écran d'accueil (double-clic sur l'exe) : installer, analyser, désinstaller.</summary>
    sealed class HomeForm : DialogBase
    {
        public HomeForm()
        {
            Text = Setup.AppName;
            Build();
        }

        void Build()
        {
            ClearAll();
            Add(Theme.Text(Setup.AppName, Theme.Title, ForeColor, ContentWidth));
            Add(Theme.Text("Indique avec quelle version de CODESYS un fichier .project a été enregistré, et l'ouvre avec la bonne installation.",
                Theme.Base, Theme.Muted, ContentWidth));

            bool installed = Setup.IsInstalled;
            bool partial = Setup.IsPartiallyInstalled;
            string status;
            Color color;
            if (partial) { status = "Installation incomplète : les entrées du clic droit sont absentes. Cliquez sur « Réparer »."; color = Theme.Bad; }
            else if (!installed) { status = "Non installé."; color = Theme.Warn; }
            else if (!Setup.RunningFromInstallDir && Setup.InstalledVersion != Setup.CurrentVersion)
            { status = string.Format("Version {0} installée — celle-ci est la {1}.", Setup.InstalledVersion, Setup.CurrentVersion); color = Theme.Warn; }
            else { status = "✔  Installé. Clic droit sur un fichier .project → « Ouvrir avec » → « Identifier la version CODESYS »."; color = Theme.Ok; }
            Add(Theme.Text(status, Theme.Base, color, ContentWidth));

            List<Installation> all = Catalog.Discover();
            Add(Theme.Text("Installations CODESYS détectées", Theme.Heading, ForeColor, ContentWidth));
            if (all.Count == 0)
                Add(Theme.Text("Aucune. L'outil a besoin de CODESYS V3.5 SP16 ou plus récent.", Theme.Base, Theme.Bad, ContentWidth));
            else
            {
                Add(Theme.Text(string.Join(Environment.NewLine, all.Select(i => "•  " + i.DisplayName)), Theme.Base, ForeColor, ContentWidth));
                Installation engine = Catalog.ProbeEngines(all).First();
                if (engine.Info.SP < Catalog.MinimumProbeSP)
                    Add(Theme.Text("Aucune version SP16 ou plus récente : la détection ne fonctionnera pas.", Theme.Small, Theme.Bad, ContentWidth));
                else
                    Add(Theme.Text("Moteur d'analyse : " + engine.DisplayName, Theme.Small, Theme.Muted, ContentWidth));
            }

            // Mémoire partagée
            Add(Theme.Text("Mémoire partagée", Theme.Heading, ForeColor, ContentWidth));
            string folder = SharedMemory.Folder;
            if (folder == null)
                Add(Theme.Text("Désactivée : les résultats restent sur ce poste. Choisissez un dossier commun (SharePoint synchronisé, partage réseau) pour que toute l'équipe en profite.",
                    Theme.Small, Theme.Muted, ContentWidth));
            else if (!SharedMemory.Available)
                Add(Theme.Text("Dossier introuvable : " + folder, Theme.Small, Theme.Bad, ContentWidth));
            else
                Add(Theme.Text(string.Format("{0}\r\n{1} résultat(s) connu(s) de l'équipe.", folder, SharedMemory.ReadAll().Select(k => k.Hash).Distinct().Count()),
                    Theme.Small, Theme.Muted, ContentWidth));
            var sharedButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
            var choose = Theme.Button(folder == null ? "Choisir un dossier…" : "Changer…", false);
            choose.Margin = new Padding(0, 0, 8, 0);
            choose.Click += delegate { ChooseSharedFolder(); };
            sharedButtons.Controls.Add(choose);
            if (folder != null)
            {
                var disable = Theme.Button("Désactiver", false);
                disable.Margin = new Padding(0);
                disable.Click += delegate { SharedMemory.Folder = null; Build(); };
                sharedButtons.Controls.Add(disable);
            }
            Add(sharedButtons);

            var close = Theme.Button("Fermer", false);
            close.Click += delegate { Close(); };
            CancelButton = close;

            if (!installed || !Setup.RunningFromInstallDir)
            {
                var install = Theme.Button(partial ? "Réparer" : (installed ? "Mettre à jour" : "Installer"), true);
                install.Click += delegate { DoInstall(); };
                Buttons.Controls.Add(install);
                AcceptButton = install;
            }
            Buttons.Controls.Add(close);

            var analyze = Theme.Button("Analyser un projet…", installed && Setup.RunningFromInstallDir);
            analyze.Click += delegate { PickAndAnalyze(); };
            Buttons.Controls.Add(analyze);

            if (installed || partial)
            {
                var uninstall = Theme.Button("Désinstaller", false);
                uninstall.Click += delegate { DoUninstall(); };
                Buttons.Controls.Add(uninstall);
            }
            Fit();
        }

        void DoInstall()
        {
            try
            {
                Setup.Install();
                MessageBox.Show(this,
                    "Installation terminée.\r\n\r\nDans l'Explorateur, clic droit sur un fichier .project :\r\n" +
                    "• Ouvrir avec → « Identifier la version CODESYS »\r\n\r\n" +
                    "Et dans « Afficher d'autres options » (ou Maj + clic droit) :\r\n" +
                    "• « Identifier la version CODESYS »\r\n• « Ouvrir avec la bonne version CODESYS »\r\n\r\n" +
                    "L'outil est aussi dans le menu Démarrer.",
                    Setup.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (!Setup.RunningFromInstallDir) { Close(); return; }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Installation impossible : " + ex.Message + "\r\n\r\nFermez les autres fenêtres de l'outil et réessayez.",
                    Setup.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            Build();
        }

        void DoUninstall()
        {
            if (MessageBox.Show(this, "Désinstaller " + Setup.AppName + " ?\r\n\r\nLes entrées du clic droit, le cache et le journal seront supprimés.",
                Setup.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                Setup.Uninstall();
                MessageBox.Show(this, "Désinstallation terminée.", Setup.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Désinstallation incomplète : " + ex.Message, Setup.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Build();
            }
        }

        void ChooseSharedFolder()
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = "Dossier commun à l'équipe (SharePoint synchronisé, partage réseau…). Chaque poste y écrit son propre fichier.",
                SelectedPath = SharedMemory.Folder ?? ""
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                SharedMemory.Folder = dialog.SelectedPath;
                // Partage tout de suite les résultats déjà connus sur ce poste.
                foreach (KnownProfile k in Cache.ReadAll()) SharedMemory.Add(k.Hash, k.Profile, k.FileName);
                Build();
            }
        }

        void PickAndAnalyze()
        {
            using (var dialog = new OpenFileDialog { Filter = "Projets CODESYS (*.project;*.projectarchive)|*.project;*.projectarchive|Tous les fichiers (*.*)|*.*", Title = "Choisir un projet CODESYS" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                using (var form = new AnalysisForm(dialog.FileName, false)) form.ShowDialog(this);
            }
        }
    }
}

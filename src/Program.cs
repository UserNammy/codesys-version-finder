using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("CODESYS Version Finder")]
[assembly: AssemblyProduct("CODESYS Version Finder")]
[assembly: AssemblyDescription("Identifie le profil CODESYS d'un fichier .project et l'ouvre avec la bonne installation.")]
[assembly: AssemblyCompany("CODESYS Version Finder contributors")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

namespace CodesysVersionFinder
{
    /// <summary>
    /// Ligne de commande :
    ///   (aucun argument)              écran d'accueil : installer / analyser / désinstaller
    ///   fichier.project               analyse (glisser-déposer sur l'exe)
    ///   /analyze fichier.project      analyse (clic droit)
    ///   /open fichier.project         analyse puis ouverture directe avec la bonne installation
    ///   /install [/quiet]             installation pour l'utilisateur courant
    ///   /uninstall [/quiet]           désinstallation
    ///   /report fichier.project sortie.txt [/nocache]   résultat texte (scripts, tests)
    /// </summary>
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool quiet = args.Any(a => a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));
            string command = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            try
            {
                switch (command)
                {
                    case "":
                        Application.Run(new HomeForm());
                        return 0;
                    case "/analyze":
                    case "/open":
                        if (args.Length < 2 || !File.Exists(args[1])) return Fail("Fichier introuvable.", quiet);
                        Application.Run(new AnalysisForm(args[1], command == "/open"));
                        return 0;
                    case "/install":
                        Setup.Install();
                        // /install /shared "\\serveur\partage\CodesysVersions" : mémoire partagée de l'équipe
                        int s = Array.FindIndex(args, a => a.Equals("/shared", StringComparison.OrdinalIgnoreCase));
                        if (s >= 0 && s + 1 < args.Length) SharedMemory.Folder = args[s + 1];
                        if (!quiet) MessageBox.Show("Installation terminée.", Setup.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 0;
                    case "/uninstall":
                        if (!quiet && MessageBox.Show("Désinstaller " + Setup.AppName + " ?", Setup.AppName,
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return 0;
                        Setup.Uninstall();
                        if (!quiet) MessageBox.Show("Désinstallation terminée.", Setup.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return 0;
                    case "/report":
                        return Report(args);
                    default:
                        if (File.Exists(args[0]))
                        {
                            Application.Run(new AnalysisForm(args[0], false));
                            return 0;
                        }
                        return Fail("Argument inconnu : " + args[0], quiet);
                }
            }
            catch (Exception ex)
            {
                Log.Write("ERREUR " + string.Join(" ", args) + " | " + ex);
                return Fail(ex.Message, quiet);
            }
        }

        static int Fail(string message, bool quiet)
        {
            if (!quiet) MessageBox.Show(message, Setup.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        /// <summary>Codes de sortie : 0 profil trouvé, 2 non trouvé, 3 original modifié.</summary>
        static int Report(string[] args)
        {
            if (args.Length < 3) return 1;
            bool noCache = args.Any(a => a.Equals("/nocache", StringComparison.OrdinalIgnoreCase));
            AnalysisResult r = Analyzer.Analyze(args[1], !noCache, () => false, null);
            var sb = new StringBuilder();
            sb.AppendLine("project=" + r.ProjectPath);
            sb.AppendLine("profile=" + r.Profile);
            sb.AppendLine("source=" + r.Source);
            sb.AppendLine("sharedBy=" + r.SharedBy);
            sb.AppendLine("hint=" + (r.Hint == null ? "" : r.Hint.Profile + " (" + r.Hint.FileName + ")"));
            sb.AppendLine("engine=" + (r.Engine == null ? "" : r.Engine.DisplayName));
            sb.AppendLine("match=" + (r.Match == null ? "" : r.Match.DisplayName));
            sb.AppendLine("matchExe=" + (r.Match == null ? "" : r.Match.ExecutablePath));
            sb.AppendLine("newer=" + (r.Newer == null ? "" : r.Newer.DisplayName));
            sb.AppendLine("originalChanged=" + r.OriginalChanged);
            sb.AppendLine("seconds=" + r.Duration.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("error=" + (r.Error ?? "").Replace("\r", " ").Replace("\n", " "));
            File.WriteAllText(args[2], sb.ToString(), new UTF8Encoding(false));
            if (r.OriginalChanged) return 3;
            return r.Profile == null ? 2 : 0;
        }
    }
}

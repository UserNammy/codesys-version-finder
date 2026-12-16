using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodesysVersionFinder
{
    /// <summary>« CODESYS V3.5 SP16 Patch 4 » découpé en nombres comparables.</summary>
    public sealed class ProfileInfo : IComparable<ProfileInfo>
    {
        static readonly Regex Pattern = new Regex(
            @"V?\s*(\d+)\.(\d+)(?:\.(\d+))?(?:\s*SP\s*(\d+))?(?:\s*Patch\s*(\d+))?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public string Name { get; private set; }
        public int Major { get; private set; }
        public int Minor { get; private set; }
        public int SP { get; private set; }
        public int Patch { get; private set; }

        public static ProfileInfo Parse(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            Match m = Pattern.Match(name);
            if (!m.Success) return null;
            int sp = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : (m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
            int patch = m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : 0;
            return new ProfileInfo
            {
                Name = name.Trim(),
                Major = int.Parse(m.Groups[1].Value),
                Minor = int.Parse(m.Groups[2].Value),
                SP = sp,
                Patch = patch
            };
        }

        public bool SameServicePack(ProfileInfo other)
        {
            return other != null && Major == other.Major && Minor == other.Minor && SP == other.SP;
        }

        public int CompareTo(ProfileInfo other)
        {
            if (other == null) return 1;
            int c = Major.CompareTo(other.Major); if (c != 0) return c;
            c = Minor.CompareTo(other.Minor); if (c != 0) return c;
            c = SP.CompareTo(other.SP); if (c != 0) return c;
            return Patch.CompareTo(other.Patch);
        }

        /// <summary>Forme courte pour les boutons : « SP16 Patch 5 ».</summary>
        public string ShortName
        {
            get { return Patch > 0 ? string.Format("SP{0} Patch {1}", SP, Patch) : string.Format("SP{0}", SP); }
        }
    }

    /// <summary>Une installation CODESYS = un exécutable + un profil.</summary>
    public sealed class Installation
    {
        public string Profile { get; set; }
        public string ExecutablePath { get; set; }
        public string AdditionalFolder { get; set; }
        public bool Is64Bit { get; set; }
        public ProfileInfo Info { get; set; }

        public string DisplayName
        {
            get { return Is64Bit ? Profile : Profile + " (32 bits)"; }
        }

        public string ProfileArguments()
        {
            string args = string.Format("--profile=\"{0}\"", Profile);
            if (!string.IsNullOrEmpty(AdditionalFolder)) args += string.Format(" --additionalfolder=\"{0}\"", AdditionalFolder);
            return args;
        }

        public void OpenProject(string projectPath)
        {
            // Un chemin seul en argument est ignoré quand --profile est présent :
            // CODESYS attend --project="…" (vérifié avec SP16 Patch 5).
            var psi = new ProcessStartInfo(ExecutablePath, ProfileArguments() + string.Format(" --project=\"{0}\"", projectPath));
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(ExecutablePath);
            Process.Start(psi);
        }
    }

    public static class Catalog
    {
        /// <summary>Plus ancien moteur capable de lire le profil (testé : SP16, SP19).</summary>
        public const int MinimumProbeSP = 16;

        public static List<Installation> Discover()
        {
            var result = new List<Installation>();
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                @"C:\Program Files",
                @"C:\Program Files (x86)"
            }.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots)
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(root, "*CODESYS*"); }
                catch { continue; }
                foreach (string dir in dirs)
                {
                    string codesysDir = Path.Combine(dir, "CODESYS");
                    string exe = Path.Combine(codesysDir, @"Common\CODESYS.exe");
                    if (!File.Exists(exe) || !seen.Add(exe)) continue;

                    string additional = Path.Combine(codesysDir, @"AdditionalFolders\Default");
                    if (!Directory.Exists(additional)) additional = null;
                    bool is64 = dir.IndexOf("(x86)", StringComparison.OrdinalIgnoreCase) < 0;

                    string profilesDir = Path.Combine(codesysDir, "Profiles");
                    if (!Directory.Exists(profilesDir)) continue;
                    foreach (string file in Directory.GetFiles(profilesDir))
                    {
                        string name = Path.GetFileName(file);
                        Match m = Regex.Match(name, @"^(.*)\.profile(\.xml)?$", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        ProfileInfo info = ProfileInfo.Parse(m.Groups[1].Value);
                        if (info == null) continue;
                        result.Add(new Installation
                        {
                            Profile = m.Groups[1].Value,
                            ExecutablePath = exe,
                            AdditionalFolder = additional,
                            Is64Bit = is64,
                            Info = info
                        });
                    }
                }
            }
            return result.OrderBy(i => i.Info).ThenBy(i => i.Is64Bit ? 0 : 1).ToList();
        }

        /// <summary>Moteurs d'inspection, du meilleur au moins bon.</summary>
        public static List<Installation> ProbeEngines(List<Installation> all)
        {
            return all
                .OrderByDescending(i => i.Info.SP >= MinimumProbeSP ? 1 : 0)
                .ThenByDescending(i => i.Is64Bit ? 1 : 0)
                .ThenByDescending(i => i.Info)
                .ToList();
        }

        /// <summary>Même Service Pack obligatoire : patch exact, puis supérieur le plus proche, puis inférieur.</summary>
        public static Installation FindMatch(ProfileInfo project, List<Installation> all)
        {
            if (project == null) return null;
            return all.Where(i => i.Info.SameServicePack(project))
                .OrderBy(i => i.Info.Patch == project.Patch ? 0 : (i.Info.Patch > project.Patch ? 1 : 2))
                .ThenBy(i => Math.Abs(i.Info.Patch - project.Patch))
                .ThenBy(i => i.Is64Bit ? 0 : 1)
                .FirstOrDefault();
        }

        /// <summary>Installation plus récente la plus proche (ouvrir avec elle = mise à niveau du projet).</summary>
        public static Installation FindNewer(ProfileInfo project, List<Installation> all)
        {
            if (project == null) return null;
            return all.Where(i => i.Info.CompareTo(project) > 0)
                .OrderBy(i => i.Info).ThenBy(i => i.Is64Bit ? 0 : 1)
                .FirstOrDefault();
        }
    }

    public sealed class AnalysisResult
    {
        public string ProjectPath;
        public string Profile;
        public ProfileInfo Info;
        public string Source;          // "moteur", "cache" ou "partage"
        public string CacheDate;
        public string SharedBy;        // utilisateur qui a analysé le fichier (mémoire partagée)
        public KnownProfile Hint;      // version probable d'après une autre version du même projet
        public Installation Engine;
        public Installation Match;
        public Installation Newer;
        public string Error;
        public bool Cancelled;
        public bool OriginalChanged;
        public TimeSpan Duration;
        public List<Installation> Installations;
    }

    public static class Analyzer
    {
        public const int TimeoutSeconds = 180;

        public static AnalysisResult Analyze(string projectPath, bool useCache, Func<bool> isCancelled, Action<KnownProfile> onHint)
        {
            var watch = Stopwatch.StartNew();
            var r = new AnalysisResult { ProjectPath = Path.GetFullPath(projectPath) };
            r.Installations = Catalog.Discover();
            string hashBefore = Util.Sha256(r.ProjectPath);
            string fileName = Path.GetFileName(r.ProjectPath);
            List<KnownProfile> shared = SharedMemory.ReadAll();

            if (useCache)
            {
                string date;
                string cached = Cache.Get(hashBefore, out date);
                if (cached != null)
                {
                    r.Profile = cached; r.Source = "cache"; r.CacheDate = date;
                    // Partage les résultats déjà connus localement.
                    if (!shared.Any(k => k.Hash.Equals(hashBefore, StringComparison.OrdinalIgnoreCase)))
                        SharedMemory.Add(hashBefore, cached, fileName);
                }
                else
                {
                    KnownProfile known = shared.Where(k => k.Hash.Equals(hashBefore, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(k => k.Date).FirstOrDefault();
                    if (known != null)
                    {
                        r.Profile = known.Profile; r.Source = "partage"; r.SharedBy = known.User;
                        r.CacheDate = known.Date == DateTime.MinValue ? "" : known.Date.ToString("dd/MM/yyyy");
                        Cache.Put(hashBefore, known.Profile, fileName);
                    }
                }
            }

            if (r.Profile == null)
            {
                // Version probable, affichée pendant la vérification : la plus récente
                // analyse d'une autre version du même projet (même nom à l'indice près).
                string family = Families.Key(fileName);
                r.Hint = Cache.ReadAll().Concat(shared)
                    .Where(k => k.Family == family && !k.Hash.Equals(hashBefore, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(k => k.Date).FirstOrDefault();
                if (r.Hint != null && onHint != null) onHint(r.Hint);

                List<Installation> engines = Catalog.ProbeEngines(r.Installations);
                if (engines.Count == 0)
                    r.Error = "Aucune installation CODESYS V3 trouvée sur ce poste.";

                // On essaie le meilleur moteur ; on ne passe au suivant que si
                // l'API interne n'est pas disponible dans cette version.
                foreach (Installation engine in engines.Take(3))
                {
                    r.Engine = engine;
                    bool apiProblem;
                    string error;
                    string profile = Probe.Run(r.ProjectPath, engine, isCancelled, out error, out apiProblem);
                    if (profile != null) { r.Profile = profile; r.Error = null; r.Source = "moteur"; break; }
                    r.Error = error;
                    if (isCancelled()) { r.Cancelled = true; break; }
                    if (!apiProblem) break;
                }
                if (r.Profile != null)
                {
                    Cache.Put(hashBefore, r.Profile, fileName);
                    SharedMemory.Add(hashBefore, r.Profile, fileName);
                }
                else if (r.Engine != null && r.Engine.Info.SP < Catalog.MinimumProbeSP && !r.Cancelled)
                    r.Error = string.Format("Le moteur disponible ({0}) est trop ancien pour lire le profil. Installez CODESYS V3.5 SP{1} ou plus récent.\r\n\r\nDétail : {2}",
                        r.Engine.DisplayName, Catalog.MinimumProbeSP, r.Error);
            }

            // Garde-fou : l'original ne doit jamais changer.
            r.OriginalChanged = !string.Equals(hashBefore, Util.Sha256(r.ProjectPath), StringComparison.OrdinalIgnoreCase);

            r.Info = ProfileInfo.Parse(r.Profile);
            r.Match = Catalog.FindMatch(r.Info, r.Installations);
            if (r.Match == null) r.Newer = Catalog.FindNewer(r.Info, r.Installations);
            r.Duration = watch.Elapsed;

            Log.Write(string.Format("{0} | {1} o | {2} | profil={3} | source={4} | moteur={5} | {6:0.0} s | modifié={7} | erreur={8}",
                Path.GetFileName(r.ProjectPath), new FileInfo(r.ProjectPath).Length, hashBefore.Substring(0, 12),
                r.Profile, r.Source, r.Engine == null ? "" : r.Engine.DisplayName, r.Duration.TotalSeconds,
                r.OriginalChanged, r.Error));
            return r;
        }
    }

    /// <summary>Lancement de CODESYS sans interface sur une COPIE du projet.</summary>
    public static class Probe
    {
        public static string Run(string projectPath, Installation engine, Func<bool> isCancelled, out string error, out bool apiProblem)
        {
            error = null;
            apiProblem = false;
            Util.CleanStaleRunFolders();
            string runDir = Path.Combine(Util.RunRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(runDir);
            try
            {
                string copy = Path.Combine(runDir, "project.project");
                if (Util.IsArchive(projectPath))
                {
                    // .projectarchive = ZIP : le projet est l'entrée *.project à la racine.
                    if (!Util.ExtractProjectFromArchive(projectPath, copy))
                    {
                        error = "Cette archive ne contient pas de fichier .project.";
                        return null;
                    }
                }
                else File.Copy(projectPath, copy);
                string probePath = Path.Combine(runDir, "probe.py");
                File.WriteAllText(probePath, Util.ReadResource("Probe.py"), new UTF8Encoding(false));

                string args = string.Format("{0} --runscript=\"{1}\" --scriptargs=\"{2}\" --noUI",
                    engine.ProfileArguments(), probePath, runDir);
                // CODESYS.exe est une application graphique qui crée elle-même sa
                // console en --noUI : seul l'état « caché » transmis au démarrage
                // (ShellExecute + Hidden) la masque. CreateNoWindow n'a pas d'effet.
                var psi = new ProcessStartInfo(engine.ExecutablePath, args)
                {
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetDirectoryName(engine.ExecutablePath)
                };

                using (Process process = Process.Start(psi))
                {
                    var watch = Stopwatch.StartNew();
                    while (!process.WaitForExit(200))
                    {
                        // Filet de sécurité : si une console devient visible, on la recache
                        // (la fermer par réflexe arrêterait l'analyse).
                        Util.HideConsoleWindows(process.Id);
                        if (isCancelled()) { error = "Analyse annulée."; Util.KillTree(process); return null; }
                        if (watch.Elapsed.TotalSeconds > Analyzer.TimeoutSeconds)
                        {
                            error = string.Format("Délai dépassé ({0} s) : CODESYS ne s'est pas terminé.", Analyzer.TimeoutSeconds);
                            Util.KillTree(process);
                            return null;
                        }
                    }

                    string resultPath = Path.Combine(runDir, "result.txt");
                    if (!File.Exists(resultPath))
                    {
                        error = string.Format("CODESYS s'est terminé sans résultat (code {0}).", process.ExitCode);
                        apiProblem = true;
                        return null;
                    }
                    var values = new Dictionary<string, string>();
                    foreach (string line in File.ReadAllLines(resultPath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) values[line.Substring(0, eq)] = line.Substring(eq + 1);
                    }
                    string success, profile, err;
                    values.TryGetValue("success", out success);
                    values.TryGetValue("profile", out profile);
                    values.TryGetValue("error", out err);
                    if (success == "1" && !string.IsNullOrWhiteSpace(profile)) return profile.Trim();
                    error = string.IsNullOrWhiteSpace(err) ? "Erreur CODESYS inconnue." : err;
                    apiProblem = error.StartsWith("API:", StringComparison.Ordinal);
                    if (!apiProblem && error.IndexOf("Cryptographic", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Log.Write("Détail CODESYS : " + error);
                        error = "CODESYS n'a pas pu lire ce fichier : il est probablement endommagé, incomplet, ou ce n'est pas un projet CODESYS V3.";
                    }
                    return null;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            finally
            {
                Util.DeleteRunFolder(runDir);
            }
        }
    }

    public static class Util
    {
        public static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodesysVersionFinder"); }
        }

        public static string RunRoot
        {
            get
            {
                string root = Path.Combine(Path.GetTempPath(), "CodesysVersionFinder");
                Directory.CreateDirectory(root);
                return ShortPath(root);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetShortPathName(string longPath, StringBuilder shortPath, int bufferSize);

        /// <summary>Chemin court 8.3 si le chemin contient des espaces (passage d'arguments à CODESYS).</summary>
        static string ShortPath(string path)
        {
            if (path.IndexOf(' ') < 0) return path;
            var sb = new StringBuilder(1024);
            int n = GetShortPathName(path, sb, sb.Capacity);
            return n > 0 && n < sb.Capacity ? sb.ToString() : path;
        }

        static bool IsUnderRunRoot(string path)
        {
            string full = Path.GetFullPath(path).TrimEnd('\\');
            string root = Path.GetFullPath(RunRoot).TrimEnd('\\') + "\\";
            string rootLong = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "CodesysVersionFinder")).TrimEnd('\\') + "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(rootLong, StringComparison.OrdinalIgnoreCase);
        }

        public static void DeleteRunFolder(string path)
        {
            if (!IsUnderRunRoot(path)) return;
            for (int i = 0; i < 10 && Directory.Exists(path); i++)
            {
                try { Directory.Delete(path, true); }
                catch { Thread.Sleep(500); }
            }
        }

        public static void CleanStaleRunFolders()
        {
            try
            {
                foreach (string dir in Directory.GetDirectories(RunRoot))
                    if (Directory.GetLastWriteTime(dir) < DateTime.Now.AddHours(-6)) DeleteRunFolder(dir);
            }
            catch { }
        }

        public static void KillTree(Process process)
        {
            try
            {
                var psi = new ProcessStartInfo("taskkill.exe", string.Format("/PID {0} /T /F", process.Id))
                { UseShellExecute = false, CreateNoWindow = true };
                using (Process kill = Process.Start(psi)) kill.WaitForExit(10000);
            }
            catch { }
            try { if (!process.HasExited) process.Kill(); } catch { }
        }

        public static bool IsArchive(string path)
        {
            return path.EndsWith(".projectarchive", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ExtractProjectFromArchive(string archivePath, string destination)
        {
            using (var stream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read))
            {
                System.IO.Compression.ZipArchiveEntry entry = zip.Entries.FirstOrDefault(e =>
                    e.FullName.IndexOf('\\') < 0 && e.FullName.IndexOf('/') < 0 &&
                    e.FullName.EndsWith(".project", StringComparison.OrdinalIgnoreCase));
                if (entry == null) return false;
                using (Stream input = entry.Open())
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                    input.CopyTo(output);
                return true;
            }
        }

        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

        /// <summary>Cache les fenêtres console visibles appartenant au processus.</summary>
        public static void HideConsoleWindows(int processId)
        {
            try
            {
                EnumWindows((hwnd, l) =>
                {
                    uint pid;
                    GetWindowThreadProcessId(hwnd, out pid);
                    if (pid == processId && IsWindowVisible(hwnd))
                    {
                        var cls = new StringBuilder(64);
                        GetClassName(hwnd, cls, cls.Capacity);
                        if (cls.ToString() == "ConsoleWindowClass") ShowWindow(hwnd, 0); // SW_HIDE
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
        }

        public static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        public static string ReadResource(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var reader = new StreamReader(s, Encoding.UTF8))
                return reader.ReadToEnd();
        }
    }

    public static class Log
    {
        public static string FilePath { get { return Path.Combine(Util.DataDir, "journal.txt"); } }

        public static void Write(string line)
        {
            try
            {
                Directory.CreateDirectory(Util.DataDir);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 1024 * 1024)
                {
                    string old = FilePath + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(FilePath, old);
                }
                File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>Profil mémorisé par SHA-256 du fichier (TSV : hash, profil, date, nom).</summary>
    public static class Cache
    {
        static string FilePath { get { return Path.Combine(Util.DataDir, "cache.tsv"); } }

        public static string Get(string hash, out string date)
        {
            date = null;
            try
            {
                if (!File.Exists(FilePath)) return null;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length >= 3 && string.Equals(parts[0], hash, StringComparison.OrdinalIgnoreCase))
                    {
                        date = parts[2];
                        return parts[1];
                    }
                }
            }
            catch { }
            return null;
        }

        public static List<KnownProfile> ReadAll()
        {
            try
            {
                if (File.Exists(FilePath)) return SharedMemory.Parse(File.ReadAllLines(FilePath, Encoding.UTF8), "vous").ToList();
            }
            catch { }
            return new List<KnownProfile>();
        }

        public static void Put(string hash, string profile, string fileName)
        {
            try
            {
                Directory.CreateDirectory(Util.DataDir);
                string line = string.Join("\t", hash, profile, DateTime.Now.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    (fileName ?? "").Replace('\t', ' '));
                var lines = File.Exists(FilePath)
                    ? File.ReadAllLines(FilePath, Encoding.UTF8).Where(l => !l.StartsWith(hash + "\t", StringComparison.OrdinalIgnoreCase)).ToList()
                    : new List<string>();
                lines.Add(line);
                if (lines.Count > 2000) lines = lines.Skip(lines.Count - 2000).ToList();
                File.WriteAllLines(FilePath, lines, Encoding.UTF8);
            }
            catch { }
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodesysVersionFinder
{
    /// <summary>Installation par utilisateur (HKCU + %LOCALAPPDATA%), sans droits administrateur.</summary>
    public static class Setup
    {
        public const string AppName = "CODESYS Version Finder";
        const string ShellKey = @"Software\Classes\SystemFileAssociations\.project\shell\";
        static readonly string[] Extensions = { ".project", ".projectarchive" };
        static string ShellKeyFor(string ext) { return @"Software\Classes\SystemFileAssociations\" + ext + @"\shell\"; }
        const string VerbAnalyze = "CodesysVersionFinder";
        const string VerbOpen = "CodesysVersionFinderOpen";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CodesysVersionFinder";

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\CodesysVersionFinder"); }
        }

        public static string InstalledExe
        {
            get { return Path.Combine(InstallDir, "CodesysVersionFinder.exe"); }
        }

        public static string CurrentExe
        {
            get { return Path.GetFullPath(Application.ExecutablePath); }
        }

        // Menu Windows 11 : « Ouvrir avec » est le seul emplacement du menu moderne
        // accessible sans package signé. On ajoute l'outil à la liste, sans
        // changer l'application par défaut des .project.
        const string ProgId = "CodesysVersionFinder.project";
        const string ProgIdKey = @"Software\Classes\" + ProgId;
        const string ApplicationKey = @"Software\Classes\Applications\CodesysVersionFinder.exe";

        static string StartMenuShortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"); }
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        static bool KeyExists(string path)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path)) return key != null;
        }

        /// <summary>Installé ET complet (exe, entrée de désinstallation, clic droit).</summary>
        public static bool IsInstalled
        {
            get { return KeyExists(UninstallKey) && File.Exists(InstalledExe) && KeyExists(ShellKey + VerbAnalyze + @"\command"); }
        }

        /// <summary>Restes d'une installation (pour proposer « Réparer »).</summary>
        public static bool IsPartiallyInstalled
        {
            get { return !IsInstalled && (KeyExists(UninstallKey) || File.Exists(InstalledExe)); }
        }

        public static bool RunningFromInstallDir
        {
            get { return string.Equals(CurrentExe, Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        public static string InstalledVersion
        {
            get
            {
                try { return File.Exists(InstalledExe) ? FileVersionInfo.GetVersionInfo(InstalledExe).ProductVersion : null; }
                catch { return null; }
            }
        }

        public static string CurrentVersion
        {
            get { var a = (System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(Setup).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute)); return a != null ? a.InformationalVersion : Application.ProductVersion; }
        }

        public static void Install()
        {
            Directory.CreateDirectory(InstallDir);
            if (!RunningFromInstallDir) File.Copy(CurrentExe, InstalledExe, true);

            string exe = InstalledExe;
            foreach (string ext in Extensions)
            {
                RegisterVerb(ext, VerbAnalyze, "Identifier la version CODESYS", string.Format("\"{0}\" /analyze \"%1\"", exe), exe);
                RegisterVerb(ext, VerbOpen, "Ouvrir avec la bonne version CODESYS", string.Format("\"{0}\" /open \"%1\"", exe), exe);
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", CurrentVersion);
                key.SetValue("Publisher", "CODESYS Version Finder (open source)");
                key.SetValue("DisplayIcon", exe + ",0");
                key.SetValue("InstallLocation", InstallDir);
                key.SetValue("UninstallString", string.Format("\"{0}\" /uninstall", exe));
                key.SetValue("QuietUninstallString", string.Format("\"{0}\" /uninstall /quiet", exe));
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                key.SetValue("EstimatedSize", (int)Math.Max(1, new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }

            RegisterOpenWith(exe);
            CreateStartMenuShortcut(exe);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED

            // Vérification : un antivirus ou un script peut bloquer/supprimer ces clés.
            if (!IsInstalled || !KeyExists(ProgIdKey + @"\shell\open\command"))
                throw new InvalidOperationException("les entrées du clic droit n'ont pas pu être enregistrées dans le registre (antivirus ?).");
            Log.Write("Installation " + CurrentVersion + " -> " + InstallDir);
        }

        static void RegisterOpenWith(string exe)
        {
            string command = string.Format("\"{0}\" /analyze \"%1\"", exe);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(ProgIdKey))
            {
                key.SetValue("", "Projet CODESYS");
                key.SetValue("FriendlyTypeName", "Projet CODESYS");
                using (RegistryKey icon = key.CreateSubKey("DefaultIcon")) icon.SetValue("", exe + ",0");
                using (RegistryKey cmd = key.CreateSubKey(@"shell\open\command")) cmd.SetValue("", command);
            }
            foreach (string ext in Extensions)
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids"))
                    key.SetValue(ProgId, new byte[0], RegistryValueKind.None);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(ApplicationKey))
            {
                key.SetValue("FriendlyAppName", "Identifier la version CODESYS");
                using (RegistryKey icon = key.CreateSubKey("DefaultIcon")) icon.SetValue("", exe + ",0");
                using (RegistryKey types = key.CreateSubKey("SupportedTypes")) { types.SetValue(".project", ""); types.SetValue(".projectarchive", ""); }
                using (RegistryKey cmd = key.CreateSubKey(@"shell\open\command")) cmd.SetValue("", command);
            }
        }

        static void CreateStartMenuShortcut(string exe)
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                object link = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { StartMenuShortcut });
                Type linkType = link.GetType();
                linkType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { exe });
                linkType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { InstallDir });
                linkType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { exe + ",0" });
                linkType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { "Identifier la version CODESYS d'un projet" });
                linkType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, link, null);
            }
            catch (Exception ex) { Log.Write("Raccourci menu Démarrer non créé : " + ex.Message); }
        }

        static void RegisterVerb(string ext, string verb, string label, string command, string icon)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(ShellKeyFor(ext) + verb))
            {
                key.SetValue("MUIVerb", label);
                key.SetValue("Icon", icon + ",0");
                using (RegistryKey cmd = key.CreateSubKey("command"))
                    cmd.SetValue("", command);
            }
        }

        public static void Uninstall()
        {
            foreach (string ext in Extensions)
            {
                Registry.CurrentUser.DeleteSubKeyTree(ShellKeyFor(ext) + VerbAnalyze, false);
                Registry.CurrentUser.DeleteSubKeyTree(ShellKeyFor(ext) + VerbOpen, false);
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids", true))
                    if (key != null) key.DeleteValue(ProgId, false);
            }
            SharedMemory.ForgetSettings();
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(ProgIdKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(ApplicationKey, false);
            try { if (File.Exists(StartMenuShortcut)) File.Delete(StartMenuShortcut); } catch { }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            Log.Write("Désinstallation");

            // Données de l'outil (cache, journal).
            try { if (Directory.Exists(Util.DataDir)) Directory.Delete(Util.DataDir, true); } catch { }

            if (!Directory.Exists(InstallDir)) return;
            if (RunningFromInstallDir)
            {
                // L'exe ne peut pas se supprimer lui-même : suppression différée.
                var psi = new ProcessStartInfo("cmd.exe",
                    string.Format("/c ping 127.0.0.1 -n 3 > nul & rd /s /q \"{0}\"", InstallDir))
                { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                Process.Start(psi);
            }
            else
            {
                try { Directory.Delete(InstallDir, true); } catch { }
            }
        }
    }
}

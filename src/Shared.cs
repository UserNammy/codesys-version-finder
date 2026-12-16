using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CodesysVersionFinder
{
    /// <summary>Un résultat connu : profil d'un fichier identifié par son SHA-256.</summary>
    public sealed class KnownProfile
    {
        public string Hash;
        public string Profile;
        public DateTime Date;
        public string FileName;
        public string User;
        public string Family { get { return Families.Key(FileName); } }
    }

    /// <summary>
    /// Regroupe les versions successives d'un même projet par leur nom :
    /// « C25-10022-SW01AA » et « C25-10022-SW01AC » donnent la même clé.
    /// Sert uniquement à afficher une version PROBABLE avant la vérification.
    /// </summary>
    public static class Families
    {
        public static string Key(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return "";
            string n = Path.GetFileNameWithoutExtension(fileName);
            n = Regex.Replace(n, @"(?<=\d)[A-Z]{2}(?=[-_ .]|$)", "##");               // indice AA, AB, AC… collé au numéro
            n = Regex.Replace(n, @"(?i)(?<=[-_ ])[A-Z]{2}(?=[-_ .]|$)", "##");        // indice AA isolé
            n = Regex.Replace(n, @"(?i)(?<=[-_ ]|^)(v|rev|r)\.?\d+(\.\d+)*(?=[-_ .]|$)", "v#"); // V01, Rev2, r3
            return n.ToLowerInvariant().Trim();
        }
    }

    /// <summary>
    /// Mémoire partagée : un dossier commun (SharePoint synchronisé, partage réseau…)
    /// où chaque utilisateur écrit SON fichier (pas de conflit de synchronisation)
    /// et lit ceux de tous les autres.
    /// </summary>
    public static class SharedMemory
    {
        const string SettingsKey = @"Software\CodesysVersionFinder";

        public static string Folder
        {
            get
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsKey))
                {
                    string value = key == null ? null : key.GetValue("SharedFolder") as string;
                    return string.IsNullOrWhiteSpace(value) ? null : value;
                }
            }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsKey))
                {
                    if (string.IsNullOrWhiteSpace(value)) key.DeleteValue("SharedFolder", false);
                    else key.SetValue("SharedFolder", value);
                }
            }
        }

        public static void ForgetSettings()
        {
            Registry.CurrentUser.DeleteSubKeyTree(SettingsKey, false);
        }

        public static bool Available
        {
            get { string f = Folder; return f != null && Directory.Exists(f); }
        }

        static string OwnFile
        {
            get
            {
                string user = Regex.Replace(Environment.UserName ?? "utilisateur", @"[^\w.-]", "_");
                return Path.Combine(Folder, user + ".tsv");
            }
        }

        public static List<KnownProfile> ReadAll()
        {
            var result = new List<KnownProfile>();
            if (!Available) return result;
            string[] files;
            try { files = Directory.GetFiles(Folder, "*.tsv"); } catch { return result; }
            foreach (string file in files)
            {
                try { result.AddRange(Parse(File.ReadAllLines(file, Encoding.UTF8), Path.GetFileNameWithoutExtension(file))); }
                catch { }
            }
            return result;
        }

        public static void Add(string hash, string profile, string fileName)
        {
            if (!Available) return;
            try
            {
                string line = string.Join("\t", hash, profile, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    (fileName ?? "").Replace('\t', ' '));
                var lines = File.Exists(OwnFile)
                    ? File.ReadAllLines(OwnFile, Encoding.UTF8).Where(l => !l.StartsWith(hash + "\t", StringComparison.OrdinalIgnoreCase)).ToList()
                    : new List<string>();
                lines.Add(line);
                File.WriteAllLines(OwnFile, lines, Encoding.UTF8);
            }
            catch (Exception ex) { Log.Write("Mémoire partagée non mise à jour : " + ex.Message); }
        }

        /// <summary>Lignes TSV : hash, profil, date, nom de fichier.</summary>
        public static IEnumerable<KnownProfile> Parse(IEnumerable<string> lines, string user)
        {
            foreach (string line in lines)
            {
                string[] p = line.Split('\t');
                if (p.Length < 3 || p[0].Length != 64) continue;
                DateTime date;
                if (!DateTime.TryParseExact(p[2], new[] { "yyyy-MM-dd", "dd/MM/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    date = DateTime.MinValue;
                yield return new KnownProfile { Hash = p[0], Profile = p[1], Date = date, FileName = p.Length > 3 ? p[3] : "", User = user };
            }
        }
    }
}

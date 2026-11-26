# encoding: utf-8
# CODESYS Version Finder - sonde exécutée DANS CODESYS (IronPython, --runscript).
#
# Argument : dossier d'exécution temporaire préparé par CodesysVersionFinder.exe,
# qui contient project.project (COPIE du projet de l'utilisateur).
# Résultat : result.txt dans ce même dossier (lignes clé=valeur, UTF-8),
# écrit dans tous les cas, y compris en cas d'erreur.
import os, sys, System, clr

BINDING = (System.Reflection.BindingFlags.Instance
           | System.Reflection.BindingFlags.NonPublic
           | System.Reflection.BindingFlags.Public)


def clean(value):
    if value is None:
        return ""
    return unicode(System.String(value)).replace("\r", " ").replace("\n", " ")


def write_result(run_dir, success, profile, error):
    text = u"success=%s\nprofile=%s\nerror=%s\n" % ("1" if success else "0", clean(profile), clean(error))
    System.IO.File.WriteAllText(os.path.join(run_dir, "result.txt"), text, System.Text.UTF8Encoding(False))


def describe(error):
    message = clean(error)
    inner = getattr(error, "clsException", None)
    while inner is not None and inner.InnerException is not None:
        inner = inner.InnerException
        message = u"%s | %s: %s" % (message, inner.GetType().FullName, clean(inner.Message))
    return message


def loaded_assembly(name):
    for assembly in System.AppDomain.CurrentDomain.GetAssemblies():
        if assembly.GetName().Name == name:
            return assembly
    raise Exception("API: assembly CODESYS introuvable : " + name)


def find_method(type_, name, flags=None):
    methods = type_.GetMethods(flags) if flags is not None else type_.GetMethods()
    for method in methods:
        if method.Name == name:
            return method
    raise Exception("API: methode interne introuvable : %s.%s" % (type_.FullName, name))


def read_profile(project_path, working_folder):
    assembly = loaded_assembly("ObjectManager.plugin")
    manager_type = assembly.GetType("_3S.CoDeSys.ObjectManager.ObjectManager")
    environment_type = assembly.GetType("_3S.CoDeSys.ObjectManager.APEnvironment")
    reporter_type = System.Type.GetType("_3S.CoDeSys.Core.Objects.IProjectInspectionReporter, Objects")
    if reporter_type is None or manager_type is None or environment_type is None:
        raise Exception("API: interface d'inspection absente de cette version de CODESYS")
    manager = environment_type.GetProperty("ObjectMgr").GetValue(None, None)
    reporter_base = clr.GetPythonType(reporter_type)

    class Reporter(reporter_base):
        def ReportMissingTypes(self, missing_types, path, storage_profile_name):
            return True

    inspect = find_method(manager_type, "InspectAndLoadProject")
    stream = System.IO.File.Open(project_path, System.IO.FileMode.Open,
                                 System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite)
    try:
        arguments = System.Array[System.Object](
            [stream, project_path, working_folder, project_path, Reporter(), 0])
        if not inspect.Invoke(manager, arguments):
            raise Exception("InspectAndLoadProject a renvoye False.")
        handle = arguments[5]
        inspected = find_method(manager_type, "GetProject", BINDING).Invoke(
            manager, System.Array[System.Object]([handle]))
        get_profile = find_method(inspected.GetType(), "GetProfile", BINDING)
        values = System.Array[System.Object]([None for _ in get_profile.GetParameters()])
        if not get_profile.Invoke(inspected, values):
            raise Exception("GetProfile a renvoye False.")
        # Ne PAS appeler CloseProject (son nettoyage supprime le dossier de
        # travail). CODESYS se termine à la fin du script ; l'exe supprime
        # ensuite tout le dossier d'exécution.
        return values[1]
    finally:
        stream.Dispose()


def main():
    # Les arguments peuvent être découpés sur les espaces : on recolle.
    run_dir = " ".join(sys.argv[1:]).strip().strip('"')
    try:
        if not os.path.isdir(run_dir):
            raise Exception("Dossier d'execution introuvable : " + run_dir)
        working_folder = os.path.join(run_dir, "work")
        if not os.path.exists(working_folder):
            os.mkdir(working_folder)
        # Projet vide créé à la volée : initialise l'ObjectManager avec la
        # version du moteur, sans fichier bootstrap livré avec l'outil.
        bootstrap = projects.create(os.path.join(run_dir, "bootstrap.project"))
        try:
            profile = read_profile(os.path.join(run_dir, "project.project"), working_folder)
        finally:
            try:
                bootstrap.close()
            except BaseException:
                pass
        if not profile:
            raise Exception("Profil vide.")
        write_result(run_dir, True, profile, None)
    except BaseException as error:
        try:
            write_result(run_dir, False, None, describe(error))
        except BaseException:
            pass


main()

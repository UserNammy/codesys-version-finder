# CODESYS Version Finder

**Find out which CODESYS version a `.project` file was saved with, without opening it, then open it with the matching installation.**

Right-click a `.project` file → *Identify CODESYS version* → `CODESYS V3.5 SP16 Patch 4`, plus a button that opens the project with your SP16 installation.

Useful for legacy projects: no more trying three CODESYS installations one after another, and no more accidental project upgrades.

*Version française plus bas.*

---

## Features

- Reads the exact **storage profile** (version, Service Pack, Patch) stored in a CODESYS V3 `.project`. **Project archives (`.projectarchive`) are supported too.**
- **Automatically detects** the CODESYS installations on the machine (CODESYS Installer instances included).
- Picks the matching installation: **same Service Pack required**, exact patch preferred. It never upgrades a project silently: opening with a newer SP asks for confirmation first.
- **Read-only**: the selected file is never handed to CODESYS. A temporary copy is analysed, and the file's SHA-256 is checked before and after.
- Cache by file hash, so the second analysis of the same file is instant.
- **Shared team memory** (optional): point every machine to a common folder (synced SharePoint library, network share). A file analysed once by anyone is then identified instantly by everyone. For a new revision of a known project (e.g. `…-SW01AC` after `…-SW01AA`), the version of the previous revision is shown as *probable* while CODESYS checks, with a warning if it changed.
- CODESYS runs fully hidden: no console window to close by mistake.
- Explorer integration: *Open with* entry (Windows 11 menu), classic context menu entries, Start menu shortcut.
- One ~70 KB executable, .NET Framework 4.x (built into Windows 10/11). **Per-user install, no admin rights.**

User interface: French only for now.

## Requirements

- Windows 10 or 11.
- A **CODESYS V3.5 SP16 or newer** installation, used as the reading engine. Projects saved with older Service Packs (e.g. SP11) can still be identified.
- CODESYS 2.x (`.pro`) projects are not supported.

## Install

1. Download `CodesysVersionFinder.exe` from the [Releases](../../releases) page.
2. Double-click it and choose **Installer**.

Unattended deployment: `CodesysVersionFinder.exe /install /quiet`.
Uninstall: *Settings → Apps → Installed apps → CODESYS Version Finder*, or `/uninstall /quiet`.

## How it works

A CODESYS V3 `.project` is an encrypted, proprietary binary container, so the version string cannot be read with a text search. The tool:

1. copies the project to `%TEMP%\CodesysVersionFinder\<guid>\`;
2. starts the newest suitable `CODESYS.exe` with `--noUI --runscript`, running a small IronPython script (`src/Probe.py`, embedded in the exe);
3. the script calls CODESYS's internal `ObjectManager.InspectAndLoadProject` on the copy, then `Project.GetProfile`, and writes the profile name;
4. the temporary folder is deleted, and the original file's hash is checked again.

One analysis takes about 10 to 25 seconds, depending on the CODESYS version used as the engine.

> ⚠ This relies on **undocumented internal CODESYS APIs**. A future CODESYS release may break it. The error is then reported explicitly, and the tool tries another installed engine.

## Command line

| Command | Effect |
|---|---|
| *(no argument)* | Home screen: install / update / repair / analyse / uninstall |
| `file.project` | Analyse (drag and drop onto the exe) |
| `/analyze file.project` | Analyse |
| `/open file.project` | Analyse, then open directly with the matching installation |
| `/install [/quiet] [/shared "folder"]` · `/uninstall [/quiet]` | Per-user install (optionally with the shared memory folder) / uninstall |
| `/report file.project out.txt [/nocache]` | Plain-text `key=value` result. Exit codes: 0 found, 2 not found, 3 original changed |

## Build

No SDK needed: the script uses the C# compiler that ships with Windows (.NET Framework 4.x).

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Output: `dist\CodesysVersionFinder.exe`. Pushing a `v*` tag builds and publishes a GitHub release (see `.github/workflows/build.yml`).

## What the installer writes (all under the current user)

- `%LOCALAPPDATA%\Programs\CodesysVersionFinder\CodesysVersionFinder.exe`
- `HKCU\Software\Classes\SystemFileAssociations\.project\shell\CodesysVersionFinder[Open]`: classic context menu
- `HKCU\Software\Classes\CodesysVersionFinder.project`, `…\.project\OpenWithProgids`, `…\Applications\CodesysVersionFinder.exe`: *Open with* entry. The default app for `.project` is not changed.
- `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\CodesysVersionFinder`
- `HKCU\Software\CodesysVersionFinder\SharedFolder`: shared memory folder, if set. Each user writes only `<folder>\<user name>.tsv` (hash, profile, date, file name) and reads the others, so sync tools never see conflicting edits.
- Start menu shortcut. Cache and log: `%LOCALAPPDATA%\CodesysVersionFinder\`

## Known limitations

- Undocumented CODESYS APIs (see above). Tested with SP16 and SP19 as engines. SP11 lacks the required API.
- The executable is **not code-signed**: SmartScreen or your antivirus may warn on first launch.
- French-only interface.

## Disclaimer

This is an independent project, **not affiliated with, endorsed or supported by CODESYS GmbH** or the CODESYS Group. CODESYS is a trademark of its respective owner. You need your own valid CODESYS installation. The tool does not contain or redistribute any CODESYS code. Use at your own risk: see [LICENSE](LICENSE).

---

## Français

**Savoir avec quelle version de CODESYS un fichier `.project` a été enregistré, sans l'ouvrir, puis l'ouvrir avec la bonne installation.**

- Lit le **profil de stockage** exact (version, Service Pack, Patch) d'un projet CODESYS V3. Les **archives de projet (`.projectarchive`)** sont aussi prises en charge.
- Détecte les installations CODESYS du poste et choisit celle du **même Service Pack**. Il ne met jamais un projet à niveau sans confirmation.
- **Lecture seule** : le fichier n'est jamais transmis à CODESYS. L'outil analyse une copie temporaire et compare le SHA-256 de l'original avant et après.
- **Mémoire partagée** (option) : un dossier commun (SharePoint synchronisé, partage réseau). Un fichier analysé une fois par quelqu'un est reconnu instantanément par toute l'équipe ; pour une nouvelle révision (…AC après …AA), la version de la précédente s'affiche comme *probable* pendant la vérification.
- CODESYS tourne entièrement en arrière-plan : aucune console noire.
- Intégration à l'Explorateur : clic droit → **Ouvrir avec → Identifier la version CODESYS** (menu Windows 11), entrées dans « Afficher d'autres options », raccourci dans le menu Démarrer.
- Un seul exe, installation par utilisateur **sans droits administrateur**. Prérequis : CODESYS V3.5 **SP16 ou plus récent** sur le poste.

Installation : téléchargez `CodesysVersionFinder.exe` dans les [Releases](../../releases), double-cliquez dessus, puis **Installer**. Guide utilisateur : [LISEZMOI.txt](LISEZMOI.txt).

Projet indépendant, sans lien avec CODESYS GmbH. Il s'appuie sur des API internes non documentées de CODESYS, qui peuvent changer d'une version à l'autre.

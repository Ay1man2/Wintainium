<p align="center">
  <img src="assets/banner.svg" alt="Wintainium" width="820">
</p>

<p align="center">
  <a href="https://github.com/Ay1man2/Wintainium/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/Ay1man2/Wintainium?label=release&color=cba6f7&cacheSeconds=3600"></a>
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-89b4fa">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-89b4fa">
  <a href="LICENSE"><img alt="License: GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0-a6e3a1"></a>
  <img alt="Built with Claude" src="https://img.shields.io/badge/built%20with-Claude-d97757">
</p>

<p align="center">
  <img src="assets/screenshot.png" alt="The Wintainium window listing tracked emulators and tools with their tags, update status and VirusTotal scores" width="820">
</p>

> **Shared as-is.** Wintainium is a personal project I'm sharing for others to clone, fork and tinker with. I actively maintain it for my own use, without support for others: issues are open, but they're my own backlog for developing it with Claude, and I'm not taking feature requests or pull requests (suggestions for apps to add to [Get apps](#get-apps) are the exception); see [Contributing](#contributing). It downloads and runs programs, so please review the code and use it at your own discretion; see [Before you run it](#before-you-run-it).

**Wintainium** keeps the Windows apps you install by hand up to date: emulators, PC ports, mods and tools that live on release pages instead of in a store or package manager. It is inspired by [Obtainium](https://github.com/ImranR98/Obtainium) on Android, but is an independent project with no affiliation to Obtainium, EmuDeck or Microsoft.

It is one Windows program with a dark, sortable window. It reads each project's release source, compares it with the copy you have, and when something is outdated it starts the right kind of update for that app.

## Features

- **Many release sources:** GitHub (stable, pre-release or rolling tags), GitLab, Gitea/Forgejo (Codeberg and self-hosted), itch.io game pages, Dolphin's update feed, and project download servers through a URL template.
- **The right update method per app:**

  | Method | What happens |
  |---|---|
  | `emudeck` | Runs EmuDeck's own installer function for that emulator (install step only, so your settings stay) |
  | `inapp` | Starts the app (or its launcher) so its built-in updater can do the job |
  | `installer` | Downloads the new installer, opens it and waits until you finished it |
  | `zip` | Downloads the archive, backs up the app folder, then unpacks over it |
  | `replace` | For an app that is one `.exe`: backs up the old file, then puts the new one in its place |
  | `download` | Downloads the file and shows it in Explorer |
  | `page` | Opens the release page |

- **Careful downloads:** only over https, into your downloads folder, using just the plain file name from the release (so a release can't write anywhere else). Each file is checked against the SHA-256 the release publishes (`file.sha256`, `SHA256SUMS`, `checksums.txt`) or, without one, against the SHA-256 GitHub lists for the file, and a mismatch deletes the download. The downloaded file keeps Windows' "downloaded from the internet" mark.
- **Safe links:** Release page, What's new and the other links only open when they are `https://` web addresses, so a release server can't make Windows open a network path or a program.
- **Honest about antivirus:** if Windows Security removes a download, Wintainium shows the detection name and the published hash, and offers a VirusTotal lookup and Microsoft's false-positive form. It never restores files, allows threats or adds exclusions on its own.
- **VirusTotal scores:** **Check** on a row looks up the app's latest file by its SHA-256 and shows how many antivirus engines flag it, such as 0/67. It needs a free key of your own; without one it opens the report in your browser. See [VirusTotal key](#virustotal-key-optional).
- **One-click updates:** click **UPDATE** on a row, or **Update all** and deselect what you want to leave out. A progress bar shows the download, with **Cancel** until the backup starts. If an app is open, Wintainium offers to close it first and opens it again afterwards; it never forces an app to close.
- **Skip and undo:** **Skip this version** hides an update until a newer one is out. **Pause updates** keeps an app on the version you have until you resume them. **Undo last update...** goes back to the version before a zip update or a replaced `.exe` and keeps saves and settings changed since.
- **Get apps:** select apps in a searchable list of known emulators and tools and press **Install**. See [Get apps](#get-apps).
- **Add apps from a URL:** paste or drop a GitHub, GitLab, Forgejo or itch.io link and press **Install**. Name (the program's own when it has one), file and folder are filled in; **Edit** changes them or tracks a copy you already have. A setup file (`.msi`, or a setup `.exe`) is run, and the installed app is tracked. For an app that is one `.exe`, such as `app-1.2.exe`, it asks whether the file keeps its name or gets the new version's name after an update.
- **Edit window:** an app's name, folders, releases, file and update method in one place, almost all by clicking.
- **Tags:** each app shows where its updates come from (GitHub, GitLab, itch.io and so on), and you can add tags of your own. Click a tag to filter the list, or right-click it to change its color. **Tags** next to the search lists them all, and **Manage tags** there adds new ones, changes colors and deletes the ones you no longer want.
- **Clean window:** search, an "Only show updates" filter, a short toolbar, a menu on each row (right-click, or the **...** at its end) with What's new, Launch, Open folder and more, and a log that stays folded until you open it or something goes wrong. The list appears at once from the last check, then refreshes in place. The font is Montserrat, or Segoe UI if you choose it in Setup.
- **Mods and data packs too:** a release with no program inside (a widescreen patch, a texture pack) is tracked by the release you installed, and flagged when a newer one is published.
- **Easy start:** download one file, `Wintainium.exe`, and double-click it. A small window says what will be installed and where, for your user only (no admin rights), and asks which shortcuts you want. A short setup wizard then asks where new apps should go, walks you through an optional no-permission GitHub token, and finds the apps you already have.
- **Scan your PC:** **Scan** finds apps Wintainium recognizes, programs that came from GitHub, GitLab, Codeberg or itch.io, and the apps Windows lists as installed, and adds the ones you select in one go. Read-only until you click Add.
- **Light on GitHub's rate limit:** lookups are cached for an hour, and an optional token is stored encrypted with Windows DPAPI. If a site is briefly down, the last known version is shown instead of an error.

## Contents

[Features](#features) - [Before you run it](#before-you-run-it) - [Official downloads](#official-downloads) - [Code signing policy](#code-signing-policy) - [Install](#install) - [Updating and uninstalling](#updating-and-uninstalling) - [Use](#use) - [Get apps](#get-apps) - [Your app list](#your-app-list) - [GitHub token](#github-token-optional) - [VirusTotal key](#virustotal-key-optional) - [Find what you have](#find-what-you-have) - [Notes and limits](#notes-and-limits) - [Tests](#tests) - [Security](#security) - [Contributing](#contributing)

## Before you run it

Wintainium is an **unsigned program that downloads and runs other programs**. That deserves caution, so use it at your own discretion, and please read the code before you decide to use it.

What it does to keep that reasonable:

- **Open source:** all of it is the C# code in this repository ([`src/`](src/)), with no obfuscation and no telemetry. What it sends, and to whom, is in the [privacy policy](#code-signing-policy). Each release's `Wintainium.exe` is built from a tagged commit by this repository's GitHub Actions workflow, with a build attestation you can check with `gh attestation verify Wintainium.exe --repo Ay1man2/Wintainium`.
- **Integrity check on downloads:** where a release publishes a SHA-256 checksum, or GitHub lists one for the file, the download is checked against it and deleted on a mismatch. This catches corrupted or altered downloads, not a compromised release: the checksum comes from the same place as the file. A file without any checksum is downloaded anyway, and Wintainium says so. A checksum file that is there but can't be used stops the download.
- **SmartScreen for downloads:** a downloaded installer or file keeps Windows' "downloaded from the internet" mark, so Windows checks it before it runs. Programs and scripts unpacked from a zip keep that mark too.
- **Hands off your security settings:** it never restores quarantined files, allows threats, or adds Defender exclusions. When Windows Security removes something, it explains why and leaves the decision to you.
- **Nothing runs by surprise:** nothing is updated until you click Update or confirm the Update all list. An app's own installer opens only for an app you chose to update, and updating Wintainium itself closes it and opens it again. An EmuDeck update started from its own row asks first, zip installs back up the app folder first, and replacing an `.exe` backs up that file. **Cancel** stops an update until its backup starts.

A safe way to start is `Wintainium.exe --list` from a terminal, which only reads and prints the status table.

`Wintainium.exe` isn't code-signed, so the first time you open it Windows SmartScreen may say "Windows protected your PC". Click **More info** and then **Run anyway** if you're comfortable, or build it yourself from the source. Check your download first; see [Official downloads](#official-downloads).

## Official downloads

Official builds of Wintainium come only from this repository's [Releases page](https://github.com/Ay1man2/Wintainium/releases). Forks and builds shared anywhere else are unofficial: they may contain different code, and they aren't supported here. I don't review, build or vouch for them, so if you use one, you do so at your own risk and I'm not responsible for what it does. How official builds would be signed is in the [Code signing policy](#code-signing-policy).

To check that a `Wintainium.exe` or portable zip is an official build:

```powershell
Get-FileHash .\Wintainium.exe -Algorithm SHA256   # must match Wintainium.exe.sha256 from the release
gh attestation verify .\Wintainium.exe --repo Ay1man2/Wintainium --signer-workflow Ay1man2/Wintainium/.github/workflows/build.yml
```

For the portable zip, use its file name in both commands and compare with `Wintainium-<version>-portable.zip.sha256`. The second command needs the [GitHub CLI](https://cli.github.com/), signed in once with `gh auth login`.

The second check is the stronger one: it confirms the file was built by this repository's GitHub Actions release workflow, not just that it matches a checksum.

## Code signing policy

Wintainium is looking into free code signing for open source projects. **Releases aren't signed yet.** If it is accepted for signing, this will apply to signed releases:

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org). Windows will then show SignPath Foundation as the publisher.

- **What gets signed:** only `Wintainium.exe`, built from a tagged commit in this repository by its GitHub Actions release workflow. The portable zip contains the same file.
- **Committer and reviewer:** [Ay1man2](https://github.com/Ay1man2)
- **Approver:** [Ay1man2](https://github.com/Ay1man2), who approves each release by hand before it is signed

**Privacy policy:** Wintainium has no telemetry, accounts or ads, and collects nothing about you. This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. What it does send:

- **Update checks run by themselves** when the window opens, and after Setup or a change to your list. They contact the release sites of the apps in your list, unless a check from the last hour is saved. Downloads start only when you ask for them.
- Get apps and Add app contact the release sites of the apps you look up. **Scan** also asks GitHub which repository a file you downloaded from GitHub came from, and contacts the release site of a link you choose there.
- Like any website, those sites see your IP address.
- Your [GitHub token](#github-token-optional), if you add one or have set the `GITHUB_TOKEN` environment variable, goes only to GitHub's API.
- Your [VirusTotal key](#virustotal-key-optional), if you add one, goes only to VirusTotal: once to test it, and with the SHA-256 of a file when you click **Check**.

Those sites have their own privacy policies, such as [GitHub's](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) and [VirusTotal's](https://docs.virustotal.com/docs/privacy-policy).

## Install

**Requirements:** Windows 10 or 11, 64-bit. Nothing else to install: `Wintainium.exe` carries the .NET runtime it needs. No admin rights.

Each [release](https://github.com/Ay1man2/Wintainium/releases/latest) has four files under Assets: `Wintainium.exe`, the portable zip, and a `.sha256` checksum for each. Most people only need `Wintainium.exe`.

**Easiest: one file**

1. Download **[`Wintainium.exe`](https://github.com/Ay1man2/Wintainium/releases/latest/download/Wintainium.exe)** (from the [latest release](https://github.com/Ay1man2/Wintainium/releases/latest), under Assets).
2. Double-click it. If SmartScreen appears, see [Before you run it](#before-you-run-it).
3. A window shows what will be installed and where, and asks which shortcuts you want. Click **Install**: it goes to `%LOCALAPPDATA%\Programs\Wintainium` for your user only (no admin rights needed) and opens. **Cancel** installs nothing. You can delete the file you downloaded.
4. The setup wizard asks which font you like and where new apps should go, offers the optional [GitHub token](#github-token-optional), and scans for apps you already have. Pin Wintainium by right-clicking its taskbar button while it's open. Reopen the wizard any time with **More > Setup**, which can also add or remove the shortcuts.

Your app list, settings and token are saved in the install folder.

**Portable:** download **`Wintainium-<version>-portable.zip`** instead, unzip it to a folder you'll keep, and double-click `Wintainium.exe` there. The `portable.txt` beside it tells it to run from that folder and install nothing; your list and settings are saved next to it.

**From the source** (needs the [.NET 10 SDK](https://dotnet.microsoft.com/download)):

```powershell
git clone https://github.com/Ay1man2/Wintainium.git C:\code\Wintainium
cd C:\code\Wintainium
dotnet run --project src\Wintainium.App -- --setup    # the window, starting with the setup wizard
```

A build run this way always runs in place: it never installs itself.

**Coming from v0.3.0:** run the new `Wintainium.exe` (or update Wintainium from its own row). It replaces the PowerShell version in `%LOCALAPPDATA%\Programs\Wintainium`, removes the old script files, and keeps your app list, settings and token.

## Updating and uninstalling

**Updating:** click **UPDATE** on Wintainium's own row (shown in gold; **Scan** offers it if it isn't in your list). It downloads the new `Wintainium.exe`, checks it against the published SHA-256 and runs it. Windows may ask whether to run the file, because Wintainium isn't signed: click **Run**. Then Wintainium closes by itself and reopens updated, with a box that shows the old and the new version. After **Update all**, and in versions up to v0.8.0, it asks first.

You can also update by hand: download and run the new [`Wintainium.exe`](https://github.com/Ay1man2/Wintainium/releases/latest/download/Wintainium.exe). If Wintainium is open, click **Update now** and it closes by itself. The new file replaces the installed version, and the box then offers to delete the file you downloaded. Either way your app list, settings and token are kept, and an older exe never replaces a newer install.

- **UPDATE only opens the release page?** In an installed copy, that is an old setting from v0.2.0. Update by hand this time. To make the row work from then on, right-click Wintainium > **Edit...**, set **File to get** to `Wintainium.exe` with **Choose...**, select **installer** under **Update by**, and click **Save**.
- **Portable zip:** here **UPDATE** opens the release page on purpose. Download the new portable zip, close Wintainium and unpack the zip over its folder; your list, settings and token are kept. Don't run a downloaded `Wintainium.exe` instead: it would install a separate copy.
- **From the source:** `git pull` and run it again.

**Uninstalling:** Settings > Apps > Installed apps > Wintainium > Uninstall. It asks whether to delete your app list, settings and token or keep them in `%LOCALAPPDATA%\Programs\Wintainium` so a later install picks up where you left off. It never touches the apps it tracks. From a terminal, `Wintainium.exe --uninstall` does the same. For the portable zip or a clone, delete the folder.

## Use

`Wintainium.exe` (and its shortcuts) open the window. A few options are there for terminals and scripts:

```powershell
Wintainium.exe --setup            # the window, starting with the setup wizard
Wintainium.exe --list             # print the status table and exit
Wintainium.exe --data D:\WinData  # use the app list, settings and token in another folder
Wintainium.exe --install-only     # install or update the per-user copy without starting it
Wintainium.exe --uninstall        # remove the installed copy (asks first)
```

`Wintainium.exe` is a window program, so PowerShell doesn't capture what `--list` prints. To save the table to a file, use `Start-Process Wintainium.exe --list -Wait -NoNewWindow -RedirectStandardOutput list.txt`.

In the window:

- **Update one app:** click **UPDATE** on its row to use its first method, or double-click the row to choose the method. The bottom of the window shows the progress and **Cancel**.
- **Update several:** **Update all** lists every outdated app, all selected. Deselect what you want to leave out and click **Confirm**.
- **Everything else about an app:** right-click its row, or click the **...** at its end.
  - **Edit...** changes its name, program, folder, which releases and file to get, and how it updates. Nothing is written until **Save**.
  - **Skip this version** shows the app as "skipped" until a newer version is out. **Stop skipping** takes it back.
  - **Pause updates** keeps the app on the version you have and shows it as "paused". **Resume updates** takes it back.
  - **Undo last update...** puts the version before the last update back from its backup. Saves, settings and other files changed since stay as they are. It works for updates that unpacked a zip or replaced the `.exe`, not for an app's own setup.
- **Scan** finds apps you already have; see [below](#find-what-you-have).
- **Re-check all**, **Export app list**, **Import app list** and **Setup** are under **More**.
- **Log** at the bottom left shows what Wintainium did.
- **Keys:** F5 refreshes, and Delete removes the selected app from the list (asking first).

## Get apps

**Get apps** in the toolbar lists the emulators and tools Wintainium knows, with a search box. Select the ones you want and press **Install**: the latest release of each is downloaded, checked, unpacked into its own folder and added to your list. Apps you already have say so. Apps with their own setup come last, one setup at a time. A few apps have an **Open page** button instead. For apps that come as a `.7z` file, Wintainium uses EmuDeck's 7-Zip or an installed one, and installs 7-Zip first if you have neither.

**Packs** select several apps at once: Emulation, PC gaming, Content creation, Essentials and Developer. You can deselect any app, and those you already have are left out. The packs are in [`known-packs.json`](src/Wintainium.Core/Scan/known-packs.json).

This list is a first draft that will grow with future releases, so suggestions for apps to add here are welcome: use the [Recognize an app](https://github.com/Ay1man2/Wintainium/issues/new?template=3-known-app.yml) issue form.

## Your app list

Apps live in `wintainium-apps.json` next to `Wintainium.exe` (the install folder or the portable folder; `--data` points elsewhere). It is created empty on first run and is git-ignored. Add apps from the window and change them with right-click > **Edit...**, or copy entries from [`wintainium-apps.example.json`](docs/wintainium-apps.example.json). Paths can use environment variables such as `%APPDATA%`.

**On another PC:** **More > Export app list** saves the list, your tags and their colors to a file. Your GitHub token and VirusTotal key are never in it. On the other PC, **More > Import app list** (or the button in Setup) asks which apps to add, then which of the missing ones to install now. The apps already in that list stay as they are. Updates come from the pages in the file, so only import a list from someone you trust.

| Field | Meaning |
|---|---|
| `name` | Display name |
| `exe` | The installed program. Its version and date are compared with the latest release. For a mod, one of its files (used to spot a missing install) |
| `source` | `github`, `gitea` (also Forgejo/Codeberg), `gitlab`, `itch`, `dolphin` or `manual` |
| `repo` | `owner/name` for GitHub |
| `api` | Release API URL for `gitea`, `gitlab` and `dolphin` |
| `url` | Page for `itch` and `manual` |
| `prerelease` | `true` to track nightlies and betas (GitHub) |
| `tag` | A rolling tag such as `latest` or `continuous`. The newest asset date is used |
| `tags` | Your own tags for the app, such as `["Emulators", "Handheld"]` (set them in **Edit...**) |
| `paused` | `true` keeps the app on its version (**Pause updates** in the right-click menu) |
| `graceDays` | How much newer a release must be before it counts as an update (default 3; raise it for nightlies) |
| `update` | Update methods, in order of preference (see the table above) |
| `asset` | Regex that picks the right download from a release |
| `downloadUrl` | Download URL template with `{version}`, for projects that host files elsewhere |
| `emudeckFn` | EmuDeck install function, such as `PCSX2QT_install` |
| `launch` | Program or script to start for `inapp` updates, if not the exe |
| `renameFile` | For `replace`: `true` gives the program each new version's file name and changes its shortcuts to it, `false` keeps the name. Without it, the next update asks when the name has a version in it. For `download`: `false` only downloads; without it, the next update finds out or asks whether the file is a setup or the app itself |
| `hint` | Shown when using `inapp` or after a `zip` update, for example "Help > Check for Updates" |
| `installedTag` | For mods and data packs: the release tag that is installed. Status compares it with the latest tag instead of reading the exe, and `zip` updates record the new one |
| `installedRelease` | Written by Wintainium after it installs or updates an app: the release's tag and date, and the program's date. It finds a quick follow-up release of an app without a version number. Don't edit it |
| `installDir` | For mods and data packs: the folder `zip` updates unpack into, and that Launch and Open folder use |

`wintainium-settings.json`, next to it, holds what Setup saves. A few keys can also be added by hand: `graceDays` (default 3) and `cacheMinutes` (how long lookups are reused, default 60), and `emuDeckExe` if EmuDeck isn't in `%LOCALAPPDATA%\Programs\EmuDeck`.

## GitHub token (optional)

Most apps are checked on GitHub, which allows 60 lookups an hour without a token, so a list of 30 apps can run out after two refreshes. A free token raises that to 5,000.

Wintainium asks for a **classic token with no scopes** (no boxes selected). A token like that can't read your private repositories or change anything on your account; it only tells GitHub who is asking. The setup wizard (**More > Setup** in the window) opens [GitHub's token page](https://github.com/settings/tokens/new?description=Wintainium%20(read-only%2C%20no%20scopes)&scopes=) with nothing selected, checks the token you paste, refuses one that has permissions, and reads its real expiry date from GitHub.

The token is saved to `wintainium-token.xml`, encrypted with Windows DPAPI so only your Windows account on this PC can read it. Wintainium reminds you a week before it expires.

## VirusTotal key (optional)

**Check** in the **VirusTotal** column looks up an app's latest file and shows how many of about 70 antivirus engines flag it. That needs a free [VirusTotal](https://www.virustotal.com) account and its API key: paste it in step 2 of the setup wizard (**More > Setup**), which saves it only when VirusTotal accepts it. Without a key, **Check** offers the report in your browser.

- Only the file's SHA-256 is sent, never the file. It comes from GitHub, so apps from other sites show "-".
- A free key allows 4 checks a minute and 500 a day, so scores are never fetched on their own. VirusTotal's free keys are for personal, non-commercial use.
- A score is a hint, not proof: a few flags are often false alarms, and 0 doesn't prove that a file is safe. It never stops or starts an update.
- Scores are kept until Wintainium is closed and aren't saved. The key is saved to `wintainium-virustotal.xml`, encrypted like the GitHub token, and only sent to virustotal.com.

## Find what you have

Click **Scan** (or use step 3 of the setup wizard). Wintainium looks for:

- **Recognized apps**, such as EmuDeck's emulators, ES-DE, Playnite, Notepad++ and 7-Zip, at their usual install paths or where Windows says they are. These come with the right release source and update method already filled in; the list is [`known-apps.json`](src/Wintainium.Core/Scan/known-apps.json).
- **Programs whose files came from a code-hosting site or an itch.io page**, using Windows' "downloaded from" mark on the files (or on the zip they were unpacked from).
- **Downloads** from those sites where the installed program wasn't found. These have an amber edge: click **Locate .exe** (or select its box) to pick the installed program, or click **Don't show again** to leave it out of future scans. **Show hidden** brings those back. Files that can't be a Windows program (Android `.apk`, Linux and macOS builds) are skipped.
- **Installed apps with a project page:** apps in Windows' list of installed apps that recorded their own GitHub, GitLab, Codeberg or itch.io link, or that you downloaded from one. These are never selected for you. Click **Open page** to look at the page, then select the app if it's the right one. Wintainium looks up its latest release before it can be added. A link doesn't prove an app is safe. Wintainium never searches for a page.
- **Can't track updates**, a list of its own that you can skip: installed apps without such a page. **Add link...** takes a page you know. An app that only has an ordinary website can be added as **can't track**: your list then shows the version you have and opens its website, but can't tell when there is an update. Entries from Microsoft and Steam, drivers and runtimes are only counted, and Microsoft Store apps aren't in that list.
- **Wintainium itself**, so you hear when a new Wintainium release is out. Its row is shown in gold; right-click it to turn that off.

It only reads files. You select what to add, can rename entries, and **Scan another folder** covers places like `D:\Games`. Mods and texture packs it finds are mentioned but not added; use **Add app** with the mod's link for those.

## Notes and limits

- Wintainium updates programs. It never downloads games, BIOS files, firmware or keys.
- For itch.io games the version comes from itch.io's public version check, and updates open the game's page. The check gives no release date, so a new version is dated when Wintainium first sees it, and counts as installed once the game's program has changed. It works when the developer gave the Windows download a version and a usual name, such as `windows` or `win`.
- **site busy** means a release site (anything other than GitHub) didn't answer or refused the check; the log says which. Try Refresh later. If Wintainium checked that app before, it shows the last known version marked **(cached)** instead, with a note saying when it was fetched. **token rejected** and **rate limited** only ever refer to GitHub.
- The `emudeck` method calls EmuDeck's own scripts from `%APPDATA%\EmuDeck\backend`. Where EmuDeck pins an old build (ScummVM at the time of writing), use `zip` with the project's own releases.
- `zip` updates replace the files a release contains. Your settings normally live outside those files, and the folder is backed up first. If an update fails part-way, the folder is put back as it was.
- To track a mod, add its repo and either let Wintainium install it, or give the mod's folder when asked for the .exe. If the mod is loaded from another program's folder (an emulator's mod folder, say), set `installDir` to that folder so updates land where they are used.

## Tests

```powershell
dotnet test Wintainium.sln
```

The tests mock the release servers and Windows-only parts, so they also run on Linux and macOS (a few that need NTFS or Windows permissions only run on Windows). They cover status detection (including a golden table recorded from v0.3.0), every release source, the cache and its fallback when a site is down, GitHub token checks, VirusTotal lookups and limits, the data files, scan results and recognized apps, downloads, checksums, safe download names, https-only downloads and links, quarantine handling, zip installs and backups, Add app, the setup wizard's and scan window's logic, and installing, updating and uninstalling Wintainium itself. The windows are clicked through by a separate test (`tests/Wintainium.WindowTest`) that the GitHub build runs on Windows.

To build the release downloads (runs the tests, publishes the single-file `Wintainium.exe`, and writes `dist\Wintainium.exe`, `dist\Wintainium-<version>-portable.zip` and a `.sha256` for each):

```powershell
.\build\Build-Release.ps1
```

Pushing a `v*` tag runs the same script on GitHub Actions and puts the four files, with build attestations, on a draft release.

## Security

Found a security problem? Please don't open a public issue. Report it privately through the repository's **Security** tab (**Report a vulnerability**); [SECURITY.md](SECURITY.md) has the details and what's in scope.

## Contributing

Wintainium is a personal project, shared as-is for anyone who finds it useful. **You're very welcome to fork it** and make it your own: add sources, change the look, rework it for your setup.

I actively maintain it for my own use, but I don't offer support. Issues are turned on, but they're my own backlog for developing Wintainium with Claude, not a support channel: I'm not taking feature requests or pull requests from others at the moment. The one exception is suggestions for apps to add to [Get apps](#get-apps). If you build something on top of it, a fork is the place for it. More in [CONTRIBUTING.md](CONTRIBUTING.md).

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## License

[GPL-3.0](LICENSE). If you share a modified version, keep it under the GPL and keep the license notice. The Montserrat font in `src/Wintainium.App/Fonts` has its own license, the [SIL Open Font License](src/Wintainium.App/Fonts/OFL.txt). So does the font of the Wintainium name there, a renamed subset of Orbitron ([license](src/Wintainium.App/Fonts/OFL-WintainiumName.txt)).

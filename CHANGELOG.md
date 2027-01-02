# Changelog

## Unreleased

### Added
- Apps that are one `.exe` are updated in place: **UPDATE** puts the new `.exe` where the old one is, so your shortcuts open the new version. Until now it was only downloaded. The old file is backed up and **Undo last update** brings it back. Nothing else in the folder is touched, and a download that looks like a setup is never put in place.
- When the version is part of the file's name, such as `app-1.2.exe`, **Add app** asks what the file should be called after an update: keep the name, or use the new version's name. With the new name, the shortcuts on your desktop, Start menu and taskbar are changed for you. Apps already in your list are asked once, at their next update. **Edit** changes it, and has **download** if you only want the file.
- When Wintainium can't tell whether an app's new `.exe` is a setup or the app itself, **UPDATE** asks **Is this file a setup?** once and remembers the answer. With yes, it opens the setup and waits for you to finish it, and with no, it replaces the file. Until now such a file was only downloaded. A file that is called a setup opens without asking. Click **download** in **Edit** and it never asks.
- **UPDATE** on an app that is open offers to close it, before anything is downloaded, and opens it again after the update. Before, it only wrote in the log that the app is running. The app is asked to close like with its X button and never forced, so save your game or work first: some apps close without asking. **Update all** asks once for all open apps, and you can skip them. An app that runs as administrator you close and open again yourself. Apps with their own setup don't get this question.
- **Pause updates** in the right-click menu keeps an app on the version you have until you choose **Resume updates**. It shows **paused**, and **Update all**, the number of updates and **Only show updates** leave it out. Exporting your list keeps the pause.

### Changed
- **Add app** uses the program's own name when it has a fitting one, such as "Rufus" instead of "rufus" from the link. A name you type is kept, and the apps already in your list keep their names.
- **Which file?** starts with the file that has the same name as your app, apart from the version, and no longer lists signature and checksum files.

### Fixed
- **Update all** no longer lists an app as finished when its new file was only downloaded.
- A fix released within 3 days of the version you have could say **up to date** for an app without a version number inside. Wintainium now remembers which release it installed and compares with that. This counts for apps it installs or updates from now on. Apps with their own grace period, such as nightly builds, still wait that long.

## v0.8.1 - 2026-12-31

### Added
- When an update opens an app's own setup, a box waits for you to finish it. Then it closes by itself and the app shows **up to date**, without **Refresh**. If the setup closed without updating the app, the box can open it again.
- After Wintainium updates itself, a box shows the old and the new version. If you ran a downloaded `Wintainium.exe`, **Delete the file** moves it to the Recycle Bin. Nothing is deleted unless you click it.

### Changed
- **UPDATE** opens an app's setup right away, without asking "Run the installer now?" first.
- **UPDATE** on Wintainium's own row no longer asks "Run the installer now?": Wintainium closes, updates and opens again. Windows can still ask whether to run the file, because Wintainium isn't signed; click **Run**.
- **Update all** leaves apps with their own setup for last and opens the setups one at a time. You can skip any of them.

### Fixed
- A new `Wintainium.exe` started while Wintainium was open asked you to close it, again and again until you did. Now **Update now** closes it for you. If it can't close, for example because it's asking you something, a box says so and the update goes on once it's closed. Uninstalling closes an open Wintainium the same way. It is never forced to close.

## v0.8.0 - 2026-12-31

### Added
- Wintainium asks before it installs itself for the first time. A small window shows the version, the folder and what it does, and lets you choose the Desktop and Start menu shortcuts. **Cancel** installs nothing. Updates, `--install-only` and the portable zip don't ask.
- **More** > **Export app list** saves your list to a file, for another PC or as a backup. Your tags and their colors come along; your GitHub token and VirusTotal key are never in it. A short message shows where the file is.
- **More** > **Import app list** adds the apps from such a file to your list, also from **Setup**. First you choose which ones to add, then which of those that aren't on this PC to install now. The apps you already have stay as they are, and so do tag colors you picked. An app that looks the same as one of yours under another name is shown but not selected.
- Wintainium recognizes an app's file when a new release names it differently. If only numbers or punctuation changed, it uses the new file. If the name really changed, it asks which file to use, usually with the best match already selected. Before, it opened the release page.
- Wintainium remembers your answer to **Which file?** for the next update. You can change it in **Edit**.

### Changed
- A new release that only has files for other systems, such as Mac or Linux, shows **no Windows file** instead of **UPDATE**. It changes to **UPDATE** as soon as there is a file for Windows.
- Setup is shorter: the font and the folders share one step, and after a first install it has three steps instead of five.
- **More** > **Setup** shows which shortcuts you have. Clearing a tick there now removes that shortcut; before, it did nothing.

### Fixed
- A Mac, Linux or ARM file is no longer downloaded when it is the only file that matches.
- Signing out of Windows while the first Setup is open no longer leaves Wintainium running without a window. Setup opens again the next time you start it.
- Build dates in the **Installed** and **Latest** columns, such as "Build 2026-10-04", are no longer cut off when the window has its normal size.
- **Scan** offers Audacity 4 when Audacity 3 is in your list, and the other way round. The same goes for other apps that share a page with one in your list, but those aren't selected for you. An app you already have in the list isn't offered again.

## v0.7.0 - 2026-12-28

### Added
- A **VirusTotal** column in the list. **Check** looks up an app's latest file and shows how many of VirusTotal's antivirus engines flag it, such as **0/67**, and when they looked at it. Click the score for details and the full report. Only the file's SHA-256 is sent, never the file, and a score never blocks an update. A score is kept until Wintainium is closed. Apps show "-" when no SHA-256 is known for their file; only GitHub lists them.
- Scores need a free VirusTotal key of your own, which you can add in **Setup**, next to the GitHub token. It is stored encrypted on your PC. Without a key, or when its limit of 4 checks a minute is reached, **Check** says so and offers the report in your browser instead.
- Add new tags in **Tags** > **Manage tags**: click **Add tag** and type a name. Before, that was only possible in **Edit** and **Add app**.
- **Packs** in **Get apps**: one click selects a group of apps, and you can still deselect any of them. There are five: Emulation pack, PC gaming pack, Content creation pack, Essentials pack and Developer pack. Apps you already have are left out, and the window says roughly how much it will download.
- **Get apps** can run an app's own setup. Setups open one at a time after the other apps are installed, and Wintainium says which one it is and which comes next. When a setup closes, the app is added to your list and the next one starts. You can skip any of them. At the end the window shows how many apps were installed, which ones weren't, and buttons to close it, try those again or pick more apps.
- **Get apps** has 24 more apps: 7-Zip, Audacity, Brave, Bruno, DB Browser for SQLite, Flycast, Git, GitHub CLI, HandBrake, Heroic Games Launcher, LocalSend, LosslessCut, Moonlight, NeoStation, Notepad++, OBS Studio, PowerShell, PowerToys, Prism Launcher, ScreenToGif, Sunshine, Upscayl, Visual Studio Code (opens its download page) and WinMerge. **Scan** recognizes them too, except LosslessCut and NeoStation, which have no usual place.
- Apps that come as a `.7z` file no longer need EmuDeck: Wintainium also uses a normally installed 7-Zip. Without one, **Get apps** installs 7-Zip first when an app you selected needs it.

### Changed
- The window opens a little wider, to fit the new column. The **...** button at the end of each row is a bit smaller.
- Setup explains the GitHub token more briefly, on the same step as the VirusTotal key.

### Fixed
- The list stays sorted by the column you picked. Saving an app in **Edit**, a refresh, and adding, updating or removing apps put it back in its normal order. After a click on **UPDATE** the rows still stay where they are, and the next refresh sorts them again.
- Updates of test versions are found when only the ending changes, such as 1.0.0-rc.2 to 1.0.0-rc.3 or to the final 1.0.0. The app said "up to date" before. The release must also be newer than the installed program, more than a day for the next test version and your grace days for the final one, because some programs still call themselves "rc" or "beta" in the final version.
- **Scan** recognizes Audacity 4, which installs into its own folder. Audacity 3 is listed as "Audacity 3" and opens the download page for updates, because version 4 is installed next to it.
- Clicking the **Installed** or **Latest** header sorts by version number, so 2.6.3 comes before 2.18.9. Apps with only a build date are sorted by date below the numbered ones, whichever way you sort.
- When Wintainium updates itself, it now also refreshes its own Desktop, Start menu and taskbar shortcuts if they are old or broken. An old one could give the open window a second taskbar button, and one to a deleted copy had a blank icon. It never adds a shortcut, and leaves alone those that open another copy you still have. The taskbar may show the change only after you sign in to Windows again.
- Closing Wintainium while it only checks for updates no longer asks "Wintainium is still working". It still asks while an app is being downloaded, installed, updated or undone.
- Closing Wintainium lets a save of its data files finish first, so no temporary file stays behind. Old ones are removed at the next start.

## v0.6.0 - 2026-12-27

### Added
- **Scan** finds more of the apps you have. It also reads Windows' own list of installed apps, so it finds apps wherever their setup put them.
  - It recognizes 13 more apps: 7-Zip, Audacity, Git, HandBrake, Joplin, KeePassXC, LocalSend, Notepad++, OBS Studio, PowerToys, Prism Launcher, ShareX and WinMerge.
  - When an installed app recorded its own GitHub, GitLab, Codeberg or itch.io page, or you downloaded it from one, Scan shows that link. Nothing is selected: open the page, and select the app if it's the right one. Before it's added, Wintainium looks up the page's latest release, and only accepts the page when it finds one. It never searches for a page.
  - The window says what adding an app does: it only puts the app in your list, and updates that Wintainium downloads then come from the page shown with it.
  - The rest have their own list, **Can't track updates**, with the version you have, so you can skip them without scrolling. **Add link...** takes a page you know. Entries from Microsoft and Steam, drivers and runtimes are only counted.
- Apps that only have an ordinary website can be added too. Their status is **can't track**: the list shows the version you have, and **Open page** opens the website. They never show **UPDATE** or "up to date".
- **Tags.** The list has a **Source and tags** column. The first tag says where an app's updates come from, such as GitHub, GitLab or itch.io; Wintainium sets it, and it can't be edited. After it come your own tags, such as "Emulators" or "Tools", as many per app as you like. Set them under **Tags** in right-click > **Edit...**, or behind **Edit** in **Add app**: click a tag you already use, or type a new one. The source tag is there too, with a lock.
- Filter by tag: the **Tags** button next to "Only show updates" lists the tags in use, and a click on one shows only the apps that have it. A tag in a row does the same. Pick several to narrow the list down. The picked ones show next to the button, where a click lets go of them. It works together with the search and "Only show updates".
- Tags can have another color, the source ones too: right-click a tag and choose **Change color**, or select it in **Tags** > **Manage tags**.
- Delete tags of your own for good: right-click one under **Tags** and choose **Delete tag**, or select it in **Tags** > **Manage tags**. What you select there doesn't change the filter. Wintainium asks first and says how many apps have it. The apps stay in your list. Until you delete it, a tag stays there to pick from, also when no app has it.

### Changed
- The **Installed** and **Latest** columns now look the same for every app: `2.56.1`, without a "v" or extras such as commit codes. When there is no version number, they show the build's date instead, dimmed: `Build 2026-12-26`. Hover over it to see the original name. Only the list looks different; how updates are found hasn't changed.
- The status "check manually" is now called **can't track**, in blue so it's easier to see.
- When an installed program has no version number inside, Wintainium uses the version Windows lists for it. Before, it could only compare dates, and an old version installed recently could say "up to date".
- When a check fails, the log says what the site answered, such as "refused the check (403)", instead of always "didn't answer". **lookup failed** now comes with its reason.
- **Scan** is a button in the toolbar again, next to **Get apps**, instead of an item under **More**. **Re-check all** and **Setup** stay under **More**.

### Fixed
- When a project or its releases were deleted, the app now shows **lookup failed**. It kept the last version it knew, marked "(cached)", and could go on saying "up to date". A site that is only busy or can't be reached still shows the saved version.
- Git for Windows builds such as 2.56.1.windows.1 and 2.56.1.windows.2 are told apart, so the second one shows as an update.
- **Add app** with a setup file (an .msi, or an .exe such as `App-Setup-1.0.exe`) now runs that setup. It used to copy the setup file into the install folder and track it as if it were the app. While the setup is open Wintainium waits, then it looks for the installed app and asks you to check that it is the right one; **Browse** picks another program, and **Look again** searches once more. The entry then shows the installed app's version, opens the app, and updates through its installer. If a file's name doesn't say what it is but it looks like a setup inside, you are asked, and **Edit** in Add app has a check box to change it.
- ES-DE can be checked again. The project moved and closed its release list on GitLab, so Wintainium reads the release file ES-DE publishes there instead. Entries you already have work without a change.
- itch.io games can be checked again. Their pages now ask visitors to prove they aren't a bot, so Wintainium uses itch.io's public version check instead. It gives no release date, so a new version is dated when Wintainium first sees it, and counts as installed once the game's program has changed. Games whose Windows download has an unusual name, or no version, show "lookup failed" with the reason.

## v0.5.0 - 2026-12-25

### Added
- **Get apps** opens a list of the apps Wintainium knows, with a search box. Select the ones you want and press **Install**: the latest release of each is downloaded, checked, unpacked into its own folder and added to your list. Each row says how it went, and Cancel stops and removes what the current app had put in place. Apps already in your list or found at their usual place say so. Apps with their own installer, or without a file that could be checked beforehand, have an **Open page** button instead. Apps that come as a .7z file need EmuDeck's 7-Zip, as before.
- The **UPDATE** label in the Status column is now a button. One click on it updates the app by its first method ("Update via"); the other methods are still in the right-click menu. A zip update starts without the "Continue?" question, and the app folder is still backed up first. Installers and EmuDeck updates still ask before anything runs.
- A progress bar with the download's size, and a **Cancel** button, at the bottom of the window while an update runs. Cancelling leaves the app as it was. Once the backup starts, Cancel is off until the new files are in place, so Cancel never leaves an app half updated.
- **Edit...** in the right-click menu opens one window with everything about an app: its name, program, folder, which releases to follow (stable, pre-releases, or one rolling tag picked from a list), which file to get (picked from the files of the real release), and the way it updates. **More options** adds other ways to offer and the grace period. Everything but the name is changed by clicking. Nothing is written until **Save**, and only what you changed is written. Renaming an app keeps its last check, and an app or mod you moved is found again when you pick its new folder.
- **Skip this version** in the right-click menu of an app with an update: it shows "skipped" instead of **UPDATE**, and Update all leaves it alone, until a newer version is out. **Stop skipping** takes it back. Builds that always have the same name, such as "nightly", can't be skipped one by one.
- **Undo last update...** in the right-click menu puts the version before the last zip update back from its backup, and can skip the undone version in the same step. Saves, settings and other files that changed after the update stay as they are. If anything goes wrong on the way, the app folder is put back as it was. It works for zip updates made with this version or newer.
- Integrity check for more downloads: when a GitHub release has no checksum file, the download is now checked against the SHA-256 GitHub itself lists for the file, and deleted when it doesn't match. If the file may have been replaced since the last check (nightly builds), GitHub is asked again before a download is refused. A checksum file the project publishes is still used first. Files GitHub lists no SHA-256 for, and other sites, work as before. This catches damaged or altered downloads, not a bad release.
- Setup has a **Font** choice on its first step: Montserrat (the default) or Segoe UI, the font of earlier versions. A click changes the whole app right away, without a restart. It is saved as `font` in `wintainium-settings.json`.

### Changed
- The main window is cleaner. The toolbar has **Update all**, **Add app**, **Get apps** and **Refresh**; **Scan**, **Re-check all** and **Setup** are under **More**. What concerns one app (Update, What's new, Launch, Open release page, Open folder) is in its right-click menu, which a new **...** button at the end of each row opens as well.
- **Change exe path...** and **Switch to zip install...** are gone from the right-click menu: **Edit...** does both, with the same checks.
- The log is folded away. **Log** at the bottom left opens it, it opens by itself when something goes wrong, and while it is folded its newest line shows next to it.
- Right-click menus, tooltips and scroll bars are dark like the rest of the window, also the Cut / Copy / Paste menu of text boxes. The menu shows the keys that do the same. "Only show updates" has the app's own check mark, and the grey hint next to it no longer runs over it in a small window.
- **Open release page** and **Open folder** in the right-click menu say so when there is no page or folder, instead of doing nothing.
- The buttons in the toolbar show which one the keyboard is on.
- A zip update checks again that the app isn't running right before its files are backed up and replaced, so an app started during the download is left alone. If replacing files fails part-way, the app folder is put back as it was.
- **Add app** is one window instead of up to seven questions. Paste or drop a link (a link you copied is offered as a button), and it shows the name, latest version, file and install folder it will use. **Install** takes them as they are. **Edit** opens every answer as a field, all optional: name, pre-releases, install now or already installed, folders and programs with Browse, which file, asking for the main program, mod or data pack. Progress shows in the window, and Cancel stops the install and removes what it had put in place; if something goes wrong, your answers stay so you can try again.
- Add app understands links copied from the address bar with something after the project name, such as `?tab=readme-ov-file` or `#readme`. They used to end in "no release".
- When a download holds several programs, Add app picks the one named like the app, or the only one that isn't a helper such as an uninstaller or crash reporter. It still asks when that isn't clear.
- Add app says so when the app is already in your list, when a project only has pre-releases, and when the program you point it at doesn't exist (that used to be added anyway).
- Choosing how to update, which file to download and which program is the main one no longer needs a number typed: click one, then **Confirm**. A click only selects, so nothing starts by mistake. The suggested or first choice is already selected, so Confirm or Enter takes it right away; when no file is suggested, Confirm stays off until one is picked. The arrow keys work too, long lists scroll, and Cancel, Esc or closing the box cancels.
- **Update all** asks once, with a list of every outdated app (all selected), instead of a question for each app. The selected apps are then updated in turn. An app that is running is skipped, one that fails doesn't stop the others, files an older release left behind are listed in the log instead of asked about, and the log ends with what was finished, skipped or not updated.
- Wintainium uses the Montserrat font now, the same one Obtainium uses, in every window, menu and tooltip. It is built into the exe, so nothing needs installing. The log and release notes keep their fixed-width font.
- The bottom buttons of every question box and window (Setup, Scan, What's new) have the same size, style and place, and are a bit bigger. "Show hidden" in Scan is no longer taller than its neighbours. The check boxes in Setup and Scan have the app's own look instead of the old Windows one.
- The Wintainium name has its own look now: gold, with a soft glow, in the Orbitron font. It is used for the title of the main window, Wintainium's row in the list and the welcome page of Setup. **Show Wintainium in gold** still turns it off for the row.
- The line under the main title starts with Wintainium's version.
- The grey text above a question shows only what belongs to that action, not messages from an earlier check.
- The box after a zip update that left older files behind is much shorter: it names five of them, and the log lists the others. Files and folders renamed to `.old` get one line together when there are more than three.
- After adding an app, the log points to right-click > Edit for changing how it updates, instead of to the list file.
- The app list appears as soon as Wintainium opens, filled in from the last check, instead of staying empty until every release source has answered. Rows still being checked are dimmed with "..." after their status (or say "checking..." when there is no earlier answer) and change in place as answers come in, while the line under the title counts down. The list is sorted once, at the end, and the selected app and scroll position are kept. Refresh and Re-check all work the same way.
- "Which file?" suggests a file only when it clearly fits your PC better than the others. When several fit equally well, such as one file per screen shape, or an installer and a zip of the same version, nothing is selected and you pick the one you want.

### Fixed
- A zip update no longer stops half-way when the new release has a file where the app has a folder of the same name, or the other way round (mGBA 0.11 does this with a shader). The old folder or file stays next to the new one with `.old` added to its name, so nothing of yours in it is lost, and it is listed with the other leftover files. An update that would push the app's own program aside this way is refused before anything changes.
- A zip update that fails while replacing files puts the app folder back as it was. If some files can't be put back, the log lists them and names the backup.
- An app whose zip update failed keeps showing **UPDATE**. It could say "up to date" because the new program file had already been copied; that file is now replaced last.
- Answering No to Windows' own question about starting a program (unknown publisher, administrator rights) is logged as "Cancelled" instead of a red error.

## v0.4.1 - 2026-11-30

### Added
- Right-click an app for **Change exe path...** to point it at a different program, and **Switch to zip install...** to make it update by unpacking the release zip into its folder (backed up first). Both fix the entry in place, so an app no longer has to be removed and added again. Shortcuts (.lnk) are followed to the program they open; folders like the Desktop or Downloads are refused as an app folder, and so is a folder that doesn't hold the app's exe.

### Changed
- "Which file?" now lists the Windows download for your PC first and marks it "(suggested)", so Enter takes it (when nothing is suggested, Enter cancels as before). Debug symbols (pdb, dbg), source archives, Linux, macOS, AppImage and checksum files go to the bottom, and an ARM64 PC gets the arm64 file first. Every file can still be picked by its number; any other answer, or closing the dialog, cancels.
- When the `GITHUB_TOKEN` environment variable holds a token Wintainium doesn't use, the note about it is shown once per session instead of on every check.

### Fixed
- The first run of a downloaded `Wintainium.exe` could fail with "could not be installed ... Wintainium.exe.new ... being used by another process". Right after the new copy is written, antivirus (such as Microsoft Defender) briefly holds it open to scan it. Installing now waits and tries again for up to about 15 seconds, replaces a `Wintainium.exe.new` left by an earlier try, and removes it again if the install still fails.

## v0.4.0 - 2026-11-29

Wintainium is now a C# program on .NET 10 instead of PowerShell scripts. It looks and works the same: the same window, wizard, scan, update methods and data files. The changes below are the only intended differences.

### Changed
- `Wintainium.exe` is the whole app: one self-contained file that carries the .NET runtime, so nothing needs to be installed. It installs, updates and uninstalls itself as before (`%LOCALAPPDATA%\Programs\Wintainium`, Settings > Apps entry, never a downgrade). Running it over a v0.3.0 install upgrades it in place: the old script files are removed and your app list, settings and token are kept. Updating Wintainium from its own row works across the change.
- The portable zip is now `Wintainium.exe` with a `portable.txt` beside it, which tells it to run from that folder and install nothing. A v0.3.0 portable folder keeps working when you put the new exe in it. In Downloads, on the Desktop or in the temp folder the exe always installs, since a website could have saved a `portable.txt` there.
- The install folder keeps a small `Wintainium.ps1` that does nothing, so an older v0.3.0 `Wintainium.exe` started later doesn't replace the newer install.
- Options instead of script commands: `--list`, `--setup`, `--data <folder>` (in place of `-Config`), `--install-only` and `--uninstall`. Grace days and cache minutes are `graceDays` and `cacheMinutes` in `wintainium-settings.json`; the EmuDeck location is `emuDeckExe` there.
- Release files are built by GitHub Actions from the tagged commit, with build attestations (`gh attestation verify Wintainium.exe --repo Ay1man2/Wintainium`).
- Version numbers decide more often: an installed 2.x against a released 3.x counts as an update even when the release date is close. Exact version matches only: 12.1.0 no longer "contains" 2.1.
- A checksum file that is there but can't be used now stops the download instead of saying "not verified".
- After a zip update, files the new release no longer has are listed with their folder (with an offer to open it) instead of being left without a word. They are never deleted, since they can be saves or settings. Old update backups are pruned, keeping the last two.
- Typed (Y/n) questions in Add app answer Yes on Enter, as their text says.
- Cancel on an Add app question stops Add app instead of answering with the default (Cancel on "Install folder" used to install into the default folder). If it had already installed files, they are removed again; files that were already in the folder are kept.
- The hint line above the app list now also mentions "Del to remove".
- Cancel at "Which file?" (when a release has several downloads) now just stops, instead of opening the release page as if nothing had matched.
- The setup wizard describes Wintainium as an unsigned program instead of a PowerShell script.
- The README describes the exe: the release files and how to check them, portable use, running from source and the options.

### Removed
- The PowerShell scripts (`Wintainium.ps1`, `Find-Sources.ps1`), the launcher and the PowerShell test suites. The v0.3.0 tag keeps them.
- The console menu, the `token` and `shortcut` commands, the standalone `Find-Sources.ps1` report (`sources-inventory.csv`) and its git-clone search. The window, the setup wizard and the Scan window do all of this.

### Fixed
- A zip update of an app whose program sits in a subfolder of the zip now unpacks into the right folder.
- A broken `wintainium-apps.json` is restored from its `.bak` with a message instead of stopping Wintainium, and every data file is written safely (a crash mid-write can't leave half a file).
- Every web request has a time limit, lookups run several at a time, and the window stays responsive while they run.
- Closing any yes/no question with X or Alt+F4 means No everywhere.

### Security
- Archive entries that would land outside the app folder are refused.
- Programs and scripts unpacked from a zip keep Windows' "downloaded from the internet" mark, so SmartScreen checks them.
- A `GITHUB_TOKEN` environment variable is only used when GitHub confirms it has no permissions.
- User names and passwords in a link are removed before it is shown or saved.
- `emudeckFn` values must look like `Name_install` before EmuDeck's scripts are run.
- Arguments passed to other programs use Windows' standard quoting.

## v0.3.0 - 2026-11-27

### Added
- One-file download: `Wintainium.exe` carries the scripts, so you download that one file and double-click it. It installs itself to `%LOCALAPPDATA%\Programs\Wintainium` for the current user (no admin rights), adds a Settings > Apps entry to uninstall it, and starts. Running a newer `Wintainium.exe` updates the installed copy and keeps your list, settings and token; it never downgrades. An installed copy updates itself through Wintainium, using the new `Wintainium.exe` checked against its published SHA-256. Its source is in `launcher/`, and `build\Build-Release.ps1` builds it with the C# compiler that ships with Windows.
- Portable zip (`Wintainium-<version>-portable.zip`): the same files unpacked, running from any folder without installing anything.

### Changed
- The README describes the checksum as an integrity check (it catches corrupted or altered downloads, not a compromised release). It also says that files unpacked from a zip don't keep the "downloaded from the internet" mark yet, so SmartScreen doesn't check them.

### Fixed
- Closing a Yes/No question in the window with X (or Alt+F4) counted as Yes for questions where Yes is the default, such as "Install it now? (Y/n)". It now always means No.

### Security
- A download's file name comes from the release, and GitLab, Gitea and Forgejo let a release name its files freely. A name such as `..\..\Startup\x.exe` could write outside the downloads folder (and replace a file there). Now only the plain file name is used, the file always lands in the downloads folder, and names Windows reserves (`CON`, `NUL`, `COM1`, `CONIN$`..., also with an extension) are refused.
- Release lookups, downloads and checksum files now only go over `https://`. Plain `http://` let anyone on the network swap a download and its checksum, and `file://` paths to another computer could leak your Windows sign-in hash. An app whose `api` or `url` in `wintainium-apps.json` starts with `http://` now shows **lookup failed** with a note to change it to `https://`.
- **Release page** and the other links only open when they are `https://` web addresses. The page link comes from the release server, and a hostile GitLab or Gitea server could have sent a network path or program instead, which Windows would have opened. The link is opened in the exact form that was checked.
- `Wintainium.exe` no longer runs any `Wintainium.ps1` it finds beside it. A website could drop such a file into Downloads, and double-clicking the real exe there would have run it. The exe now only runs the scripts next to it in the installed copy, a git clone, or an untouched portable zip (every file the same as inside the exe). Anywhere else it installs and starts its own copy. If you edit the scripts in a portable folder, either run `Wintainium.ps1` directly or use a git clone. `--uninstall` likewise only removes the real install folder.

## v0.2.0 - 2026-11-18

### Added
- `Wintainium.exe`: the release zip now has a launcher, so you can unzip and double-click instead of running PowerShell. Its source is in `launcher/` and `build\Build-Release.ps1` builds the zip with the C# compiler that ships with Windows.
- **Scan** button and setup step: finds apps you already have and adds the ones you tick in one go. It recognizes common emulators and tools at their usual paths (`known-apps.json`, with update methods filled in, including EmuDeck's installer when EmuDeck is present) and programs whose files came from GitHub, GitLab, Codeberg or itch.io. Downloads without a found install can be pointed at with Locate .exe. Scan another folder covers your own locations.
- Wintainium can track itself: Scan offers it as a ready-to-add entry, and its own row knows the running version, so a new Wintainium release shows as an update. The row's name is gold; right-click it and untick **Show Wintainium in gold** to turn that off.
- Scan: **Don't show again** on downloads you don't want to add (remembered in `wintainium-settings.json`), and **Show hidden** to bring them back. Downloads that can't be a Windows program (`.apk`, Linux and macOS builds) are skipped.
- Recognized apps added: PPSSPP, RetroArch, shadPS4 QtLauncher, Xenia Canary, Azahar, Cemu, Dolphin, PrimeHack, melonDS and mGBA.
- Setup wizard on first start, and a **Setup** button afterwards: where new apps and downloads go (saved in `wintainium-settings.json`), an optional GitHub token, and Desktop / Start menu shortcuts.
- Guided GitHub token: explains why it helps and that it needs no permissions, opens GitHub's token page with nothing ticked, refuses tokens that have permissions (and fine-grained tokens, whose permissions GitHub doesn't report), and reads the real expiry date from GitHub. `.\Wintainium.ps1 token` uses the same checks.
- Wintainium gets its own taskbar button and icon instead of being grouped with PowerShell. The shortcuts the wizard makes share that button, and Pin to taskbar on the running window pins Wintainium.
- `.\Wintainium.ps1 setup` opens the window with the wizard. `shortcut` points at `Wintainium.exe` when it's there.

### Fixed
- `Find-Sources.ps1` wrote its report to `%USERPROFILE%\Desktop`, which isn't the Desktop you see when OneDrive syncs it; it now uses the real Desktop. It also looks in the folder chosen in Setup, in Downloads for unpacked apps, and in EmuDeck's Emulation folder wherever it is, and recognizes itch.io pages.
- A failed itch.io (or any non-GitHub) lookup was reported as "token rejected" or "rate limited", with messages blaming the GitHub token. Those statuses now only apply to GitHub; other sites show **site busy**.
- When a release site is briefly unavailable, the last known version is shown, marked **(cached)**, instead of an error.
- itch.io pages are requested with browser-style headers (still naming Wintainium), so they're refused less often.
- An installed version behind the release in the same numbering scheme (PCSX2 2.9.179 vs 2.9.181) showed **up to date** until the grace period passed. The version numbers now decide; the release date is only used when they can't be compared.
- Scan: a download with no installed program found had a checkbox that did nothing. Ticking it now opens Locate .exe, the Locate button stands out, and the row says what to do.
- The window and its shortcuts no longer keep `assets\icon.ico` open, which stopped the folder from being replaced while Wintainium or a pinned shortcut was open. Shortcuts use the icon inside `Wintainium.exe`, or a copy in `%LOCALAPPDATA%\Wintainium`.

## v0.1.1 - 2026-11-16

### Added
- Mods and data packs: releases with no program inside can be added and tracked. Add app asks whether a download without an .exe is a mod, or takes a mod's folder in place of an .exe for something already installed.
- New app-list fields `installedTag` (the release that is installed) and `installDir` (where zip updates unpack). Apps with `installedTag` are compared by release tag, and each zip update records the new tag.

### Fixed
- Add app said "Nothing was unpacked" for downloads whose files sit in subfolders with no .exe.
- Launch on a mod opens its folder instead of trying to run a data file, and Open folder uses `installDir`.
- `hint` is also shown after a zip update.

## v0.1.0 - 2026-11-15

First public release.

### Added
- Window (WPF) and console menu showing every tracked app, with its installed and latest version and update status.
- Release sources: GitHub (stable, pre-release and rolling tags), GitLab, Gitea/Forgejo (Codeberg and self-hosted), itch.io game pages, Dolphin's update feed, and download URL templates for projects that host files elsewhere.
- Update methods per app: EmuDeck's own installer, the app's built-in updater, installer download, zip install with a folder backup, plain download, or the release page.
- SHA-256 verification against published checksums (`file.sha256`, `SHA256SUMS`, `checksums.txt`). A mismatch deletes the download.
- Downloads keep Windows' "downloaded from the internet" mark, so SmartScreen still checks them.
- Windows Security handling: when a download is removed, Wintainium shows the detection and published hash and offers a VirusTotal lookup and Microsoft's false-positive form. It never restores, allows or excludes anything itself.
- Add apps from a GitHub, GitLab, Forgejo or itch.io URL, either tracking an existing copy or installing a new one.
- Search, an updates-only filter, release notes, Launch, Open folder, a right-click menu, and remove from list.
- Release lookups cached for an hour. An optional GitHub token is stored encrypted with Windows DPAPI, with an expiry reminder.
- `Find-Sources.ps1`: a read-only scan for downloads, git clones, untracked programs and mods that came from code-hosting sites.
- Test suites covering the above, runnable on Windows PowerShell 5.1 and PowerShell 7.

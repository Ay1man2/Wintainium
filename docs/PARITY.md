# Parity checklist: PowerShell v0.3.0 -> C# v0.4.0

This is the contract for the v0.4.0 port. It lists everything the PowerShell app (v0.3.0) does that a
user can see or rely on. The C# app must do all of it the same way, except the items under
[Intentional changes](#intentional-changes) and [Dropped on purpose](#dropped-on-purpose).

How to use it:

- Every item has an ID. A port PR names the IDs it covers.
- An item is ticked only when its **proof** is filled in: the C# test that checks it, or "manual" plus
  the PR where it was checked by hand (UI looks, real installs).
- "Source" is where the behaviour lives in v0.3.0: a function in `Wintainium.ps1` unless another file
  is named (`FS` = `Find-Sources.ps1`, `L` = `launcher/WintainiumLauncher.cs`).
- Message texts (log lines, prompts, tooltips, labels) are ported word for word unless a line here
  says otherwise.
- The release that ships v0.4.0 can't be made while any box is unticked.

---

## 1. Data files and settings

- [x] **D-01** App list `wintainium-apps.json` next to the app; created as `[]` with a notice when missing. Source: startup block. Proof: `AppListTests.Missing_list_is_created_empty_with_a_notice`
- [x] **D-02** App list read as an array also when it holds one entry. Source: startup block. Proof: `AppListTests.One_entry_written_as_an_object_reads_as_a_list`
- [x] **D-03** App fields understood: `name`, `exe`, `source` (`github`, `gitlab`, `gitea`, `itch`, `dolphin`, `manual`), `repo`, `tag`, `prerelease`, `api`, `url`, `asset`, `downloadUrl`, `update`, `emudeckFn`, `hint`, `launch`, `graceDays`, `installDir`, `installedTag`, `note`. Source: whole script. Proof: `AppListTests.Every_field_is_read`, `Field_names_match_case_insensitively_like_PowerShell`
- [x] **D-04** Environment variables in `exe`, `launch`, `installDir` are expanded (`%APPDATA%` etc.). Source: `Get-AppRows`, `Start-App`, `Get-AppFolder`. Proof: `AppListTests.Environment_variables_are_expanded`
- [x] **D-05** App list written after Add app, Remove, scan add, and installedTag updates; other fields of every entry kept. Source: `Add-App`, `Remove-AppEntry`, `Add-ScanSelection`, `Save-InstalledTag`. Proof: Add app: `AddAppTests`; scan: `SetupAndScanTests.Add_selected_adds_ticked_rows_with_a_program_and_unique_names`; remove: `SessionTests.Remove_asks_then_drops_the_entry_and_its_cache_but_not_files`; installedTag: `InstallTests.Mod_update`; other fields kept: `AppListTests.Unknown_fields_and_field_order_survive_a_save`
- [x] **D-06** Settings `wintainium-settings.json`: `installRoot`, `downloadDir`, `setupDone`, `goldSelf`, `scanIgnore`; unreadable file treated as empty. Source: settings block, `Save-Settings`. Proof: `SettingsTests` (all)
- [x] **D-07** Default folders: installs `%USERPROFILE%\Wintainium\Apps`, downloads `%USERPROFILE%\Downloads\Wintainium`; settings override defaults. Source: `param`, settings block. Proof: `SessionTests.Folders_default_and_follow_settings`
- [x] **D-08** Release cache `wintainium-cache.json`, keyed by app name: `Tag`, `Date`, `Page`, `Assets` (name + url), `Notes` (cut at 20,000 chars), `Fetched`; unreadable file treated as empty. Source: `Get-LatestCached`, `Save-Cache`. Proof: `ReleaseCacheTests` (all)
- [x] **D-09** Legacy files `emu-apps.json`, `emu-cache.json`, `emu-token.xml` copied once to the new names when those don't exist. Source: startup block. Proof: `AppListTests.Legacy_files_are_copied_once`
- [x] **D-10** Files written by Windows PowerShell 5.1 (UTF-8 with BOM) and 7 (without) are both read. Source: n/a (compatibility). Proof: `AppListTests.Reads_utf8_with_and_without_bom`, `ReleaseCacheTests.Reads_what_PowerShell_wrote`

## 2. GitHub token

- [x] **T-01** Token stored in `wintainium-token.xml` (DPAPI, current user) with its expiry date; existing v0.3.0 files are read. Source: `Get-StoredToken`, `Save-GitHubToken`. Proof: `TokenTests.Token_file_round_trips_in_the_Clixml_format`, `Reads_a_file_written_by_Export_Clixml`, `Real_DPAPI_round_trip` and `Reads_a_token_saved_by_Windows_PowerShell` (Windows CI)
- [x] **T-02** `GITHUB_TOKEN` environment variable used when set (see I-06 for the added check). Source: `Get-StoredToken`. Proof: `TokenTests.GITHUB_TOKEN_is_used_only_when_it_has_no_scopes` (with the X-04 check)
- [x] **T-03** Unreadable token file: warning that says how to save it again; app continues without a token. Source: `Get-StoredToken`. Proof: `TokenTests.Unreadable_token_warns_and_continues_without_one` (message now points to Setup, since the `token` command is dropped)
- [x] **T-04** Token check against `https://api.github.com/rate_limit`: accepted / rejected, limit, scopes from `X-OAuth-Scopes`, expiry from `github-authentication-token-expiration` (both formats: offset and UTC). Source: `Test-GitHubToken`, `ConvertFrom-GitHubExpiry`. Proof: `TokenTests` expiry and check tests
- [x] **T-05** Safe only when classic with no scopes; fine-grained (`github_pat_`) and scoped tokens get their own messages. Source: `Test-GitHubToken`. Proof: `TokenTests.Scoped_token_flagged`, `Fine_grained_not_safe`
- [x] **T-06** Token sent only to api.github.com (never to itch.io, GitLab, Gitea, Dolphin or download hosts). Source: `$ghHeaders` use. Proof: `ReleaseSourcesTests.GitHub_token_goes_only_to_api_github_com`, `Itch_request_never_carries_the_token`, `Gitea_Forgejo_source_resolves`, `TokenTests.Token_is_only_sent_to_the_GitHub_API`
- [x] **T-07** Expiry warning when 7 days or fewer are left. Source: `Show-LookupNotes`. Proof: `LookupNotesTests.Expiring_token_warned_within_a_week`, `Expired_token_says_it_has_expired`
- [ ] **T-08** Token page link opens GitHub's new-token page with the description filled and no scopes. Source: `$script:TokenPageUrl`. Proof: `GitHubTokenCheck.TokenPageUrl` opened by the wizard through `WebPage`; PC check pending

## 3. Release sources and cache

- [x] **S-01** GitHub latest release (`/releases/latest`), date = published. Source: `Get-LatestRelease`. Proof: `ReleaseSourcesTests.GitHub_latest_release`
- [x] **S-02** GitHub fixed `tag` (rolling builds), date = newest asset update, else published. Source: `Get-LatestRelease`. Proof: `ReleaseSourcesTests.GitHub_rolling_tag_uses_the_newest_asset_date`
- [x] **S-03** GitHub `prerelease`: newest non-draft of the last 10 releases. Source: `Get-LatestRelease`. Proof: `ReleaseSourcesTests.GitHub_prerelease_takes_the_newest_non_draft`
- [x] **S-04** Gitea / Forgejo / Codeberg via `api`. Source: `Get-LatestRelease`. Proof: `ReleaseSourcesTests.Gitea_Forgejo_source_resolves`
- [x] **S-05** GitLab via `api`: tag, released date, page, asset links, description. Source: `Get-LatestRelease`. Proof: `ReleaseSourcesTests.GitLab_source_resolves`
- [x] **S-06** itch.io: v0.3.0 read the game page with browser-like headers; the page is behind a bot check now, so the public version check is asked instead, see X-35. Source: `Read-ItchPage`, `$itchHeaders`. Proof: `ReleaseSourcesTests.Itch_*`
- [x] **S-07** Dolphin feed: `shortrev` tag, Windows x64 artifacts, changelog HTML turned into text, fixed download page. Source: `Get-LatestRelease`. Proof: `ReleaseSourcesTests.Dolphin_feed_resolves`
- [x] **S-08** `manual` source: no lookup, status "check manually" (now "can't track", X-39). Source: `Get-AppRows`. Proof: `StatusTests.Manual_cant_track`, `ReleaseSourcesTests.Manual_source_is_not_looked_up`, `ReleaseLookupTests.Manual_apps_are_not_looked_up`
- [x] **S-09** Lookup address must be https, else the lookup fails without a request. Source: `Get-LatestRelease`, `Test-HttpsUrl`. Proof: `ReleaseSourcesTests.Http_address_is_not_requested`, `ReleaseLookupTests.Http_address_is_lookup_failed`
- [x] **S-10** Cache answers reused for 60 minutes; Re-check all ignores the cache. Source: `Get-LatestCached`. Proof: `ReleaseLookupTests.Cache_is_reused_only_inside_the_window`, `Second_run_served_from_cache`
- [x] **S-11** A failed lookup with a cached answer falls back to it, marks Latest "(cached)" and records why and when. Since v0.5.1 not when the site says the project or release is gone (404, 410, 451, or itch.io's "invalid game"): that shows "lookup failed", and the saved answer is forgotten. Source: `Get-LatestCached`. Proof: `ReleaseLookupTests.Itch_403_falls_back_to_the_saved_answer`, `ReleaseLookupTests.A_page_that_is_gone_is_not_up_to_date`, `ReleaseLookupTests.A_recent_answer_is_not_used_after_the_page_was_gone`
- [x] **S-12** Failure reasons: GitHub 401 / "Bad credentials" = token rejected; GitHub 403/429 / "rate limit" = rate limited; other sites 403/429/502/503/504 or timeouts/connection errors = site busy; anything else = lookup failed. Source: `Get-LookupStatus`. Proof: `ReleaseLookupTests` (status cases), `Unreachable_sites_are_busy_but_GitHub_is_lookup_failed`
- [x] **S-13** Site names in messages: GitHub, itch.io, GitLab, dolphin-emu.org, else the host of `api`/`url`. Source: `Get-SourceSite`. Proof: `ReleaseSourcesTests.Site_names`

## 4. Status engine

- [x] **E-01** Exe missing = "exe not found". Source: `Get-AppRows`. Proof: `StatusTests.Missing_exe_reported`, golden cases "Missing exe", "Manual missing"
- [x] **E-02** Installed = exe ProductVersion, else installedTag, else exe date (yyyy-MM-dd). Source: `Get-AppRows`. Proof: `StatusTests.Installed_is_the_exe_date`, golden (`StatusGoldenTests`)
- [x] **E-03** Mods and data packs (`installedTag`): same tag = up to date, else UPDATE. Source: `Get-AppRows`. Proof: golden cases "Mod ..." (`StatusGoldenTests`)
- [x] **E-04** Version numbers in the same scheme decide (2.9.179 < 2.9.181). Source: `Test-OlderVersion`. Proof: `VersionCompareTests.Older_by_number`, golden
- [x] **E-05** When versions can't be compared, the release date decides, with `graceDays` per app (default 3). Source: `Get-AppRows`. Proof: golden cases "Rolling tag ...", "Own grace days", "Grace days zero means default"; `StatusTests.Rolling_tag_uses_asset_date`
- [x] **E-06** Wintainium's own entry (repo `Ay1man2/Wintainium`) reports the app's own version, also from a clone. Source: `Get-AppRows`, `Test-SelfEntry`. Proof: `StatusTests.Self_reports_own_version`, golden cases "Wintainium"
- [x] **E-07** Row order: UPDATE, then problems (token rejected, rate limited, site busy, lookup failed), exe not found, check manually (now "can't track"), up to date; then by name. Source: `Get-AppRows`. Proof: `StatusTests.Rows_in_order`, `StatusGoldenTests.Rows_come_in_the_PowerShell_order_apart_from_the_moved_statuses`
- [x] **E-08** Row fields: App, Status, Installed, Latest, Released (local yyyy-MM-dd), Update via (first method's label), page, notes. Method labels: EmuDeck, in-app, installer, zip install, download, release page. Default method `page`. Source: `Get-AppRows`, `$viaLabel`. Proof: `StatusTests.Via_labels`, `StatusTests.Released_is_local_date`, golden
- [x] **E-09** Lookup notes in the log: token rejected, hourly limit reached (with token hint), token expiring, http address explained, site busy per app, "(cached)" fallback per app with time. Source: `Show-LookupNotes`. Proof: `LookupNotesTests`

## 5. Updating an app

- [x] **U-01** Several methods: choose which (Enter = first; see X-21). Source: `Update-App`. Proof: `InstallTests.Update_app_asks_which_method_when_there_are_several`
- [x] **U-02** Update all: asks which outdated apps (v0.5.0: one tick list instead of Yes / No / Stop each, see X-23), uses the first method, skips the confirmations inside. Source: `Update-All`. Proof: `InstallTests.Update_all_shows_one_tick_list_and_runs_the_ticked_apps`
- [x] **U-03** "Nothing to update." when no app is outdated. Source: `Update-All`. Proof: `InstallTests.Update_all_shows_one_tick_list_and_runs_the_ticked_apps`
- [x] **U-04** Updating an app that isn't UPDATE asks "Run its update anyway?". Source: `Start-SelectedUpdate`. Proof: `SessionTests.Update_of_a_row_without_update_asks_first`
- [x] **U-05** `emudeck`: refuses while the app runs; explains and asks; runs EmuDeck's install function; shows seconds and MB in EmuDeck's temp folder; reports EmuDeck errors; says whether the exe changed (with the log folder if not). Source: `Invoke-EmuDeckInstall`. Proof: `InstallTests.EmuDeck_install_runs_its_function_and_reports_the_new_exe`, `EmuDeck_errors_and_an_unchanged_exe_are_reported`, `EmuDeck_refused_while_the_emulator_runs` (real EmuDeck run: PR 8 side-by-side)
- [x] **U-06** `emudeck` without `emudeckFn` or without EmuDeck's backend: opens EmuDeck with instructions, or says where it wasn't found. Source: `Open-EmuDeck`. Proof: `InstallTests.EmuDeck_without_its_backend_opens_EmuDeck_with_instructions`
- [x] **U-07** `inapp`: starts the program (or `launch`) in its own folder, shows `hint`; "Not found" when missing. Source: `Invoke-Method`. Proof: `InstallTests.Inapp_starts_the_program_or_its_launcher_and_shows_the_hint`
- [x] **U-08** `installer`: downloads, then asks "Run the installer now?". Asked no more since X-58 and X-60. Source: `Invoke-Method`. Proof: `InstallTests.Installer_download_and_page_methods`, `SetupUpdateTests.Own_setup_is_not_waited_for`
- [x] **U-09** `zip`: downloads, backs up, unpacks; saves installedTag for mods. Source: `Invoke-Method`, `Install-Zip`. Proof: `InstallTests.Mod_update`, `Zip_update_backs_up_says_how_to_roll_back_and_shows_the_hint`
- [x] **U-10** `download`: downloads and selects the file in Explorer. Source: `Invoke-Method`. Proof: `InstallTests.Installer_download_and_page_methods`
- [x] **U-11** `page`: opens the release page, or says none is set. Source: `Invoke-Method`. Proof: `InstallTests.Installer_download_and_page_methods`

## 6. Downloads, checksums and Windows Security

- [x] **W-01** Asset choice: `downloadUrl` with `{version}` first; else assets matching `asset`; one = used, several = a choice (see X-19 and X-21); none = release page opened. Source: `Select-Asset`, `Get-AssetFile`. Proof: `DownloadTests.DownloadUrl_fills_version`, `Asset_pattern_picks_one_file_without_asking`, `Several_files_are_a_numbered_choice_and_closing_cancels`, `No_matching_download_opens_the_release_page`
- [x] **W-02** Safe file name: last part of the name only; refuses empty, `.`/`..`, control and `<>:"|?*` characters, trailing dot/space, device names (CON, PRN, AUX, NUL, CONIN$, CONOUT$, COM/LPT 0-9 and superscript 1-3, with or without extension); result must stay in the download folder. Source: `Get-SafeDownloadPath`. Proof: `DownloadTests.Safe_name_*`, `Traversal_name_lands_inside`, `Reserved_name_refused`
- [x] **W-03** Downloads only over https; message and no file touched otherwise. Source: `Save-Download`, `Test-HttpsUrl`. Proof: `DownloadTests.Non_https_download_refused`
- [ ] **W-04** Progress line with MB and seconds in the status bar; window stays responsive. Source: `Save-Download`. Proof:
- [x] **W-05** Download folder created when missing; an older file of the same name replaced. Source: `Get-AssetFile`, `Save-Download`. Proof: `DownloadTests.Download_lands_the_file` (folder created, old file replaced in `Downloader.SaveAsync`)
- [x] **W-06** Downloaded file gets the "from the internet" mark (Zone.Identifier, ZoneId=3, HostUrl). Source: `Save-Download`. Proof: `DownloadTests.Download_is_marked`, `Zone_identifier_round_trips_on_NTFS` (Windows)
- [x] **W-07** File removed by Windows Security right after download or during the checksum is detected and reported. Source: `Save-Download`, `Test-Checksum`. Proof: `DownloadTests.Quarantine_help`, `Late_quarantine_reported`
- [x] **W-08** Checksum found as `<file>.sha256`, else `SHA256SUMS` / `checksums.txt` / `sha256.txt` / `hashes` style lists; must be https. Source: `Get-PublishedHash`. Proof: `DownloadTests.Per_file_sha256_verified`, `Sums_list_verified`, `Http_checksum_not_fetched`
- [x] **W-09** Match = green "SHA-256 matches"; mismatch = file deleted, expected/got shown; locked file = not used. Source: `Test-Checksum`. Proof: `DownloadTests.Bad_checksum_rejected_and_deleted`, `Per_file_sha256_verified`
- [x] **W-10** Windows Security help: detection name and ID when readable (note for generic ML detections), warning against "Allow on device" and exclusions, published SHA-256, offer to look it up on VirusTotal, offer to open Microsoft's false-positive form. Never restores, allows or excludes anything. Source: `Show-QuarantineHelp`. Proof: `DownloadTests.Quarantine_help`, `Quarantine_without_admin_rights_says_so`
- [x] **W-11** Release-page links open only when absolute https; otherwise "Not opening ...". Source: `Open-WebPage`. Proof: `DownloadTests.Page_link_opened_parsed`, `Page_link_refused`

## 7. Archives, zip installs and mods

- [x] **Z-01** `.zip` always unpackable; `.7z` when EmuDeck's 7z.exe exists (7z.exe also used for zips when present); other types saved and shown in Explorer. Source: `Test-Archive`, `Expand-ToFolder`, `Install-Zip`. Proof: `InstallTests.Cannot_unpack_other_types_or_7z_without_EmuDeck`, `Seven_zip_is_used_when_EmuDeck_has_it`, `Other_file_types_are_saved_and_shown`
- [x] **Z-02** A single top-level folder in the archive is flattened. Source: `Expand-ToFolder`. Proof: `InstallTests.Unzip_flattens_single_top_folder`
- [x] **Z-03** Zip update: refuses while the program runs; shows and asks about the backup `<folder>.backup-yyyyMMdd-HHmm`; copies, unpacks over, says how to roll back, shows `hint` (a copy that fails is taken back since v0.5.0, see X-33; the rollback hint names Undo last update since v0.5.0, see X-28). Source: `Install-Zip`. Proof: `InstallTests.Zip_update_refused_while_the_program_runs`, `Zip_update_cancelled_changes_nothing`, `Zip_update_backs_up_says_how_to_roll_back_and_shows_the_hint`
- [x] **Z-04** App folder = `installDir` when set, else the exe's folder. Source: `Get-AppFolder`. Proof: `InstallTests.App_folder_is_installDir`
- [x] **Z-05** installedTag saved after a successful mod update; unchanged when cancelled. Source: `Save-InstalledTag`. Proof: `InstallTests.Mod_update`, `Mod_update_cancelled`

## 8. Add app

- [x] **A-01** URL recognised: GitHub (URL or `owner/repo`), itch.io game page, gitlab.com project (permalink/latest API), any other host as Gitea/Forgejo (`/api/v1/repos/.../releases/latest`); anything else is refused with a message, and what follows a `?` or `#` is ignored (see X-22). Source: `Add-App`. Proof: `AddAppTests.Links_are_recognised`, `Other_text_is_not_a_link`, the message: `Steps.AddApp`
- [x] **A-02** Name asked, default = repo/game name. GitHub asks about pre-releases (fields since X-22). Source: `Add-App`. Proof: `AddAppTests.Itch_tracks_an_installed_copy` (default name), `An_installed_exe_is_tracked_by_download` (name, pre-releases)
- [x] **A-03** itch.io: asks for the installed exe; update method `page`. Source: `Add-App`. Proof: `AddAppTests.Itch_tracks_an_installed_copy`, `Itch_without_an_exe_is_cancelled`
- [x] **A-04** Existing exe path: tracked with `download`, `page`. Source: `Add-App`. Proof: `AddAppTests.An_installed_exe_is_tracked_by_download`
- [x] **A-05** Existing folder (mod): reads the release, refuses an empty folder, tracks the first `.ips` (else first file), asks if the latest release is the one installed (No = `unknown`; a tick since X-22), methods `zip`, `page`. Source: `Add-App`. Proof: `AddAppTests.An_installed_mod_folder_is_tracked_by_release`, `A_mod_folder_not_on_the_latest_release_is_unknown`, `An_empty_mod_folder_is_refused`
- [x] **A-06** Install now: shows the latest release, asks the folder (default `<installRoot>\<name>`), asks before using a non-empty folder, offers only Windows files (zip/7z/exe/msi, not linux/appimage/macos/darwin/android/.sha256/.zsync), downloads with checksum, unpacks or copies. Source: `Add-App`. Proof: `AddAppTests.Install_now_unpacks_into_the_default_folder_and_saves_the_pattern`, `Install_now_copies_a_non_archive`, `A_folder_with_files_is_only_used_after_asking`, `Release_errors_are_reported` (checksums: `DownloadTests`)
- [x] **A-07** After installing: picks the main program (a choice when several, Enter = the first; see X-21, asked only when unclear since X-22); no exe = asks if it's a mod/data pack (tracked by release) or uses top-level files (a tick since X-22); nothing unpacked = not added. Source: `Add-App`. Proof: `AddAppTests.Several_programs_ask_which_is_main`, `A_data_pack_is_tracked_by_release`, `No_exe_and_not_a_pack_uses_the_top_files`
- [x] **A-08** Program gone 2 s after install = Windows Security help, not added. Source: `Add-App`. Proof: `AddAppTests.A_program_removed_by_windows_security_is_not_added`
- [x] **A-09** Saves an `asset` pattern with the version wildcarded, update method `zip` or `download` then `page`. Source: `Add-App`. Proof: `AddAppTests.Asset_pattern_wildcards_the_version`

## 9. Other row actions

- [x] **R-01** Launch: starts `launch` or the exe in its folder; non-program files (mods) open their folder instead; "Not found" messages. Source: `Start-App`. Proof: `SessionTests.Launch_starts_the_exe_in_its_folder`, `Launch_prefers_the_launch_field`, `Launch_of_a_mod_opens_its_folder`, `Launch_of_a_missing_exe_says_not_found`
- [x] **R-02** Open folder: opens the app folder in Explorer, or "Folder not found". Source: `BtnFolder`, context menu. Proof: `SessionTests.Open_folder_or_says_it_is_missing` (the right-click menu says it too since v0.5.0, see X-26)
- [x] **R-03** Release page: opens the page, or "No release page is set for <app>". Source: `BtnPage`. Proof: `SessionTests.Release_page_opens_or_says_none_is_set`, `Release_page_never_opens_a_non_https_link`
- [x] **R-04** Remove from list: asks first (files stay), removes the entry and its cache, logs it. Source: `Remove-AppEntry`. Proof: `SessionTests.Remove_asks_then_drops_the_entry_and_its_cache_but_not_files`
- [x] **R-05** No row selected: "Select an app in the list first." Source: `Get-Selected`. Proof: `SessionTests.No_selection_says_so`

## 10. Main window

- [ ] **M-01** Title "Wintainium <version>", app icon, 1120x740, minimum 820x480, centred. Source: `$mainXaml`. Proof:
- [ ] **M-02** Header "Wintainium" and summary line: "All N apps are up to date - checked HH:mm" (green) or "N updates available - N need attention - N apps - checked HH:mm" (amber when updates, red when only problems). Source: `Update-Grid`. Proof:
- [ ] **M-03** Toolbar in this order with these icons: Update selected (primary), Update all, What's new, Launch, Release page, Open folder, Add app, Refresh, Re-check all (tooltip), Scan (tooltip), Setup (tooltip) (v0.5.0: fewer buttons and a More menu, see X-26 and X-38). Source: `$mainXaml`. Proof:
- [ ] **M-04** Search box with "Search apps..." hint; filters by name, case-insensitive. Source: `Test-RowVisible`, `Update-Filter`. Proof: filter: `SessionTests.Search_and_only_updates_filter_rows`; hint: PC check pending
- [x] **M-05** "Only show updates" hides rows that are up to date. Source: `Test-RowVisible`. Proof: `SessionTests.Search_and_only_updates_filter_rows`, `Only_updates_keeps_rows_that_need_attention`
- [x] **M-06** Hint text "Double-click to update - right-click for more - F5 to refresh" (v0.4.0 adds "Del to remove", see X-17; since v0.5.0 the keys show in the menu and the Refresh tooltip, see X-26). Source: `$mainXaml`. Proof: `SessionTests.Hint_text_names_the_keys`
- [ ] **M-07** Grid: columns App, Status, Installed, Latest (ellipsis + tooltip), Released, Update via (v0.5.0: the UPDATE status is a button, see X-23); single row selection; read-only; alternating row colours; selection kept across refreshes. Source: `$mainXaml`, `Update-Grid`. Proof:
- [ ] **M-08** Status pills: UPDATE amber, up to date green, lookup failed / rate limited / token rejected / exe not found red, site busy orange, others grey. Source: `$mainXaml`. Proof:
- [ ] **M-09** Gold self row: gold, semi-bold, glow, tooltip; on unless `goldSelf` is false. Source: `$mainXaml`, `Get-AppRows`. Proof:
- [ ] **M-10** Log pane: coloured lines (yellow, red, green, cyan, grey...), monospace, wraps, scrolls to the end (v0.5.0: folded away until needed, see X-26). Source: `Write-Host` override. Proof:
- [ ] **M-11** Status bar: "Ready", busy labels ("Checking...", "Updating <app>...", ...) and live progress lines. Source: `Set-Busy`, `Write-Host` override. Proof:
- [ ] **M-12** While busy, all toolbar buttons are disabled and a second action is ignored; errors land in the log as "Error: ...". Source: `Set-Busy`, `Invoke-Busy`. Proof:
- [ ] **M-13** On open: setup wizard first if setup was never done (or started with setup), then a refresh. Source: `ContentRendered`. Proof:
- [ ] **M-14** After Setup a refresh; after Scan a refresh only when something was added. Source: `BtnSetup`, `BtnScan`. Proof:
- [ ] **M-15** Palette and styles: base `#1E1E2E`, panels `#181825`, buttons `#313244` with rounded corners and hover/disabled opacity, primary `#CBA6F7`, text `#CDD6F4`, Segoe UI 13. Source: `$styles`, XAML. Proof:

## 11. Mouse, keyboard and context menu

- [ ] **K-01** Double-click a row = update it. Source: `MouseDoubleClick`. Proof:
- [ ] **K-02** F5 = refresh. Source: `KeyDown`. Proof:
- [ ] **K-03** Delete (grid focused) = remove from list (asks first). Source: `KeyDown`. Proof:
- [ ] **K-04** Right-click selects the row under the mouse, then opens the menu. Source: `PreviewMouseRightButtonDown`. Proof:
- [ ] **K-05** Menu: Update, What's new, Launch, separator, Open release page, Open folder, separator, Remove from list... (v0.4.x adds Change exe path... and Switch to zip install..., see X-20, removed again in v0.5.0; v0.5.0 adds Edit..., see X-24, and Skip this version and Undo last update..., see X-28; the button at the end of a row opens it too, see X-26) Source: context menu. Proof:
- [ ] **K-06** "Show Wintainium in gold" (checkable) only on the self row; saves `goldSelf` and updates the row at once. Source: context menu. Proof: saving: `SessionTests.Gold_is_saved_and_applied_to_the_self_row`; menu: PC check pending

## 12. Dialogs

- [ ] **G-01** Prompt dialog: last 12 log lines of the running action as context (v0.5.0: no longer lines of an earlier check) (hidden when none), question, Yes/No buttons for yes/no questions (v0.5.0: no Stop any more, see X-23), text box with OK (default) / Cancel otherwise, focus in the text box. Source: `Show-Prompt`. Proof: answers: `SessionTests.Typed_choices_are_read_like_v030`, `Closing_the_choice_dialog_cancels`; window: PC check pending
- [ ] **G-02** Every question asked today has a dialog with the same text (prompt list below). Source: `Read-Host` calls. Proof:
- [ ] **G-03** What's new: title "<app>  <latest>", "Released <date> - you have <installed>", notes with markdown `**` and `#` stripped, Open release page, Close (Esc). Fallback texts when there are no notes. Source: `Show-Notes`, `Get-NotesText`. Proof: text: `SessionTests.Notes_strip_markdown_and_show_the_dates`, `Notes_fall_back_when_there_are_none`; window: PC check pending

Questions asked today (all become dialogs):

| Where | Question |
|---|---|
| Update | "<app> is <status>. Run its update anyway? (y/N)" |
| Update | "How do you want to update <app>?", one row per method, the first selected, Confirm / Cancel (X-21) |
| Update all | "Which apps do you want to update?", one tick box per outdated app, all ticked, Confirm / Cancel (X-23) |
| Asset | "Which file?" one row per file, best match first; the suggested file is selected, else none, Confirm / Cancel (X-19, X-21, X-30) |
| EmuDeck | "Continue? (y/N)" |
| Zip | "Continue? (y/N)" (after the backup explanation); not after a row's UPDATE button or Update all (X-23) |
| Installer | nothing any more (X-58, X-60) |
| Windows Security | "Look this hash up on VirusTotal (no upload needed)? (y/N)" |
| Windows Security | "Open Microsoft's form to report a false positive? (y/N)" |
| Remove | "Remove <app> from the list? Its files stay where they are. (y/N)" |
| Add app | one window with these answers as fields: link, name, pre-releases, installed or install now, path, latest release or not, install folder, file, mod or data pack (X-22) |
| Add app | "<folder> already has files in it. Install into it anyway? (y/N)" |
| Add app | "Which file is the main program?", one row per program, the first selected, Confirm / Cancel (X-21) |

## 13. Setup wizard

- [ ] **N-01** Window "Wintainium setup", 660x600, "Step N of 5", Back (hidden on step 1), Next / Finish, Cancel. Source: `$wizardXaml`, `Set-WizardPage`. Proof:
- [ ] **N-02** Step 1 welcome text and the "Before you use it" box (wording updated for the exe, see C-03). Source: `$wizardXaml`. Proof:
- [ ] **N-03** Step 2 folders: install and download boxes filled with current values, Browse... pickers starting at the current folder. Source: `Select-WizardFolder`. Proof:
- [ ] **N-04** Step 3 token: explanation, green "no permissions" box, three steps, Open GitHub, hidden-text box, Check and save; results: saved (limit, expiry), not safe / rejected ("Nothing was saved."); current state text when a token exists or not. Source: `CheckToken`, `Update-WizardTokenStatus`. Proof: texts and saving: `SetupAndScanTests.Wizard_texts`, `A_safe_token_is_saved`, `A_scoped_token_is_not_saved`; window: PC check pending
- [ ] **N-05** Step 4 scan: Scan this PC opens the scan window, also scanning the install folder from step 2; result text with the number added. Source: `ScanNow`. Proof: text: `SetupAndScanTests.Wizard_texts`; window: PC check pending
- [ ] **N-06** Step 5 shortcuts: Desktop and Start menu (both ticked), pin-to-taskbar tip, "You're set" text. Source: `$wizardXaml`. Proof:
- [ ] **N-07** Finish saves folders and `setupDone`, creates the ticked shortcuts (with icon, description and taskbar ID), logs "Setup saved...". Shortcut errors logged, not fatal. Source: `Complete-Wizard`. Proof: saving: `SetupAndScanTests.Finish_saves_folders_and_setup_done`; shortcuts: PC check pending (taskbar ID comes with PR 10)
- [x] **N-08** Cancel or closing still sets `setupDone`, so the wizard doesn't open on every start. Source: `Show-SetupWizard`. Proof: `SetupAndScanTests.Closing_the_wizard_still_counts_as_seen`

## 14. Scan window

- [ ] **C-01** Window "Find apps you already have", 820x660 (min 640x420), intro text, scan starts when shown, "Scanning your PC... N s" while it runs, window stays responsive, closing stops the scan. Source: `Show-ScanWindow`, `Start-PcScan`. Proof:
- [ ] **C-02** Row per candidate: tick, editable name, source line, path, note; ticked by default for recognized/found apps. Source: `Add-ScanRow`. Proof:
- [ ] **C-03** Downloads without an installed program: amber edge and text, unticked, Locate .exe... button; ticking one opens Locate; Locate fills the path and ticks it. Source: `Add-ScanRow`, `Invoke-ScanLocate`. Proof: `SetupAndScanTests.Locate_fills_the_program_and_ticks_the_row`; window: PC check pending
- [x] **C-04** Don't show again: hides the row now and in future scans (`scanIgnore`); Show hidden (N) clears the list and rescans. Source: `Hide-ScanRow`, `SHidden`. Proof: `SetupAndScanTests.Hide_and_show_hidden_edit_scan_ignore` (buttons: PC check pending)
- [ ] **C-05** Scan another folder...: adds a folder and rescans; footer lists extra folders. Source: `SFolder`. Proof:
- [x] **C-06** Summary: "Found N apps." plus the Locate hint, or "Nothing new found..." in green. Mod count footer. Source: `Update-ScanSummary`, `Show-ScanResults`. Proof: `SetupAndScanTests.Summary_texts`, `Footer_lists_mods_and_extra_folders`
- [ ] **C-07** Add selected (N): disabled when nothing is ticked or a scan runs; adds ticked rows with a program, makes names unique ("Name (2)"), saves, logs "Added N apps from the scan.", closes. Source: `Add-ScanSelection`, `Update-ScanCount`. Proof: `SetupAndScanTests.Add_selected_adds_ticked_rows_with_a_program_and_unique_names`, `Nothing_ticked_saves_nothing`; button: PC check pending
- [ ] **C-08** Scan failure shows "The scan didn't finish: <why>" in red. Source: scan timer. Proof:

## 15. PC scan engine (Find-Sources)

- [x] **P-01** Recognized apps from `known-apps.json`: each candidate exe path tried (list allowed, `{EmulationPath}` and env vars expanded); tracked check by exe, repo or name; `emudeck` method dropped (with `emudeckFn`) when EmuDeck's backend is missing; catalog extras kept; portable path kept. Source: FS section 0. Proof: `ScanTests.Full_scan`, `Hidden_recognized_app`
- [x] **P-02** Wintainium itself offered when not tracked: exe or script path; installed copy = `installer` + asset `^Wintainium\.exe$` + hint; other copies = `page` + hint. Source: FS section 0. Proof: `ScanTests.Self_entry` (there is always an exe now, so no script fallback)
- [x] **P-03** EmuDeck's Emulation folder read from its `settings.ps1` and added to the roots. Source: FS. Proof: `ScanTests.Full_scan` (Steam ROM Manager found through EmuDeck's settings.ps1)
- [x] **P-04** Downloads (Downloads, Desktop, Documents, Emulation, LocalAppData\Programs, install folder, extra folders; depth 6; archive/program types) with a Zone.Identifier mark: site and repo from ReferrerUrl/HostUrl; skips game/save/cache folders. Source: FS section 1. Proof: `ScanTests.Programs_and_downloads_with_a_download_mark_are_found` (saves folder skipped)
- [x] **P-05** Source detection: GitHub release downloads and pages, raw.githubusercontent, release-asset hosts (repo ID looked up through the API), GitLab, Codeberg/Forgejo/Gitea, unknown hosts with `/releases/download/`, itch.io game pages (not file servers or the front page); ssh remotes converted; local paths and non-code sites ignored. Source: FS `Get-RepoFromUrl`. Proof: `ScanTests.Source_detection`, `Ssh_remote_converted`, `Itch_pages`, `Repo_ids_are_looked_up_once_at_api_github_com_with_the_token`
- [x] **P-06** Untracked programs in app folders (install folder, Downloads, Emulation\tools, EmuDeck\Emulators, extra folders): one per folder (largest exe), loose exes per file, noise filtered (uninstallers, updaters, redistributables, backups); origin from the file or the archive it came from. Source: FS section 3. Proof: `ScanTests.Programs_and_downloads_with_a_download_mark_are_found`, `A_program_unpacked_from_a_marked_archive_gets_the_archive_origin`
- [x] **P-07** Mods, texture packs, cheats and patches counted (container folders, Switch-style title IDs, Dolphin-style layouts, patch files); bundled emulator folders skipped. Source: FS section 4. Proof: `ScanTests.Mods_from_a_code_host_are_counted`
- [x] **P-08** Candidates: recognized (ticked), found programs from a code host or itch.io (ticked, not when inside a recognized app's folder, not when tracked), downloads with no program (unticked, need Locate; phone/Linux/macOS files left out); each with a hide key; hidden ones counted. Source: FS `Get-ScanCandidates`. Proof: `ScanTests.Checklist_rules`, `Hidden_recognized_app`
- [x] **P-09** New entries: itch = `page`; GitHub / GitLab / Gitea = `download`, `page` with the right API. Source: FS `New-AppDef`. Proof: `ScanTests.New_entries`
- [x] **P-10** Scan only reads files; the GitHub token is used only for the repo-ID lookup at api.github.com. Source: FS. Proof: `ScanTests.Scan_only_reads`, `Repo_ids_are_looked_up_once_at_api_github_com_with_the_token`

## 16. Shortcuts and taskbar

- [ ] **H-01** Own taskbar button: AppUserModelID `Ay1man2.Wintainium` on the process, window and shortcuts, so pinned icons and the open window share one button; "Pin to taskbar" pins Wintainium. Source: `WintainiumShell`. Proof: `WindowsIntegration.SetProcessAppId`, shortcuts via `ShellLink` with System.AppUserModel.ID; PC check pending
- [ ] **H-02** Shortcut and window icon from the exe (never holds a loose `icon.ico` open). Source: `Get-ShellIcon`. Proof: shortcut icon = the exe itself; window icon from the embedded resource; PC check pending

## 17. Install, update and uninstall (launcher)

- [ ] **I-01** Run on its own: installs per user to `%LOCALAPPDATA%\Programs\Wintainium` (no admin), writes `installed-version.txt`, starts the installed copy and exits. Source: L `Main`, `Install`. Proof: decision and files: `SelfInstallerTests.A_download_with_no_install_installs`, `Install_writes_the_exe_and_marker_and_keeps_user_files`; antivirus holding the new file: `LockRetryTests.Install_waits_while_a_scanner_holds_the_new_file`, `A_stale_new_file_from_an_earlier_try_is_replaced`, `A_failed_install_leaves_no_new_file_behind`; start of the installed copy: PC check pending
- [x] **I-02** Newer exe updates the installed copy; older never downgrades; user files (list, settings, token, cache) never touched. Source: L `Main`, `Install`. Proof: `SelfInstallerTests.A_download_updates_only_an_older_install`, `Install_writes_the_exe_and_marker_and_keeps_user_files`
- [ ] **I-03** Installed copy open during an update: "close it, then Retry" with Retry/Cancel. Source: L `Install`. Proof: replaced by X-60
- [ ] **I-04** Installed exe written fresh, so the download mark isn't copied to it. Source: L `Install`. Proof: exe written by stream copy to a new file (`SelfInstaller.Install`); mark check: PC check pending
- [ ] **I-05** Settings > Apps entry (HKCU `...\Uninstall\Wintainium`): name, version, publisher, icon, location, uninstall command, about link, no modify/repair, size. Source: L `Register`. Proof: `WindowsIntegration.Register`; `SelfInstallerTests.Size_and_version_for_settings_apps`; PC check pending
- [ ] **I-06** `--uninstall`: only the install folder; refuses when no install; closes an open window (X-60, was Retry); asks to remove, then whether to delete the list/settings/token/cache; removes Desktop/Start shortcuts that point into it, the registry entry, then the files after exit. Source: L `Uninstall`. Proof: `SelfInstallerTests.Removal_keeps_user_files_unless_asked`; flow: PC check pending
- [ ] **I-07** `--install-only`: installs or updates without starting, no message boxes, result in the exit code. Source: L `Main`. Proof: `SelfStart.Run` (no boxes when quiet); PC check pending
- [x] **I-08** Portable copy runs in place and installs nothing. Source: L `TrustedScriptFolder`. Proof: `SelfInstallerTests.A_portable_copy_runs_in_place_and_installs_nothing`
- [ ] **I-09** Startup errors shown in a message box. Source: L `Run`. Proof: startup errors use message boxes in `SelfStart`; PC check pending
- [ ] **I-10** Self-update: an installed copy updates by downloading `Wintainium.exe`, checking it against `Wintainium.exe.sha256` and running it. Release asset names stay the same, so v0.3.0 installs pick up v0.4.0. Source: P-02, release. Proof:
- [x] **I-11** A v0.3.0 install upgrades in place to v0.4.0: old script files removed, user files kept, same registry entry. Source: new. Proof: `SelfInstallerTests.Upgrading_a_v030_install_removes_its_scripts`, `A_download_updates_only_an_older_install` (0.3.0 row); same registry key and data files in the same folder

## 18. Command line

Decided for v0.4.0 (see port plan): keep the window as the main way in, and a few flags for people
who know what they're doing.

- [ ] **L-01** `Wintainium.exe` with no arguments opens the window. Source: L, `gui`. Proof: `App.OnStartup`; PC check pending
- [ ] **L-02** `--list` prints the table (App, Status, Installed, Latest, Released, Update via, number of updates, lookup notes) to the console it was started from. Source: `list`, `Show-Table`. Proof: table: `SessionTests.Table_matches_the_v030_layout`; console output: PC check pending
- [ ] **L-03** `--setup` opens the window with the setup wizard first. Source: `setup`. Proof: `MainWindow` opens the wizard first with `--setup`; PC check pending
- [ ] **L-04** `--uninstall` and `--install-only` (I-06, I-07). Source: L. Proof: `SelfStart.Run` / `SelfStart.Uninstall` (I-06, I-07); PC check pending
- [x] **L-05** `--data <folder>` uses the data files in that folder (replaces `-Config`). Source: `-Config`. Proof: `SessionTests.Options_are_read`, `Bad_options_are_explained`
- [x] **L-06** Grace days and cache minutes kept as optional settings keys (defaults 3 and 60), replacing `-GraceDays` and `-CacheMinutes`. Source: `param`. Proof: `SettingsTests.Grace_days_and_cache_minutes_can_be_set`, `Grace_and_cache_minutes_below_one_or_too_big_use_the_default`
- [x] **L-07** EmuDeck location: default `%LOCALAPPDATA%\Programs\EmuDeck\EmuDeck.exe` (replaces `-EmuDeckExe`). Source: `param`. Proof: `SessionTests.Folders_default_and_follow_settings`

## 19. Release build

- [ ] **B-01** Four assets: `Wintainium.exe`, `Wintainium.exe.sha256`, `Wintainium-<ver>-portable.zip`, `Wintainium-<ver>-portable.zip.sha256` (`<hash>  <name>` format). Source: `build/Build-Release.ps1`. Proof: `build/Build-Release.ps1` and the release job in `.github/workflows/build.yml`; checked on the first tag
- [ ] **B-02** Exe version info (product, description, company, copyright GPL-3.0 link, version) and icon. Source: L assembly attributes. Proof: `Directory.Build.props` (product, company, copyright, version) and `ApplicationIcon`; PC check pending
- [ ] **B-03** Built by CI from a tag into a draft release with build attestations; the maintainer tests that exe before publishing. Source: new (port plan). Proof: release job in `.github/workflows/build.yml` (tag must match `<Version>`, attest-build-provenance, `gh release create --draft`); checked on the first tag

---

## Intentional changes

The only places where v0.4.0 may behave differently from v0.3.0. Each needs its own test and a
CHANGELOG line. Numbers refer to SECURITY-REVIEW.md.

- [x] **X-01** Archive entries must stay inside the target folder (zip-slip refused). (#2) Proof: `InstallTests.Zip_slip_refused`
- [x] **X-02** Unpacked programs and scripts keep the download mark. (#2) Proof: `InstallTests.Unpacked_programs_keep_the_mark`
- [x] **X-03** Checksum file present but unusable = download refused, not "not verified". Wording "integrity check". (#4) Proof: `DownloadTests.Unusable_checksum_refuses`
- [x] **X-04** `GITHUB_TOKEN` used only if it passes the no-scope check. (#6) Proof: `TokenTests.GITHUB_TOKEN_is_used_only_when_it_has_no_scopes`
- [x] **X-05** Usernames/passwords removed from any URL shown or saved. (#7) Proof: `LinksTests` (StripUserInfo), `AddAppTests.Passwords_in_a_link_are_dropped`; downloads and WebPage show the stripped link
- [x] **X-06** `emudeckFn` must match `^[A-Za-z0-9]+_install$`. (#8) Proof: `InstallTests.EmuDeck_function_names_are_checked`, `Bad_EmuDeck_function_not_run`
- [x] **X-07** Standard Windows argument quoting (trailing backslash). (#9) Proof: `SelfInstallerTests.Arguments_are_quoted_the_windows_way`
- [x] **X-08** Zip updates unpack into the right folder when the exe sits in a subfolder. (correctness 1) Proof: `InstallTests.Exe_in_subfolder_updates_the_right_folder`
- [x] **X-09** Major-version jumps compared by number, not by date. (correctness 2) Proof: `VersionCompareTests.Older_by_number`, listed in `StatusGoldenTests.Deviations`. Only when both versions use the same kind of numbering (neither or both date-style, majors at most 3 apart); otherwise the date decides as before (`VersionCompareTests.Different_schemes_compare_only_when_alike`, golden "Date-style tags" and "Large major gap" cases).
- [x] **X-10** Exact version match instead of substring (12.1.0 no longer "contains" 2.1). (correctness 3) Proof: `VersionCompareTests.Same_release_needs_the_whole_number`, listed in `StatusGoldenTests.Deviations`
- [x] **X-11** Atomic writes for every data file; a broken app list is restored from `.bak` with a clear message instead of stopping startup. (correctness 4) Proof: `AppListTests.Saves_utf8_without_bom_and_keeps_a_backup`, `Broken_list_is_restored_from_the_backup`, `Broken_list_without_backup_is_reported_and_left_alone`
- [x] **X-12** Old backups pruned; files a new zip release no longer has are reported, not deleted. (correctness 5) Proof: `InstallTests.Old_backups_pruned`, `InstallTests.Leftover_files_are_kept_and_reported` (PR 6). Intentional change (decided by the owner): leftover files are never deleted, because they can be saves or settings; after an update the app lists them with their folder and offers to open it.
- [ ] **X-13** Every request has a timeout; lookups run in parallel off the UI thread. (correctness 6) Proof: per-request timeouts in `ReleaseSources`, `GitHubTokenCheck`, `Downloader`; lookups 6 at a time (`ReleaseLookup.MaxParallel`) on a worker thread (`MainWindow.RefreshGridAsync`); PC check pending
- [ ] **X-14** Closing any yes/no dialog with X or Alt+F4 = No (already true in v0.3.0's window; now true everywhere). (correctness 7) Proof: `PromptDialog` starts at No and only Yes sets Yes; uninstall boxes treat close as Cancel/No; PC check pending
- [ ] **X-15** Wizard welcome text describes the exe instead of "an unsigned PowerShell script ... Wintainium.ps1". Proof: `src/Wintainium.App/Ui/SetupWizard.xaml` (step 1); PC check pending
- [x] **X-16** Cancel on any Add app question stops Add app (v0.3.0 took it as Enter, so Cancel on "Install folder" installed into the default folder). Files it already unpacked or copied, folders left empty and the download are removed again; files that were already in the folder stay. The same clean-up runs when an install-now add fails. (user decision) Proof: `AddAppTests.Cancel_while_installing_leaves_nothing_behind`, `Cancel_on_the_main_program_adds_nothing`, `Cancel_after_installing_removes_what_it_installed_but_not_files_that_were_there`, `A_copy_that_fails_part_way_leaves_only_what_was_there`
- [x] **X-17** The hint line above the list also says "Del to remove" (the Delete key already removed the selected app after asking; owner asked for it to be listed). Proof: `SessionTests.Hint_text_names_the_keys`
- [x] **X-18** Cancel at "Which file?" stops with "Cancelled." instead of saying "No matching download" and opening the release page; the page still opens when no file matches. Owner asked for it after the hands-on review. Proof: `DownloadTests.Cancelling_the_file_choice_does_not_open_the_page`, `No_matching_download_opens_the_release_page`
- [x] **X-19** "Which file?" lists the likely Windows download for this PC first and marks it "(suggested)": no pdb/dbg/symbols, source, Linux, macOS, AppImage or checksum file, and the PC's architecture (x64, or arm64 on an ARM64 PC) before the others. Those other files are listed below it, all still selectable; files that look alike keep the release's order. When a file is suggested, Enter takes it; Cancel or closing the dialog cancels. With no suggested file, nothing is selected and Enter does nothing until a file is picked (X-21). Owner asked for it after a tester added xemu. Proof: `AssetRankingTests.Xemu_x64_zip_first`, `Xemu_extras_at_the_bottom`, `Xemu_arm64_zip_first_on_arm`, `Picker_offers_best_first`, `Picker_maps_the_row_to_the_shown_file`, `Picker_without_suggestion_selects_nothing`
- [x] **X-20** The row menu adds "Change exe path..." and "Switch to zip install..." after Open folder, so an entry is fixed in place instead of removed and added again (owner asked for it after a tester's xemu entry pointed at a stray exe). Change exe path takes an existing .exe only (shortcuts are followed to their program), keeps a leading %VARIABLE%, and says when "launch" still starts the old program. Switch to zip install makes zip the first method in place of download, sets or drops "installDir", and refuses drive roots, wide folders (profile, its parent, Desktop, Downloads, Documents, AppData, Program Files, Windows, ProgramData), folders that hold one of them, and folders without the exe. Not offered for Wintainium itself; zip not for itch.io or manual apps. Since v0.5.0 both are part of Edit... (X-24), with the same checks, and no longer in the row menu. Proof: `EntryEditsTests` (checks), `EditAppTests.Another_program_takes_the_folder_along`, `The_program_s_own_folder_needs_no_install_folder`, `Turning_zip_install_on_checks_the_folder_but_a_rename_does_not`
- [x] **X-21** A choice from a list (update method, "Which file?", main program) is one row per item instead of a typed number. A click or the arrow keys only select a row; Confirm or Enter takes it, so a click by mistake starts nothing (owner's request). The first method or program, or the suggested file, starts selected; when no file is suggested, nothing is selected and Confirm is off until a row is picked, where Enter used to cancel (X-19). Cancel, Esc and closing the dialog cancel. Long lists scroll. The second click of a double-click doesn't answer the next box. The answer is written to the log. All question boxes (choices, Yes / No, text) share one frame and button style (`Ui/BoxWindow.cs`, `Ui/Boxes.xaml`) and are as tall as their content; the last line of a long question stays visible while the rest scrolls. The bottom rows of Setup, Scan and What's new use the same buttons; a yellow border shows the one the keyboard is on. Ticks in Setup and Scan use `BoxTick` / `BoxTickOnly`. Keys and answers are as before. All windows, menus and tooltips use the bundled Montserrat font instead of Segoe UI (`Ui/Font.xaml`, owner's request); the log and notes stay fixed-width. Proof: `InstallTests.Update_app_asks_which_method_when_there_are_several`, `AssetRankingTests.Picker_offers_best_first`, `Picker_without_suggestion_selects_nothing`, `Picker_maps_the_row_to_the_shown_file`, `AddAppTests.Several_programs_ask_which_is_main`, `Cancel_on_the_main_program_adds_nothing`; dialog: manual check of the published exe (mouse, double-click, Enter, arrow keys, Esc, X, long list) and the window test (`Steps.UpdateQuestions`, `DoubleClickConfirm`)
- [x] **X-22** Add app is one window (`Ui/AddWindow`) in place of the questions listed under "Add app" in section 12. A pasted, dropped or typed link is looked up; a link on the clipboard is only offered as a button. The summary shows name, latest version, file and install folder; Install takes them. Edit (owner's request) opens every answer as an optional field: name, pre-releases, install now or already installed, exe or mod folder with a picker, install folder with a picker, which file, always ask for the main program, mod or data pack. Untouched fields keep the old Enter answers. Install is off, with the reason shown, until there is something to install: a file has to be picked when none is suggested (X-19, X-30), and itch.io needs its exe (A-03). Intentional differences: the main program is picked without asking when one is named like the app or only one isn't a helper (uninstaller, crash reporter, settings), else asked as before; a path to an installed program must exist; characters a folder can't hold become "_" in the default folder; a project or name already in the list is pointed out. "Install into it anyway?" and the Windows Security help are still asked. Cancel, Esc or X while installing stops it and removes what it installed (X-16); the answers stay for another try. Enter in the link box never installs. A link copied with `?tab=...` or `#readme` behind the project name works. The window stays inside its screen's work area as it grows. Ticks and side-by-side options are drawn like the rows of a choice (`BoxTick`, `BoxOption` in `Ui/Boxes.xaml`, owner's request). Proof: `AddAppTests` (all cases); window: click-through of the published exe under Wine with a made-up GitHub, and the window test (`Steps.AddApp`)
- [x] **X-23** One-click updates. The UPDATE status in a row is a button that runs the app's first method at once; the other methods stay in the right-click menu, and double-click, Update selected and the menu ask as before. The click replaces the zip "Continue?"; the backup is still made. EmuDeck (which makes no backup) still asks; installers did until X-58. Update all shows one tick list, all ticked, then runs the ticked apps in turn: running apps are skipped, an app that fails doesn't stop the others, leftover files (X-12) are listed in the log with their folder instead of asked about, and a summary ends the log. A progress bar with the size (when the server gives one) and Cancel are in the status bar while an update runs. Cancel works until the backup starts: it deletes a partial download and leaves the app folder untouched. The backup and the copy always run to the end, and so does EmuDeck once it is started; in Update all, Cancel also ends the run. An app started during its update is left alone (checked again before and after the backup), and a copy that fails part-way says so and names the backup. After a row's UPDATE button no row moves or disappears until the next refresh, so no other app's button ends up under the mouse. Proof: `InstallTests.Update_button_runs_the_first_method_without_asking_and_backs_up`, `Update_button_opens_a_setup_at_once_and_still_asks_for_EmuDeck`, `Update_button_does_not_download_for_a_running_app`, `Choosing_zip_from_the_menu_still_asks`, `Update_all_shows_one_tick_list_and_runs_the_ticked_apps`, `Update_all_skips_running_apps_and_goes_on_after_a_failure`, `Update_all_logs_leftover_files_without_asking`, `Update_all_goes_on_after_an_error`, `Progress_has_the_size_and_cancel_is_off_from_the_backup_on`, `Cancel_before_the_backup_changes_nothing`, `Cancel_during_the_copy_finishes_it_and_stops_the_rest`, `EmuDeck_is_not_stopped_once_it_runs`, `An_app_started_during_its_update_is_left_alone`, `A_copy_that_cannot_be_taken_back_names_the_backup`, `A_bad_download_is_not_called_skipped_when_the_app_was_opened_meanwhile`, `Update_all_does_not_call_a_missing_EmuDeck_finished`, `RefreshDisplayTests.After_a_row_button_every_row_keeps_its_place`, `Two_row_updates_in_a_row_leave_both_rows_under_Only_show_updates`; window: click-through of the published exe under Wine (update, double-click, cancel, download without a size, Update all) and the window test (`Steps.RowUpdateButton`, `UpdateAll`)
- [x] **X-24** The row menu adds "Edit...": one window for name, program, folder, releases (stable, pre-releases, one rolling tag; GitHub only), file to get, the method to update by and, behind More options, the others on offer and grace days. Only changed fields are written, so unknown fields and the order stay; Cancel, Esc and X write nothing, and a failed save puts the entry back. Names must be filled in and not taken; a new name takes its saved lookup along, and following other releases drops it. A file is saved as the pattern Add app uses (A-09), which also lets dates, build numbers and commit ids change, and is narrowed when it would find another file of the release too; a pattern that doesn't find exactly one file stays on offer. Program and folder follow the X-20 checks: a folder set apart that doesn't hold the new program is dropped, and an app or mod that was moved is found at the same place in its new folder. The picked method is saved first, with the others on offer behind it in their old order. Methods the app can't use are not offered, but ones already listed stay. Wintainium's own program and folder, and a mod's tracked file, can't be picked. Proof: `EditAppTests` (all cases); window: the window test (`Steps.EditApp`) and a click-through of the published exe under Wine (tags and files from a made-up GitHub, taken name, save)
- [x] **X-25** "Get apps" in the toolbar opens a searchable list of the apps in `known-apps.json` (`Ui/GetAppsWindow`, `Session/GetApps`). Nothing is looked up before Install. The ticked apps are installed one after another the way Add app does it (X-22), with the defaults: newest release, install folder/name, checksum, X-16 when cancelled. Each entry has a `get` block (`about`, `how` = zip, 7z, installer or page, optional `site`) and, when it can be installed, an `asset` pattern that must match exactly one file of the release; otherwise nothing is downloaded and the row says so. That pattern, `tag`, `prerelease`, `graceDays` and `downloadUrl` are saved in the new entry; update methods are zip, page. The catalog's program name is taken as the main program before the guess of X-22. installer and page entries, and 7z without EmuDeck's 7-Zip, open the download page. Apps in the list, or at their usual path, can't be ticked. Scan drops `get` from the entries it adds; they now also carry `asset`. Proof: `GetAppsTests` (all cases), `ScanTests.Full_scan`; window: click-through of the published exe under Wine with a made-up GitHub, and the window test (`Steps.GetApps`)
- [x] **X-26** Cleaner main window (owner's request). Toolbar: Update all (primary), Add app, Get apps, Refresh and More, a menu with Scan, Re-check all and Setup. Update selected, What's new, Launch, Release page and Open folder left the toolbar for the right-click menu, which a "..." button at the end of each row opens too (`Ui/MenuOpener`); the menu now also says when there is no page or folder, as the toolbar did. The log starts folded away: the Log button opens it, a red line opens it, and while it is folded and nothing runs its newest line shows in the status bar. Menus, tooltips, scroll bars and the text boxes' own menu are dark (`Ui/Menus.xaml`). F5, Del, double-click, search, the filter and the gold row are unchanged; toolbar buttons show the keyboard focus. Proof: window test steps "list", "right-click menu" and "menus and log"; `SessionTests.Hint_text_names_the_keys`, `Open_folder_or_says_it_is_missing`, `Release_page_opens_or_says_none_is_set`; dark look, smallest width and keyboard: clicked through under Wine
- [x] **X-27** The list appears at once: rows come from the saved lookups before any source is asked, dimmed with "..." after the status while being checked ("checking..." without a saved answer, hidden by "Only show updates"), then change in place. Sorted once, at the end; selection and scroll kept, and a later refresh keeps the rows' places until it is done. The summary line says "N apps - checking N for updates..." meanwhile. A check that stops on an error keeps the rows on screen usable and says "the check didn't finish, see the log below". `--list` still prints once, at the end. Buttons stay off while checking (M-12), and a failed lookup still falls back to the saved answer (S-11). Opening the data folder no longer runs on the window's thread. Proof: `RefreshDisplayTests` (all cases); window: click-through of the published exe under Wine (open, F5, Re-check all, search and filter while checking, close while checking)
- [x] **X-28** The row menu adds "Skip this version" and "Undo last update..." after Update. Skip is there for rows that show UPDATE; it saves the release tag in the entry's optional `skipTag`, which older versions ignore. That release then shows "skipped", sorts and filters like "up to date", is left out of Update all and is counted apart in the summary line; any other tag shows UPDATE again. "Stop skipping" takes its place meanwhile. Following other releases (X-24) drops it. Off, with the reason, for a tag that never changes (the one the app follows, or one without a number). Undo is for the last zip update: each one leaves `wintainium-update.json` in its backup folder, with the versions, the files the release wrote (size, date, SHA-256), the folders it added and what was renamed to .old (X-33). Undo asks first, naming both folders, and offers to skip the undone version in the same step. Files still as the update left them go back to the backup's copy or, when they were new, are removed; .old items get their names back; files changed or added since stay and are listed. It works file by file, so links and junctions stay. The program is put back last. A failure takes every step back, and an undo that was cut short can be run again. `installedTag` goes back too. The backup folder is kept. Off, with the reason, without such a backup or when the program was changed since; refused while the app runs or when the backup is incomplete. Proof: `UndoTests` (all X-28 cases), `SessionTests.Skip_and_stop_skipping`, `Rolling_tags_cannot_be_skipped`, `InstallTests.Update_all_shows_one_tick_list_and_runs_the_ticked_apps`, `LookupNotesTests.Summary_counts_skipped_versions_apart`, `EditAppTests.Rolling_tag_is_saved_and_cleared`; window: the window test (`Steps.SkipVersion`, `RightClickMenu`) and a click-through of the published exe under Wine (update, undo with a changed settings file, skip, stop skipping)
- [x] **X-29** With no checksum file on a GitHub release, the download is compared with the SHA-256 GitHub lists for the file (`digest` of the release file, kept in the cache as an optional field); a mismatch deletes it. A published checksum file still comes first, and an unusable one still refuses the download (X-03). No digest, or another algorithm, counts as "no checksum"; Gitea, GitLab, itch.io, Dolphin and `downloadUrl` files are unchanged. The digest can come from a saved lookup, so on a mismatch the release is looked up once more and the file is compared with the current digest. The Windows Security help shows this SHA-256 too, looked up again first so it is never that of a replaced file; with no current answer it shows none. Proof: `DownloadTests.GitHub_digest_verified`, `GitHub_digest_mismatch_deleted`, `Other_digests_count_as_no_checksum`, `Checksum_file_wins_over_the_digest`, `Unusable_checksum_file_refuses_despite_the_digest`, `DownloadUrl_file_has_no_digest`, `Replaced_file_is_checked_against_the_current_digest`, `Current_digest_still_wrong_is_deleted`, `Mismatch_stands_without_a_newer_answer`, `Quarantine_help_uses_the_digest`, `Quarantine_help_uses_the_current_digest`, `Quarantine_help_without_a_current_digest_shows_none`, `Quarantine_help_skips_the_lookup`, `AddAppTests.Install_now_asks_again_on_a_mismatch`, `ReleaseSourcesTests.GitHub_digest_is_read`, `Gitea_digest_is_ignored`, `ReleaseCacheTests.Digest_round_trips_and_is_optional`, `SessionTests.Digest_goes_from_the_lookup_to_the_download`
- [x] **X-30** "Which file?" suggests a file only when it clearly fits this PC better than every other file (changes X-19, which suggested the first one even when others fit just as well). When two or more tie for best, none is marked or selected and Confirm stays off until one is picked; the order of the list is unchanged. Files that differ only by type, such as an installer .exe and a .zip of the same build, count as a tie too: which one is right depends on how the app should be installed, which the names don't say. Proof: `AssetRankingTests.Clear_winner_is_suggested`, `Tie_is_not_suggested`, `Real_lists_keep_their_suggestion`, `Picker_with_a_tie_selects_nothing`, `Picker_offers_best_first`; window test `Steps.FilesAlike`
- [ ] **X-31** Setup's first step has a Font choice, Montserrat (default) or Segoe UI, each name shown in its own font (owner's request). A click changes every open window, menu and tooltip at once and saves the optional `font` key, so neither Finish nor a restart is needed; Cancel doesn't undo it. A missing, unknown or broken value means Montserrat; other fields and their order are kept, and older versions ignore the key. The log and release notes keep their fixed-width font. Proof: `SettingsTests.Font_is_Montserrat_unless_Segoe_UI_was_picked`, `Picking_a_font_keeps_the_other_fields_and_their_order`; window: `WindowTest` step "font choice"; real Segoe UI on a PC: check pending
- [x] **X-32** The Wintainium name as a title or label is gold with a soft glow in its own bundled font, a renamed Latin subset of Orbitron (`NameText` in `Ui/Font.xaml`, separate from `UiFont`; owner's request): the main window's title (28 instead of 22), its row in the list and "Welcome to Wintainium" in Setup. What's new, sentences, the log and the Windows title bar are unchanged. "Show Wintainium in gold" (K-06) covers the row. The summary line (M-02) starts with the running version, "v0.5.0  -  ". Proof: `SessionTests.Gold_is_saved_and_applied_to_the_self_row`; version line: window test (`Steps.List`); look: manual check of the published exe (all three places, gold off and on)
- [x] **X-33** A zip update is all or nothing. Clashes, a file in the release where the app has a folder of that name or the reverse, are found before anything changes (v0.3.0 stopped there, half done): what was in the way is renamed to `<name>.old` (`.old-2`, ... when taken), never deleted (X-12), and reported with the leftover files; an empty folder is just replaced. When that would move the file the app is tracked by, the update is refused before the backup. If the copy still fails, every change is taken back: replaced files from the backup, new files and folders removed, renamed ones renamed back; the backup is kept. What can't be put back is listed with the backup's name. The app's own program is replaced last and in one step, so a failed or interrupted update keeps showing UPDATE. Unpacking with Add app into a folder with such a clash is refused before anything is written. Proof: `InstallTests.A_folder_that_became_a_file_is_kept_and_the_update_finishes`, `A_file_that_became_a_folder_is_kept_and_the_update_finishes`, `An_empty_folder_that_became_a_file_leaves_nothing_behind`, `A_clash_with_the_program_itself_changes_nothing`, `A_copy_that_fails_part_way_is_taken_back`, `A_copy_that_cannot_be_taken_back_names_the_backup`, `The_program_is_replaced_last`, `A_first_install_that_fails_part_way_removes_what_it_unpacked`, `A_file_in_use_stops_the_update_and_everything_is_put_back` (Windows), `Unpacking_into_a_folder_with_a_clash_writes_nothing`
- [x] **X-34** Shorter and plainer messages. The box about leftover files (X-12) names 5 of them, where it named 15, and the log lists the rest after it; more than three items renamed to .old (X-33) share one log line. After adding an app, the log points to right-click > Edit instead of `wintainium-apps.json`. No to Windows' own question when a program is started (Launch, in-app, installer, EmuDeck) logs "Cancelled." instead of an error, and doesn't count as updated. Proof: `UndoTests.The_box_after_an_update_is_short`, `Answering_no_to_Windows_is_not_an_error`, `AddAppTests.An_installed_exe_is_tracked_by_download`
- [x] **X-35** Lookups that sites closed. itch.io: its public version check is asked for the usual Windows channel names, never the game page; it gives a version only, so the same version keeps its saved date, and a new one is dated when first seen and shows UPDATE until the program's last-write time changes (kept as the optional `ExeWhenSeen` in the cache). Answers saved from the game page are not compared with it. `asset` has no effect for itch.io any more. ES-DE: the closed GitLab release list is replaced by the release file on the same mirror; entries keep their address. The log says what the site answered instead of "didn't answer", and gives a reason for "lookup failed". Proof: `ReleaseSourcesTests.Itch_*`, `EsDe_*`, `ReleaseLookupTests.Itch_update_clears_once_installed`, `Itch_same_version_keeps_its_date`, `Itch_answer_from_the_page_is_not_compared`, `Refusals_are_explained`, `LookupNotesTests.A_refusal_is_said`, `Lookup_failed_gives_its_reason`
- [x] **X-36** Add app runs a setup file instead of tracking it (v0.3.0 copied any .exe or .msi into the install folder). An .msi, or an .exe with "setup" or "install" in its name (not "portable", "standalone", "no-install"), is a setup; an .exe whose name doesn't say but that a known setup builder made is asked about after the download; Edit has a tick to change it. The checked download is started from the download folder, a box waits until it closes (or "Setup is done"), then lists programs from Settings > Apps and the Start menu and Desktop shortcuts that are new, changed or named like the app, without uninstallers and helpers. One is selected only when its name fits. The person confirms, looks again or browses; nothing is added without that, and the setup file itself is refused. The entry updates by "installer". The install folder isn't used or asked about. After Cancel nothing the setup installed is removed. Proof: `AddSetupTests` (all cases); window: click-through of the published exe under Wine with a real NSIS setup from a made-up GitHub (found, nothing found)
- [x] **X-38** Scan is back in the toolbar, between Get apps and Refresh, with the icon and tooltip it had before X-26 (owner's request). More keeps Re-check all and Setup. The texts that named More > Scan follow. Proof: window test steps "scan" and "menus and log"; `SetupAndScanTests.Wizard_texts`
- [x] **X-39** Scan also reads Windows' list of installed apps (Settings > Apps entries and shortcuts, read only) and lists what it can't match, which v0.3.0 left out. Known apps with an `installed` name are found wherever they are, when the program file fits too; those entries have no `get` block and aren't in Get apps. An app that recorded a github.com, gitlab.com, codeberg.org or itch.io page, or whose name is the project a download came from, is offered with that link, never selected; the link is only looked up once the person selects the app, with the same lookup a refresh uses, and is only accepted when that found a release (an itch.io page without a version becomes "can't track"). Links are shown and opened as https without user names; nothing is searched for. The window has two lists, Can track updates and Can't track updates; the rows of the second are made when it is first shown: a website gives a `manual` entry with its `url`, a pasted link is checked the same way. Microsoft, Steam, driver and runtime entries are counted; parts of other apps are skipped. A program without a version inside, and without an `installedTag`, gets the version Windows lists for exactly that program, or for its folder when the entry has the app's name or names no other program. Entries that record an install date aren't used when the program changed more than a day after it; many entries record none, and for those a program that updated itself can show the older listed version (v0.3.0 only compared dates, E-02 and E-05). A recognized app isn't listed a second time; two apps with the same page, or the same name in different folders, each get a row. A setup that can't run on this PC is never taken for updates. Git's ".windows.N" tags are compared by N. The status "check manually" is now "can't track" (owner's request), and the row menu then says Open page. Proof: `InstalledAppsTests` and `WindowsVersionTests` (all), `VersionCompareTests.Git_for_Windows_builds`, `ScanTests.Checklist_rules`, `StatusTests.Manual_cant_track`; window test step "scan"; click-through of the published exe under Wine with made-up installed apps and a made-up GitHub
- [x] **X-40** Tags (owner's request). The list has a "Source and tags" column: first a tag for where the app's releases come from, set from its `source` (GitHub, GitLab, itch.io, Dolphin, Codeberg or a self-hosted site's address; Website or Manual for `manual`) and never editable, then the user's own tags. Own tags are set in Edit and in Add app's fields by clicking the ones in use or typing a new one, next to the source tag, which is shown with a lock and can't be clicked off, and saved in the entry's optional `tags` list, which older versions ignore; they are the same in any case, and one no app has any more stays to pick from, kept in the settings' optional `tags`, until it is deleted. "Manage tags" in the Tags list opens a window where one tag at a time is selected, apart from the filter, to change its color or, for an own tag, delete it; a right-click on a tag in either offers both too. Deleting: after a question that says how many apps have it, it goes from every entry, from the settings and from the colors; apps stay, and source tags can't be deleted. Tags that don't fit the column are counted ("+2") and named in the tooltip. The Tags button next to "Only show updates" opens the tags in use, with the number of apps: an app is shown when it has every picked tag and passes the search and "Only show updates". Picked tags show next to the button in place of the hint, and a click there lets go of one. Picking a source replaces the one picked before, a tag in a row filters too, and "Clear filter" or adding an app lets go of them all. A right-click on any tag offers "Change color...", as "Manage tags" does: a box with ten colors; other than the default they are saved in the settings' optional `tagColors` and `sourceColors`. The second click of a double-click on a tag is ignored, as another row may be under the mouse by then. Update all still offers every app. Proof: `TagTests`, `EditAppTests.Tags_are_saved_and_the_field_goes_with_the_last_one`, `AddAppTests.Tags_are_saved_with_the_new_app`; window: the window test (`Steps.Tags`) and a click-through of the published exe under Wine (Add app with a tag from a made-up GitHub)
- [x] **X-41** The Installed and Latest columns use one format (owner's request; v0.3.0 showed the raw version and tag). A version number shows as "1.2.3": without a "v", the app's name, commit, platform and Windows' fourth ".0", but with "-rc1", "-beta.2" and the like. A cell without a version number shows "Build <date>" dimmed: the date in the release's name, else the release date, or the program file's date under Installed. Each cell is decided on its own. An app that is up to date shows the same text in both when only the way of writing differs, or when its program file is older than the release but within the grace period. When an update would show the same text twice, both show the full names. A recorded release without a version or date, such as "nightly", stays as it is, dimmed. The tooltip has the original text. At the default window size a build date fits in its column. Display only: statuses, skipping, updates, What's new, the log and `--list` keep the original text. Proof: `VersionTextTests` (all)
; the width by a click-through of the published exe under Wine
- [x] **X-42** The Installed and Latest headers sort by version number (v0.3.0 sorted them as text, 2.18.9 before 2.6.3). A pre-release comes before its release. Build dates and names come after the numbers, dates in order, and empty cells last, in both directions; the same version sorts by app name. Proof: `VersionOrderTests` (all); click-through of the published exe under Wine
- [x] **X-43** New tags can be made in "Manage tags" too (owner's request), next to Edit and Add app (X-40). "Add tag" in its bottom row stays on while the box to type in is shown; turning it off hides the box and drops what was typed, and adding turns it off. A typed name, or several with commas, is saved in the settings' `tags` for no app yet and selected, so its color can be changed right away; one that is already there is only selected. It is offered under Tags, in Edit and in Add app from then on. A settings file that can't be read is never written over: the window says the tag wasn't saved and keeps the typed name. Proof: `TagTests.New_tags_are_saved_without_an_app_and_known_ones_keep_their_spelling`, `TagTests.A_new_tag_is_not_written_over_settings_that_cannot_be_read`; window: the window test (`Steps.Tags`)
- [x] **X-44** Installing or updating refreshes Wintainium's own shortcuts (owner's request; v0.3.0 left them as they were). It looks at `Wintainium.lnk` on the Desktop and in the Start menu, and at the taskbar pins named `Wintainium.lnk` or `Wintainium (2).lnk`, only where they exist. One that opens the installed exe gets the taskbar ID (H-01) when it's missing or different, and the exe's icon when its icon file is gone. One that opens a deleted `Wintainium.exe`, or runs a `Wintainium.ps1` that is deleted or the stub in the install folder, is pointed at the installed exe, and loses the shell32.dll icon old versions fell back to. Left alone: a copy that still exists, one on a drive that isn't there, removable or on the network, and a deleted copy started with extra options. Files are changed in place, so a pin and its hotkey stay. Portable copies, development builds and `--data` never do this; with `WINTAINIUM_INSTALL_DIR` only the folders in `WINTAINIUM_SHORTCUT_DIR` (tests) are looked at. Proof: `ShortcutRefreshTests` (all); window test "shortcuts after an update"
- [x] **X-47** The list keeps the sorting picked with the headers when its rows are replaced: by a refresh, Edit, Add app, Get apps, Scan, Remove, Undo and updates (v0.3.0 went back to its normal order each time). After a row's Update button no row moves (X-23), so the sorting waits for the next refresh. Apps that are the same in the picked columns sort by name. It isn't remembered after closing. Proof: window test step "sorting"; click-through of the published exe under Wine
- [x] **X-48** A program whose version says alpha, beta, preview or rc, with a later release of the same number (rc.2 to rc.3, beta to rc, any of them to the final), no longer counts as that release; v0.3.0 said "up to date". The dates decide instead, as for programs without a version: UPDATE only when the release is more than the grace days newer than the program file (at most 1 day when the release is a test version too), or by X-35's rule for sources without dates. A program that keeps "rc" or "beta" in its version in the release after it is built just before that release, so it stays up to date. Other endings (dev, nightly, a commit, a platform) and programs that don't give the ending change nothing. Proof: `TestVersionTests` (all), `VersionCompareTests.Test_version_of_the_same_number`
- [x] **X-45** VirusTotal scores (owner's request). A "VirusTotal" column between Latest and Released has a "Check" button per row, which never changes by itself and is never switched off. It asks VirusTotal's API for the report on the SHA-256 GitHub lists for the file an update would get ("Which file?" when several fit equally well) and shows the scan date and the flags out of the engines with a verdict: green for 0, orange up to 3, red from 4; "no report yet" and "-" (no SHA-256 known) otherwise. A click on it shows details and opens the report. Without a key, with a rejected one or at the limit (4 a minute and 500 a day, counted here because VirusTotal gives no retry time) a box says why and offers the report in the browser; "Add a key" opens Setup on its second step with a Done button and then checks the app. Files are never uploaded, scores aren't saved (VirusTotal's terms give no permission to store them) and never affect an update. The key is tried before it's saved, DPAPI-encrypted in `wintainium-virustotal.xml`, and sent to www.virustotal.com only: its client follows no redirects, and a key pasted in the other box isn't sent. The step also has the GitHub token, with shorter texts (changes N-04). The "..." button at the end of a row (X-26) is a size smaller (owner's request), and the window is 1240 wide (at least 980). Proof: `VirusTotalTests` (all), `SetupAndScanTests.Wizard_texts`; window test step "virustotal"
- [x] **X-50** Closing the window during a check for updates asks nothing: a check only reads, and stopping it loses nothing. The question "Wintainium is still working", which v0.3.0 did not have, is for everything else, such as a download, an install or an undo. Before the process ends, a save of the data files that is running may finish (3 seconds at most, with the window already gone) and no other starts. At start, temp files of saves that were cut off are deleted: only names those saves give, older than 10 minutes. Proof: `SaveTests` (all); window test steps "close while updating" and "close"
- [x] **X-46** Get apps (X-25) has packs, setups and more apps (owner's request). `known-packs.json` lists packs, each a `name` and the `apps` it selects by their name in `known-apps.json`; only apps Wintainium can install are in one. A pack is a tick above the list; it selects what isn't here yet, moves those rows to the top, shows how many are selected and how many have their own setup, and lets go of apps no other selected pack has. The bottom line says how much is downloaded, from the rough sizes in `get.mb`, and how many setups open. A `get` block can have its own `asset`, for when an installed copy updates with another file, and `how` can be `setup`: the file is run as in X-36, after the other apps, one at a time. The box then says which setup it is and what is next, and has Skip instead of Cancel. When the program is at the app's usual place (`exe`, or `launch` when the version is read from another file), it is taken without asking; otherwise the person picks it as in X-36. While installing, the rows are in install order; at the end the window shows "Done, 3 of 4 apps installed" with only those apps, what wasn't installed, and Close, Try again and More apps. New in the catalog's Get apps: 24 apps, each with a release file name that was checked on GitHub (Visual Studio Code only opens its page). When a known app isn't there after its setup closed, the box keeps looking at its usual place and goes on once it has arrived. Audacity 4 has its own folder and program, so version 3 is a separate entry that opens the page. Brave's installed version is compared without Chromium's number in front. Scan drops `get`, so it is unchanged otherwise. Proof: `PackChoiceTests`, `GetAppsSetupTests`, `GetAppsTests.Pattern_matches_only_the_file_to_install`, `Every_known_app_says_how_it_is_installed`, `Every_app_that_installs_has_a_checked_file`, `InstalledAppsTests`, `VersionCompareTests.Brave_is_compared_without_Chromiums_number`, `ScanTests.Flycast_and_Moonlight_are_recognized`, `VersionCompareTests.Same_release_needs_the_whole_number`; window: the window test (`Steps.GetApps`) and a click-through of the published exe under Wine with a made-up GitHub and made-up setups
- [x] **X-49** An installed 7-Zip unpacks `.7z` files when EmuDeck's isn't there (Z-01 only knew EmuDeck's). It is taken from Program Files, or from the folder its entry in Settings > Apps records for the whole PC, never from anywhere else; `.zip` files are still unpacked without it. In Get apps, a `.7z` app on a PC without 7-Zip can be selected: 7-Zip is then selected too and installed first. Proof: `InstallTests.An_installed_7_Zip_unpacks_7z_files_but_no_zips`, `InstallTests.Seven_zip_is_only_taken_from_where_its_installer_puts_it`, `GetAppsSetupTests.Without_7_Zip_its_apps_can_still_be_selected`, `PackChoiceTests.Seven_zip_comes_along_and_first_when_an_app_needs_it`
- [x] **X-51** The first install asks first (owner's request; v0.3.0 installed itself at once, I-01). When the install folder has neither the version marker nor `Wintainium.exe`, a window shows version, folder, "your Windows user only", how to uninstall and the "Before you install" note (N-02), with ticks for the Desktop and Start menu shortcuts. Cancel exits with 1 and installs nothing. Updates, `--install-only`, portable copies and development builds never show it. Setup (N-01 to N-07) has the font and folders on step 1, the keys on 2 and the scan on 3. Step 4, shortcuts, is left out right after the install window; it ticks the shortcuts there are (both on a first start without any), and unticking one removes it. The note stays on step 1 for a first start without the install window. Proof: `SelfInstallerTests.Only_a_first_install_asks`, `SetupAndScanTests.Wizard_texts`; window: "first install" in `tests/Wintainium.WindowTest`
- [x] **X-52** Signing out of Windows while the first Setup is open ends Wintainium. Windows closes the window and Setup with it, and saving `setupDone` (N-08) then waited forever, because no save starts after the last ones finished (X-50): the process stayed, without a window. The thread that ends the process now goes on without saving, so Setup opens again at the next start. Proof: `SaveTests.The_closing_thread_never_waits_for_itself`; window: "first install" in `tests/Wintainium.WindowTest`
- [x] **X-53** Scan compares programs, not only pages (v0.3.0 left out every program whose page was tracked). When the catalog has two programs of one project (Audacity 3 and 4), a tracked entry stands for the one with its program file, whatever the entry is called; without a program file, or with one the catalog doesn't know, it stands for both. Both are offered when neither is tracked. Any other program from a tracked page is offered, never selected, only when the tracked program still exists and both the names and the program files (without versions, "(1)" and words like "x64") differ; other copies of Wintainium never are. "Don't show again" has a fixed key for each of the two programs; a plain page key saved earlier hides both. When the list already uses the name, Audacity 4 is added as "Audacity 4". Downloads from a tracked page are still left out. Proof: `InstalledAppsTests.The_other_Audacity_is_offered_while_one_is_tracked`, `InstalledAppsTests.A_recognized_app_is_not_offered_again_from_another_folder`, `InstalledAppsTests.Another_app_from_a_tracked_page_is_offered_but_not_selected`, `InstalledAppsTests.Another_version_or_copy_of_a_tracked_program_is_not_offered`, `InstalledAppsTests.Another_copy_of_Wintainium_is_never_offered`, `InstalledAppsTests.Hiding_one_Audacity_never_touches_the_other`, `InstalledAppsTests.A_hidden_second_app_stays_hidden_once_the_first_is_tracked`
- [x] **X-54** The app list can be exported to a file and imported again (owner's request; not in v0.3.0). **More** has "Export app list..." and "Import app list...", and Setup's scan step can import too. The file holds the entries without Wintainium's own, and the tag colors; never a key. Folders of the Windows user are written with variables. A message at the top right names the file for 6 seconds. Import only adds: an entry with a name from the list is left alone, and one with the same page or program under another name is offered, not selected. Installed releases and skipped versions don't come along. It has two steps: which apps to add, then, only when some aren't on this PC, which to install, the way Get apps does, into their own entries. A tag color picked on this PC stays. The file is untrusted: only https:// pages, a second page only when it is on the one shown, no network paths or other spellings of a folder, no unpacking into folders for more than one app, Windows, Startup or Wintainium's own, `downloadUrl`, `emudeckFn` and `hint` only as in known-apps.json, `launch` only from the app's own folder. Proof: `ListTransferTests` (all), `GetAppsTests` (the tests for missing apps); window: "export and import" and "menus and log" in `tests/Wintainium.WindowTest`
- [x] **X-55** An entry's `asset` rule that finds nothing no longer opens the release page at once (W-01) (owner's request). A Windows file with the same name apart from numbers, commit ids and the signs between parts is used without asking, when there is exactly one; x64, 32/64, ARM and screen shapes such as 21x9 are never treated as a version. Otherwise "The file for <app> has a new name. Which one is it?" lists the release's Windows files, those of the same kind (archive or program) first, and suggests one by X-30's rules. Without any Windows file the page still opens. VirusTotal (X-45) and the note in Edit (X-24) follow the same choice; Get apps still never guesses. Proof: `FileMatchTests` (X-55), `EditAppTests.Note_says_what_an_update_would_do`
- [x] **X-56** A file picked in "Which file?" during an update is saved as the entry's `asset`, once the download, installer or zip install went through (owner's request; v0.3.0 asked every time). The rule is the one Edit would save. Nothing is saved when nobody was asked or the update was cancelled or failed. In Edit, "Ask when there are several files" is now "Ask at the next update, then remember it". Proof: `FileMatchTests.Picked_file_is_remembered`, `Nothing_to_remember`
- [x] **X-57** Files clearly made for another system (Mac, Linux, a phone, or ARM on another PC) are never taken by themselves; v0.3.0 took any file that was the only match (W-01). They stay in the list of "Which file?" when there is no rule. A rule that names such a system, mods and data packs keep them, and words from the app's own name don't count. When only sources, debug symbols or checksums are left without those files, they aren't taken by themselves either. A newer release with such files and nothing else but checksums and sources (also as .zip) shows "no Windows file" in place of UPDATE, whatever the update method, also `inapp` and `emudeck`; it sorts and filters like "skipped". A release without files, or with a file whose name doesn't say, still shows UPDATE. Proof: `FileMatchTests` (X-57)
- [x] **X-58** An update by `installer` opens the setup at once and waits for it (owner's request; v0.3.0 asked "Run the installer now?" and refreshed while the setup was still open). The box "Finish the setup of <app>" closes by itself, and the list refreshes, once the setup closed and the program at the entry's path has another version or date, the same in two looks in a row. When nothing changed, the box says so, offers to open the setup again, and goes on looking, since a setup can close while another process still installs. "Stop waiting" leaves the setup open. "Setup is done" is for a setup Windows can't watch. Only a finished update saves the picked file (X-56) and `installedTag`. Update all runs setups after everything else, one at a time, with "Setup 1 of 2, next is <app>" and Skip. Wintainium's own entry isn't waited for, because its setup needs Wintainium closed (X-60); Update all runs it last of all. Proof: `SetupUpdateTests` (all); the window: by hand, in the pull request
- [x] **X-59** After a downloaded `Wintainium.exe` updated the installed copy, a box over the main window says so (owner's request; v0.3.0 only opened). It shows the old and the new version and where the download is (your Downloads folder, a folder in it, your Desktop, or the whole path), and **Delete the file** moves the download to the Recycle Bin. Nothing is deleted without that click, and never a file that differs from the installed exe. UPDATE on Wintainium's own row ends in the same box. A first install, a portable copy, `--install-only`, the same version or an unknown old version show no box. Proof: `OwnUpdateTests`; the box and the button: `tests/Wintainium.WindowTest` (`InstallCheck`)
- [x] **X-60** A new `Wintainium.exe` closes the open installed copy itself (owner's request; v0.3.0 asked to close it and Retry, I-03). It asks that copy to close as its X button does, never ends a process, and goes on by itself once the exe is free. "Update Wintainium to v...?" with Update now / Cancel comes first, except after UPDATE on Wintainium's own row, which no longer asks "Run the installer now?" (U-08; Windows' own "Open File - Security Warning" still comes for the unsigned download); after Update all it does ask, so the results stay readable. A copy that is still open after 5 seconds (a question is open, or something is running) gets the box "Wintainium is still open" with Try again / Cancel. `--uninstall` (I-06) closes an open copy the same way, after its questions. Closing the open copy by hand instead of pressing Update now goes on too, since an update never asked when Wintainium was closed. When the install then fails, the copy that was closed opens again. `--install-only` still fails when the copy is open. Proof: `SetupUpdateTests.Own_setup_is_not_waited_for`, `Own_setup_runs_last`, `OwnUpdateTests.Agreed_reaches_only_the_started_exe`; the boxes, closing and uninstall: `tests/Wintainium.WindowTest` (`InstallCheck`)
- [x] **X-62** An app that is one `.exe` can be updated by `replace` (owner's request; v0.3.0 only downloaded it, U-10). The new file takes the place of the program the entry names, wherever that is, under the same name. Only that file is backed up, to `<file>.exe.backup-yyyyMMdd-HHmm` next to it, since its folder can hold other tools; the newest 2 backups of each program stay, and "Undo last update" (X-28) works. Not replaced, and shown in Explorer instead: a file that isn't an `.exe` or a Windows program, and one that looks like a setup when the old file doesn't. A running app is refused before the download and again right before the change. Edit offers it for an `.exe` with release files. "Update all" lists apps whose file was only downloaded by themselves, not under "Finished". Proof: `ReplaceExeTests` (all), `EditAppTests.Replace_is_offered_for_an_exe_with_release_files`
- [x] **X-63** With `"renameFile": true`, `replace` gives the program each new version's file name (owner's request). The entry's `exe` and `launch` follow, and so do the shortcuts on the Desktop, in the Start menu and on the taskbar that open it; the rest of a shortcut stays as it is, and one that can't be changed is named in the log. The old file goes last, so there is a working program at every moment, and nothing changes when the list can't be saved. The name stays when the folder already has a file of the new name, or has something named after the old one (`tool-1.2.ini`), which may be its settings. Undo brings the old name and the shortcuts back. Proof: `ReplaceExeTests` (all); the shortcuts themselves: PC check pending
- [x] **X-65** For an app without an `asset` rule, "Which file?" starts with the file that is called like the app's own program apart from the version (owner's request): `rufus-4.15.exe` gets `rufus-4.16.exe`, not `rufus-4.16p.exe`. It still asks. Signature and checksum files (`.sig`, `.asc`, `.sha256` and such) are no longer on that list. Proof: `FileMatchTests.The_file_named_like_the_program_is_suggested`

## Dropped on purpose

Decided with the maintainer; listed so nobody ports them by mistake.

- **Interactive console menu** (`menu`: numbered update, `a`, `w n`, `l n`, `o n`, `n`, `x n`, `r`, `rf`, `q`). The window does all of it.
- **`token` command** (clipboard / `GITHUB_TOKEN` prompt). The wizard's token step does it.
- **`shortcut` command**. The wizard's shortcut step does it.
- **Standalone `Find-Sources.ps1` report** (console tables and `sources-inventory.csv` on the Desktop). The Scan window covers it.
- **Git-clone search in the scan** (`Find-Sources.ps1` without `-SkipRepos`: folders with a `.git` remote). The app always ran the scan with `-SkipRepos`, and only the standalone report showed clones.
- **PowerShell 7 to Windows PowerShell restart** for the window (STA). Not needed in C#.
- **The PowerShell files** themselves (removed at cutover; the v0.3.0 tag and git history keep them).

---

## Test map

Every check in the v0.3.0 PowerShell suites, and the xUnit test that replaces it. A check that no
longer applies says why instead of naming a test.

### Test-Dialogs.ps1

- [x] Show-Prompt found in the script -> no longer applies (C# dialogs are typed code)
- [ ] Yes/No box closed with X answers No -> PC check (WPF `PromptDialog`, X-14)
- [ ] yes-default question closed with X answers No -> PC check (WPF `PromptDialog`, X-14)
- [ ] Stop question closed with X answers No (skip) -> no such question since v0.5.0 (X-23); closing the tick list cancels: PC check (WPF `TickDialog`)
- [ ] Yes/No box shows Yes and No buttons -> PC check (WPF `PromptDialog`, X-14)
- [ ] text box closed with X answers nothing -> PC check (WPF `PromptDialog`, X-14)

### Test-Downloads.ps1

- [x] download via progress loop lands the file -> `DownloadTests.Download_lands_the_file`
- [x] per-file .sha256 verified -> `DownloadTests.Per_file_sha256_verified`
- [x] bad checksum rejected -> `DownloadTests.Bad_checksum_rejected_and_deleted`
- [x] bad download deleted -> `DownloadTests.Bad_checksum_rejected_and_deleted`
- [x] SHA256SUMS list verified -> `DownloadTests.Sums_list_verified`
- [x] no checksum: download kept + noted -> `DownloadTests.No_checksum_kept_and_noted`
- [x] missing file reported as failed download -> `DownloadTests.Missing_file_failed`
- [x] downloadUrl fills {version} -> `DownloadTests.DownloadUrl_fills_version`
- [x] safe name: '<name>' stays in the download folder (each case) -> `DownloadTests.Safe_name_stays_inside`
- [x] safe name: '<name>' refused (each case) -> `DownloadTests.Safe_name_refused`
- [x] safe name: '<name>' allowed (each case) -> `DownloadTests.Safe_name_allowed`
- [x] safe name: normal name unchanged -> `DownloadTests.Safe_name_allowed`
- [x] traversal name: file lands inside the download folder -> `DownloadTests.Traversal_name_lands_inside`
- [x] traversal name: file at the target is not touched -> `DownloadTests.Traversal_name_lands_inside`
- [x] traversal name: nothing started -> `DownloadTests.Traversal_name_lands_inside`
- [x] reserved name: refused with a message, no download -> `DownloadTests.Reserved_name_refused`
- [x] https link accepted -> `LinksTests.Https_link_accepted`
- [x] link refused even in tests: '<url>' (each case) -> `LinksTests.Link_refused`
- [x] file:// refused outside tests -> `LinksTests.Link_refused (file:///C:/... case)`
- [x] http download refused with a message -> `DownloadTests.Non_https_download_refused`
- [x] http download: existing file not deleted -> `DownloadTests.Non_https_download_refused`
- [x] http checksum file not fetched -> `DownloadTests.Http_checksum_not_fetched`
- [x] file:// download refused outside tests -> `DownloadTests.Non_https_download_refused`
- [x] unzip flattens the single top folder -> `InstallTests.Unzip_flattens_single_top_folder`
- [x] Add-App: Forgejo URL -> gitea api -> `AddAppTests.Links_are_recognised` (self-hosted Forgejo case)
- [x] Add-App: installed into InstallRoot\name -> `AddAppTests.Install_now_unpacks_into_the_default_folder_and_saves_the_pattern`
- [x] Add-App: AppImage filtered out (single choice, no prompt) -> `AddAppTests.Install_now_unpacks_into_the_default_folder_and_saves_the_pattern`
- [x] Add-App: checksum verified during install -> `AddAppTests.Install_now_checks_the_published_checksum`
- [x] Add-App: version wildcarded in asset pattern -> `AddAppTests.Asset_pattern_wildcards_the_version`
- [x] Add-App: update method zip -> `AddAppTests.Install_now_unpacks_into_the_default_folder_and_saves_the_pattern`
- [x] Add-App parses <url> (each case) -> `AddAppTests.Links_are_recognised`, `AddAppTests.Other_text_is_not_a_link`
- [x] quarantine: names the detection -> `DownloadTests.Quarantine_help`
- [x] quarantine: warns against Allow on device -> `DownloadTests.Quarantine_help`
- [x] quarantine: shows published SHA-256 -> `DownloadTests.Quarantine_help`
- [x] quarantine: VirusTotal opened for that hash -> `DownloadTests.Quarantine_help`
- [x] quarantine: Microsoft form opened -> `DownloadTests.Quarantine_help`
- [x] quarantine: nothing returned to install -> `DownloadTests.Quarantine_help`
- [x] remove: only that app removed -> `AppListTests.Remove_takes_only_that_app (list part; the dialog is covered in PR 9)`
- [x] remove: answering No keeps it -> `SessionTests.Remove_asks_then_drops_the_entry_and_its_cache_but_not_files`
- [x] late quarantine: no crash -> `DownloadTests.Late_quarantine_reported`
- [x] late quarantine: reported as removed -> `DownloadTests.Late_quarantine_reported`
- [x] page link: https opened -> `DownloadTests.Page_link_opened_parsed`
- [x] page link: opened in its checked, parsed form -> `DownloadTests.Page_link_opened_parsed`
- [x] page link: '<url>' not opened, and said so (each case) -> `DownloadTests.Page_link_refused`
- [x] no matching download: UNC page link not opened -> `DownloadTests.Unc_page_not_opened`
- [x] no Start-Process on a page link outside Open-WebPage -> replaced by `DownloadTests.Only_WebPage_opens_links` (only WebPage.cs calls OpenUrl)

### Test-Itch.ps1

- [x] itch: version read -> no longer applies (the game page is not read, X-35)
- [x] itch: exact UTC date read -> no longer applies (the game page is not read, X-35)
- [x] itch: page kept as link -> no longer applies (the game page is not read, X-35)
- [x] itch: prefers the Windows upload -> no longer applies (the game page is not read, X-35)
- [x] itch: asset pattern overrides -> no longer applies (the game page is not read, X-35)
- [x] itch: no version -> file name -> no longer applies (the game page is not read, X-35)
- [x] itch: empty page throws -> no longer applies (the game page is not read, X-35)
- [x] itch: empty page throws (shown as lookup failed) -> no longer applies (the game page is not read, X-35)
- [x] add-app: itch URL -> itch source -> `AddAppTests.Links_are_recognised`, `AddAppTests.Itch_tracks_an_installed_copy`

### Test-Launch.ps1

- [ ] starts with -File from another folder -> no longer applies (PowerShell start-up quirk); replaced by: exe started from another folder finds its data files (PC check, L-01)
- [x] app list created next to the script -> `AppListTests.Missing_list_is_created_empty_with_a_notice`
- [x] empty list shows 0 updates -> `SessionTests.Empty_list_shows_0_updates`

### Test-Launcher.ps1

- [x] installs from a lone download -> `SelfInstallerTests.A_download_with_no_install_installs`
- [x] installs the scripts and the icon -> becomes: installs the exe: `SelfInstallerTests.Install_writes_the_exe_and_marker_and_keeps_user_files`
- [x] records the installed version -> `SelfInstallerTests.Install_writes_the_exe_and_marker_and_keeps_user_files`
- [x] newer download updates the installed copy -> `SelfInstallerTests.A_download_updates_only_an_older_install`
- [x] update keeps your app list and settings -> `SelfInstallerTests.Install_writes_the_exe_and_marker_and_keeps_user_files`
- [x] installed exe is the new one -> `SelfInstallerTests.Install_writes_the_exe_and_marker_and_keeps_user_files`
- [x] older download does not downgrade -> `SelfInstallerTests.A_download_updates_only_an_older_install`, `Without_a_marker_the_installed_exe_version_decides`
- [x] git clone: runs its own scripts, left untouched -> no longer applies (no scripts); replaced by: portable/clone folder runs in place: `SelfInstallerTests.A_portable_copy_runs_in_place_and_installs_nothing`, `A_development_build_always_runs_in_place`
- [x] untouched portable zip: runs in place -> `SelfInstallerTests.A_portable_copy_runs_in_place_and_installs_nothing`, `An_unpacked_v030_portable_zip_runs_in_place`; planted portable files: `Portable_files_in_a_downloads_folder_are_not_trusted`
- [x] planted script ignored, own copy installed -> no longer applies (no scripts are run)
- [x] planted script with a planted marker ignored -> no longer applies (no scripts are run)
- [x] .git file pointing at another repo ignored -> no longer applies (no scripts are run)
- [x] planted .git file ignored, own copy installed -> no longer applies (no scripts are run)
- [x] .git file pointing at a network share ignored -> no longer applies (no scripts are run)
- [x] .git folder without HEAD ignored -> no longer applies (no scripts are run)
- [x] genuine script beside a changed helper not trusted -> no longer applies (no scripts are run)
- [x] installed copy refreshes stale scripts -> becomes: v0.3.0 install upgraded, old scripts removed (I-11): `SelfInstallerTests.Upgrading_a_v030_install_removes_its_scripts`
- [x] launcher without scripts reports an error -> no longer applies

### Test-Lookups.ps1

- [x] itch.io 403 without a saved answer is "site busy", not a GitHub status -> `ReleaseLookupTests.Itch_403_is_site_busy`
- [x] itch.io 403 with a saved answer falls back to it -> `ReleaseLookupTests.Itch_403_falls_back_to_the_saved_answer`
- [x] Codeberg 503 is "site busy" -> `ReleaseLookupTests.Codeberg_503_is_site_busy`
- [x] GitHub 401 is "token rejected" -> `ReleaseLookupTests.GitHub_401_is_token_rejected`
- [x] GitHub lookups still work -> `ReleaseLookupTests.GitHub_lookups_still_work`
- [x] token message shown once for the GitHub app -> `LookupNotesTests.Token_message_once`
- [x] no rate-limit message for an itch.io failure -> `LookupNotesTests.No_rate_limit_message_for_itch`
- [x] site-busy note names itch.io -> `LookupNotesTests.Site_busy_names_itch`
- [x] fallback note says when the saved answer is from -> `LookupNotesTests.Fallback_note_says_when`
- [x] itch.io request looks like a browser and identifies Wintainium -> replaced by `ReleaseSourcesTests.Itch_asks_the_version_check` (X-35)
- [x] itch.io request never carries the GitHub token -> `ReleaseSourcesTests.Itch_request_never_carries_the_token`
- [x] http release address is not requested -> `ReleaseSourcesTests.Http_address_is_not_requested`
- [x] http release address shows "lookup failed" -> `ReleaseLookupTests.Http_address_is_lookup_failed`
- [x] http release address explained -> `LookupNotesTests.Http_address_explained`
- [x] expiry with offset parsed -> `TokenTests.Expiry_with_offset_parsed`
- [x] expiry in UTC parsed -> `TokenTests.Expiry_in_utc_parsed`
- [x] no-scope token accepted and marked safe -> `TokenTests.No_scope_token_accepted`
- [x] token with scopes is flagged, not safe -> `TokenTests.Scoped_token_flagged`
- [x] fine-grained token not treated as safe (permissions unknowable) -> `TokenTests.Fine_grained_not_safe`
- [x] rejected token reported -> `TokenTests.Rejected_token_reported`
- [x] empty token reported -> `TokenTests.Empty_token_reported`
- [x] install folder from settings file -> `SettingsTests.Install_folder_from_settings_file`
- [x] download folder from settings file -> `SettingsTests.Download_folder_from_settings_file`
- [x] command-line option still wins -> becomes: `--data` folder wins over the default: `SessionTests.Options_are_read`; `App.OnStartup` uses `--data` before the exe folder

### Test-Mods.ps1

- [x] mod: added instead of "Nothing was unpacked" -> `AddAppTests.A_data_pack_is_tracked_by_release`
- [x] mod: unpacked with its own folder kept -> `InstallTests.Unzip_flattens_single_top_folder` (only the single top folder goes; the folders inside it stay)
- [x] mod: tracked by the .ips file -> `AddAppTests.A_data_pack_is_tracked_by_release`
- [x] mod: installDir is the install folder -> `AddAppTests.A_data_pack_is_tracked_by_release`
- [x] mod: installedTag recorded -> `AddAppTests.A_data_pack_is_tracked_by_release`
- [x] mod: updates by zip, then page -> `AddAppTests.An_installed_mod_folder_is_tracked_by_release`
- [x] mod: asset pattern matches the next version -> `AddAppTests.Asset_pattern_wildcards_the_version`
- [x] mod: same release is up to date -> `StatusGoldenTests.Every_case_matches_the_PowerShell_answer_except_the_listed_changes` ("Mod same release")
- [x] mod: Installed column shows the release tag -> `StatusGoldenTests.Every_case_matches_the_PowerShell_answer_except_the_listed_changes` ("Mod same release")
- [x] mod: new release flagged UPDATE -> `StatusGoldenTests.Every_case_matches_the_PowerShell_answer_except_the_listed_changes` ("Mod new release")
- [x] mod update: new files in place -> `InstallTests.Mod_update`
- [x] mod update: nothing unpacked into patches\ -> `InstallTests.Mod_update`
- [x] mod update: folder backed up first -> `InstallTests.Mod_update`
- [x] mod update: installedTag saved -> `InstallTests.Mod_update`
- [x] mod update: up to date afterwards -> `InstallTests.Mod_update` (tag saved) with `StatusGoldenTests.Every_case_matches_the_PowerShell_answer_except_the_listed_changes` ("Mod same release")
- [x] mod update cancelled: tag unchanged -> `InstallTests.Mod_update_cancelled`
- [x] mod: Launch opens the folder, does not run the .ips -> `SessionTests.Launch_of_a_mod_opens_its_folder`
- [x] mod: Get-AppFolder returns installDir -> `InstallTests.App_folder_is_installDir`
- [x] existing folder: tracked by release -> `AddAppTests.An_installed_mod_folder_is_tracked_by_release`
- [x] existing folder, unknown release: shows UPDATE -> `AddAppTests.A_mod_folder_not_on_the_latest_release_is_unknown` with `StatusGoldenTests.Every_case_matches_the_PowerShell_answer_except_the_listed_changes` ("Mod unknown release")
- [x] not a mod: refused when no top-level program -> `AddAppTests.Not_a_pack_and_nothing_at_the_top_is_refused`
- [x] plain app: old .exe still flagged UPDATE -> `StatusTests.GhOld_flagged_update`

### Test-Scan.ps1

- [x] itch.io game page recognized -> `ScanTests.Itch_pages`
- [x] itch.io download page keeps the game page -> `ScanTests.Itch_pages`
- [x] itch.io front page is not a game -> `ScanTests.Itch_pages`
- [x] GitHub entry -> `ScanTests.New_entries`
- [x] itch.io entry opens the page -> `ScanTests.New_entries`
- [x] GitLab entry uses the API -> `ScanTests.New_entries`
- [x] Codeberg entry uses the Forgejo API -> `ScanTests.New_entries`
- [x] Android download (.apk) left out -> `ScanTests.Checklist_rules`
- [x] Linux-only download left out -> `ScanTests.Checklist_rules`
- [x] "Don't show again" item left out and counted -> `ScanTests.Checklist_rules`
- [x] candidates carry the key used to hide them -> `ScanTests.Checklist_rules`
- [x] recognized app listed once (not again as a found program) -> `ScanTests.Checklist_rules`
- [x] program from GitHub listed and ticked -> `ScanTests.Checklist_rules`
- [x] program from an itch.io page listed -> `ScanTests.Checklist_rules`
- [x] already tracked repo left out -> `ScanTests.Checklist_rules`
- [x] program of unknown origin left out -> `ScanTests.Checklist_rules`
- [x] download for an installed program not repeated -> `ScanTests.Checklist_rules`
- [x] download with no program found needs Locate, unticked -> `ScanTests.Checklist_rules`
- [x] recognized apps found (PCSX2, Playnite) -> `ScanTests.Full_scan`
- [x] EmuDeck folder read from its settings (Steam ROM Manager) -> `ScanTests.Full_scan`
- [x] tracked app (xemu) left out -> `ScanTests.Full_scan`
- [x] recognized apps are ticked -> `ScanTests.Full_scan`
- [x] entry keeps the portable %APPDATA% path -> `ScanTests.Full_scan`
- [x] without EmuDeck installed, its update method is dropped -> `ScanTests.Full_scan`
- [x] catalog extras kept (launch, hint) -> `ScanTests.Full_scan`
- [x] with EmuDeck installed, updates go through EmuDeck -> `ScanTests.Full_scan`
- [x] Wintainium offered as a ticked entry -> `ScanTests.Self_entry`
- [x] Wintainium entry points at its script when there is no .exe -> no longer applies (there is always an exe)
- [x] Wintainium entry prefers Wintainium.exe -> `ScanTests.Self_entry`
- [x] zip or clone copy updates from the release page -> `ScanTests.Self_entry`
- [x] installed copy updates itself from the verified Wintainium.exe -> `ScanTests.Self_entry`
- [x] hidden recognized app left out -> `ScanTests.Hidden_recognized_app`
- [x] tracked Wintainium not offered again -> `ScanTests.Self_entry`
- [x] console report lists recognized apps -> no longer applies (report dropped)
- [x] console report still writes the CSV -> no longer applies (report dropped)

### Test-SourceDetection.ps1

- [x] github release download -> `ScanTests.Source_detection`
- [x] github releases page referrer -> `ScanTests.Source_detection`
- [x] release-assets host: site only -> `ScanTests.Source_detection`
- [x] raw.githubusercontent repo -> `ScanTests.Source_detection`
- [x] gitlab package file -> `ScanTests.Source_detection`
- [x] forgejo self-hosted -> `ScanTests.Source_detection`
- [x] codeberg -> `ScanTests.Source_detection`
- [x] unknown host with /releases/download/ -> `ScanTests.Source_detection`
- [x] scummvm site is not a code host -> `ScanTests.Source_detection`
- [x] gamebanana is not a code host -> `ScanTests.Source_detection`
- [x] local path ignored -> `ScanTests.Source_detection`
- [x] ssh remote converted -> `ScanTests.Ssh_remote_converted`
- [x] release-assets repo id resolved -> `ScanTests.Source_detection`
- [x] old objects host repo id resolved -> `ScanTests.Source_detection`

### Test-Status.ps1

- [x] GhOld flagged UPDATE -> `StatusTests.GhOld_flagged_update`
- [x] GhNew up to date -> `StatusTests.GhNew_up_to_date`
- [x] Rolling tag uses asset date, UPDATE past 30d grace -> `StatusTests.Rolling_tag_uses_asset_date`
- [x] Pre-release tracked -> `StatusTests.Prerelease_tracked`
- [x] Forgejo/Gitea source resolves -> `StatusTests.Gitea_resolves`
- [x] GitLab source resolves + UPDATE -> `StatusTests.GitLab_resolves`
- [x] Dolphin feed resolves -> `StatusTests.Dolphin_resolves`
- [x] Manual shows check manually -> `StatusTests.Manual_cant_track`
- [x] Missing exe reported -> `StatusTests.Missing_exe_reported`
- [x] 404 shows lookup failed -> `StatusTests.NotFound_lookup_failed`
- [x] 403 shows rate limited -> `StatusTests.Forbidden_rate_limited`
- [x] Wintainium reports its own version, up to date -> `StatusTests.Self_reports_own_version`
- [x] Wintainium flags its own newer release -> `StatusTests.Self_flags_newer_release`
- [x] cache file written -> `ReleaseCacheTests.Cache_round_trips`
- [x] second run served from cache (only failed ones retried) -> `ReleaseLookupTests.Second_run_served_from_cache`

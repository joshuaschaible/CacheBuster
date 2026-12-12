# CacheBuster

**[Download CacheBuster for Windows](https://github.com/joshuaschaible/CacheBuster/releases/latest/download/CacheBuster.exe)** · [All releases](https://github.com/joshuaschaible/CacheBuster/releases)

Review and clear Star Citizen shader caches across LIVE, HOTFIX, PTU and other installs. Save **CacheBuster.exe** in a folder you can write to and open it on 64-bit Windows 10 or 11 with .NET Framework 4.8. It runs under your Windows account. No installer, background service or administrator access is needed.

## Automatic updates

On launch, CacheBuster checks GitHub for the latest tested build from the main branch. If a newer release is available, it downloads in the background. Close the app to install it or click **Restart to update**. If you close before the download finishes, CacheBuster tries again on your next launch.

Use the gear to see the current version, **Check now** or turn off automatic updates. A manual check also downloads any newer version for installation on exit. Turning updates off cancels a pending installation. Scanning and cleaning work offline. Update requests send no game paths, shader files or scan results.

The updater trusts the project's GitHub repository and release workflow. It checks the release publisher, file size, SHA-256 digest and executable identity. It replaces the executable after exit and restores the previous file if verification or restarting fails. Windows builds are unsigned. If the existing executable is read-only, download the latest release into a writable folder.

## Clean up old shaders

1. Exit Star Citizen. Launch CacheBuster or click **Rescan** (F5).
2. Check the tabs for every installed copy, including LIVE, PTU and HOTFIX. Use **Add install** for any missing location. Choose a channel folder, the StarCitizen directory, or its Roberts Space Industries parent. The gear shows detected paths and lets you forget extra search locations.
3. Open **Unassigned**. Only builds with no detected match and no shader file changed in the last 30 calendar days are selected by default. Change the age cutoff if needed. A folder icon opens the exact location in Explorer.
4. Check the folders and choose **Review cleanup**. Confirm the list to move them to the Windows Recycle Bin. Delete the items there later to recover space, or restore them if needed. **Delete permanently** skips recovery and requires an explicit choice.

## Reset an install

Select its tab, check the shader folders you want to reset and choose **Review reset**. Installed caches are never selected automatically. Two channels can use the same cache. In that case the app lists all detected users of the shared branch. Expect temporary stuttering while the game rebuilds shaders.

## What is scanned

CacheBuster checks only recognized sc-alpha version folders under both %LOCALAPPDATA%\Star Citizen and %LOCALAPPDATA%\StarCitizen. It measures the Shaders tree (including any DirectX or Vulkan subfolders) and the separate VulkanShaderCache tree. Sizes use decimal GB and represent file lengths. The latest file change across both folders determines the whole version’s age. Folder timestamps and file access dates are ignored.

It reads build_manifest.id in common install locations on local fixed drives and extra paths you add. Extra search locations are saved in %LOCALAPPDATA%\CacheBuster\installs.txt. If no build matches, or an install has an unreadable branch, the highest version and most recently modified cache are protected as a precaution. An unmatched build may still be used by an undiscovered install. Review your locations before cleanup.

The app skips linked or unreadable cache trees. It rechecks the selected builds and running game before changes. The version folder, GraphicsSettings, crashes, game installation, key bindings and system-wide GPU caches are outside cleanup. Each selected shader directory is treated as cache data including its contents. A locked file or other interruption can leave a partial cleanup. Rescan before retrying.

## Build and checks

Run .\build.ps1 from PowerShell. The script uses the .NET Framework compiler bundled with Windows, generates original artwork and embeds all resources in dist\CacheBuster.exe. Use .\build.ps1 -Test for isolated filesystem and updater tests. Add -Preview for a read-only scan and off-screen renders in .build. The test harness never runs cleanup on a real game directory.

Each push to main runs the Windows release workflow. If the tests pass and the commit is still the branch head, GitHub Actions publishes CacheBuster.exe as v1.1.N using the workflow run number for N. Local builds default to 1.1.0. To test the public download after building with -Test, run .\.build\Tests.exe latest. It saves a verified copy in .build\Release.

Independent community utility. No affiliation with Cloud Imperium Games or Roberts Space Industries.

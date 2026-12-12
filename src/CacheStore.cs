using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CacheBuster
{
    internal sealed class Inventory
    {
        public List<GameInstall> Installs;
        public readonly List<BuildCache> Caches = new List<BuildCache>();
        public readonly List<string> Warnings = new List<string>();
        public bool GameRunning;
    }

    internal sealed class BuildCache
    {
        public string Folder, Branch, Release;
        public Version Number;
        public readonly List<CachePart> Parts = new List<CachePart>();
        public readonly List<GameInstall> Owners = new List<GameInstall>();
        public bool FallbackProtected;
        public long Bytes { get { return Parts.Sum(x => x.Bytes); } }
        public int Count { get { return Parts.Sum(x => x.Files.Count); } }
        public DateTime Modified { get { return Parts.Max(x => x.Modified).ToLocalTime(); } }

        public bool IsOld(int days)
        {
            return Owners.Count == 0 && !FallbackProtected &&
                Modified.Date <= DateTime.Today.AddDays(-days);
        }
        public bool Matches(GameInstall install)
        {
            return Owners.Any(x => Same(x.Folder, install.Folder));
        }
        public static bool Same(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class CachePart
    {
        public string Folder;
        public long Bytes;
        public DateTime Modified;
        public readonly List<FileInfo> Files = new List<FileInfo>();
        public readonly List<DirectoryInfo> Directories = new List<DirectoryInfo>();

        // Retain metadata from enumeration. Refresh would discard the reviewed state.
        public bool Matches(CachePart other)
        {
            if (Folder != other.Folder || Bytes != other.Bytes || Modified != other.Modified ||
                Files.Count != other.Files.Count || Directories.Count != other.Directories.Count) return false;
            var byName = other.Files.ToDictionary(f => f.FullName, StringComparer.Ordinal);
            foreach (var file in Files)
            {
                FileInfo current;
                if (!byName.TryGetValue(file.FullName, out current) ||
                    current.LastWriteTimeUtc != file.LastWriteTimeUtc ||
                    current.Length != file.Length || current.CreationTimeUtc != file.CreationTimeUtc) return false;
            }
            return new HashSet<string>(Directories.Select(x => x.FullName), StringComparer.Ordinal)
                .SetEquals(other.Directories.Select(x => x.FullName));
        }
    }

    internal sealed class CacheStore
    {
        private const string BranchPattern = @"(?<branch>sc-alpha-(?<release>[0-9]+\.[0-9]+(?:\.[0-9]+){0,2}[a-z]?))";
        private static readonly Regex Name = new Regex(@"^(?:starcitizen_\(" + BranchPattern +
            @"\)|" + BranchPattern + @")(?:_[a-z0-9]+_[0-9]+)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly string local;
        private readonly Func<List<GameInstall>> discover;
        private readonly Func<bool> isRunning;

        internal CacheStore(string local, Func<List<GameInstall>> discover, Func<bool> isRunning)
        {
            this.local = local;
            this.discover = discover;
            this.isRunning = isRunning;
        }

        internal static bool GameRunning()
        {
            try
            {
                var processes = Process.GetProcessesByName("StarCitizen");
                foreach (var process in processes) process.Dispose();
                return processes.Length > 0;
            }
            catch { return true; }
        }

        private static void RequireOrdinary(FileSystemInfo item)
        {
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked or missing files and folders are skipped.");
        }

        private static CachePart Inspect(DirectoryInfo folder)
        {
            var part = new CachePart { Folder = folder.FullName };
            var pending = new Stack<DirectoryInfo>();
            pending.Push(folder);
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                RequireOrdinary(dir);
                part.Directories.Add(dir);
                foreach (var entry in dir.EnumerateFileSystemInfos())
                {
                    RequireOrdinary(entry);
                    var child = entry as DirectoryInfo;
                    if (child != null) { pending.Push(child); continue; }
                    var file = (FileInfo)entry;
                    part.Files.Add(file);
                    part.Bytes = checked(part.Bytes + file.Length);
                    if (file.LastWriteTimeUtc > part.Modified) part.Modified = file.LastWriteTimeUtc;
                }
            }
            return part;
        }

        private static BuildCache ReadBuild(DirectoryInfo folder)
        {
            var match = Name.Match(folder.Name);
            if (!match.Success) return null;
            RequireOrdinary(folder);
            var release = match.Groups["release"].Value;
            Version number;
            if (!Version.TryParse(Regex.Replace(release, "[a-zA-Z]$", ""), out number)) return null;
            var build = new BuildCache {
                Folder = folder.FullName, Release = release,
                Number = number, Branch = match.Groups["branch"].Value
            };
            foreach (var dir in folder.EnumerateDirectories())
            {
                if (!BuildCache.Same(dir.Name, "Shaders") &&
                    !BuildCache.Same(dir.Name, "VulkanShaderCache")) continue;
                var part = Inspect(dir);
                if (part.Files.Count > 0) build.Parts.Add(part);
            }
            return build.Parts.Count == 0 ? null : build;
        }

        public Inventory Scan()
        {
            var result = new Inventory { Installs = discover(), GameRunning = isRunning() };
            if (String.IsNullOrEmpty(local) || !Path.IsPathRooted(local))
                throw new IOException("Windows could not locate your Local AppData folder.");
            RequireOrdinary(new DirectoryInfo(local));
            foreach (string name in new[] { "Star Citizen", "StarCitizen" })
            {
                var root = new DirectoryInfo(Path.Combine(local, name));
                try
                {
                    try { File.GetAttributes(root.FullName); }
                    catch (DirectoryNotFoundException) { continue; }
                    catch (FileNotFoundException) { continue; }
                    RequireOrdinary(root);
                    foreach (var dir in root.EnumerateDirectories())
                    {
                        try
                        {
                            var item = ReadBuild(dir);
                            if (item == null) continue;
                            item.Owners.AddRange(result.Installs.Where(i =>
                                String.Equals(i.Branch, item.Branch, StringComparison.OrdinalIgnoreCase)));
                            result.Caches.Add(item);
                        }
                        catch (Exception e) { result.Warnings.Add(dir.Name + " — " + e.Message); }
                    }
                }
                catch (Exception e) { result.Warnings.Add(root.FullName + " — " + e.Message); }
            }

            // When install discovery is inconclusive, retain both likely active builds.
            if (result.Caches.Count != 0 && (!result.Caches.Any(x => x.Owners.Count > 0) ||
                result.Installs.Any(i => String.IsNullOrEmpty(i.Branch))))
            {
                var latest = result.Caches.Max(x => x.Modified);
                var highest = result.Caches.Max(x => x.Number);
                foreach (var item in result.Caches)
                    item.FallbackProtected = item.Modified == latest || item.Number == highest;
            }
            return result;
        }

        private void CheckGame()
        {
            if (isRunning()) throw new IOException("Close Star Citizen before cleaning its shader cache.");
        }

        private void ValidatePath(string path)
        {
            // Re-check each component immediately before touching a directory.
            var cursor = new DirectoryInfo(path);
            for (int i = 0; i < 4; i++)
            {
                RequireOrdinary(cursor);
                if (i < 3) cursor = cursor.Parent;
            }
            if (!BuildCache.Same(cursor.FullName, local))
                throw new IOException("Unexpected cache location.");
        }

        private static void DeleteReviewedFiles(CachePart part)
        {
            foreach (var dir in part.Directories) { dir.Refresh(); RequireOrdinary(dir); }
            foreach (var file in part.Files)
            {
                var current = new FileInfo(file.FullName);
                RequireOrdinary(current);
                if (current.Length != file.Length || current.LastWriteTimeUtc != file.LastWriteTimeUtc)
                    throw new IOException("A shader file changed during cleanup.");
                File.Delete(file.FullName);
            }
            // Never recursively delete a parent or remove files that appeared during cleanup.
            for (int i = part.Directories.Count - 1; i >= 0; i--)
                Directory.Delete(part.Directories[i].FullName, false);
        }

        // Called on an STA worker. Null install means age-based cleanup of unassigned caches.
        internal void Clean(List<BuildCache> reviewed, ICollection<string> selected, int days,
                            GameInstall install, bool permanent, Action<string> recycle)
        {
            if (reviewed.Count == 0 || days < 1) throw new InvalidOperationException("No cache selected.");
            CheckGame();
            var current = Scan();
            var work = new List<CachePart>();
            foreach (var before in reviewed)
            {
                var now = current.Caches.SingleOrDefault(c => c.Folder == before.Folder);
                if (now == null || (install == null ? !now.IsOld(days) : !now.Matches(install)) ||
                    !new HashSet<string>(before.Owners.Select(i => i.Folder), StringComparer.OrdinalIgnoreCase)
                        .SetEquals(now.Owners.Select(i => i.Folder)) ||
                    before.Parts.Count != now.Parts.Count ||
                    !before.Parts.All(part => now.Parts.Any(other => part.Matches(other))))
                    throw new IOException("The cache or its installs changed. Review the updated scan before trying again.");
                work.AddRange(now.Parts.Where(p => selected.Contains(p.Folder)));
            }
            if (work.Count == 0 || work.Count != selected.Count)
                throw new IOException("The folder selection changed. Review your choices again.");
            foreach (var part in work)
            {
                CheckGame();
                ValidatePath(part.Folder);
                if (permanent) DeleteReviewedFiles(part);
                else recycle(part.Folder);
            }
        }
    }
}

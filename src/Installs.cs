using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CacheBuster
{
    internal sealed class GameInstall
    {
        public string Channel, Branch, Folder;
    }

    internal static class Installs
    {
        private static GameInstall Channel(DirectoryInfo folder)
        {
            try
            {
                if (!Regex.IsMatch(folder.Name, @"^[a-zA-Z][a-zA-Z0-9_-]{0,23}$")) return null;
                var manifest = new FileInfo(Path.Combine(folder.FullName, "build_manifest.id"));
                bool binary = File.Exists(Path.Combine(folder.FullName, @"Bin64\StarCitizen.exe"));
                string branch = "";
                if (manifest.Exists && manifest.Length <= 65536)
                {
                    try
                    {
                        var json = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(manifest.FullName));
                        var fields = (Dictionary<string,object>)json["Data"];
                        var name = fields["Branch"] as string;
                        if (name != null && Regex.IsMatch(name,@"^sc-alpha-[a-z0-9.]+$",RegexOptions.IgnoreCase))
                            branch = name;
                    }
                    catch (Exception) { /* A partial download can leave an incomplete manifest. */ }
                }
                if (branch.Length == 0 && !binary) return null;
                return new GameInstall { Channel = folder.Name.ToUpperInvariant(), Folder = folder.FullName, Branch = branch };
            }
            catch (Exception) { return null; }
        }

        internal static List<GameInstall> ReadFolder(string path)
        {
            var list = new List<GameInstall>();
            if (String.IsNullOrWhiteSpace(path)) return list;
            try
            {
                var folder = new DirectoryInfo(path);
                if (!folder.Exists) return list;
                var direct = Channel(folder);
                if (direct != null) list.Add(direct);
                else
                {
                    if (Directory.Exists(Path.Combine(folder.FullName,"StarCitizen")))
                        folder = new DirectoryInfo(Path.Combine(folder.FullName,"StarCitizen"));
                    foreach (var channel in folder.EnumerateDirectories().Take(512))
                    {
                        var found = Channel(channel);
                        if (found != null) list.Add(found);
                    }
                }
            }
            catch (Exception) { /* An unavailable secondary drive must not stop other scans. */ }
            return list;
        }

        internal static List<GameInstall> Discover(string extra)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Roberts Space Industries\StarCitizen"));
            if (!String.IsNullOrEmpty(extra)) paths.Add(extra);
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed) continue;
                foreach (var path in new [] { @"Program Files\Roberts Space Industries\StarCitizen",
                    @"Roberts Space Industries\StarCitizen", @"Games\Roberts Space Industries\StarCitizen",
                    @"Games\StarCitizen", "StarCitizen", @"RSI\StarCitizen" })
                    paths.Add(Path.Combine(drive.Name,path));
            }
            return paths.SelectMany(ReadFolder).ToList();
        }
    }
}

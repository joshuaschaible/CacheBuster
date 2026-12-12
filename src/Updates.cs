using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace CacheBuster
{
    internal sealed class UpdatePackage
    {
        internal Version Version;
        internal string Digest;
        internal int Size;
        internal byte[] Bytes;
        internal string Label { get { return Version.ToString(3); } }
    }

    internal static class Updates
    {
        // Pin the numeric repository identity even if someone reuses the repository name.
        private const string Latest = "https://api.github.com/repositories/1493465973/releases/latest";
        internal const string Releases = "https://github.com/joshuaschaible/CacheBuster/releases";
        private const int MaxSize = 16 * 1024 * 1024;
        private static readonly string Exe = Assembly.GetExecutingAssembly().Location;
        internal static readonly Version Current = Assembly.GetExecutingAssembly().GetName().Version;
        private static readonly string Helpers = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CacheBuster", "Updates");

        private sealed class Author { public string login { get; set; } }
        private sealed class Asset
        {
            public string name { get; set; }
            public string state { get; set; }
            public int size { get; set; }
            public string digest { get; set; }
        }
        private sealed class Release
        {
            public string tag_name { get; set; }
            public string target_commitish { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public Author author { get; set; }
            public Asset[] assets { get; set; }
        }

        internal static UpdatePackage Parse(string json, Version running)
        {
            var release = new JavaScriptSerializer().Deserialize<Release>(json);
            if (release == null || release.draft || release.prerelease || release.author == null ||
                release.author.login != "github-actions[bot]" ||
                !Regex.IsMatch(release.target_commitish ?? "", @"\A[0-9a-f]{40}\z") ||
                !Regex.IsMatch(release.tag_name ?? "", @"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z"))
                throw new InvalidDataException("Unexpected GitHub release metadata.");
            var version = new Version(release.tag_name.Substring(1) + ".0");
            if (version <= running) return null;
            var files = (release.assets ?? new Asset[0]).Where(a => a.name == "CacheBuster.exe").ToArray();
            if (files.Length != 1 || files[0].state != "uploaded" || files[0].size < 1 ||
                files[0].size > MaxSize || !Regex.IsMatch(files[0].digest ?? "", @"\Asha256:[a-f0-9]{64}\z"))
                throw new InvalidDataException("GitHub did not provide a verifiable Windows build.");
            return new UpdatePackage { Version = version, Size = files[0].size, Digest = files[0].digest.Substring(7) };
        }

        private static byte[] Get(string url, int limit)
        {
            var uri = new Uri(url);
            for (int redirects = 0; redirects < 4; redirects++)
            {
                if (uri.Scheme != "https" || !uri.IsDefaultPort ||
                    (uri.Host != "api.github.com" && uri.Host != "github.com" &&
                     uri.Host != "release-assets.githubusercontent.com" && uri.Host != "objects.githubusercontent.com"))
                    throw new InvalidDataException("Unexpected update download location.");
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent = "CacheBuster/" + Current.ToString(3);
                request.AllowAutoRedirect = false;
                request.Timeout = 15000;
                request.ReadWriteTimeout = 15000;
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                    {
                        uri = new Uri(uri, response.Headers["Location"]);
                        continue;
                    }
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
                        throw new InvalidDataException("Unexpected update response.");
                    using (var input = response.GetResponseStream())
                    using (var output = new MemoryStream())
                    {
                        var buffer = new byte[65536];
                        int read;
                        while ((read = input.Read(buffer,0,buffer.Length)) > 0)
                        {
                            if (output.Length + read > limit) throw new InvalidDataException("Update is too large.");
                            output.Write(buffer,0,read);
                        }
                        return output.ToArray();
                    }
                }
            }
            throw new InvalidDataException("Too many download redirects.");
        }

        internal static string Hash(byte[] bytes)
        {
            using (var algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        internal static void VerifyBytes(UpdatePackage package, byte[] bytes)
        {
            if (bytes.Length != package.Size || Hash(bytes) != package.Digest)
                throw new InvalidDataException("Update integrity check failed.");
        }

        internal static UpdatePackage Check(Version running)
        {
            var result = Parse(Encoding.UTF8.GetString(Get(Latest, 256 * 1024)), running);
            if (result == null) return null;
            result.Bytes = Get(Releases + "/download/v" + result.Label + "/CacheBuster.exe", result.Size);
            VerifyBytes(result, result.Bytes);
            return result;
        }

        private static string FileHash(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxSize || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Expected a regular CacheBuster file.");
            return Hash(File.ReadAllBytes(path));
        }

        internal static void VerifyFile(string path, Version expected, string digest)
        {
            if (FileHash(path) != digest) throw new InvalidDataException("The update file has changed.");
            var identity = AssemblyName.GetAssemblyName(path);
            if (identity.Name != "CacheBuster" || identity.Version != expected || expected <= Current)
                throw new InvalidDataException("The update has an unexpected application name or version.");
        }

        private static void Remove(string file)
        {
            try { File.Delete(file); } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }

        internal static void ClearOldHelpers()
        {
            try
            {
                if (!Directory.Exists(Helpers) || (File.GetAttributes(Helpers) & FileAttributes.ReparsePoint) != 0) return;
                foreach (var path in Directory.EnumerateFiles(Helpers, "apply-*.exe"))
                    if (Regex.IsMatch(Path.GetFileName(path), @"\Aapply-[0-9a-f]{32}\.exe\z") &&
                        File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddMinutes(-1)) Remove(path);
            }
            catch (IOException) {} catch (UnauthorizedAccessException) {}
        }

        // Write beside the application so File.Replace stays on a single volume. The running
        // process cannot replace its own image, so a copy of this version waits for it to exit.
        internal static void Schedule(UpdatePackage package, bool restart)
        {
            var id = Guid.NewGuid().ToString("N");
            string staged = Exe + "." + id + ".pending";
            string helper = Path.Combine(Helpers, "apply-" + id + ".exe");
            Directory.CreateDirectory(Helpers);
            if ((File.GetAttributes(Helpers) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Update folder is linked.");
            VerifyBytes(package, package.Bytes);
            using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(package.Bytes,0,package.Bytes.Length);
            try
            {
                VerifyFile(staged,package.Version,package.Digest);
                File.Copy(Exe,helper);
                if (FileHash(helper) != FileHash(Exe)) throw new IOException("Update helper could not be verified.");
                string args = "--apply-update " + Process.GetCurrentProcess().Id + " \"" + Exe + "\" " +
                    package.Version + " " + package.Digest + (restart ? " restart" : " close");
                using (Process.Start(new ProcessStartInfo(helper,args) { UseShellExecute = false })) {}
            }
            catch { Remove(staged); Remove(helper); throw; }
        }

        internal static void Apply(string[] args)
        {
            var match = Regex.Match(Path.GetFileName(Exe), @"\Aapply-([0-9a-f]{32})\.exe\z");
            if (!match.Success || args.Length != 6 ||
                !String.Equals(Path.GetDirectoryName(Exe), Helpers, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid update request.");
            var target = Path.GetFullPath(args[2]);
            if (!target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || FileHash(target) != FileHash(Exe))
                throw new IOException("The installed app changed. Please check for updates again.");
            var staged = target + "." + match.Groups[1].Value + ".pending";
            try
            {
                Process parent = null;
                try { parent = Process.GetProcessById(Int32.Parse(args[1])); }
                catch (ArgumentException) { /* Parent already exited. */ }
                using (parent)
                    if (parent != null && !parent.WaitForExit(30000)) throw new IOException("CacheBuster is still running.");
                Install(target, staged, new Version(args[3]), args[4], FileHash(Exe), delegate {
                    if (args[5] == "restart")
                        using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = false })) {}
                });
            }
            catch (Exception e)
            {
                Remove(staged);
                throw new IOException("Could not install the CacheBuster update. " + e.Message);
            }
        }

        internal static void Install(string target, string staged, Version version, string digest, string previousHash, Action launch)
        {
            VerifyFile(staged, version, digest);
            var backup = staged + ".previous";
            if (FileHash(target) != previousHash) throw new IOException("Another instance already changed the app.");
            File.Replace(staged, target, backup);
            try
            {
                VerifyFile(target, version, digest);
                launch();
            }
            catch
            {
                File.Replace(backup,target,null);
                throw;
            }
            Remove(backup);
        }
    }
}

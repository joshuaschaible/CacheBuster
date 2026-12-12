using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CacheBuster
{
    internal static class Tests
    {
        static int assertions;
        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS  " + label);
            assertions++;
        }

        static void Reject(Action action, string label)
        {
            try { action(); }
            catch (IOException) { Check(true, label); return; }
            throw new Exception("Unexpectedly permitted: " + label);
        }

        static string Sample(string path, string text, int days)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            File.SetLastWriteTime(path, DateTime.Now.AddDays(-days));
            return path;
        }

        static void Fixtures(string root)
        {
            UpdateFixtures(root);
            bool playing = false;
            var installs = new List<GameInstall>();
            var scanner = new CacheStore(root, () => installs, () => playing);
            Check(scanner.Scan().Caches.Count == 0, "Missing cache root is a normal empty result");
            var game = Path.Combine(root, "StarCitizen");
            var user = Path.Combine(root, "Star Citizen");
            foreach (var channel in new[] { "LIVE", "HOTFIX", "PTU" })
                Sample(Path.Combine(game,channel,"build_manifest.id"),
                    "{\"Data\":{\"Branch\":\"sc-alpha-" + (channel == "PTU" ? "5.0.0" : "4.10.0") + "\"}}", 0);
            installs.AddRange(Installs.ReadFolder(game));
            Check(installs.Count == 3, "Three channels discovered, including two on one branch");
            var live = installs.Single(i => i.Channel == "LIVE");
            var old = Path.Combine(user,"starcitizen_(sc-alpha-4.10.2)_cc9wt_0");
            var current = Path.Combine(user,"starcitizen_(sc-alpha-4.10.0)_cc9wt_0");
            var future = Path.Combine(user,"starcitizen_(sc-alpha-5.0.0)_6kj0hb_0");
            var dx = Sample(Path.Combine(old,@"Shaders\D3D11\Temp\pixel.shcb"), "aaaaa", 50);
            var vk = Sample(Path.Combine(old,@"vulkanshadercache\PipelineCache.sca"), "bbbbbbb", 30);
            var settings = Sample(Path.Combine(old,@"GraphicsSettings\GraphicsSettings.json"),"config",0);
            var crash = Sample(Path.Combine(user,@"crashes\Shaders\test.txt"),"ignore",120);
            var notCache = Sample(Path.Combine(old,@"ShadersBackup\private.txt"),"ignore",200);
            var shared = Sample(Path.Combine(current,@"shaders\Vulkan\file.tok"), "live", 100);
            var recent = Sample(Path.Combine(future,@"shaders\temp\a.tok"), "ptu", 1);
            Sample(Path.Combine(game,@"sc-alpha-3.22.0a_yssarb_0\SHADERS\file.tok"),"legacy",100);
            var snapshot = scanner.Scan();
            Check(snapshot.Caches.Count == 4 && snapshot.Warnings.Count == 0, "Current and legacy cache names, both roots, unrelated folders ignored");
            var orphan = snapshot.Caches.Single(c => c.Release == "4.10.2");
            Check(orphan.Parts.Count == 2 && orphan.Bytes == 12 && orphan.Count == 2, "DirectX subtree and Vulkan pipeline counted once");
            Check(orphan.IsOld(30) && !orphan.IsOld(31), "Youngest file gates eligibility for the whole build");
            var installed = snapshot.Caches.Single(c => c.Release == "4.10.0");
            Check(installed.Owners.Count == 2 && !installed.IsOld(1), "Shared LIVE and HOTFIX cache protected despite age");
            var targets = new List<BuildCache> { orphan };
            var dxSelection = new [] { Path.Combine(old, "Shaders") };
            var liveSelection = new [] { Path.Combine(current, "shaders") };
            Reject(() => scanner.Clean(new List<BuildCache>{ installed }, liveSelection, 30,null,true,null), "Unassigned cleanup cannot touch installed cache");
            Reject(() => scanner.Clean(targets, dxSelection, 30,live,true,null), "Reset restricted to selected install");
            Reject(() => scanner.Clean(targets, new [] { old }, 30,null,true,null), "Version root cannot be selected");
            playing = true;
            Reject(() => scanner.Clean(targets,dxSelection,30,null,true,null), "Running game blocks cleanup");
            playing = false;
            File.AppendAllText(dx,"changed");
            Reject(() => scanner.Clean(targets,dxSelection,30,null,true,null), "Changes since review abort cleanup");
            File.SetLastWriteTime(dx,DateTime.Now.AddDays(-50));
            targets[0] = scanner.Scan().Caches.Single(c => c.Release == "4.10.2");
            scanner.Clean(targets,dxSelection,30,null,true,null);
            Check(!File.Exists(dx) && File.Exists(vk) && File.Exists(notCache) && File.Exists(crash) && File.Exists(settings),
                "Permanent deletion is limited to reviewed shader folder, preserving settings and sibling data");
            targets[0] = scanner.Scan().Caches.Single(c => c.Release == "4.10.2");
            var stash = Path.Combine(root,"simulated-bin");
            scanner.Clean(targets, new [] { Path.GetDirectoryName(vk) }, 30,null,false,p => Directory.Move(p,stash));
            Check(File.Exists(Path.Combine(stash,"PipelineCache.sca")) && File.Exists(shared), "Recoverable cleanup routes only selected folder to recycler");
            var noInstalls = new CacheStore(root,() => new List<GameInstall>(),() => false);
            Check(noInstalls.Scan().Caches.Single(c => c.Release == "5.0.0").FallbackProtected, "Missing installs protect likely active cache");
            scanner.Clean(new List<BuildCache>{ installed },liveSelection,30,live,true,null);
            Check(!File.Exists(shared) && File.Exists(recent) && File.Exists(settings) && File.Exists(crash),
                "Explicit shared install reset leaves PTU, graphics settings and crashes intact");
        }

        static void RejectUpdate(Action action, string label)
        {
            try { action(); }
            catch (InvalidDataException) { Check(true,label); return; }
            throw new Exception("Invalid update accepted: " + label);
        }

        static void UpdateFixtures(string root)
        {
            var next = new Version(Updates.Current.Major + 1, 0, 1, 0);
            var name = new AssemblyName("CacheBuster") { Version = next };
            var assembly = AppDomain.CurrentDomain.DefineDynamicAssembly(name,AssemblyBuilderAccess.Save,root);
            assembly.DefineDynamicModule("CacheBuster","CacheBuster.exe");
            assembly.Save("CacheBuster.exe");
            var payload = File.ReadAllBytes(Path.Combine(root,"CacheBuster.exe"));
            string hash = Updates.Hash(payload);
            var json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new {
                tag_name = "v" + next.ToString(3), target_commitish = new string('a',40), author = new { login = "github-actions[bot]" },
                assets = new[] { new { name = "CacheBuster.exe", state = "uploaded", size = payload.Length, digest = "sha256:" + hash } }
            });
            var update = Updates.Parse(json,Updates.Current);
            Check(update.Version == next, "A newer main release is eligible");
            Check(Updates.Parse(json,next) == null && Updates.Parse(json,new Version(9,0,0,0)) == null,
                "Same and older releases cannot replace the app");
            RejectUpdate(() => Updates.Parse(json.Replace("github-actions[bot]","unknown"),Updates.Current),"Unexpected publisher rejected");
            RejectUpdate(() => Updates.Parse(json.Replace("sha256:", "missing:"),Updates.Current),"Missing GitHub digest rejected");
            RejectUpdate(() => Updates.VerifyBytes(update,new byte[payload.Length]),"Corrupt download rejected");
            RejectUpdate(() => Updates.VerifyBytes(update,new byte[1]),"Truncated download rejected");
            var staged = Path.Combine(root,"update.pending");
            var target = Path.Combine(root,"old.exe");
            File.WriteAllBytes(staged,payload);
            File.WriteAllText(target,"old app");
            string previous = Updates.Hash(File.ReadAllBytes(target));
            RejectUpdate(() => Updates.VerifyFile(staged, new Version(8,1,2,0),hash),"Assembly version must match release");
            Reject(() => Updates.Install(target,staged,next,hash,"unrelated",() => {}),"Conflicting update refused");
            Reject(() => Updates.Install(target,staged,next,hash,previous,() => { throw new IOException("simulated launch failure"); }),
                "Launch failure surfaced");
            Check(File.ReadAllText(target) == "old app", "Previous executable restored after launch failure");
            File.WriteAllBytes(staged,payload);
            Updates.Install(target,staged,next,hash,previous,() => {});
            Check(Updates.Hash(File.ReadAllBytes(target)) == hash && !File.Exists(staged + ".previous"),
                "Verified executable installed atomically");
        }

        private static void Latest()
        {
            var release = Updates.Check(new Version(1,0,0,0));
            Check(release != null, "Downloaded a verified build from the public main release");
            var folder = Path.Combine(".build", "Release");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder,"CacheBuster.exe");
            File.WriteAllBytes(file,release.Bytes);
            if (release.Version > Updates.Current) Updates.VerifyFile(file, release.Version, release.Digest);
            Check(AssemblyName.GetAssemblyName(file).Version == release.Version,"Downloaded assembly matches " + release.Label);
        }

        private static void Capture(Screen ui, string name)
        {
            var window = ui.Window;
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => {}));
            var element = (FrameworkElement)window.Content;
            var image = new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(element);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using (var output = File.Create(Path.Combine(".build",name+".png"))) png.Save(output);
        }

        private static void Preview()
        {
            var app = new Application();
            var screen = new Screen();
            var inventory = screen.ReadOnlyScan();
            foreach (var c in inventory.Caches)
                Console.WriteLine("{0} {1} files, {2} bytes, {3}  {4}",c.Release,c.Count,c.Bytes,c.Modified,
                    String.Join("/",c.Owners.Select(i=>i.Channel)));
            foreach (var warning in inventory.Warnings) Console.WriteLine(warning);
            var w = screen.Window;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -30000;
            w.Top = -30000;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            w.Show();
            screen.Display(inventory,null);
            Capture(screen,"Unassigned");
            screen.Part<Button>("Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Capture(screen,"Settings");
            ((Button)screen.Part<StackPanel>("DialogActions").Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (screen.Part<Button>("Review").IsEnabled)
            {
                screen.Part<Button>("Review").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Capture(screen,"Review");
                var cancel = (Button)screen.Part<StackPanel>("DialogActions").Children[0];
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            foreach (var i in inventory.Installs.Take(1))
            {
                screen.Display(inventory,i.Folder);
                Capture(screen,"Active");
                Check(!screen.Part<Button>("Review").IsEnabled,"Installed shaders default to unselected");
                var select = screen.Part<CheckBox>("SelectAll");
                if (select.IsEnabled && !inventory.GameRunning)
                {
                    select.IsChecked = true;
                    select.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    Check(screen.Part<Button>("Review").IsEnabled, "Explicit selection enables reset review");
                    screen.Part<Button>("Review").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Capture(screen,"Reset");
                    ((Button)screen.Part<StackPanel>("DialogActions").Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                w.Width = w.MinWidth;
                w.Height = w.MinHeight;
                Capture(screen,"Compact");
            }
            w.Close();
            app.Shutdown();
        }

        private static void RecycleSmoke()
        {
            var name = "CacheBuster.Test." + Guid.NewGuid().ToString("N");
            var folder = Path.Combine(Path.GetTempPath(),name);
            var marker = Sample(Path.Combine(folder, "test.tok"),name,0);
            try
            {
                RecycleBin.Move(folder);
                Check(!Directory.Exists(folder), "Windows recycled a temporary cache folder");
            }
            finally
            {
                if (!Directory.Exists(folder))
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                    dynamic bin = shell.NameSpace(10);
                    foreach (dynamic item in bin.Items())
                    {
                        if ((string)item.Name != name) continue;
                        item.InvokeVerb("undelete");
                        break;
                    }
                    for (int i=0; i<50 && !File.Exists(marker); i++) System.Threading.Thread.Sleep(100);
                }
                bool restored = File.Exists(marker) && File.ReadAllText(marker) == name;
                if (restored)
                {
                    File.Delete(marker);
                    Directory.Delete(folder,false);
                }
                Check(restored,"Temporary folder recovered with contents intact");
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Program.Paths();
            try
            {
                if (args.Length > 0)
                {
                    if (args[0] == "latest") Latest();
                    else if (args[0] == "recycle") RecycleSmoke();
                    else Preview();
                    return 0;
                }
                var root = Path.Combine(Path.GetTempPath(), "CacheBuster.Test." + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                try { Fixtures(root); }
                finally { Directory.Delete(root,true); }
                Console.WriteLine(assertions + " checks passed.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}

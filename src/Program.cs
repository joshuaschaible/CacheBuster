using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("CacheBuster")]
[assembly: AssemblyProduct("CacheBuster")]
[assembly: AssemblyDescription("Star Citizen shader cache manager")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace CacheBuster
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                Paths();
                if (args.Length > 0 && args[0] == "--apply-update")
                {
                    Updates.Apply(args);
                    return;
                }
                var app = new Application();
                var screen = new Screen();
                screen.Window.ContentRendered += screen.FirstScan;
                app.Run(screen.Window);
            }
            catch (Exception e)
            {
                MessageBox.Show(e.GetBaseException().Message, "CacheBuster", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        internal static void Paths()
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        }
    }

    internal sealed partial class Screen
    {
        public readonly Window Window;
        private readonly string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private readonly string settingsFile;
        private readonly List<string> folders = new List<string>();
        private readonly HashSet<string> selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly CacheStore store;
        private Inventory data;
        private GameInstall active;
        private int days = 30;
        private bool busy, cleaning, dialog;
        private string notice;
        private readonly List<BuildCache> visible = new List<BuildCache>();
        private readonly List<CheckBox> boxes = new List<CheckBox>();

        internal T Part<T>(string name) where T : FrameworkElement { return (T)Window.FindName(name); }
        private Button Btn(string name) { return Part<Button>(name); }
        private TextBlock Txt(string name) { return Part<TextBlock>(name); }
        private Style Theme(string name) { return (Style)Window.FindResource(name); }
        private static Brush Paint(string color) { return (Brush)new BrushConverter().ConvertFromString(color); }
        private static Stream Asset(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }
        private static BitmapFrame Picture(string name)
        {
            using (var stream = Asset(name))
                return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        internal Screen()
        {
            using (var xaml = Asset("Main.xaml")) Window = (Window)XamlReader.Load(xaml);
            Window.Icon = Picture("CacheBuster.ico");
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width - 24);
            Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height - 24);
            Part<Image>("Orbit").Source = Picture("Orbit.png");
            settingsFile = Path.Combine(local, "CacheBuster", "installs.txt");
            try
            {
                if (File.Exists(settingsFile))
                    folders.AddRange(File.ReadAllLines(settingsFile).Where(x => !String.IsNullOrWhiteSpace(x) && Path.IsPathRooted(x)));
            }
            catch { notice = "Could not read saved installs. Check your install paths before cleanup."; }
            store = new CacheStore(local, Discover, CacheStore.GameRunning);
            Btn("Minimize").Click += delegate { Window.WindowState = WindowState.Minimized; };
            Btn("Maximize").Click += delegate {
                Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            Window.StateChanged += delegate {
                bool maximized = Window.WindowState == WindowState.Maximized;
                Btn("Maximize").Content = maximized ? "\uE923" : "\uE922";
                Window.BorderThickness = new Thickness(maximized ? 7 : 0);
            };
            Btn("CloseApp").Click += delegate { Window.Close(); };
            Window.Closing += (s,e) => {
                e.Cancel = cleaning;
                if (!e.Cancel) InstallOnClose();
            };
            Btn("UpdateReady").Click += delegate { RestartForUpdate(); };
            Btn("Rescan").Click += delegate { Scan(); };
            Btn("Settings").Click += delegate { Settings(); };
            Btn("AddInstall").Click += delegate { AddInstall(); };
            Btn("Age").Click += delegate { Ages(); };
            Btn("Review").Click += delegate { Review(); };
            Btn("Warnings").Click += delegate { Message("Scan details", String.Join("\n\n", data.Warnings)); };
            Part<CheckBox>("SelectAll").Click += delegate {
                bool check = Part<CheckBox>("SelectAll").IsChecked == true;
                foreach (var box in boxes.Where(b => b.IsEnabled)) box.IsChecked = check;
                UpdateSelection();
            };
            Window.PreviewKeyDown += (s,e) => {
                if (busy) return;
                if (e.Key == Key.Escape && dialog) { Dismiss(); e.Handled = true; }
                if (!dialog && e.Key == Key.F5) { Scan(); e.Handled = true; }
            };
            Window.SizeChanged += delegate {
                Part<Grid>("Body").RowDefinitions[0].Height =
                    new GridLength(Math.Min(228, Math.Max(120, Window.ActualHeight - 475)));
            };
        }

        private List<GameInstall> Discover()
        {
            var installs = Installs.Discover(null);
            foreach (var folder in folders)
                installs.AddRange(Installs.ReadFolder(folder));
            return installs.GroupBy(i => i.Folder, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .OrderBy(i => i.Channel == "LIVE" ? 0 : i.Channel == "HOTFIX" ? 1 : i.Channel == "PTU" ? 2 : 3)
                .ThenBy(i => i.Channel).ToList();
        }

        internal void FirstScan(object sender, EventArgs args)
        {
            Window.ContentRendered -= FirstScan;
            Scan();
            StartUpdates();
        }

        private void EnableControls()
        {
            Btn("Settings").IsEnabled = Btn("Rescan").IsEnabled = Part<Grid>("Body").IsEnabled = !busy && !dialog;
            Btn("CloseApp").IsEnabled = !cleaning;
            Btn("UpdateReady").IsEnabled = !busy && !dialog;
        }

        private void Scan(Action work = null, string success = null, string selectFolder = null)
        {
            if (busy) return;
            Dismiss();
            busy = true;
            cleaning = work != null;
            EnableControls();
            Part<Border>("Busy").Visibility = Visibility.Visible;
            Txt("BusyLabel").Text = cleaning ? "Checking and removing selected shaders…" : "Scanning Star Citizen caches…";
            string keep = selectFolder ?? (active == null ? null : active.Folder);
            var thread = new Thread(new ThreadStart(delegate {
                string error = null;
                Inventory result;
                if (work != null)
                {
                    try { work(); }
                    catch (Exception e) { error = e.Message; }
                }
                try { result = store.Scan(); }
                catch (Exception e)
                {
                    result = new Inventory { Installs = new List<GameInstall>() };
                    error = (error == null ? "" : error + "\n") + "Scan failed. " + e.Message;
                }
                Window.Dispatcher.BeginInvoke(new Action(delegate {
                    busy = cleaning = false;
                    EnableControls();
                    Part<Border>("Busy").Visibility = Visibility.Collapsed;
                    if (notice != null) { result.Warnings.Add(notice); notice = null; }
                    Display(result, keep);
                    if (error != null) Message(work == null ? "Scan interrupted" : "Cleanup incomplete",
                        error + (work != null ? "\n\nSome folders may already have been removed. Check the new scan before retrying." : ""));
                    else if (success != null) Message("Cleanup complete", success);
                }));
            }));
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        internal Inventory ReadOnlyScan() { return store.Scan(); }
    }
}

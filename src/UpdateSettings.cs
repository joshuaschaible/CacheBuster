using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CacheBuster
{
    internal sealed partial class Screen
    {
        private UpdatePackage pendingUpdate;
        private bool checking, restart, exiting;
        private string updateStatus = "Updates come from the latest tested build on GitHub main.";
        private Button checkButton;
        private TextBlock statusText;
        private int generation;
        private string OptOut { get { return Path.Combine(local, "CacheBuster", "updates-disabled"); } }

        private void StartUpdates()
        {
            Updates.ClearOldHelpers();
            if (!File.Exists(OptOut)) CheckForUpdate();
        }

        private async void CheckForUpdate()
        {
            if (checking || pendingUpdate != null) return;
            int request = ++generation;
            checking = true;
            updateStatus = "Checking GitHub for a newer build…";
            RefreshUpdates();
            try
            {
                var package = await Task.Run(() => Updates.Check(Updates.Current));
                if (request != generation || exiting) return;
                pendingUpdate = package;
                updateStatus = package == null ? "You're up to date." :
                    "Version " + package.Label + " is ready. It will install when you close CacheBuster.";
            }
            catch (Exception e)
            {
                if (request != generation || exiting) return;
                updateStatus = "Update unavailable. " + e.Message;
            }
            finally
            {
                if (request == generation && !exiting) { checking = false; RefreshUpdates(); }
            }
        }

        private void RefreshUpdates()
        {
            Btn("UpdateReady").Visibility = pendingUpdate == null ? Visibility.Collapsed : Visibility.Visible;
            if (statusText == null) return;
            statusText.Text = updateStatus;
            checkButton.Content = pendingUpdate != null ? "Restart to update" : checking ? "Checking…" : "Check now";
            checkButton.IsEnabled = !checking;
        }

        private void UpdateSettings()
        {
            var header = new DockPanel();
            checkButton = new Button { Style = Theme("Outline"), Margin = new Thickness(8,0,3,0) };
            checkButton.Click += delegate {
                if (pendingUpdate != null) RestartForUpdate();
                else CheckForUpdate();
            };
            DockPanel.SetDock(checkButton,Dock.Right);
            header.Children.Add(checkButton);
            header.Children.Add(Text("CacheBuster   v" + Updates.Current.ToString(3),16,"#68F5D2",true));
            Content.Children.Add(header);
            statusText = Note(updateStatus);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-7,0,0,12) };
            var auto = new CheckBox { Style = Theme("Check"), IsChecked = !File.Exists(OptOut) };
            var label = Text("Automatically download updates and install on exit",14,"#E5EDF5");
            System.Windows.Automation.AutomationProperties.SetName(auto,label.Text);
            Action save = delegate {
                try
                {
                    if (auto.IsChecked == true)
                    {
                        if (File.Exists(OptOut)) File.Delete(OptOut);
                        CheckForUpdate();
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(OptOut));
                        File.WriteAllText(OptOut,"Off");
                        generation++;
                        pendingUpdate = null;
                        checking = false;
                        updateStatus = "Automatic updates are off. Check now to get an update manually.";
                        RefreshUpdates();
                    }
                }
                catch (Exception e) { auto.IsChecked = !File.Exists(OptOut); statusText.Text = e.Message; }
            };
            auto.Click += delegate { save(); };
            label.MouseLeftButtonUp += delegate { auto.IsChecked = auto.IsChecked != true; save(); };
            row.Children.Add(auto);
            row.Children.Add(label);
            Content.Children.Add(row);
            RefreshUpdates();
        }

        private void RestartForUpdate()
        {
            if (busy || pendingUpdate == null) return;
            restart = true;
            Window.Close();
        }

        private void InstallOnClose()
        {
            exiting = true;
            if (pendingUpdate == null) return;
            try { Updates.Schedule(pendingUpdate,restart); }
            catch (Exception e)
            {
                MessageBox.Show(Window, "Could not stage the update. The current version is still installed.\n\n" +
                    e.Message + "\n\nRun CacheBuster from a writable folder or download it from " + Updates.Releases,
                    "CacheBuster update", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}

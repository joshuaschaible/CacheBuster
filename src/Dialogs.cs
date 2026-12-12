using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace CacheBuster
{
    internal sealed partial class Screen
    {
        private StackPanel Content { get { return Part<StackPanel>("DialogBody"); } }

        private void Show(string title)
        {
            dialog = true;
            EnableControls();
            Part<Grid>("Shade").Visibility = Visibility.Visible;
            Txt("DialogTitle").Text = title;
            Content.Children.Clear();
            Part<StackPanel>("DialogActions").Children.Clear();
            Part<ScrollViewer>("DialogScroll").ScrollToTop();
        }

        private void Dismiss()
        {
            dialog = false;
            Part<Grid>("Shade").Visibility = Visibility.Collapsed;
            EnableControls();
        }

        private Button Choice(string label, Action action, bool primary = false)
        {
            var b = new Button { Style = Theme(primary ? "Action" : "Outline"), Content = label,
                Height = 39, Padding = new Thickness(15,0,15,0), Margin = new Thickness(10,0,0,0) };
            b.Click += delegate { action(); };
            var actions = Part<StackPanel>("DialogActions");
            actions.Children.Add(b);
            if (actions.Children.Count == 1) b.Focus();
            return b;
        }

        private TextBlock Note(string message, string tint = "#C2D0DF")
        {
            var note = Text(message, 14, tint);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0,4,5,9);
            Content.Children.Add(note);
            return note;
        }

        private void Message(string title, string body)
        {
            Show(title);
            Note(body);
            Choice("Done", Dismiss, true);
        }

        private void Ages()
        {
            Show("Minimum cache age");
            Note("A version qualifies when none of its shader files changed within this many calendar days. File dates can only estimate last use.");
            var row = new WrapPanel();
            Content.Children.Add(row);
            foreach (int value in new[] { 1, 7, 14, 30, 60, 90 })
            {
                var button = new Button { Content = value + (value == 1 ? " day" : " days"), Style = Theme("Outline"),
                    Padding = new Thickness(10,0,10,0), Margin = new Thickness(0,6,6,0) };
                if (value == days) button.Foreground = button.BorderBrush = Paint("#68F5D2");
                button.Click += delegate { days = value; Dismiss(); Display(data,null); };
                row.Children.Add(button);
            }
            Choice("Cancel", Dismiss);
        }

        private void SaveFolders()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
                File.WriteAllLines(settingsFile, folders);
            }
            catch (Exception e) { notice = "Could not save extra install paths. " + e.Message; }
        }

        private void AddInstall()
        {
            using (var picker = new Forms.FolderBrowserDialog {
                Description = "Select the StarCitizen folder, an install channel (LIVE, HOTFIX, PTU), or its Roberts Space Industries parent.",
                ShowNewFolderButton = false, RootFolder = Environment.SpecialFolder.Desktop })
            {
                if (picker.ShowDialog() != Forms.DialogResult.OK) return;
                var found = Installs.ReadFolder(picker.SelectedPath);
                if (found.Count == 0)
                {
                    Message("No install found", "Choose a StarCitizen folder or a channel folder containing build_manifest.id or Bin64\\StarCitizen.exe.");
                    return;
                }
                if (!folders.Contains(picker.SelectedPath, StringComparer.OrdinalIgnoreCase))
                {
                    folders.Add(picker.SelectedPath);
                    SaveFolders();
                }
                Scan(null, null, found.First().Folder);
            }
        }

        private void Settings()
        {
            Show("Settings");
            UpdateSettings();
            Note("Star Citizen installs", "#F2F6FA").FontWeight = FontWeights.SemiBold;
            Note("CacheBuster matches the branch in each build_manifest.id to shader folders in Local AppData. Add any missing installs before cleaning.");
            foreach (var i in data.Installs)
            {
                Note(i.Channel + "    " + (String.IsNullOrEmpty(i.Branch) ? "Unknown branch" : i.Branch), "#68F5D2");
                Note(i.Folder).Margin = new Thickness(0,-6,2,12);
            }
            if (data.Installs.Count == 0) Note("No installs detected.", "#FFD089");
            if (folders.Count > 0) Note("Additional search locations", "#F2F6FA");
            foreach (var path in folders)
            {
                var line = new DockPanel { Margin = new Thickness(0,4,0,6) };
                var button = new Button { Content = "Forget", Style = Theme("Outline"), ToolTip = "Stop scanning this path. No files will be removed." };
                button.Click += delegate { folders.Remove(path); SaveFolders(); Scan(); };
                DockPanel.SetDock(button, Dock.Right);
                line.Children.Add(button);
                var field = Text(path,13,"#BBCCDD");
                field.TextWrapping = TextWrapping.Wrap;
                line.Children.Add(field);
                Content.Children.Add(line);
            }
            Note("Only Shaders and VulkanShaderCache are included. Graphics settings, game files and system-wide driver caches stay in place.");
            Choice("Close", Dismiss);
            Choice("Add install", AddInstall, true);
        }

        private void Review()
        {
            if (selected.Count == 0 || data.GameRunning) return;
            var install = active;
            var paths = selected.ToList();
            var builds = visible.Where(b => b.Parts.Any(p => paths.Contains(p.Folder))).ToList();
            string size = Txt("SelectedSize").Text;
            Show(install == null ? "Review cleanup" : "Reset " + install.Channel + " shaders?");
            Note(size + " in " + paths.Count + (paths.Count == 1 ? " folder" : " folders"), "#68F5D2");
            if (install == null)
                Note("No detected install matches these versions. Check for missing installs before continuing.");
            else
                Note("Star Citizen will rebuild these shaders. You may see longer loading times or stuttering while they compile.", "#FFD089");
            foreach (var build in builds)
            {
                if (build.Owners.Count > 1)
                    Note("Shared cache. This reset affects " + String.Join(", ", build.Owners.Select(i => i.Channel + " (" + i.Folder + ")")) + ".", "#FFD089");
                Note(build.Folder, "#F1F6FB").FontSize = 13;
                foreach (var part in build.Parts.Where(p => paths.Contains(p.Folder)))
                {
                    var detail = Note(Path.GetFileName(part.Folder) + "     " + Size(part.Bytes));
                    detail.Margin = new Thickness(15,0,0,5);
                    detail.FontSize = 13;
                }
            }
            var permanent = new CheckBox { Style = Theme("Check") };
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-7,12,0,0) };
            line.Children.Add(permanent);
            var label = Text("Delete permanently",14,"#E5EDF5", true);
            label.MouseLeftButtonUp += delegate { permanent.IsChecked = permanent.IsChecked != true; };
            line.Children.Add(label);
            System.Windows.Automation.AutomationProperties.SetName(permanent, label.Text);
            Content.Children.Add(line);
            var how = Note("Files go to the Recycle Bin. Empty it later to free disk space.");
            Choice("Cancel", Dismiss);
            var confirm = Choice("Move to Recycle Bin", delegate {
                bool erase = permanent.IsChecked == true;
                Scan(() => store.Clean(builds,paths,days,install,erase,RecycleBin.Move),
                    erase ? "Permanently removed " + size + " of shader files." :
                    "Moved " + size + " to the Recycle Bin. Empty it when you’re ready to free disk space.");
            }, true);
            permanent.Checked += delegate {
                how.Text = "This cannot be undone. Only the listed shader folders will be deleted.";
                how.Foreground = confirm.Background = Paint("#FF9B8D");
                confirm.Content = "Delete permanently";
            };
            permanent.Unchecked += delegate {
                how.Text = "Files go to the Recycle Bin. Empty it later to free disk space.";
                how.Foreground = Paint("#C2D0DF");
                confirm.Background = Paint("#68F5D2");
                confirm.Content = "Move to Recycle Bin";
            };
        }
    }
}

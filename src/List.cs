using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CacheBuster
{
    internal sealed partial class Screen
    {
        internal static string Size(long bytes)
        {
            var suffix = new[] { "B", "KB", "MB", "GB", "TB" };
            int unit = 0;
            double value = bytes;
            while (value >= 1000 && unit < suffix.Length - 1) { value /= 1000; unit++; }
            return value.ToString(unit == 0 ? "0" : "0.##") + " " + suffix[unit];
        }

        private static TextBlock Text(string value, double size, string color, bool bold = false)
        {
            return new TextBlock { Text = value, FontSize = size, Foreground = Paint(color),
                VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        }

        private TextBlock Icon(string glyph, double size, string color)
        {
            var result = Text(glyph, size, color);
            result.Style = Theme("Glyph");
            return result;
        }

        private void Tab(GameInstall install)
        {
            bool current = install == active;
            string label = install == null ? "Unassigned" : install.Channel;
            if (install != null && data.Installs.Count(i => i.Channel == label) > 1)
                label += "  " + (data.Installs.Where(i => i.Channel == label).ToList().IndexOf(install) + 1);
            var body = new StackPanel { Orientation = Orientation.Horizontal };
            var tint = current ? "#68F5D2" : "#A2B2C5";
            var symbol = Icon(install == null ? "\uE7B8" : "\uE7FC", 15, tint);
            symbol.Margin = new Thickness(0, 1, 8, 0);
            body.Children.Add(symbol);
            body.Children.Add(Text(label, 14, tint, true));
            var button = new Button { Content = body, ToolTip = install == null ?
                "Caches with no detected install" : install.Folder + "\n" + install.Branch,
                Style = Theme("Base"), Height = 43, Padding = new Thickness(13,0,13,0) };
            button.Click += delegate { if (!current) Display(data, install == null ? null : install.Folder); };
            Part<WrapPanel>("Tabs").Children.Add(new Border {
                BorderThickness = new Thickness(0,0,0,2), Padding = new Thickness(0,4,0,2),
                Margin = new Thickness(0,0,10,0), BorderBrush = current ? Paint(tint) : Brushes.Transparent, Child = button });
        }

        internal void Display(Inventory inventory, string installPath)
        {
            data = inventory;
            active = data.Installs.FirstOrDefault(i => BuildCache.Same(i.Folder, installPath));
            selected.Clear();
            boxes.Clear();
            visible.Clear();
            Part<WrapPanel>("Tabs").Children.Clear();
            Tab(null);
            foreach (var install in data.Installs) Tab(install);
            Part<StackPanel>("Rows").Children.Clear();
            Part<ScrollViewer>("RowScroll").ScrollToTop();
            visible.AddRange(data.Caches.Where(c => active == null ? c.Owners.Count == 0 : c.Matches(active))
                .OrderBy(c => c.Modified));
            bool unassigned = active == null;
            long total = data.Caches.Sum(c => c.Bytes);
            long portion = visible.Where(c => !unassigned || c.IsOld(days)).Sum(c => c.Bytes);
            Txt("Metric").Text = Size(portion);
            Txt("MetricLabel").Text = unassigned ? "reclaimable" : "in " + active.Channel;
            Part<Border>("Meter").Width = total == 0 ? 0 : 369.0 * portion / total;
            int included = visible.Where(c => !unassigned || c.IsOld(days)).Sum(c => c.Parts.Count);
            Txt("Legend").Text = included + (included == 1 ? " folder" : " folders") + (unassigned ? " eligible" : " in this install");
            Txt("Remaining").Text = Size(total) + " total cache";
            Txt("SectionTitle").Text = unassigned ? "Unassigned caches" : active.Channel + " shader cache";
            Txt("InstallPath").Text = unassigned ? "" : active.Folder;
            Txt("InstallPath").ToolTip = unassigned ? null : active.Folder;
            Txt("FolderCount").Text = visible.Sum(c => c.Parts.Count).ToString();
            Btn("Age").Visibility = unassigned ? Visibility.Visible : Visibility.Collapsed;
            Txt("AgeLabel").Text = days + "+ days old";
            foreach (var build in visible)
                foreach (var part in build.Parts.OrderBy(p => p.Folder)) Row(build, part);
            Txt("Empty").Text = visible.Count != 0 ? "" : unassigned ?
                (total == 0 ? "No Star Citizen shader files found in Local AppData." : "All shader caches match an installed version.") :
                String.IsNullOrEmpty(active.Branch) ? "Could not read the install’s build manifest. No cache can be matched." :
                "No shader files found for " + active.Branch + ".";
            Btn("Warnings").Visibility = data.Warnings.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            string hint;
            if (data.GameRunning) hint = "Close Star Citizen, then rescan to enable cleanup.";
            else if (unassigned && visible.Any(c => c.FallbackProtected))
                hint = "Install detection is incomplete. The newest and most recently modified caches are protected.";
            else if (unassigned) hint = "Unassigned caches are eligible after " + days + " days without file changes.";
            else if (visible.Any(c => c.Owners.Count > 1)) hint = "Shared with " +
                String.Join(", ", visible.SelectMany(c => c.Owners).Where(i => i != active).Select(i => i.Channel).Distinct()) +
                ". Resetting these folders affects every install using this build.";
            else hint = "Reset only if needed. Star Citizen will rebuild removed shaders the next time you play.";
            Txt("Hint").Text = hint;
            Txt("Hint").Foreground = Paint(data.GameRunning || visible.Any(c => c.Owners.Count > 1) ? "#FFD089" : "#A0B2C6");
            Txt("ReviewText").Text = unassigned ? "Review cleanup" : "Review reset";
            UpdateSelection();
        }

        private static void AddCell(Grid row, int column, FrameworkElement contents)
        {
            Grid.SetColumn(contents, column);
            row.Children.Add(contents);
        }

        private void Row(BuildCache build, CachePart part)
        {
            bool eligible = active != null || build.IsOld(days);
            bool vulkan = BuildCache.Same(Path.GetFileName(part.Folder), "VulkanShaderCache");
            var row = new Grid { Margin = new Thickness(10,0,0,0), Height = 64 };
            foreach (var col in Part<Grid>("Columns").ColumnDefinitions)
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = col.Width });
            var border = new Border { Child = row, BorderBrush = Paint("#202E3B"), BorderThickness = new Thickness(0,0,0,1) };
            Part<StackPanel>("Rows").Children.Add(border);
            var box = new CheckBox { Style = Theme("Check"), IsEnabled = eligible, HorizontalAlignment = HorizontalAlignment.Left,
                Tag = part, IsChecked = eligible && active == null };
            System.Windows.Automation.AutomationProperties.SetName(box, build.Release + " " + Path.GetFileName(part.Folder));
            boxes.Add(box);
            if (eligible) AddCell(row, 0, box);
            else
            {
                var glyph = Icon(build.FallbackProtected ? "\uE72E" : "\uE823", 15, "#8B9EB3");
                glyph.Margin = new Thickness(9,0,0,0);
                glyph.ToolTip = build.FallbackProtected ? "Protected until the install is identified" : "This version was modified recently";
                AddCell(row, 0, glyph);
            }
            Action shade = () => border.Background = Paint(box.IsChecked == true ? "#101F27" : "#101822");
            shade();
            box.Checked += delegate { shade(); };
            box.Unchecked += delegate { shade(); };
            box.Click += delegate { UpdateSelection(); };
            var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8),
                Background = Paint(vulkan ? "#2C2840" : "#173346"), Margin = new Thickness(0,0,12,0) };
            var tileIcon = Icon(vulkan ? "\uE950" : "\uE943", 17, vulkan ? "#C0A6FF" : "#83D1FF");
            tileIcon.HorizontalAlignment = HorizontalAlignment.Center;
            tile.Child = tileIcon;
            title.Children.Add(tile);
            var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            detail.Children.Add(Text(vulkan ? "Vulkan pipeline" : "Shaders", 14, "#F1F6FB", true));
            var count = Text(part.Files.Count.ToString("N0") + (part.Files.Count == 1 ? " file" : " files"), 12, "#95A8BD");
            count.Margin = new Thickness(0,2,0,0);
            detail.Children.Add(count);
            title.Children.Add(detail);
            title.ToolTip = part.Folder;
            AddCell(row, 1, title);
            var version = Text(build.Release, 14, "#D3DDE9", true);
            version.ToolTip = Path.GetFileName(build.Folder);
            AddCell(row, 2, version);
            var date = Text(part.Modified.ToLocalTime().ToString("MMM d, yyyy"), 14, "#B4C4D5");
            date.ToolTip = "Last file change in this build: " + build.Modified.ToString("g");
            AddCell(row, 3, date);
            AddCell(row, 4, Text(Size(part.Bytes), 14, "#ECF3FA", true));
            var open = new Button { Style = Theme("Base"), Content = Icon("\uE8DA", 16, "#9DB2C6"),
                Width = 38, Height = 34, Padding = new Thickness(4), ToolTip = "Open in File Explorer\n" + part.Folder };
            open.Click += delegate {
                try
                {
                    if (!Directory.Exists(part.Folder)) throw new DirectoryNotFoundException("Folder no longer exists. Rescan to refresh the list.");
                    Process.Start("explorer.exe", "\"" + part.Folder + "\"");
                }
                catch (Exception e) { Message("Cannot open folder", e.Message); }
            };
            AddCell(row, 5, open);
            if (eligible)
            {
                border.Cursor = Cursors.Hand;
                border.MouseLeftButtonUp += delegate {
                    box.IsChecked = box.IsChecked != true;
                    UpdateSelection();
                };
                border.MouseEnter += delegate { border.Background = Paint("#192D37"); };
                border.MouseLeave += delegate { shade(); };
            }
        }

        private void UpdateSelection()
        {
            selected.Clear();
            long size = 0;
            foreach (var box in boxes.Where(b => b.IsChecked == true && b.IsEnabled))
            {
                var part = (CachePart)box.Tag;
                selected.Add(part.Folder);
                size += part.Bytes;
            }
            int count = selected.Count;
            int eligible = boxes.Count(b => b.IsEnabled);
            Part<CheckBox>("SelectAll").IsEnabled = eligible > 0;
            Part<CheckBox>("SelectAll").IsChecked = count > 0 && count == eligible;
            Txt("SelectedSize").Text = Size(size);
            Txt("SelectedCount").Text = count + (count == 1 ? " folder selected" : " folders selected");
            Btn("Review").IsEnabled = count > 0 && !data.GameRunning;
        }
    }
}

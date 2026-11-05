using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        private static readonly string[] PreferredTweakCategories = {
            "Game", "CPU & Power", "Memory", "Input", "Recording", "Apps", "Services"
        };

        private static string[] TweakCategories()
        {
            var available = TweakCatalog.Options.Select(option => option.Category).Distinct().ToArray();
            return PreferredTweakCategories.Where(available.Contains)
                .Concat(available.Where(category => !PreferredTweakCategories.Contains(category)))
                .Concat(new[] { "All", "Selected" }).ToArray();
        }

        private TabControl CreateTweakTabs(string selected, string tag, Action<string> change)
        {
            var tabs = new TabControl { Tag = tag, Background = Brush("#000000"), BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4) };
            AutomationProperties.SetName(tabs, tag == "tweak-tabs" ? "Tweak categories" : "Automatic mode tweak categories");
            foreach (string category in TweakCategories())
            {
                var item = new TabItem { Header = category, Tag = category, ToolTip = category == "All" ? "Every tweak category" : category == "Selected" ? "Currently selected tweaks" : category + " tweaks" };
                AutomationProperties.SetName(item, category + " tweaks"); tabs.Items.Add(item);
            }
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().FirstOrDefault(item => String.Equals((string)item.Tag, selected, StringComparison.Ordinal)) ?? tabs.Items[0];
            tabs.SelectionChanged += (sender, args) => {
                if (args.Source != tabs) return;
                var item = tabs.SelectedItem as TabItem;
                if (item != null) change((string)item.Tag);
            };
            return tabs;
        }

        private static void UpdateTweakTabCounts(TabControl tabs, Preferences options)
        {
            foreach (var item in tabs.Items.Cast<TabItem>())
            {
                string category = (string)item.Tag;
                int count = category == "All" ? TweakCatalog.Options.Count : category == "Selected" ? TweakCatalog.Options.Count(option => option.Read(options)) : TweakCatalog.Options.Count(option => option.Category == category);
                item.Header = category + " (" + count + ")";
            }
        }
    }
}

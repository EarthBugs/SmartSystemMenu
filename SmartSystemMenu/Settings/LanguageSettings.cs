using System.Collections.Generic;

namespace SmartSystemMenu.Settings
{
    public class LanguageSettings
    {
        public Dictionary<string, string> Items { get; set; } = new();

        public string GetValue(string name) => GetValue(name, string.Empty);

        public string GetValue(string name, string fallback) => Items.TryGetValue(name, out var value) ? value : fallback;
    }
}

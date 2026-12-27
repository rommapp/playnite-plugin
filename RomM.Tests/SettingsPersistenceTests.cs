using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RomM.Tests
{
    /// <summary>
    /// SettingsViewModel copies each saved setting over by hand when Playnite starts, and one missing
    /// from that list silently reverts to its default on every restart. The class is WPF, so it cannot
    /// be compiled into this project; its source is checked instead.
    /// </summary>
    public class SettingsPersistenceTests
    {
        // Written when a device is paired, but never read.
        private static readonly string[] NeverRead = { "RomMDeviceID" };

        [Fact]
        public void Every_saved_setting_is_loaded_back()
        {
            var source = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Declarations", "Settings.cs.txt"));

            var saved = Regex.Matches(source, @"(?m)(?<!\[JsonIgnore\]\s*)^ {8}public (?!static|class)[\w<>]+ (\w+)\s*(?:\{ get; set; \}|\r?$)")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .Except(NeverRead)
                .ToList();
            var loaded = Regex.Matches(source, @"(\w+) = savedSettings\.\1;")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .ToList();

            // Guards the pattern itself: one property of each declaration style.
            Assert.Contains("RomMHost", saved);
            Assert.Contains("MergeRevisions", saved);
            Assert.Empty(saved.Except(loaded));
        }
    }
}

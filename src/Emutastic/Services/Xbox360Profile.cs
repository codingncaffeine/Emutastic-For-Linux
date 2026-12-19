using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace Emutastic.Services
{
    /// <summary>
    /// Player 1's Xbox 360 profile name (gamertag). The core signs a profile of that name in before each game; games
    /// show it on high scores, leaderboards and saves. Emutastic asks for it before the first Xbox 360 game.
    /// </summary>
    public static class Xbox360Profile
    {
        public const string ConsoleName = "Xbox 360";
        public const int MaxLength = 15;

        // The console's own rule, as the core checks it (Xenia's ProfileManager::IsGamertagValid): a letter first,
        // then letters and digits, with single spaces between words.
        private static readonly Regex Pattern = new(@"^[A-Za-z][A-Za-z0-9]*( [A-Za-z0-9]+)*$", RegexOptions.CultureInvariant);

        /// <summary>Why <paramref name="name"/> cannot be a profile name, or null when it can.</summary>
        public static string? Problem(string? name)
        {
            if (string.IsNullOrEmpty(name)) return "Enter a name.";
            if (name.Length > MaxLength) return $"Use at most {MaxLength} characters.";
            if (!char.IsAsciiLetter(name[0])) return "Start with a letter.";
            if (name.EndsWith(' ')) return "Remove the space at the end.";
            if (name.Contains("  ")) return "Use single spaces between words.";
            if (!Pattern.IsMatch(name)) return "Use only letters, numbers and spaces.";
            return null;
        }

        /// <summary>The saved name, or "" before the player chose one.</summary>
        public static string Current =>
            App.Configuration?.GetEmulatorConfiguration().Xbox360ProfileName ?? "";

        /// <summary>
        /// Saves the name to disk at once (not the usual delayed save): the game process that starts next reads it
        /// from the settings file.
        /// </summary>
        public static async Task SaveAsync(string name)
        {
            if (App.Configuration == null) return;
            var cfg = App.Configuration.GetEmulatorConfiguration();
            cfg.Xbox360ProfileName = name;
            App.Configuration.SetEmulatorConfiguration(cfg);
            await App.Configuration.SaveAsync();
        }

        /// <summary>
        /// Before an Xbox 360 game starts: asks for the profile name when none is saved yet. False when the player
        /// closed the dialog (the game does not start). Other consoles pass straight through.
        /// </summary>
        public static async Task<bool> EnsureNameAsync(string? console, Window owner)
        {
            if (console != ConsoleName || Problem(Current) == null) return true;
            var chosen = await new Views.Xbox360ProfileDialog(Current, firstTime: true).ShowDialog<string?>(owner);
            if (chosen == null) return false;
            await SaveAsync(chosen);
            return true;
        }
    }
}

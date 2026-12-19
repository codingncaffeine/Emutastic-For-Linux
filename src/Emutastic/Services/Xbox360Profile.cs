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
        /// Before an Xbox 360 game starts. The first time, offers the copy from a standalone Xenia; then, with no
        /// profile name saved yet, takes the copied profile's, or asks for one. False when the player closed the name
        /// dialog (the game does not start). Other consoles pass straight through.
        /// </summary>
        public static async Task<bool> EnsureNameAsync(string? console, Window owner)
        {
            if (console != ConsoleName) return true;
            string? imported = null;
            if (App.Configuration?.GetEmulatorConfiguration().Xbox360XeniaImportOffered == false)
                imported = await OfferXeniaImportAsync(owner, fromPreferences: false);
            if (Problem(Current) == null) return true;
            if (imported != null)
            {
                await SaveAsync(imported);
                return true;
            }
            var chosen = await new Views.Xbox360ProfileDialog(Current, firstTime: true).ShowDialog<string?>(owner);
            if (chosen == null) return false;
            await SaveAsync(chosen);
            return true;
        }

        /// <summary>
        /// Offers the copy from a standalone Xenia (Xbox360XeniaImport) and runs it. Returns the copied profile's
        /// name (the one the core signs in as player 1) when the profiles are in Emutastic's folder afterwards, else
        /// null. Before a game it is offered once (and only when there is something to copy); from Preferences it
        /// also says when there is nothing to copy.
        /// </summary>
        public static async Task<string?> OfferXeniaImportAsync(Window owner, bool fromPreferences)
        {
            if (App.Configuration != null && !App.Configuration.GetEmulatorConfiguration().Xbox360XeniaImportOffered)
            {
                var cfg = App.Configuration.GetEmulatorConfiguration();
                cfg.Xbox360XeniaImportOffered = true;
                App.Configuration.SetEmulatorConfiguration(cfg);
                await App.Configuration.SaveAsync();
            }
            string? source = Xbox360XeniaImport.XeniaContentFolder();
            if (source == null)
            {
                if (fromPreferences)
                    await new Views.ConfirmDialog("Copy from Xenia",
                        "No Xenia data was found (Xenia keeps it in ~/.local/share/Xenia).", "OK", infoOnly: true)
                        .ShowDialog<bool>(owner);
                return null;
            }
            string? core = App.Configuration == null ? null : new CoreManager(App.Configuration).GetCorePath(ConsoleName);
            var plan = await Task.Run(() => Xbox360XeniaImport.Survey(source, Xbox360XeniaImport.EmutasticContentFolder(), core));
            if (!plan.HasWork)
            {
                if (fromPreferences)
                    await new Views.ConfirmDialog("Copy from Xenia",
                        "Everything from Xenia is already in Emutastic.", "OK", infoOnly: true).ShowDialog<bool>(owner);
                return Xbox360XeniaImport.NameFrom(plan);
            }
            bool copied = await new Views.Xbox360ImportDialog(plan).ShowDialog<bool>(owner);
            return copied ? Xbox360XeniaImport.NameFrom(plan) : null;
        }
    }
}

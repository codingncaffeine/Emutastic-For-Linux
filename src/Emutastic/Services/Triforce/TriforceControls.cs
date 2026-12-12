using System;
using System.Collections.Generic;
using System.Linq;

namespace Emutastic.Services.Triforce
{
    /// <summary>
    /// The arcade cabinet switches a Triforce game reads, as rows of each player's GameCube
    /// controls (Preferences → Controls). dolphin_libretro reads them from RetroPad buttons
    /// a GameCube pad does not have (DolphinLibretro/Input.cpp): Coin = Select, Test = L,
    /// Service = L3 and R3 together. Each row binds one control or a combination of two,
    /// stored like the FRONTEND chords: controller "4" or "7+6" (panel raw ids), keyboard
    /// "D5" or "LeftShift+D5" (Avalonia key names). An empty row plays its default.
    /// </summary>
    public static class TriforceControls
    {
        public const string Coin = "Coin";
        public const string Test = "Test";
        public const string Service = "Service";
        public static readonly string[] Rows = { Coin, Test, Service };

        /// <summary>Whether a button row is a cabinet switch. Only GameCube has them: the Arcade
        /// controls have a Coin row of their own, an ordinary button.</summary>
        public static bool IsRow(string? console, string? name)
            => console == "GameCube" && name != null && Rows.Contains(name, StringComparer.OrdinalIgnoreCase);

        // Panel raw ids (SDL gamepad buttons): 4 Back, 6 Start, 7 L3, 8 R3.
        // Test is a combination so a stray press mid-race cannot open the operator menu.
        public static string DefaultController(string row) => row switch
        {
            Coin => "4",
            Test => "7+6",
            Service => "7+8",
            _ => "",
        };

        // MAME's cabinet keys: 5 coin, F2 test, 9 service.
        public static string DefaultKeyboard(string row) => row switch
        {
            Coin => "D5",
            Test => "F2",
            Service => "D9",
            _ => "",
        };

        /// <summary>The RetroPad buttons a held row presses in the core.</summary>
        public static uint[] Targets(string row) => row switch
        {
            Coin => new[] { LibretroInput.JOYPAD_SELECT },
            Test => new[] { LibretroInput.JOYPAD_L },
            Service => new[] { LibretroInput.JOYPAD_L3, LibretroInput.JOYPAD_R3 },
            _ => Array.Empty<uint>(),
        };

        /// <summary>
        /// The operator menu's controls, for the read-only reference under the rows. Every Triforce
        /// menu, down to a game's own settings, reads only these two switches: Service steps to the
        /// next line (wrapping to the top), Test opens or changes the line; a menu is left through its
        /// EXIT line. (Some game test screens read the cabinet's wheel or buttons instead; their
        /// footer says so.)
        /// </summary>
        public static readonly (string Action, string Row, string? Fixed)[] MenuReference =
        {
            ("Next line", Service, null),
            ("Select / change", Test, null),
            ("Back", Test, "EXIT line, then Test"),
        };

        /// <summary>One line under the section heading, and per-row help.</summary>
        public const string Caption = "Arcade cabinet switches, used only by Triforce games.";
        public static string Help(string row) => row switch
        {
            Coin => "Inserts a coin.",
            Test => "Opens the operator test menu (needs the SegaBoot file in System Files); in the menu, selects the highlighted line.",
            Service => "In the operator menu, moves to the next line (it wraps from the bottom to the top). During play, adds a service credit.",
            _ => "",
        };

        /// <summary>Controller ids in a stored identifier ("4" or "7+6"); empty when malformed.</summary>
        public static int[] ParseController(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return Array.Empty<int>();
            var parts = id.Split('+');
            var ids = new List<int>();
            foreach (var p in parts)
            {
                if (!int.TryParse(p.Trim(), out int v) || v < 0) return Array.Empty<int>();
                ids.Add(v);
            }
            return ids.Count is 1 or 2 ? ids.ToArray() : Array.Empty<int>();
        }

        /// <summary>Key names in a stored identifier ("D5" or "LeftShift+D5").</summary>
        public static string[] ParseKeyboard(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return Array.Empty<string>();
            var parts = id.Split('+').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            return parts.Length is 1 or 2 ? parts : Array.Empty<string>();
        }

        /// <summary>A pad control's name as the Controls panel shows it.</summary>
        public static string PadName(int raw) => raw switch
        {
            0 => "A", 1 => "B", 2 => "X", 3 => "Y", 4 => "Back", 5 => "Guide", 6 => "Start",
            7 => "L3", 8 => "R3", 9 => "LB", 10 => "RB",
            11 => "D-Pad ↑", 12 => "D-Pad ↓", 13 => "D-Pad ←", 14 => "D-Pad →",
            100 => "L2", 101 => "R2",
            110 => "L-Stick ←", 111 => "L-Stick →", 112 => "L-Stick ↑", 113 => "L-Stick ↓",
            114 => "R-Stick ←", 115 => "R-Stick →", 116 => "R-Stick ↑", 117 => "R-Stick ↓",
            _ => $"Button {raw}",
        };

        public static string DescribeController(string? id)
            => string.Join(" + ", ParseController(id).Select(PadName));

        public static string DescribeKeyboard(string? id)
            => string.Join(" + ", ParseKeyboard(id).Select(k => k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1]) ? k[1].ToString() : k));
    }
}

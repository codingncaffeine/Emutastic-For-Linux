using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Emutastic.Services.ConsoleHandlers
{
    /// <summary>
    /// Handler for the Xbox 360 (Xenia for Emutastic, xenia_emutastic_libretro). The core makes its Vulkan device on
    /// our instance through its negotiation interface and hands each frame over as a Vulkan image, as Midway Verdant
    /// does. Four pad ports, each a RetroPad with both sticks; the picture's aspect comes from the core (the game's
    /// display, 16:9 for nearly every title).
    /// </summary>
    public class Xbox360Handler : ConsoleHandlerBase
    {
        private const uint RETRO_DEVICE_JOYPAD = 1;

        public override string ConsoleName => "Xbox 360";

        public override bool UsesAnalogStick => true;
        public override bool AcceptsVulkanHwRender => true;
        // Xenia runs the game on the wall clock on its own threads, as PPSSPP does, and hands over the sound made
        // since the last run: the sound device's queue has to be the clock (see PspHandler).
        public override bool PaceByAudioBackpressure => true;

        // Xenia cannot capture a running game's state (PLAN D13): the game's own saves are the way.
        public override string? NoSaveStatesReason =>
            "Xbox 360 games have no save states: save in the game instead";

        public override void ConfigureControllerPorts(LibretroCore core)
        {
            for (uint port = 0; port < 4; port++)
                core.SetControllerPortDevice(port, RETRO_DEVICE_JOYPAD);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool SetProfileNameFn([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        // Player 1's profile name (Xbox360Profile): the core signs that profile in, makes it, or renames player 1's
        // profile to it, as the game loads.
        public override void OnCoreInitialized(LibretroCore core)
        {
            string name = Xbox360Profile.Current;
            if (Xbox360Profile.Problem(name) != null) return;   // none chosen: the core's own "Player"
            var set = core.GetOptionalExport<SetProfileNameFn>("xfe_set_profile_name");
            if (set == null) { Trace.WriteLine("[Xbox 360] the core has no xfe_set_profile_name"); return; }
            Trace.WriteLine($"[Xbox 360] profile name \"{name}\": {(set(name) ? "set" : "refused by the core")}");
        }

        // The game data pack's patches (XeniaGameData): the ones the player turned on for this title go where the
        // core reads patches as the game loads (<saves>/xbox360/patches, under the core's storage folder).
        public override void ApplyPerGameCoreOptions(string romPath, Dictionary<string, string> coreOptions)
        {
            base.ApplyPerGameCoreOptions(romPath, coreOptions);
            if (Xbox360Content.TitleId(romPath) is not uint titleId || titleId == 0) return;
            XeniaGameData.PrepareLaunch(titleId,
                System.IO.Path.Combine(AppPaths.GetFolder("Saves", ConsoleName), "xbox360", "patches"));
        }

        // Read when the game starts: Xenia builds its render targets, texture cache and shaders for one scale and
        // cannot change it while a game runs, so the label says a restart applies it (as the PS2's does).
        // Xenia's GPU work grows with the internal resolution: a 60 fps game can outrun the GPU at 3x.
        public override string? SlowSpeedHint => "a lower Internal Resolution (Core Options) may help";

        public override List<(string key, string label)> GetVisualOptions() => new()
        {
            ("xenia_resolution_scale", "Internal Resolution ⚠ restart"),
        };
    }
}

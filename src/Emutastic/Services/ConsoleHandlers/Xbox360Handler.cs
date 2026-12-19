using System.Collections.Generic;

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

        public override void ConfigureControllerPorts(LibretroCore core)
        {
            for (uint port = 0; port < 4; port++)
                core.SetControllerPortDevice(port, RETRO_DEVICE_JOYPAD);
        }

        // Read when the next game starts: the emulator's render targets are made at that scale.
        public override List<(string key, string label)> GetVisualOptions() => new()
        {
            ("xenia_resolution_scale", "Internal Resolution"),
        };
    }
}

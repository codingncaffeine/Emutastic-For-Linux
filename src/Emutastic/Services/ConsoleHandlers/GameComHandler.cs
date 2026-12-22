using System.Collections.Generic;

namespace Emutastic.Services.ConsoleHandlers
{
    /// <summary>
    /// Handler for the Tiger Game.com (Tigerbyte, tigerbyte_libretro). The console has a touch
    /// screen: the core reads it as the libretro pointer device, which the session answers from the
    /// mouse over the game picture (left button = stylus down).
    /// </summary>
    public class GameComHandler : ConsoleHandlerBase
    {
        public override string ConsoleName => "GameCom";

        public override bool UsesPointer => true;

        /// <summary>In the game overlay's options (the cog): the core's system clock, switched while playing.</summary>
        public override List<(string key, string label)> GetVisualOptions() => new()
        {
            ("tigerbyte_clock", "System Clock"),
        };
    }
}

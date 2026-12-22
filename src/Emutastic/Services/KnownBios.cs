using System;
using System.Collections.Generic;
using System.Linq;

namespace Emutastic.Services
{
    /// <summary>One BIOS file the BIOS panel knows about. Md5 null = presence-only check.</summary>
    public record BiosEntry(
        string Console,
        string ConsoleDisplay,
        string Filename,
        string Description,
        long ExpectedSize,
        string? Md5,
        string[]? AltMd5s = null,  // other known-good dumps — drag-drop recognition only
        bool CreatedByCore = false); // the core makes it on the first launch (the Xbox hard disk): not missing before that

    /// <summary>
    /// Static BIOS manifest (verbatim from upstream PreferencesWindow.xaml.cs). Platform-neutral
    /// data — filenames, expected sizes, MD5s — used by the System Files panel's scan + the
    /// drag-drop importer's identity matching, and by CoreManager's launch-time BIOS pre-flight.
    /// </summary>
    public static class KnownBios
    {
        public static readonly List<BiosEntry> All = new()
        {
            // PlayStation
            new("PS1","PlayStation","scph5501.bin","USA v3.0 (recommended)",524288,"490f666e1afb15b7362b406ed1cea246"),
            new("PS1","PlayStation","scph5500.bin","Japan v3.0",524288,"8dd7d5296a650fac7319bce665a6a53c"),
            new("PS1","PlayStation","scph5502.bin","Europe v3.0",524288,"32736f17079d0b2b7024407c39bd3050"),
            new("PS1","PlayStation","scph1001.bin","USA v2.2",524288,"37157331b6d4d325cb9f597ea42cd597"),
            new("PS1","PlayStation","scph7001.bin","USA v4.1",524288,"502224b6d23561a46e5a7ba01a1fed62"),
            // PlayStation 2 — dumps live in the pcsx2/bios/ subfolder. Any valid
            // 4 MB dump works; these are common known-good ones (any one is enough).
            new("PS2","PlayStation 2","pcsx2/bios/ps2-0230a-20080220.bin","USA v2.30 (recommended)",4194304,"21038400dc633070a78ad53090c53017"),
            new("PS2","PlayStation 2","pcsx2/bios/ps2-0230e-20080220.bin","Europe v2.30",4194304,"dc69f0643a3030aaa4797501b483d6c4"),
            new("PS2","PlayStation 2","pcsx2/bios/ps2-0230j-20080220.bin","Japan v2.30",4194304,"80ac46fa7e77b8ab4366e86948e54f83"),
            new("PS2","PlayStation 2","pcsx2/bios/ps2-0220a-20060905.bin","USA v2.20",4194304,"40c11c063b3b9409aa5e4058e984e30c"),
            new("PS2","PlayStation 2","pcsx2/bios/ps2-0170a-20030325.bin","USA v1.70",4194304,"8aa12ce243210128c5074552d3b86251"),
            // Xbox (Midway Verdant) — the files live in the midway-verdant/ subfolder: the MCPX boot ROM, a
            // flash image (any retail or modified 256 KiB / 1 MiB dump) and a raw 8 GB hard-disk image.
            new("Xbox","Xbox","midway-verdant/mcpx_1.0.bin","MCPX boot ROM v1.0",512,"d49c52a4102f6df7bcf8d0617ac475ed"),
            new("Xbox","Xbox","midway-verdant/Complex_4627v1.03.bin","Flash image (Complex 4627 v1.03)",1048576,"21445c6f28fca7285b0f167ea770d1e5"),
            // Presence only, by name. The core creates a blank drive here on first launch when none exists (Drives 2
            // and 3 in its options are xbox_hdd_2.raw and xbox_hdd_3.raw); an 8 GB+ raw image under another name also works.
            // No size either: hashing 8 GB files would make the folder sweep crawl.
            new("Xbox","Xbox","midway-verdant/xbox_hdd.raw","Hard-disk image",0,null,CreatedByCore: true),
            // Commodore 64 (Kernal64): found by contents in System/ or System/kernal64/, any names; the canonical
            // names go in kernal64/. A C64C's combined 16 KB image holds BASIC and KERNAL. The 1541 halves are
            // needed for disks only.
            new("C64","Commodore 64","kernal64/basic.901226-01.bin","BASIC ROM",8192,"57af4ae21d4b705c2991d98ed5c1f7b8"),
            new("C64","Commodore 64","kernal64/kernal.901227-03.bin","KERNAL ROM",8192,"39065497630802346bce17963f13c092"),
            new("C64","Commodore 64","kernal64/characters.901225-01.bin","Character ROM",4096,"12a4202f5331d45af846af6c58fba946"),
            new("C64","Commodore 64","kernal64/64c.251913-01.bin","BASIC + KERNAL, C64C combined image (instead of the two above)",16384,"8c37b056c00a44c0725508b8cedbbefb"),
            new("C64","Commodore 64","kernal64/1541-c000.325302-01.bin","1541 drive ROM, lower half (disks)",8192,"41f5af978d69fc20f1f2fcad7c2ad8cf"),
            new("C64","Commodore 64","kernal64/1541-e000.901229-05.bin","1541 drive ROM, upper half (disks)",8192,"ea93aaa7016a673aac2294cbb08a9885"),
            new("C64","Commodore 64","kernal64/cmd_hd_bootrom_v280.bin","CMD HD boot ROM v2.80 (hard drives)",32768,"d0d97a52d3455aac4e23afcfadaa3a59",
                AltMd5s: new[] { "3e4b2f2718e4d581b946aa0b67100fc4" }),   // the same ROM as a 16K image
            new("C64","Commodore 64","kernal64/cmd_hd_utilities.d64","CMD HD utilities disk (.d64 or .d81): the floppy that came with the CMD hard " +
                "drive, with the programs that set a new drive up. Needed to make hard drives",174848,"7a5faf0680a248650c160bc44df6dea5",
                AltMd5s: new[] { "55f98f28cf85bdf337be853bfbf8e722" }),   // a D81 holding the same programs (DOS 1.82)
            // Sega CD
            new("SegaCD","Sega CD","bios_CD_U.bin","USA",131072,"2efd74e3232ff260e371b99f84024f7f"),
            new("SegaCD","Sega CD","bios_CD_J.bin","Japan",131072,"278a9397d192149e84e820ac621a8edd"),
            new("SegaCD","Sega CD","bios_CD_E.bin","Europe",131072,"e66fa1dc5820d254611fdcdba0662372"),
            // Saturn
            new("Saturn","Saturn","sega_101.bin","Japan v1.00",524288,"85ec9ca47d8f6807718151cbcca8b964"),
            new("Saturn","Saturn","mpr-17933.bin","Japan v1.01",524288,"3240872c70984b6cbfda1586cab68dbe"),
            new("Saturn","Saturn","mpr-17941.bin","USA/Europe v1.01 (recommended)",524288,"4df44ac9af0e58fc63b0e2af9cec25a9"),
            new("Saturn","Saturn","kronos/saturn_bios.bin","Kronos (any region)",524288,null),
            // Famicom Disk System
            new("FDS","Famicom Disk System","disksys.rom","",8192,"ca30b50f880eb660a320674ed365ef7a"),
            // TurboGrafx-CD
            new("TGCD","TurboGrafx-CD","syscard3.pce","System Card v3.0 (recommended)",262144,"0754f903b52e3b3342202bdafb13efa5"),
            new("TGCD","TurboGrafx-CD","syscard2.pce","System Card v2.1",131072,null),
            new("TGCD","TurboGrafx-CD","syscard1.pce","System Card v1.0",131072,null),
            // 3DO
            // Tiger Game.com (Tigerbyte): both system ROM images are required to boot.
            new("GameCom","Tiger Game.com","internal.bin","Internal system ROM (required)",4096,"f7bcefb6daf923c8e5ea2eb69f619efe"),
            new("GameCom","Tiger Game.com","external.bin","External system ROM (required)",262144,"813364d4863b1d7b7b8fd6a97a416bcf"),
            new("3DO","3DO","panafz10.bin","Panasonic FZ-10",1048576,"51f2f43ae2f3508a14d9f56597e2d3ce"),
            new("3DO","3DO","panafz1j.bin","Panasonic FZ-1 (Japan)",1048576,null),
            new("3DO","3DO","goldstar.bin","GoldStar",1048576,null),
            // Philips CD-i (place cdibios.zip in the System folder)
            new("CDi","Philips CD-i","cdibios.zip","CD-i BIOS (required)",0,null),
            // Neo Geo (Geolith)
            new("NeoGeo","Neo Geo","neogeo.zip","Neo Geo BIOS (required)",0,null),
            new("NeoGeo","Neo Geo","aes.zip","AES BIOS (required)",0,null),
            // Neo Geo CD
            new("NeoCD","Neo Geo CD","neogeo.zip","Cart BIOS (required, same as Neo Geo)",0,null),
            new("NeoCD","Neo Geo CD","aes.zip","AES BIOS (required, same as Neo Geo)",0,null),
            new("NeoCD","Neo Geo CD","neocdz.zip","CDZ BIOS archive (required for CD games)",0,null),
            // Game Boy Advance (optional — mgba has built-in HLE BIOS)
            new("GBA","Game Boy Advance","gba_bios.bin","BIOS (optional, improves compatibility)",16384,"a860e8c0b6d573d191e4ec7db1b1e4f6"),
            // GameCube IPL (optional — Dolphin boots without it, but the dump
            // restores the official IPL fonts; without it games that render
            // text through the font ROM (e.g. Star Fox Assault) show missing
            // or misplaced text. The NTSC dump is shared by USA and Japan;
            // PAL covers Europe. Md5 is null (presence-only — dev/NR dumps
            // exist beyond the known set); AltMd5s carries the known retail
            // dumps (libretro-database System.dat) so drag-drop recognizes
            // them under any filename (gc-ntsc-10.bin, *.ipl, zipped…).
            new("GameCube","GameCube","GC/USA/IPL.bin","USA — optional; restores official IPL fonts (fixes e.g. Star Fox Assault text)",2097152,null,
                new[]{ "fc924a7c879b661abc37cec4f018fdf3",    // NTSC 1.0
                       "019e39822a9ca3029124f74dd4d55ac4",    // NTSC 1.1
                       "b17148254a5799684c7d783206504926" }), // NTSC 1.2
            new("GameCube","GameCube","GC/JAP/IPL.bin","Japan — optional; same NTSC dump as USA",2097152,null,
                new[]{ "fc924a7c879b661abc37cec4f018fdf3",    // NTSC 1.0
                       "019e39822a9ca3029124f74dd4d55ac4",    // NTSC 1.1
                       "b17148254a5799684c7d783206504926" }), // NTSC 1.2
            new("GameCube","GameCube","GC/EUR/IPL.bin","Europe — optional; PAL dump",2097152,null,
                new[]{ "0cdda509e2da83c85bfe423dd87346cc",    // PAL 1.0
                       "339848a0b7c2124cf155276c1e79cbd0",    // PAL 1.1
                       "db92574caab77a7ec99d4605fd6f2450" }), // PAL 1.2
            // Triforce SegaBoot: the media board's firmware. dolphin_libretro opens the operator
            // test menu only with it. Recognized by content under any name (SniffSegaBoot).
            new("Triforce","Triforce","Triforce/segaboot.gcm","SegaBoot — opens the arcade operator test menu",2097152,null,
                new[]{ "2ef01c0e93f7ee3a0a4b139aa14728b9" }),
        };

        // ── Recognition (shared by drag-drop and the ROM-folder auto-import) ──

        // Returns the best KnownBios match for (filename, size, md5). md5 may be null
        // when the caller hasn't computed it yet — tier 1 is skipped in that case.
        // openStream (optional) lets content-based tiers peek at the file bytes
        // (used for GameCube IPL dumps, which ship under arbitrary filenames).
        internal static BiosEntry? MatchKnownBios(string entryName, long size, string? md5,
            Func<System.IO.Stream>? openStream = null)
        {
            if (md5 != null)
            {
                var hashMatch = All.FirstOrDefault(b =>
                    (b.Md5 != null && string.Equals(b.Md5, md5, StringComparison.OrdinalIgnoreCase))
                    || (b.AltMd5s != null && b.AltMd5s.Contains(md5, StringComparer.OrdinalIgnoreCase)));
                if (hashMatch != null) return hashMatch;
            }

            // GameCube IPL dumps: identify by content (exact 2 MB + plaintext
            // copyright header) so revisions missing from the hash table still
            // route to the right region folder regardless of filename.
            if (size == GcIplSize && openStream != null)
            {
                string? gcRegion = SniffGcIplRegion(openStream);
                if (gcRegion != null)
                    return All.FirstOrDefault(b => b.Filename == $"GC/{gcRegion}/IPL.bin");
                // Same size as an IPL, but a SegaBoot dump names itself in its header.
                if (SniffSegaBoot(openStream))
                    return All.FirstOrDefault(b => b.Filename == "Triforce/segaboot.gcm");
            }

            var sizeMatch = All.FirstOrDefault(b =>
                string.Equals(System.IO.Path.GetFileName(b.Filename), entryName, StringComparison.OrdinalIgnoreCase)
                && (b.ExpectedSize == 0 || b.ExpectedSize == size));
            if (sizeMatch != null) return sizeMatch;

            return All.FirstOrDefault(b =>
                string.Equals(System.IO.Path.GetFileName(b.Filename), entryName, StringComparison.OrdinalIgnoreCase));
        }

        internal const long GcIplSize = 2097152; // every retail GC IPL dump is exactly 2 MB

        // Every retail GameCube IPL begins with this plaintext copyright header
        // (verbatim from Dolphin's EXI_DeviceIPL.cpp; the rest of the ROM is
        // scrambled). PAL revisions append a "PAL  Revision …" marker; NTSC
        // revisions (shared by USA and Japan) do not.
        private const string GcIplHeader =
            "(C) 1999-2001 Nintendo.  All rights reserved."
          + "(C) 1999 ArtX Inc.  All rights reserved.";

        // Returns "EUR" or "USA" when the stream is a GameCube IPL dump, else null.
        // (NTSC dumps land on USA; callers mirror them to JAP via GcIplTargets.)
        private static string? SniffGcIplRegion(Func<System.IO.Stream> openStream)
        {
            try
            {
                using var s = openStream();
                byte[] head = new byte[0x100];
                int read = 0;
                while (read < head.Length)
                {
                    int n = s.Read(head, read, head.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < head.Length) return null;
                string text = System.Text.Encoding.ASCII.GetString(head);
                if (!text.StartsWith(GcIplHeader, StringComparison.Ordinal)) return null;
                return text.Contains("PAL", StringComparison.Ordinal) ? "EUR" : "USA";
            }
            catch { return null; }
        }

        internal static bool SniffSegaBoot(Func<System.IO.Stream> openStream)
        {
            try
            {
                using var s = openStream();
                byte[] head = new byte[0x30];
                int read = 0;
                while (read < head.Length)
                {
                    int n = s.Read(head, read, head.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < head.Length) return false;
                bool magic = head[0x1C] == 0xC2 && head[0x1D] == 0x33 && head[0x1E] == 0x9F && head[0x1F] == 0x3D;
                return magic && System.Text.Encoding.ASCII.GetString(head, 0x20, 8) == "SegaBoot";
            }
            catch { return false; }
        }

        // The NTSC GameCube IPL serves both the USA and JAP folders — a
        // recognized NTSC dump is written to both so either region's games
        // pick it up. Everything else maps to exactly its own entry.
        internal static BiosEntry[] GcIplTargets(BiosEntry match)
        {
            if (match.Console != "GameCube") return new[] { match };
            string sibling = match.Filename switch
            {
                "GC/USA/IPL.bin" => "GC/JAP/IPL.bin",
                "GC/JAP/IPL.bin" => "GC/USA/IPL.bin",
                _ => ""
            };
            var sib = All.FirstOrDefault(b => b.Filename == sibling);
            return sib != null ? new[] { match, sib } : new[] { match };
        }
    }
}

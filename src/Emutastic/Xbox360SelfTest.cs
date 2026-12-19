using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Emutastic.Services;

namespace Emutastic
{
    /// <summary>
    /// `Emutastic --selftest-xbox360 [folder [--hint Console]]`: how Xbox 360 games are told apart from everything
    /// else, against synthetic discs and packages; with a folder, an import of it into the current profile (run it
    /// with --portable in a test profile) and a listing of what the library holds afterwards. Exit 0 = all pass.
    /// </summary>
    public static class Xbox360SelfTest
    {
        private static int _pass, _fail;

        public static int Run(string[] args)
        {
            string dir = Path.Combine(Path.GetTempPath(), "emutastic-xbox360-selftest-" + Environment.ProcessId);
            Directory.CreateDirectory(dir);
            try
            {
                // Discs: the volume descriptor of the game partition (sparse files).
                string xgd2 = Disc(dir, "XGD2 Game (USA).iso", 0xFDA0000, null);
                string xgd3 = Disc(dir, "XGD3 Game (World).iso", 0x2090000, null);
                string rebuilt360 = Disc(dir, "Rebuilt 360.iso", 0x10000, "default.xex");
                string rebuiltXbox = Disc(dir, "Rebuilt Xbox.iso", 0x10000, "default.xbe");
                string redumpXbox = Disc(dir, "Original Xbox (USA).iso", 0x18310000, "default.xbe");
                string plainIso = Write(dir, "Not A Disc.iso", new byte[0x20000]);
                Check("XGD2 disc is Xbox 360", Xbox360Content.IsDisc(xgd2));
                Check("XGD3 disc is Xbox 360", Xbox360Content.IsDisc(xgd3));
                Check("rebuilt image with default.xex is Xbox 360", Xbox360Content.IsDisc(rebuilt360));
                Check("rebuilt image with default.xbe is not Xbox 360", !Xbox360Content.IsDisc(rebuiltXbox));
                Check("original Xbox disc is not Xbox 360", !Xbox360Content.IsDisc(redumpXbox));
                Check("an empty .iso is not Xbox 360", !Xbox360Content.IsDisc(plainIso));
                Check("XGD2 disc is not an original Xbox disc", !RomService.IsXboxDisc(xgd2));
                Check("XGD3 disc is not an original Xbox disc", !RomService.IsXboxDisc(xgd3));

                // Packages: games (Arcade, Games on Demand) and add-ons (DLC, title update).
                string arcade = Write(dir, "A1B2C3D4E5", Package("LIVE", Xbox360Content.ContentArcade, 0x58410954, "Banjo-Kazooie", "Banjo"));
                string god = Write(dir, "F6A7B8C9D0", Package("CON ", Xbox360Content.ContentGamesOnDemand, 0x4D5307E6, "", "Halo 3"));
                string dlc = Write(dir, "1234567890", Package("LIVE", Xbox360Content.ContentDlc, 0x58410954, "Extra Pack", "Banjo"));
                string tu = Write(dir, "TU_1234567", Package("CON ", Xbox360Content.ContentTitleUpdate, 0x58410954, "Title Update", "Banjo"));
                string junk = Write(dir, "README", Encoding.ASCII.GetBytes("not a package at all, just text that is long enough"));
                ExpectGame("Arcade package", arcade, true, "Banjo-Kazooie");
                ExpectGame("Games on Demand package (title name when no display name)", god, true, "Halo 3");
                ExpectGame("DLC package is an add-on", dlc, false, null);
                ExpectGame("title update is an add-on", tu, false, null);
                ExpectGame("extensionless text file", junk, false, null);
                ExpectGame("XGD2 disc", xgd2, true, null);
                ExpectGame("original Xbox disc", redumpXbox, false, null);
                string gameDir = Path.Combine(dir, "Some Extracted Game");
                Directory.CreateDirectory(gameDir);
                string xex = Write(gameDir, "default.xex", Encoding.ASCII.GetBytes("XEX2"));
                string otherXex = Write(gameDir, "other.xex", Encoding.ASCII.GetBytes("XEX2"));
                ExpectGame("extracted game's default.xex (folder name)", xex, true, "Some Extracted Game");
                ExpectGame("another .xex is not the game", otherXex, false, null);

                // Title IDs: from a package header, and from default.xex inside a disc.
                Check("title ID of a package", Xbox360Content.TitleId(arcade) == 0x58410954);
                string idDisc = Disc(dir, "Id Disc.iso", 0xFDA0000, "default.xex", 0x4D5307D1);
                Check("title ID of a disc from its default.xex", Xbox360Content.TitleId(idDisc) == 0x4D5307D1,
                    $"{Xbox360Content.TitleId(idDisc):X8}");
                Check("no title ID without default.xex", Xbox360Content.TitleId(xgd2) == null);
                Check("XboxUnity: an official cover first", Xbox360Content.PickXboxUnityCover(
                    "{\"Covers\":[{\"CoverID\":\"1\",\"Rating\":\"5\",\"Official\":\"0\"},{\"CoverID\":\"2\",\"Rating\":null,\"Official\":\"1\"}]}") == "2");
                Check("XboxUnity: the best rated among official covers", Xbox360Content.PickXboxUnityCover(
                    "{\"Covers\":[{\"CoverID\":\"3\",\"Rating\":\"2\",\"Official\":\"1\"},{\"CoverID\":\"4\",\"Rating\":\"5\",\"Official\":\"1\"}]}") == "4");
                Check("XboxUnity: its malformed redirect repaired", Xbox360Content.RepairXboxUnityRedirect(
                    "http:/assets.xboxunity.net/web/Covers/584108FF/5361/Cover.png")
                    == "https://assets.xboxunity.net/web/Covers/584108FF/5361/Cover.png");
                Check("XboxUnity: a redirect elsewhere is not followed",
                    Xbox360Content.RepairXboxUnityRedirect("http://example.com/x.jpg") == null);
                Check("XboxUnity: no covers", Xbox360Content.PickXboxUnityCover("{\"Covers\":[],\"CoversCount\":0}") == null);
                // A case wrap 272 wide: the front is the right 129.
                using (var wrap = new SkiaSharp.SKBitmap(272, 200))
                using (var img = SkiaSharp.SKImage.FromBitmap(wrap))
                using (var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
                using (var front = SkiaSharp.SKBitmap.Decode(Xbox360Content.FrontOfCaseWrap(data.ToArray())))
                    Check("XboxUnity: the front of a case wrap", front is { Width: 129, Height: 200 }, $"{front?.Width}x{front?.Height}");

                // Fingerprints: two discs of one layout and size, the same at both ends, are not duplicates.
                string twinA = Disc(dir, "Twin A.iso", 0xFDA0000, "default.xex");
                string twinB = Disc(dir, "Twin B.iso", 0xFDA0000, "other.xex");
                Check("same-layout discs get different fingerprints", RomService.HashRom(twinA) != RomService.HashRom(twinB),
                    $"{RomService.HashRom(twinA)} {RomService.HashRom(twinB)}");
                string twinA2 = Disc(dir, "Twin A again.iso", 0xFDA0000, "default.xex");
                Check("the same disc gets the same fingerprint", RomService.HashRom(twinA) == RomService.HashRom(twinA2));

                // Zips: one package inside is read without extracting; anything else is not 360 content.
                string dlcZip = Zip(dir, "Banjo - Extra Pack (Addon).zip", ("58410954/00000002/ABCDEF0123", File.ReadAllBytes(dlc)));
                string tuZip = Zip(dir, "Banjo (Title Update).zip", ("ABCDEF0124", File.ReadAllBytes(tu)));
                string gameZip = Zip(dir, "Banjo.zip", ("58410954/000D0000/ABCDEF0125", File.ReadAllBytes(arcade)));
                string twoZip = Zip(dir, "Two Files.zip", ("a", File.ReadAllBytes(dlc)), ("b", File.ReadAllBytes(dlc)));
                string romZip = Zip(dir, "Some Rom.zip", ("game.nes", new byte[64]));
                Check("zipped DLC is an add-on", Xbox360Content.ReadPackageInZip(dlcZip) is { IsGame: false, ContentType: Xbox360Content.ContentDlc, TitleId: 0x58410954 });
                Check("zipped title update is an add-on", Xbox360Content.ReadPackageInZip(tuZip) is { IsGame: false, ContentType: Xbox360Content.ContentTitleUpdate });
                Check("zipped Arcade game is a game", Xbox360Content.ReadPackageInZip(gameZip) is { IsGame: true, Name: "Banjo-Kazooie" });
                Check("a zip with two files is not read as a package", Xbox360Content.ReadPackageInZip(twoZip) == null);
                Check("another console's zip is not 360 content", Xbox360Content.ReadPackageInZip(romZip) == null);

                // Folder names: the 360's before the original Xbox's.
                Check("folder \"Xbox 360\" is Xbox 360",
                    RomService.DetectConsoleFromFolderName("/games/Xbox 360/Game/file") == "Xbox 360");
                Check("folder \"Xbox360\" is Xbox 360",
                    RomService.DetectConsoleFromFolderName("/games/Xbox360/file") == "Xbox 360");
                Check("folder \"Xbox\" is still Xbox",
                    RomService.DetectConsoleFromFolderName("/games/Xbox/file") == "Xbox");

                // Multi-disc: Xbox 360 discs stay separate games (the core opens one disc image).
                string d1 = Disc(dir, "Big Game (USA) (Disc 1).iso", 0xFDA0000, null);
                string d2 = Disc(dir, "Big Game (USA) (Disc 2).iso", 0xFDA0000, null);
                Check("Xbox 360 discs are not bundled into a playlist", M3uBundler.FindBundles(new[] { d1, d2 }).Count == 0);

                ProfileNameChecks();

                Check("the console has a core", CoreManager_HasXbox360());
                Check("refresh scans files with no extension", RomService.GetExtensionsForConsole("Xbox 360").Contains(""));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }

            if (args.Length > 0 && Directory.Exists(args[0])) ImportFolder(args[0], args);

            Console.WriteLine($"=== {(_fail == 0 ? "PASS" : "FAIL")}: {_pass} passed, {_fail} failed ===");
            return _fail == 0 ? 0 : 1;
        }

        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I1)]
        private delegate bool SetProfileNameFn([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string name);

        // The profile-name rule Emutastic checks before saving a name, and the core's own (its xfe_set_profile_name
        // refuses what the console would): the same verdict on every name, when the core is in BundledCores.
        private static void ProfileNameChecks()
        {
            var names = new (string name, bool ok)[]
            {
                ("Player", true), ("Putt Master", true), ("A", true), ("Abcdefghijklmno", true), ("R2 D2", true),
                ("9 lives", false), (" Lead", false), ("Trail ", false), ("Two  Spaces", false),
                ("Abcdefghijklmnop", false), ("Under_score", false), ("\u00C9mile", false), ("", false),
            };
            foreach (var (name, ok) in names)
                Check($"profile name \"{name}\" {(ok ? "accepted" : "refused")}", (Xbox360Profile.Problem(name) == null) == ok,
                    Xbox360Profile.Problem(name) ?? "accepted");

            string core = Path.Combine(CoreManager.BundledCoresFolder, "xenia_emutastic_libretro.so");
            if (!File.Exists(core)) { Console.WriteLine($"  (no core at {core}: the core's own verdicts not compared)"); return; }
            IntPtr lib = System.Runtime.InteropServices.NativeLibrary.Load(core);
            try
            {
                var set = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<SetProfileNameFn>(
                    System.Runtime.InteropServices.NativeLibrary.GetExport(lib, "xfe_set_profile_name"));
                foreach (var (name, _) in names.Where(n => n.name.Length > 0))
                {
                    bool coreOk = set(name), ours = Xbox360Profile.Problem(name) == null;
                    Check($"the core agrees on \"{name}\"", coreOk == ours, $"core {(coreOk ? "accepts" : "refuses")}");
                }
                set("");   // leaves the core as it was
            }
            finally { System.Runtime.InteropServices.NativeLibrary.Free(lib); }
        }

        private static bool CoreManager_HasXbox360()
            => CoreManager.ConsoleCoreMap.TryGetValue("Xbox 360", out var cores) && cores.Contains("xenia_emutastic_libretro.so");

        private static void ImportFolder(string folder, string[] args)
        {
            App.Configuration = new Emutastic.Configuration.JsonConfigurationService();
            System.Threading.Tasks.Task.Run(() => App.Configuration.LoadAsync()).GetAwaiter().GetResult();
            int h = Array.IndexOf(args, "--hint");
            string? hint = h >= 0 && h + 1 < args.Length ? args[h + 1] : null;
            var db = new DatabaseService();
            var importer = new ImportService(db, new CoreManager(App.Configuration), App.Configuration);
            using var drained = new System.Threading.ManualResetEventSlim(false);
            importer.ImportQueueDrained += () => drained.Set();
            importer.StatusChanged += m => Console.WriteLine($"  [status] {m}");
            importer.AmbiguousConsoleResolver = (name, candidates) =>
            {
                Console.WriteLine($"  [picker asked] {name}: {string.Join(", ", candidates)}");
                return System.Threading.Tasks.Task.FromResult<string?>(null);
            };
            Console.WriteLine($"importing {folder} (hint {hint ?? "none"})");
            importer.ImportFilesAsync(new[] { folder }, hint);
            Check("import finished", drained.Wait(TimeSpan.FromMinutes(10)));
            // Fingerprints run in the background after the import and remove duplicates: list after they settle.
            System.Threading.Thread.Sleep(TimeSpan.FromSeconds(180));
            var games = db.GetAllGames();
            foreach (var g in games.OrderBy(g => g.Console).ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase))
                Console.WriteLine($"  {g.Console,-10} {g.Title,-50} {Path.GetFileName(g.RomPath)}");
            foreach (var grp in games.GroupBy(g => g.Console))
                Console.WriteLine($"library: {grp.Key}: {grp.Count()} games, {grp.Count(g => !string.IsNullOrEmpty(g.CoverArtPath) && File.Exists(g.CoverArtPath))} with a cover");
            foreach (var g in games.Where(g => string.IsNullOrEmpty(g.CoverArtPath)))
                Console.WriteLine($"  no cover: {g.Title} (title {Xbox360Content.TitleId(g.RomPath):X8})");
            // Online: XboxUnity's name for a title ID (used for titles still made of a hash).
            string? unityName = new ArtworkService().XboxUnityTitleNameAsync(0x4D5307D5).GetAwaiter().GetResult();
            Check("XboxUnity names title 4D5307D5", unityName == "Gears of War", $"\"{unityName}\"");
            var core = new CoreManager(App.Configuration);
            var first = games.FirstOrDefault(g => g.Console == "Xbox 360");
            string? corePath = first == null ? null : core.GetCorePathForGame(first);
            Console.WriteLine($"core for \"{first?.Title}\": {corePath}");
            Check("an imported game finds the Xbox 360 core", corePath != null && File.Exists(corePath)
                && Path.GetFileName(corePath) == "xenia_emutastic_libretro.so");
        }

        private static void ExpectGame(string what, string path, bool game, string? title)
        {
            bool isGame = Xbox360Content.IsGame(path, out string? got);
            Check(what, isGame == game && (title == null || got == title), $"game={isGame} title=\"{got}\"");
        }

        private static void Check(string what, bool ok, string? detail = null)
        {
            if (ok) _pass++; else _fail++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(ok || detail == null ? "" : $"  ({detail})")}");
        }

        private static string Write(string dir, string name, byte[] data)
        {
            string p = Path.Combine(dir, name);
            File.WriteAllBytes(p, data);
            return p;
        }

        // A disc image: the XDVDFS descriptor at `descriptorAt` and, when `rootFile` is given, a root directory table
        // naming it (two sectors after the descriptor). Sparse: only the written blocks take space.
        private static string Disc(string dir, string name, long descriptorAt, string? rootFile, uint? xexTitleId = null)
        {
            string p = Path.Combine(dir, name);
            using var fs = new FileStream(p, FileMode.Create, FileAccess.Write);
            long partition = descriptorAt - 0x10000;
            const uint rootSector = 34;
            var descriptor = new byte[0x800];
            Encoding.ASCII.GetBytes("MICROSOFT*XBOX*MEDIA").CopyTo(descriptor, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(20), rootSector);
            BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(24), 0x800);
            fs.Seek(descriptorAt, SeekOrigin.Begin);
            fs.Write(descriptor);
            var root = new byte[0x800];
            if (rootFile != null)
            {
                // One directory entry: the file starts at the sector after the table.
                BinaryPrimitives.WriteUInt32LittleEndian(root.AsSpan(4), rootSector + 1);
                BinaryPrimitives.WriteUInt32LittleEndian(root.AsSpan(8), 0x800);
                root[13] = (byte)rootFile.Length;
                Encoding.ASCII.GetBytes(rootFile).CopyTo(root, 14);
            }
            fs.Seek(partition + rootSector * 0x800L, SeekOrigin.Begin);
            fs.Write(root);
            if (xexTitleId is uint tid)
            {
                // An XEX2 header with one optional header, the execution info, holding the title ID.
                var xex = new byte[0x800];
                Encoding.ASCII.GetBytes("XEX2").CopyTo(xex, 0);
                BinaryPrimitives.WriteUInt32BigEndian(xex.AsSpan(20), 1);
                BinaryPrimitives.WriteUInt32BigEndian(xex.AsSpan(24), 0x00040006);
                BinaryPrimitives.WriteUInt32BigEndian(xex.AsSpan(28), 0x100);
                BinaryPrimitives.WriteUInt32BigEndian(xex.AsSpan(0x100 + 12), tid);
                fs.Write(xex);
            }
            fs.SetLength(Math.Max(fs.Length, descriptorAt + 0x1000000));  // filler past the tail window
            return p;
        }

        private static string Zip(string dir, string name, params (string Entry, byte[] Data)[] files)
        {
            string p = Path.Combine(dir, name);
            using var zip = System.IO.Compression.ZipFile.Open(p, System.IO.Compression.ZipArchiveMode.Create);
            foreach (var (entry, data) in files)
            {
                using var s = zip.CreateEntry(entry).Open();
                s.Write(data);
            }
            return p;
        }

        private static byte[] Package(string magic, uint contentType, uint titleId, string displayName, string titleName)
        {
            var h = new byte[0x2000];
            Encoding.ASCII.GetBytes(magic).CopyTo(h, 0);
            BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x344), contentType);
            BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x360), titleId);
            Encoding.BigEndianUnicode.GetBytes(displayName).CopyTo(h, 0x411);
            Encoding.BigEndianUnicode.GetBytes(titleName).CopyTo(h, 0x1691);
            return h;
        }
    }
}

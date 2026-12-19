using System;
using System.Buffers.Binary;
using System.Collections.Generic;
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
                string arcade = Write(dir, "A1B2C3D4E5", Package("LIVE", Xbox360Content.ContentArcade, 0x58410954, "Sample Arcade Game", "Sample Game"));
                string god = Write(dir, "F6A7B8C9D0", Package("CON ", Xbox360Content.ContentGamesOnDemand, 0x4D5307E6, "", "Other Game"));
                string dlc = Write(dir, "1234567890", Package("LIVE", Xbox360Content.ContentDlc, 0x58410954, "Extra Pack", "Sample Game"));
                string tu = Write(dir, "TU_1234567", Package("CON ", Xbox360Content.ContentTitleUpdate, 0x58410954, "Title Update", "Sample Game"));
                string junk = Write(dir, "README", Encoding.ASCII.GetBytes("not a package at all, just text that is long enough"));
                ExpectGame("Arcade package", arcade, true, "Sample Arcade Game");
                ExpectGame("Games on Demand package (title name when no display name)", god, true, "Other Game");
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

                // Packages: a re-signed or unlocked copy (only the signature and license block differ) is the same
                // game; a change past that block is another package.
                byte[] signedBytes = Package("LIVE", Xbox360Content.ContentArcade, 0x58410954, "Sample Arcade Game", "Sample Game");
                byte[] resignedBytes = (byte[])signedBytes.Clone();
                for (int i = 4; i < 0x344; i++) resignedBytes[i] = (byte)(i * 7);
                resignedBytes[0] = (byte)'C'; resignedBytes[1] = (byte)'O'; resignedBytes[2] = (byte)'N'; resignedBytes[3] = (byte)' ';
                byte[] otherBytes = (byte[])signedBytes.Clone();
                otherBytes[0x1F00] ^= 0xFF;
                string signed = Write(dir, "FP0000000001", signedBytes);
                string resigned = Write(dir, "FP0000000002", resignedBytes);
                string otherPackage = Write(dir, "FP0000000003", otherBytes);
                Check("a re-signed copy of a package gets its fingerprint", RomService.HashRom(signed) == RomService.HashRom(resigned),
                    $"{RomService.HashRom(signed)} {RomService.HashRom(resigned)}");
                Check("another package gets another fingerprint", RomService.HashRom(signed) != RomService.HashRom(otherPackage));

                // Zips: one package inside is read without extracting; anything else is not 360 content.
                string dlcZip = Zip(dir, "Sample Game - Extra Pack (Addon).zip", ("58410954/00000002/ABCDEF0123", File.ReadAllBytes(dlc)));
                string tuZip = Zip(dir, "Sample Game (Title Update).zip", ("ABCDEF0124", File.ReadAllBytes(tu)));
                string gameZip = Zip(dir, "Sample Game.zip", ("58410954/000D0000/ABCDEF0125", File.ReadAllBytes(arcade)));
                string twoZip = Zip(dir, "Two Files.zip", ("a", File.ReadAllBytes(dlc)), ("b", File.ReadAllBytes(dlc)));
                string romZip = Zip(dir, "Some Rom.zip", ("game.nes", new byte[64]));
                Check("zipped DLC is an add-on", Xbox360Content.ReadPackageInZip(dlcZip) is { IsGame: false, ContentType: Xbox360Content.ContentDlc, TitleId: 0x58410954 });
                Check("zipped title update is an add-on", Xbox360Content.ReadPackageInZip(tuZip) is { IsGame: false, ContentType: Xbox360Content.ContentTitleUpdate });
                Check("zipped Arcade game is a game", Xbox360Content.ReadPackageInZip(gameZip) is { IsGame: true, Name: "Sample Arcade Game" });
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
                XeniaImportChecks(dir);
                DatNameChecks();

                Check("the console has a core", CoreManager_HasXbox360());
                Check("Xbox 360: save states are off, with the reason shown",
                    Services.ConsoleHandlers.ConsoleHandlerFactory.Create("Xbox 360").NoSaveStatesReason is { Length: > 0 });
                Check("other consoles keep their save states",
                    new[] { "Xbox", "SNES", "PS1", "GameCube", "Genesis" }.All(c =>
                        Services.ConsoleHandlers.ConsoleHandlerFactory.Create(c).NoSaveStatesReason == null));
                Check("refresh scans files with no extension", RomService.GetExtensionsForConsole("Xbox 360").Contains(""));
                Addons(dir);
                GameDataChecks(dir);
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }

            if (Array.IndexOf(args, "--data-install") >= 0) GameDataInstall();
            int ai = Array.IndexOf(args, "--addon-install");
            if (ai >= 0 && ai + 2 < args.Length) AddonInstall(args[ai + 1], args[(ai + 2)..]);
            int ix = Array.IndexOf(args, "--import-xenia");
            int dn = Array.IndexOf(args, "--dat-names");
            if (ix >= 0 && ix + 2 < args.Length) ImportXenia(args[ix + 1], args[ix + 2]);
            else if (dn >= 0 && dn + 1 < args.Length) DatNames(args[dn + 1]);
            else if (args.Length > 0 && Directory.Exists(args[0])) ImportFolder(args[0], args);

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

        // The copy from a standalone Xenia, on a made-up content folder: everything new arrives intact, a file already
        // in Emutastic's folder is kept as it is, no partial file is left, a second look finds nothing to do, and a
        // cancelled copy leaves nothing behind.
        private static void XeniaImportChecks(string dir)
        {
            string src = Path.Combine(dir, "xenia-content"), dst = Path.Combine(dir, "emutastic-content");
            const string Xuid = "E0300000A7CE7DF3";
            var files = new (string rel, int size)[]
            {
                ($"{Xuid}/FFFE07D1/00010000/{Xuid}/Account", 404),
                ($"{Xuid}/535107D4/00000001/game01/savedata", 223),
                ($"{Xuid}/535107D4/Headers/00000001/game01", 900),
                ("0000000000000000/58410A23/00000002/TABLE01", 3_000_000),
            };
            var rng = new Random(360);
            foreach (var (rel, size) in files)
            {
                var bytes = new byte[size];
                rng.NextBytes(bytes);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(src, rel))!);
                File.WriteAllBytes(Path.Combine(src, rel), bytes);
            }
            string kept = Path.Combine(dst, files[1].rel);
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            File.WriteAllText(kept, "the save already in Emutastic");

            var plan = Xbox360XeniaImport.Survey(src, dst, corePath: null);
            Check("import: the survey skips what is already there", plan.Files.Count == 3
                && plan.TotalBytes == 404 + 900 + 3_000_000, $"{plan.Files.Count} files, {plan.TotalBytes} bytes");
            Check("import: the profile is found", plan.Profiles.Count == 1 && plan.Profiles[0].Xuid == Xuid);

            var cancelled = new System.Threading.CancellationTokenSource();
            cancelled.Cancel();
            bool threw = false;
            try { Xbox360XeniaImport.CopyAsync(plan, new Progress<long>(), cancelled.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { threw = true; }
            Check("import: a cancelled copy stops and copies nothing", threw
                && !File.Exists(Path.Combine(dst, files[0].rel)) && !File.Exists(Path.Combine(dst, files[3].rel)));

            long reported = 0;
            Xbox360XeniaImport.CopyAsync(plan, new SyncProgress(b => reported = b), default).GetAwaiter().GetResult();
            Check("import: every new file arrives intact", files.Where(f => f.rel != files[1].rel).All(f =>
                File.ReadAllBytes(Path.Combine(src, f.rel)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(dst, f.rel)))));
            Check("import: a file already there is not overwritten", File.ReadAllText(kept) == "the save already in Emutastic");
            Check("import: progress reaches the total", reported == plan.TotalBytes, $"{reported} of {plan.TotalBytes}");
            Check("import: no partial file is left",
                !Directory.EnumerateFiles(dst, "*.emutastic-copy", SearchOption.AllDirectories).Any());
            Check("import: a second look finds nothing to copy", !Xbox360XeniaImport.Survey(src, dst, null).HasWork);
            Check("import: sizes read as people say them", Xbox360XeniaImport.Size(4_724_464_025) == "4.4 GB"
                && Xbox360XeniaImport.Size(151_552) == "148 KB" && Xbox360XeniaImport.Size(223) == "223 bytes");
        }

        // The comparison key: tags, punctuation, "The" and Roman numerals set aside; different games stay different.
        private static void DatNameChecks()
        {
            string K(string n) => Xbox360DatNames.Key(n);
            Check("DAT key: tags and punctuation", K("Sample Quest - Second Chapter (USA, Europe) (En,Ja)") == K("Sample Quest: Second Chapter"));
            Check("DAT key: Roman numerals", K("Sample Saga II (USA)") == K("Sample Saga 2.iso"));
            Check("DAT key: \"The\" at either end", K("Sample Night, The (USA)") == K("The Sample Night"));
            Check("DAT key: & is and", K("Hero & Friend") == K("Hero and Friend"));
            Check("DAT key: different games differ", K("Sample Saga 2 (USA)") != K("Sample Saga (USA)")
                && K("Sample Saga II") != K("Sample Saga III"));
        }

        // `--selftest-xbox360 --dat-names FOLDER`: every game in FOLDER (read only) with the name the import gives it
        // from the DATs, how it was matched, and the time taken (no file is hashed).
        private static void DatNames(string folder)
        {
            App.Configuration = new Emutastic.Configuration.JsonConfigurationService();
            System.Threading.Tasks.Task.Run(() => App.Configuration.LoadAsync()).GetAwaiter().GetResult();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Xbox360DatNames.EnsureDatsAsync().GetAwaiter().GetResult();
            Console.WriteLine($"DATs ready in {watch.Elapsed.TotalSeconds:0.0} s: {File.Exists(Xbox360DatNames.DiscDatPath)} discs, {File.Exists(Xbox360DatNames.PackageDatPath)} packages");
            var art = new ArtworkService();
            int games = 0, named = 0;
            watch.Restart();
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string ext = Path.GetExtension(file);
                string? header = null;
                bool game;
                if (ext.Length == 0) { var p = Xbox360Content.ReadPackage(file); game = p is { IsGame: true }; header = p?.Name; }
                else if (ext.Equals(".iso", StringComparison.OrdinalIgnoreCase)) game = Xbox360Content.IsGame(file, out header);
                else continue;
                if (!game) continue;
                games++;
                string how = "key";
                string? name = Xbox360DatNames.Lookup(file, Path.GetFileName(file), header);
                if (name == null && ext.Length > 0 && Xbox360Content.TitleId(file) is uint id
                    && art.XboxUnityTitleNameAsync(id).GetAwaiter().GetResult() is { } unity)
                {
                    name = Xbox360DatNames.Lookup(file, unity);
                    how = $"title-ID name \"{unity}\"";
                }
                else if (ext.Length > 0) how = "file name";
                if (name != null) named++;
                string shown = ext.Length == 0 ? $"{Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file)))}/…/{header}" : Path.GetFileName(file);
                Console.WriteLine($"  {(name != null ? "named " : "NONE  ")} {shown,-70} -> {name ?? "-"}{(name != null ? $"  ({how})" : "")}");
            }
            Console.WriteLine($"{named} of {games} games named from the DATs in {watch.Elapsed.TotalSeconds:0.0} s");
        }

        // Progress<T> posts to a captured context; the self-test has none, so reports are taken as they come.
        private sealed class SyncProgress(Action<long> report) : IProgress<long>
        {
            public void Report(long value) => report(value);
        }

        // `--selftest-xbox360 --import-xenia SOURCE CORE`: the real copy of a Xenia content folder into this
        // profile's Xbox 360 folder (run it with --portable in a test profile), then every file compared.
        private static void ImportXenia(string source, string core)
        {
            App.Configuration = new Emutastic.Configuration.JsonConfigurationService();
            System.Threading.Tasks.Task.Run(() => App.Configuration.LoadAsync()).GetAwaiter().GetResult();
            string target = Xbox360XeniaImport.EmutasticContentFolder();
            var plan = Xbox360XeniaImport.Survey(source, target, core);
            Console.WriteLine($"import from {source}: {plan.Files.Count} files, {Xbox360XeniaImport.Size(plan.TotalBytes)}, " +
                              $"profiles: {string.Join(", ", plan.Profiles.Select(p => $"{p.Xuid} = {p.Gamertag ?? "?"}"))}");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Xbox360XeniaImport.CopyAsync(plan, new SyncProgress(_ => { }), default).GetAwaiter().GetResult();
            Console.WriteLine($"copied in {watch.Elapsed.TotalSeconds:0} s to {target}");
            int same = 0, differ = 0;
            foreach (var (rel, _) in plan.Files)
            {
                using var a = File.OpenRead(Path.Combine(source, rel));
                using var b = File.OpenRead(Path.Combine(target, rel));
                if (System.Security.Cryptography.SHA256.HashData(a).AsSpan()
                        .SequenceEqual(System.Security.Cryptography.SHA256.HashData(b))) same++;
                else { differ++; Console.WriteLine($"  differs: {rel}"); }
            }
            Check("real import: every file copied is identical", differ == 0 && same == plan.Files.Count, $"{same} same, {differ} differ");
            Check("real import: the profile name comes from the copied profile", Xbox360XeniaImport.NameFrom(plan) != null,
                Xbox360XeniaImport.NameFrom(plan) ?? "none");
            Console.WriteLine($"profile name after the import: {Xbox360XeniaImport.NameFrom(plan)}");
            Check("real import: a second look finds nothing to copy", !Xbox360XeniaImport.Survey(source, target, core).HasWork);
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
            Check("XboxUnity names title 4D5307D5", !string.IsNullOrWhiteSpace(unityName) && !unityName.Contains("4D5307D5"), $"\"{unityName}\"");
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

        // The game data pack (XeniaGameData) on made-up data: patch files read and rewritten with the player's
        // choices, the launch writing exactly the chosen patches, the compatibility list read by title ID.
        private static void GameDataChecks(string dir)
        {
            string pack = Path.Combine(dir, "xenia-data");
            Directory.CreateDirectory(Path.Combine(pack, "patches"));
            File.WriteAllText(Path.Combine(pack, "sources.json"), "{}");
            XeniaGameData.RootOverride = pack;
            XeniaGameData.ChoicesOverride = Path.Combine(dir, "choices.json");
            try
            {
                const uint id = 0xFFFF0001;
                string patchText = string.Join("\n", new[]
                {
                    "title_name = \"Sample Title\"",
                    "title_id = \"FFFF0001\" # comment",
                    "hash = \"0123456789ABCDEF\"",
                    "",
                    "[[patch]]",
                    "    name = \"60 FPS\"",
                    "    desc = \"Unlocks the frame rate. Has a \\\"quoted\\\" word # not a comment\"",
                    "    author = \"Someone\"",
                    "    is_enabled = false",
                    "",
                    "    [[patch.be32]]",
                    "        address = 0x82000000",
                    "        value = 0x60000000",
                    "",
                    "[[patch]]",
                    "    name = \"Skip intro\"",
                    "    is_enabled = true # on in Xenia",
                    "    [[patch.be8]]",
                    "        address = 0x82000004",
                    "        value = 0x01",
                    "",
                    "[[patch]]",
                    "    name = \"No enable line\"",
                    "    [[patch.be16]]",
                    "        address = 0x82000008",
                    "        value = 0x0001",
                });
                File.WriteAllText(Path.Combine(pack, "patches", "FFFF0001 - Sample Title.patch.toml"), patchText);
                File.WriteAllText(Path.Combine(pack, "patches", "FFFF0002 - Other Title.patch.toml"), "title_name = \"x\"");
                // A title update's file: the same patch again, and one of its own.
                File.WriteAllText(Path.Combine(pack, "patches", "FFFF0001 - Sample Title (TU1).patch.toml"), string.Join("\n", new[]
                {
                    "title_name = \"Sample Title\"", "title_id = \"FFFF0001\"", "hash = \"FEDCBA9876543210\"",
                    "[[patch]]", "    name = \"60 FPS\"", "    is_enabled = true",
                    "    [[patch.be32]]", "        address = 0x82100000", "        value = 0x60000000",
                    "[[patch]]", "    name = \"Update only\"", "    is_enabled = false",
                    "    [[patch.be32]]", "        address = 0x82100004", "        value = 0x60000000",
                }));

                var patches = XeniaGameData.Patches(id);
                Check("game data: a title's patches are read in order, each name once across its versions' files",
                    string.Join("|", patches.Select(p => p.Name)) == "60 FPS|Skip intro|No enable line|Update only",
                    string.Join("|", patches.Select(p => p.Name)));
                Check("game data: a description with quotes and a # is read whole",
                    patches.FirstOrDefault()?.Description == "Unlocks the frame rate. Has a \"quoted\" word # not a comment",
                    patches.FirstOrDefault()?.Description);
                Check("game data: Xenia's own default is read (on in any version's file)",
                    patches.Count == 4 && patches[0].OnInXenia && patches[1].OnInXenia && !patches[2].OnInXenia && !patches[3].OnInXenia);
                Check("game data: another title's patches are not mixed in", XeniaGameData.Patches(0xFFFF0003).Count == 0);

                string core = Path.Combine(dir, "core-patches");
                Directory.CreateDirectory(core);
                File.WriteAllText(Path.Combine(core, "FFFF0002 - Other Title.patch.toml"), "kept");
                XeniaGameData.PrepareLaunch(id, core);
                Check("game data: nothing chosen, no patch file for the core",
                    !Directory.EnumerateFiles(core, "FFFF0001*").Any());

                XeniaGameData.SetChosen(id, new[] { "60 FPS", "No enable line" });
                Check("game data: choices are kept", XeniaGameData.Chosen(id).SetEquals(new[] { "60 FPS", "No enable line" }));
                XeniaGameData.PrepareLaunch(id, core);
                string written = Path.Combine(core, "FFFF0001 - Sample Title.patch.toml");
                string[] lines = File.Exists(written) ? File.ReadAllLines(written) : Array.Empty<string>();
                var reread = File.Exists(written) ? ReadWritten(lines) : "";
                Check("game data: the chosen patches are on for the core, the others off (Xenia's default overridden)",
                    reread == "60 FPS=True|Skip intro=False|No enable line=True", reread);
                string tu = Path.Combine(core, "FFFF0001 - Sample Title (TU1).patch.toml");
                string tuState = File.Exists(tu) ? string.Join("|", File.ReadAllLines(tu).Where(l => l.Contains("is_enabled")).Select(l => l.Trim())) : "missing";
                Check("game data: every version's file carries the choices",
                    tuState == "is_enabled = true|is_enabled = false", tuState);
                Check("game data: the patch data is unchanged",
                    lines.Count(l => l.Contains("address =")) == 3 && lines.Contains("        value = 0x60000000"));
                Check("game data: other titles' files in the core's folder are left alone",
                    File.ReadAllText(Path.Combine(core, "FFFF0002 - Other Title.patch.toml")) == "kept");

                XeniaGameData.SetChosen(id, Array.Empty<string>());
                XeniaGameData.PrepareLaunch(id, core);
                Check("game data: turning all off removes the title's files", !File.Exists(written) && !File.Exists(tu));

                File.WriteAllText(Path.Combine(pack, "compatibility.json"),
                    "[{\"id\":\"FFFF0001\",\"title\":\"Sample Title\",\"state\":\"Gameplay\",\"url\":\"https://example.invalid/1\"}," +
                    "{\"id\":\"nothex\",\"state\":\"Playable\"},{\"title\":\"no id\"}]");
                XeniaGameData.ForgetCompatibility();
                Check("game data: compatibility by title ID", XeniaGameData.CompatibilityFor(id)?.State == "Gameplay");
                Check("game data: malformed list entries are skipped", XeniaGameData.CompatibilityCount == 1);
            }
            finally
            {
                XeniaGameData.RootOverride = null;
                XeniaGameData.ChoicesOverride = null;
                XeniaGameData.ForgetCompatibility();
            }

            static string ReadWritten(string[] lines)
            {
                string tmp = Path.Combine(Path.GetTempPath(), $"emutastic-patchcheck-{Environment.ProcessId}");
                Directory.CreateDirectory(Path.Combine(tmp, "patches"));
                File.WriteAllLines(Path.Combine(tmp, "patches", "FFFF0001 - Sample Title.patch.toml"), lines);
                string? root = XeniaGameData.RootOverride;
                XeniaGameData.RootOverride = tmp;
                try { return string.Join("|", XeniaGameData.Patches(0xFFFF0001).Select(p => $"{p.Name}={p.OnInXenia}")); }
                finally { XeniaGameData.RootOverride = root; try { Directory.Delete(tmp, true); } catch { } }
            }
        }

        // `--selftest-xbox360 --data-install`: the real download of the game data pack into this profile's System
        // folder (needs the network; use --portable in a test copy).
        private static void GameDataInstall()
        {
            try
            {
                var installed = XeniaGameData.InstallAsync((pct, msg) => Console.WriteLine($"  {pct,3}% {msg}")).GetAwaiter().GetResult();
                Check("game data: installed", XeniaGameData.IsInstalled, XeniaGameData.Root);
                Check("game data: the compatibility list has games", XeniaGameData.CompatibilityCount > 500, $"{XeniaGameData.CompatibilityCount}");
                Check("game data: patch files are there", XeniaGameData.PatchTitleCount > 100, $"{XeniaGameData.PatchTitleCount}");
                Console.WriteLine($"  sources: settings {installed.Settings ?? "(none published)"}, list {installed.Compatibility}, patches {installed.Patches}");
                Console.WriteLine($"  settings files: {XeniaGameData.SettingsCount}");
                Check("game data: up to date right after installing", !XeniaGameData.UpdateAvailableAsync().GetAwaiter().GetResult());
                // Every patch file in the pack parses to at least one patch.
                int empty = 0, total = 0;
                foreach (var f in Directory.EnumerateFiles(Path.Combine(XeniaGameData.Root, "patches")))
                {
                    total++;
                    string name = Path.GetFileName(f);
                    if (uint.TryParse(name[..8], System.Globalization.NumberStyles.HexNumber, null, out uint tid) &&
                        XeniaGameData.Patches(tid).Count == 0) { empty++; Console.WriteLine($"  no patches read from {name}"); }
                }
                Check("game data: every patch file reads", empty == 0, $"{empty} of {total} empty");
            }
            catch (Exception ex) { Check("game data: install", false, ex.Message); }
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

        // The add-on manager's rules: which packages a game takes, what is installed, what lies near the game.
        private static void Addons(string dir)
        {
            const uint title = 0x58410954, media = 0x11111111;
            var game = new Xbox360Addons.GameKey(title, media, "Sample Game");
            string root = Path.Combine(dir, "addons");
            string lib = Path.Combine(root, "library", "Sample Game");
            string titleDir = Path.Combine(lib, title.ToString("X8"));
            Directory.CreateDirectory(Path.Combine(titleDir, "000D0000"));
            Directory.CreateDirectory(Path.Combine(titleDir, "00000002"));
            string gamePkg = Write(Path.Combine(titleDir, "000D0000"), "GAMEPKG", Package("LIVE", Xbox360Content.ContentArcade, title, "Sample Game", "Sample Game", media, 1));
            string dlc = Write(Path.Combine(titleDir, "00000002"), "DLCPKG", Package("LIVE", Xbox360Content.ContentDlc, title, "Extra Pack", "Sample Game"));
            string otherDlc = Write(lib, "OTHERDLC", Package("LIVE", Xbox360Content.ContentDlc, 0x4D5307E6, "Map Pack", "Other Game"));
            string zipPath = Path.Combine(lib, "Sample Game Updates.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var (name, bytes) in new[] {
                    ("pkgs/TU3", Package("CON ", Xbox360Content.ContentTitleUpdate, title, "Title Update 3", "Sample Game", media, 3)),
                    ("pkgs/TUOTHER", Package("CON ", Xbox360Content.ContentTitleUpdate, title, "Title Update JP", "Sample Game", 0x22222222, 4)),
                    ("readme.txt", Encoding.ASCII.GetBytes("text")) })
                {
                    using var s = zip.CreateEntry(name).Open();
                    s.Write(bytes);
                }
            }
            var found = Xbox360Addons.Find(new[] { lib });
            Check("add-ons: a folder is searched, zips opened, other files left out",
                found.Count == 5 && found.Count(f => f.ZipEntry != null) == 2, string.Join(", ", found.Select(f => f.FileName)));
            Xbox360Addons.Candidate Get(string name) => found.First(f => f.FileName == name);
            Check("add-ons: the game's DLC is taken", Xbox360Addons.Refusal(Get("DLCPKG"), game, new List<Xbox360Addons.Installed>()) == null);
            string? other = Xbox360Addons.Refusal(Get("OTHERDLC"), game, new List<Xbox360Addons.Installed>());
            Check("add-ons: another game's DLC is refused, naming that game", other != null && other.Contains("\"Other Game\"") && other.Contains("\"Sample Game\""), other);
            Check("add-ons: a game package is refused", Xbox360Addons.Refusal(Get("GAMEPKG"), game, new List<Xbox360Addons.Installed>())?.Contains("game") == true);
            string? edition = Xbox360Addons.Refusal(Get("TUOTHER"), game, new List<Xbox360Addons.Installed>());
            Check("add-ons: a title update for another edition is refused", edition?.Contains("another edition") == true, edition);
            Check("add-ons: the title update for this edition is taken", Xbox360Addons.Refusal(Get("TU3"), game, new List<Xbox360Addons.Installed>()) == null);
            Check("add-ons: an unknown media ID does not refuse a title update",
                Xbox360Addons.Refusal(Get("TUOTHER"), game with { MediaId = 0 }, new List<Xbox360Addons.Installed>()) == null);

            // Installed: Xenia's layout, content/<profile>/<title>/<type>/<file> with headers under Headers/.
            string storage = Path.Combine(root, "storage");
            string shared = Path.Combine(storage, "content", "0000000000000000", title.ToString("X8"));
            Directory.CreateDirectory(Path.Combine(shared, "000B0000"));
            Directory.CreateDirectory(Path.Combine(shared, "00000002"));
            Directory.CreateDirectory(Path.Combine(shared, "Headers", "000B0000"));
            string tu2 = Write(Path.Combine(shared, "000B0000"), "TU2", Package("CON ", Xbox360Content.ContentTitleUpdate, title, "Title Update 2", "Sample Game", media, 2));
            string tu2Header = Write(Path.Combine(shared, "Headers", "000B0000"), "TU2.header", new byte[16]);
            File.Copy(dlc, Path.Combine(shared, "00000002", "DLCPKG"));
            var installed = Xbox360Addons.List(title, storage);
            Check("add-ons: the installed list reads DLC and the title update",
                installed.Count == 2 && installed[0].Name == "Extra Pack" && installed[1].ContentType == Xbox360Content.ContentTitleUpdate
                && installed[1].Version == 2, string.Join(", ", installed.Select(i => i.Name)));
            Check("add-ons: an installed package is not offered again",
                Xbox360Addons.Refusal(Get("DLCPKG"), game, installed) == "Installed already.");
            var older = Xbox360Addons.Refusal(new Xbox360Addons.Candidate(tu2, null,
                Xbox360Content.ReadPackage(tu2)! with { Version = 1 }, 1), game, installed);
            Check("add-ons: an older title update than the installed one is refused", older?.Contains("newer title update") == true, older);
            Check("add-ons: a newer title update replaces the installed one",
                Xbox360Addons.ReplacedBy(Get("TU3"), installed).Select(i => i.Path).SequenceEqual(new[] { tu2 }));
            var near = Xbox360Addons.FoundNear(gamePkg, game, installed);
            Check("add-ons: near the game = its add-ons in its folder, not installed yet (not the game, not another game's)",
                near.Select(n => n.FileName).OrderBy(n => n).SequenceEqual(new[] { "TU3", "TUOTHER" }),
                string.Join(", ", near.Select(n => n.FileName)));
            Xbox360Addons.Remove(installed[1]);
            Check("add-ons: removing deletes the package and its header", !File.Exists(tu2) && !File.Exists(tu2Header));

            var result = new Xbox360AddonInstall.Result(new List<(Xbox360Addons.Candidate, string)>(),
                new List<(Xbox360Addons.Candidate, string)> { (Get("OTHERDLC"), "this add-on is for \"Other Game\", not \"Sample Game\".") }, false);
            Check("add-ons: a refusal's status line names the add-on and why",
                result.StatusLine("Sample Game") == "\"Map Pack\" not installed: this add-on is for \"Other Game\", not \"Sample Game\".", result.StatusLine("Sample Game"));
            Xbox360Addons.Progress? p = null; Xbox360Addons.Outcome? o = null, f = null;
            Xbox360Addons.ParseLine(Xbox360Addons.ProgressLine(1, 50, 100), 0, x => p = x, _ => { });
            Xbox360Addons.ParseLine(Xbox360Addons.OutcomeLine(0, "/a b/c", null), 0, _ => { }, x => o = x);
            Xbox360Addons.ParseLine(Xbox360Addons.OutcomeLine(2, null, "no \"room\""), 0, _ => { }, x => f = x);
            Check("add-ons: installer lines read back", p == new Xbox360Addons.Progress(1, 50, 100)
                && o == new Xbox360Addons.Outcome(0, "/a b/c", null) && f == new Xbox360Addons.Outcome(2, null, "no \"room\""));
        }

        // `--addon-install CORE PACKAGE...`: the real installer (the child process and the core) into a temporary
        // storage folder, then the installed list and a removal.
        private static void AddonInstall(string core, string[] packages)
        {
            string storage = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "emutastic-addon-test-" + Environment.ProcessId);
            try
            {
                var progress = 0;
                var outcomes = Xbox360Addons.InstallInChildAsync(core, storage, packages, _ => progress++).GetAwaiter().GetResult();
                foreach (var o in outcomes.OrderBy(o => o.Index))
                    Console.WriteLine($"  [{o.Index}] {packages[o.Index]}: {(o.Error == null ? "installed at " + o.Where : "not installed: " + o.Error)}");
                Check("real install: every package answered", outcomes.Count == packages.Length);
                Check("real install: progress reported", progress > 0, progress.ToString());
                var ok = outcomes.Where(o => o.Error == null).ToList();
                Check("real install: installed files exist", ok.All(o => File.Exists(o.Where!)));
                foreach (uint t in ok.Select(o => Xbox360Content.ReadPackage(o.Where!)!.TitleId).Distinct().ToList())
                {
                    var list = Xbox360Addons.List(t, storage);
                    Console.WriteLine($"  installed for {t:X8}: {string.Join(", ", list.Select(i => $"{i.Kind} \"{i.Name}\" {i.Bytes} bytes"))}");
                    // Games installed this way are not add-ons and are not listed.
                    Check($"real install: listed for {t:X8}", list.Count == ok.Count(o => Xbox360Content.ReadPackage(o.Where!) is { } i
                        && i.TitleId == t && i.ContentType is Xbox360Content.ContentDlc or Xbox360Content.ContentTitleUpdate));
                    foreach (var i in list) Xbox360Addons.Remove(i);
                    Check($"real install: removed for {t:X8}", Xbox360Addons.List(t, storage).Count == 0);
                }
            }
            finally { try { Directory.Delete(storage, recursive: true); } catch { } }
        }

        private static byte[] Package(string magic, uint contentType, uint titleId, string displayName, string titleName,
                                      uint mediaId = 0, uint version = 0)
        {
            var h = new byte[0x2000];
            BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x354), mediaId);
            BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x358), version);
            Encoding.ASCII.GetBytes(magic).CopyTo(h, 0);
            BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x344), contentType);
            BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x360), titleId);
            Encoding.BigEndianUnicode.GetBytes(displayName).CopyTo(h, 0x411);
            Encoding.BigEndianUnicode.GetBytes(titleName).CopyTo(h, 0x1691);
            return h;
        }
    }
}

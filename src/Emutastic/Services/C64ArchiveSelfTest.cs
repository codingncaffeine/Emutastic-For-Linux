using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Emutastic.Services
{
    /// <summary>
    /// `Emutastic --selftest-c64-archives [archive.zip ...]`: zipped C64 games and loose disk sides become one game,
    /// checked on made-up archives; each real archive given is unpacked and its playlist printed. Works in a
    /// temporary folder only. Exit 0 = pass.
    /// `Emutastic --selftest-c64-archives --library archive.zip ... --portable` (a test copy only) imports the
    /// archives through the importer, the first with the C64 page's hint and the rest without, and adds an entry
    /// that points at the first archive itself, as imports did before archives were unpacked.
    /// </summary>
    public static class C64ArchiveSelfTest
    {
        public static int Run(string[] realArchives)
        {
            if (realArchives.Length > 1 && realArchives[0] == "--library") return RunLibrary(realArchives[1..]);
            int fails = 0;
            void Check(bool ok, string what) { Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {what}"); if (!ok) fails++; }
            string root = Path.Combine(Path.GetTempPath(), $"emutastic-c64-archives-{Environment.ProcessId}");
            string output = Path.Combine(root, "out");
            Directory.CreateDirectory(output);
            string Zip(string name, params string[] entries)
            {
                string path = Path.Combine(root, name + ".zip");
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (string e in entries)
                {
                    using var s = zip.CreateEntry(e).Open();
                    s.Write(System.Text.Encoding.UTF8.GetBytes("content of " + e));
                }
                return path;
            }
            string[] Listed(string? m3u) => m3u == null ? Array.Empty<string>() : M3uBundler.GetReferencedAbsolutePaths(m3u).ToArray();
            try
            {
                Console.WriteLine("=== C64 archives self-test ===");
                string? one = C64Archive.Extract(Zip("One (USA)", "One (USA).nib", "readme.txt"), output);
                Check(one != null && Path.GetFileName(one) == "One (USA).nib" && File.ReadAllText(one) == "content of One (USA).nib", "one disk: the disk itself");

                string sidesZip = Zip("Many (USA)", Enumerable.Range(1, 10).Reverse().Select(i => $"Many (USA) (Side {i}).nib").ToArray());
                string? many = C64Archive.Extract(sidesZip, output);
                Check(Path.GetFileName(many) == "Many (USA).m3u", "ten sides: one playlist, named after the archive with its region");
                Check(Listed(many).Select(Path.GetFileName).SequenceEqual(Enumerable.Range(1, 10).Select(i => $"Many (USA) (Side {i}).nib")), "the sides are in order, 2 before 10");
                Check(Listed(many).All(File.Exists), "every side is there");
                File.WriteAllText(many!, "Many (USA) (Side 2).nib\n");
                Check(C64Archive.Extract(sidesZip, output) == many && Listed(many).Length == 1, "a playlist the user changed is kept");

                string? named = C64Archive.Extract(Zip("Sys", "Sys (Apps).nib", "Sys (System).nib"), output);
                Check(Path.GetFileName(Listed(named).FirstOrDefault() ?? "") == "Sys (System).nib", "named disks: the system disk first");
                Check(C64Archive.Extract(Zip("Tapes", "a.tap", "b.tap"), output) == null, "two tapes: refused");
                Check(C64Archive.Extract(Zip("Nothing", "readme.txt"), output) == null, "nothing for a C64: refused");
                Check(Path.GetFileName(C64Archive.Extract(Zip("Climb", "../../Climb.d64"), output)) == "Climb.d64"
                      && File.Exists(Path.Combine(output, "Climb.d64")), "an entry that points outside stays inside the folder");

                string[] Bundle(params string[] names) =>
                    M3uBundler.FindBundles(names.Select(n => Path.Combine(root, n)))
                        .Select(b => b.BaseTitle + ": " + string.Join(", ", b.Discs.Select(d => Path.GetFileName(d.Path)))).ToArray();
                Check(Bundle("Demo (2008)(Side B).d64", "Demo (2008)(Side A).d64").SequenceEqual(new[] { "Demo (2008): Demo (2008)(Side A).d64, Demo (2008)(Side B).d64" }), "loose files: Side A and Side B");
                Check(Bundle("G (Disk 2 Side A).g64", "G (Disk 1 Side B).g64", "G (Disk 1 Side A).g64").SequenceEqual(new[] { "G: G (Disk 1 Side A).g64, G (Disk 1 Side B).g64, G (Disk 2 Side A).g64" }), "loose files: disks with sides");
                Check(Bundle("G (Disk 1 of 2)(Side A).d64", "G (Disk 2 of 2)(Side A).d64").Length == 1, "loose files: Disk 1 of 2 (Side A)");
                Check(Bundle("G (Side 2).nib", "G (Side 3).nib").Length == 0, "side 1 missing: not one game");
                Check(Bundle("G (Side 1).nib", "H (Side 2).nib").Length == 0, "different games stay apart");
                var options = new System.Collections.Generic.Dictionary<string, string> { [C64VideoStandard.OptionKey] = "auto" };
                C64VideoStandard.Apply("C64", "", options);
                Check(options[C64VideoStandard.OptionKey] == "auto", "video standard automatic: the shared option stays");
                C64VideoStandard.Apply("C64", "nonsense", options);
                Check(options[C64VideoStandard.OptionKey] == "auto", "video standard unknown: the shared option stays");
                C64VideoStandard.Apply("C64", "ntsc", options);
                Check(options[C64VideoStandard.OptionKey] == "ntsc", "video standard NTSC wins over the shared option");
                Check(Bundle("Game (Disc 1).cue", "Game (Disc 2).cue").Length == 1, "CDs are still bundled");
                string gone = Path.Combine(root, "gone.nib");
                var known = C64Archive.InLibrary(new[]
                {
                    new Models.Game { Console = "C64", RomPath = sidesZip, OriginalSourcePath = "" },
                    new Models.Game { Console = "C64", RomPath = one!, OriginalSourcePath = "launched.zip" },
                    new Models.Game { Console = "C64", RomPath = gone, OriginalSourcePath = "gone.zip" },
                    new Models.Game { Console = "NES", RomPath = one!, OriginalSourcePath = "other.zip" },
                });
                Check(known.SetEquals(new[] { sidesZip, "launched.zip" }), "archives already in the library are known, except when the game's file is gone");

                foreach (string real in realArchives)
                {
                    string? r = C64Archive.Extract(real, output);
                    Check(r != null && File.Exists(r), $"{Path.GetFileName(real)} -> {Path.GetFileName(r)}");
                    if (r != null && r.EndsWith(".m3u")) foreach (string d in Listed(r)) Console.WriteLine("         " + Path.GetFileName(d));
                }
            }
            finally { try { Directory.Delete(root, true); } catch { } }
            Console.WriteLine(fails == 0 ? "=== PASS ===" : $"=== FAIL ({fails}) ===");
            return fails == 0 ? 0 : 1;
        }

        private static int RunLibrary(string[] archives)
        {
            if (!AppPaths.IsPortable) { Console.WriteLine("refused: --library needs --portable"); return 2; }
            int fails = 0;
            void Check(bool ok, string what) { Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {what}"); if (!ok) fails++; }
            App.Configuration = new Emutastic.Configuration.JsonConfigurationService();
            System.Threading.Tasks.Task.Run(() => App.Configuration.LoadAsync()).GetAwaiter().GetResult();
            var db = new DatabaseService();
            var importer = new ImportService(db, new CoreManager(App.Configuration), App.Configuration);
            using var drained = new System.Threading.ManualResetEventSlim(false);
            importer.ImportQueueDrained += () => drained.Set();
            void Import(string path, string? hint)
            {
                drained.Reset();
                importer.ImportFilesAsync(new[] { path }, hint);
                Check(drained.Wait(TimeSpan.FromSeconds(40)), $"import finished: {Path.GetFileName(path)} (hint {hint ?? "none"})");
            }
            for (int i = 0; i < archives.Length; i++) Import(archives[i], i == 0 ? "C64" : null);
            Import(archives[0], "C64");   // again: still one entry
            foreach (string a in archives)
            {
                var rows = db.GetAllGames().Where(g => g.OriginalSourcePath == a).ToList();
                Check(rows.Count == 1, $"{Path.GetFileName(a)}: one library entry ({rows.Count})");
                if (rows.Count == 0) continue;
                Check(rows[0].Console == "C64" && File.Exists(rows[0].RomPath) && !ZipRomExtractor.IsArchiveExtension(Path.GetExtension(rows[0].RomPath)),
                      $"\"{rows[0].Title}\" starts {Path.GetFileName(rows[0].RomPath)}");
            }
            db.InsertGame(new Models.Game { Title = "Old Entry", Console = "C64", Manufacturer = "Commodore", RomPath = archives[0], OriginalSourcePath = archives[0], RomHash = "oldentry" });
            Console.WriteLine(fails == 0 ? "=== PASS ===" : $"=== FAIL ({fails}) ===");
            return fails == 0 ? 0 : 1;
        }
    }
}

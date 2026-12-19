using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace Emutastic.Services
{
    /// <summary>
    /// Standard names for Xbox 360 games, from two DATs in the DATs folder, without hashing any file:
    /// <list type="bullet">
    /// <item>Packages (Arcade, indie, Games on Demand, add-ons): libretro-database's "Microsoft - Xbox 360" DAT, whose
    /// entries are named title ID + content type + the package's file name, exactly the folder layout on disk
    /// (&lt;title id&gt;/&lt;content type&gt;/&lt;file&gt;); the file size confirms.</item>
    /// <item>Discs: Redump's Xbox 360 DAT (name, size and hashes per disc): the disc's exact size, then a name that
    /// agrees with the game's (its file name, or the name its title ID has) once region and language tags,
    /// punctuation and the like are set aside.</item>
    /// </list>
    /// </summary>
    public static class Xbox360DatNames
    {
        // Files in the DATs folder (named as the Preferences DAT rows save them).
        public const string DiscDatTag = "Xbox 360";              // Redump
        public const string PackageDatTag = "Xbox360Digital";     // libretro-database
        public const string DiscDatRedumpSlug = "xbox360";
        public const string PackageDatUrl =
            "https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/no-intro/Microsoft%20-%20Xbox%20360.dat";

        private static readonly object Gate = new();
        private static DateTime _discStamp, _packageStamp;
        private static Dictionary<string, (string Name, long Size)> _packages = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<long, List<string>> _discsBySize = new();
        private static HashSet<string> _discNames = new(StringComparer.Ordinal);
        // Title ID + content type -> the names the DAT gives packages of that pair.
        private static Dictionary<string, HashSet<string>> _packagesByTitle = new(StringComparer.OrdinalIgnoreCase);

        private static readonly Regex Hex8 = new("^[0-9A-Fa-f]{8}$", RegexOptions.CultureInvariant);

        public static string DiscDatPath => Path.Combine(AppPaths.GetDatsFolder(), DiscDatTag + ".dat");
        public static string PackageDatPath => Path.Combine(AppPaths.GetDatsFolder(), PackageDatTag + ".dat");

        /// <summary>
        /// The standard name of the game at <paramref name="path"/>, or null when the DATs do not know it. For a disc,
        /// <paramref name="knownNames"/> are names the game is already known by (its file name, the name of its title
        /// ID): one has to agree with the DAT entry of the disc's size.
        /// </summary>
        public static string? Lookup(string path, params string?[] knownNames)
        {
            Load();
            long size;
            try { size = new FileInfo(path).Length; } catch { return null; }

            string file = Path.GetFileName(path);
            string? type = Path.GetFileName(Path.GetDirectoryName(path));
            string? title = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path)));
            // A package outside the <title id>/<content type>/ layout: its header says both (a fixed-offset read).
            if (Path.GetExtension(path).Length == 0 && !(type != null && title != null && Hex8.IsMatch(type) && Hex8.IsMatch(title))
                && Xbox360Content.ReadPackage(path) is { } header)
            {
                title = $"{header.TitleId:X8}";
                type = $"{header.ContentType:X8}";
            }
            if (Path.GetExtension(path).Length == 0 && type != null && title != null && Hex8.IsMatch(type) && Hex8.IsMatch(title))
            {
                lock (Gate)
                {
                    if (_packages.TryGetValue(title + type + file, out var entry) && (entry.Size == 0 || entry.Size == size))
                        return entry.Name;
                    // Another release of the package (the DAT lists one file per game): the title ID and content type
                    // still name the game when the DAT has one name for them.
                    if (_packagesByTitle.TryGetValue(title + type, out var names) && names.Count == 1)
                        return names.First();
                }
                return null;
            }

            // A disc named exactly as Redump names it.
            string stem = Path.GetFileNameWithoutExtension(file);
            List<string>? sameSize;
            lock (Gate)
            {
                if (_discNames.Contains(stem)) return stem;
                _discsBySize.TryGetValue(size, out sameSize);
            }
            if (sameSize == null) return null;
            var keys = knownNames.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Key(n!)).Where(k => k.Length > 0)
                                 .Distinct().ToList();
            // A disc of several: its number has to agree too.
            int? disc = DiscNumber(file);
            var hits = sameSize.Where(name => keys.Contains(Key(name)) && DiscNumber(name) == disc).Distinct().ToList();
            if (hits.Count <= 1) return hits.FirstOrDefault();
            // Releases for several regions of one size: the game's title without the region tags (and its disc).
            var titles = hits.Select(TitlePart).Distinct(StringComparer.Ordinal).ToList();
            return titles.Count == 1 ? titles[0] + (disc is int n ? $" (Disc {n})" : "") : null;
        }

        // "Gears of War 2 (USA, Canada) (En,Fr)" -> "Gears of War 2".
        private static string TitlePart(string name)
        {
            int paren = name.IndexOf(" (", StringComparison.Ordinal);
            return paren > 0 ? name[..paren] : name;
        }

        /// <summary>
        /// A name as a comparison key: without (tags) and [tags], "The"/"A" at either end, punctuation and spaces,
        /// with &amp; as "and" and the Roman numerals II-X as digits ("Fable II" and "Fable 2" agree).
        /// </summary>
        public static string Key(string name)
        {
            string s = Regex.Replace(name, @"\.(iso|xex)$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\(.*?\)|\[.*?\]", " ");
            s = s.Replace("&", " and ");
            s = Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();
            string[] roman = { "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix", "x" };
            var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w =>
            {
                int r = Array.IndexOf(roman, w);
                return r >= 0 ? (r + 2).ToString() : w;
            }).ToList();
            if (words.Count > 1 && (words[0] == "the" || words[0] == "a")) words.RemoveAt(0);
            if (words.Count > 1 && words[^1] == "the") words.RemoveAt(words.Count - 1);
            return string.Concat(words);
        }

        private static int? DiscNumber(string name)
        {
            var m = Regex.Match(name, @"[\(\[]\s*(?:disc|disk)\s*(\d+)", RegexOptions.IgnoreCase);
            return m.Success ? int.Parse(m.Groups[1].Value) : null;
        }

        // (Re)reads a DAT when its file changed (a download in Preferences or at import).
        private static void Load()
        {
            lock (Gate)
            {
                DateTime disc = Stamp(DiscDatPath), package = Stamp(PackageDatPath);
                if (disc != _discStamp)
                {
                    _discsBySize = ReadRedump(DiscDatPath);
                    _discNames = _discsBySize.Values.SelectMany(v => v).ToHashSet(StringComparer.Ordinal);
                    _discStamp = disc;
                }
                if (package != _packageStamp)
                {
                    _packages = ReadClrmamepro(PackageDatPath);
                    _packagesByTitle = new(StringComparer.OrdinalIgnoreCase);
                    foreach (var (key, entry) in _packages)
                        if (key.Length > 16 && Hex8.IsMatch(key[..8]) && Hex8.IsMatch(key[8..16]))
                        {
                            if (!_packagesByTitle.TryGetValue(key[..16], out var set))
                                _packagesByTitle[key[..16]] = set = new HashSet<string>(StringComparer.Ordinal);
                            set.Add(entry.Name);
                        }
                    _packageStamp = package;
                }
            }
        }

        private static DateTime Stamp(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

        // Redump (Logiqx XML): <game name="..."><rom name="... .iso" size="..."/></game>.
        private static Dictionary<long, List<string>> ReadRedump(string path)
        {
            var bySize = new Dictionary<long, List<string>>();
            if (!File.Exists(path)) return bySize;
            try
            {
                using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
                string? game = null;
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element) continue;
                    if (reader.Name == "game") game = reader.GetAttribute("name");
                    else if (reader.Name == "rom" && game != null
                             && long.TryParse(reader.GetAttribute("size"), out long size))
                    {
                        if (!bySize.TryGetValue(size, out var list)) bySize[size] = list = new List<string>();
                        list.Add(game);
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[Xbox 360 DAT] {path}: {ex.Message}"); }
            return bySize;
        }

        // clrmamepro: game ( name "..." ... rom ( name KEY size N ... ) ).
        private static readonly Regex GameName = new("^\\s*name \"(.*)\"\\s*$", RegexOptions.CultureInvariant);
        private static readonly Regex RomLine = new("^\\s*rom \\( name \"?([^\" ]+)\"? size (\\d+)", RegexOptions.CultureInvariant);

        private static Dictionary<string, (string, long)> ReadClrmamepro(string path)
        {
            var packages = new Dictionary<string, (string, long)>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return packages;
            try
            {
                string? game = null;
                foreach (string line in File.ReadLines(path))
                {
                    if (line.StartsWith("game (", StringComparison.Ordinal)) { game = null; continue; }
                    if (game == null && GameName.Match(line) is { Success: true } g) { game = g.Groups[1].Value; continue; }
                    if (game != null && RomLine.Match(line) is { Success: true } r)
                        packages.TryAdd(r.Groups[1].Value, (game, long.Parse(r.Groups[2].Value)));
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[Xbox 360 DAT] {path}: {ex.Message}"); }
            return packages;
        }

        /// <summary>
        /// Downloads the two DATs when they are missing (once per app run, quietly: names then fall back to the game's
        /// own). Returns when both are present or the attempt is over.
        /// </summary>
        public static Task EnsureDatsAsync()
        {
            lock (Gate) return _ensuring ??= Task.Run(async () =>
            {
                if (!File.Exists(DiscDatPath))
                    await DatDownloader.TryDownloadAsync($"http://redump.org/datfile/{DiscDatRedumpSlug}/", DiscDatPath);
                if (!File.Exists(PackageDatPath))
                    await DatDownloader.TryDownloadAsync(PackageDatUrl, PackageDatPath);
            });
        }
        private static Task? _ensuring;
    }

    /// <summary>Fetches a DAT to a file: redump.org's zips unwrapped to their .dat, raw DATs as they come.</summary>
    public static class DatDownloader
    {
        public static async Task DownloadAsync(string url, string datPath, CancellationToken cancel = default)
        {
            using var http = new System.Net.Http.HttpClient();
            http.DefaultRequestHeaders.Add("User-Agent", "Emutastic");
            byte[] bytes = await http.GetByteArrayAsync(url, cancel);
            // redump.org serves DATs as a .zip holding one .dat; the matchers parse the saved file as a DAT.
            if (bytes.Length > 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K' && bytes[2] == 0x03 && bytes[3] == 0x04)
            {
                using var zipMs = new MemoryStream(bytes);
                using var archive = new System.IO.Compression.ZipArchive(zipMs, System.IO.Compression.ZipArchiveMode.Read);
                var entry = archive.Entries.FirstOrDefault(e =>
                                e.Name.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) ||
                                e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                            ?? archive.Entries.FirstOrDefault()
                            ?? throw new InvalidDataException("Downloaded archive was empty.");
                using var entryStream = entry.Open();
                using var outMs = new MemoryStream();
                await entryStream.CopyToAsync(outMs, cancel);
                bytes = outMs.ToArray();
            }
            // Written whole under a temporary name first: a reader never sees half a DAT.
            string temp = datPath + ".part";
            await File.WriteAllBytesAsync(temp, bytes, cancel);
            File.Move(temp, datPath, overwrite: true);
        }

        public static async Task<bool> TryDownloadAsync(string url, string datPath)
        {
            try { await DownloadAsync(url, datPath); return true; }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[DAT] {url}: {ex.Message}");
                return false;
            }
        }
    }
}

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Emutastic.Services
{
    /// <summary>
    /// Recognizes Xbox 360 games among a folder's files: disc images by the XDVDFS volume descriptor of their game
    /// partition, and console packages (STFS: "CON ", "LIVE", "PIRS") by the content type in their header. Arcade
    /// titles (000D0000) and Games on Demand (00007000) are games; add-ons (DLC 00000002, title updates 000B0000)
    /// are not, and belong to the add-on manager. The header layout is the public STFS one (Free60).
    /// </summary>
    public static class Xbox360Content
    {
        public const uint ContentArcade = 0x000D0000;
        public const uint ContentGamesOnDemand = 0x00007000;
        public const uint ContentDlc = 0x00000002;
        public const uint ContentTitleUpdate = 0x000B0000;

        public sealed record PackageInfo(uint ContentType, uint TitleId, string DisplayName, string TitleName,
                                         uint MediaId = 0, uint Version = 0)
        {
            public bool IsGame => ContentType is ContentArcade or ContentGamesOnDemand;
            /// <summary>The name to show: the package's display name, else its title's name.</summary>
            public string Name => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : TitleName;
        }

        private static ReadOnlySpan<byte> XdvdfsMagic => "MICROSOFT*XBOX*MEDIA"u8;

        // Where the volume descriptor sits: the game partition of an XGD2 and an XGD3 disc (0xFD90000 and 0x2080000,
        // plus sector 32), and a rebuilt image that holds only the game partition.
        private const long Xgd2Descriptor = 0xFDA0000;
        private const long Xgd3Descriptor = 0x2090000;
        private const long PartitionOnlyDescriptor = 0x10000;

        /// <summary>True for an Xbox 360 disc image. A rebuilt image (game partition only) has the same layout as an
        /// original Xbox one, so it counts only when its root folder holds default.xex.</summary>
        public static bool IsDisc(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (HasMagicAt(fs, Xgd2Descriptor) || HasMagicAt(fs, Xgd3Descriptor)) return true;
                return HasMagicAt(fs, PartitionOnlyDescriptor) && RootHolds(fs, 0, "default.xex");
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>The package header of a console content file, or null when the file is not one.</summary>
        public static PackageInfo? ReadPackage(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return ReadPackage(fs);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>The package header of a zip that holds exactly one console content file (how add-ons are often
        /// kept), read without extracting it; null for any other zip.</summary>
        public static PackageInfo? ReadPackageInZip(string zipPath)
        {
            try
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
                System.IO.Compression.ZipArchiveEntry? only = null;
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith('/')) continue;
                    if (only != null) return null;
                    only = entry;
                }
                if (only == null || Path.GetExtension(only.Name).Length != 0) return null;
                using var stream = only.Open();
                return ReadPackage(stream);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidDataException) { return null; }
        }

        /// <summary>The package header at the start of a stream, or null when it is not one.</summary>
        public static PackageInfo? ReadPackage(Stream stream)
        {
            var header = new byte[0x1712];
            int got = 0;
            while (got < header.Length)
            {
                int n = stream.Read(header, got, header.Length - got);
                if (n <= 0) return null;
                got += n;
            }
            return ReadPackageHeader(header);
        }

        /// <summary>A package header from its first 0x1712 bytes, or null when they are not one.</summary>
        public static PackageInfo? ReadPackageHeader(byte[] header)
        {
            if (header.Length < 0x1712) return null;
            string magic = Encoding.ASCII.GetString(header, 0, 4);
            if (magic != "CON " && magic != "LIVE" && magic != "PIRS") return null;
            uint contentType = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x344));
            uint titleId = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x360));
            // The execution info: media ID, version, base version, title ID.
            uint mediaId = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x354));
            uint version = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x358));
            return new PackageInfo(contentType, titleId, Utf16Name(header, 0x411), Utf16Name(header, 0x1691),
                                   mediaId, version);
        }

        /// <summary>What a content type is, in words.</summary>
        public static string Kind(uint contentType) => contentType switch
        {
            ContentArcade => "Arcade game",
            ContentGamesOnDemand => "Games on Demand",
            ContentDlc => "DLC",
            ContentTitleUpdate => "title update",
            _ => $"content 0x{contentType:X8}",
        };

        /// <summary>
        /// Whether <paramref name="path"/> is an Xbox 360 game Emutastic lists, and the title to list it under (null:
        /// the file's own name). Disc images, packages of an Arcade title or Games on Demand, and an extracted game's
        /// default.xex (listed under its folder's name).
        /// </summary>
        public static bool IsGame(string path, out string? title)
        {
            title = null;
            string ext = Path.GetExtension(path);
            if (ext.Equals(".iso", StringComparison.OrdinalIgnoreCase)) return IsDisc(path);
            if (ext.Equals(".xex", StringComparison.OrdinalIgnoreCase))
            {
                if (!Path.GetFileName(path).Equals("default.xex", StringComparison.OrdinalIgnoreCase)) return false;
                title = Path.GetFileName(Path.GetDirectoryName(path));
                return true;
            }
            // Packages have no extension (their name is a hash).
            if (ext.Length != 0) return false;
            var package = ReadPackage(path);
            if (package is not { IsGame: true }) return false;
            title = package.Name;
            return true;
        }

        /// <summary>
        /// The title ID of an Xbox 360 game or add-on: from a package's header, or from the execution info in the
        /// header of default.xex (inside a disc image's root, or the file itself). Null when there is none to read.
        /// </summary>
        public static uint? TitleId(string path) => Execution(path)?.TitleId;

        /// <summary>
        /// The title ID and media ID (which edition of the game, the key its title updates are made for) of an Xbox 360
        /// game or add-on, read as <see cref="TitleId"/> reads it. Null when there is none to read.
        /// </summary>
        public static (uint TitleId, uint MediaId)? Execution(string path)
        {
            try
            {
                string ext = Path.GetExtension(path);
                if (ext.Length == 0) return ReadPackage(path) is { } package ? (package.TitleId, package.MediaId) : null;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (ext.Equals(".xex", StringComparison.OrdinalIgnoreCase)) return XexExecution(fs, 0);
                if (!ext.Equals(".iso", StringComparison.OrdinalIgnoreCase)) return null;
                foreach (long at in new[] { Xgd2Descriptor, Xgd3Descriptor, PartitionOnlyDescriptor })
                {
                    if (!HasMagicAt(fs, at)) continue;
                    long partition = at - PartitionOnlyDescriptor;
                    Span<byte> descriptor = stackalloc byte[28];
                    fs.Seek(at, SeekOrigin.Begin);
                    fs.ReadExactly(descriptor);
                    uint rootSector = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[20..]);
                    uint rootSize = Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(descriptor[24..]), 1u << 20);
                    var table = new byte[rootSize];
                    fs.Seek(partition + (long)rootSector * 2048, SeekOrigin.Begin);
                    fs.ReadExactly(table);
                    // A directory entry: left, right (u16), start sector, size (u32), attributes, name length (u8),
                    // name. Find the name with its length byte in front of it.
                    int name = IndexOfIgnoreCase(table, "\u000Bdefault.xex");
                    if (name < 9) return null;
                    uint xexSector = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(name - 9));
                    return XexExecution(fs, partition + (long)xexSector * 2048);
                }
                return null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        // The XEX2 header lists optional headers as (key, value) pairs; the execution info (key 0x00040006) holds
        // the media ID first and the title ID 12 bytes in. Big-endian throughout.
        private static (uint TitleId, uint MediaId)? XexExecution(FileStream fs, long xexStart)
        {
            var header = new byte[0x1000];
            fs.Seek(xexStart, SeekOrigin.Begin);
            if (fs.Read(header, 0, header.Length) < 24) return null;
            if (Encoding.ASCII.GetString(header, 0, 4) != "XEX2") return null;
            uint count = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20));
            for (int i = 0; i < count && 32 + 8 * i <= header.Length; i++)
            {
                uint key = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(24 + 8 * i));
                if (key != 0x00040006) continue;
                uint offset = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(28 + 8 * i));
                Span<byte> info = stackalloc byte[16];
                fs.Seek(xexStart + offset, SeekOrigin.Begin);
                if (fs.Read(info) != info.Length) return null;
                return (BinaryPrimitives.ReadUInt32BigEndian(info[12..]), BinaryPrimitives.ReadUInt32BigEndian(info));
            }
            return null;
        }

        private static int IndexOfIgnoreCase(byte[] data, string ascii)
            => Encoding.Latin1.GetString(data).IndexOf(ascii, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// What tells one Xbox or Xbox 360 disc image from another: the game partition's volume descriptor (it holds
        /// the disc's mastering time) and its root directory table. Discs of one layout share their size and the
        /// filler at both ends, so a fingerprint of the ends alone makes every one of them a duplicate of the first.
        /// Null when the file is not an XDVDFS disc image.
        /// </summary>
        public static byte[]? DiscIdentity(FileStream fs)
        {
            foreach (long at in new[] { Xgd2Descriptor, Xgd3Descriptor, 0x18310000L, PartitionOnlyDescriptor })
            {
                if (!HasMagicAt(fs, at)) continue;
                var descriptor = new byte[0x800];
                fs.Seek(at, SeekOrigin.Begin);
                if (fs.Read(descriptor, 0, descriptor.Length) != descriptor.Length) return null;
                uint rootSector = BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(20));
                uint rootSize = Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(24)), 0x10000u);
                long rootAt = at - PartitionOnlyDescriptor + (long)rootSector * 2048;
                var identity = new byte[descriptor.Length + rootSize];
                descriptor.CopyTo(identity, 0);
                if (rootSize > 0 && rootAt >= 0 && rootAt + rootSize <= fs.Length)
                {
                    fs.Seek(rootAt, SeekOrigin.Begin);
                    fs.ReadExactly(identity, descriptor.Length, (int)rootSize);
                }
                return identity;
            }
            return null;
        }

        /// <summary>XboxUnity's list of community covers for a title (JSON; no account).</summary>
        public static string XboxUnityCoverListUrl(uint titleId)
            => $"https://xboxunity.net/Resources/Lib/CoverInfo.php?titleid={titleId:X8}";

        /// <summary>XboxUnity's address for a cover. It answers with a redirect to where the picture is kept (the
        /// title ID's letter case and the file type vary per cover), written malformed: "http:/assets…".</summary>
        public static string XboxUnityCoverUrl(string coverId)
            => $"https://xboxunity.net/Resources/Lib/Cover.php?size=large&cid={Uri.EscapeDataString(coverId)}";

        /// <summary>The picture's address from XboxUnity's redirect: "http:/host/…" (one slash) and plain HTTP made
        /// a proper HTTPS address. Null when the redirect names no XboxUnity host.</summary>
        public static string? RepairXboxUnityRedirect(string? location)
        {
            if (string.IsNullOrWhiteSpace(location)) return null;
            string rest = location.Trim();
            foreach (string prefix in new[] { "https://", "http://", "https:/", "http:/" })
                if (rest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { rest = rest[prefix.Length..]; break; }
            if (!rest.StartsWith("assets.xboxunity.net/", StringComparison.OrdinalIgnoreCase)
                && !rest.StartsWith("xboxunity.net/", StringComparison.OrdinalIgnoreCase)) return null;
            return "https://" + rest;
        }

        /// <summary>The cover to use from XboxUnity's list: an official scan first, then the best rated, then the
        /// first listed. Null when the title has none.</summary>
        public static string? PickXboxUnityCover(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("Covers", out var covers) || covers.ValueKind != System.Text.Json.JsonValueKind.Array)
                    return null;
                string? best = null;
                (int official, int rating) bestRank = (-1, -1);
                foreach (var c in covers.EnumerateArray())
                {
                    string? id = c.TryGetProperty("CoverID", out var idv) ? idv.ToString() : null;
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    int official = c.TryGetProperty("Official", out var o) && o.ToString() == "1" ? 1 : 0;
                    int rating = c.TryGetProperty("Rating", out var r) && int.TryParse(r.ToString(), out int rv) ? rv : 0;
                    if ((official, rating).CompareTo(bestRank) > 0) { best = id; bestRank = (official, rating); }
                }
                return best;
            }
            catch (System.Text.Json.JsonException) { return null; }
        }

        /// <summary>
        /// The front of an XboxUnity cover. Its covers are whole case wraps (back, spine, front: 129 + 14 + 129 mm on an
        /// Xbox 360 case insert), so the front is the right 129/272 of the picture. A picture taller than wide is
        /// already a front and is kept whole. JPEG bytes, or null when the picture can't be read.
        /// </summary>
        public static byte[]? FrontOfCaseWrap(byte[] image)
        {
            using var bitmap = SkiaSharp.SKBitmap.Decode(image);
            if (bitmap == null) return null;
            SkiaSharp.SKBitmap front = bitmap;
            SkiaSharp.SKBitmap? cropped = null;
            if (bitmap.Width > bitmap.Height)
            {
                int x = (int)Math.Round(bitmap.Width * (143.0 / 272.0));
                cropped = new SkiaSharp.SKBitmap(bitmap.Width - x, bitmap.Height);
                if (!bitmap.ExtractSubset(cropped, new SkiaSharp.SKRectI(x, 0, bitmap.Width, bitmap.Height))) return null;
                front = cropped;
            }
            using (cropped)
            using (var img = SkiaSharp.SKImage.FromBitmap(front))
            using (var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 92))
                return data?.ToArray();
        }

        private static bool HasMagicAt(FileStream fs, long at)
        {
            if (fs.Length < at + XdvdfsMagic.Length) return false;
            Span<byte> buf = stackalloc byte[20];
            fs.Seek(at, SeekOrigin.Begin);
            return fs.Read(buf) == buf.Length && buf.SequenceEqual(XdvdfsMagic);
        }

        // Whether the root directory of the XDVDFS partition starting at partitionStart names `fileName`: the
        // descriptor gives the root table's sector and size; its entries hold their names as plain ASCII.
        private static bool RootHolds(FileStream fs, long partitionStart, string fileName)
        {
            Span<byte> descriptor = stackalloc byte[28];
            fs.Seek(partitionStart + PartitionOnlyDescriptor, SeekOrigin.Begin);
            if (fs.Read(descriptor) != descriptor.Length) return false;
            uint rootSector = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[20..]);
            uint rootSize = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[24..]);
            if (rootSize == 0 || rootSize > 1 << 20) return false;
            long at = partitionStart + (long)rootSector * 2048;
            if (at + rootSize > fs.Length) return false;
            var table = new byte[rootSize];
            fs.Seek(at, SeekOrigin.Begin);
            if (fs.Read(table, 0, table.Length) != table.Length) return false;
            return Encoding.ASCII.GetString(table).Contains(fileName, StringComparison.OrdinalIgnoreCase);
        }

        private static string Utf16Name(byte[] header, int at)
        {
            string s = Encoding.BigEndianUnicode.GetString(header, at, 0x80);
            int end = s.IndexOf('\0');
            return (end >= 0 ? s[..end] : s).Trim();
        }
    }
}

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

        public sealed record PackageInfo(uint ContentType, uint TitleId, string DisplayName, string TitleName)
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

        private static PackageInfo? ReadPackage(Stream stream)
        {
            var header = new byte[0x1712];
            int got = 0;
            while (got < header.Length)
            {
                int n = stream.Read(header, got, header.Length - got);
                if (n <= 0) return null;
                got += n;
            }
            string magic = Encoding.ASCII.GetString(header, 0, 4);
            if (magic != "CON " && magic != "LIVE" && magic != "PIRS") return null;
            uint contentType = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x344));
            uint titleId = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x360));
            return new PackageInfo(contentType, titleId, Utf16Name(header, 0x411), Utf16Name(header, 0x1691));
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

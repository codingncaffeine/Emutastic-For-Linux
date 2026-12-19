using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Emutastic.Services
{
    /// <summary>
    /// One-way copy of a standalone Xenia's content folder (profiles, game saves, installed add-ons) into the Xbox 360
    /// core's content folder under Emutastic's saves. Files already there are never overwritten, and Xenia's folder is
    /// only read.
    /// </summary>
    public static class Xbox360XeniaImport
    {
        public sealed record Plan(string Source, string Target, IReadOnlyList<(string Relative, long Bytes)> Files,
                                  long TotalBytes, IReadOnlyList<(string Xuid, string? Gamertag)> Profiles)
        {
            public bool HasWork => Files.Count > 0;
        }

        private static readonly Regex XuidFolder = new("^[0-9A-F]{16}$", RegexOptions.CultureInvariant);
        private const string SharedContent = "0000000000000000";   // add-ons installed for every profile
        private const string ProfileTitle = "FFFE07D1";            // the dashboard: profile packages live under it
        private const string ProfileContentType = "00010000";
        private const string TempSuffix = ".emutastic-copy";

        /// <summary>Standalone Xenia's content folder ($XDG_DATA_HOME/Xenia/content), or null when it has nothing.</summary>
        public static string? XeniaContentFolder()
        {
            string? data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrEmpty(data))
                data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            string folder = Path.Combine(data, "Xenia", "content");
            try { return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() ? folder : null; }
            catch { return null; }
        }

        /// <summary>The core's content folder: &lt;saves&gt;/Xbox 360/xbox360/content (the core's storage under the save folder).</summary>
        public static string EmutasticContentFolder() =>
            Path.Combine(AppPaths.GetFolder("Saves", Xbox360Profile.ConsoleName), "xbox360", "content");

        /// <summary>What a copy from <paramref name="source"/> would bring over. Reads only; run it off the UI thread.</summary>
        public static Plan Survey(string source, string target, string? corePath)
        {
            var files = new List<(string, long)>();
            long total = 0;
            foreach (string path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                if (path.EndsWith(TempSuffix, StringComparison.Ordinal)) continue;
                string rel = Path.GetRelativePath(source, path);
                if (File.Exists(Path.Combine(target, rel))) continue;
                long size = new FileInfo(path).Length;
                files.Add((rel, size));
                total += size;
            }
            var profiles = new List<(string, string?)>();
            foreach (string dir in Directory.EnumerateDirectories(source).OrderBy(d => d, StringComparer.Ordinal))
            {
                string xuid = Path.GetFileName(dir);
                if (!XuidFolder.IsMatch(xuid) || xuid == SharedContent) continue;
                string account = Path.Combine(dir, ProfileTitle, ProfileContentType, xuid, "Account");
                if (!File.Exists(account)) continue;
                profiles.Add((xuid, corePath == null ? null : Gamertag(corePath, account)));
            }
            return new Plan(source, target, files, total, profiles);
        }

        /// <summary>
        /// The profile name to use after an import when none is chosen yet: the first imported profile's (lowest XUID,
        /// the one the core signs in as player 1) when it is a valid name.
        /// </summary>
        public static string? NameFrom(Plan plan) =>
            plan.Profiles.Select(p => p.Gamertag).FirstOrDefault(g => g != null && Xbox360Profile.Problem(g) == null);

        /// <summary>
        /// Copies the plan's files. Each lands under a temporary name and is renamed when complete, so a cancelled or
        /// failed copy leaves no partial file; files done before stay (a later copy skips them).
        /// </summary>
        public static async Task CopyAsync(Plan plan, IProgress<long> copiedBytes, CancellationToken cancel)
        {
            var buffer = new byte[1 << 20];
            long done = 0;
            foreach (var (rel, _) in plan.Files)
            {
                cancel.ThrowIfCancellationRequested();
                string from = Path.Combine(plan.Source, rel), to = Path.Combine(plan.Target, rel);
                if (File.Exists(to)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                string temp = to + TempSuffix;
                try
                {
                    await using (var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true))
                    await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                    {
                        int n;
                        while ((n = await input.ReadAsync(buffer, cancel)) > 0)
                        {
                            await output.WriteAsync(buffer.AsMemory(0, n), cancel);
                            done += n;
                            copiedBytes.Report(done);
                        }
                    }
                    File.Move(temp, to, overwrite: false);
                }
                catch
                {
                    try { File.Delete(temp); } catch { }
                    throw;
                }
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool AccountGamertagFn([MarshalAs(UnmanagedType.LPUTF8Str)] string accountPath, IntPtr output, nuint size);

        /// <summary>A profile's gamertag, read from its Account file by the core (which holds Xenia's decryption).</summary>
        public static string? Gamertag(string corePath, string accountPath)
        {
            IntPtr lib = IntPtr.Zero, buffer = Marshal.AllocHGlobal(64);
            try
            {
                lib = NativeLibrary.Load(corePath);
                if (!NativeLibrary.TryGetExport(lib, "xfe_account_gamertag", out IntPtr fn)) return null;
                var read = Marshal.GetDelegateForFunctionPointer<AccountGamertagFn>(fn);
                if (!read(accountPath, buffer, 64)) return null;
                return Marshal.PtrToStringUTF8(buffer);
            }
            catch { return null; }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                if (lib != IntPtr.Zero) NativeLibrary.Free(lib);
            }
        }

        /// <summary>"4.4 GB", "148 KB": sizes for the copy dialog.</summary>
        public static string Size(long bytes)
        {
            string[] units = { "bytes", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int u = 0;
            while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
            return u == 0 ? $"{bytes} bytes" : $"{v:0.#} {units[u]}";
        }
    }
}

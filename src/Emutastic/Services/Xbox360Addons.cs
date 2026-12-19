using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Emutastic.Services
{
    /// <summary>
    /// Xbox 360 add-ons (DLC and title updates) for one game: what is installed in the core's content folder, what
    /// lies next to the game in the library folder, which packages belong to the game, and the install itself.
    /// Installing is Xenia's own installer in the core (xfe_content_install): in the running game's host when the game
    /// is open, so the game sees the new content at once, else in a short-lived child process
    /// (<c>Emutastic --xbox360-install</c>), so Xenia never runs inside the library app. Listing and removing are
    /// plain folder work on the layout Xenia installs to: content/&lt;profile&gt;/&lt;title ID&gt;/&lt;type&gt;/&lt;file&gt;.
    /// </summary>
    public static class Xbox360Addons
    {
        /// <summary>An add-on installed in the core's content folder.</summary>
        public sealed record Installed(string Path, string Name, uint ContentType, long Bytes, uint Version, uint MediaId)
        {
            public string Kind => ContentType == Xbox360Content.ContentTitleUpdate ? "Title update" : "DLC";
        }

        /// <summary>An add-on package offered for install: a file, or an entry of a zip (extracted when installed).</summary>
        public sealed record Candidate(string Source, string? ZipEntry, Xbox360Content.PackageInfo Info, long Bytes)
        {
            public string FileName => System.IO.Path.GetFileName(ZipEntry ?? Source);
            public string Kind => Info.ContentType switch
            {
                Xbox360Content.ContentTitleUpdate => "Title update",
                Xbox360Content.ContentDlc => "DLC",
                _ => char.ToUpperInvariant(Xbox360Content.Kind(Info.ContentType)[0]) + Xbox360Content.Kind(Info.ContentType)[1..],
            };
            /// <summary>Where it is, short: a zip's name, or a file's last folders.</summary>
            public string Where
            {
                get
                {
                    if (ZipEntry != null) return $"{System.IO.Path.GetFileName(Source)} (zip)";
                    var parts = Source.Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
                    return parts.Length <= 4 ? Source : "…/" + string.Join('/', parts[^4..]);
                }
            }
        }

        /// <summary>The game an add-on is checked against: its title ID and media ID (0 when unknown).</summary>
        public sealed record GameKey(uint TitleId, uint MediaId, string Title);

        /// <summary>The core's storage folder: &lt;saves&gt;/Xbox 360/xbox360 (the core's own folder under its save folder).</summary>
        public static string StorageRoot() =>
            System.IO.Path.Combine(AppPaths.GetFolder("Saves", Xbox360Profile.ConsoleName), "xbox360");

        private static string ContentRoot(string storage) => System.IO.Path.Combine(storage, "content");

        /// <summary>The game behind a library entry, or null when its title ID cannot be read.</summary>
        public static GameKey? KeyFor(string romPath, string title)
        {
            var execution = Xbox360Content.Execution(romPath);
            return execution is { } e ? new GameKey(e.TitleId, e.MediaId, title) : null;
        }

        private static bool IsAddonType(uint type) =>
            type is Xbox360Content.ContentDlc or Xbox360Content.ContentTitleUpdate;

        /// <summary>The add-ons installed for <paramref name="titleId"/>, DLC by name, then title updates.</summary>
        public static List<Installed> List(uint titleId, string? storage = null)
        {
            var result = new List<Installed>();
            string content = ContentRoot(storage ?? StorageRoot());
            if (!Directory.Exists(content)) return result;
            string title = titleId.ToString("X8");
            foreach (string profile in SafeDirectories(content))
            {
                foreach (uint type in new[] { Xbox360Content.ContentDlc, Xbox360Content.ContentTitleUpdate })
                {
                    string folder = System.IO.Path.Combine(profile, title, type.ToString("X8"));
                    if (!Directory.Exists(folder)) continue;
                    foreach (string entry in Directory.EnumerateFileSystemEntries(folder))
                    {
                        if (entry.EndsWith(".data", StringComparison.OrdinalIgnoreCase) && Directory.Exists(entry)) continue;
                        if (File.Exists(entry))
                        {
                            var info = Xbox360Content.ReadPackage(entry);
                            result.Add(new Installed(entry, info?.Name ?? System.IO.Path.GetFileName(entry), type,
                                                     Size(entry), info?.Version ?? 0, info?.MediaId ?? 0));
                        }
                        else if (Directory.Exists(entry))
                        {
                            // Extracted by Xenia (a package it could not keep whole): its header sits under Headers/.
                            string header = System.IO.Path.Combine(profile, title, "Headers", type.ToString("X8"),
                                                                   System.IO.Path.GetFileName(entry) + ".header");
                            var info = File.Exists(header) ? Xbox360Content.ReadPackage(header) : null;
                            result.Add(new Installed(entry, info?.Name ?? System.IO.Path.GetFileName(entry), type,
                                                     Size(entry), info?.Version ?? 0, info?.MediaId ?? 0));
                        }
                    }
                }
            }
            return result.OrderBy(i => i.ContentType == Xbox360Content.ContentTitleUpdate)
                         .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Removes an installed add-on: its package, its data folder and its header, whichever exist.</summary>
        public static void Remove(Installed item)
        {
            if (File.Exists(item.Path)) File.Delete(item.Path);
            else if (Directory.Exists(item.Path)) Directory.Delete(item.Path, recursive: true);
            string data = item.Path + ".data";
            if (Directory.Exists(data)) Directory.Delete(data, recursive: true);
            // <profile>/<title>/<type>/<file> → <profile>/<title>/Headers/<type>/<file>.header
            string? typeFolder = System.IO.Path.GetDirectoryName(item.Path);
            string? titleFolder = typeFolder != null ? System.IO.Path.GetDirectoryName(typeFolder) : null;
            if (titleFolder != null)
            {
                string header = System.IO.Path.Combine(titleFolder, "Headers", System.IO.Path.GetFileName(typeFolder!),
                                                       System.IO.Path.GetFileName(item.Path) + ".header");
                if (File.Exists(header)) File.Delete(header);
            }
        }

        /// <summary>
        /// The add-on packages in what the user picked or dropped: package files, folders (searched through) and zips
        /// (each package inside). Anything else is left out. Reads headers only; run it off the UI thread.
        /// </summary>
        public static List<Candidate> Find(IEnumerable<string> paths, CancellationToken cancel = default)
        {
            var found = new List<Candidate>();
            foreach (string path in paths)
            {
                cancel.ThrowIfCancellationRequested();
                if (Directory.Exists(path))
                {
                    IEnumerable<string> files;
                    try { files = Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    foreach (string file in files)
                    {
                        cancel.ThrowIfCancellationRequested();
                        // The data of an SVOD package comes with its package file.
                        if (file.Contains(".data" + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        AddFile(file, found);
                    }
                }
                else if (File.Exists(path)) AddFile(path, found);
            }
            return found;
        }

        private static void AddFile(string file, List<Candidate> found)
        {
            if (System.IO.Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var zip = ZipFile.OpenRead(file);
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.EndsWith('/') || entry.Length < 0x1712) continue;
                        if (System.IO.Path.GetExtension(entry.Name).Length != 0) continue;
                        using var stream = entry.Open();
                        var info = Xbox360Content.ReadPackage(stream);
                        if (info != null) found.Add(new Candidate(file, entry.FullName, info, entry.Length));
                    }
                }
                catch (IOException) { }
                catch (InvalidDataException) { }
                catch (UnauthorizedAccessException) { }
                return;
            }
            var package = Xbox360Content.ReadPackage(file);
            if (package != null) found.Add(new Candidate(file, null, package, Size(file)));
        }

        /// <summary>
        /// The add-ons for this game lying in the library folder near it, not installed yet: the folder that holds
        /// the game (for a package, the folder above its &lt;title ID&gt;/&lt;type&gt; folders), searched through.
        /// </summary>
        public static List<Candidate> FoundNear(string romPath, GameKey game, IReadOnlyList<Installed> installed,
                                                CancellationToken cancel = default)
        {
            string? folder = System.IO.Path.GetDirectoryName(romPath);
            if (folder == null) return new();
            // <game folder>/<TITLEID>/000D0000/<package>
            string? typeFolder = folder, titleFolder = System.IO.Path.GetDirectoryName(folder);
            if (titleFolder != null && System.IO.Path.GetFileName(titleFolder).Equals(game.TitleId.ToString("X8"), StringComparison.OrdinalIgnoreCase)
                && System.IO.Path.GetFileName(typeFolder).Length == 8)
                folder = System.IO.Path.GetDirectoryName(titleFolder) ?? folder;
            // Never the whole console folder of a loose disc: only a folder of its own.
            var near = Find(new[] { folder }, cancel)
                .Where(c => c.Info.TitleId == game.TitleId && IsAddonType(c.Info.ContentType))
                .Where(c => !IsInstalled(c, installed))
                .ToList();
            return near;
        }

        /// <summary>True when the same package (same file name and size) is installed already.</summary>
        public static bool IsInstalled(Candidate c, IReadOnlyList<Installed> installed) =>
            installed.Any(i => System.IO.Path.GetFileName(i.Path).Equals(c.FileName, StringComparison.OrdinalIgnoreCase)
                               && (i.Bytes == c.Bytes || Directory.Exists(i.Path)));

        /// <summary>
        /// Why a package cannot be installed for this game, or null when it can. Refused: games and other content
        /// types; another game's add-ons (named); a title update for another edition of the game (Xenia would skip
        /// it, and it would hide the right one); an older title update than the one installed; a package already in.
        /// </summary>
        public static string? Refusal(Candidate c, GameKey game, IReadOnlyList<Installed> installed)
        {
            var info = c.Info;
            if (info.IsGame) return "This is a game, not an add-on: add it to the library instead.";
            if (!IsAddonType(info.ContentType))
                return $"This is {Xbox360Content.Kind(info.ContentType)}, not DLC or a title update.";
            if (info.TitleId != game.TitleId)
            {
                string other = string.IsNullOrWhiteSpace(info.TitleName) ? $"title {info.TitleId:X8}" : $"\"{info.TitleName}\"";
                return $"This add-on is for {other}, not \"{game.Title}\".";
            }
            if (IsInstalled(c, installed)) return "Installed already.";
            if (info.ContentType == Xbox360Content.ContentTitleUpdate)
            {
                if (game.MediaId != 0 && info.MediaId != 0 && info.MediaId != game.MediaId)
                    return $"This update is for another edition of \"{game.Title}\" (media ID {info.MediaId:X8}; " +
                           $"this copy is {game.MediaId:X8}).";
                var newer = installed.FirstOrDefault(i => i.ContentType == Xbox360Content.ContentTitleUpdate && i.Version > info.Version);
                if (newer != null)
                    return $"A newer title update is installed (version {Version(newer.Version)}; this one is {Version(info.Version)}).";
            }
            return null;
        }

        /// <summary>The installed title updates a new one replaces: every other one (Xenia applies only one).</summary>
        public static List<Installed> ReplacedBy(Candidate c, IReadOnlyList<Installed> installed) =>
            c.Info.ContentType != Xbox360Content.ContentTitleUpdate ? new()
                : installed.Where(i => i.ContentType == Xbox360Content.ContentTitleUpdate
                                       && !System.IO.Path.GetFileName(i.Path).Equals(c.FileName, StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>A title update's version: the number in its package header (each update counts up).</summary>
        public static string Version(uint v) => v.ToString();

        // ── Install ──────────────────────────────────────────────────────────────────────────────────────

        /// <summary>One package's install, as it goes.</summary>
        public sealed record Progress(int Index, long Done, long Total);

        /// <summary>One package's outcome: Error null = installed (at Where).</summary>
        public sealed record Outcome(int Index, string? Where, string? Error);

        /// <summary>Where zips are unpacked while their packages install: inside the core's folder, on its disk.</summary>
        public static string StagingRoot(string? storage = null) => System.IO.Path.Combine(storage ?? StorageRoot(), "incoming");

        /// <summary>A package file to hand the installer: the file itself, or its zip entry extracted to the staging folder.</summary>
        public static async Task<string> StageAsync(Candidate c, string stagingFolder, IProgress<long>? copied, CancellationToken cancel)
        {
            if (c.ZipEntry == null) return c.Source;
            Directory.CreateDirectory(stagingFolder);
            string target = System.IO.Path.Combine(stagingFolder, System.IO.Path.GetFileName(c.ZipEntry));
            using var zip = ZipFile.OpenRead(c.Source);
            var entry = zip.GetEntry(c.ZipEntry) ?? throw new FileNotFoundException("The package is no longer in the zip.", c.ZipEntry);
            await using (var input = entry.Open())
            await using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
            {
                var buffer = new byte[1 << 20];
                long done = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, cancel)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), cancel);
                    done += n;
                    copied?.Report(done);
                }
            }
            // An SVOD package's data folder sits next to it in the zip.
            string dataPrefix = c.ZipEntry + ".data/";
            foreach (var part in zip.Entries.Where(e => e.FullName.StartsWith(dataPrefix, StringComparison.OrdinalIgnoreCase) && !e.FullName.EndsWith('/')))
            {
                string to = System.IO.Path.Combine(stagingFolder, System.IO.Path.GetFileName(c.ZipEntry) + ".data", part.Name);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
                part.ExtractToFile(to, overwrite: true);
            }
            return target;
        }

        // The line protocol both installers speak, one JSON object per line:
        //   {"i":N,"done":D,"total":T}            progress of package N
        //   {"i":N,"ok":true,"at":"..."}          package N installed
        //   {"i":N,"ok":false,"error":"..."}      package N refused or failed
        public const string LinePrefix = "XBOX360-INSTALL ";

        public static string ProgressLine(int i, ulong done, ulong total) =>
            JsonSerializer.Serialize(new { i, done, total });

        public static string OutcomeLine(int i, string? at, string? error) =>
            error == null ? JsonSerializer.Serialize(new { i, ok = true, at }) : JsonSerializer.Serialize(new { i, ok = false, error });

        /// <summary>Reads one protocol line into progress or an outcome (or neither, for anything else).</summary>
        public static void ParseLine(string json, int indexBase, Action<Progress> onProgress, Action<Outcome> onOutcome)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                int i = root.GetProperty("i").GetInt32() + indexBase;
                if (root.TryGetProperty("ok", out var ok))
                    onOutcome(ok.GetBoolean() ? new Outcome(i, root.GetProperty("at").GetString(), null)
                                              : new Outcome(i, null, root.GetProperty("error").GetString() ?? "failed"));
                else
                    onProgress(new Progress(i, root.GetProperty("done").GetInt64(), root.GetProperty("total").GetInt64()));
            }
            catch (Exception ex) { Trace.WriteLine($"[Xbox 360 add-ons] bad installer line: {ex.Message}: {json}"); }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ProgressFn(ulong done, ulong total, IntPtr user);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint InstallFn([MarshalAs(UnmanagedType.LPUTF8Str)] string storage,
                                        [MarshalAs(UnmanagedType.LPUTF8Str)] string package,
                                        ProgressFn? progress, IntPtr user, IntPtr installed, nuint installedSize,
                                        IntPtr message, nuint messageSize);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CloseFn();

        /// <summary>
        /// Installs packages with the core's xfe_content_install from a loaded core library (the game host's own, or
        /// the child installer's), writing protocol lines to <paramref name="emit"/>. Blocks; run it on its own thread.
        /// </summary>
        public static void InstallWithCore(IntPtr coreHandle, string storage, IReadOnlyList<string> packages, Action<string> emit,
                                           bool close)
        {
            if (!NativeLibrary.TryGetExport(coreHandle, "xfe_content_install", out IntPtr installPtr))
            {
                for (int i = 0; i < packages.Count; i++)
                    emit(OutcomeLine(i, null, "This version of the Xbox 360 core cannot install add-ons: update it in Preferences → Cores."));
                return;
            }
            var install = Marshal.GetDelegateForFunctionPointer<InstallFn>(installPtr);
            IntPtr installed = Marshal.AllocHGlobal(4096), message = Marshal.AllocHGlobal(1024);
            try
            {
                for (int i = 0; i < packages.Count; i++)
                {
                    int index = i;
                    ProgressFn progress = (done, total, _) => emit(ProgressLine(index, done, total));
                    uint rc = install(storage, packages[i], progress, IntPtr.Zero, installed, 4096, message, 1024);
                    GC.KeepAlive(progress);
                    emit(rc == 0 ? OutcomeLine(i, Marshal.PtrToStringUTF8(installed), null)
                                 : OutcomeLine(i, null, Friendly(Marshal.PtrToStringUTF8(message) ?? "", rc)));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(installed);
                Marshal.FreeHGlobal(message);
                if (close && NativeLibrary.TryGetExport(coreHandle, "xfe_content_close", out IntPtr closePtr))
                    Marshal.GetDelegateForFunctionPointer<CloseFn>(closePtr)();
            }
        }

        // Xenia's reasons, in the words the add-on page uses.
        private static string Friendly(string message, uint rc) => message switch
        {
            "Cannot open package!" or "Invalid Package Type!" => "Not an Xbox 360 package, or a damaged one.",
            "Insufficient disk space!" => "Not enough free disk space for it.",
            "" => $"The install failed (status {rc:X8}).",
            _ => message,
        };

        /// <summary>
        /// The child installer: <c>Emutastic --xbox360-install CORE STORAGE PACKAGE...</c>. Writes protocol lines
        /// (prefixed with <see cref="LinePrefix"/>) to stdout. Exit 0 when every package installed.
        /// </summary>
        public static int RunChild(string[] args)
        {
            if (args.Length < 3) { Console.Error.WriteLine("usage: --xbox360-install CORE STORAGE PACKAGE..."); return 2; }
            IntPtr lib;
            try { lib = NativeLibrary.Load(args[0]); }
            catch (Exception ex) { Console.Error.WriteLine($"cannot load the core: {ex.Message}"); return 2; }
            int failed = 0;
            var gate = new object();
            InstallWithCore(lib, args[1], args[2..], line =>
            {
                if (line.Contains("\"ok\":false")) failed++;
                lock (gate) { Console.Out.WriteLine(LinePrefix + line); Console.Out.Flush(); }
            }, close: true);
            return failed == 0 ? 0 : 1;
        }

        /// <summary>
        /// Installs package files through the child installer. Returns when the child has ended; outcomes and progress
        /// arrive through the callbacks (on the reader's thread). Packages the child never answered for fail.
        /// </summary>
        public static async Task<List<Outcome>> InstallInChildAsync(string corePath, string storage, IReadOnlyList<string> packages,
                                                                    Action<Progress> onProgress)
        {
            var outcomes = new List<Outcome>();
            var psi = new ProcessStartInfo { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            string self = Environment.ProcessPath ?? "dotnet";
            psi.FileName = self;
            if (System.IO.Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                string dll = Assembly.GetEntryAssembly()?.Location ?? "";
                if (!string.IsNullOrEmpty(dll)) psi.ArgumentList.Add(dll);
            }
            psi.ArgumentList.Add("--xbox360-install");
            if (AppPaths.IsPortable) psi.ArgumentList.Add("--portable");
            psi.ArgumentList.Add(corePath);
            psi.ArgumentList.Add(storage);
            foreach (string p in packages) psi.ArgumentList.Add(p);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("The installer did not start.");
            var errors = proc.StandardError.ReadToEndAsync();
            string? line;
            while ((line = await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
            {
                if (!line.StartsWith(LinePrefix, StringComparison.Ordinal)) continue;
                ParseLine(line[LinePrefix.Length..], 0, onProgress, o => outcomes.Add(o));
            }
            await proc.WaitForExitAsync().ConfigureAwait(false);
            string err = (await errors.ConfigureAwait(false)).Trim();
            if (err.Length > 0) Trace.WriteLine($"[Xbox 360 add-ons] installer: {err}");
            for (int i = 0; i < packages.Count; i++)
                if (!outcomes.Any(o => o.Index == i))
                    outcomes.Add(new Outcome(i, null, proc.ExitCode == 0 ? "The installer gave no answer." : $"The installer stopped (exit {proc.ExitCode})."));
            return outcomes;
        }

        // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────

        private static IEnumerable<string> SafeDirectories(string folder)
        {
            try { return Directory.EnumerateDirectories(folder).ToList(); }
            catch (IOException) { return Array.Empty<string>(); }
            catch (UnauthorizedAccessException) { return Array.Empty<string>(); }
        }

        private static long Size(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    long bytes = new FileInfo(path).Length;
                    string data = path + ".data";
                    if (Directory.Exists(data)) bytes += Size(data);
                    return bytes;
                }
                return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }
    }
}

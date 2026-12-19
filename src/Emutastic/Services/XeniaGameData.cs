using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Emutastic.Services
{
    /// <summary>
    /// The Xbox 360 game data pack: what Xenia knows per game, kept in System/xenia-data (the Xbox 360 core's system
    /// folder) and updated from the Cores / Extras page like a core.
    /// <list type="bullet">
    /// <item>settings/&lt;TITLEID&gt;.config.toml: Xenia settings a game needs, ours (the core reads them as the game
    /// starts), from the core's own repository.</item>
    /// <item>compatibility.json: Xenia Canary's compatibility list (BSD-3-Clause), as Canary publishes it.</item>
    /// <item>patches/: Xenia Canary's game patches (60 fps unlocks, fixes), fetched from their repository on this
    /// machine; the player turns them on per game (all off until then) and the launch writes the chosen ones where
    /// the core looks for them.</item>
    /// </list>
    /// </summary>
    public static class XeniaGameData
    {
        // Our settings: files in the core repository's emutastic-data/settings folder (branch emutastic), read
        // through GitHub's API: the folder's latest commit says whether they changed, its listing names the files.
        public const string SettingsCommitUrl = "https://api.github.com/repos/codingncaffeine/xenia/commits?path=emutastic-data/settings&sha=emutastic&per_page=1";
        public static string SettingsListUrl(string commit) => $"https://api.github.com/repos/codingncaffeine/xenia/contents/emutastic-data/settings?ref={commit}";
        public const string CompatibilityUrl = "https://github.com/xenia-canary/game-compatibility/releases/download/game-compatibility/compatibility_data.json";
        public const string PatchesCommitUrl = "https://api.github.com/repos/xenia-canary/game-patches/commits/main";
        public static string PatchesZipUrl(string commit) => $"https://codeload.github.com/xenia-canary/game-patches/zip/{commit}";

        public static string Root => RootOverride ?? Path.Combine(AppPaths.GetFolder("System"), "xenia-data");
        // Tests: a pack folder of their own (Xbox360SelfTest).
        internal static string? RootOverride;
        private static string SourcesPath => Path.Combine(Root, "sources.json");
        // The player's patch choices, by title ID: kept outside the pack, which an update replaces.
        private static string ChoicesPath => ChoicesOverride ?? Path.Combine(AppPaths.DataRoot, "xbox360-patches.json");
        internal static string? ChoicesOverride;
        internal static void ForgetCompatibility() { lock (CompatLock) _compat = null; }

        private static readonly HttpClient Http = MakeClient();
        private static HttpClient MakeClient()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(EmutasticUserAgent.Build());
            return http;
        }

        /// <summary>Which copy of each source is installed (or offered): our settings folder's commit, the list's
        /// Last-Modified and the patches repository's commit.</summary>
        public sealed record Sources(string? Settings, string? Compatibility, string? Patches);

        public static bool IsInstalled => File.Exists(SourcesPath);

        public static Sources? Installed()
        {
            try { return JsonSerializer.Deserialize<Sources>(File.ReadAllText(SourcesPath)); }
            catch { return null; }
        }

        public static int SettingsCount => CountFiles("settings", "*.config.toml");
        public static int PatchTitleCount => CountFiles("patches", "*.patch.toml");
        public static int CompatibilityCount => Compatibility().Count;

        private static int CountFiles(string folder, string pattern)
        {
            try { return Directory.GetFiles(Path.Combine(Root, folder), pattern).Length; }
            catch { return 0; }
        }

        // ── Update check ─────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The copies the servers offer now; a source that cannot be reached is null.</summary>
        public static async Task<Sources> RemoteAsync(CancellationToken ct = default)
        {
            var settings = SettingsCommitAsync(ct);
            var compat = LastModifiedAsync(CompatibilityUrl, ct);
            var patches = PatchesCommitAsync(ct);
            await Task.WhenAll(settings, compat, patches).ConfigureAwait(false);
            return new Sources(settings.Result, compat.Result, patches.Result);
        }

        /// <summary>Whether the pack is installed and a source has a newer copy (offered like a core update). False
        /// when not installed; null when none of the sources could be reached (offline).</summary>
        public static async Task<bool?> UpdateCheckAsync(CancellationToken ct = default)
        {
            var installed = Installed();
            if (installed == null) return false;
            var remote = await RemoteAsync(ct).ConfigureAwait(false);
            if (remote.Settings == null && remote.Compatibility == null && remote.Patches == null) return null;
            return Newer(remote.Settings, installed.Settings) || Newer(remote.Compatibility, installed.Compatibility) ||
                   Newer(remote.Patches, installed.Patches);
        }

        public static async Task<bool> UpdateAvailableAsync(CancellationToken ct = default) =>
            await UpdateCheckAsync(ct).ConfigureAwait(false) == true;

        private static bool Newer(string? remote, string? installed) => remote != null && remote != installed;

        private static async Task<string?> LastModifiedAsync(string url, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, url);
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                return resp.Content.Headers.LastModified?.ToUniversalTime().ToString("o");
            }
            catch { return null; }
        }

        // The latest commit that touched our settings folder; null when there is none (nothing published) or the
        // server cannot be reached.
        private static async Task<string?> SettingsCommitAsync(CancellationToken ct)
        {
            try
            {
                using var resp = await Http.GetAsync(SettingsCommitUrl, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) return null;
                string? sha = doc.RootElement[0].TryGetProperty("sha", out var s) ? s.GetString() : null;
                return sha != null && Regex.IsMatch(sha, "^[0-9a-f]{40}$") ? sha : null;
            }
            catch { return null; }
        }

        // Our settings files at that commit, each "<TITLEID>.config.toml" (other names are skipped).
        private static async Task<int> DownloadSettingsAsync(string commit, string target, CancellationToken ct)
        {
            Directory.CreateDirectory(target);
            using var resp = await Http.GetAsync(SettingsListUrl(commit), ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            int files = 0;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                string? name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                string? url = item.TryGetProperty("download_url", out var u) ? u.GetString() : null;
                if (name == null || url == null || !Regex.IsMatch(name, "^[0-9A-F]{8}\\.config\\.toml$") ||
                    !url.StartsWith("https://raw.githubusercontent.com/", StringComparison.Ordinal)) continue;
                byte[] data = await Http.GetByteArrayAsync(url, ct).ConfigureAwait(false);
                await File.WriteAllBytesAsync(Path.Combine(target, name), data, ct).ConfigureAwait(false);
                files++;
            }
            return files;
        }

        private static async Task<string?> PatchesCommitAsync(CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, PatchesCommitUrl);
                req.Headers.Accept.ParseAdd("application/vnd.github.sha");
                using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                string sha = (await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
                return Regex.IsMatch(sha, "^[0-9a-f]{40}$") ? sha : null;
            }
            catch { return null; }
        }

        // ── Install / update ─────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Downloads all three sources into a staging folder and swaps it in for the old pack in one rename, so a
        /// failed download leaves the installed pack as it was. Our settings may be missing on the server (none
        /// published yet): the pack then has none. The list and the patches are required. Runs off the UI thread.
        /// </summary>
        public static async Task<Sources> InstallAsync(Action<int, string>? progress = null, CancellationToken ct = default)
        {
            string root = Root;
            string staging = root + ".staging";
            string old = root + ".old";
            Directory.CreateDirectory(Path.GetDirectoryName(root)!);
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
            try
            {
                progress?.Invoke(5, "Checking the sources…");
                var remote = await RemoteAsync(ct).ConfigureAwait(false);
                if (remote.Patches == null) throw new IOException("the game patches cannot be reached");

                progress?.Invoke(15, "Downloading the compatibility list…");
                byte[] compat = await Http.GetByteArrayAsync(CompatibilityUrl, ct).ConfigureAwait(false);
                using (var doc = JsonDocument.Parse(compat))
                    if (doc.RootElement.ValueKind != JsonValueKind.Array)
                        throw new InvalidDataException("the compatibility list is not a list");
                await File.WriteAllBytesAsync(Path.Combine(staging, "compatibility.json"), compat, ct).ConfigureAwait(false);

                progress?.Invoke(40, "Downloading the game patches…");
                int patches = await ExtractAsync(PatchesZipUrl(remote.Patches), staging, "patches", ".patch.toml", ct).ConfigureAwait(false);
                if (patches == 0) throw new InvalidDataException("the game patches download holds no patches");

                progress?.Invoke(75, "Downloading the game settings…");
                int settings = remote.Settings != null
                    ? await DownloadSettingsAsync(remote.Settings, Path.Combine(staging, "settings"), ct).ConfigureAwait(false)
                    : 0;
                Directory.CreateDirectory(Path.Combine(staging, "settings"));

                var installed = new Sources(remote.Settings, remote.Compatibility, remote.Patches);
                await File.WriteAllTextAsync(Path.Combine(staging, "sources.json"), JsonSerializer.Serialize(installed), ct).ConfigureAwait(false);

                if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
                if (Directory.Exists(root)) Directory.Move(root, old);
                Directory.Move(staging, root);
                if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
                lock (CompatLock) _compat = null;
                Trace.WriteLine($"[Xbox 360 data] installed: {patches} patch files, {settings} settings files, list {remote.Compatibility}, patches {remote.Patches}");
                progress?.Invoke(100, "Installed");
                return installed;
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
            }
        }

        // Unpacks the zip's files named *<suffix> that sit in a folder called <folder> (at any depth: GitHub's
        // archives wrap everything in "<repo>-<commit>/") flat into staging/<folder>. No entry may leave it.
        private static async Task<int> ExtractAsync(string url, string staging, string folder, string suffix, CancellationToken ct)
        {
            string zipPath = Path.Combine(Path.GetTempPath(), $"emutastic-xenia-{folder}-{Environment.ProcessId}.zip");
            string target = Path.Combine(staging, folder);
            Directory.CreateDirectory(target);
            string targetFull = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
            try
            {
                using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    await using var dst = File.Create(zipPath);
                    await src.CopyToAsync(dst, ct).ConfigureAwait(false);
                }
                int files = 0;
                using var zip = ZipFile.OpenRead(zipPath);
                foreach (var e in zip.Entries)
                {
                    string name = e.FullName.Replace('\\', '/');
                    string[] parts = name.Split('/');
                    if (parts.Length < 2 || parts[^2] != folder || !parts[^1].EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                    string dest = Path.GetFullPath(Path.Combine(target, parts[^1]));
                    if (!dest.StartsWith(targetFull, StringComparison.Ordinal)) continue;
                    e.ExtractToFile(dest, overwrite: true);
                    files++;
                }
                return files;
            }
            finally { try { File.Delete(zipPath); } catch { } }
        }

        // ── Compatibility ────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>A game's entry in Canary's list: Unplayable, Loads, Gameplay or Playable, and its report page.</summary>
        public sealed record CompatibilityEntry(string State, string Title, string? Url);

        private static readonly object CompatLock = new();
        private static Dictionary<uint, CompatibilityEntry>? _compat;

        public static IReadOnlyDictionary<uint, CompatibilityEntry> Compatibility()
        {
            lock (CompatLock)
            {
                if (_compat != null) return _compat;
                var map = new Dictionary<uint, CompatibilityEntry>();
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "compatibility.json")));
                    foreach (var e in doc.RootElement.EnumerateArray())
                    {
                        string? id = e.TryGetProperty("id", out var i) ? i.GetString() : null;
                        string? state = e.TryGetProperty("state", out var s) ? s.GetString() : null;
                        if (id == null || state == null ||
                            !uint.TryParse(id, System.Globalization.NumberStyles.HexNumber, null, out uint tid)) continue;
                        string title = e.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                        string? url = e.TryGetProperty("url", out var u) ? u.GetString() : null;
                        map[tid] = new CompatibilityEntry(state, title, url);
                    }
                }
                catch { /* not installed or unreadable: an empty list */ }
                return _compat = map;
            }
        }

        public static CompatibilityEntry? CompatibilityFor(uint titleId) =>
            Compatibility().TryGetValue(titleId, out var e) ? e : null;

        // ── Patches ──────────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>One patch in a title's patch file: its name, what it does, who made it, and whether Xenia turns it
        /// on by default.</summary>
        public sealed record PatchInfo(string Name, string? Description, string? Author, bool OnInXenia);

        /// <summary>The title's patch files in the pack, named "&lt;TITLEID&gt; - Title[ (version)].patch.toml": one
        /// per version of the game (the base game, a title update), each for the executable whose hash it names.
        /// Xenia applies the file that matches the running executable.</summary>
        public static List<string> PatchFiles(uint titleId)
        {
            try
            {
                // The base game's file first (no "(version)" in its name), then the versions'.
                return Directory.EnumerateFiles(Path.Combine(Root, "patches"), $"{titleId:X8}*.patch.toml")
                                .OrderBy(f => Path.GetFileName(f).Contains(" (") ? 1 : 0)
                                .ThenBy(f => f, StringComparer.Ordinal).ToList();
            }
            catch { return new(); }
        }

        /// <summary>The title's patches across its files, each name once (the versions' files mostly repeat the same
        /// patches); a patch is on in Xenia if any file turns it on.</summary>
        public static List<PatchInfo> Patches(uint titleId)
        {
            var byName = new Dictionary<string, PatchInfo>();
            var order = new List<string>();
            foreach (string file in PatchFiles(titleId))
            {
                List<PatchBlock> blocks;
                try { blocks = ParsePatches(File.ReadAllLines(file)); }
                catch { continue; }
                foreach (var b in blocks)
                {
                    if (byName.TryGetValue(b.Info.Name, out var seen))
                        byName[b.Info.Name] = seen with
                        {
                            Description = seen.Description ?? b.Info.Description,
                            Author = seen.Author ?? b.Info.Author,
                            OnInXenia = seen.OnInXenia || b.Info.OnInXenia,
                        };
                    else { byName[b.Info.Name] = b.Info; order.Add(b.Info.Name); }
                }
            }
            return order.Select(n => byName[n]).ToList();
        }

        private sealed record PatchBlock(PatchInfo Info, int EnabledLine, int NameLine);

        // The [[patch]] tables of a patch file, in order. Only the keys this needs are read (name, desc, author,
        // is_enabled); the data tables under each ([[patch.be32]] and the like) belong to the patch above them.
        private static List<PatchBlock> ParsePatches(string[] lines)
        {
            var blocks = new List<PatchBlock>();
            string? name = null, desc = null, author = null;
            bool on = false, inPatch = false;
            int enabledLine = -1, nameLine = -1;
            void Close()
            {
                if (inPatch && name != null) blocks.Add(new PatchBlock(new PatchInfo(name, desc, author, on), enabledLine, nameLine));
                name = desc = author = null; on = false; enabledLine = nameLine = -1;
            }
            for (int i = 0; i < lines.Length; i++)
            {
                string line = StripComment(lines[i]).Trim();
                if (line.StartsWith("[[", StringComparison.Ordinal) || (line.StartsWith('[') && !line.StartsWith("[[")))
                {
                    if (line == "[[patch]]") { Close(); inPatch = true; continue; }
                    if (!line.StartsWith("[[patch.", StringComparison.Ordinal)) { Close(); inPatch = false; }
                    continue;
                }
                if (!inPatch || nameLine >= 0 && IsInDataTable(lines, nameLine, i)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line[..eq].Trim(), value = line[(eq + 1)..].Trim();
                switch (key)
                {
                    case "name": name = TomlString(value); nameLine = i; break;
                    case "desc": desc = TomlString(value); break;
                    case "author": author = TomlString(value); break;
                    case "is_enabled": on = value == "true"; enabledLine = i; break;
                }
            }
            Close();
            return blocks;
        }

        // Whether line `at` sits under a [[patch.xxx]] data table opened after the patch's name line.
        private static bool IsInDataTable(string[] lines, int from, int at)
        {
            for (int i = from + 1; i < at; i++)
                if (StripComment(lines[i]).Trim().StartsWith("[[patch.", StringComparison.Ordinal)) return true;
            return false;
        }

        private static string StripComment(string line)
        {
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\' && quoted) { i++; continue; }
                if (c == '"') quoted = !quoted;
                else if (c == '#' && !quoted) return line[..i];
            }
            return line;
        }

        private static string? TomlString(string value)
        {
            if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'') return value[1..^1];
            if (value.Length < 2 || value[0] != '"' || value[^1] != '"') return null;
            var sb = new StringBuilder();
            for (int i = 1; i < value.Length - 1; i++)
            {
                char c = value[i];
                if (c == '\\' && i + 1 < value.Length - 1)
                {
                    char n = value[++i];
                    sb.Append(n switch { 'n' => '\n', 't' => '\t', _ => n });
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>The title's patch file with each patch's is_enabled set from <paramref name="enabled"/> (by name);
        /// a patch with no is_enabled line gets one after its name.</summary>
        public static string[] WithChoices(string[] lines, ISet<string> enabled)
        {
            var output = new List<string>(lines);
            var blocks = ParsePatches(lines);
            // From the bottom up, so inserted lines do not move the ones still to change.
            foreach (var b in blocks.OrderByDescending(b => Math.Max(b.EnabledLine, b.NameLine)))
            {
                string value = enabled.Contains(b.Info.Name) ? "true" : "false";
                if (b.EnabledLine >= 0)
                {
                    string line = output[b.EnabledLine];
                    output[b.EnabledLine] = Regex.Replace(line, @"(is_enabled\s*=\s*)(true|false)", "${1}" + value);
                }
                else
                {
                    string indent = Regex.Match(output[b.NameLine], @"^\s*").Value;
                    output.Insert(b.NameLine + 1, $"{indent}is_enabled = {value}");
                }
            }
            return output.ToArray();
        }

        // ── The player's choices ─────────────────────────────────────────────────────────────────────────────────

        private static readonly object ChoicesLock = new();

        public static HashSet<string> Chosen(uint titleId)
        {
            lock (ChoicesLock)
                return ReadChoices().TryGetValue($"{titleId:X8}", out var names) ? new HashSet<string>(names) : new();
        }

        public static void SetChosen(uint titleId, IEnumerable<string> names)
        {
            lock (ChoicesLock)
            {
                var all = ReadChoices();
                var list = names.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
                if (list.Count == 0) all.Remove($"{titleId:X8}");
                else all[$"{titleId:X8}"] = list;
                string tmp = ChoicesPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, ChoicesPath, overwrite: true);
            }
        }

        private static Dictionary<string, List<string>> ReadChoices()
        {
            try { return JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(ChoicesPath)) ?? new(); }
            catch { return new(); }
        }

        /// <summary>
        /// As the game starts: the title's patch file goes into the core's patch folder with the player's choices
        /// applied (every patch off unless chosen), or is removed when nothing is chosen, so the core applies exactly
        /// what the player turned on. Files of other titles are left alone.
        /// </summary>
        public static void PrepareLaunch(uint titleId, string corePatchFolder)
        {
            try
            {
                Directory.CreateDirectory(corePatchFolder);
                foreach (var stale in Directory.EnumerateFiles(corePatchFolder, $"{titleId:X8}*.patch.toml"))
                    File.Delete(stale);
                var chosen = Chosen(titleId);
                var files = PatchFiles(titleId);
                if (files.Count == 0 || chosen.Count == 0) return;
                // Every version's file, so the one matching the game's executable carries the choices.
                foreach (string file in files)
                    File.WriteAllLines(Path.Combine(corePatchFolder, Path.GetFileName(file)),
                                       WithChoices(File.ReadAllLines(file), chosen));
                Trace.WriteLine($"[Xbox 360 data] {titleId:X8}: patches on: {string.Join(", ", chosen)} ({files.Count} file(s))");
            }
            catch (Exception ex) { Trace.WriteLine($"[Xbox 360 data] patches for {titleId:X8} not prepared: {ex.Message}"); }
        }
    }
}

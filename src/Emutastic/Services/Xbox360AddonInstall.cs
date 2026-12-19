using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Emutastic.Services
{
    /// <summary>
    /// Installs add-ons for one Xbox 360 game, from the add-on page or a drop onto the game: each package is checked
    /// (<see cref="Xbox360Addons.Refusal"/>), zips are unpacked, and the packages go to Xenia's installer, in the game's
    /// host when the game runs (the game sees them at once), else in the child installer. A title update replaces the
    /// one installed before it. The result says what went in and what did not, and why.
    /// </summary>
    public static class Xbox360AddonInstall
    {
        public sealed record Result(IReadOnlyList<(Xbox360Addons.Candidate Package, string Name)> Installed,
                                    IReadOnlyList<(Xbox360Addons.Candidate Package, string Reason)> NotInstalled,
                                    bool Live)
        {
            /// <summary>One line for the status bar at the bottom of the library, or null when nothing happened.</summary>
            public string? StatusLine(string gameTitle)
            {
                string? done = Installed.Count switch
                {
                    0 => null,
                    1 => $"Installed \"{Installed[0].Name}\" for \"{gameTitle}\"" + (Live ? " (the running game has it now)" : ""),
                    _ => $"Installed {Installed.Count} add-ons for \"{gameTitle}\"" + (Live ? " (the running game has them now)" : ""),
                };
                string? refused = NotInstalled.Count switch
                {
                    0 => null,
                    1 => $"\"{NotInstalled[0].Package.Info.Name}\" not installed: {NotInstalled[0].Reason}",
                    _ => $"{NotInstalled.Count} add-ons not installed: " +
                         string.Join(" · ", NotInstalled.Select(n => $"\"{n.Package.Info.Name}\": {n.Reason}")),
                };
                return (done, refused) switch
                {
                    (null, null) => null,
                    (string d, null) => d + ".",
                    (null, string r) => r,
                    (string d, string r) => $"{d}. {r}",
                };
            }
        }

        /// <summary>Called as the install goes: a fraction 0-1 of all bytes, and what is being done.</summary>
        public delegate void ProgressHandler(double fraction, string what);

        public static async Task<Result> InstallAsync(Models.Game game, Xbox360Addons.GameKey key, string corePath,
                                                      IReadOnlyList<Xbox360Addons.Candidate> packages,
                                                      ProgressHandler? progress, CancellationToken cancel)
        {
            var installedNow = new List<(Xbox360Addons.Candidate, string)>();
            var refused = new List<(Xbox360Addons.Candidate, string)>();
            string storage = Xbox360Addons.StorageRoot();
            var installed = await Task.Run(() => Xbox360Addons.List(key.TitleId, storage)).ConfigureAwait(false);

            // Checked one after another, so two title updates in one batch are weighed against each other too.
            var accepted = new List<Xbox360Addons.Candidate>();
            // The game's own package (picked with its folder) is not an add-on and not a mistake: left out quietly.
            foreach (var p in packages.DistinctBy(p => (p.FileName.ToUpperInvariant(), p.Bytes))
                                      .Where(p => !(p.Info.IsGame && p.Info.TitleId == key.TitleId)))
            {
                string? why = Xbox360Addons.Refusal(p, key, installed);
                if (why == null)
                {
                    var tu = accepted.FirstOrDefault(a => a.Info.ContentType == Xbox360Content.ContentTitleUpdate);
                    if (p.Info.ContentType == Xbox360Content.ContentTitleUpdate && tu != null)
                    {
                        // Only one title update can apply: the newer of the two.
                        if (tu.Info.Version >= p.Info.Version) { refused.Add((p, $"a newer title update is in this batch (version {Xbox360Addons.Version(tu.Info.Version)}).")); continue; }
                        accepted.Remove(tu);
                        refused.Add((tu, $"a newer title update is in this batch (version {Xbox360Addons.Version(p.Info.Version)})."));
                    }
                    accepted.Add(p);
                }
                else refused.Add((p, LowerFirst(why)));
            }
            if (accepted.Count == 0) return new Result(installedNow, refused, false);

            bool live = GameHostLauncher.IsRunning(game.Id);
            long total = Math.Max(1, accepted.Sum(a => a.Bytes) * (accepted.Any(a => a.ZipEntry != null) ? 2 : 1));
            long before = 0;
            string staging = Path.Combine(Xbox360Addons.StagingRoot(storage), Guid.NewGuid().ToString("N"));
            try
            {
                // Zips first: their packages are unpacked next to the core's folder (never /tmp, which is memory).
                var files = new List<string>();
                var forFiles = new List<Xbox360Addons.Candidate>();
                foreach (var a in accepted)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (a.ZipEntry != null)
                    {
                        progress?.Invoke(before / (double)total, $"Unpacking \"{a.Info.Name}\"…");
                        long start = before;
                        try
                        {
                            string file = await Xbox360Addons.StageAsync(a, Path.Combine(staging, files.Count.ToString()),
                                new Progress<long>(n => progress?.Invoke((start + n) / (double)total, $"Unpacking \"{a.Info.Name}\"…")),
                                cancel).ConfigureAwait(false);
                            files.Add(file);
                            forFiles.Add(a);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { refused.Add((a, $"could not unpack it from the zip ({ex.Message}).")); }
                        before += a.Bytes;
                    }
                    else { files.Add(a.Source); forFiles.Add(a); }
                }
                long installBase = before;
                var sizes = forFiles.Select(f => f.Bytes).ToArray();
                void OnProgress(Xbox360Addons.Progress p)
                {
                    if (p.Index < 0 || p.Index >= forFiles.Count) return;
                    long done = installBase + sizes.Take(p.Index).Sum() + Math.Min(p.Done, sizes[p.Index]);
                    progress?.Invoke(done / (double)total, $"Installing \"{forFiles[p.Index].Info.Name}\"…");
                }
                progress?.Invoke(installBase / (double)total, forFiles.Count > 0 ? $"Installing \"{forFiles[0].Info.Name}\"…" : "");
                var outcomes = files.Count == 0 ? new List<Xbox360Addons.Outcome>()
                    : live ? await InstallInHostAsync(game.Id, files, OnProgress).ConfigureAwait(false)
                           : await Xbox360Addons.InstallInChildAsync(corePath, storage, files, OnProgress).ConfigureAwait(false);
                foreach (var o in outcomes.OrderBy(o => o.Index))
                {
                    var a = forFiles[o.Index];
                    if (o.Error != null) { refused.Add((a, LowerFirst(o.Error))); continue; }
                    installedNow.Add((a, a.Info.Name));
                    Trace.WriteLine($"[Xbox 360 add-ons] {key.Title}: installed {a.Kind} \"{a.Info.Name}\" at {o.Where}");
                    // A new title update replaces the old one: Xenia applies only one per game.
                    foreach (var old in Xbox360Addons.ReplacedBy(a, installed))
                    {
                        try { Xbox360Addons.Remove(old); Trace.WriteLine($"[Xbox 360 add-ons] replaced title update {old.Path}"); }
                        catch (Exception ex) { Trace.WriteLine($"[Xbox 360 add-ons] could not remove the old title update: {ex.Message}"); }
                    }
                }
                progress?.Invoke(1, "");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                    string incoming = Xbox360Addons.StagingRoot(storage);
                    if (Directory.Exists(incoming) && !Directory.EnumerateFileSystemEntries(incoming).Any()) Directory.Delete(incoming);
                }
                catch (Exception ex) { Trace.WriteLine($"[Xbox 360 add-ons] staging cleanup: {ex.Message}"); }
            }
            foreach (var (p, why) in refused) Trace.WriteLine($"[Xbox 360 add-ons] {key.Title}: not installed \"{p.Info.Name}\" ({p.Where}): {why}");
            return new Result(installedNow, refused, live);
        }

        // Into the running game: the request goes down the host's stdin, the protocol lines come back as host
        // commands. A host that ends first fails what it had not answered.
        private static Task<List<Xbox360Addons.Outcome>> InstallInHostAsync(int gameId, IReadOnlyList<string> files,
                                                                             Action<Xbox360Addons.Progress> onProgress)
        {
            var done = new TaskCompletionSource<List<Xbox360Addons.Outcome>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var outcomes = new List<Xbox360Addons.Outcome>();
            string request = Guid.NewGuid().ToString("N");
            Action<Models.Game?, string, string>? onLine = null;
            Action<int>? onEnded = null;
            void Finish()
            {
                GameHostLauncher.HostCommandReceived -= onLine;
                GameHostLauncher.HostEnded -= onEnded;
                for (int i = 0; i < files.Count; i++)
                    if (!outcomes.Any(o => o.Index == i)) outcomes.Add(new Xbox360Addons.Outcome(i, null, "The game closed during the install."));
                done.TrySetResult(outcomes);
            }
            onLine = (_, verb, arg) =>
            {
                if (verb != "xbox360-install" || !arg.StartsWith(request + " ", StringComparison.Ordinal)) return;
                Xbox360Addons.ParseLine(arg[(request.Length + 1)..], 0, onProgress, o => outcomes.Add(o));
                if (outcomes.Count >= files.Count) Finish();
            };
            onEnded = id => { if (id == gameId) Finish(); };
            Dispatcher.UIThread.Post(() =>
            {
                GameHostLauncher.HostCommandReceived += onLine;
                GameHostLauncher.HostEnded += onEnded;
                if (!GameHostLauncher.IsRunning(gameId)) { Finish(); return; }
                GameHostLauncher.SendToHost(gameId, "xbox360-install " + JsonSerializer.Serialize(new { request, paths = files }));
            });
            return done.Task;
        }

        private static string LowerFirst(string s) =>
            s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;
    }
}

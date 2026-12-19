using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Emutastic.Models;
using Emutastic.Services;

namespace Emutastic.Views;

/// <summary>
/// One Xbox 360 game's add-ons: what is installed (DLC and the title update, each removable), what lies next to the
/// game in the library folder and is not installed yet, and installs from files, folders, zips or a drop. Installs go
/// through Xenia's installer (Xbox360AddonInstall); while the game runs they reach it at once. Each install's result,
/// refusals with their reason, also goes to the library's status bar, so it is seen after this window is closed.
/// </summary>
public partial class Xbox360AddonsWindow : Window
{
    private readonly Game _game = null!;
    private readonly string _corePath = "";
    private readonly Action<string> _status = _ => { };
    private Xbox360Addons.GameKey? _key;
    private List<Xbox360Addons.Installed> _installed = new();
    private List<Xbox360Addons.Candidate> _found = new();
    // Why each package of the last batch was not installed, shown on its row.
    private readonly Dictionary<string, string> _reasons = new(StringComparer.OrdinalIgnoreCase);
    private bool _busy;
    private readonly TaskCompletionSource _firstLoad = new();

    /// <summary>Test hook: done when the window has read the game's add-ons the first time.</summary>
    internal Task FirstLoad => _firstLoad.Task;

    /// <summary>Test hook: paths added as a drop adds them.</summary>
    internal Task TestAddAsync(IReadOnlyList<string> paths) => AddPathsAsync(paths);

    /// <summary>Test hook: the window's text as shown, one line per text block.</summary>
    internal string Describe() => string.Join("\n", this.GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text)
        .Concat(this.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is string)
            .Select(b => $"[{b.Content}{(b.IsEffectivelyEnabled ? "" : " (disabled)")}]")));

    public Xbox360AddonsWindow() { InitializeComponent(); }

    public Xbox360AddonsWindow(Game game, string corePath, Action<string> status)
    {
        InitializeComponent();
        _game = game;
        _corePath = corePath;
        _status = status;
        Title = $"Add-ons: {game.Title}";
        this.FindControl<TextBlock>("HeaderTitle")!.Text = $"Add-ons for {game.Title}";
        this.FindControl<Button>("CloseBtn")!.Click += (_, _) => Close();
        this.FindControl<Button>("AddFilesBtn")!.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add-ons to install (packages or zips)",
                AllowMultiple = true,
            });
            await AddPathsAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
        };
        this.FindControl<Button>("AddFolderBtn")!.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "A folder of add-ons to install",
                AllowMultiple = false,
            });
            await AddPathsAsync(folders.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
        };
        this.FindControl<Button>("InstallFoundBtn")!.Click += async (_, _) => await InstallAsync(_found.ToList());
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = !_busy && e.DataTransfer?.Contains(DataFormat.File) == true ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var items = e.DataTransfer?.TryGetFiles();
            e.Handled = true;
            if (items == null || _busy) return;
            await AddPathsAsync(items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList());
        });
        // The game starting or ending changes what can be done (removing waits for it to close).
        GameHostLauncher.HostEnded += OnHostEnded;
        Closed += (_, _) => GameHostLauncher.HostEnded -= OnHostEnded;
        Opened += async (_, _) => { await ReloadAsync(findNear: true); _firstLoad.TrySetResult(); };
    }

    private void OnHostEnded(int id) { if (id == _game.Id && !_busy) Render(); }

    private bool Running => GameHostLauncher.IsRunning(_game.Id);

    private async Task ReloadAsync(bool findNear)
    {
        SetBusy(true, "Reading the game's add-ons…");
        try
        {
            string rom = _game.RomPath ?? "";
            string title = _game.Title ?? "";
            _key ??= await Task.Run(() => Xbox360Addons.KeyFor(rom, title));
            if (_key == null)
            {
                SetBusy(false, "This game's title ID cannot be read, so its add-ons cannot be told apart.");
                return;
            }
            var key = _key;
            _installed = await Task.Run(() => Xbox360Addons.List(key.TitleId));
            if (findNear) _found = await Task.Run(() => Xbox360Addons.FoundNear(rom, key, _installed));
            else _found = _found.Where(f => !Xbox360Addons.IsInstalled(f, _installed)).ToList();
            SetBusy(false, "");
        }
        catch (Exception ex) { SetBusy(false, "Could not read the add-ons: " + ex.Message); }
        Render();
    }

    private async Task AddPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || _busy || _key == null) return;
        SetBusy(true, "Looking for add-on packages…");
        var picked = await Task.Run(() => Xbox360Addons.Find(paths));
        SetBusy(false, "");
        if (picked.Count == 0)
        {
            string line = $"No Xbox 360 add-on packages in what was added for \"{_game.Title}\".";
            Status(line);
            _status(line);
            return;
        }
        await InstallAsync(picked);
    }

    private async Task InstallAsync(List<Xbox360Addons.Candidate> packages)
    {
        if (packages.Count == 0 || _busy || _key == null) return;
        SetBusy(true, Running ? "Installing into the running game…" : "Installing…");
        var progress = this.FindControl<ProgressBar>("Progress")!;
        progress.Value = 0;
        try
        {
            var result = await Xbox360AddonInstall.InstallAsync(_game, _key, _corePath, packages,
                (fraction, what) => Dispatcher.UIThread.Post(() =>
                {
                    progress.Value = fraction;
                    if (what.Length > 0) Status(what);
                }), CancellationToken.None);
            foreach (var (p, why) in result.NotInstalled) _reasons[Id(p)] = why;
            foreach (var (p, _) in result.Installed) _reasons.Remove(Id(p));
            // Refused packages from outside the library folder stay listed, so their reason stays in view.
            foreach (var (p, _) in result.NotInstalled)
                if (!_found.Any(f => Id(f) == Id(p))) _found.Add(p);
            string line = result.StatusLine(_game.Title ?? "") ?? "";
            if (line.Length > 0) _status(line);
            SetBusy(false, line);
        }
        catch (Exception ex)
        {
            string line = $"Add-ons for \"{_game.Title}\" were not installed: {ex.Message}";
            _status(line);
            SetBusy(false, line);
        }
        await ReloadAsync(findNear: false);
    }

    private async Task RemoveAsync(Xbox360Addons.Installed item)
    {
        if (_busy || Running) return;
        bool ok = await new ConfirmDialog("Remove add-on",
            $"Remove {item.Kind.ToLowerInvariant()} \"{item.Name}\" from \"{_game.Title}\"? The file it was installed from is not touched.",
            "Remove", danger: true).ShowDialog<bool>(this);
        if (!ok) return;
        try
        {
            await Task.Run(() => Xbox360Addons.Remove(item));
            _status($"Removed \"{item.Name}\" from \"{_game.Title}\".");
        }
        catch (Exception ex) { _status($"\"{item.Name}\" was not removed: {ex.Message}"); }
        await ReloadAsync(findNear: true);
    }

    private static string Id(Xbox360Addons.Candidate c) => c.Source + "|" + c.ZipEntry;

    private void Status(string text) => this.FindControl<TextBlock>("StatusText")!.Text = text;

    private void SetBusy(bool busy, string text)
    {
        _busy = busy;
        this.FindControl<ProgressBar>("Progress")!.IsVisible = busy;
        foreach (string name in new[] { "AddFilesBtn", "AddFolderBtn", "InstallFoundBtn" })
            this.FindControl<Button>(name)!.IsEnabled = !busy && _key != null;
        Status(text);
    }

    private void Render()
    {
        bool running = Running;
        this.FindControl<TextBlock>("HeaderInfo")!.Text =
            "DLC and title updates, installed with Xenia's own installer into the Xbox 360 folder of your saves. " +
            "A newer title update replaces the one installed." +
            (running ? " The game is running: add-ons installed now reach it right away. Close the game to remove one." : "");
        var lists = this.FindControl<StackPanel>("Lists")!;
        lists.Children.Clear();

        lists.Children.Add(Heading($"Installed ({_installed.Count})"));
        if (_installed.Count == 0) lists.Children.Add(Muted("None installed."));
        foreach (var item in _installed)
        {
            string detail = $"{item.Kind} · {Xbox360XeniaImport.Size(item.Bytes)}" +
                            (item.ContentType == Xbox360Content.ContentTitleUpdate ? $" · version {Xbox360Addons.Version(item.Version)}" : "");
            var remove = new Button { Content = "Remove", Theme = (Avalonia.Styling.ControlTheme?)this.FindResource("SecondaryButtonStyle"),
                                      IsEnabled = !running && !_busy };
            if (running) ToolTip.SetTip(remove, "Close the game to remove add-ons");
            var target = item;
            remove.Click += async (_, _) => await RemoveAsync(target);
            lists.Children.Add(Row(item.Name, detail, null, remove));
        }

        var installable = _found.Where(f => !_reasons.ContainsKey(Id(f))).ToList();
        lists.Children.Add(Heading(_found.Count == 0 ? "Not installed" : $"Not installed ({_found.Count})"));
        if (_found.Count == 0) lists.Children.Add(Muted("No add-ons for this game next to it in the library folder."));
        foreach (var c in _found)
        {
            _reasons.TryGetValue(Id(c), out string? why);
            Button? install = null;
            if (why == null)
            {
                install = new Button { Content = "Install", Theme = (Avalonia.Styling.ControlTheme?)this.FindResource("SecondaryButtonStyle"),
                                       IsEnabled = !_busy };
                var target = c;
                install.Click += async (_, _) => await InstallAsync(new List<Xbox360Addons.Candidate> { target });
            }
            lists.Children.Add(Row(c.Info.Name, $"{c.Kind} · {Xbox360XeniaImport.Size(c.Bytes)} · {c.Where}",
                                   why == null ? null : "Not installed: " + why, install));
        }
        var all = this.FindControl<Button>("InstallFoundBtn")!;
        all.IsVisible = installable.Count > 1;
        all.Content = $"Install all {installable.Count}";
        all.IsEnabled = !_busy;
    }

    private Control Heading(string text) => new TextBlock
    {
        Text = text, FontWeight = FontWeight.SemiBold, Margin = new Avalonia.Thickness(4, 8, 0, 2),
        Foreground = (IBrush?)this.FindResource("TextPrimaryBrush"),
    };

    private Control Muted(string text) => new TextBlock
    {
        Text = text, FontSize = 12, Margin = new Avalonia.Thickness(4, 0, 0, 4),
        Foreground = (IBrush?)this.FindResource("TextMutedBrush"),
    };

    private Control Row(string name, string detail, string? warning, Button? action)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Avalonia.Thickness(4, 2, 4, 2) };
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis,
                                          Foreground = (IBrush?)this.FindResource("TextPrimaryBrush") });
        text.Children.Add(new TextBlock { Text = detail, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
                                          Foreground = (IBrush?)this.FindResource("TextMutedBrush") });
        if (warning != null)
            text.Children.Add(new TextBlock { Text = warning, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                                              Foreground = new SolidColorBrush(Color.Parse("#E0A030")) });
        grid.Children.Add(text);
        if (action != null)
        {
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Avalonia.Thickness(8, 0, 0, 0);
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);
        }
        return grid;
    }
}

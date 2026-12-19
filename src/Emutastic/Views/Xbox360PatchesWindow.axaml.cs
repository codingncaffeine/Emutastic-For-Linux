using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Emutastic.Models;
using Emutastic.Services;

namespace Emutastic.Views;

/// <summary>
/// One Xbox 360 game's entry in the game data pack (XeniaGameData): its state in Xenia's compatibility list and the
/// game patches that exist for it, each turned on or off by the player (all off until turned on). The choice applies
/// from the game's next start.
/// </summary>
public partial class Xbox360PatchesWindow : Window
{
    private readonly Game _game = null!;
    private readonly Action<string> _status = _ => { };
    private uint _titleId;
    private readonly List<(CheckBox Box, string Name)> _boxes = new();
    private readonly TaskCompletionSource _firstLoad = new();

    /// <summary>Test hook: done when the window has read the game's entry.</summary>
    internal Task FirstLoad => _firstLoad.Task;

    /// <summary>Test hook: the window's text as shown, one line per text block, checkboxes as [x] / [ ].</summary>
    internal string Describe() => string.Join("\n", this.GetVisualDescendants()
        .Where(c => c.IsEffectivelyVisible)
        .Select(c => c switch
        {
            CheckBox b => $"[{(b.IsChecked == true ? "x" : " ")}] {b.Tag}",
            TextBlock t when t.FindAncestorOfType<CheckBox>() == null && !string.IsNullOrEmpty(t.Text) => t.Text,
            _ => null,
        })
        .Where(s => s != null)!);

    /// <summary>Test hook: the Download button, as the player presses it.</summary>
    internal Task TestDownloadAsync() => DownloadAsync();

    /// <summary>Test hook: turns the named patch on or off and saves, as the player would.</summary>
    internal void TestChoose(string name, bool on)
    {
        foreach (var (box, n) in _boxes) if (n == name) box.IsChecked = on;
        Save();
    }

    public Xbox360PatchesWindow() { InitializeComponent(); }

    public Xbox360PatchesWindow(Game game, Action<string> status)
    {
        InitializeComponent();
        _game = game;
        _status = status;
        Title = $"Patches: {game.Title}";
        this.FindControl<TextBlock>("HeaderTitle")!.Text = $"Patches for {game.Title}";
        this.FindControl<Button>("CloseBtn")!.Click += (_, _) => Close();
        this.FindControl<Button>("SaveBtn")!.Click += (_, _) => Save();
        this.FindControl<Button>("DownloadBtn")!.Click += async (_, _) => await DownloadAsync();
        Opened += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var info = this.FindControl<TextBlock>("HeaderInfo")!;
        var compatText = this.FindControl<TextBlock>("CompatText")!;
        var list = this.FindControl<StackPanel>("List")!;
        try
        {
            if (!XeniaGameData.IsInstalled)
            {
                info.Text = "The patches and the compatibility list come with the Xbox 360 game data (about 2 MB), " +
                            "which is not downloaded yet. It is kept up to date from Preferences, Cores / Extras.";
                this.FindControl<Button>("DownloadBtn")!.IsVisible = true;
                return;
            }
            this.FindControl<Button>("DownloadBtn")!.IsVisible = false;
            string rom = _game.RomPath ?? "";
            var read = await Task.Run(() =>
            {
                uint id = Xbox360Content.TitleId(rom) ?? 0;
                return (id, compat: id != 0 ? XeniaGameData.CompatibilityFor(id) : null,
                        patches: id != 0 ? XeniaGameData.Patches(id) : new(),
                        chosen: id != 0 ? XeniaGameData.Chosen(id) : new());
            });
            _titleId = read.id;
            if (_titleId == 0)
            {
                info.Text = "This game's title ID cannot be read, so its patches cannot be found.";
                return;
            }
            compatText.Text = read.compat != null
                ? $"Xenia compatibility: {read.compat.State}{CompatHint(read.compat.State)}"
                : "Xenia compatibility: not in the list yet.";

            if (read.patches.Count == 0)
            {
                info.Text = $"No patches exist for this game (title ID {_titleId:X8}).";
                return;
            }
            info.Text = "Patches change the game's code as it starts: frame rate unlocks, resolution changes, fixes. " +
                        "Turn on the ones you want; they apply from the game's next start. Some change how the game " +
                        "plays or can break it: turn a patch off again if the game misbehaves." +
                        (read.patches.Any(p => p.Description?.Contains("README", StringComparison.OrdinalIgnoreCase) == true)
                            ? " The README the notes mention is at github.com/xenia-canary/game-patches."
                            : "");
            foreach (var p in read.patches)
            {
                var text = new StackPanel { Spacing = 2 };
                text.Children.Add(new TextBlock { Text = p.Name, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                    Foreground = (IBrush?)this.FindResource("TextPrimaryBrush") });
                string detail = string.Join(" · ", new[]
                {
                    p.Description,
                    p.Author != null ? $"by {p.Author}" : null,
                    p.OnInXenia ? "on by default in Xenia" : null,
                }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (detail.Length > 0)
                    text.Children.Add(new TextBlock { Text = detail, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                        Foreground = (IBrush?)this.FindResource("TextMutedBrush") });
                var box = new CheckBox { Content = text, Tag = p.Name, IsChecked = read.chosen.Contains(p.Name),
                    VerticalContentAlignment = VerticalAlignment.Top };
                box.IsCheckedChanged += (_, _) => this.FindControl<Button>("SaveBtn")!.IsEnabled = true;
                _boxes.Add((box, p.Name));
                list.Children.Add(box);
            }
        }
        catch (Exception ex) { info.Text = $"The game's patches could not be read: {ex.Message}"; }
        finally { _firstLoad.TrySetResult(); }
    }

    // The game data download from here, then the game's entry read again.
    private async Task DownloadAsync()
    {
        var btn = this.FindControl<Button>("DownloadBtn")!;
        var status = this.FindControl<TextBlock>("StatusText")!;
        btn.IsEnabled = false;
        try
        {
            await Task.Run(() => XeniaGameData.InstallAsync((_, msg) =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() => status.Text = msg)));
            status.Text = "The Xbox 360 game data is installed.";
            this.FindControl<TextBlock>("HeaderInfo")!.Text = "";
            await LoadAsync();
        }
        catch (Exception ex) { status.Text = $"The game data could not be downloaded: {ex.Message}"; }
        finally { btn.IsEnabled = true; }
    }

    private static string CompatHint(string state) => state switch
    {
        "Playable" => " (can be played to the end)",
        "Gameplay" => " (gets into gameplay, with problems)",
        "Loads" => " (loads, does not reach gameplay)",
        "Unplayable" => " (does not run)",
        _ => "",
    };

    private void Save()
    {
        if (_titleId == 0) return;
        var on = _boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Name).ToList();
        try
        {
            XeniaGameData.SetChosen(_titleId, on);
            string line = on.Count == 0
                ? $"Patches for \"{_game.Title}\": all off."
                : $"Patches for \"{_game.Title}\": {on.Count} on, from the next start.";
            this.FindControl<TextBlock>("StatusText")!.Text = line;
            this.FindControl<Button>("SaveBtn")!.IsEnabled = false;
            _status(line);
        }
        catch (Exception ex) { this.FindControl<TextBlock>("StatusText")!.Text = $"Not saved: {ex.Message}"; }
    }
}

using Avalonia.Controls;
using Avalonia.Input;
using Emutastic.Services;

namespace Emutastic.Views;

/// <summary>
/// Asks for player 1's Xbox 360 profile name. ShowDialog&lt;string?&gt; returns a valid name, or null on cancel.
/// First time: shown before the first Xbox 360 game starts; otherwise from the Xbox 360 controls page.
/// </summary>
public partial class Xbox360ProfileDialog : Window
{
    public Xbox360ProfileDialog() : this("", firstTime: true) { }

    public Xbox360ProfileDialog(string current, bool firstTime)
    {
        InitializeComponent();
        var box = this.FindControl<TextBox>("NameBox")!;
        var problem = this.FindControl<TextBlock>("ProblemText")!;
        var ok = this.FindControl<Button>("OkButton")!;
        if (!firstTime)
        {
            this.FindControl<TextBlock>("HeadingText")!.Text = "Change your Xbox 360 profile name";
            this.FindControl<TextBlock>("InfoText")!.Text =
                "Games show this name on high scores, leaderboards and saves. Up to 15 letters, numbers and spaces, " +
                "starting with a letter. Your saves keep going with the new name from the next game you start.";
            ok.Content = "Save";
        }
        box.Text = current;
        box.SelectAll();

        // Problems show once something is typed (the empty box does not open with an error), and on a press of
        // the button with an empty box. The button stays enabled: the theme's buttons have no disabled look.
        void Show(string? why)
        {
            problem.Text = why ?? "";
            problem.IsVisible = why != null;
        }
        void Refresh()
        {
            Show(string.IsNullOrEmpty(box.Text) ? null : Xbox360Profile.Problem(box.Text));
        }
        void Accept()
        {
            string? why = Xbox360Profile.Problem(box.Text);
            if (why == null) Close(box.Text);
            else { Show(why); box.Focus(); }
        }
        box.TextChanged += (_, _) => Refresh();
        ok.Click += (_, _) => Accept();
        this.FindControl<Button>("CancelButton")!.Click += (_, _) => Close((string?)null);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Accept(); else if (e.Key == Key.Escape) Close((string?)null); };
        Opened += (_, _) => box.Focus();
        Refresh();
    }
}

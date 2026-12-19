using System;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Threading;
using Emutastic.Services;

namespace Emutastic.Views;

/// <summary>
/// Offers the copy from a standalone Xenia (Xbox360XeniaImport), then runs it with a progress bar.
/// ShowDialog&lt;bool&gt; returns true when everything was copied; false for Not Now, Cancel or a failure.
/// </summary>
public partial class Xbox360ImportDialog : Window
{
    public Xbox360ImportDialog() : this(new Xbox360XeniaImport.Plan("", "", Array.Empty<(string, long)>(), 0,
        Array.Empty<(string, string?)>())) { }

    public Xbox360ImportDialog(Xbox360XeniaImport.Plan plan)
    {
        InitializeComponent();
        var info = this.FindControl<TextBlock>("InfoText")!;
        var progress = this.FindControl<ProgressBar>("Progress")!;
        var status = this.FindControl<TextBlock>("StatusText")!;
        var cancel = this.FindControl<Button>("CancelButton")!;
        var copy = this.FindControl<Button>("CopyButton")!;

        var names = plan.Profiles.Select(p => p.Gamertag).Where(g => !string.IsNullOrEmpty(g)).ToList();
        string profiles = names.Count switch
        {
            0 => "",
            1 => $" Your profile {names[0]} comes along.",
            _ => $" Your profiles {string.Join(", ", names)} come along.",
        };
        // A no-break space keeps "4.3 GB" on one line.
        static string Size(long bytes) => Xbox360XeniaImport.Size(bytes).Replace(' ', '\u00A0');
        info.Text = $"Emutastic found your Xenia profiles, saves and installed add-ons ({Size(plan.TotalBytes)})." +
                    $"{profiles} Copying them lets your games carry on where you left off. Xenia's own folder is not changed." +
                    " You can also copy later from the Xbox 360 controls page in Preferences.";

        CancellationTokenSource? running = null;
        cancel.Click += (_, _) =>
        {
            if (running != null) running.Cancel();
            else Close(false);
        };
        Closing += (_, e) => { if (running != null) { e.Cancel = true; running.Cancel(); } };

        copy.Click += async (_, _) =>
        {
            running = new CancellationTokenSource();
            copy.IsVisible = false;
            cancel.Content = "Cancel";
            progress.IsVisible = status.IsVisible = true;
            string total = Xbox360XeniaImport.Size(plan.TotalBytes);
            var report = new Progress<long>(done =>
            {
                progress.Value = plan.TotalBytes > 0 ? done * 100.0 / plan.TotalBytes : 100;
                status.Text = $"Copied {Xbox360XeniaImport.Size(done)} of {total}";
            });
            string? failure = null;
            try { await System.Threading.Tasks.Task.Run(() => Xbox360XeniaImport.CopyAsync(plan, report, running.Token)); }
            catch (OperationCanceledException) { failure = "Cancelled. What was copied stays; copying again brings the rest."; }
            catch (Exception ex) { failure = $"The copy stopped: {ex.Message}"; }
            running = null;
            if (failure == null) { Close(true); return; }
            status.Text = failure;
            cancel.Content = "Close";   // with nothing running, its click closes (false)
        };
    }
}

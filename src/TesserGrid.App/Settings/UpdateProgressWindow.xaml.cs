using System.ComponentModel;
using System.Windows;
using TesserGrid.App.Native;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Settings;

public partial class UpdateProgressWindow : Window
{
    private readonly UpdateChecker _checker;
    private bool _allowClose;

    internal UpdateProgressWindow(UpdateChecker checker, string tagName)
    {
        InitializeComponent();
        _checker = checker;
        VersionText.Text = $"TesserGrid {tagName}";
        ApplyState(checker.State);

        _checker.StateChanged += OnUpdateStateChanged;
        Closed += (_, _) => _checker.StateChanged -= OnUpdateStateChanged;
    }

    internal void AllowCloseAndClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && _checker.IsBusy)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnUpdateStateChanged(UpdateCheckState state)
    {
        Dispatcher.BeginInvoke(() => ApplyState(state));
    }

    private void ApplyState(UpdateCheckState state)
    {
        switch (state)
        {
            case UpdateCheckState.Downloading dl:
                HeadingText.Text = "Updating TesserGrid…";
                VersionText.Text = $"TesserGrid {dl.TagName}";
                if (dl.Progress.HasValue)
                {
                    DownloadProgressBar.IsIndeterminate = false;
                    DownloadProgressBar.Value = Math.Clamp(dl.Progress.Value * 100.0, 0.0, 100.0);
                }
                else
                {
                    DownloadProgressBar.IsIndeterminate = true;
                }
                StatusText.Text = UpdateReleaseEvaluator.FormatDownloadProgress(
                    dl.TagName,
                    dl.Progress,
                    dl.DownloadedBytes,
                    dl.TotalBytes);
                break;

            case UpdateCheckState.Installing inst:
                HeadingText.Text = "Installing Update…";
                VersionText.Text = $"TesserGrid {inst.TagName}";
                DownloadProgressBar.IsIndeterminate = true;
                StatusText.Text = UpdateReleaseEvaluator.FormatInstallingMessage(inst.TagName);
                break;

            case UpdateCheckState.Relaunching rel:
                HeadingText.Text = UpdateReleaseEvaluator.FormatRelaunchingMessage();
                VersionText.Text = $"TesserGrid {rel.TagName}";
                DownloadProgressBar.IsIndeterminate = true;
                StatusText.Text = UpdateReleaseEvaluator.FormatRelaunchingMessage();
                break;
        }
    }
}

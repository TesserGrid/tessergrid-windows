using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using TesserGrid.App.Native;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Settings;

public partial class UpdateProgressWindow : Window
{
    private readonly UpdateChecker _checker;
    private readonly Action? _onCancel;
    private bool _allowClose;
    private string _lastAnnouncedPhase = string.Empty;

    internal UpdateProgressWindow(UpdateChecker checker, string tagName, Action? onCancel = null)
    {
        InitializeComponent();
        _checker = checker;
        _onCancel = onCancel;
        ApplySurfaceTheme();
        VersionText.Text = $"TesserGrid {tagName}";
        CancelButton.Visibility = _onCancel is not null ? Visibility.Visible : Visibility.Collapsed;
        ApplyState(checker.State);

        _checker.StateChanged += OnUpdateStateChanged;
        Closed += (_, _) => _checker.StateChanged -= OnUpdateStateChanged;
    }

    private void ApplySurfaceTheme()
    {
        if (SystemParameters.HighContrast)
        {
            Background = SystemColors.WindowBrush;
            HeadingText.Foreground = SystemColors.WindowTextBrush;
            VersionText.Foreground = SystemColors.WindowTextBrush;
            StatusText.Foreground = SystemColors.WindowTextBrush;
        }
    }

    internal void AllowCloseAndClose()
    {
        _allowClose = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        _onCancel?.Invoke();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && _checker.IsBusy)
        {
            if (_checker.State is UpdateCheckState.Downloading && _onCancel is not null)
            {
                CancelButton.IsEnabled = false;
                _onCancel();
            }
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnUpdateStateChanged(UpdateCheckState state)
    {
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(() => ApplyState(state));
        }
    }

    private void AnnouncePhaseIfChanged(string phaseKey)
    {
        if (string.Equals(_lastAnnouncedPhase, phaseKey, StringComparison.Ordinal)) return;
        _lastAnnouncedPhase = phaseKey;
        var peer = UIElementAutomationPeer.FromElement(StatusText) ?? UIElementAutomationPeer.CreatePeerForElement(StatusText);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ApplyState(UpdateCheckState state)
    {
        switch (state)
        {
            case UpdateCheckState.Downloading dl:
                HeadingText.Text = "Updating TesserGrid…";
                VersionText.Text = $"TesserGrid {dl.TagName}";
                CancelButton.Visibility = _onCancel is not null ? Visibility.Visible : Visibility.Collapsed;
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
                AnnouncePhaseIfChanged("downloading");
                break;

            case UpdateCheckState.Installing inst:
                HeadingText.Text = "Installing Update…";
                VersionText.Text = $"TesserGrid {inst.TagName}";
                CancelButton.Visibility = Visibility.Collapsed;
                DownloadProgressBar.IsIndeterminate = true;
                StatusText.Text = UpdateReleaseEvaluator.FormatInstallingMessage(inst.TagName);
                AnnouncePhaseIfChanged("installing");
                break;

            case UpdateCheckState.Relaunching rel:
                HeadingText.Text = UpdateReleaseEvaluator.FormatRelaunchingMessage();
                VersionText.Text = $"TesserGrid {rel.TagName}";
                CancelButton.Visibility = Visibility.Collapsed;
                DownloadProgressBar.IsIndeterminate = true;
                StatusText.Text = UpdateReleaseEvaluator.FormatRelaunchingMessage();
                AnnouncePhaseIfChanged("relaunching");
                break;
        }
    }
}

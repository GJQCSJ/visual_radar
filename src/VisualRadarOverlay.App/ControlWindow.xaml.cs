using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using VisualRadarOverlay.Capture;
using VisualRadarOverlay.Overlay;

namespace VisualRadarOverlay.App;

public partial class ControlWindow : Window
{
    private readonly RadarRuntimeController _runtimeController;
    private readonly AppConfig _defaultConfig;
    private readonly DispatcherTimer _statusTimer;
    private bool _isBusy;

    public ControlWindow(RadarRuntimeController runtimeController, AppConfig defaultConfig)
    {
        _runtimeController = runtimeController;
        _defaultConfig = defaultConfig;

        InitializeComponent();
        SourceInitialized += (_, _) => WindowCaptureInterop.TryExcludeFromCapture(this);

        InputKindComboBox.ItemsSource = new CaptureInputOption[]
        {
            new CaptureInputOption(CaptureInputKind.Desktop, "Desktop Capture"),
            new CaptureInputOption(CaptureInputKind.VideoFile, "Video File"),
        };
        InputKindComboBox.DisplayMemberPath = nameof(CaptureInputOption.Label);
        InputKindComboBox.SelectedValuePath = nameof(CaptureInputOption.Kind);

        InputKindComboBox.SelectedValue = defaultConfig.CaptureInputKind;
        VideoPathTextBox.Text = defaultConfig.VideoFilePath ?? string.Empty;
        LoopVideoCheckBox.IsChecked = defaultConfig.LoopVideoPlayback;
        ShowTentativeCheckBox.IsChecked = defaultConfig.ShowTentativeTracks;
        ShowLostCheckBox.IsChecked = defaultConfig.ShowLostTracks;
        MaxVisibleTracksTextBox.Text = defaultConfig.MaxVisibleTracks.ToString(CultureInfo.InvariantCulture);
        DebugImageStrideTextBox.Text = defaultConfig.DebugImageDumpStride.ToString(CultureInfo.InvariantCulture);

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();

        RefreshInputs();
        RefreshStatus();
        UpdateButtons();
    }

    private async void OnStartClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        try
        {
            SetBusy(true);
            var config = BuildConfigFromInputs();
            await _runtimeController.StartAsync(config);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Unable to start runtime", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
            RefreshStatus();
        }
    }

    private async void OnStopClicked(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        try
        {
            SetBusy(true);
            await _runtimeController.StopAsync();
        }
        finally
        {
            SetBusy(false);
            RefreshStatus();
        }
    }

    private void OnBrowseVideoClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Video files|*.mp4;*.avi;*.mkv;*.mov;*.wmv|All files|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) == true)
        {
            VideoPathTextBox.Text = dialog.FileName;
        }
    }

    private void OnOpenDebugFolderClicked(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_runtimeController.DebugOutputDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = _runtimeController.DebugOutputDirectory,
            UseShellExecute = true,
        });
    }

    private void OnCloseAppClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnInputKindChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        RefreshInputs();
    }

    private AppConfig BuildConfigFromInputs()
    {
        if (InputKindComboBox.SelectedValue is not CaptureInputKind inputKind)
        {
            throw new InvalidOperationException("Select a capture source before starting the runtime.");
        }

        if (!int.TryParse(MaxVisibleTracksTextBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxVisibleTracks) || maxVisibleTracks < 0)
        {
            throw new InvalidOperationException("Max visible tracks must be a non-negative integer.");
        }

        if (!int.TryParse(DebugImageStrideTextBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var debugImageDumpStride) || debugImageDumpStride <= 0)
        {
            throw new InvalidOperationException("Debug image stride must be a positive integer.");
        }

        string? videoFilePath = null;
        if (inputKind == CaptureInputKind.VideoFile)
        {
            if (string.IsNullOrWhiteSpace(VideoPathTextBox.Text))
            {
                throw new InvalidOperationException("Choose a video file before starting video-file input.");
            }

            videoFilePath = Path.GetFullPath(VideoPathTextBox.Text.Trim());
            if (!File.Exists(videoFilePath))
            {
                throw new InvalidOperationException($"Video file was not found: {videoFilePath}");
            }
        }

        return _defaultConfig with
        {
            CaptureInputKind = inputKind,
            VideoFilePath = videoFilePath,
            LoopVideoPlayback = LoopVideoCheckBox.IsChecked ?? true,
            ShowTentativeTracks = ShowTentativeCheckBox.IsChecked ?? false,
            ShowLostTracks = ShowLostCheckBox.IsChecked ?? false,
            MaxVisibleTracks = maxVisibleTracks,
            DebugImageDumpStride = debugImageDumpStride,
        };
    }

    private void RefreshInputs()
    {
        var isVideoMode = InputKindComboBox.SelectedValue is CaptureInputKind.VideoFile;
        VideoPathTextBox.IsEnabled = isVideoMode && !_isBusy;
        BrowseButton.IsEnabled = isVideoMode && !_isBusy;
        LoopVideoCheckBox.IsEnabled = isVideoMode && !_isBusy;
    }

    private void RefreshStatus()
    {
        var modeLabel = InputKindComboBox.SelectedValue is CaptureInputKind.VideoFile ? "video-file" : "desktop";
        StatusTextBox.Text =
            $"state={(_runtimeController.IsRunning ? "running" : "stopped")}\r\n" +
            $"selected_mode={modeLabel}\r\n" +
            $"debug_dir={_runtimeController.DebugOutputDirectory}\r\n\r\n" +
            $"{_runtimeController.GetStatusText()}";
    }

    private void SetBusy(bool isBusy)
    {
        _isBusy = isBusy;
        UpdateButtons();
        RefreshInputs();
    }

    private void UpdateButtons()
    {
        StartButton.IsEnabled = !_isBusy;
        StopButton.IsEnabled = !_isBusy && _runtimeController.IsRunning;
        OpenDebugButton.IsEnabled = !_isBusy;
        InputKindComboBox.IsEnabled = !_isBusy;
        ShowTentativeCheckBox.IsEnabled = !_isBusy;
        ShowLostCheckBox.IsEnabled = !_isBusy;
        MaxVisibleTracksTextBox.IsEnabled = !_isBusy;
        DebugImageStrideTextBox.IsEnabled = !_isBusy;
    }

    private sealed record CaptureInputOption(CaptureInputKind Kind, string Label);
}

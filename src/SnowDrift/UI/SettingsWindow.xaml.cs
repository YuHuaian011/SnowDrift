using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnowDrift.Models;

namespace SnowDrift.UI;

public interface ISnowAppController
{
    int ActiveMonitorCount { get; }
    double CurrentPrimaryWind { get; }
    bool IsSnowplowActive { get; }
    string SnowplowHotkeyStatus { get; }
    void ClearAllSnow();
    void RecallCompanions();
    void ToggleSnowplow();
    void ShutdownApp();
}

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ISnowAppController _app;
    private readonly DispatcherTimer _statusTimer;

    public bool AllowClose { get; set; }

    public SettingsWindow(AppSettings settings, ISnowAppController app)
    {
        InitializeComponent();
        TryLoadWindowIcon();

        _settings = settings;
        _app = app;
        DataContext = _settings;

        _settings.PropertyChanged += OnSettingsPropertyChanged;
        SyncDerivedUi();

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _statusTimer.Tick += (_, _) => RefreshLiveStats();
        _statusTimer.Start();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _statusTimer.Stop();
        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        base.OnClosing(e);
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(SyncDerivedUi);
    }

    private void SyncDerivedUi()
    {
        FlakeCountLabel.Text = $"{_settings.FlakeCount} 枚";
        FallSpeedLabel.Text = $"{_settings.FallSpeed:0.00}×";
        FlakeScaleLabel.Text = $"{_settings.FlakeScale:0.00}×";
        WindLabel.Text = Math.Abs(_settings.WindStrength) < 0.04
            ? "无风 (0)"
            : (_settings.WindStrength > 0 ? $"右风 +{_settings.WindStrength:0.00}" : $"左风 {_settings.WindStrength:0.00}");
        OpacityLabel.Text = $"{(int)Math.Round(_settings.SnowOpacity * 100)}%";

        MaxDepthLabel.Text = $"{(int)Math.Round(_settings.MaxAccumulationDepth)} px";
        AccRateLabel.Text = $"{_settings.AccumulationRate:0.0}×";
        ShakeSensLabel.Text = $"{_settings.ShakeSensitivity:0.0}×";
        FairyLightBrightnessLabel.Text = $"{(int)Math.Round(_settings.FairyLightBrightness * 100)}%";
        CompanionScaleLabel.Text = $"{(int)Math.Round(_settings.CompanionScale * 100)}%";

        PauseToggleBtn.Content = _settings.IsPaused ? "▶ 恢复降雪" : "⏸ 暂停降雪";

        LightClassicRadio.IsChecked = _settings.FairyLightStyle == FairyLightStyle.ClassicFestive;
        LightWarmRadio.IsChecked = _settings.FairyLightStyle == FairyLightStyle.WarmWhite;
        LightAuroraRadio.IsChecked = _settings.FairyLightStyle == FairyLightStyle.AuroraIce;

        AreaAllRadio.IsChecked = _settings.CompanionArea == CompanionAreaMode.WindowsAndTaskbar;
        AreaTaskbarRadio.IsChecked = _settings.CompanionArea == CompanionAreaMode.TaskbarOnly;

        PlowHotkeyCtrlAltSRadio.IsChecked = _settings.SnowplowHotkey == SnowplowHotkeyMode.CtrlAltS;
        PlowHotkeyAltSRadio.IsChecked = _settings.SnowplowHotkey == SnowplowHotkeyMode.AltS;

        MonAllRadio.IsChecked = _settings.MonitorMode == MonitorMode.AllMonitors;
        MonPrimaryRadio.IsChecked = _settings.MonitorMode == MonitorMode.PrimaryOnly;

        Fps30Radio.IsChecked = _settings.TargetFps <= 35;
        Fps45Radio.IsChecked = _settings.TargetFps is > 35 and <= 52;
        Fps60Radio.IsChecked = _settings.TargetFps > 52;

        RefreshLiveStats();
    }

    public void RefreshLiveStats()
    {
        bool plowActive = _app.IsSnowplowActive;
        SnowplowToggleBtn.Content = plowActive ? "🚦 驶离任务栏 (Esc)" : "🚜 召唤扫雪车";
        string hkStatus = _app.SnowplowHotkeyStatus;
        if (!string.IsNullOrEmpty(hkStatus))
        {
            SnowplowHotkeyStatusText.Text = $"热键状态：{hkStatus}";
        }

        if (_settings.IsPaused)
        {
            LiveStatusText.Text = "已暂停（低功耗休眠中）";
            return;
        }

        double wind = _app.CurrentPrimaryWind;
        string windDir = Math.Abs(wind) < 8 ? "微风" : (wind > 0 ? $"向右 {wind:0} px/s" : $"向左 {Math.Abs(wind):0} px/s");
        string plowHint = plowActive ? " · 扫雪车驾驶中(A/D)" : string.Empty;
        LiveStatusText.Text = $"运行中 · 已覆盖 {_app.ActiveMonitorCount} 块屏幕 · 实时风场：{windDir}{plowHint}";
    }

    private void NavTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelWeather is null) return;

        PanelWeather.Visibility = TabWeather.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelPhysics.Visibility = TabPhysics.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelCompanions.Visibility = TabCompanions.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelSystem.Visibility = TabSystem.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PresetBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<WeatherPreset>(tag, out var preset))
        {
            _settings.ApplyPreset(preset);
        }
    }

    private void AreaRadio_Click(object sender, RoutedEventArgs e)
    {
        _settings.CompanionArea = AreaTaskbarRadio.IsChecked == true
            ? CompanionAreaMode.TaskbarOnly
            : CompanionAreaMode.WindowsAndTaskbar;
    }

    private void LightStyleRadio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<FairyLightStyle>(tag, out var style))
        {
            _settings.FairyLightStyle = style;
        }
    }

    private void MonitorModeRadio_Click(object sender, RoutedEventArgs e)
    {
        _settings.MonitorMode = MonPrimaryRadio.IsChecked == true
            ? MonitorMode.PrimaryOnly
            : MonitorMode.AllMonitors;
    }

    private void FpsRadio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string s } && int.TryParse(s, out int fps))
        {
            _settings.TargetFps = fps;
        }
    }

    private void PauseToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsPaused = !_settings.IsPaused;
    }

    private void ClearSnowBtn_Click(object sender, RoutedEventArgs e)
    {
        _app.ClearAllSnow();
    }

    private void RecallCompanionsBtn_Click(object sender, RoutedEventArgs e)
    {
        _app.RecallCompanions();
    }

    private void ToggleSnowplowBtn_Click(object sender, RoutedEventArgs e)
    {
        _app.ToggleSnowplow();
        RefreshLiveStats();
    }

    private void PlowHotkeyRadio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<SnowplowHotkeyMode>(tag, out var mode))
        {
            _settings.SnowplowHotkey = mode;
        }
    }

    private void ResetDefaultsBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetDefaults();
    }

    private void HideToTrayBtn_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void ExitAppBtn_Click(object sender, RoutedEventArgs e)
    {
        _app.ShutdownApp();
    }

    private void TryLoadWindowIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/SnowDrift;component/Assets/SnowDrift.ico", UriKind.Absolute);
            Icon = BitmapFrame.Create(uri);
        }
        catch
        {
            // Ignore in headless test hosts without WPF pack URI scheme registration.
        }

        try
        {
            var avatarUri = new Uri("pack://application:,,,/SnowDrift;component/Assets/catgirl_avatar.png", UriKind.Absolute);
            CatgirlAvatarImage.Source = BitmapFrame.Create(avatarUri);
        }
        catch
        {
            // Ignore in headless test hosts without WPF pack URI scheme registration.
        }
    }
}

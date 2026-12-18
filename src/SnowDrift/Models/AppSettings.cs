using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SnowDrift.Models;

public enum MonitorMode
{
    AllMonitors = 0,
    PrimaryOnly = 1
}

public enum CompanionAreaMode
{
    WindowsAndTaskbar = 0,
    TaskbarOnly = 1
}

public enum WeatherPreset
{
    Custom = 0,
    GentleFlurry = 1,
    CozyWinter = 2,
    Blizzard = 3,
    MinimalCalm = 4
}

public enum FairyLightStyle
{
    ClassicFestive = 0,
    WarmWhite = 1,
    AuroraIce = 2
}

public enum SnowplowHotkeyMode
{
    CtrlAltS = 0,
    AltS = 1
}

public sealed class AppSettings : INotifyPropertyChanged
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private bool _isPaused;
    private int _flakeCount = 260;
    private double _fallSpeed = 1.0;
    private double _flakeScale = 1.0;
    private double _windStrength = 0.04;
    private bool _dynamicWindGusts = true;
    private double _snowOpacity = 0.92;

    private bool _accumulateOnWindows = true;
    private bool _accumulateOnTaskbar = true;
    private double _maxAccumulationDepth = 22.0;
    private double _accumulationRate = 1.0;
    private bool _mouseSnowSweep = true;
    private bool _mouseAirTurbulence = true;
    private double _shakeSensitivity = 1.0;

    private bool _enableFairyLights = true;
    private bool _fairyLightsOnWindows = true;
    private bool _fairyLightsOnTaskbar = true;
    private FairyLightStyle _fairyLightStyle = FairyLightStyle.ClassicFestive;
    private double _fairyLightBrightness = 0.90;

    private bool _enableMochi = true;
    private bool _enablePino = true;
    private double _companionScale = 1.0;
    private CompanionAreaMode _companionArea = CompanionAreaMode.WindowsAndTaskbar;
    private SnowplowHotkeyMode _snowplowHotkey = SnowplowHotkeyMode.CtrlAltS;

    private MonitorMode _monitorMode = MonitorMode.AllMonitors;
    private int _targetFps = 60;
    private bool _pauseOnFullscreen = true;
    private bool _excludeFromCapture = true;
    private bool _dimOverActiveWindow = false;
    private bool _launchAtStartup = false;
    private WeatherPreset _activePreset = WeatherPreset.CozyWinter;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsPaused
    {
        get => _isPaused;
        set => SetField(ref _isPaused, value);
    }

    public int FlakeCount
    {
        get => _flakeCount;
        set => SetField(ref _flakeCount, Math.Clamp(value, 30, 800));
    }

    public double FallSpeed
    {
        get => _fallSpeed;
        set => SetField(ref _fallSpeed, Math.Clamp(value, 0.3, 2.5));
    }

    public double FlakeScale
    {
        get => _flakeScale;
        set => SetField(ref _flakeScale, Math.Clamp(value, 0.5, 2.0));
    }

    /// <summary>Base horizontal wind bias from -1.0 (left) to +1.0 (right).</summary>
    public double WindStrength
    {
        get => _windStrength;
        set => SetField(ref _windStrength, Math.Clamp(value, -1.0, 1.0));
    }

    public bool DynamicWindGusts
    {
        get => _dynamicWindGusts;
        set => SetField(ref _dynamicWindGusts, value);
    }

    public double SnowOpacity
    {
        get => _snowOpacity;
        set => SetField(ref _snowOpacity, Math.Clamp(value, 0.25, 1.0));
    }

    public bool AccumulateOnWindows
    {
        get => _accumulateOnWindows;
        set => SetField(ref _accumulateOnWindows, value);
    }

    public bool AccumulateOnTaskbar
    {
        get => _accumulateOnTaskbar;
        set => SetField(ref _accumulateOnTaskbar, value);
    }

    public double MaxAccumulationDepth
    {
        get => _maxAccumulationDepth;
        set => SetField(ref _maxAccumulationDepth, Math.Clamp(value, 8.0, 42.0));
    }

    public double AccumulationRate
    {
        get => _accumulationRate;
        set => SetField(ref _accumulationRate, Math.Clamp(value, 0.3, 2.5));
    }

    public bool MouseSnowSweep
    {
        get => _mouseSnowSweep;
        set => SetField(ref _mouseSnowSweep, value);
    }

    public bool MouseAirTurbulence
    {
        get => _mouseAirTurbulence;
        set => SetField(ref _mouseAirTurbulence, value);
    }

    public double ShakeSensitivity
    {
        get => _shakeSensitivity;
        set => SetField(ref _shakeSensitivity, Math.Clamp(value, 0.3, 2.5));
    }

    public bool EnableFairyLights
    {
        get => _enableFairyLights;
        set => SetField(ref _enableFairyLights, value);
    }

    public bool FairyLightsOnWindows
    {
        get => _fairyLightsOnWindows;
        set => SetField(ref _fairyLightsOnWindows, value);
    }

    public bool FairyLightsOnTaskbar
    {
        get => _fairyLightsOnTaskbar;
        set => SetField(ref _fairyLightsOnTaskbar, value);
    }

    public FairyLightStyle FairyLightStyle
    {
        get => _fairyLightStyle;
        set => SetField(ref _fairyLightStyle, value);
    }

    public double FairyLightBrightness
    {
        get => _fairyLightBrightness;
        set => SetField(ref _fairyLightBrightness, Math.Clamp(value, 0.35, 1.0));
    }

    public bool EnableMochi
    {
        get => _enableMochi;
        set => SetField(ref _enableMochi, value);
    }

    public bool EnablePino
    {
        get => _enablePino;
        set => SetField(ref _enablePino, value);
    }

    public double CompanionScale
    {
        get => _companionScale;
        set => SetField(ref _companionScale, Math.Clamp(value, 0.7, 1.5));
    }

    public CompanionAreaMode CompanionArea
    {
        get => _companionArea;
        set => SetField(ref _companionArea, value);
    }

    public SnowplowHotkeyMode SnowplowHotkey
    {
        get => _snowplowHotkey;
        set => SetField(ref _snowplowHotkey, value);
    }

    public MonitorMode MonitorMode
    {
        get => _monitorMode;
        set => SetField(ref _monitorMode, value);
    }

    public int TargetFps
    {
        get => _targetFps;
        set => SetField(ref _targetFps, value switch { <= 35 => 30, <= 52 => 45, _ => 60 });
    }

    public bool PauseOnFullscreen
    {
        get => _pauseOnFullscreen;
        set => SetField(ref _pauseOnFullscreen, value);
    }

    public bool ExcludeFromCapture
    {
        get => _excludeFromCapture;
        set => SetField(ref _excludeFromCapture, value);
    }

    public bool DimOverActiveWindow
    {
        get => _dimOverActiveWindow;
        set => SetField(ref _dimOverActiveWindow, value);
    }

    public bool LaunchAtStartup
    {
        get => _launchAtStartup;
        set => SetField(ref _launchAtStartup, value);
    }

    public WeatherPreset ActivePreset
    {
        get => _activePreset;
        set => SetField(ref _activePreset, value);
    }

    public void ApplyPreset(WeatherPreset preset)
    {
        switch (preset)
        {
            case WeatherPreset.GentleFlurry:
                FlakeCount = 130;
                FallSpeed = 0.72;
                FlakeScale = 0.92;
                WindStrength = 0.02;
                DynamicWindGusts = true;
                SnowOpacity = 0.85;
                AccumulationRate = 0.75;
                MaxAccumulationDepth = 16.0;
                break;

            case WeatherPreset.CozyWinter:
                FlakeCount = 260;
                FallSpeed = 1.0;
                FlakeScale = 1.0;
                WindStrength = 0.04;
                DynamicWindGusts = true;
                SnowOpacity = 0.92;
                AccumulationRate = 1.0;
                MaxAccumulationDepth = 22.0;
                break;

            case WeatherPreset.Blizzard:
                FlakeCount = 560;
                FallSpeed = 1.75;
                FlakeScale = 1.12;
                WindStrength = 0.55;
                DynamicWindGusts = true;
                SnowOpacity = 0.96;
                AccumulationRate = 1.7;
                MaxAccumulationDepth = 34.0;
                break;

            case WeatherPreset.MinimalCalm:
                FlakeCount = 75;
                FallSpeed = 0.58;
                FlakeScale = 0.85;
                WindStrength = 0.0;
                DynamicWindGusts = false;
                SnowOpacity = 0.72;
                AccumulationRate = 0.55;
                MaxAccumulationDepth = 12.0;
                break;

            default:
                return;
        }

        ActivePreset = preset;
    }

    public void ResetDefaults()
    {
        IsPaused = false;
        ApplyPreset(WeatherPreset.CozyWinter);
        AccumulateOnWindows = true;
        AccumulateOnTaskbar = true;
        MouseSnowSweep = true;
        MouseAirTurbulence = true;
        ShakeSensitivity = 1.0;
        EnableFairyLights = true;
        FairyLightsOnWindows = true;
        FairyLightsOnTaskbar = true;
        FairyLightStyle = FairyLightStyle.ClassicFestive;
        FairyLightBrightness = 0.90;
        EnableMochi = true;
        EnablePino = true;
        CompanionScale = 1.0;
        CompanionArea = CompanionAreaMode.WindowsAndTaskbar;
        SnowplowHotkey = SnowplowHotkeyMode.CtrlAltS;
        MonitorMode = MonitorMode.AllMonitors;
        TargetFps = 60;
        PauseOnFullscreen = true;
        ExcludeFromCapture = true;
        DimOverActiveWindow = false;
    }

    public static string GetSettingsPath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SnowDrift");
        return Path.Combine(dir, "settings.json");
    }

    public static AppSettings Load(string? path = null)
    {
        string targetPath = path ?? GetSettingsPath();
        try
        {
            if (File.Exists(targetPath))
            {
                string json = File.ReadAllText(targetPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("MouseInteraction", out var legacyProp) &&
                        legacyProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        bool legacyVal = legacyProp.GetBoolean();
                        if (!doc.RootElement.TryGetProperty(nameof(MouseSnowSweep), out _))
                        {
                            loaded.MouseSnowSweep = legacyVal;
                        }

                        if (!doc.RootElement.TryGetProperty(nameof(MouseAirTurbulence), out _))
                        {
                            loaded.MouseAirTurbulence = legacyVal;
                        }
                    }

                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to clean defaults if settings file is unreadable or corrupt.
        }

        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        string targetPath = path ?? GetSettingsPath();
        try
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(targetPath, json);
        }
        catch
        {
            // Ignore transient IO failures during rapid slider drags.
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }
}

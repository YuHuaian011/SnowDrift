using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SnowDrift.Interop;
using SnowDrift.Models;

namespace SnowDrift.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private readonly IntPtr _rawHIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _fairyLightsItem;
    private readonly ToolStripMenuItem _mochiItem;
    private readonly ToolStripMenuItem _pinoItem;
    private readonly ToolStripMenuItem _snowplowItem;
    private readonly AppSettings _settings;
    private bool _snowplowDriving;

    public event Action? OpenSettingsRequested;
    public event Action? ClearSnowRequested;
    public event Action? RecallCompanionsRequested;
    public event Action? ToggleSnowplowRequested;
    public event Action? ExitRequested;

    public TrayService(AppSettings settings)
    {
        _settings = settings;
        (_trayIcon, _rawHIcon) = CreateSnowflakeIcon();

        var menu = new ContextMenuStrip();

        var openItem = new ToolStripMenuItem("打开设置面板")
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        openItem.Click += (_, _) => OpenSettingsRequested?.Invoke();
        menu.Items.Add(openItem);

        _pauseItem = new ToolStripMenuItem("暂停降雪");
        _pauseItem.Click += (_, _) => _settings.IsPaused = !_settings.IsPaused;
        menu.Items.Add(_pauseItem);

        var clearItem = new ToolStripMenuItem("一键吹散积雪");
        clearItem.Click += (_, _) => ClearSnowRequested?.Invoke();
        menu.Items.Add(clearItem);

        _fairyLightsItem = new ToolStripMenuItem("悬挂彩灯（窗口 / 任务栏）") { CheckOnClick = false };
        _fairyLightsItem.Click += (_, _) => _settings.EnableFairyLights = !_settings.EnableFairyLights;
        menu.Items.Add(_fairyLightsItem);

        menu.Items.Add(new ToolStripSeparator());

        var presetMenu = new ToolStripMenuItem("天气预设");
        AddPresetItem(presetMenu, "轻柔微雪", WeatherPreset.GentleFlurry);
        AddPresetItem(presetMenu, "冬日漫雪（推荐）", WeatherPreset.CozyWinter);
        AddPresetItem(presetMenu, "凛冬暴雪", WeatherPreset.Blizzard);
        AddPresetItem(presetMenu, "静谧极简", WeatherPreset.MinimalCalm);
        menu.Items.Add(presetMenu);

        _mochiItem = new ToolStripMenuItem("柴犬「团子 Mochi」") { CheckOnClick = false };
        _mochiItem.Click += (_, _) => _settings.EnableMochi = !_settings.EnableMochi;
        menu.Items.Add(_mochiItem);

        _pinoItem = new ToolStripMenuItem("Gemini 猫娘（铲雪 / 攀岩）") { CheckOnClick = false };
        _pinoItem.Click += (_, _) => _settings.EnablePino = !_settings.EnablePino;
        menu.Items.Add(_pinoItem);

        var recallItem = new ToolStripMenuItem("召唤小宠物回任务栏");
        recallItem.Click += (_, _) => RecallCompanionsRequested?.Invoke();
        menu.Items.Add(recallItem);

        _snowplowItem = new ToolStripMenuItem("召唤任务栏扫雪车");
        _snowplowItem.Click += (_, _) => ToggleSnowplowRequested?.Invoke();
        menu.Items.Add(_snowplowItem);

        menu.Items.Add(new ToolStripSeparator());

        var exitItem = new ToolStripMenuItem("退出雪窗");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(exitItem);

        menu.Opening += (_, _) => SyncMenuStates();

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "SnowDrift 雪窗 - 桌面冬日降雪",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                OpenSettingsRequested?.Invoke();
            }
        };

        SyncMenuStates();
    }

    public void SyncMenuStates(bool? snowplowDriving = null)
    {
        if (snowplowDriving.HasValue)
        {
            _snowplowDriving = snowplowDriving.Value;
        }

        string hk = SnowplowInputService.FormatHotkeyLabel(_settings.SnowplowHotkey);
        _snowplowItem.Text = _snowplowDriving
            ? $"让扫雪车驶离任务栏（{hk} / Esc）"
            : $"召唤任务栏扫雪车（{hk}）";
        _snowplowItem.Checked = _snowplowDriving;

        _pauseItem.Text = _settings.IsPaused ? "恢复降雪" : "暂停降雪";
        _fairyLightsItem.Checked = _settings.EnableFairyLights;
        _mochiItem.Checked = _settings.EnableMochi;
        _pinoItem.Checked = _settings.EnablePino;
        _notifyIcon.Text = _settings.IsPaused
            ? "SnowDrift 雪窗（已暂停）"
            : "SnowDrift 雪窗 - 桌面冬日降雪";
    }

    public void ShowTip(string title, string message)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(2500, title, message, ToolTipIcon.None);
        }
        catch
        {
            // Ignore notification balloon errors on restricted shells.
        }
    }

    private void AddPresetItem(ToolStripMenuItem parent, string label, WeatherPreset preset)
    {
        var item = new ToolStripMenuItem(label);
        item.Click += (_, _) => _settings.ApplyPreset(preset);
        parent.DropDownItems.Add(item);
    }

    private static (Icon icon, IntPtr rawHandle) CreateSnowflakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Deep winter circle badge so the snowflake pops in both light and dark taskbars
        using var bgBrush = new LinearGradientBrush(
            new Rectangle(1, 1, 30, 30),
            Color.FromArgb(245, 30, 64, 118),
            Color.FromArgb(245, 14, 116, 178),
            45f);
        g.FillEllipse(bgBrush, 1, 1, 30, 30);

        using var borderPen = new Pen(Color.FromArgb(200, 186, 230, 253), 1.3f);
        g.DrawEllipse(borderPen, 1.5f, 1.5f, 29f, 29f);

        using var snowPen = new Pen(Color.White, 2.0f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        using var branchPen = new Pen(Color.FromArgb(245, 224, 242, 254), 1.45f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        float cx = 16f, cy = 16f, r = 10.5f;
        for (int i = 0; i < 6; i++)
        {
            double a = i * Math.PI / 3.0;
            float cos = (float)Math.Cos(a);
            float sin = (float)Math.Sin(a);
            g.DrawLine(snowPen, cx, cy, cx + cos * r, cy + sin * r);

            float bx = cx + cos * (r * 0.58f);
            float by = cy + sin * (r * 0.58f);
            float blen = 3.8f;
            g.DrawLine(branchPen, bx, by, bx + (float)Math.Cos(a - 0.72) * blen, by + (float)Math.Sin(a - 0.72) * blen);
            g.DrawLine(branchPen, bx, by, bx + (float)Math.Cos(a + 0.72) * blen, by + (float)Math.Sin(a + 0.72) * blen);
        }

        IntPtr hIcon = bmp.GetHicon();
        Icon cloned = (Icon)Icon.FromHandle(hIcon).Clone();
        Win32Native.DestroyIcon(hIcon);
        return (cloned, IntPtr.Zero);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
        if (_rawHIcon != IntPtr.Zero)
        {
            Win32Native.DestroyIcon(_rawHIcon);
        }
    }
}

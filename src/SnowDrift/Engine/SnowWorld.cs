using SnowDrift.Models;
using SnowDrift.Services;

namespace SnowDrift.Engine;

/// <summary>
/// Per-monitor real-time simulation world: wind gusts, multi-depth snowflakes,
/// window/taskbar snow surfaces, falling chunks, cursor wake, mini snowmen, and companions.
/// </summary>
public sealed class SnowWorld
{
    private readonly Random _rng;
    private SnowFlake[] _flakes = [];
    private int _activeFlakeCount;

    private readonly Dictionary<long, SnowSurface> _surfaces = new();
    private readonly List<SnowChunk> _chunks = new(128);
    private readonly List<SparkleDust> _dust = new(128);
    private readonly List<MiniSnowman> _snowmen = new(8);
    private readonly HashSet<long> _seenIdsBuffer = new();
    private readonly List<long> _removeIdsBuffer = new();

    private double _elapsedTime;
    private double _gustPulse;
    private double _gustTarget;
    private double _gustTimer;

    private bool _hasPrevCursor;
    private double _prevCursorX;
    private double _prevCursorY;
    private MonitorSceneSnapshot? _lastSyncedScene;
    private double _lastSceneSyncTime;

    public double Width { get; private set; }
    public double Height { get; private set; }
    public bool IsPrimaryMonitor { get; }
    public bool IsPausedByFullscreen { get; private set; }
    public double CurrentWindPxPerSec { get; private set; }
    public double ElapsedTime => _elapsedTime;
    public LocalRect? ActiveWindowRect { get; private set; }

    public ReadOnlySpan<SnowFlake> ActiveFlakes => _flakes.AsSpan(0, _activeFlakeCount);
    public IReadOnlyDictionary<long, SnowSurface> Surfaces => _surfaces;
    public IReadOnlyList<SnowChunk> Chunks => _chunks;
    public IReadOnlyList<SparkleDust> Dust => _dust;
    public IReadOnlyList<MiniSnowman> Snowmen => _snowmen;
    public CompanionEntity? Mochi { get; private set; }
    public CompanionEntity? Pino { get; private set; }
    public SnowplowEntity? Snowplow { get; private set; }

    public SnowWorld(double width, double height, bool isPrimaryMonitor, int? seed = null)
    {
        Width = Math.Max(320, width);
        Height = Math.Max(240, height);
        IsPrimaryMonitor = isPrimaryMonitor;
        _rng = seed.HasValue ? new Random(seed.Value) : new Random(HashCode.Combine(Environment.TickCount, width, height));

        // Companions roam the primary monitor by default so they stay charming and focused.
        if (isPrimaryMonitor)
        {
            Mochi = new CompanionEntity(CompanionKind.MochiShiba, Width * 0.32, 60.0);
            Pino = new CompanionEntity(CompanionKind.PinoShoveler, Width * 0.68, 90.0);
            Snowplow = new SnowplowEntity();
        }

        EnsureFlakeCapacity(260, scatterFullHeight: true, flakeScale: 1.0);
    }

    public void Resize(double width, double height)
    {
        Width = Math.Max(320, width);
        Height = Math.Max(240, height);
    }

    public void TriggerClearSnowGust()
    {
        double push = CurrentWindPxPerSec >= 0 ? 150.0 : -150.0;
        foreach (var kv in _surfaces)
        {
            kv.Value.ShedAll(_chunks, _rng, push);
        }

        // Also pop any mini snowmen into bursts of snow chunks!
        foreach (var sm in _snowmen)
        {
            BurstSnowman(sm);
        }

        _snowmen.Clear();
        _gustPulse = push * 1.4;
    }

    public void RecallCompanionsToTaskbar()
    {
        Mochi?.RecallToTaskbar(Width);
        Pino?.RecallToTaskbar(Width);
    }

    public void BeginCatgirlDrag(double cursorDipX, double cursorDipY)
    {
        Pino?.BeginDrag(cursorDipX, cursorDipY);
    }

    public void MoveCatgirlDrag(double cursorDipX, double cursorDipY)
    {
        Pino?.UpdateDragTarget(cursorDipX, cursorDipY, Width, Height);
    }

    public void EndCatgirlDrag(AppSettings settings)
    {
        Pino?.EndDrag(_surfaces, settings.CompanionArea, _rng);
    }

    public SnowSurface? FindTaskbarSurface()
    {
        foreach (var kv in _surfaces)
        {
            if (kv.Value.IsTaskbar)
            {
                return kv.Value;
            }
        }

        return null;
    }

    public void ToggleSnowplow()
    {
        Snowplow?.Toggle(FindTaskbarSurface(), Width, Height);
    }

    public void RequestSnowplowExit()
    {
        Snowplow?.RequestExit(FindTaskbarSurface(), Width);
    }

    public void Step(double dt, MonitorSceneSnapshot? scene, AppSettings settings)
    {
        bool cursorOnMon = scene?.CursorOnMonitor ?? false;
        double cx = scene?.CursorX ?? 0.0;
        double cy = scene?.CursorY ?? 0.0;
        Step(dt, scene, settings, cursorOnMon, cx, cy, snowplowDriveInput: 0);
    }

    public void Step(
        double dt,
        MonitorSceneSnapshot? scene,
        AppSettings settings,
        bool cursorOnMonitor,
        double liveCursorX,
        double liveCursorY)
    {
        Step(dt, scene, settings, cursorOnMonitor, liveCursorX, liveCursorY, snowplowDriveInput: 0);
    }

    public void Step(
        double dt,
        MonitorSceneSnapshot? scene,
        AppSettings settings,
        bool cursorOnMonitor,
        double liveCursorX,
        double liveCursorY,
        int snowplowDriveInput)
    {
        double clampedDt = Math.Clamp(dt, 0.001, 0.05);
        _elapsedTime += clampedDt;

        if (scene is not null)
        {
            IsPausedByFullscreen = settings.PauseOnFullscreen && scene.HasFullscreenApp;
            ActiveWindowRect = scene.ActiveWindowRect;
        }

        if (settings.IsPaused || IsPausedByFullscreen)
        {
            return;
        }

        // Scale flake count modestly by monitor area relative to 1920x1080
        double areaRatio = Math.Clamp((Width * Height) / (1920.0 * 1080.0), 0.55, 2.2);
        int desiredFlakes = Math.Clamp((int)Math.Round(settings.FlakeCount * areaRatio), 24, 950);
        EnsureFlakeCapacity(desiredFlakes, scatterFullHeight: false, settings.FlakeScale);

        UpdateWind(clampedDt, settings);

        // Compute cursor velocity at full render frame rate (decoupled from slower window tracker!)
        double cursorVx = 0, cursorVy = 0, cursorSpeed = 0;
        bool cursorActive = cursorOnMonitor;
        double cursorX = liveCursorX;
        double cursorY = liveCursorY;
        if (cursorActive)
        {
            if (_hasPrevCursor)
            {
                cursorVx = (cursorX - _prevCursorX) / clampedDt;
                cursorVy = (cursorY - _prevCursorY) / clampedDt;
                cursorSpeed = double.Hypot(cursorVx, cursorVy);
            }

            _prevCursorX = cursorX;
            _prevCursorY = cursorY;
            _hasPrevCursor = true;
        }
        else
        {
            _hasPrevCursor = false;
        }

        // Sync surfaces ONLY when a fresh scene snapshot arrived from the background tracker!
        // This eliminates redundant per-frame diffing and yields accurate window drag velocities.
        if (scene is not null && !ReferenceEquals(scene, _lastSyncedScene))
        {
            double sceneDt = _lastSyncedScene is null ? clampedDt : Math.Clamp(_elapsedTime - _lastSceneSyncTime, 0.016, 0.15);
            _lastSyncedScene = scene;
            _lastSceneSyncTime = _elapsedTime;
            SyncSurfaces(scene.Surfaces, sceneDt, settings);
        }

        // Cursor sweeps accumulated snow off windows and taskbar!
        if (settings.MouseSnowSweep && cursorActive && cursorSpeed > 45.0)
        {
            foreach (var kv in _surfaces)
            {
                kv.Value.SweepWithCursor(
                    _prevCursorX - cursorVx * clampedDt,
                    _prevCursorY - cursorVy * clampedDt,
                    cursorX,
                    cursorY,
                    cursorVx,
                    cursorVy,
                    brushRadius: 24.0,
                    _chunks,
                    _dust,
                    _rng);
            }

            // Sweeping fast through a mini snowman knocks it into snow chunks!
            for (int i = _snowmen.Count - 1; i >= 0; i--)
            {
                var sm = _snowmen[i];
                if (cursorSpeed > 260.0 && double.Hypot(cursorX - sm.WorldX, cursorY - (sm.BaseY - 12)) < 22.0)
                {
                    BurstSnowman(sm);
                    _snowmen.RemoveAt(i);
                }
            }
        }

        StepFlakes(clampedDt, settings, cursorActive, cursorX, cursorY, cursorVx, cursorVy, cursorSpeed);
        StepChunks(clampedDt, settings);
        StepDust(clampedDt);
        StepSnowmen(clampedDt);

        foreach (var kv in _surfaces)
        {
            kv.Value.RelaxAndMaintain(clampedDt, settings.MaxAccumulationDepth);
        }

        StepCompanions(clampedDt, settings, cursorActive, cursorX, cursorY, cursorSpeed);

        if (IsPrimaryMonitor && Snowplow is not null)
        {
            Snowplow.Update(clampedDt, Width, Height, FindTaskbarSurface(), snowplowDriveInput, _chunks, _dust, _snowmen, _rng);
        }
    }

    private void UpdateWind(double dt, AppSettings settings)
    {
        double baseWind = settings.WindStrength * 75.0;

        if (settings.DynamicWindGusts)
        {
            _gustTimer -= dt;
            if (_gustTimer <= 0)
            {
                _gustTimer = 3.5 + _rng.NextDouble() * 6.5;
                _gustTarget = (_rng.NextDouble() - 0.5) * 24.0;
            }

            _gustPulse += (_gustTarget - _gustPulse) * Math.Min(1.0, dt * 0.75);
            double harmonic = Math.Sin(_elapsedTime * 0.42) * 8.0 + Math.Sin(_elapsedTime * 1.13) * 4.0;
            CurrentWindPxPerSec = baseWind + _gustPulse + harmonic;
        }
        else
        {
            _gustPulse *= Math.Max(0.0, 1.0 - dt * 2.0);
            CurrentWindPxPerSec = baseWind + _gustPulse;
        }
    }

    private void SyncSurfaces(IReadOnlyList<TrackedSurfaceSnapshot> snapshots, double dt, AppSettings settings)
    {
        _seenIdsBuffer.Clear();
        bool wantWindows = settings.AccumulateOnWindows || (settings.EnableFairyLights && settings.FairyLightsOnWindows);
        bool wantTaskbar = settings.AccumulateOnTaskbar ||
                           (settings.EnableFairyLights && settings.FairyLightsOnTaskbar) ||
                           (Snowplow is { IsVisible: true });
        bool allowAny = wantWindows || wantTaskbar;

        for (int i = 0; i < snapshots.Count; i++)
        {
            var snap = snapshots[i];
            if (snap.IsTaskbar && !wantTaskbar) continue;
            if (!snap.IsTaskbar && !wantWindows) continue;

            _seenIdsBuffer.Add(snap.SurfaceId);
            if (_surfaces.TryGetValue(snap.SurfaceId, out var existing))
            {
                existing.SyncGeometry(snap, dt, settings.MaxAccumulationDepth, settings.ShakeSensitivity, _chunks, _rng);
                bool allowSnowOnThis = snap.IsTaskbar ? settings.AccumulateOnTaskbar : settings.AccumulateOnWindows;
                if (!allowSnowOnThis && existing.TotalSnowMass > 0.0)
                {
                    existing.ShedAll(_chunks, _rng, CurrentWindPxPerSec * 0.2);
                }
            }
            else
            {
                _surfaces[snap.SurfaceId] = new SnowSurface(snap);
            }
        }

        // Remove disappeared/minimized/closed windows and cascade their snow downward!
        _removeIdsBuffer.Clear();
        foreach (var kv in _surfaces)
        {
            if (!_seenIdsBuffer.Contains(kv.Key) || !allowAny)
            {
                kv.Value.ShedAll(_chunks, _rng, CurrentWindPxPerSec * 0.2);
                _removeIdsBuffer.Add(kv.Key);
            }
        }

        for (int i = 0; i < _removeIdsBuffer.Count; i++)
        {
            _surfaces.Remove(_removeIdsBuffer[i]);
        }
    }

    private void EnsureFlakeCapacity(int count, bool scatterFullHeight, double flakeScale)
    {
        if (_flakes.Length < count)
        {
            int oldLen = _flakes.Length;
            Array.Resize(ref _flakes, Math.Max(count, oldLen + 64));
            for (int i = oldLen; i < count; i++)
            {
                _flakes[i] = SpawnFlake(scatterFullHeight, flakeScale);
            }
        }
        else if (count > _activeFlakeCount)
        {
            for (int i = _activeFlakeCount; i < count; i++)
            {
                _flakes[i] = SpawnFlake(scatterFullHeight: false, flakeScale);
            }
        }

        _activeFlakeCount = count;
    }

    private SnowFlake SpawnFlake(bool scatterFullHeight, double flakeScale)
    {
        double layerRoll = _rng.NextDouble();
        byte depthLayer = layerRoll < 0.34 ? (byte)0 : (layerRoll < 0.84 ? (byte)1 : (byte)2);

        double baseRadius = depthLayer switch
        {
            0 => 1.5 + _rng.NextDouble() * 1.4,
            1 => 2.5 + _rng.NextDouble() * 2.4,
            _ => 4.6 + _rng.NextDouble() * 3.0
        };

        double baseVy = depthLayer switch
        {
            0 => 38.0 + _rng.NextDouble() * 20.0,
            1 => 56.0 + _rng.NextDouble() * 30.0,
            _ => 74.0 + _rng.NextDouble() * 34.0
        };

        double alpha = depthLayer switch
        {
            0 => 0.42 + _rng.NextDouble() * 0.25,
            1 => 0.72 + _rng.NextDouble() * 0.26,
            _ => 0.38 + _rng.NextDouble() * 0.32 // dreamy translucent foreground bokeh
        };

        byte spriteVariant = depthLayer switch
        {
            0 => 0,                                  // crisp small orb
            1 => (byte)(_rng.NextDouble() < 0.45 ? (_rng.Next(2) == 0 ? 1 : 2) : 0), // crystal stars + fluffy snow
            _ => 3                                   // soft bokeh orb
        };

        double margin = Math.Clamp(Math.Abs(CurrentWindPxPerSec) * 0.8 + 16.0, 16.0, 90.0);
        double x = -margin + _rng.NextDouble() * (Width + margin * 2);
        double y = scatterFullHeight
            ? _rng.NextDouble() * Height
            : -12.0 - _rng.NextDouble() * 48.0;

        return new SnowFlake
        {
            X = x,
            Y = y,
            Vx = CurrentWindPxPerSec * (depthLayer == 0 ? 0.58 : depthLayer == 1 ? 1.0 : 1.15),
            Vy = baseVy,
            Radius = baseRadius * flakeScale,
            Alpha = alpha,
            DepthLayer = depthLayer,
            SpriteVariant = spriteVariant,
            Rotation = _rng.NextDouble() * Math.PI * 2,
            SpinSpeed = (_rng.NextDouble() - 0.5) * (spriteVariant is 1 or 2 ? 1.8 : 0.4),
            FlutterPhase = _rng.NextDouble() * Math.PI * 2,
            FlutterFreq = 0.7 + _rng.NextDouble() * 1.3,
            FlutterAmp = 4.0 + _rng.NextDouble() * 6.5
        };
    }

    private void StepFlakes(
        double dt,
        AppSettings settings,
        bool cursorActive,
        double cursorX,
        double cursorY,
        double cursorVx,
        double cursorVy,
        double cursorSpeed)
    {
        bool canAccumulate = (settings.AccumulateOnWindows || settings.AccumulateOnTaskbar) && _surfaces.Count > 0;
        double speedMult = settings.FallSpeed;
        double depositMult = settings.AccumulationRate;

        for (int i = 0; i < _activeFlakeCount; i++)
        {
            ref var f = ref _flakes[i];
            double prevY = f.Y;

            double depthWindFactor = f.DepthLayer switch { 0 => 0.58, 1 => 1.0, _ => 1.28 };
            double flutter = Math.Sin(_elapsedTime * f.FlutterFreq + f.FlutterPhase) * f.FlutterAmp;
            double targetVx = CurrentWindPxPerSec * depthWindFactor + flutter;

            // Cursor aerodynamic wake turbulence
            if (settings.MouseAirTurbulence && cursorActive && cursorSpeed > 35.0)
            {
                double dx = f.X - cursorX;
                double dy = f.Y - cursorY;
                double distSq = dx * dx + dy * dy;
                const double wakeRadius = 92.0;
                if (distSq < wakeRadius * wakeRadius && distSq > 4.0)
                {
                    double dist = Math.Sqrt(distSq);
                    double influence = (1.0 - dist / wakeRadius) * Math.Clamp(cursorSpeed / 420.0, 0.2, 1.5);
                    f.Vx = Math.Clamp(f.Vx + (cursorVx * 0.24 + (dx / dist) * 85.0) * influence * dt * 3.8, -190.0, 190.0);
                    f.Y += Math.Clamp(cursorVy * 0.10 * influence * dt, -6.0, 6.0);
                }
            }

            f.Vx += (targetVx - f.Vx) * Math.Min(1.0, dt * 3.6);
            f.X += f.Vx * dt;
            f.Y += f.Vy * speedMult * dt;
            f.Rotation += f.SpinSpeed * dt;

            // Wrap horizontally with margin so wind never leaves empty bands
            if (f.X < -100.0) f.X = Width + 90.0;
            else if (f.X > Width + 100.0) f.X = -90.0;

            // Every snowflake genuinely falls and lands on visible snow-accumulating surfaces!
            // Allow f.Y up to Height + 20 so fast flakes crossing a bottom-of-screen ledge (Height - 2) never tunnel past.
            if (canAccumulate && f.Y > 6.0 && f.Y <= Height + 20.0)
            {
                bool landed = false;
                foreach (var kv in _surfaces)
                {
                    var surf = kv.Value;
                    bool allowSnow = surf.IsTaskbar ? settings.AccumulateOnTaskbar : settings.AccumulateOnWindows;
                    if (!allowSnow || f.X < surf.Left || f.X > surf.Right)
                    {
                        continue;
                    }

                    double surfaceTopY = surf.Top - Math.Min(surf.GetHeightAt(f.X) * 0.72, settings.MaxAccumulationDepth);
                    if (prevY <= surf.Top + 4.0 && f.Y >= surfaceTopY)
                    {
                        double amount = (0.38 + Math.Min(f.Radius, 4.5) * 0.16) * depositMult;
                        if (surf.Deposit(f.X, amount, settings.MaxAccumulationDepth))
                        {
                            landed = true;
                            break;
                        }
                    }
                }

                if (landed)
                {
                    _flakes[i] = SpawnFlake(scatterFullHeight: false, settings.FlakeScale);
                    continue;
                }
            }

            if (f.Y > Height + 24.0)
            {
                _flakes[i] = SpawnFlake(scatterFullHeight: false, settings.FlakeScale);
            }
        }
    }

    private void StepChunks(double dt, AppSettings settings)
    {
        for (int i = _chunks.Count - 1; i >= 0; i--)
        {
            var c = _chunks[i];
            double prevY = c.Y;
            c.Life += dt;
            c.Vy += 460.0 * dt; // Gravity
            c.Vx += (CurrentWindPxPerSec * 0.55 - c.Vx) * Math.Min(1.0, dt * 1.4);
            c.X += c.Vx * dt;
            c.Y += c.Vy * dt;
            c.Rotation += c.SpinSpeed * dt;

            // Re-deposit falling chunk if it hits a lower surface!
            bool landed = false;
            if (c.CanReseed && c.Vy > 25.0)
            {
                foreach (var kv in _surfaces)
                {
                    var surf = kv.Value;
                    bool allowSnow = surf.IsTaskbar ? settings.AccumulateOnTaskbar : settings.AccumulateOnWindows;
                    if (!allowSnow || surf.SurfaceId == c.IgnoreSurfaceId)
                    {
                        continue;
                    }

                    if (c.X >= surf.Left && c.X <= surf.Right && prevY <= surf.Top + 4.0 && c.Y >= surf.Top - 2.0)
                    {
                        if (surf.Deposit(c.X, c.Radius * 0.55, settings.MaxAccumulationDepth))
                        {
                            landed = true;
                            break;
                        }
                    }
                }
            }

            if (landed || c.Life >= c.MaxLife || c.Y > Height + 32.0)
            {
                _chunks.RemoveAt(i);
            }
            else
            {
                double fade = 1.0 - Math.Clamp((c.Life / c.MaxLife - 0.72) / 0.28, 0.0, 1.0);
                c.Alpha = 0.92 * fade;
                _chunks[i] = c;
            }
        }
    }

    private void StepDust(double dt)
    {
        for (int i = _dust.Count - 1; i >= 0; i--)
        {
            var d = _dust[i];
            d.Life += dt;
            if (d.Kind == DustKind.SnowSpray)
            {
                d.Vy += 190.0 * dt;
                d.Vx *= Math.Max(0.0, 1.0 - dt * 1.8);
            }
            else if (d.Kind == DustKind.BreathPuff)
            {
                d.Size += dt * 4.0;
                d.Vx *= Math.Max(0.0, 1.0 - dt * 1.5);
            }

            d.X += d.Vx * dt;
            d.Y += d.Vy * dt;

            if (d.Life >= d.MaxLife)
            {
                _dust.RemoveAt(i);
            }
            else
            {
                d.Alpha = 1.0 - (d.Life / d.MaxLife);
                _dust[i] = d;
            }
        }
    }

    private void StepSnowmen(double dt)
    {
        for (int i = _snowmen.Count - 1; i >= 0; i--)
        {
            var sm = _snowmen[i];
            sm.Age += dt;

            if (!_surfaces.TryGetValue(sm.SurfaceId, out var surf) ||
                double.Hypot(surf.VelocityX, surf.VelocityY) > 360.0)
            {
                BurstSnowman(sm);
                _snowmen.RemoveAt(i);
                continue;
            }

            sm.LocalOffsetX = Math.Clamp(sm.LocalOffsetX, 20, Math.Max(20, surf.Width - 20));
            sm.WorldX = surf.Left + sm.LocalOffsetX;
            sm.BaseY = surf.Top;

            if (sm.Age >= sm.MaxAge)
            {
                _snowmen.RemoveAt(i);
            }
        }
    }

    private void BurstSnowman(MiniSnowman sm)
    {
        for (int k = 0; k < 7 && _chunks.Count < 340; k++)
        {
            _chunks.Add(new SnowChunk
            {
                X = sm.WorldX + (_rng.NextDouble() - 0.5) * 14,
                Y = sm.BaseY - 4 - _rng.NextDouble() * 18,
                Vx = (_rng.NextDouble() - 0.5) * 140,
                Vy = -(50 + _rng.NextDouble() * 90),
                Radius = 2.4 + _rng.NextDouble() * 2.4,
                Alpha = 0.92,
                Life = 0,
                MaxLife = 2.2,
                CanReseed = false,
                IgnoreSurfaceId = sm.SurfaceId
            });
        }
    }

    private void StepCompanions(
        double dt,
        AppSettings settings,
        bool cursorActive,
        double cursorX,
        double cursorY,
        double cursorSpeed)
    {
        if (!IsPrimaryMonitor)
        {
            return;
        }

        if (settings.EnableMochi)
        {
            Mochi ??= new CompanionEntity(CompanionKind.MochiShiba, Width * 0.32, 60.0);
            Mochi.Update(dt, Width, Height, _surfaces, _chunks, _dust, _snowmen, cursorActive, cursorX, cursorY, cursorSpeed, settings.CompanionArea, _rng);
        }

        if (settings.EnablePino)
        {
            Pino ??= new CompanionEntity(CompanionKind.PinoShoveler, Width * 0.68, 90.0);
            Pino.Update(dt, Width, Height, _surfaces, _chunks, _dust, _snowmen, cursorActive, cursorX, cursorY, cursorSpeed, settings.CompanionArea, _rng);
        }

        // Cute shared scene: when Mochi and Pino meet close on the same surface, they wave/greet!
        if (settings.EnableMochi && settings.EnablePino && Mochi is not null && Pino is not null &&
            !Mochi.IsDragged && !Pino.IsDragged &&
            Mochi.CurrentSurfaceId != 0 && Mochi.CurrentSurfaceId == Pino.CurrentSurfaceId &&
            Mochi.GreetingCooldown <= 0 && Pino.GreetingCooldown <= 0 &&
            Math.Abs(Mochi.X - Pino.X) is > 16.0 and < 46.0)
        {
            Mochi.TriggerGreeting(Pino.X >= Mochi.X ? 1 : -1);
            Pino.TriggerGreeting(Mochi.X >= Pino.X ? 1 : -1);
        }
    }
}

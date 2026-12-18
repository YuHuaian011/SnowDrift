namespace SnowDrift.Engine;

public enum SnowplowState
{
    Hidden = 0,
    Entering = 1,
    Driving = 2,
    Exiting = 3
}

/// <summary>
/// Controllable taskbar-only snowplow truck that smoothly drives onto the taskbar from an edge,
/// responds to A/D keyboard steering, throws snow chunks with its blade, and exits smoothly off-screen.
/// </summary>
public sealed class SnowplowEntity
{
    public const double HalfWidth = 34.0;
    public const double BladeOffset = 33.0;
    public const double MaxSpeed = 295.0;
    public const double EnterSpeed = 265.0;
    public const double ExitSpeed = 320.0;
    public const double Accel = 940.0;
    public const double BrakeDecel = 1350.0;
    public const double CoastDecel = 720.0;

    public SnowplowState State { get; private set; } = SnowplowState.Hidden;
    public double X { get; private set; }
    public double Y { get; private set; }
    public double Vx { get; private set; }
    public int Facing { get; private set; } = 1; // +1 right, -1 left
    public double WheelAngle { get; private set; }
    public double AnimTime { get; private set; }
    public double BeaconPhase { get; private set; }
    public double BodyPitchRad { get; private set; }
    public double PlowSnowLoad { get; private set; }
    public double HintTimer { get; private set; }

    public bool IsVisible => State != SnowplowState.Hidden;
    public bool IsAcceptingInput => State is SnowplowState.Entering or SnowplowState.Driving;

    private double _enterTargetX;
    private int _exitDir = 1;
    private double _exhaustTimer;

    public void Toggle(SnowSurface? taskbar, double worldWidth, double worldHeight)
    {
        if (State is SnowplowState.Hidden or SnowplowState.Exiting)
        {
            Summon(taskbar, worldWidth, worldHeight);
        }
        else
        {
            RequestExit(taskbar, worldWidth);
        }
    }

    public void Summon(SnowSurface? taskbar, double worldWidth, double worldHeight)
    {
        double barLeft = taskbar?.Left ?? 0.0;
        double barTop = taskbar?.Top ?? (worldHeight - 40.0);

        if (State == SnowplowState.Hidden)
        {
            Facing = 1;
            X = barLeft - HalfWidth - 26.0;
            Y = barTop;
            Vx = EnterSpeed;
            _enterTargetX = Math.Min(barLeft + 125.0, (taskbar?.Right ?? worldWidth) - HalfWidth - 10.0);
            HintTimer = 0;
            PlowSnowLoad = 0;
            BodyPitchRad = 0;
            State = SnowplowState.Entering;
        }
        else if (State == SnowplowState.Exiting)
        {
            HintTimer = 0;
            State = SnowplowState.Driving;
        }
    }

    public void RequestExit(SnowSurface? taskbar, double worldWidth)
    {
        if (State is SnowplowState.Hidden or SnowplowState.Exiting)
        {
            return;
        }

        double barLeft = taskbar?.Left ?? 0.0;
        double barRight = taskbar?.Right ?? worldWidth;
        double mid = (barLeft + barRight) * 0.5;
        _exitDir = X < mid ? -1 : 1;
        Facing = _exitDir;
        State = SnowplowState.Exiting;
    }

    public void Update(
        double dt,
        double worldWidth,
        double worldHeight,
        SnowSurface? taskbar,
        int driveInput,
        List<SnowChunk> chunks,
        List<SparkleDust> dust,
        List<MiniSnowman> snowmen,
        Random rng)
    {
        if (State == SnowplowState.Hidden)
        {
            return;
        }

        AnimTime += dt;
        BeaconPhase += dt * 7.5;

        double barLeft = taskbar?.Left ?? 0.0;
        double barRight = taskbar?.Right ?? worldWidth;
        double barTop = taskbar?.Top ?? (worldHeight - 40.0);
        if (barRight - barLeft < HalfWidth * 2.4)
        {
            barLeft = 0.0;
            barRight = Math.Max(160.0, worldWidth);
        }

        Y = barTop;
        double minInsideX = barLeft + HalfWidth;
        double maxInsideX = Math.Max(minInsideX + 4.0, barRight - HalfWidth);

        double prevVx = Vx;
        double prevBladeX = X + Facing * BladeOffset;
        int clampedInput = Math.Sign(driveInput);

        switch (State)
        {
            case SnowplowState.Entering:
                Facing = 1;
                Vx = EnterSpeed;
                X += Vx * dt;
                HintTimer += dt;

                if (clampedInput != 0 && X >= minInsideX)
                {
                    State = SnowplowState.Driving;
                    Facing = clampedInput;
                }
                else if (X >= _enterTargetX)
                {
                    X = Math.Clamp(_enterTargetX, minInsideX, maxInsideX);
                    Vx = EnterSpeed * 0.35;
                    State = SnowplowState.Driving;
                }
                break;

            case SnowplowState.Driving:
                HintTimer += dt;
                if (clampedInput != 0)
                {
                    Facing = clampedInput;
                    bool reversing = Vx != 0.0 && Math.Sign(Vx) != clampedInput;
                    double rate = reversing ? BrakeDecel : Accel;
                    Vx = Math.Clamp(Vx + clampedInput * rate * dt, -MaxSpeed, MaxSpeed);
                }
                else
                {
                    double drop = CoastDecel * dt;
                    if (Math.Abs(Vx) <= drop)
                    {
                        Vx = 0.0;
                    }
                    else
                    {
                        Vx -= Math.Sign(Vx) * drop;
                    }
                }

                X += Vx * dt;
                if (X < minInsideX)
                {
                    X = minInsideX;
                    if (Vx < 0) Vx = 0;
                }
                else if (X > maxInsideX)
                {
                    X = maxInsideX;
                    if (Vx > 0) Vx = 0;
                }
                break;

            case SnowplowState.Exiting:
                Facing = _exitDir;
                double targetExitVx = _exitDir * ExitSpeed;
                double diff = targetExitVx - Vx;
                double maxStep = BrakeDecel * dt;
                Vx += Math.Abs(diff) <= maxStep ? diff : Math.Sign(diff) * maxStep;
                X += Vx * dt;

                if ((_exitDir < 0 && X < barLeft - HalfWidth - 32.0) ||
                    (_exitDir > 0 && X > barRight + HalfWidth + 32.0))
                {
                    State = SnowplowState.Hidden;
                    Vx = 0;
                    PlowSnowLoad = 0;
                    BodyPitchRad = 0;
                    return;
                }
                break;
        }

        WheelAngle += (Vx * dt) / 6.5;

        double accel = dt > 0.0005 ? (Vx - prevVx) / dt : 0.0;
        double targetPitch = Math.Clamp(-accel * 0.000045 * Facing, -0.045, 0.045);
        BodyPitchRad += (targetPitch - BodyPitchRad) * Math.Min(1.0, dt * 10.0);

        // Clear snow along the blade path strictly on the taskbar
        if (taskbar is not null && Math.Abs(Vx) > 10.0)
        {
            double curBladeX = X + Facing * BladeOffset;
            double cleared = taskbar.PlowSnow(prevBladeX, curBladeX, Facing, Math.Abs(Vx), chunks, dust, rng);
            if (cleared > 0.0)
            {
                PlowSnowLoad = Math.Min(1.0, PlowSnowLoad + cleared * 0.08 + dt * 2.5);
            }
            else
            {
                PlowSnowLoad = Math.Max(0.0, PlowSnowLoad - dt * 1.4);
            }

            // Pop taskbar mini snowmen in front of the plow blade into flying snow chunks
            for (int i = snowmen.Count - 1; i >= 0; i--)
            {
                var sm = snowmen[i];
                if (sm.SurfaceId == taskbar.SurfaceId && Math.Abs(sm.WorldX - curBladeX) < 26.0)
                {
                    for (int k = 0; k < 7 && chunks.Count < 320; k++)
                    {
                        chunks.Add(new SnowChunk
                        {
                            X = sm.WorldX + (rng.NextDouble() - 0.5) * 14,
                            Y = sm.BaseY - 4 - rng.NextDouble() * 18,
                            Vx = Facing * (90 + rng.NextDouble() * 110),
                            Vy = -(70 + rng.NextDouble() * 90),
                            Radius = 2.4 + rng.NextDouble() * 2.4,
                            Alpha = 0.92,
                            Life = 0,
                            MaxLife = 2.2,
                            CanReseed = false,
                            IgnoreSurfaceId = sm.SurfaceId
                        });
                    }
                    snowmen.RemoveAt(i);
                }
            }
        }
        else
        {
            PlowSnowLoad = Math.Max(0.0, PlowSnowLoad - dt * 1.2);
        }

        // Cute diesel exhaust puffs while running
        _exhaustTimer += dt;
        double exhaustInterval = Math.Abs(Vx) > 40.0 ? 0.22 : 0.45;
        if (_exhaustTimer >= exhaustInterval && dust.Count < 240)
        {
            _exhaustTimer = 0;
            dust.Add(new SparkleDust
            {
                X = X - Facing * 18.0,
                Y = Y - 31.0,
                Vx = -Facing * (12.0 + rng.NextDouble() * 14.0),
                Vy = -(18.0 + rng.NextDouble() * 14.0),
                Size = 2.4 + rng.NextDouble() * 1.2,
                Alpha = 0.55,
                Life = 0,
                MaxLife = 0.65,
                Kind = DustKind.BreathPuff
            });
        }
    }
}

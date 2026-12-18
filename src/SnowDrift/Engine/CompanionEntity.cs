using SnowDrift.Models;

namespace SnowDrift.Engine;

public enum CompanionKind
{
    MochiShiba = 0,
    PinoShoveler = 1
}

public enum CompanionState
{
    Idle = 0,
    Walking = 1,
    HoppingToFlake = 2,
    PlayingInSnow = 3,
    ShakingOff = 4,
    Napping = 5,
    Shoveling = 6,
    BuildingSnowman = 7,
    WarmingHands = 8,
    ClimbingUp = 9,
    Rappelling = 10,
    Parachuting = 11,
    GreetingFriend = 12,
    Dragged = 13,
    ApproachingClimbEdge = 14
}

/// <summary>
/// Autonomous animated winter desktop companion (Mochi the Shiba puppy or Pino the mini snow-clearer/climber).
/// </summary>
public sealed class CompanionEntity
{
    public CompanionKind Kind { get; }
    public CompanionState State { get; private set; } = CompanionState.Parachuting;

    public double X { get; private set; }
    public double Y { get; private set; }
    public double Vx { get; private set; }
    public double Vy { get; private set; }
    public int Facing { get; private set; } = 1; // +1 right, -1 left

    public long CurrentSurfaceId { get; private set; }
    public double LocalOffsetX { get; private set; }
    public double TargetX { get; private set; }

    // Climbing / rappelling anchor metadata for Pino
    public double RopeAnchorX { get; private set; }
    public double RopeAnchorY { get; private set; }
    public long TargetSurfaceId { get; private set; }
    public double TargetLocalX { get; private set; }
    public int ClimbSide { get; private set; } = -1; // -1 left window edge, +1 right window edge

    // Animation timers
    public double StateTimer { get; private set; }
    public double StateDuration { get; private set; } = 2.0;
    public double AnimTime { get; private set; }
    public double HopOffsetY { get; private set; }
    public double TailWagSpeed { get; private set; } = 1.0;
    public double BlinkTimer { get; private set; } = 2.8;
    public bool IsBlinking { get; private set; }
    public double GreetingCooldown { get; private set; }
    public double DragTiltRad { get; private set; }
    public bool IsDragged => State == CompanionState.Dragged;

    private double _actionPulseTimer;
    private double _emoteTimer;
    private MiniSnowman? _activeSnowman;
    private double _dragGrabOffsetX;
    private double _dragGrabOffsetY;
    private double _dragTargetX;
    private double _dragTargetY;

    public CompanionEntity(CompanionKind kind, double startX, double startY)
    {
        Kind = kind;
        X = startX;
        Y = startY;
        Facing = kind == CompanionKind.MochiShiba ? 1 : -1;
        State = CompanionState.Parachuting;
    }

    public void RecallToTaskbar(double worldWidth)
    {
        CurrentSurfaceId = 0;
        TargetSurfaceId = 0;
        _activeSnowman = null;
        State = CompanionState.Parachuting;
        X = Math.Clamp(X, 60.0, Math.Max(80.0, worldWidth - 60.0));
        Y = Math.Min(Y, 120.0);
        Vx = 0;
        Vy = 28;
        HopOffsetY = 0;
    }

    public void TriggerGreeting(int faceDirection)
    {
        if (State is CompanionState.Parachuting or CompanionState.ClimbingUp or CompanionState.Rappelling or CompanionState.Dragged or CompanionState.ApproachingClimbEdge)
        {
            return;
        }

        Facing = faceDirection;
        State = CompanionState.GreetingFriend;
        StateTimer = 0;
        StateDuration = 2.4;
        GreetingCooldown = 26.0;
        TailWagSpeed = 2.8;
        _activeSnowman = null;
    }

    public void BeginDrag(double cursorDipX, double cursorDipY)
    {
        CurrentSurfaceId = 0;
        TargetSurfaceId = 0;
        _activeSnowman = null;
        _dragGrabOffsetX = Math.Clamp(X - cursorDipX, -22.0, 22.0);
        _dragGrabOffsetY = Math.Clamp(Y - cursorDipY, 18.0, 56.0);
        _dragTargetX = X;
        _dragTargetY = Y;
        State = CompanionState.Dragged;
        StateTimer = 0;
        _actionPulseTimer = 0;
        HopOffsetY = 0;
        Vx = 0;
        Vy = 0;
        DragTiltRad = 0;
    }

    public void UpdateDragTarget(double cursorDipX, double cursorDipY, double worldWidth, double worldHeight)
    {
        if (State != CompanionState.Dragged)
        {
            return;
        }

        _dragTargetX = Math.Clamp(cursorDipX + _dragGrabOffsetX, 24.0, Math.Max(30.0, worldWidth - 24.0));
        _dragTargetY = Math.Clamp(cursorDipY + _dragGrabOffsetY, 44.0, Math.Max(60.0, worldHeight - 2.0));
    }

    public void EndDrag(IReadOnlyDictionary<long, SnowSurface> surfaces, CompanionAreaMode areaMode, Random rng)
    {
        if (State != CompanionState.Dragged)
        {
            return;
        }

        SnowSurface? landing = null;
        double bestDist = double.MaxValue;
        if (Math.Abs(Vy) < 180.0)
        {
            foreach (var kv in surfaces)
            {
                var s = kv.Value;
                if (areaMode == CompanionAreaMode.TaskbarOnly && !s.IsTaskbar)
                {
                    continue;
                }

                if (s.Width < 70.0 || X < s.Left + 20.0 || X > s.Right - 20.0)
                {
                    continue;
                }

                double dist = Math.Abs(Y - s.Top);
                if (dist <= 20.0 && dist < bestDist && s.CanLandAt(X, out _))
                {
                    bestDist = dist;
                    landing = s;
                }
            }
        }

        if (landing is not null)
        {
            CurrentSurfaceId = landing.SurfaceId;
            LocalOffsetX = Math.Clamp(X - landing.Left, 22.0, Math.Max(22.0, landing.Width - 22.0));
            X = landing.Left + LocalOffsetX;
            Y = landing.Top;
            Vx = 0;
            Vy = 0;
            HopOffsetY = 0;
            DragTiltRad = 0;
            State = CompanionState.GreetingFriend;
            StateTimer = 0;
            StateDuration = 0.85;
            return;
        }

        double launchVx = Math.Clamp(Vx * 0.35, -200.0, 200.0);
        double launchVy = Math.Clamp(Vy * 0.25, -110.0, 80.0);
        DragTiltRad = 0;
        EnterParachute(launchVx, launchVy);
    }

    public void Update(
        double dt,
        double worldWidth,
        double worldHeight,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        List<SnowChunk> chunks,
        List<SparkleDust> dust,
        List<MiniSnowman> snowmen,
        bool cursorOnMonitor,
        double cursorX,
        double cursorY,
        double cursorSpeed,
        CompanionAreaMode areaMode,
        Random rng)
    {
        AnimTime += dt;
        StateTimer += dt;
        if (GreetingCooldown > 0) GreetingCooldown -= dt;

        // Natural blinking
        BlinkTimer -= dt;
        if (BlinkTimer <= 0)
        {
            IsBlinking = !IsBlinking;
            BlinkTimer = IsBlinking ? 0.13 : 2.2 + rng.NextDouble() * 3.8;
        }

        // Smoothly decay tail wag boost
        TailWagSpeed += (1.0 - TailWagSpeed) * Math.Min(1.0, dt * 3.0);

        // Handle dragged & airborne / rope states first
        if (State == CompanionState.Dragged)
        {
            double safeDt = Math.Max(0.004, dt);
            double follow = Math.Min(1.0, dt * 28.0);
            double nextX = X + (_dragTargetX - X) * follow;
            double nextY = Y + (_dragTargetY - Y) * follow;

            double instVx = (nextX - X) / safeDt;
            double instVy = (nextY - Y) / safeDt;
            Vx = Vx * 0.55 + instVx * 0.45;
            Vy = Vy * 0.55 + instVy * 0.45;

            X = nextX;
            Y = nextY;
            HopOffsetY = 0;

            if (Math.Abs(Vx) > 95.0)
            {
                Facing = Vx > 0 ? 1 : -1;
            }

            double targetTilt = Math.Clamp(-Vx * 0.0011 * Facing, -0.42, 0.42) + Math.Sin(AnimTime * 9.0) * 0.06;
            DragTiltRad += (targetTilt - DragTiltRad) * Math.Min(1.0, dt * 12.0);

            _actionPulseTimer += dt;
            if (_actionPulseTimer >= 0.16 && double.Hypot(Vx, Vy) > 40.0 && dust.Count < 240)
            {
                _actionPulseTimer = 0;
                dust.Add(new SparkleDust
                {
                    X = X + (rng.NextDouble() - 0.5) * 18.0,
                    Y = Y - 20.0 - rng.NextDouble() * 24.0,
                    Vx = -Vx * 0.08 + (rng.NextDouble() - 0.5) * 24.0,
                    Vy = 12.0 + rng.NextDouble() * 20.0,
                    Size = 3.8 + rng.NextDouble() * 2.0,
                    Alpha = 0.92,
                    Life = 0,
                    MaxLife = 0.55,
                    Kind = DustKind.SparkleStar
                });
            }

            return;
        }

        if (State == CompanionState.Parachuting)
        {
            UpdateParachuting(dt, worldWidth, worldHeight, surfaces, areaMode, rng);
            return;
        }

        if (State == CompanionState.ClimbingUp)
        {
            UpdateClimbing(dt, worldWidth, surfaces, dust, rng);
            return;
        }

        if (State == CompanionState.Rappelling)
        {
            UpdateRappelling(dt, worldHeight, surfaces, areaMode, rng);
            return;
        }

        // Verify current surface still exists and is eligible
        if (!surfaces.TryGetValue(CurrentSurfaceId, out var surface) ||
            (areaMode == CompanionAreaMode.TaskbarOnly && !surface.IsTaskbar) ||
            surface.Width < 70.0)
        {
            EnterParachute(0, 18);
            return;
        }

        // If user shakes or drags the window violently, jump with cute parachute!
        if (!surface.IsTaskbar && double.Hypot(surface.VelocityX, surface.VelocityY) > 460.0)
        {
            EnterParachute(Math.Clamp(surface.VelocityX * 0.15, -70, 70), -30);
            return;
        }

        // Stick to surface coordinates smoothly
        LocalOffsetX = Math.Clamp(LocalOffsetX, 22.0, Math.Max(22.0, surface.Width - 22.0));
        X = surface.Left + LocalOffsetX;
        double snowH = surface.GetHeightAt(X);
        Y = surface.Top - Math.Min(snowH * 0.45, 7.0);

        // If standing on a span that became occluded by another window, parachute off cleanly
        if (!surface.CanLandAt(X, out _))
        {
            EnterParachute(0, 12);
            return;
        }

        // React playfully to nearby cursor
        if (cursorOnMonitor)
        {
            double distToCursor = double.Hypot(cursorX - X, cursorY - (Y - 16));
            if (distToCursor < 78.0)
            {
                TailWagSpeed = 2.6;
                if (State == CompanionState.Napping && distToCursor < 38.0 && cursorSpeed > 180.0)
                {
                    // Gently wake up if mouse pets/swipes over Mochi!
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 1.2;
                    SpawnEmote(dust, DustKind.HeartEmote, X, Y - 30);
                }
                else if (distToCursor < 32.0 && cursorSpeed > 320.0 && _emoteTimer <= 0)
                {
                    _emoteTimer = 3.0;
                    SpawnEmote(dust, DustKind.HeartEmote, X, Y - 30);
                    if (Kind == CompanionKind.MochiShiba && State == CompanionState.Idle)
                    {
                        State = CompanionState.HoppingToFlake;
                        StateTimer = 0;
                        StateDuration = 0.65;
                    }
                }
            }
        }

        if (_emoteTimer > 0) _emoteTimer -= dt;

        // Dispatch surface behaviors by state
        switch (State)
        {
            case CompanionState.Idle:
                HopOffsetY = 0;
                if (cursorOnMonitor && double.Hypot(cursorX - X, cursorY - Y) < 130)
                {
                    Facing = cursorX >= X ? 1 : -1;
                }

                if (StateTimer >= StateDuration)
                {
                    ChooseNextSurfaceAction(surface, surfaces, snowmen, areaMode, worldWidth, rng);
                }
                break;

            case CompanionState.Walking:
                UpdateWalking(dt, surface, surfaces, chunks, dust, snowmen, areaMode, rng);
                break;

            case CompanionState.ApproachingClimbEdge:
                UpdateApproachingClimbEdge(dt, surface, surfaces, worldWidth);
                break;

            case CompanionState.HoppingToFlake:
                double hopT = Math.Clamp(StateTimer / Math.Max(0.1, StateDuration), 0.0, 1.0);
                HopOffsetY = -Math.Sin(hopT * Math.PI) * 18.0;
                LocalOffsetX += Facing * 18.0 * dt;
                if (StateTimer >= StateDuration)
                {
                    HopOffsetY = 0;
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 0.9 + rng.NextDouble() * 1.3;
                }
                break;

            case CompanionState.PlayingInSnow:
                HopOffsetY = -Math.Abs(Math.Sin(StateTimer * 10.0)) * 5.0;
                _actionPulseTimer += dt;
                if (_actionPulseTimer >= 0.28)
                {
                    _actionPulseTimer = 0;
                    surface.ScoopSnow(X + Facing * 8, -Facing, 16, 2.2, chunks, dust, rng);
                }

                if (StateTimer >= StateDuration || surface.GetHeightAt(X) < 1.5)
                {
                    HopOffsetY = 0;
                    State = CompanionState.ShakingOff;
                    StateTimer = 0;
                    StateDuration = 0.95;
                }
                break;

            case CompanionState.ShakingOff:
                HopOffsetY = 0;
                _actionPulseTimer += dt;
                if (_actionPulseTimer >= 0.18 && dust.Count < 240)
                {
                    _actionPulseTimer = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        double angle = rng.NextDouble() * Math.PI * 2;
                        dust.Add(new SparkleDust
                        {
                            X = X + (rng.NextDouble() - 0.5) * 16,
                            Y = Y - 12 + (rng.NextDouble() - 0.5) * 8,
                            Vx = Math.Cos(angle) * (40 + rng.NextDouble() * 50),
                            Vy = -20 - rng.NextDouble() * 55,
                            Size = 1.6 + rng.NextDouble() * 1.8,
                            Alpha = 0.9,
                            Life = 0,
                            MaxLife = 0.45 + rng.NextDouble() * 0.35,
                            Kind = DustKind.SnowSpray
                        });
                    }
                }

                if (StateTimer >= StateDuration)
                {
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 1.1 + rng.NextDouble() * 1.8;
                }
                break;

            case CompanionState.Napping:
                HopOffsetY = 0;
                _actionPulseTimer += dt;
                if (_actionPulseTimer >= 1.35 && dust.Count < 240)
                {
                    _actionPulseTimer = 0;
                    SpawnEmote(dust, DustKind.SleepZ, X + Facing * 8, Y - 20);
                }

                if (StateTimer >= StateDuration)
                {
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 1.4;
                }
                break;

            case CompanionState.Shoveling:
                HopOffsetY = 0;
                _actionPulseTimer += dt;
                if (_actionPulseTimer >= 0.42)
                {
                    _actionPulseTimer = 0;
                    double snowAhead = surface.GetHeightAt(X + Facing * 12);
                    if (snowAhead > 1.2)
                    {
                        surface.ScoopSnow(X + Facing * 12, Facing, 20, 4.4, chunks, dust, rng);
                        if (dust.Count < 240 && rng.NextDouble() < 0.7)
                        {
                            dust.Add(new SparkleDust
                            {
                                X = X + Facing * 16 + (rng.NextDouble() - 0.5) * 10,
                                Y = Y - 18 - rng.NextDouble() * 14,
                                Vx = Facing * (24 + rng.NextDouble() * 35),
                                Vy = -(32 + rng.NextDouble() * 32),
                                Size = 4.2 + rng.NextDouble() * 2.2,
                                Alpha = 0.95,
                                Life = 0,
                                MaxLife = 0.65,
                                Kind = DustKind.SparkleStar
                            });
                        }

                        LocalOffsetX += Facing * 4.5;
                    }
                    else
                    {
                        // Finished clearing this patch!
                        State = CompanionState.WarmingHands;
                        StateTimer = 0;
                        StateDuration = 1.8;
                    }
                }

                if (StateTimer >= StateDuration)
                {
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 1.0 + rng.NextDouble() * 1.2;
                }
                break;

            case CompanionState.BuildingSnowman:
                HopOffsetY = 0;
                if (_activeSnowman is null)
                {
                    _activeSnowman = new MiniSnowman
                    {
                        SurfaceId = surface.SurfaceId,
                        LocalOffsetX = Math.Clamp(LocalOffsetX + Facing * 20, 26, Math.Max(26, surface.Width - 26)),
                        WorldX = X + Facing * 20,
                        BaseY = surface.Top,
                        Scale = 0.85 + rng.NextDouble() * 0.3,
                        BuildProgress = 0.08,
                        FacingRight = Facing > 0
                    };
                    snowmen.Add(_activeSnowman);
                }

                _activeSnowman.BuildProgress = Math.Clamp(StateTimer / Math.Max(0.5, StateDuration), 0.08, 1.0);
                _actionPulseTimer += dt;
                if (_actionPulseTimer >= 0.4 && dust.Count < 240)
                {
                    _actionPulseTimer = 0;
                    dust.Add(new SparkleDust
                    {
                        X = _activeSnowman.WorldX + (rng.NextDouble() - 0.5) * 10,
                        Y = _activeSnowman.BaseY - 10 - rng.NextDouble() * 14,
                        Vx = (rng.NextDouble() - 0.5) * 35,
                        Vy = -20 - rng.NextDouble() * 35,
                        Size = 1.8,
                        Alpha = 0.85,
                        Life = 0,
                        MaxLife = 0.45,
                        Kind = DustKind.SparkleStar
                    });
                }

                if (StateTimer >= StateDuration)
                {
                    _activeSnowman.BuildProgress = 1.0;
                    _activeSnowman = null;
                    SpawnEmote(dust, DustKind.SparkleStar, X + Facing * 18, Y - 28);
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 1.5;
                }
                break;

            case CompanionState.WarmingHands:
                HopOffsetY = 0;
                _actionPulseTimer += dt;
                if (_actionPulseTimer >= 0.85 && dust.Count < 240)
                {
                    _actionPulseTimer = 0;
                    dust.Add(new SparkleDust
                    {
                        X = X + Facing * 7,
                        Y = Y - 22,
                        Vx = Facing * 14 + (rng.NextDouble() - 0.5) * 8,
                        Vy = -14 - rng.NextDouble() * 10,
                        Size = 3.2,
                        Alpha = 0.65,
                        Life = 0,
                        MaxLife = 0.9,
                        Kind = DustKind.BreathPuff
                    });
                }

                if (StateTimer >= StateDuration)
                {
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 1.0 + rng.NextDouble() * 1.4;
                }
                break;

            case CompanionState.GreetingFriend:
                HopOffsetY = -Math.Abs(Math.Sin(StateTimer * 7.5)) * 4.0;
                _actionPulseTimer += dt;
                if (_actionPulseTimer >= 0.75 && dust.Count < 240)
                {
                    _actionPulseTimer = 0;
                    SpawnEmote(dust, DustKind.HeartEmote, X + Facing * 10, Y - 30);
                }

                if (StateTimer >= StateDuration)
                {
                    HopOffsetY = 0;
                    State = CompanionState.Idle;
                    StateTimer = 0;
                    StateDuration = 1.0;
                }
                break;
        }

        // Refresh final coordinates only when still standing on the surface
        if (State is not (CompanionState.ClimbingUp or CompanionState.Parachuting or CompanionState.Rappelling or CompanionState.Dragged))
        {
            LocalOffsetX = Math.Clamp(LocalOffsetX, 20.0, Math.Max(20.0, surface.Width - 20.0));
            X = surface.Left + LocalOffsetX;
            Y = surface.Top - Math.Min(surface.GetHeightAt(X) * 0.45, 7.0);
        }
    }

    private void UpdateWalking(
        double dt,
        SnowSurface surface,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        List<SnowChunk> chunks,
        List<SparkleDust> dust,
        List<MiniSnowman> snowmen,
        CompanionAreaMode areaMode,
        Random rng)
    {
        double walkSpeed = Kind == CompanionKind.MochiShiba ? 58.0 : 44.0;
        double delta = TargetX - X;
        if (Math.Abs(delta) < 6.0 || StateTimer > StateDuration)
        {
            HopOffsetY = 0;
            // Arrived! Decide whether to shovel/play immediately if standing in deep snow.
            double depthHere = surface.GetHeightAt(X);
            if (Kind == CompanionKind.PinoShoveler && depthHere > 3.5)
            {
                State = CompanionState.Shoveling;
                StateTimer = 0;
                StateDuration = 2.6 + rng.NextDouble() * 2.4;
                _actionPulseTimer = 0.25;
                return;
            }

            if (Kind == CompanionKind.MochiShiba && depthHere > 5.0 && rng.NextDouble() < 0.65)
            {
                State = CompanionState.PlayingInSnow;
                StateTimer = 0;
                StateDuration = 1.8 + rng.NextDouble() * 1.4;
                _actionPulseTimer = 0.1;
                return;
            }

            State = CompanionState.Idle;
            StateTimer = 0;
            StateDuration = 1.0 + rng.NextDouble() * 2.0;
            return;
        }

        Facing = delta >= 0 ? 1 : -1;
        double step = Facing * walkSpeed * dt;
        double nextWorldX = X + step;

        // Avoid stepping into an occluded zone or off the edge
        if (nextWorldX < surface.Left + 20 || nextWorldX > surface.Right - 20 || !surface.CanLandAt(nextWorldX, out _))
        {
            State = CompanionState.Idle;
            StateTimer = 0;
            StateDuration = 0.8;
            return;
        }

        LocalOffsetX += step;
        HopOffsetY = Kind == CompanionKind.MochiShiba
            ? -Math.Abs(Math.Sin(AnimTime * 11.0)) * 3.5
            : -Math.Abs(Math.Sin(AnimTime * 8.5)) * 1.8;

        // Subtle snow footprints / kick-up when trotting through snow
        if (surface.GetHeightAt(nextWorldX) > 3.0 && rng.NextDouble() < dt * 5.0 && dust.Count < 240)
        {
            dust.Add(new SparkleDust
            {
                X = nextWorldX - Facing * 6,
                Y = surface.Top - 2,
                Vx = -Facing * (16 + rng.NextDouble() * 22),
                Vy = -(14 + rng.NextDouble() * 22),
                Size = 1.4,
                Alpha = 0.75,
                Life = 0,
                MaxLife = 0.35,
                Kind = DustKind.SnowSpray
            });
        }
    }

    private void ChooseNextSurfaceAction(
        SnowSurface surface,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        List<MiniSnowman> snowmen,
        CompanionAreaMode areaMode,
        double worldWidth,
        Random rng)
    {
        _actionPulseTimer = 0;
        double roll = rng.NextDouble();

        if (Kind == CompanionKind.PinoShoveler)
        {
            // Priority 1: Seek deepest snowdrift on current surface to shovel!
            if (surface.TryFindDeepestVisiblePoint(3.8, out double deepX, out _))
            {
                if (Math.Abs(deepX - X) < 18.0)
                {
                    State = CompanionState.Shoveling;
                    StateTimer = 0;
                    StateDuration = 2.8 + rng.NextDouble() * 2.6;
                    return;
                }

                if (roll < 0.58)
                {
                    StartWalkingTo(surface, deepX);
                    return;
                }
            }

            // Priority 2: Walk to a window side edge & climb straight up, or rappel/jump down from window top!
            if (areaMode == CompanionAreaMode.WindowsAndTaskbar && roll < 0.78)
            {
                if (TryStartClimbToSnowyWindow(surface, surfaces, worldWidth, rng))
                {
                    return;
                }

                if (!surface.IsTaskbar && rng.NextDouble() < 0.45)
                {
                    StartRappel(surface);
                    return;
                }
            }

            // Priority 3: Build a cute mini snowman if snow is available & fewer than 3 snowmen exist!
            if (snowmen.Count < 3 && surface.GetHeightAt(X) >= 2.2 && roll < 0.88)
            {
                State = CompanionState.BuildingSnowman;
                StateTimer = 0;
                StateDuration = 3.2;
                _activeSnowman = null;
                return;
            }

            // Priority 4: Warm hands or stroll
            if (roll < 0.94)
            {
                State = CompanionState.WarmingHands;
                StateTimer = 0;
                StateDuration = 2.4;
                return;
            }

            StartRandomWalk(surface, rng);
        }
        else // Mochi the Shiba puppy
        {
            // Occasional cozy nap
            if (roll < 0.14)
            {
                State = CompanionState.Napping;
                StateTimer = 0;
                StateDuration = 5.5 + rng.NextDouble() * 6.5;
                return;
            }

            // Cute hop to catch a falling snowflake!
            if (roll < 0.28)
            {
                State = CompanionState.HoppingToFlake;
                StateTimer = 0;
                StateDuration = 0.65;
                Facing = rng.Next(2) == 0 ? 1 : -1;
                return;
            }

            // Dig/pounce in deep snow
            if (surface.GetHeightAt(X) > 4.5 && roll < 0.44)
            {
                State = CompanionState.PlayingInSnow;
                StateTimer = 0;
                StateDuration = 1.8 + rng.NextDouble() * 1.4;
                return;
            }

            // Jump/parachute down from anywhere along a window top!
            if (areaMode == CompanionAreaMode.WindowsAndTaskbar && !surface.IsTaskbar && roll < 0.58)
            {
                EnterParachute((rng.NextDouble() - 0.5) * 60, -35);
                return;
            }

            // Climb strictly along a window's side edge to explore higher windows!
            if (areaMode == CompanionAreaMode.WindowsAndTaskbar && roll < 0.74)
            {
                if (TryStartClimbToSnowyWindow(surface, surfaces, worldWidth, rng))
                {
                    return;
                }
            }

            StartRandomWalk(surface, rng);
        }
    }

    private void StartWalkingTo(SnowSurface surface, double targetWorldX)
    {
        TargetX = Math.Clamp(targetWorldX, surface.Left + 24, Math.Max(surface.Left + 24, surface.Right - 24));
        Facing = TargetX >= X ? 1 : -1;
        State = CompanionState.Walking;
        StateTimer = 0;
        StateDuration = Math.Clamp(Math.Abs(TargetX - X) / 30.0 + 1.5, 1.5, 10.0);
    }

    private void StartRandomWalk(SnowSurface surface, Random rng)
    {
        if (surface.VisibleSpans.Count == 0)
        {
            State = CompanionState.Idle;
            StateTimer = 0;
            StateDuration = 1.2;
            return;
        }

        // Pick a random point within the span we are currently on (or any visible span)
        var span = surface.VisibleSpans[rng.Next(surface.VisibleSpans.Count)];
        double minX = Math.Max(surface.Left + 24, span.Start + 20);
        double maxX = Math.Min(surface.Right - 24, span.End - 20);
        if (maxX <= minX)
        {
            State = CompanionState.Idle;
            StateTimer = 0;
            StateDuration = 1.2;
            return;
        }

        double target = minX + rng.NextDouble() * (maxX - minX);
        StartWalkingTo(surface, target);
    }

    public bool TryBeginEdgeClimb(
        SnowSurface current,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        double worldWidth,
        Random rng) => TryStartClimbToSnowyWindow(current, surfaces, worldWidth, rng);

    private static double ComputeClimbBorderX(SnowSurface target, int climbSide, double worldWidth) =>
        climbSide < 0
            ? Math.Max(14.0, target.Left - 2.0)
            : Math.Min(Math.Max(20.0, worldWidth - 14.0), target.Right + 2.0);

    private static bool CanWalkBetween(SnowSurface surface, double fromX, double toX)
    {
        double minX = Math.Min(fromX, toX);
        double maxX = Math.Max(fromX, toX);
        if (minX < surface.Left + 10.0 || maxX > surface.Right - 10.0)
        {
            return false;
        }

        double dist = maxX - minX;
        int samples = Math.Max(2, (int)Math.Ceiling(dist / 8.0));
        for (int i = 0; i <= samples; i++)
        {
            double px = minX + dist * ((double)i / samples);
            if (!surface.CanLandAt(px, out _))
            {
                return false;
            }
        }

        return true;
    }

    private bool TryStartClimbToSnowyWindow(
        SnowSurface current,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        double worldWidth,
        Random rng)
    {
        SnowSurface? best = null;
        int bestSide = -1;
        double bestEdgeX = 0;
        double bestScore = double.NegativeInfinity;

        foreach (var kv in surfaces)
        {
            var s = kv.Value;
            if (s.SurfaceId == current.SurfaceId || s.IsTaskbar || s.Width < 130)
            {
                continue;
            }

            if (s.Top >= current.Top - 40 || s.VisibleSpans.Count == 0)
            {
                continue;
            }

            int chosenSide = 0;
            double chosenEdgeX = 0;
            double bestSideDist = double.MaxValue;

            for (int side = -1; side <= 1; side += 2)
            {
                double edgeX = ComputeClimbBorderX(s, side, worldWidth);
                if (edgeX < current.Left + 14.0 || edgeX > current.Right - 14.0)
                {
                    continue;
                }

                double cornerCheckX = side < 0
                    ? Math.Min(s.Left + 22.0, s.Right - 20.0)
                    : Math.Max(s.Right - 22.0, s.Left + 20.0);

                if (!s.CanLandAt(cornerCheckX, out _))
                {
                    continue;
                }

                if (!CanWalkBetween(current, X, edgeX))
                {
                    continue;
                }

                double d = Math.Abs(X - edgeX);
                if (d < bestSideDist)
                {
                    bestSideDist = d;
                    chosenSide = side;
                    chosenEdgeX = edgeX;
                }
            }

            if (chosenSide == 0)
            {
                continue;
            }

            double score = s.TotalSnowMass * 0.4 + 30.0 + rng.NextDouble() * 25.0 - bestSideDist * 0.03;
            if (score > bestScore)
            {
                bestScore = score;
                best = s;
                bestSide = chosenSide;
                bestEdgeX = chosenEdgeX;
            }
        }

        if (best is null)
        {
            return false;
        }

        TargetSurfaceId = best.SurfaceId;
        ClimbSide = bestSide;
        TargetX = bestEdgeX;

        if (Math.Abs(X - bestEdgeX) <= 6.0)
        {
            X = bestEdgeX;
            LocalOffsetX = X - current.Left;
            BeginVerticalBorderClimb(best, worldWidth);
            return true;
        }

        Facing = bestEdgeX >= X ? 1 : -1;
        State = CompanionState.ApproachingClimbEdge;
        StateTimer = 0;
        StateDuration = Math.Clamp(Math.Abs(bestEdgeX - X) / 85.0 + 1.5, 1.5, 10.0);
        return true;
    }

    private void BeginVerticalBorderClimb(SnowSurface target, double worldWidth)
    {
        double borderX = ComputeClimbBorderX(target, ClimbSide, worldWidth);
        double landX = ClimbSide < 0
            ? Math.Min(target.Left + 24.0, target.Right - 22.0)
            : Math.Max(target.Right - 24.0, target.Left + 22.0);

        X = borderX;
        CurrentSurfaceId = 0;
        TargetSurfaceId = target.SurfaceId;
        TargetLocalX = landX - target.Left;
        RopeAnchorX = ClimbSide < 0 ? Math.Max(8.0, target.Left + 3.0) : Math.Min(worldWidth - 8.0, target.Right - 3.0);
        RopeAnchorY = target.Top;
        Facing = ClimbSide < 0 ? 1 : -1;
        State = CompanionState.ClimbingUp;
        StateTimer = 0;
        StateDuration = Math.Max(4.0, Math.Abs(Y - target.Top) / 140.0 + 2.0);
        HopOffsetY = 0;
    }

    private void UpdateApproachingClimbEdge(
        double dt,
        SnowSurface current,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        double worldWidth)
    {
        if (!surfaces.TryGetValue(TargetSurfaceId, out var target) || target.Top >= current.Top - 32.0)
        {
            HopOffsetY = 0;
            State = CompanionState.Idle;
            StateTimer = 0;
            StateDuration = 0.8;
            return;
        }

        double edgeX = ComputeClimbBorderX(target, ClimbSide, worldWidth);
        TargetX = edgeX;
        double delta = edgeX - X;

        if (Math.Abs(delta) <= 6.0)
        {
            X = edgeX;
            LocalOffsetX = X - current.Left;
            HopOffsetY = 0;
            BeginVerticalBorderClimb(target, worldWidth);
            return;
        }

        double approachSpeed = Kind == CompanionKind.MochiShiba ? 125.0 : 115.0;
        Facing = delta >= 0 ? 1 : -1;
        double step = Math.Abs(delta) <= approachSpeed * dt ? delta : Facing * approachSpeed * dt;
        double nextX = X + step;

        if (edgeX < current.Left + 12.0 || edgeX > current.Right - 12.0 ||
            !current.CanLandAt(nextX, out _) || StateTimer > StateDuration)
        {
            HopOffsetY = 0;
            State = CompanionState.Idle;
            StateTimer = 0;
            StateDuration = 0.8;
            return;
        }

        LocalOffsetX += step;
        X = current.Left + LocalOffsetX;
        HopOffsetY = Kind == CompanionKind.MochiShiba
            ? -Math.Abs(Math.Sin(AnimTime * 15.0)) * 3.5
            : -Math.Abs(Math.Sin(AnimTime * 13.0)) * 1.8;
    }

    private void StartRappel(SnowSurface surface)
    {
        RopeAnchorX = X;
        RopeAnchorY = surface.Top;
        CurrentSurfaceId = 0;
        State = CompanionState.Rappelling;
        StateTimer = 0;
        StateDuration = 8.0;
        Vy = 55.0;
        HopOffsetY = 0;
    }

    private void UpdateClimbing(
        double dt,
        double worldWidth,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        List<SparkleDust> dust,
        Random rng)
    {
        if (!surfaces.TryGetValue(TargetSurfaceId, out var target))
        {
            EnterParachute(0, 15);
            return;
        }

        // Stay strictly pinned to the window's outer left/right border while ascending rapidly
        double borderX = ComputeClimbBorderX(target, ClimbSide, worldWidth);
        X = borderX;
        RopeAnchorX = ClimbSide < 0 ? Math.Max(8.0, target.Left + 3.0) : Math.Min(worldWidth - 8.0, target.Right - 3.0);
        RopeAnchorY = target.Top;
        Facing = ClimbSide < 0 ? 1 : -1;

        double climbSpeed = Kind == CompanionKind.MochiShiba ? 225.0 : 240.0;
        Y -= climbSpeed * dt;

        if (Y <= target.Top + 4.0 || StateTimer > StateDuration)
        {
            double landX = ClimbSide < 0
                ? Math.Min(target.Left + 24.0, target.Right - 22.0)
                : Math.Max(target.Right - 24.0, target.Left + 22.0);
            CurrentSurfaceId = target.SurfaceId;
            LocalOffsetX = Math.Clamp(landX - target.Left, 22.0, Math.Max(22.0, target.Width - 22.0));
            X = target.Left + LocalOffsetX;
            Y = target.Top;
            HopOffsetY = 0;
            State = CompanionState.Idle;
            StateTimer = 0;
            StateDuration = 0.65;
            return;
        }

        _actionPulseTimer += dt;
        if (_actionPulseTimer >= 0.14 && dust.Count < 240)
        {
            _actionPulseTimer = 0;
            dust.Add(new SparkleDust
            {
                X = X - Facing * 4.0 + (rng.NextDouble() - 0.5) * 8.0,
                Y = Y - 6.0 - rng.NextDouble() * 10.0,
                Vx = -Facing * (12.0 + rng.NextDouble() * 18.0),
                Vy = 25.0 + rng.NextDouble() * 25.0,
                Size = Kind == CompanionKind.PinoShoveler ? 3.2 : 1.7,
                Alpha = 0.85,
                Life = 0,
                MaxLife = 0.35,
                Kind = Kind == CompanionKind.PinoShoveler ? DustKind.SparkleStar : DustKind.SnowSpray
            });
        }
    }

    private void UpdateRappelling(
        double dt,
        double worldHeight,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        CompanionAreaMode areaMode,
        Random rng)
    {
        double prevY = Y;
        Y += 74.0 * dt;
        X = RopeAnchorX + Math.Sin(AnimTime * 5.0) * 3.5;

        if (TryLandOnAnySurface(prevY, Y, surfaces, areaMode, rng))
        {
            return;
        }

        if (Y >= worldHeight + 4.0 || StateTimer > StateDuration)
        {
            EnterParachute(0, 15);
        }
    }

    private void UpdateParachuting(
        double dt,
        double worldWidth,
        double worldHeight,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        CompanionAreaMode areaMode,
        Random rng)
    {
        double prevY = Y;
        Vy = Math.Min(64.0, Vy + 95.0 * dt);
        double sway = Math.Sin(AnimTime * 3.4) * 28.0;
        Vx += (sway - Vx) * Math.Min(1.0, dt * 2.5);

        X = Math.Clamp(X + Vx * dt, 24.0, Math.Max(30.0, worldWidth - 24.0));
        Y += Vy * dt;

        if (TryLandOnAnySurface(prevY, Y, surfaces, areaMode, rng))
        {
            return;
        }

        // If fallen past bottom with no visible surface, re-drop gently from top onto taskbar area
        if (Y > worldHeight + 40.0)
        {
            Y = -20.0;
            X = 60.0 + rng.NextDouble() * Math.Max(60.0, worldWidth - 120.0);
            Vy = 28.0;
        }
    }

    private bool TryLandOnAnySurface(
        double prevY,
        double curY,
        IReadOnlyDictionary<long, SnowSurface> surfaces,
        CompanionAreaMode areaMode,
        Random rng)
    {
        SnowSurface? landing = null;
        double bestTop = double.MaxValue;

        foreach (var kv in surfaces)
        {
            var s = kv.Value;
            if (areaMode == CompanionAreaMode.TaskbarOnly && !s.IsTaskbar)
            {
                continue;
            }

            if (s.Width < 70.0)
            {
                continue;
            }

            if (X < s.Left + 20 || X > s.Right - 20)
            {
                continue;
            }

            if (prevY <= s.Top + 6.0 && curY >= s.Top - 2.0 && s.Top < bestTop && s.CanLandAt(X, out _))
            {
                bestTop = s.Top;
                landing = s;
            }
        }

        if (landing is null)
        {
            return false;
        }

        CurrentSurfaceId = landing.SurfaceId;
        LocalOffsetX = Math.Clamp(X - landing.Left, 22.0, Math.Max(22.0, landing.Width - 22.0));
        X = landing.Left + LocalOffsetX;
        Y = landing.Top;
        Vx = 0;
        Vy = 0;
        HopOffsetY = 0;
        State = CompanionState.Idle;
        StateTimer = 0;
        StateDuration = 0.8 + rng.NextDouble() * 1.4;
        return true;
    }

    private void EnterParachute(double vx, double vy)
    {
        CurrentSurfaceId = 0;
        TargetSurfaceId = 0;
        _activeSnowman = null;
        State = CompanionState.Parachuting;
        StateTimer = 0;
        Vx = vx;
        Vy = vy;
        HopOffsetY = 0;
    }

    private static void SpawnEmote(List<SparkleDust> dust, DustKind kind, double x, double y)
    {
        if (dust.Count >= 240)
        {
            return;
        }

        dust.Add(new SparkleDust
        {
            X = x,
            Y = y,
            Vx = kind == DustKind.SleepZ ? 8.0 : 0.0,
            Vy = -22.0,
            Size = kind == DustKind.HeartEmote ? 8.5 : 10.0,
            Alpha = 1.0,
            Life = 0,
            MaxLife = 1.35,
            Kind = kind
        });
    }
}

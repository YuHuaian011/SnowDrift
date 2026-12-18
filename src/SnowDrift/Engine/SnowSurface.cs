using SnowDrift.Services;

namespace SnowDrift.Engine;

/// <summary>
/// 1D heightfield representing snow accumulated along the top edge of a single window or taskbar.
/// </summary>
public sealed class SnowSurface
{
    public const double BinSize = 4.0;
    private const float MaxSlopePerBin = 1.35f;

    private float[] _heights;
    private bool[] _visibleMask;
    private double _prevVx;
    private double _prevVy;
    private bool _hasPreviousRect;
    private double _relaxTimer;

    public long SurfaceId { get; }
    public bool IsTaskbar { get; private set; }
    public bool IsActiveWindow { get; private set; }
    public double Left { get; private set; }
    public double Top { get; private set; }
    public double Right { get; private set; }
    public double Bottom { get; private set; }
    public double Width => Right - Left;
    public double VelocityX { get; private set; }
    public double VelocityY { get; private set; }
    public double TotalSnowMass { get; private set; }
    public IReadOnlyList<HorizontalSpan> VisibleSpans { get; private set; } = [];

    public int BinCount => _heights.Length;
    public ReadOnlySpan<float> Heights => _heights;
    public ReadOnlySpan<bool> VisibleMask => _visibleMask;

    public SnowSurface(TrackedSurfaceSnapshot snapshot)
    {
        SurfaceId = snapshot.SurfaceId;
        IsTaskbar = snapshot.IsTaskbar;
        IsActiveWindow = snapshot.IsActiveWindow;
        Left = snapshot.Left;
        Top = snapshot.Top;
        Right = snapshot.Right;
        Bottom = snapshot.Bottom;
        VisibleSpans = snapshot.VisibleSpans;

        int bins = ComputeBinCount(snapshot.Width);
        _heights = new float[bins];
        _visibleMask = new bool[bins];
        RebuildVisibleMask();
        _hasPreviousRect = true;
    }

    private static int ComputeBinCount(double width) =>
        Math.Max(4, (int)Math.Ceiling(width / BinSize));

    public void SyncGeometry(
        TrackedSurfaceSnapshot snapshot,
        double dt,
        double maxDepth,
        double shakeSensitivity,
        List<SnowChunk> shedChunks,
        Random rng)
    {
        double safeDt = Math.Max(dt, 0.008);
        IsTaskbar = snapshot.IsTaskbar;
        IsActiveWindow = snapshot.IsActiveWindow;

        double dx = _hasPreviousRect ? snapshot.Left - Left : 0.0;
        double dy = _hasPreviousRect ? snapshot.Top - Top : 0.0;

        double vx = dx / safeDt;
        double vy = dy / safeDt;

        // Smooth velocity slightly to prevent jitter from 30Hz polling while keeping shakes snappy.
        double ax = (vx - _prevVx) / safeDt;
        double ay = (vy - _prevVy) / safeDt;

        VelocityX = vx;
        VelocityY = vy;
        _prevVx = vx;
        _prevVy = vy;

        int newBins = ComputeBinCount(snapshot.Width);
        if (newBins != _heights.Length)
        {
            ResizeBins(newBins, snapshot.Left, snapshot.Top, shedChunks, rng);
        }

        Left = snapshot.Left;
        Top = snapshot.Top;
        Right = snapshot.Right;
        Bottom = snapshot.Bottom;
        VisibleSpans = snapshot.VisibleSpans;

        bool[] oldMask = _visibleMask;
        _visibleMask = new bool[_heights.Length];
        RebuildVisibleMask();

        // If another window moves on top of our snow bins, shed the newly covered snow smoothly.
        int shared = Math.Min(oldMask.Length, _visibleMask.Length);
        for (int i = 0; i < shared; i++)
        {
            if (oldMask[i] && !_visibleMask[i] && _heights[i] > 1.2f)
            {
                SpawnChunkFromBin(i, _heights[i], 0, 20, shedChunks, rng, ignoreSelf: true);
                _heights[i] = 0f;
            }
        }

        // Inertia & shake shedding when window moves rapidly or jolts.
        if (!IsTaskbar && TotalSnowMass > 1.0)
        {
            double speed = double.Hypot(vx, vy);
            double accel = double.Hypot(ax, ay);

            double speedThreshold = 175.0 / Math.Max(0.4, shakeSensitivity);
            double accelThreshold = 1850.0 / Math.Max(0.4, shakeSensitivity);
            double dropThreshold = 130.0 / Math.Max(0.4, shakeSensitivity);

            double excess = 0.0;
            if (speed > speedThreshold)
            {
                excess += (speed - speedThreshold) / 700.0;
            }

            if (accel > accelThreshold)
            {
                excess += (accel - accelThreshold) / 6500.0;
            }

            if (vy > dropThreshold)
            {
                excess += (vy - dropThreshold) / 360.0;
            }

            if (excess > 0.01)
            {
                double shedFraction = Math.Clamp(excess * shakeSensitivity * 0.48, 0.03, 0.78);
                ShedByMotion(shedFraction, vx, vy, shedChunks, rng);

                // Subtle lateral snow slump opposite to horizontal acceleration.
                if (Math.Abs(dx) > 4.0)
                {
                    SlumpHorizontally(dx > 0 ? -1 : 1, (float)Math.Clamp(Math.Abs(dx) * 0.015, 0.05, 0.35));
                }
            }
        }

        ClampAndRecalcMass(maxDepth);
        _hasPreviousRect = true;
    }

    private void ResizeBins(int newBins, double newLeft, double newTop, List<SnowChunk> shedChunks, Random rng)
    {
        var resized = new float[newBins];
        int copyCount = Math.Min(_heights.Length, newBins);
        Array.Copy(_heights, resized, copyCount);

        // Shed overhanging snow when the window shrinks horizontally.
        for (int i = copyCount; i < _heights.Length; i++)
        {
            if (_heights[i] > 1.4f)
            {
                double worldX = newLeft + (i + 0.5) * BinSize;
                EmitChunk(worldX, newTop - _heights[i] * 0.5, rng.NextDouble() * 40 - 20, 10 + rng.NextDouble() * 35, _heights[i], shedChunks, rng, ignoreSelf: true);
            }
        }

        _heights = resized;
    }

    private void RebuildVisibleMask()
    {
        Array.Fill(_visibleMask, false);
        for (int s = 0; s < VisibleSpans.Count; s++)
        {
            var span = VisibleSpans[s];
            int startBin = Math.Clamp((int)Math.Floor((span.Start - Left) / BinSize), 0, _heights.Length - 1);
            int endBin = Math.Clamp((int)Math.Ceiling((span.End - Left) / BinSize) - 1, 0, _heights.Length - 1);
            for (int i = startBin; i <= endBin; i++)
            {
                _visibleMask[i] = true;
            }
        }
    }

    private void ShedByMotion(double shedFraction, double vx, double vy, List<SnowChunk> shedChunks, Random rng)
    {
        for (int i = 0; i < _heights.Length; i++)
        {
            float h = _heights[i];
            if (h < 1.1f)
            {
                continue;
            }

            // Taller snow and snow near window edges breaks loose more readily.
            double edgeDist = Math.Min(i, _heights.Length - 1 - i);
            double edgeBoost = edgeDist < 5 ? 1.45 : 1.0;
            double chance = Math.Clamp(shedFraction * edgeBoost * (0.65 + h / 24.0), 0.0, 0.95);

            if (rng.NextDouble() < chance)
            {
                float shedAmount = (float)Math.Min(h, Math.Max(1.4, h * (0.35 + rng.NextDouble() * 0.55)));
                _heights[i] = Math.Max(0f, h - shedAmount);

                // Inherit damped window velocity so snow slides/flies off naturally.
                double chunkVx = Math.Clamp(vx * 0.22, -260, 260) + (rng.NextDouble() - 0.5) * 90.0;
                double chunkVy = Math.Clamp(vy * 0.15, -80, 140) - rng.NextDouble() * 25.0;
                SpawnChunkFromBin(i, shedAmount, chunkVx, chunkVy, shedChunks, rng, ignoreSelf: true);
            }
        }
    }

    private void SlumpHorizontally(int dir, float ratio)
    {
        if (dir > 0)
        {
            for (int i = _heights.Length - 2; i >= 0; i--)
            {
                float move = _heights[i] * ratio;
                _heights[i] -= move;
                _heights[i + 1] += move;
            }
        }
        else
        {
            for (int i = 1; i < _heights.Length; i++)
            {
                float move = _heights[i] * ratio;
                _heights[i] -= move;
                _heights[i - 1] += move;
            }
        }
    }

    public bool CanLandAt(double worldX, out int binIndex)
    {
        binIndex = (int)Math.Floor((worldX - Left) / BinSize);
        if (binIndex < 0 || binIndex >= _heights.Length)
        {
            return false;
        }

        return _visibleMask[binIndex];
    }

    public bool Deposit(double worldX, double amount, double maxDepth)
    {
        if (!CanLandAt(worldX, out int idx))
        {
            return false;
        }

        double maxAllowed = GetMaxHeightForBin(idx, maxDepth);
        if (_heights[idx] >= maxAllowed)
        {
            // Try rolling off to a slightly lower immediate neighbor before absorbing.
            if (idx > 0 && _visibleMask[idx - 1] && _heights[idx - 1] + 0.5f < GetMaxHeightForBin(idx - 1, maxDepth))
            {
                idx--;
            }
            else if (idx + 1 < _heights.Length && _visibleMask[idx + 1] && _heights[idx + 1] + 0.5f < GetMaxHeightForBin(idx + 1, maxDepth))
            {
                idx++;
            }
            else
            {
                // Snowdrift is at max capacity: absorb/compact the flake cleanly instead of letting it ghost through.
                return true;
            }
        }

        // Gaussian micro-kernel so every landing forms soft rounded pillows.
        AddToBin(idx, (float)(amount * 0.56), maxDepth);
        if (idx > 0) AddToBin(idx - 1, (float)(amount * 0.22), maxDepth);
        if (idx + 1 < _heights.Length) AddToBin(idx + 1, (float)(amount * 0.22), maxDepth);

        RelaxRange(Math.Max(0, idx - 4), Math.Min(_heights.Length - 1, idx + 4), maxDepth);
        return true;
    }

    private void AddToBin(int idx, float delta, double maxDepth)
    {
        if (!_visibleMask[idx])
        {
            return;
        }

        float cap = (float)GetMaxHeightForBin(idx, maxDepth);
        float prev = _heights[idx];
        float next = Math.Min(cap, prev + delta);
        _heights[idx] = next;
        TotalSnowMass += Math.Max(0f, next - prev);
    }

    public double GetMaxHeightForBin(int idx, double maxDepth)
    {
        if (IsTaskbar)
        {
            // Taskbar drifts can be ~15% fuller and run cleanly edge-to-edge with subtle 2-bin edge taper.
            int distFromEdge = Math.Min(idx, _heights.Length - 1 - idx);
            double edgeFactor = distFromEdge < 2 ? 0.55 + 0.22 * distFromEdge : 1.0;
            return maxDepth * 1.15 * edgeFactor;
        }

        // Taper window snow smoothly over outer 3 bins (~12px) to hug Windows 11 rounded corners.
        int edgeDist = Math.Min(idx, _heights.Length - 1 - idx);
        if (edgeDist <= 0)
        {
            return maxDepth * 0.22;
        }

        if (edgeDist < 4)
        {
            double t = edgeDist / 4.0;
            return maxDepth * (0.25 + 0.75 * Math.Sin(t * Math.PI * 0.5));
        }

        return maxDepth;
    }

    public void RelaxAndMaintain(double dt, double maxDepth)
    {
        _relaxTimer += dt;
        if (_relaxTimer < 0.14)
        {
            return;
        }

        _relaxTimer = 0.0;
        RelaxRange(0, _heights.Length - 1, maxDepth);
        ClampAndRecalcMass(maxDepth);
    }

    private void RelaxRange(int from, int to, double maxDepth)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = from; i < to; i++)
            {
                if (!_visibleMask[i] || !_visibleMask[i + 1])
                {
                    continue;
                }

                float diff = _heights[i] - _heights[i + 1];
                if (diff > MaxSlopePerBin)
                {
                    float transfer = (diff - MaxSlopePerBin) * 0.42f;
                    _heights[i] -= transfer;
                    _heights[i + 1] = Math.Min((float)GetMaxHeightForBin(i + 1, maxDepth), _heights[i + 1] + transfer);
                }
                else if (-diff > MaxSlopePerBin)
                {
                    float transfer = (-diff - MaxSlopePerBin) * 0.42f;
                    _heights[i + 1] -= transfer;
                    _heights[i] = Math.Min((float)GetMaxHeightForBin(i, maxDepth), _heights[i] + transfer);
                }
            }
        }
    }

    public int SweepWithCursor(
        double prevX,
        double prevY,
        double curX,
        double curY,
        double cursorVx,
        double cursorVy,
        double brushRadius,
        List<SnowChunk> chunks,
        List<SparkleDust> dust,
        Random rng)
    {
        if (TotalSnowMass < 0.5)
        {
            return 0;
        }

        double minY = Math.Min(prevY, curY);
        double maxY = Math.Max(prevY, curY);
        if (maxY < Top - 48.0 || minY > Top + 16.0)
        {
            return 0;
        }

        double minX = Math.Min(prevX, curX) - brushRadius;
        double maxX = Math.Max(prevX, curX) + brushRadius;
        if (maxX < Left || minX > Right)
        {
            return 0;
        }

        int startBin = Math.Clamp((int)Math.Floor((minX - Left) / BinSize), 0, _heights.Length - 1);
        int endBin = Math.Clamp((int)Math.Ceiling((maxX - Left) / BinSize), 0, _heights.Length - 1);

        int disturbed = 0;
        double speed = double.Hypot(cursorVx, cursorVy);
        double power = Math.Clamp(speed / 280.0, 0.25, 1.35);

        for (int i = startBin; i <= endBin; i++)
        {
            float h = _heights[i];
            if (h < 0.8f || !_visibleMask[i])
            {
                continue;
            }

            double binX = Left + (i + 0.5) * BinSize;
            double binMidY = Top - h * 0.5;
            double dist = DistancePointToSegment(binX, binMidY, prevX, prevY, curX, curY);
            if (dist > brushRadius + h * 0.35)
            {
                continue;
            }

            double falloff = 1.0 - Math.Clamp(dist / (brushRadius + h * 0.35), 0.0, 1.0);
            float carved = (float)Math.Min(h, Math.Max(0.9, h * falloff * power * 0.72));
            _heights[i] = Math.Max(0f, h - carved);
            TotalSnowMass = Math.Max(0.0, TotalSnowMass - carved);
            disturbed++;

            if (carved >= 1.1f && chunks.Count < 320 && rng.NextDouble() < 0.65)
            {
                double launchVx = Math.Clamp(cursorVx * 0.32, -260, 260) + (rng.NextDouble() - 0.5) * 80;
                double launchVy = Math.Clamp(cursorVy * 0.2, -190, 40) - 45 - rng.NextDouble() * 70;
                SpawnChunkFromBin(i, carved, launchVx, launchVy, chunks, rng, ignoreSelf: true);
            }

            if (dust.Count < 240 && rng.NextDouble() < 0.55)
            {
                dust.Add(new SparkleDust
                {
                    X = binX + (rng.NextDouble() - 0.5) * 6,
                    Y = Top - h * rng.NextDouble(),
                    Vx = Math.Clamp(cursorVx * 0.28, -220, 220) + (rng.NextDouble() - 0.5) * 90,
                    Vy = -35 - rng.NextDouble() * 95,
                    Size = 1.6 + rng.NextDouble() * 2.2,
                    Alpha = 0.9,
                    Life = 0,
                    MaxLife = 0.35 + rng.NextDouble() * 0.45,
                    Kind = DustKind.SnowSpray
                });
            }
        }

        return disturbed;
    }

    /// <summary>
    /// Removes snow around worldX (used by Pino the shoveler or Mochi digging playfully).
    /// </summary>
    public double ScoopSnow(
        double worldX,
        int throwDir,
        double radius,
        double strength,
        List<SnowChunk> chunks,
        List<SparkleDust> dust,
        Random rng)
    {
        int startBin = Math.Clamp((int)Math.Floor((worldX - radius - Left) / BinSize), 0, _heights.Length - 1);
        int endBin = Math.Clamp((int)Math.Ceiling((worldX + radius - Left) / BinSize), 0, _heights.Length - 1);

        double scoopedTotal = 0.0;
        for (int i = startBin; i <= endBin; i++)
        {
            float h = _heights[i];
            if (h <= 0.3f)
            {
                continue;
            }

            double binX = Left + (i + 0.5) * BinSize;
            double falloff = 1.0 - Math.Clamp(Math.Abs(binX - worldX) / Math.Max(4.0, radius), 0.0, 1.0);
            float take = (float)Math.Min(h, strength * (0.4 + 0.6 * falloff));
            _heights[i] = Math.Max(0f, h - take);
            TotalSnowMass = Math.Max(0.0, TotalSnowMass - take);
            scoopedTotal += take;
        }

        if (scoopedTotal > 0.6)
        {
            int chunkCount = Math.Clamp((int)Math.Ceiling(scoopedTotal / 3.0), 1, 5);
            for (int c = 0; c < chunkCount && chunks.Count < 320; c++)
            {
                EmitChunk(
                    worldX + throwDir * (4 + rng.NextDouble() * 8),
                    Top - 6 - rng.NextDouble() * 6,
                    throwDir * (75 + rng.NextDouble() * 95),
                    -(95 + rng.NextDouble() * 75),
                    (float)Math.Clamp(scoopedTotal * 0.45, 2.0, 6.5),
                    chunks,
                    rng,
                    ignoreSelf: true);
            }

            for (int d = 0; d < 5 && dust.Count < 240; d++)
            {
                dust.Add(new SparkleDust
                {
                    X = worldX + (rng.NextDouble() - 0.5) * 10,
                    Y = Top - 4 - rng.NextDouble() * 8,
                    Vx = throwDir * (40 + rng.NextDouble() * 90),
                    Vy = -(50 + rng.NextDouble() * 80),
                    Size = 1.5 + rng.NextDouble() * 2.0,
                    Alpha = 0.92,
                    Life = 0,
                    MaxLife = 0.4 + rng.NextDouble() * 0.4,
                    Kind = DustKind.SnowSpray
                });
            }
        }

        return scoopedTotal;
    }

    /// <summary>
    /// Sweeps accumulated snow off the taskbar along a moving snowplow blade path.
    /// </summary>
    public double PlowSnow(
        double prevBladeX,
        double curBladeX,
        int driveDir,
        double plowSpeed,
        List<SnowChunk> chunks,
        List<SparkleDust> dust,
        Random rng)
    {
        if (TotalSnowMass < 0.2)
        {
            return 0.0;
        }

        double minX = Math.Min(prevBladeX, curBladeX) - 10.0;
        double maxX = Math.Max(prevBladeX, curBladeX) + 10.0;
        if (maxX < Left || minX > Right)
        {
            return 0.0;
        }

        int startBin = Math.Clamp((int)Math.Floor((minX - Left) / BinSize), 0, _heights.Length - 1);
        int endBin = Math.Clamp((int)Math.Ceiling((maxX - Left) / BinSize), 0, _heights.Length - 1);

        double cleared = 0.0;
        int carvedBins = 0;
        int dir = driveDir >= 0 ? 1 : -1;

        for (int i = startBin; i <= endBin; i++)
        {
            float h = _heights[i];
            if (h <= 0.15f || !_visibleMask[i])
            {
                continue;
            }

            _heights[i] = 0f;
            TotalSnowMass = Math.Max(0.0, TotalSnowMass - h);
            cleared += h;
            carvedBins++;

            if (h >= 1.4f && chunks.Count < 320 && rng.NextDouble() < 0.60)
            {
                double chunkVx = dir * (85.0 + plowSpeed * 0.42 + rng.NextDouble() * 70.0);
                double chunkVy = -(75.0 + plowSpeed * 0.32 + rng.NextDouble() * 65.0);
                SpawnChunkFromBin(i, h, chunkVx, chunkVy, chunks, rng, ignoreSelf: true);
            }
        }

        if (carvedBins > 0)
        {
            int sprayCount = Math.Clamp(carvedBins, 1, 5);
            for (int d = 0; d < sprayCount && dust.Count < 240; d++)
            {
                dust.Add(new SparkleDust
                {
                    X = curBladeX + dir * (2.0 + rng.NextDouble() * 8.0),
                    Y = Top - 3.0 - rng.NextDouble() * 9.0,
                    Vx = dir * (70.0 + plowSpeed * 0.35 + rng.NextDouble() * 75.0),
                    Vy = -(55.0 + rng.NextDouble() * 85.0),
                    Size = 1.6 + rng.NextDouble() * 2.1,
                    Alpha = 0.92,
                    Life = 0,
                    MaxLife = 0.38 + rng.NextDouble() * 0.32,
                    Kind = DustKind.SnowSpray
                });
            }
        }

        return cleared;
    }

    public void ShedAll(List<SnowChunk> chunks, Random rng, double windPush = 0.0)
    {
        for (int i = 0; i < _heights.Length; i += 2)
        {
            float h = _heights[i];
            if (i + 1 < _heights.Length)
            {
                h = Math.Max(h, _heights[i + 1]);
                _heights[i + 1] = 0f;
            }

            _heights[i] = 0f;
            if (h > 1.2f && chunks.Count < 380)
            {
                double vx = windPush + (rng.NextDouble() - 0.5) * 95.0;
                double vy = -15.0 - rng.NextDouble() * 55.0;
                SpawnChunkFromBin(i, h, vx, vy, chunks, rng, ignoreSelf: true);
            }
        }

        TotalSnowMass = 0.0;
    }

    public double GetHeightAt(double worldX)
    {
        double f = (worldX - Left) / BinSize - 0.5;
        int i0 = Math.Clamp((int)Math.Floor(f), 0, _heights.Length - 1);
        int i1 = Math.Clamp(i0 + 1, 0, _heights.Length - 1);
        double t = Math.Clamp(f - i0, 0.0, 1.0);
        return _heights[i0] * (1.0 - t) + _heights[i1] * t;
    }

    public bool TryFindDeepestVisiblePoint(double minDepth, out double worldX, out double depth)
    {
        worldX = Left + Width * 0.5;
        depth = 0.0;
        int bestIdx = -1;

        for (int i = 2; i < _heights.Length - 2; i++)
        {
            if (!_visibleMask[i])
            {
                continue;
            }

            if (_heights[i] > depth)
            {
                depth = _heights[i];
                bestIdx = i;
            }
        }

        if (bestIdx >= 0 && depth >= minDepth)
        {
            worldX = Left + (bestIdx + 0.5) * BinSize;
            return true;
        }

        return false;
    }

    private void SpawnChunkFromBin(int idx, float amount, double vx, double vy, List<SnowChunk> chunks, Random rng, bool ignoreSelf)
    {
        double worldX = Left + (idx + 0.5) * BinSize;
        EmitChunk(worldX, Top - Math.Max(2.0, amount * 0.45), vx, vy, amount, chunks, rng, ignoreSelf);
    }

    private void EmitChunk(double x, double y, double vx, double vy, float amount, List<SnowChunk> chunks, Random rng, bool ignoreSelf)
    {
        chunks.Add(new SnowChunk
        {
            X = x,
            Y = y,
            Vx = vx,
            Vy = vy,
            Radius = Math.Clamp(1.8 + amount * 0.24 + rng.NextDouble() * 1.4, 2.0, 6.2),
            Alpha = 0.92,
            Rotation = rng.NextDouble() * Math.PI * 2.0,
            SpinSpeed = (rng.NextDouble() - 0.5) * 6.0,
            Life = 0,
            MaxLife = 3.2 + rng.NextDouble() * 1.8,
            CanReseed = amount >= 2.2f,
            IgnoreSurfaceId = ignoreSelf ? SurfaceId : 0
        });
    }

    private void ClampAndRecalcMass(double maxDepth)
    {
        double sum = 0.0;
        for (int i = 0; i < _heights.Length; i++)
        {
            if (!_visibleMask[i])
            {
                _heights[i] = 0f;
                continue;
            }

            float cap = (float)GetMaxHeightForBin(i, maxDepth);
            if (_heights[i] > cap)
            {
                _heights[i] = cap;
            }
            else if (_heights[i] < 0.05f)
            {
                _heights[i] = 0f;
            }

            sum += _heights[i];
        }

        TotalSnowMass = sum;
    }

    private static double DistancePointToSegment(double px, double py, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-4)
        {
            return double.Hypot(px - x1, py - y1);
        }

        double t = Math.Clamp(((px - x1) * dx + (py - y1) * dy) / lenSq, 0.0, 1.0);
        double projX = x1 + t * dx;
        double projY = y1 + t * dy;
        return double.Hypot(px - projX, py - projY);
    }
}

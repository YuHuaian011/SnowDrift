namespace SnowDrift.Engine;

public struct SnowFlake
{
    public double X;
    public double Y;
    public double Vx;
    public double Vy;
    public double Radius;
    public double Alpha;
    public byte DepthLayer;    // 0 = far, 1 = mid, 2 = near bokeh
    public byte SpriteVariant; // 0..4
    public double Rotation;
    public double SpinSpeed;
    public double FlutterPhase;
    public double FlutterFreq;
    public double FlutterAmp;
}

public struct SnowChunk
{
    public double X;
    public double Y;
    public double Vx;
    public double Vy;
    public double Radius;
    public double Alpha;
    public double Rotation;
    public double SpinSpeed;
    public double Life;
    public double MaxLife;
    public bool CanReseed;
    public long IgnoreSurfaceId;
}

public enum DustKind : byte
{
    SnowSpray = 0,
    BreathPuff = 1,
    HeartEmote = 2,
    SleepZ = 3,
    SparkleStar = 4
}

public struct SparkleDust
{
    public double X;
    public double Y;
    public double Vx;
    public double Vy;
    public double Size;
    public double Alpha;
    public double Life;
    public double MaxLife;
    public DustKind Kind;
}

public sealed class MiniSnowman
{
    public long SurfaceId { get; set; }
    public double LocalOffsetX { get; set; }
    public double WorldX { get; set; }
    public double BaseY { get; set; }
    public double Scale { get; set; } = 1.0;
    public double BuildProgress { get; set; } = 0.05; // 0..1
    public double Age { get; set; }
    public double MaxAge { get; set; } = 110.0;
    public bool FacingRight { get; set; } = true;
}

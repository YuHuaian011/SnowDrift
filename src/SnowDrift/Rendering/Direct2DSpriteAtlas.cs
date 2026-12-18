using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Reflection;
using SnowDrift.Models;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SnowDrift.Rendering;

/// <summary>
/// GPU-resident VRAM snowflake, chunk, and companion sprite atlas loaded/rendered once onto D2D bitmaps.
/// </summary>
public sealed class Direct2DSpriteAtlas : IDisposable
{
    public ID2D1Bitmap1 SoftFlake { get; }
    public ID2D1Bitmap1 CrystalDendrite { get; }
    public ID2D1Bitmap1 CrystalStar { get; }
    public ID2D1Bitmap1 BokehFlake { get; }
    public ID2D1Bitmap1 ChunkSprite { get; }

    // Starry-night catgirl chibi sprite frames (facing right, bottom-anchored 256x256)
    public ID2D1Bitmap1 CatgirlIdle { get; }
    public ID2D1Bitmap1 CatgirlWalk { get; }
    public ID2D1Bitmap1 CatgirlShovel { get; }
    public ID2D1Bitmap1 CatgirlHappy { get; }

    // Pre-rendered GPU fairy light bulb sprites (48x48 soft halo + glass bulb + hot filament)
    public ID2D1Bitmap1 BulbWarmGold { get; }
    public ID2D1Bitmap1 BulbRubyRed { get; }
    public ID2D1Bitmap1 BulbEmerald { get; }
    public ID2D1Bitmap1 BulbSkyBlue { get; }
    public ID2D1Bitmap1 BulbLavender { get; }
    public ID2D1Bitmap1 BulbChampagne { get; }
    public ID2D1Bitmap1 BulbAmber { get; }
    public ID2D1Bitmap1 BulbCream { get; }
    public ID2D1Bitmap1 BulbRosePink { get; }
    public ID2D1Bitmap1 BulbIndigo { get; }

    private readonly ID2D1Bitmap1[] _classicPalette;
    private readonly ID2D1Bitmap1[] _warmPalette;
    private readonly ID2D1Bitmap1[] _auroraPalette;

    public Direct2DSpriteAtlas(ID2D1DeviceContext dc, ID2D1Factory1 factory)
    {
        SoftFlake = RenderSoftOrb(dc, 40, softEdge: false);
        CrystalDendrite = RenderCrystal(dc, factory, 56, detailed: true);
        CrystalStar = RenderCrystal(dc, factory, 52, detailed: false);
        BokehFlake = RenderSoftOrb(dc, 64, softEdge: true);
        ChunkSprite = RenderSnowChunk(dc, 36);

        CatgirlIdle = LoadEmbeddedPng(dc, "SnowDrift.Assets.catgirl_idle.png");
        CatgirlWalk = LoadEmbeddedPng(dc, "SnowDrift.Assets.catgirl_walk.png");
        CatgirlShovel = LoadEmbeddedPng(dc, "SnowDrift.Assets.catgirl_shovel.png");
        CatgirlHappy = LoadEmbeddedPng(dc, "SnowDrift.Assets.catgirl_happy.png");

        BulbWarmGold = RenderGlowBulb(dc, 255, 209, 102);
        BulbRubyRed = RenderGlowBulb(dc, 255, 94, 126);
        BulbEmerald = RenderGlowBulb(dc, 74, 222, 128);
        BulbSkyBlue = RenderGlowBulb(dc, 96, 197, 255);
        BulbLavender = RenderGlowBulb(dc, 192, 132, 252);
        BulbChampagne = RenderGlowBulb(dc, 255, 231, 160);
        BulbAmber = RenderGlowBulb(dc, 255, 186, 82);
        BulbCream = RenderGlowBulb(dc, 255, 247, 223);
        BulbRosePink = RenderGlowBulb(dc, 244, 114, 182);
        BulbIndigo = RenderGlowBulb(dc, 129, 140, 248);

        _classicPalette = [BulbRubyRed, BulbWarmGold, BulbEmerald, BulbSkyBlue, BulbLavender];
        _warmPalette = [BulbChampagne, BulbAmber, BulbCream, BulbWarmGold];
        _auroraPalette = [BulbSkyBlue, BulbIndigo, BulbLavender, BulbRosePink];
    }

    public ID2D1Bitmap1[] GetBulbPalette(FairyLightStyle style) => style switch
    {
        FairyLightStyle.WarmWhite => _warmPalette,
        FairyLightStyle.AuroraIce => _auroraPalette,
        _ => _classicPalette
    };

    private static ID2D1Bitmap1 LoadEmbeddedPng(ID2D1DeviceContext dc, string resourceName)
    {
        var asm = typeof(Direct2DSpriteAtlas).Assembly;
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded sprite resource: {resourceName}");

        using var rawBmp = new Bitmap(stream);
        using var premulBmp = new Bitmap(rawBmp.Width, rawBmp.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(premulBmp))
        {
            g.Clear(System.Drawing.Color.Transparent);
            g.DrawImageUnscaled(rawBmp, 0, 0);
        }

        var rect = new Rectangle(0, 0, premulBmp.Width, premulBmp.Height);
        var locked = premulBmp.LockBits(rect, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try
        {
            var props = new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96f,
                96f,
                BitmapOptions.None);
            return dc.CreateBitmap(new SizeI(premulBmp.Width, premulBmp.Height), locked.Scan0, (uint)locked.Stride, props);
        }
        finally
        {
            premulBmp.UnlockBits(locked);
        }
    }

    public ID2D1Bitmap1 GetFlakeSprite(byte variant) => variant switch
    {
        1 => CrystalDendrite,
        2 => CrystalStar,
        3 => BokehFlake,
        _ => SoftFlake
    };

    private static ID2D1Bitmap1 CreateOffscreenBitmap(ID2D1DeviceContext dc, int size)
    {
        var props = new BitmapProperties1(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96f,
            96f,
            BitmapOptions.Target);
        return dc.CreateBitmap(new SizeI(size, size), IntPtr.Zero, 0, props);
    }

    private static ID2D1Bitmap1 RenderSoftOrb(ID2D1DeviceContext dc, int size, bool softEdge)
    {
        var bmp = CreateOffscreenBitmap(dc, size);
        var prevTarget = dc.Target;
        var prevDpi = dc.Dpi;
        dc.SetDpi(96f, 96f);
        dc.Target = bmp;

        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));

        float c = size * 0.5f;
        float r = c * 0.90f;

        GradientStop[] stops = softEdge
            ? [
                new GradientStop(0.0f, new Color4(1.0f, 1.0f, 1.0f, 0.86f)),
                new GradientStop(0.50f, new Color4(0.91f, 0.96f, 1.0f, 0.55f)),
                new GradientStop(0.80f, new Color4(0.78f, 0.89f, 0.99f, 0.16f)),
                new GradientStop(1.0f, new Color4(0.72f, 0.86f, 0.98f, 0.0f))
              ]
            : [
                new GradientStop(0.0f, new Color4(1.0f, 1.0f, 1.0f, 1.0f)),
                new GradientStop(0.45f, new Color4(0.96f, 0.985f, 1.0f, 0.96f)),
                new GradientStop(0.72f, new Color4(0.77f, 0.88f, 0.97f, 0.68f)),
                new GradientStop(0.88f, new Color4(0.51f, 0.66f, 0.80f, 0.20f)),
                new GradientStop(1.0f, new Color4(0.51f, 0.66f, 0.80f, 0.0f))
              ];

        using var stopCollection = dc.CreateGradientStopCollection(stops);
        var radProps = new RadialGradientBrushProperties(new Vector2(c, c), new Vector2(-r * 0.08f, -r * 0.10f), r, r);
        using var brush = dc.CreateRadialGradientBrush(radProps, stopCollection);
        dc.FillEllipse(new Ellipse(new Vector2(c, c), r, r), brush);

        dc.EndDraw();

        dc.Target = prevTarget;
        dc.SetDpi(prevDpi.Width, prevDpi.Height);
        return bmp;
    }

    private static ID2D1Bitmap1 RenderCrystal(ID2D1DeviceContext dc, ID2D1Factory1 factory, int size, bool detailed)
    {
        var bmp = CreateOffscreenBitmap(dc, size);
        var prevTarget = dc.Target;
        var prevDpi = dc.Dpi;
        dc.SetDpi(96f, 96f);
        dc.Target = bmp;

        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));

        float c = size * 0.5f;
        float r = size * 0.42f;

        // Soft cool halo so white crystal remains crisp over white windows
        using (var haloStops = dc.CreateGradientStopCollection([
            new GradientStop(0.0f, new Color4(0.70f, 0.83f, 0.96f, 0.42f)),
            new GradientStop(1.0f, new Color4(0.55f, 0.70f, 0.86f, 0.0f))
        ]))
        using (var haloBrush = dc.CreateRadialGradientBrush(new RadialGradientBrushProperties(new Vector2(c, c), Vector2.Zero, r * 1.05f, r * 1.05f), haloStops))
        {
            dc.FillEllipse(new Ellipse(new Vector2(c, c), r * 1.05f, r * 1.05f), haloBrush);
        }

        using var roundCap = factory.CreateStrokeStyle(new StrokeStyleProperties
        {
            StartCap = CapStyle.Round,
            EndCap = CapStyle.Round,
            LineJoin = LineJoin.Round
        });

        using var shadowBrush = dc.CreateSolidColorBrush(new Color4(0.39f, 0.56f, 0.72f, 0.48f));
        using var whiteBrush = dc.CreateSolidColorBrush(new Color4(1.0f, 1.0f, 1.0f, 1.0f));
        using var branchBrush = dc.CreateSolidColorBrush(new Color4(0.94f, 0.98f, 1.0f, 0.95f));

        for (int pass = 0; pass < 2; pass++)
        {
            var mainBrush = pass == 0 ? shadowBrush : whiteBrush;
            var subBrush = pass == 0 ? shadowBrush : branchBrush;
            float mainW = pass == 0 ? (detailed ? 2.7f : 3.0f) : (detailed ? 1.65f : 1.85f);
            float subW = pass == 0 ? 2.2f : 1.25f;

            for (int i = 0; i < 6; i++)
            {
                float a = i * MathF.PI / 3.0f;
                float cos = MathF.Cos(a);
                float sin = MathF.Sin(a);
                dc.DrawLine(new Vector2(c, c), new Vector2(c + cos * r, c + sin * r), mainBrush, mainW, roundCap);

                float b1Dist = r * (detailed ? 0.54f : 0.60f);
                float b1Len = r * (detailed ? 0.34f : 0.28f);
                DrawBranchPair(dc, subBrush, subW, roundCap, c + cos * b1Dist, c + sin * b1Dist, a, b1Len);

                if (detailed)
                {
                    float b2Dist = r * 0.78f;
                    float b2Len = r * 0.20f;
                    DrawBranchPair(dc, subBrush, subW, roundCap, c + cos * b2Dist, c + sin * b2Dist, a, b2Len);
                }
            }
        }

        dc.FillEllipse(new Ellipse(new Vector2(c, c), 2.3f, 2.3f), whiteBrush);
        dc.EndDraw();

        dc.Target = prevTarget;
        dc.SetDpi(prevDpi.Width, prevDpi.Height);
        return bmp;
    }

    private static void DrawBranchPair(ID2D1DeviceContext dc, ID2D1Brush brush, float w, ID2D1StrokeStyle style, float bx, float by, float a, float len)
    {
        var origin = new Vector2(bx, by);
        dc.DrawLine(origin, new Vector2(bx + MathF.Cos(a - 0.75f) * len, by + MathF.Sin(a - 0.75f) * len), brush, w, style);
        dc.DrawLine(origin, new Vector2(bx + MathF.Cos(a + 0.75f) * len, by + MathF.Sin(a + 0.75f) * len), brush, w, style);
    }

    private static ID2D1Bitmap1 RenderSnowChunk(ID2D1DeviceContext dc, int size)
    {
        var bmp = CreateOffscreenBitmap(dc, size);
        var prevTarget = dc.Target;
        var prevDpi = dc.Dpi;
        dc.SetDpi(96f, 96f);
        dc.Target = bmp;

        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));

        float c = size * 0.5f;
        using var stops = dc.CreateGradientStopCollection([
            new GradientStop(0.0f, new Color4(1.0f, 1.0f, 1.0f, 0.98f)),
            new GradientStop(1.0f, new Color4(0.81f, 0.89f, 0.97f, 0.92f))
        ]);
        using var fill = dc.CreateLinearGradientBrush(new LinearGradientBrushProperties(new Vector2(c, c - 10), new Vector2(c, c + 10)), stops);
        using var rim = dc.CreateSolidColorBrush(new Color4(0.46f, 0.60f, 0.74f, 0.52f));

        var e1 = new Ellipse(new Vector2(c - 2.6f, c + 1.1f), 8.6f, 6.6f);
        var e2 = new Ellipse(new Vector2(c + 3.4f, c + 0.5f), 7.6f, 6.1f);
        var e3 = new Ellipse(new Vector2(c, c - 2.4f), 7.8f, 5.9f);
        dc.FillEllipse(e1, fill);
        dc.DrawEllipse(e1, rim, 1.1f);
        dc.FillEllipse(e2, fill);
        dc.DrawEllipse(e2, rim, 1.1f);
        dc.FillEllipse(e3, fill);

        dc.EndDraw();

        dc.Target = prevTarget;
        dc.SetDpi(prevDpi.Width, prevDpi.Height);
        return bmp;
    }

    private static ID2D1Bitmap1 RenderGlowBulb(ID2D1DeviceContext dc, byte r, byte g, byte b)
    {
        const int size = 48;
        var bmp = CreateOffscreenBitmap(dc, size);
        var prevTarget = dc.Target;
        var prevDpi = dc.Dpi;
        dc.SetDpi(96f, 96f);
        dc.Target = bmp;

        dc.BeginDraw();
        dc.Clear(new Color4(0, 0, 0, 0));

        float fr = r / 255f;
        float fg = g / 255f;
        float fb = b / 255f;
        float cx = 24f;
        float cy = 25f;

        using (var haloStops = dc.CreateGradientStopCollection([
            new GradientStop(0.0f, new Color4(fr, fg, fb, 0.68f)),
            new GradientStop(0.45f, new Color4(fr, fg, fb, 0.25f)),
            new GradientStop(1.0f, new Color4(fr, fg, fb, 0.0f))
        ]))
        using (var haloBrush = dc.CreateRadialGradientBrush(
            new RadialGradientBrushProperties(new Vector2(cx, cy), Vector2.Zero, 22f, 22f), haloStops))
        {
            dc.FillEllipse(new Ellipse(new Vector2(cx, cy), 22f, 22f), haloBrush);
        }

        using var bulbBrush = dc.CreateSolidColorBrush(new Color4(fr, fg, fb, 0.96f));
        using var coreBrush = dc.CreateSolidColorBrush(new Color4(1.0f, 1.0f, 0.98f, 0.95f));
        dc.FillEllipse(new Ellipse(new Vector2(cx, cy), 3.8f, 5.0f), bulbBrush);
        dc.FillEllipse(new Ellipse(new Vector2(cx, cy - 0.8f), 1.6f, 2.2f), coreBrush);

        dc.EndDraw();

        dc.Target = prevTarget;
        dc.SetDpi(prevDpi.Width, prevDpi.Height);
        return bmp;
    }

    public void Dispose()
    {
        SoftFlake.Dispose();
        CrystalDendrite.Dispose();
        CrystalStar.Dispose();
        BokehFlake.Dispose();
        ChunkSprite.Dispose();
        CatgirlIdle.Dispose();
        CatgirlWalk.Dispose();
        CatgirlShovel.Dispose();
        CatgirlHappy.Dispose();
        BulbWarmGold.Dispose();
        BulbRubyRed.Dispose();
        BulbEmerald.Dispose();
        BulbSkyBlue.Dispose();
        BulbLavender.Dispose();
        BulbChampagne.Dispose();
        BulbAmber.Dispose();
        BulbCream.Dispose();
        BulbRosePink.Dispose();
        BulbIndigo.Dispose();
    }
}

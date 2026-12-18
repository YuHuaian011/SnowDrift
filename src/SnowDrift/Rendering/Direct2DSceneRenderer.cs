using System.Numerics;
using SnowDrift.Engine;
using SnowDrift.Models;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace SnowDrift.Rendering;

/// <summary>
/// Zero-brush-allocation hardware Direct2D renderer for multi-depth snowflakes, smooth Bezier snowdrifts,
/// original vector companions (Mochi the Shiba puppy &amp; Pino the snow-clearer/climber), mini snowmen, and emotes.
/// </summary>
public sealed class Direct2DSceneRenderer : IDisposable
{
    private readonly ID2D1Factory1 _factory;
    private readonly IDWriteTextFormat _emoteTextFormat;
    private readonly IDWriteTextFormat _hudTextFormat;
    private readonly Direct2DSpriteAtlas _sprites;

    // Shared stroke styles
    private readonly ID2D1StrokeStyle _roundStroke;
    private readonly ID2D1StrokeStyle _ropeStroke;

    // Snowdrift brushes
    private readonly ID2D1SolidColorBrush _driftShadow;
    private readonly ID2D1LinearGradientBrush _driftFill;
    private readonly ID2D1SolidColorBrush _driftRim;
    private readonly ID2D1SolidColorBrush _driftOutline;

    // Hanging fairy light wire & socket brushes
    private readonly ID2D1SolidColorBrush _lightWireBrush;
    private readonly ID2D1SolidColorBrush _lightSocketBrush;

    // Shared companion shadows & outlines
    private readonly ID2D1SolidColorBrush _shadowBrush;
    private readonly ID2D1SolidColorBrush _softOutline;
    private readonly ID2D1SolidColorBrush _whiteBrush;

    // Mochi palette
    private readonly ID2D1SolidColorBrush _shibaFur;
    private readonly ID2D1SolidColorBrush _shibaFurDark;
    private readonly ID2D1SolidColorBrush _shibaCream;
    private readonly ID2D1SolidColorBrush _shibaEarInner;
    private readonly ID2D1SolidColorBrush _noseEyeBrush;
    private readonly ID2D1SolidColorBrush _blushBrush;
    private readonly ID2D1SolidColorBrush _scarfRed;
    private readonly ID2D1SolidColorBrush _scarfStripe;
    private readonly ID2D1SolidColorBrush _umbrellaStick;

    // Starry catgirl & shared accessories palette
    private readonly ID2D1SolidColorBrush _parkaTeal;
    private readonly ID2D1SolidColorBrush _furTrimWhite;
    private readonly ID2D1SolidColorBrush _ropeColor;
    private readonly ID2D1SolidColorBrush _canopyBlue;

    // Snowman & emotes
    private readonly ID2D1SolidColorBrush _snowmanFill;
    private readonly ID2D1SolidColorBrush _snowmanRim;
    private readonly ID2D1SolidColorBrush _carrotOrange;
    private readonly ID2D1SolidColorBrush _twigBrown;
    private readonly ID2D1SolidColorBrush _heartBrush;
    private readonly ID2D1SolidColorBrush _breathBrush;
    private readonly ID2D1SolidColorBrush _sparkleBrush;

    // Snowplow & HUD palette
    private readonly ID2D1SolidColorBrush _plowOrange;
    private readonly ID2D1SolidColorBrush _plowOrangeDark;
    private readonly ID2D1SolidColorBrush _plowChassis;
    private readonly ID2D1SolidColorBrush _plowBlade;
    private readonly ID2D1SolidColorBrush _plowBladeEdge;
    private readonly ID2D1SolidColorBrush _plowWindow;
    private readonly ID2D1SolidColorBrush _plowTire;
    private readonly ID2D1SolidColorBrush _plowRim;
    private readonly ID2D1SolidColorBrush _plowHeadlightBeam;
    private readonly ID2D1SolidColorBrush _plowTailRed;
    private readonly ID2D1SolidColorBrush _plowBeaconAmber;
    private readonly ID2D1SolidColorBrush _hudBgBrush;
    private readonly ID2D1SolidColorBrush _hudBorderBrush;
    private readonly ID2D1SolidColorBrush _hudTextBrush;

    private readonly List<IDisposable> _owned = new(56);

    public Direct2DSceneRenderer(
        ID2D1DeviceContext dc,
        ID2D1Factory1 factory,
        IDWriteTextFormat emoteTextFormat,
        Direct2DSpriteAtlas sprites,
        IDWriteTextFormat? hudTextFormat = null)
    {
        _factory = factory;
        _emoteTextFormat = emoteTextFormat;
        _hudTextFormat = hudTextFormat ?? emoteTextFormat;
        _sprites = sprites;

        _roundStroke = Track(factory.CreateStrokeStyle(new StrokeStyleProperties
        {
            StartCap = CapStyle.Round,
            EndCap = CapStyle.Round,
            LineJoin = LineJoin.Round
        }));

        _ropeStroke = Track(factory.CreateStrokeStyle(
            new StrokeStyleProperties
            {
                StartCap = CapStyle.Round,
                EndCap = CapStyle.Round,
                DashCap = CapStyle.Round,
                DashStyle = DashStyle.Custom
            },
            [3.0f, 2.2f]));

        _driftShadow = Brush(dc, 15, 28, 46, 48);
        _driftRim = Brush(dc, 255, 255, 255, 238);
        _driftOutline = Brush(dc, 130, 162, 196, 92);
        _lightWireBrush = Brush(dc, 36, 50, 61, 220);
        _lightSocketBrush = Brush(dc, 30, 41, 59, 235);

        using var driftStops = dc.CreateGradientStopCollection([
            new GradientStop(0.0f, Rgba(255, 255, 255, 252)),
            new GradientStop(0.58f, Rgba(238, 247, 255, 246)),
            new GradientStop(1.0f, Rgba(208, 228, 246, 238))
        ]);
        _driftFill = Track(dc.CreateLinearGradientBrush(
            new LinearGradientBrushProperties(new Vector2(0, 0), new Vector2(0, 24)),
            driftStops));

        _shadowBrush = Brush(dc, 18, 32, 52, 64);
        _softOutline = Brush(dc, 42, 34, 30, 148);
        _whiteBrush = Brush(dc, 255, 255, 255, 255);

        _shibaFur = Brush(dc, 234, 154, 76, 255);
        _shibaFurDark = Brush(dc, 206, 126, 52, 255);
        _shibaCream = Brush(dc, 255, 245, 228, 255);
        _shibaEarInner = Brush(dc, 246, 198, 174, 255);
        _noseEyeBrush = Brush(dc, 42, 28, 22, 255);
        _blushBrush = Brush(dc, 244, 124, 130, 145);
        _scarfRed = Brush(dc, 220, 66, 74, 255);
        _scarfStripe = Brush(dc, 255, 234, 186, 255);
        _umbrellaStick = Brush(dc, 120, 82, 52, 255);

        _parkaTeal = Brush(dc, 36, 36, 92, 255);        // Starry midnight-navy umbrella dome
        _furTrimWhite = Brush(dc, 244, 250, 255, 255);
        _ropeColor = Brush(dc, 196, 162, 255, 235);     // Glowing lavender starry climbing ribbon
        _canopyBlue = Brush(dc, 152, 114, 248, 255);    // Lavender-violet starry umbrella accent

        _snowmanFill = Brush(dc, 242, 249, 255, 255);
        _snowmanRim = Brush(dc, 128, 162, 196, 145);
        _carrotOrange = Brush(dc, 242, 126, 44, 255);
        _twigBrown = Brush(dc, 118, 82, 54, 255);
        _heartBrush = Brush(dc, 246, 98, 126, 255);
        _breathBrush = Brush(dc, 240, 250, 255, 165);
        _sparkleBrush = Brush(dc, 255, 244, 186, 255);

        _plowOrange = Brush(dc, 245, 158, 11, 255);
        _plowOrangeDark = Brush(dc, 217, 119, 6, 255);
        _plowChassis = Brush(dc, 30, 41, 59, 255);
        _plowBlade = Brush(dc, 226, 232, 240, 255);
        _plowBladeEdge = Brush(dc, 148, 163, 184, 255);
        _plowWindow = Brush(dc, 186, 230, 253, 240);
        _plowTire = Brush(dc, 17, 24, 39, 255);
        _plowRim = Brush(dc, 203, 213, 225, 255);
        _plowHeadlightBeam = Brush(dc, 254, 240, 138, 62);
        _plowTailRed = Brush(dc, 239, 68, 68, 255);
        _plowBeaconAmber = Brush(dc, 251, 191, 36, 255);
        _hudBgBrush = Brush(dc, 15, 23, 42, 208);
        _hudBorderBrush = Brush(dc, 56, 189, 248, 175);
        _hudTextBrush = Brush(dc, 248, 250, 252, 255);
    }

    public void Render(ID2D1DeviceContext dc, SnowWorld world, AppSettings settings)
    {
        if (settings.IsPaused || world.IsPausedByFullscreen)
        {
            return;
        }

        float globalOpacity = (float)settings.SnowOpacity;

        // 1. Far background flakes
        DrawFlakesForLayer(dc, world, settings, targetLayer: 0, globalOpacity);

        // 1.5 Optional hanging fairy lights draped along open windows & taskbar
        if (settings.EnableFairyLights)
        {
            float elapsed = (float)world.ElapsedTime;
            foreach (var kv in world.Surfaces)
            {
                var surface = kv.Value;
                bool showLights = surface.IsTaskbar ? settings.FairyLightsOnTaskbar : settings.FairyLightsOnWindows;
                if (showLights)
                {
                    DrawFairyLights(dc, surface, settings, elapsed);
                }
            }
        }

        // 2. Accumulated snowdrifts on open windows & taskbar
        foreach (var kv in world.Surfaces)
        {
            var surface = kv.Value;
            if (surface.TotalSnowMass > 0.35)
            {
                DrawSnowSurface(dc, surface, globalOpacity);
            }
        }

        // 3. Mini snowmen
        var snowmen = world.Snowmen;
        for (int i = 0; i < snowmen.Count; i++)
        {
            DrawMiniSnowman(dc, snowmen[i]);
        }

        // 4. Companions (Pino & Mochi)
        if (world.IsPrimaryMonitor)
        {
            float compScale = (float)settings.CompanionScale;
            if (settings.EnablePino && world.Pino is not null)
            {
                DrawCompanion(dc, world.Pino, compScale, (float)world.CurrentWindPxPerSec);
            }

            if (settings.EnableMochi && world.Mochi is not null)
            {
                DrawCompanion(dc, world.Mochi, compScale, (float)world.CurrentWindPxPerSec);
            }

            if (world.Snowplow is { IsVisible: true } plow)
            {
                DrawSnowplow(dc, plow, world);
            }
        }

        // 5. Midground snowflakes
        DrawFlakesForLayer(dc, world, settings, targetLayer: 1, globalOpacity);

        // 6. Falling snow chunks
        dc.Transform = Matrix3x2.Identity;
        var chunks = world.Chunks;
        for (int i = 0; i < chunks.Count; i++)
        {
            var c = chunks[i];
            float a = Math.Clamp((float)(c.Alpha * globalOpacity), 0f, 1f);
            if (a <= 0.03f) continue;

            float r = (float)(c.Radius * 1.1);
            var dest = new Vortice.RawRectF((float)c.X - r, (float)c.Y - r, (float)c.X + r, (float)c.Y + r);
            DrawSprite(dc, _sprites.ChunkSprite, dest, a);
        }

        // 7. Sparkle dust, breath puffs, hearts, sleep Zs
        var dust = world.Dust;
        for (int i = 0; i < dust.Count; i++)
        {
            DrawDust(dc, dust[i], globalOpacity);
        }

        // 8. Dreamy foreground bokeh flakes
        DrawFlakesForLayer(dc, world, settings, targetLayer: 2, globalOpacity);
        dc.Transform = Matrix3x2.Identity;
    }

    private void DrawFlakesForLayer(
        ID2D1DeviceContext dc,
        SnowWorld world,
        AppSettings settings,
        byte targetLayer,
        float globalOpacity)
    {
        var flakes = world.ActiveFlakes;
        bool dimActive = settings.DimOverActiveWindow && world.ActiveWindowRect.HasValue;
        var activeRect = world.ActiveWindowRect.GetValueOrDefault();
        bool transformDirty = false;

        dc.Transform = Matrix3x2.Identity;

        for (int i = 0; i < flakes.Length; i++)
        {
            ref readonly var f = ref flakes[i];
            if (f.DepthLayer != targetLayer)
            {
                continue;
            }

            if (f.X < -24 || f.X > world.Width + 24 || f.Y < -24 || f.Y > world.Height + 24)
            {
                continue;
            }

            float alpha = (float)f.Alpha * globalOpacity;
            if (dimActive && activeRect.Contains(f.X, f.Y))
            {
                alpha *= 0.28f;
            }

            if (alpha <= 0.03f)
            {
                continue;
            }

            var sprite = _sprites.GetFlakeSprite(f.SpriteVariant);
            float half = (float)(f.Radius * (f.SpriteVariant is 1 or 2 ? 1.6 : 1.3));
            float fx = (float)f.X;
            float fy = (float)f.Y;
            var dest = new Vortice.RawRectF(fx - half, fy - half, fx + half, fy + half);

            if (f.SpriteVariant is 1 or 2)
            {
                dc.Transform = Matrix3x2.CreateRotation((float)f.Rotation, new Vector2(fx, fy));
                DrawSprite(dc, sprite, dest, alpha);
                transformDirty = true;
            }
            else
            {
                if (transformDirty)
                {
                    dc.Transform = Matrix3x2.Identity;
                    transformDirty = false;
                }

                DrawSprite(dc, sprite, dest, alpha);
            }
        }

        if (transformDirty)
        {
            dc.Transform = Matrix3x2.Identity;
        }
    }

    private void DrawSnowSurface(ID2D1DeviceContext dc, SnowSurface surface, float globalOpacity)
    {
        var heights = surface.Heights;
        var mask = surface.VisibleMask;
        int n = heights.Length;
        if (n < 2)
        {
            return;
        }

        float baseY = (float)(surface.Top + 1.8);
        float left = (float)surface.Left;
        float driftOpacity = Math.Clamp(globalOpacity * 1.04f, 0.25f, 1.0f);

        _driftFill.Opacity = driftOpacity;
        _driftRim.Opacity = driftOpacity;
        _driftOutline.Opacity = driftOpacity;
        _driftShadow.Opacity = driftOpacity;

        int idx = 0;
        while (idx < n)
        {
            while (idx < n && (!mask[idx] || heights[idx] < 0.35f)) idx++;
            if (idx >= n) break;

            int runStart = idx;
            while (idx < n && mask[idx] && heights[idx] >= 0.35f) idx++;
            int runEnd = idx - 1;
            if (runEnd - runStart < 1) continue;

            DrawSnowDriftRun(dc, heights, runStart, runEnd, left, baseY);
        }
    }

    private void DrawSnowDriftRun(
        ID2D1DeviceContext dc,
        ReadOnlySpan<float> heights,
        int startBin,
        int endBin,
        float surfaceLeft,
        float baseY)
    {
        float binSize = (float)SnowSurface.BinSize;
        float startX = surfaceLeft + startBin * binSize;
        float endX = surfaceLeft + (endBin + 1) * binSize;

        float maxH = 2.0f;
        for (int i = startBin; i <= endBin; i++)
        {
            if (heights[i] > maxH) maxH = heights[i];
        }

        using var bodyGeom = _factory.CreatePathGeometry();
        using var rimGeom = _factory.CreatePathGeometry();

        using (var body = bodyGeom.Open())
        using (var rim = rimGeom.Open())
        {
            body.BeginFigure(new Vector2(startX, baseY), FigureBegin.Filled);

            float firstH = SmoothedHeight(heights, startBin, startBin, endBin);
            var pFirst = new Vector2(startX + binSize * 0.5f, baseY - firstH);
            body.AddQuadraticBezier(QSeg(new Vector2(startX, baseY - firstH * 0.65f), pFirst));
            rim.BeginFigure(pFirst, FigureBegin.Hollow);

            var prevPt = pFirst;
            for (int i = startBin + 1; i <= endBin; i++)
            {
                float x = surfaceLeft + (i + 0.5f) * binSize;
                float h = SmoothedHeight(heights, i, startBin, endBin);
                var pt = new Vector2(x, baseY - h);
                var mid = (prevPt + pt) * 0.5f;

                var seg = QSeg(prevPt, mid);
                body.AddQuadraticBezier(seg);
                rim.AddQuadraticBezier(seg);
                prevPt = pt;
            }

            body.AddLine(prevPt);
            rim.AddLine(prevPt);

            float lastH = SmoothedHeight(heights, endBin, startBin, endBin);
            body.AddQuadraticBezier(QSeg(new Vector2(endX, baseY - lastH * 0.65f), new Vector2(endX, baseY)));

            int steps = Math.Clamp((endBin - startBin) / 6, 1, 14);
            float span = endX - startX;
            for (int s = steps - 1; s >= 0; s--)
            {
                float t = (float)s / steps;
                float bx = startX + span * t;
                float wave = s == 0 ? 0f : MathF.Sin(bx * 0.08f) * 1.1f;
                body.AddLine(new Vector2(bx, baseY + wave));
            }

            body.EndFigure(FigureEnd.Closed);
            rim.EndFigure(FigureEnd.Open);
            body.Close();
            rim.Close();
        }

        // 1. Subtle drop shadow below snow lip
        dc.Transform = Matrix3x2.CreateTranslation(0, 1.8f);
        dc.FillGeometry(bodyGeom, _driftShadow);
        dc.Transform = Matrix3x2.Identity;

        // 2. Gradient snow body + delicate outline
        _driftFill.StartPoint = new Vector2(startX, baseY - maxH);
        _driftFill.EndPoint = new Vector2(startX, baseY + 1.5f);
        dc.FillGeometry(bodyGeom, _driftFill);
        dc.DrawGeometry(bodyGeom, _driftOutline, 0.9f, _roundStroke);

        // 3. Glossy specular top frost rim
        dc.DrawGeometry(rimGeom, _driftRim, 1.25f, _roundStroke);
    }

    private static float SmoothedHeight(ReadOnlySpan<float> heights, int i, int minIdx, int maxIdx)
    {
        float center = heights[i];
        float left = i > minIdx ? heights[i - 1] : center * 0.45f;
        float right = i < maxIdx ? heights[i + 1] : center * 0.45f;
        return left * 0.25f + center * 0.5f + right * 0.25f;
    }

    private void DrawCompanion(ID2D1DeviceContext dc, CompanionEntity e, float scale, float windPx)
    {
        dc.Transform = Matrix3x2.Identity;

        // World-space starry climbing/rappelling ribbon + 4-point star hook
        if (e.Kind == CompanionKind.PinoShoveler &&
            e.State is CompanionState.ClimbingUp or CompanionState.Rappelling)
        {
            var anchor = new Vector2((float)e.RopeAnchorX, (float)e.RopeAnchorY);
            dc.DrawLine(anchor, new Vector2((float)e.X, (float)e.Y - 36f * scale), _ropeColor, 1.8f, _ropeStroke);
            DrawFourPointStar(dc, anchor.X, anchor.Y, 5.2f * scale);
        }

        float drawX = (float)e.X;
        float drawY = (float)(e.Y + e.HopOffsetY);

        if (e.State is not (CompanionState.Parachuting or CompanionState.ClimbingUp or CompanionState.Rappelling or CompanionState.Dragged))
        {
            float shadowScale = MathF.Max(0.45f, 1.0f + (float)e.HopOffsetY * 0.025f);
            float shadowRx = e.Kind == CompanionKind.PinoShoveler ? 15.5f : 13.5f;
            dc.FillEllipse(new Ellipse(new Vector2(drawX, (float)e.Y + 0.8f), shadowRx * scale * shadowScale, 3.2f * scale * shadowScale), _shadowBrush);
        }

        float climbRot = (e.Kind == CompanionKind.MochiShiba && e.State == CompanionState.ClimbingUp) ? -0.95f : 0f;
        var baseTransform =
            (climbRot != 0f ? Matrix3x2.CreateRotation(climbRot, new Vector2(0f, -10f)) : Matrix3x2.Identity) *
            Matrix3x2.CreateScale(e.Facing * scale, scale) *
            Matrix3x2.CreateTranslation(drawX, drawY);
        dc.Transform = baseTransform;

        if (e.Kind == CompanionKind.MochiShiba)
        {
            DrawMochi(dc, e, baseTransform, windPx);
        }
        else
        {
            DrawPino(dc, e, baseTransform, windPx);
        }

        dc.Transform = Matrix3x2.Identity;
    }

    private void DrawMochi(ID2D1DeviceContext dc, CompanionEntity e, Matrix3x2 baseXf, float windPx)
    {
        float t = (float)e.AnimTime;

        if (e.State == CompanionState.Parachuting)
        {
            DrawMiniUmbrella(dc, baseXf, _scarfRed, _scarfStripe, -2f, -26f, MathF.Sin(t * 4.5f) * 0.11f);
            dc.Transform = baseXf;
        }

        if (e.State == CompanionState.Napping)
        {
            float breathe = MathF.Sin(t * 2.4f) * 0.7f;
            FillStrokeEllipse(dc, -1f, -7.5f - breathe * 0.4f, 13.0f, 7.6f + breathe * 0.35f, _shibaFur, _softOutline);
            dc.FillEllipse(new Ellipse(new Vector2(2f, -5.0f), 8.2f, 4.3f), _shibaCream);
            FillStrokeEllipse(dc, -11f, -7.0f, 4.8f, 4.0f, _shibaFur, _softOutline);
            dc.FillEllipse(new Ellipse(new Vector2(-10.5f, -6.2f), 2.4f, 2.0f), _shibaCream);
            FillStrokeEllipse(dc, 8.5f, -9.5f, 7.2f, 6.2f, _shibaFur, _softOutline);
            dc.FillEllipse(new Ellipse(new Vector2(10.5f, -7.8f), 4.8f, 3.6f), _shibaCream);
            DrawTriangle(dc, new Vector2(4.2f, -13.5f), new Vector2(6.5f, -19.5f), new Vector2(9.5f, -13.8f), _shibaFur, _softOutline);
            DrawTriangle(dc, new Vector2(9.2f, -13.8f), new Vector2(12.2f, -19.2f), new Vector2(14.0f, -13.2f), _shibaFur, _softOutline);
            dc.DrawLine(new Vector2(8.5f, -9.6f), new Vector2(11.4f, -9.4f), _noseEyeBrush, 1.45f, _roundStroke);
            dc.FillEllipse(new Ellipse(new Vector2(14.5f, -8.2f), 1.6f, 1.2f), _noseEyeBrush);
            dc.FillEllipse(new Ellipse(new Vector2(9.6f, -7.4f), 2.0f, 1.1f), _blushBrush);
            FillStrokeRoundRect(dc, 1.5f, -10.0f, 5.5f, 4.0f, 2f, _scarfRed, null);
            return;
        }

        float shakeX = e.State == CompanionState.ShakingOff ? MathF.Sin(t * 42.0f) * 2.4f : 0f;
        float legSwing = e.State switch
        {
            CompanionState.Walking => MathF.Sin(t * 14.0f) * 4.2f,
            CompanionState.ApproachingClimbEdge => MathF.Sin(t * 20.0f) * 5.0f,
            CompanionState.ClimbingUp => MathF.Sin(t * 24.0f) * 5.0f,
            _ => 0f
        };
        float tailWag = MathF.Sin(t * 9.0f * (float)e.TailWagSpeed) * 2.6f;
        float headTiltRad = (e.State == CompanionState.HoppingToFlake ? -14.0f
            : (e.State == CompanionState.PlayingInSnow ? 12.0f : MathF.Sin(t * 2.2f) * 2.5f)) * (MathF.PI / 180f);

        var bodyXf = Matrix3x2.CreateTranslation(shakeX, 0) * baseXf;
        dc.Transform = bodyXf;

        // Curled fluffy tail
        float tailY = -14.2f + tailWag * 0.45f;
        FillStrokeEllipse(dc, -11.8f, tailY, 4.8f, 4.6f, _shibaFur, _softOutline);
        dc.FillEllipse(new Ellipse(new Vector2(-11.0f, tailY + 0.6f), 2.3f, 2.3f), _shibaCream);

        // Far legs
        FillStrokeRoundRect(dc, -9.2f - legSwing * 0.6f, -8.2f, 4.2f, 8.2f, 2f, _shibaFurDark, _softOutline);
        FillStrokeRoundRect(dc, -9.0f - legSwing * 0.6f, -2.5f, 3.8f, 2.5f, 1.2f, _shibaCream, null);
        FillStrokeRoundRect(dc, 3.2f + legSwing * 0.6f, -8.2f, 4.0f, 8.2f, 2f, _shibaFurDark, _softOutline);

        // Plump torso
        FillStrokeEllipse(dc, -1.5f, -11.2f, 11.4f, 7.2f, _shibaFur, _softOutline);
        dc.FillEllipse(new Ellipse(new Vector2(0.5f, -8.2f), 8.2f, 4.2f), _shibaCream);

        // Near legs
        FillStrokeRoundRect(dc, -6.2f + legSwing * 0.7f, -7.8f, 4.3f, 7.8f, 2f, _shibaFur, _softOutline);
        FillStrokeRoundRect(dc, -6.0f + legSwing * 0.7f, -2.4f, 3.9f, 2.4f, 1.2f, _shibaCream, null);
        FillStrokeRoundRect(dc, 5.0f - legSwing * 0.7f, -7.8f, 4.3f, 7.8f, 2f, _shibaFur, _softOutline);
        FillStrokeRoundRect(dc, 5.2f - legSwing * 0.7f, -2.4f, 3.9f, 2.4f, 1.2f, _shibaCream, null);

        // Fluttering red winter scarf
        float scarfFlutter = MathF.Sin(t * 7.0f) * 1.8f - Math.Clamp(windPx * 0.02f * e.Facing, -4f, 4f);
        using (var scarfGeom = _factory.CreatePathGeometry())
        {
            using (var sink = scarfGeom.Open())
            {
                sink.BeginFigure(new Vector2(4.0f, -14.8f), FigureBegin.Filled);
                sink.AddQuadraticBezier(QSeg(new Vector2(-3.5f, -14.2f + scarfFlutter), new Vector2(-9.5f, -11.5f + scarfFlutter)));
                sink.AddLine(new Vector2(-8.2f, -8.5f + scarfFlutter));
                sink.AddQuadraticBezier(QSeg(new Vector2(-2.5f, -11.0f + scarfFlutter * 0.6f), new Vector2(4.8f, -11.8f)));
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            dc.FillGeometry(scarfGeom, _scarfRed);
            dc.DrawGeometry(scarfGeom, _softOutline, 1.0f, _roundStroke);
        }

        FillStrokeRoundRect(dc, 3.0f, -16.8f, 7.8f, 5.0f, 2.4f, _scarfRed, _softOutline);
        dc.FillRectangle(new Vortice.RawRectF(5.5f, -16.5f, 7.7f, -12.1f), _scarfStripe);

        // Head with expressive tilt
        dc.Transform = Matrix3x2.CreateRotation(headTiltRad, new Vector2(8.5f, -18.0f)) * bodyXf;

        DrawTriangle(dc, new Vector2(10.0f, -23.0f), new Vector2(13.6f, -30.0f), new Vector2(15.2f, -22.2f), _shibaFurDark, _softOutline);
        FillStrokeEllipse(dc, 9.2f, -20.2f, 8.2f, 7.3f, _shibaFur, _softOutline);
        dc.FillEllipse(new Ellipse(new Vector2(11.4f, -17.8f), 6.2f, 4.5f), _shibaCream);
        dc.FillEllipse(new Ellipse(new Vector2(15.2f, -18.2f), 3.6f, 2.8f), _shibaCream);

        DrawTriangle(dc, new Vector2(3.5f, -23.2f), new Vector2(6.6f, -30.8f), new Vector2(10.0f, -23.4f), _shibaFur, _softOutline);
        DrawTriangle(dc, new Vector2(5.0f, -24.0f), new Vector2(6.9f, -28.6f), new Vector2(8.8f, -24.2f), _shibaEarInner, null);

        // Classic Shiba cream eyebrows
        dc.FillEllipse(new Ellipse(new Vector2(9.8f, -23.0f), 1.4f, 0.9f), _shibaCream);
        dc.FillEllipse(new Ellipse(new Vector2(13.6f, -22.8f), 1.3f, 0.85f), _shibaCream);

        if (e.IsBlinking || e.State == CompanionState.GreetingFriend)
        {
            dc.DrawLine(new Vector2(9.2f, -20.4f), new Vector2(11.5f, -20.8f), _noseEyeBrush, 1.45f, _roundStroke);
            dc.DrawLine(new Vector2(13.2f, -20.5f), new Vector2(15.0f, -20.2f), _noseEyeBrush, 1.45f, _roundStroke);
        }
        else
        {
            dc.FillEllipse(new Ellipse(new Vector2(10.3f, -20.4f), 1.45f, 1.55f), _noseEyeBrush);
            dc.FillEllipse(new Ellipse(new Vector2(10.8f, -20.9f), 0.5f, 0.5f), _whiteBrush);
            dc.FillEllipse(new Ellipse(new Vector2(14.3f, -20.2f), 1.25f, 1.4f), _noseEyeBrush);
            dc.FillEllipse(new Ellipse(new Vector2(14.7f, -20.6f), 0.45f, 0.45f), _whiteBrush);
        }

        dc.FillEllipse(new Ellipse(new Vector2(8.6f, -18.1f), 1.9f, 1.15f), _blushBrush);
        dc.FillEllipse(new Ellipse(new Vector2(16.8f, -19.2f), 1.75f, 1.35f), _noseEyeBrush);
    }

    private void DrawPino(ID2D1DeviceContext dc, CompanionEntity e, Matrix3x2 baseXf, float windPx)
    {
        float t = (float)e.AnimTime;

        // Starry midnight-navy & lavender umbrella when gliding/parachuting down safely
        if (e.State == CompanionState.Parachuting)
        {
            float swayRad = MathF.Sin(t * 4.2f) * 0.09f - Math.Clamp(windPx * 0.0005f * e.Facing, -0.10f, 0.10f);
            DrawMiniUmbrella(dc, baseXf, _parkaTeal, _canopyBlue, 0f, -66f, swayRad);
            // Tiny golden star topper on the umbrella!
            dc.Transform = Matrix3x2.CreateRotation(swayRad, new Vector2(0f, -54f)) * baseXf;
            DrawFourPointStar(dc, 0f, -77f, 4.0f);
            dc.Transform = baseXf;
        }

        // Choose crisp chibi pixel-art pose + subtle expressive motion anchored at her shoes (y = 0)
        ID2D1Bitmap1 sprite;
        float tiltRad = 0f;
        float scaleX = 1.0f;
        float scaleY = 1.0f;
        float offsetX = 0f;

        switch (e.State)
        {
            case CompanionState.Walking:
                sprite = ((int)(t * 5.2f) % 2 == 0) ? _sprites.CatgirlWalk : _sprites.CatgirlIdle;
                tiltRad = 0.05f + MathF.Sin(t * 10.4f) * 0.03f;
                break;

            case CompanionState.ApproachingClimbEdge:
                sprite = ((int)(t * 8.5f) % 2 == 0) ? _sprites.CatgirlWalk : _sprites.CatgirlIdle;
                tiltRad = 0.07f + MathF.Sin(t * 14.0f) * 0.04f;
                break;

            case CompanionState.Shoveling:
                float cycle = (t * 2.4f) % 1.0f;
                bool scooping = cycle < 0.68f;
                sprite = scooping ? _sprites.CatgirlShovel : _sprites.CatgirlIdle;
                if (scooping)
                {
                    float scoopT = cycle / 0.68f;
                    tiltRad = MathF.Sin(scoopT * MathF.PI) * 0.08f;
                    offsetX = MathF.Sin(scoopT * MathF.PI) * 3.0f;
                }
                break;

            case CompanionState.GreetingFriend:
            case CompanionState.WarmingHands:
                sprite = _sprites.CatgirlHappy;
                float cheer = MathF.Sin(t * 6.5f);
                tiltRad = cheer * 0.055f;
                scaleY = 1.0f + MathF.Abs(cheer) * 0.035f;
                scaleX = 1.0f - MathF.Abs(cheer) * 0.02f;
                break;

            case CompanionState.BuildingSnowman:
                sprite = ((int)(t * 3.0f) % 2 == 0) ? _sprites.CatgirlHappy : _sprites.CatgirlShovel;
                tiltRad = MathF.Sin(t * 6.0f) * 0.045f;
                break;

            case CompanionState.ClimbingUp:
                sprite = ((int)(t * 10.0f) % 2 == 0) ? _sprites.CatgirlWalk : _sprites.CatgirlHappy;
                tiltRad = MathF.Sin(t * 16.0f) * 0.10f;
                break;

            case CompanionState.Rappelling:
                sprite = _sprites.CatgirlWalk;
                tiltRad = MathF.Sin(t * 7.0f) * 0.08f;
                break;

            case CompanionState.Parachuting:
                sprite = _sprites.CatgirlHappy;
                tiltRad = MathF.Sin(t * 3.8f) * 0.07f;
                break;

            case CompanionState.Dragged:
                sprite = Math.Abs(e.Vx) > 260.0 ? _sprites.CatgirlWalk : _sprites.CatgirlHappy;
                const float dragSpriteSize = 68f;
                dc.Transform = Matrix3x2.CreateRotation((float)e.DragTiltRad, new Vector2(0f, -52f)) * baseXf;
                DrawSprite(
                    dc,
                    sprite,
                    new Vortice.RawRectF(-dragSpriteSize * 0.5f, -dragSpriteSize + 1.5f, dragSpriteSize * 0.5f, 1.5f),
                    1.0f);
                return;

            default:
                sprite = _sprites.CatgirlIdle;
                float breathe = MathF.Sin(t * 2.4f) * 0.018f;
                scaleY = 1.0f + breathe;
                scaleX = 1.0f - breathe * 0.5f;
                break;
        }

        // Draw 68x68 DIP sprite bottom-centered cleanly on her feet (y = 0)
        const float spriteSize = 68f;
        var poseXf =
            Matrix3x2.CreateScale(scaleX, scaleY) *
            Matrix3x2.CreateRotation(tiltRad) *
            Matrix3x2.CreateTranslation(offsetX, 0f) *
            baseXf;

        dc.Transform = poseXf;
        DrawSprite(
            dc,
            sprite,
            new Vortice.RawRectF(-spriteSize * 0.5f, -spriteSize + 1.5f, spriteSize * 0.5f, 1.5f),
            1.0f);
    }

    private void DrawSnowplow(ID2D1DeviceContext dc, SnowplowEntity plow, SnowWorld world)
    {
        float x = (float)plow.X;
        float y = (float)plow.Y;

        dc.Transform = Matrix3x2.Identity;
        dc.FillEllipse(new Ellipse(new Vector2(x + plow.Facing * 2f, y + 0.8f), 34f, 3.6f), _shadowBrush);

        var bodyXf =
            Matrix3x2.CreateRotation((float)plow.BodyPitchRad, new Vector2(0f, -8f)) *
            Matrix3x2.CreateScale(plow.Facing, 1f) *
            Matrix3x2.CreateTranslation(x, y);
        dc.Transform = bodyXf;

        // Soft warm headlight beam cone pointing forward
        DrawTriangle(
            dc,
            new Vector2(21f, -15f),
            new Vector2(68f, -24f),
            new Vector2(68f, -3f),
            _plowHeadlightBeam,
            null);

        // Exhaust stack behind cab
        FillStrokeRoundRect(dc, -16f, -31f, 3.4f, 12f, 1.5f, _plowChassis, _softOutline);
        FillStrokeRoundRect(dc, -17f, -32.5f, 4.4f, 2.2f, 1f, _plowBladeEdge, null);

        // Rear salt spreader / snow hopper box
        FillStrokeRoundRect(dc, -24f, -21f, 18f, 11f, 2.5f, _plowOrangeDark, _softOutline);
        dc.FillRectangle(new Vortice.RawRectF(-22f, -19.5f, -8f, -17.5f), _plowBladeEdge);
        dc.FillRectangle(new Vortice.RawRectF(-25.5f, -17f, -23.5f, -12.5f), _plowTailRed);

        // Truck chassis frame
        FillStrokeRoundRect(dc, -25f, -11.5f, 48f, 5.5f, 2f, _plowChassis, _softOutline);

        // Cab + hood
        using (var cab = _factory.CreatePathGeometry())
        {
            using (var sink = cab.Open())
            {
                sink.BeginFigure(new Vector2(-6f, -11.5f), FigureBegin.Filled);
                sink.AddLine(new Vector2(-6f, -29.5f));
                sink.AddLine(new Vector2(10.5f, -29.5f));
                sink.AddLine(new Vector2(15.5f, -20.5f));
                sink.AddLine(new Vector2(22.5f, -19.5f));
                sink.AddLine(new Vector2(22.5f, -11.5f));
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            dc.FillGeometry(cab, _plowOrange);
            dc.DrawGeometry(cab, _softOutline, 1.05f, _roundStroke);
        }

        // Cab windshield & side window
        using (var win = _factory.CreatePathGeometry())
        {
            using (var sink = win.Open())
            {
                sink.BeginFigure(new Vector2(-3.2f, -20.2f), FigureBegin.Filled);
                sink.AddLine(new Vector2(-3.2f, -27.0f));
                sink.AddLine(new Vector2(9.0f, -27.0f));
                sink.AddLine(new Vector2(12.8f, -20.2f));
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            dc.FillGeometry(win, _plowWindow);
            dc.DrawGeometry(win, _softOutline, 0.9f, _roundStroke);
        }

        // Front headlight lens
        dc.FillEllipse(new Ellipse(new Vector2(21.8f, -15.2f), 2.1f, 2.5f), _plowBeaconAmber);

        // Hydraulic push arm + curved steel front plow blade
        dc.DrawLine(new Vector2(21f, -9f), new Vector2(29f, -9f), _plowChassis, 3.0f, _roundStroke);
        using (var blade = _factory.CreatePathGeometry())
        {
            using (var sink = blade.Open())
            {
                sink.BeginFigure(new Vector2(27.5f, -22.5f), FigureBegin.Filled);
                sink.AddQuadraticBezier(QSeg(new Vector2(36.0f, -12.0f), new Vector2(34.5f, -1.5f)));
                sink.AddLine(new Vector2(29.8f, -1.5f));
                sink.AddQuadraticBezier(QSeg(new Vector2(31.2f, -11.5f), new Vector2(24.0f, -20.5f)));
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            dc.FillGeometry(blade, _plowBlade);
            dc.DrawGeometry(blade, _softOutline, 1.05f, _roundStroke);
        }

        // Caution stripe on plow top lip
        FillStrokeRoundRect(dc, 23.8f, -22.8f, 5.8f, 3.2f, 1f, _plowOrange, _softOutline);

        // Snow pile pushed in front of blade when actively plowing snow
        if (plow.PlowSnowLoad > 0.06)
        {
            float load = (float)Math.Clamp(plow.PlowSnowLoad, 0.0, 1.0);
            FillStrokeEllipse(dc, 34.5f, -4.5f - load * 2.0f, 3.5f + load * 4.5f, 3.2f + load * 3.0f, _snowmanFill, _driftOutline);
        }

        // Rotating front & rear wheels
        DrawPlowWheel(dc, -15.5f, -6.5f, 6.5f, (float)plow.WheelAngle);
        DrawPlowWheel(dc, 12.0f, -6.5f, 6.5f, (float)plow.WheelAngle);

        // Flashing amber roof warning beacon + soft volumetric halo
        float beaconPulse = 0.45f + 0.55f * (0.5f + 0.5f * MathF.Sin((float)plow.BeaconPhase));
        FillStrokeRoundRect(dc, -0.5f, -33.2f, 5.6f, 3.8f, 1.5f, _plowBeaconAmber, _softOutline);
        DrawSprite(dc, _sprites.BulbWarmGold, new Vortice.RawRectF(-13f, -48f, 18f, -17f), beaconPulse * 0.85f);

        // Compact driving controls pill above truck (fades softly after 4.5s, hides once Exiting)
        if (plow.State is SnowplowState.Entering or SnowplowState.Driving)
        {
            dc.Transform = Matrix3x2.Identity;
            float pillAlpha = plow.HintTimer < 4.5
                ? 0.94f
                : Math.Max(0.42f, 0.94f - (float)(plow.HintTimer - 4.5) * 0.25f);

            const float pillW = 148f;
            const float pillH = 21f;
            float pillX = Math.Clamp(x - pillW * 0.5f, 8f, Math.Max(8f, (float)world.Width - pillW - 8f));
            float pillY = Math.Max(6f, y - 62f);

            _hudBgBrush.Opacity = pillAlpha;
            _hudBorderBrush.Opacity = pillAlpha;
            _hudTextBrush.Opacity = pillAlpha;
            FillStrokeRoundRect(dc, pillX, pillY, pillW, pillH, 9f, _hudBgBrush, _hudBorderBrush);
            dc.DrawText("A / D 驾驶 · Esc 退出", _hudTextFormat, new Vortice.RawRectF(pillX, pillY, pillX + pillW, pillY + pillH), _hudTextBrush);
            _hudBgBrush.Opacity = 1f;
            _hudBorderBrush.Opacity = 1f;
            _hudTextBrush.Opacity = 1f;
        }

        dc.Transform = Matrix3x2.Identity;
    }

    private void DrawPlowWheel(ID2D1DeviceContext dc, float cx, float cy, float r, float angleRad)
    {
        dc.FillEllipse(new Ellipse(new Vector2(cx, cy), r, r), _plowTire);
        dc.FillEllipse(new Ellipse(new Vector2(cx, cy), r * 0.52f, r * 0.52f), _plowRim);
        float dx = MathF.Cos(angleRad) * r * 0.48f;
        float dy = MathF.Sin(angleRad) * r * 0.48f;
        dc.DrawLine(new Vector2(cx - dx, cy - dy), new Vector2(cx + dx, cy + dy), _plowChassis, 1.3f, _roundStroke);
        dc.DrawLine(new Vector2(cx - dy, cy + dx), new Vector2(cx + dy, cy - dx), _plowChassis, 1.3f, _roundStroke);
    }

    private void DrawMiniUmbrella(
        ID2D1DeviceContext dc,
        Matrix3x2 baseXf,
        ID2D1SolidColorBrush mainColor,
        ID2D1SolidColorBrush stripeColor,
        float cx,
        float cy,
        float tiltRad)
    {
        dc.Transform = Matrix3x2.CreateRotation(tiltRad, new Vector2(cx, cy + 12f)) * baseXf;
        dc.DrawLine(new Vector2(cx, cy - 2f), new Vector2(cx, cy + 16f), _umbrellaStick, 1.6f, _roundStroke);

        using (var dome = _factory.CreatePathGeometry())
        {
            using (var sink = dome.Open())
            {
                sink.BeginFigure(new Vector2(cx - 15f, cy + 2f), FigureBegin.Filled);
                sink.AddQuadraticBezier(QSeg(new Vector2(cx, cy - 16f), new Vector2(cx + 15f, cy + 2f)));
                sink.AddQuadraticBezier(QSeg(new Vector2(cx + 8f, cy - 1f), new Vector2(cx, cy + 2f)));
                sink.AddQuadraticBezier(QSeg(new Vector2(cx - 8f, cy - 1f), new Vector2(cx - 15f, cy + 2f)));
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            dc.FillGeometry(dome, mainColor);
            dc.DrawGeometry(dome, _softOutline, 1.0f, _roundStroke);
        }

        using (var stripe = _factory.CreatePathGeometry())
        {
            using (var sink = stripe.Open())
            {
                sink.BeginFigure(new Vector2(cx - 5f, cy + 1f), FigureBegin.Filled);
                sink.AddQuadraticBezier(QSeg(new Vector2(cx, cy - 14f), new Vector2(cx + 5f, cy + 1f)));
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            dc.FillGeometry(stripe, stripeColor);
        }
    }

    private void DrawMiniSnowman(ID2D1DeviceContext dc, MiniSnowman sm)
    {
        float p = (float)Math.Clamp(sm.BuildProgress, 0.08, 1.0);
        float s = (float)sm.Scale * p;
        dc.Transform = Matrix3x2.CreateScale(sm.FacingRight ? s : -s, s) * Matrix3x2.CreateTranslation((float)sm.WorldX, (float)sm.BaseY);

        dc.FillEllipse(new Ellipse(new Vector2(0, 0.5f), 10.5f, 2.5f), _shadowBrush);
        FillStrokeEllipse(dc, 0, -8.5f, 9.2f, 8.2f, _snowmanFill, _snowmanRim);
        dc.DrawLine(new Vector2(-8.0f, -10.5f), new Vector2(-14.5f, -14.8f), _twigBrown, 1.3f, _roundStroke);
        dc.DrawLine(new Vector2(8.0f, -10.5f), new Vector2(14.5f, -15.2f), _twigBrown, 1.3f, _roundStroke);
        dc.FillEllipse(new Ellipse(new Vector2(1.2f, -10.0f), 1.0f, 1.0f), _noseEyeBrush);
        dc.FillEllipse(new Ellipse(new Vector2(1.2f, -6.5f), 1.0f, 1.0f), _noseEyeBrush);

        if (p > 0.45f)
        {
            FillStrokeEllipse(dc, 0, -20.5f, 6.4f, 6.0f, _snowmanFill, _snowmanRim);
            FillStrokeRoundRect(dc, -5.5f, -15.8f, 11.0f, 2.8f, 1.2f, _scarfRed, null);
            FillStrokeRoundRect(dc, 2.2f, -14.5f, 2.6f, 5.2f, 1.0f, _scarfRed, null);
            dc.FillEllipse(new Ellipse(new Vector2(-1.5f, -21.8f), 0.95f, 0.95f), _noseEyeBrush);
            dc.FillEllipse(new Ellipse(new Vector2(2.8f, -21.8f), 0.95f, 0.95f), _noseEyeBrush);
            DrawTriangle(dc, new Vector2(1.2f, -20.6f), new Vector2(7.6f, -19.6f), new Vector2(1.2f, -19.0f), _carrotOrange, null);
        }

        dc.Transform = Matrix3x2.Identity;
    }

    private void DrawDust(ID2D1DeviceContext dc, in SparkleDust d, float globalOpacity)
    {
        float alpha = Math.Clamp((float)d.Alpha * globalOpacity, 0f, 1f);
        if (alpha <= 0.03f)
        {
            return;
        }

        float x = (float)d.X;
        float y = (float)d.Y;
        float sz = (float)d.Size;

        switch (d.Kind)
        {
            case DustKind.SnowSpray:
                _furTrimWhite.Opacity = alpha;
                dc.FillEllipse(new Ellipse(new Vector2(x, y), sz, sz), _furTrimWhite);
                _furTrimWhite.Opacity = 1f;
                break;

            case DustKind.BreathPuff:
                _breathBrush.Opacity = alpha;
                dc.FillEllipse(new Ellipse(new Vector2(x, y), sz, sz * 0.78f), _breathBrush);
                _breathBrush.Opacity = 1f;
                break;

            case DustKind.HeartEmote:
                _heartBrush.Opacity = alpha;
                DrawHeart(dc, x, y, sz * 0.55f);
                _heartBrush.Opacity = 1f;
                break;

            case DustKind.SparkleStar:
                _sparkleBrush.Opacity = alpha;
                DrawFourPointStar(dc, x, y, sz * 1.15f);
                _sparkleBrush.Opacity = 1f;
                break;

            case DustKind.SleepZ:
                _furTrimWhite.Opacity = alpha;
                dc.DrawText("z", _emoteTextFormat, new Vortice.RawRectF(x - 5, y - 9, x + 12, y + 10), _furTrimWhite);
                _furTrimWhite.Opacity = 1f;
                break;
        }
    }

    private void DrawHeart(ID2D1DeviceContext dc, float cx, float cy, float r)
    {
        using var g = _factory.CreatePathGeometry();
        using (var sink = g.Open())
        {
            sink.BeginFigure(new Vector2(cx, cy + r * 0.9f), FigureBegin.Filled);
            sink.AddBezier(new BezierSegment(new Vector2(cx - r * 1.3f, cy + r * 0.1f), new Vector2(cx - r * 1.2f, cy - r), new Vector2(cx, cy - r * 0.35f)));
            sink.AddBezier(new BezierSegment(new Vector2(cx + r * 1.2f, cy - r), new Vector2(cx + r * 1.3f, cy + r * 0.1f), new Vector2(cx, cy + r * 0.9f)));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        dc.FillGeometry(g, _heartBrush);
    }

    private void DrawFourPointStar(ID2D1DeviceContext dc, float cx, float cy, float r)
    {
        using var g = _factory.CreatePathGeometry();
        using (var sink = g.Open())
        {
            sink.BeginFigure(new Vector2(cx, cy - r), FigureBegin.Filled);
            sink.AddQuadraticBezier(QSeg(new Vector2(cx, cy), new Vector2(cx + r, cy)));
            sink.AddQuadraticBezier(QSeg(new Vector2(cx, cy), new Vector2(cx, cy + r)));
            sink.AddQuadraticBezier(QSeg(new Vector2(cx, cy), new Vector2(cx - r, cy)));
            sink.AddQuadraticBezier(QSeg(new Vector2(cx, cy), new Vector2(cx, cy - r)));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        dc.FillGeometry(g, _sparkleBrush);
    }

    private void DrawTriangle(ID2D1DeviceContext dc, Vector2 p1, Vector2 p2, Vector2 p3, ID2D1Brush fill, ID2D1Brush? stroke)
    {
        using var g = _factory.CreatePathGeometry();
        using (var sink = g.Open())
        {
            sink.BeginFigure(p1, FigureBegin.Filled);
            sink.AddLine(p2);
            sink.AddLine(p3);
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        dc.FillGeometry(g, fill);
        if (stroke is not null)
        {
            dc.DrawGeometry(g, stroke, 1.05f, _roundStroke);
        }
    }

    private void FillStrokeEllipse(ID2D1DeviceContext dc, float cx, float cy, float rx, float ry, ID2D1Brush fill, ID2D1Brush? stroke)
    {
        var e = new Ellipse(new Vector2(cx, cy), rx, ry);
        dc.FillEllipse(e, fill);
        if (stroke is not null)
        {
            dc.DrawEllipse(e, stroke, 1.05f);
        }
    }

    private void FillStrokeRoundRect(ID2D1DeviceContext dc, float x, float y, float w, float h, float r, ID2D1Brush fill, ID2D1Brush? stroke)
    {
        var rr = new RoundedRectangle(new Vortice.RawRectF(x, y, x + w, y + h), r, r);
        dc.FillRoundedRectangle(rr, fill);
        if (stroke is not null)
        {
            dc.DrawRoundedRectangle(rr, stroke, 1.05f);
        }
    }

    private ID2D1SolidColorBrush Brush(ID2D1DeviceContext dc, byte r, byte g, byte b, byte a) =>
        Track(dc.CreateSolidColorBrush(Rgba(r, g, b, a)));

    private void DrawFairyLights(ID2D1DeviceContext dc, SnowSurface surface, AppSettings settings, float elapsed)
    {
        var spans = surface.VisibleSpans;
        if (spans.Count == 0)
        {
            return;
        }

        var palette = _sprites.GetBulbPalette(settings.FairyLightStyle);
        float brightness = (float)settings.FairyLightBrightness;
        float anchorY = (float)surface.Top + 1.0f;
        float droop = surface.IsTaskbar ? 6.5f : 8.5f;
        float inset = surface.IsTaskbar ? 4.0f : 10.0f;
        float swayX = surface.IsTaskbar ? 0f : Math.Clamp((float)surface.VelocityX * 0.008f, -3.5f, 3.5f);
        int surfaceSeed = unchecked((int)(surface.SurfaceId ^ (surface.SurfaceId >> 32)));

        dc.Transform = Matrix3x2.Identity;

        for (int s = 0; s < spans.Count; s++)
        {
            var span = spans[s];
            if (span.Length < 56.0)
            {
                continue;
            }

            float x0 = (float)span.Start + inset;
            float x1 = (float)span.End - inset;
            float totalW = x1 - x0;
            if (totalW < 36.0f)
            {
                continue;
            }

            int swagCount = Math.Max(1, (int)MathF.Round(totalW / 135f));
            float swagW = totalW / swagCount;
            int bulbsPerSwag = Math.Max(2, (int)MathF.Round(swagW / 30f));

            for (int g = 0; g < swagCount; g++)
            {
                float sx0 = x0 + g * swagW;
                float sx1 = sx0 + swagW;

                // Draw catenary cord with 8 lightweight line segments (zero PathGeometry allocation)
                const int wireSegs = 8;
                var prev = new Vector2(sx0, anchorY);
                for (int w = 1; w <= wireSegs; w++)
                {
                    float t = (float)w / wireSegs;
                    float wx = sx0 + swagW * t + swayX * 4f * t * (1f - t);
                    float wy = anchorY + 4f * droop * t * (1f - t);
                    var curr = new Vector2(wx, wy);
                    dc.DrawLine(prev, curr, _lightWireBrush, 1.35f, _roundStroke);
                    prev = curr;
                }

                // Draw evenly spaced hanging bulbs along the swag
                for (int b = 0; b < bulbsPerSwag; b++)
                {
                    float t = (b + 0.5f) / bulbsPerSwag;
                    float bx = sx0 + swagW * t + swayX * 4f * t * (1f - t);
                    float by = anchorY + 4f * droop * t * (1f - t);

                    // Stable color & twinkle phase anchored to local position along this surface
                    int stableIdx = Math.Max(0, (int)Math.Round((bx - (float)surface.Left) / 28.0));
                    int bulbHash = Math.Abs(unchecked(surfaceSeed * 397 ^ stableIdx * 31));
                    var bulbSprite = palette[bulbHash % palette.Length];

                    // Tiny dark lamp socket cap
                    dc.FillRectangle(new Vortice.RawRectF(bx - 1.7f, by - 0.5f, bx + 1.7f, by + 2.5f), _lightSocketBrush);

                    float speed = 1.8f + (bulbHash % 5) * 0.35f;
                    float phase = (bulbHash % 17) * 0.43f;
                    float twinkle = 0.68f + 0.32f * MathF.Sin(elapsed * speed + phase);
                    float alpha = Math.Clamp(twinkle * brightness, 0.1f, 1.0f);

                    var dest = new Vortice.RawRectF(bx - 13f, by + 4.5f - 13f, bx + 13f, by + 4.5f + 13f);
                    DrawSprite(dc, bulbSprite, dest, alpha);
                }
            }
        }
    }

    internal static void DrawSprite(ID2D1DeviceContext dc, ID2D1Bitmap1 sprite, Vortice.RawRectF dest, float opacity)
    {
        var sz = sprite.Size;
        dc.DrawBitmap(
            sprite,
            destinationRectangle: new Rect(dest.Left, dest.Top, dest.Right - dest.Left, dest.Bottom - dest.Top),
            opacity: opacity,
            interpolationMode: BitmapInterpolationMode.Linear,
            sourceRectangle: new Rect(0, 0, sz.Width, sz.Height));
    }

    private static QuadraticBezierSegment QSeg(Vector2 p1, Vector2 p2) =>
        new() { Point1 = p1, Point2 = p2 };

    private static Color4 Rgba(byte r, byte g, byte b, byte a) =>
        new(r / 255f, g / 255f, b / 255f, a / 255f);

    private T Track<T>(T item) where T : IDisposable
    {
        _owned.Add(item);
        return item;
    }

    public void Dispose()
    {
        for (int i = _owned.Count - 1; i >= 0; i--)
        {
            _owned[i].Dispose();
        }
        _owned.Clear();
    }
}

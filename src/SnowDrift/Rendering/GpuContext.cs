using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DirectWrite;
using Vortice.DXGI;

namespace SnowDrift.Rendering;

/// <summary>
/// Shared GPU graphics pipeline (D3D11 + DXGI + Direct2D1 + DirectComposition + DirectWrite).
/// Eliminates WPF layered-window CPU readbacks and composites directly on the GPU via DWM.
/// </summary>
public sealed class GpuContext : IDisposable
{
    public ID3D11Device D3DDevice { get; }
    public ID3D11DeviceContext D3DContext { get; }
    public IDXGIDevice DxgiDevice { get; }
    public IDXGIFactory2 DxgiFactory { get; }
    public ID2D1Factory1 D2DFactory { get; }
    public ID2D1Device D2DDevice { get; }
    public IDCompositionDevice? DCompDevice { get; }
    public IDWriteFactory DWriteFactory { get; }
    public IDWriteTextFormat EmoteTextFormat { get; }
    public IDWriteTextFormat HudTextFormat { get; }
    public bool IsWarpFallback { get; }

    public GpuContext(bool allowDirectComposition = true)
    {
        Vortice.Direct3D.FeatureLevel[] levels =
        [
            Vortice.Direct3D.FeatureLevel.Level_11_1,
            Vortice.Direct3D.FeatureLevel.Level_11_0,
            Vortice.Direct3D.FeatureLevel.Level_10_1,
            Vortice.Direct3D.FeatureLevel.Level_10_0
        ];

        ID3D11Device device;

        try
        {
            device = D3D11.D3D11CreateDevice(
                DriverType.Hardware,
                DeviceCreationFlags.BgraSupport,
                levels);
        }
        catch
        {
            IsWarpFallback = true;
            device = D3D11.D3D11CreateDevice(
                DriverType.Warp,
                DeviceCreationFlags.BgraSupport,
                levels);
        }

        D3DDevice = device;
        D3DContext = device.ImmediateContext;
        DxgiDevice = D3DDevice.QueryInterface<IDXGIDevice>();

        using var adapter = DxgiDevice.GetAdapter();
        DxgiFactory = adapter.GetParent<IDXGIFactory2>();

        D2DFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>(Vortice.Direct2D1.FactoryType.MultiThreaded);
        D2DDevice = D2DFactory.CreateDevice(DxgiDevice);

        if (allowDirectComposition)
        {
            try
            {
                DCompDevice = DComp.DCompositionCreateDevice<IDCompositionDevice>(DxgiDevice);
            }
            catch
            {
                DCompDevice = null;
            }
        }

        DWriteFactory = DWrite.DWriteCreateFactory<IDWriteFactory>();
        EmoteTextFormat = DWriteFactory.CreateTextFormat("Segoe UI", FontWeight.Bold, FontStyle.Normal, 11.5f);
        HudTextFormat = DWriteFactory.CreateTextFormat("Microsoft YaHei UI", FontWeight.SemiBold, FontStyle.Normal, 10.5f);
        HudTextFormat.TextAlignment = TextAlignment.Center;
        HudTextFormat.ParagraphAlignment = ParagraphAlignment.Center;
    }

    public IDXGISwapChain1 CreateCompositionSwapChain(int pixelWidth, int pixelHeight)
    {
        var desc = new SwapChainDescription1
        {
            Width = (uint)Math.Max(1, pixelWidth),
            Height = (uint)Math.Max(1, pixelHeight),
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied,
            Flags = SwapChainFlags.None
        };

        return DxgiFactory.CreateSwapChainForComposition(DxgiDevice, desc);
    }

    public ID2D1Bitmap1 CreateRenderTargetBitmap(ID2D1DeviceContext d2dContext, IDXGISwapChain1 swapChain, double dpiScaleX, double dpiScaleY)
    {
        using var surface = swapChain.GetBuffer<IDXGISurface>(0);
        var props = new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            (float)(96.0 * dpiScaleX),
            (float)(96.0 * dpiScaleY),
            BitmapOptions.Target | BitmapOptions.CannotDraw);

        return d2dContext.CreateBitmapFromDxgiSurface(surface, props);
    }

    public void Dispose()
    {
        HudTextFormat.Dispose();
        EmoteTextFormat.Dispose();
        DWriteFactory.Dispose();
        DCompDevice?.Dispose();
        D2DDevice.Dispose();
        D2DFactory.Dispose();
        DxgiFactory.Dispose();
        DxgiDevice.Dispose();
        D3DContext.Dispose();
        D3DDevice.Dispose();
    }
}

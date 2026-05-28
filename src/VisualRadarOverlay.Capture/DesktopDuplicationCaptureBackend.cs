using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace VisualRadarOverlay.Capture;

internal sealed class DesktopDuplicationCaptureBackend : IFrameCaptureBackend
{
    private static readonly FeatureLevel[] FeatureLevels =
    [
        FeatureLevel.Level_11_1,
        FeatureLevel.Level_11_0,
        FeatureLevel.Level_10_1,
        FeatureLevel.Level_10_0,
    ];

    private readonly IDXGIFactory1 _factory;
    private readonly IDXGIAdapter1 _adapter;
    private readonly IDXGIOutput _output;
    private readonly IDXGIOutput1 _output1;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGIOutputDuplication _duplication;
    private readonly ID3D11Texture2D _stagingTexture;

    private DesktopDuplicationCaptureBackend(
        IDXGIFactory1 factory,
        IDXGIAdapter1 adapter,
        IDXGIOutput output,
        IDXGIOutput1 output1,
        ID3D11Device device,
        ID3D11DeviceContext context,
        IDXGIOutputDuplication duplication,
        ID3D11Texture2D stagingTexture,
        string description,
        int width,
        int height)
    {
        _factory = factory;
        _adapter = adapter;
        _output = output;
        _output1 = output1;
        _device = device;
        _context = context;
        _duplication = duplication;
        _stagingTexture = stagingTexture;
        Description = description;
        Width = width;
        Height = height;
    }

    public string BackendName => "dxgi-dda";

    public string Description { get; }

    public bool IsFallback => false;

    public int Width { get; }

    public int Height { get; }

    public static DesktopDuplicationCaptureBackend CreatePrimaryOutput()
    {
        var candidate = EnumeratePrimaryCandidate();
        return Create(candidate.AdapterIndex, candidate.OutputIndex);
    }

    public void Dispose()
    {
        _stagingTexture.Dispose();
        _duplication.Dispose();
        _context.Dispose();
        _device.Dispose();
        _output1.Dispose();
        _output.Dispose();
        _adapter.Dispose();
        _factory.Dispose();
    }

    public bool TryCapture(CaptureFrame frame, int timeoutMilliseconds)
    {
        ValidateFrame(frame);

        IDXGIResource? desktopResource = null;
        var frameAcquired = false;

        try
        {
            var result = _duplication.AcquireNextFrame((uint)Math.Max(0, timeoutMilliseconds), out _, out desktopResource);

            if (result.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code)
            {
                return false;
            }

            if (result.Failure)
            {
                throw CreateCaptureException(result, "Failed to acquire the next duplicated desktop frame.");
            }

            frameAcquired = true;

            using var desktopTexture = desktopResource!.QueryInterface<ID3D11Texture2D>();
            _context.CopyResource(_stagingTexture, desktopTexture);

            var mapped = _context.Map(_stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                CopyMappedSurface(frame, mapped.DataPointer, (int)mapped.RowPitch);
            }
            finally
            {
                _context.Unmap(_stagingTexture, 0);
            }

            return true;
        }
        finally
        {
            desktopResource?.Dispose();

            if (frameAcquired)
            {
                _duplication.ReleaseFrame();
            }
        }
    }

    private static DesktopDuplicationCaptureBackend Create(int adapterIndex, int outputIndex)
    {
        var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        factory.EnumAdapters1((uint)adapterIndex, out var adapter).CheckError();
        adapter.EnumOutputs((uint)outputIndex, out var output).CheckError();

        try
        {
            var adapterDescription = adapter.Description1;
            var outputDescription = output.Description;
            var output1 = output.QueryInterface<IDXGIOutput1>();

            D3D11.D3D11CreateDevice(
                adapter,
                DriverType.Unknown,
                DeviceCreationFlags.BgraSupport,
                FeatureLevels,
                out var device,
                out var featureLevel,
                out var context).CheckError();

            try
            {
                var duplication = output1.DuplicateOutput(device);
                var duplicationDescription = duplication.Description;
                var width = (int)duplicationDescription.ModeDescription.Width;
                var height = (int)duplicationDescription.ModeDescription.Height;

                var stagingDescription = new Texture2DDescription(
                    duplicationDescription.ModeDescription.Format,
                    (uint)width,
                    (uint)height,
                    1,
                    1,
                    BindFlags.None,
                    ResourceUsage.Staging,
                    CpuAccessFlags.Read,
                    1,
                    0,
                    ResourceOptionFlags.None);

                var stagingTexture = device.CreateTexture2D(in stagingDescription);
                var description = $"{adapterDescription.Description.Trim()} {outputDescription.DeviceName.Trim()} {width}x{height} {featureLevel}";

                return new DesktopDuplicationCaptureBackend(
                    factory,
                    adapter,
                    output,
                    output1,
                    device,
                    context,
                    duplication,
                    stagingTexture,
                    description,
                    width,
                    height);
            }
            catch
            {
                context.Dispose();
                device.Dispose();
                output1.Dispose();
                throw;
            }
        }
        catch
        {
            output.Dispose();
            adapter.Dispose();
            factory.Dispose();
            throw;
        }
    }

    private static CaptureBackendException CreateCaptureException(Result result, string message)
    {
        if (result.Code == Vortice.DXGI.ResultCode.AccessLost.Code || result.Code == Vortice.DXGI.ResultCode.ModeChangeInProgress.Code)
        {
            return new CaptureBackendLostException($"{message} {result.Description}");
        }

        return new CaptureBackendException($"{message} {result.Description}");
    }

    private static DesktopOutputCandidate EnumeratePrimaryCandidate()
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

        DesktopOutputCandidate? fallbackCandidate = null;

        for (var adapterIndex = 0u; ; adapterIndex++)
        {
            var adapterResult = factory.EnumAdapters1(adapterIndex, out var adapter);
            if (adapterResult.Code == Vortice.DXGI.ResultCode.NotFound.Code)
            {
                break;
            }

            adapterResult.CheckError();

            using (adapter)
            {
                var adapterDescription = adapter.Description1;

                for (var outputIndex = 0u; ; outputIndex++)
                {
                    var outputResult = adapter.EnumOutputs(outputIndex, out var output);
                    if (outputResult.Code == Vortice.DXGI.ResultCode.NotFound.Code)
                    {
                        break;
                    }

                    outputResult.CheckError();

                    using (output)
                    {
                        var outputDescription = output.Description;
                        if (!(bool)outputDescription.AttachedToDesktop)
                        {
                            continue;
                        }

                        var desktopRect = outputDescription.DesktopCoordinates;
                        var containsOrigin =
                            desktopRect.Left <= 0 &&
                            desktopRect.Right > 0 &&
                            desktopRect.Top <= 0 &&
                            desktopRect.Bottom > 0;

                        var candidate = new DesktopOutputCandidate(
                            (int)adapterIndex,
                            (int)outputIndex,
                            containsOrigin,
                            $"{adapterDescription.Description.Trim()} {outputDescription.DeviceName.Trim()}");

                        if (containsOrigin)
                        {
                            return candidate;
                        }

                        fallbackCandidate ??= candidate;
                    }
                }
            }
        }

        return fallbackCandidate ?? throw new CaptureBackendException("No attached DXGI output was found for desktop duplication.");
    }

    private static void CopyMappedSurface(CaptureFrame frame, nint sourcePointer, int sourceRowPitch)
    {
        for (var row = 0; row < frame.Height; row++)
        {
            var sourceRow = sourcePointer + (row * sourceRowPitch);
            Marshal.Copy(sourceRow, frame.Buffer, row * frame.Stride, frame.Stride);
        }
    }

    private void ValidateFrame(CaptureFrame frame)
    {
        if (frame.Width != Width || frame.Height != Height)
        {
            throw new CaptureBackendException(
                $"Capture frame shape mismatch. Backend={Width}x{Height}, frame={frame.Width}x{frame.Height}.");
        }
    }

    private readonly record struct DesktopOutputCandidate(int AdapterIndex, int OutputIndex, bool IsPrimary, string Description);
}

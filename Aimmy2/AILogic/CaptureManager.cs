using Microsoft.ML.OnnxRuntime;
using Microsoft.Win32.SafeHandles;
using Aimmy2.Class;
using Aimmy2.AILogic;
using Other;
using SharpGen.Runtime;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using LogLevel = Other.LogManager.LogLevel;

namespace AILogic
{
    internal class CaptureManager : IDisposable
    {
        #region Variables

        private string _currentCaptureMethod = ""; // Track current method
        private bool _directXFailedPermanently = false; // Track if DirectX failed with unsupported error

        // Capturing
        private Bitmap? screenCaptureBitmap;

        private Bitmap? directXBitmap;
        private ID3D11Device? _dxDevice;
        private readonly AutoResetEvent _copyReady = new(false);
        private IDXGIDevice2? _eventDevice;
        private IDXGIOutputDuplication? _deskDuplication;
        private ID3D11Texture2D? _stagingTex;
        internal Vortice.Luid? AdapterLuid { get; private set; }
        private ID3D11Device5? _device5;
        private ID3D11DeviceContext4? _context4;
        private ID3D11Texture2D? _sharedTexture;
        private ID3D11Fence? _sharedFence;
        private DirectMlGpuContext? _boundContext;
        private int _sharedSize;
        private ulong _sharedFenceValue;
        internal string? GpuCaptureFailure { get; private set; }

        // Frame caching for DirectX
        private Rectangle _cachedFrameBounds;

        private long _slowestReadbackTicks;
        internal string? SlowestReadback { get; private set; }
        internal Rectangle CapturedPixels { get; private set; }
        internal long LastCaptureTimestamp { get; private set; }
        internal long LastObservationTimestamp { get; private set; }
        private static long ObservationTime(long present, long acquired) =>
            present > 0 && present <= acquired ? present : acquired;

        // Display change handling
        private readonly object _displayLock = new();

        private int _displayChangesPending;
        private DisplaySnapshot? _captureDisplay;

        // Performance tracking
        private int _consecutiveFailures = 0;

        private const int MAX_CONSECUTIVE_FAILURES = 5;

        #endregion Variables

        #region Handlers

        public CaptureManager()
        {
            // Subscribe to display changes FIRST
            DisplayManager.DisplayChanged += OnDisplayChanged;
        }

        private void OnDisplayChanged(object? sender, DisplayChangedEventArgs e)
        {
            Interlocked.Exchange(ref _displayChangesPending, 1);
            LogManager.Log(LogLevel.Info, "Display change detected. DirectX resources will be reinitialized.");
        }

        public bool HandlePendingDisplayChanges(DisplaySnapshot display)
        {
            bool pending = Interlocked.Exchange(ref _displayChangesPending, 0) != 0;
            bool changed = _captureDisplay != null && _captureDisplay != display;
            _captureDisplay = display;
            if (!pending && !changed) return false;
            _consecutiveFailures = 0;
            DisposeDxgiResources();
            return true;
        }

        #endregion Handlers

        #region DirectX

        internal static (IDXGIAdapter1, IDXGIOutput1) FindDisplayOutput(DisplaySnapshot? snapshot = null)
        {
            var display = (snapshot ?? DisplayManager.Current).Monitor ?? throw new InvalidOperationException("No current display.");
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            // Prefer the monitor identity. Use the flattened output index only if no identity matches.
            foreach (bool useIndex in new[] { false, true })
            {
                int index = 0;
                for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
                {
                    using (adapter)
                    {
                        for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++, index++)
                        {
                            using (output)
                            {
                                var desc = output.Description;
                                var rect = desc.DesktopCoordinates;
                                var bounds = new System.Windows.Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
                                if (useIndex ? index != display.Index :
                                    desc.DeviceName.TrimEnd('\0') != display.DeviceName?.TrimEnd('\0') && bounds != display.Bounds)
                                    continue;

                                var selectedOutput = output.QueryInterface<IDXGIOutput1>();
                                try { return (adapter.QueryInterface<IDXGIAdapter1>(), selectedOutput); }
                                catch { selectedOutput.Dispose(); throw; }
                            }
                        }
                    }
                }
            }
            throw new InvalidOperationException("No suitable display output found for DirectX capture.");
        }

        public void InitializeDxgiDuplication(DisplaySnapshot? display = null)
        {
            DisposeDxgiResources();
            try
            {
                _captureDisplay = display ?? DisplayManager.Current;
                var (targetAdapter, targetOutput1) = FindDisplayOutput(_captureDisplay);
                using var ownedAdapter = targetAdapter;
                using var ownedOutput = targetOutput1;
                FeatureLevel[] featureLevels = {
                    FeatureLevel.Level_12_2, // 50 series support
                    FeatureLevel.Level_12_1,
                    FeatureLevel.Level_12_0,
                    FeatureLevel.Level_11_1,
                    FeatureLevel.Level_11_0,
                    FeatureLevel.Level_10_1,
                    FeatureLevel.Level_10_0,
                    FeatureLevel.Level_9_3,
                    FeatureLevel.Level_9_2,
                    FeatureLevel.Level_9_1
                };

                // Create D3D11 device
                var result = D3D11.D3D11CreateDevice(
                    targetAdapter,
                    DriverType.Unknown,
                    DeviceCreationFlags.None,
                    featureLevels,
                    out _dxDevice);

                if (result.Failure || _dxDevice == null)
                {
                    result = D3D11.D3D11CreateDevice(
                      targetAdapter,
                      DriverType.Unknown,
                      DeviceCreationFlags.None,
                      null,
                      out _dxDevice);

                    if (result.Failure || _dxDevice == null)
                    {
                        LogManager.Log(LogLevel.Error, $"Failed to create D3D11 device: {result}", true, 6000);
                        throw new Exception($"Failed to create D3D11 device: {result}");
                    }
                }

                // Create desktop duplication
                _eventDevice = _dxDevice.QueryInterface<IDXGIDevice2>();
                _deskDuplication = targetOutput1.DuplicateOutput(_dxDevice);
                AdapterLuid = targetAdapter.Description1.Luid;
                _currentCaptureMethod = "DirectX";
                _consecutiveFailures = 0; //reset on success

                LogManager.Log(LogLevel.Info, "DirectX Desktop Duplication initialized successfully.");
            }
            catch (SharpGenException ex) when (ex.ResultCode == Vortice.DXGI.ResultCode.Unsupported || ex.HResult == unchecked((int)0x887A0004))
            {
                LogManager.Log(LogLevel.Error, $"DirectX Desktop Duplication not supported on this system: {ex.Message}", true, 6000);
                _directXFailedPermanently = true;
                DisposeDxgiResources();

                AimSettings.ScreenCaptureMethod = "GDI+";
                _currentCaptureMethod = "GDI+";

                LogManager.Log(LogLevel.Error, "DirectX Desktop Duplication not supported on this system. Switched to GDI+ capture.", true, 6000);
            }
            catch (Exception ex)
            {
                LogManager.Log(LogLevel.Error, $"Failed to initialize DirectX Desktop Duplication: {ex.Message}", true, 6000);
                DisposeDxgiResources();
                throw;
            }
        }

        internal void PrepareDirectX(int size)
        {
            if (AimSettings.ScreenCaptureMethod != "DirectX" || _directXFailedPermanently) return;
            InitializeDxgiDuplication();
            if (_deskDuplication == null) return;
            EnsureReadbackBuffers(size, size);
            _currentCaptureMethod = "DirectX";
        }

        private void BindGpuCapture(DirectMlGpuContext context, int size)
        {
            if (AdapterLuid != context.AdapterLuid)
                throw new NotSupportedException("The capture and DirectML adapters have different LUIDs.");
            if (_boundContext == context && _sharedSize == size) return;

            ReleaseGpuCapture();
            _device5 = _dxDevice!.QueryInterface<ID3D11Device5>();
            _context4 = _dxDevice.ImmediateContext.QueryInterface<ID3D11DeviceContext4>();
            _sharedTexture = _device5.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)size, Height = (uint)size, MipLevels = 1, ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0),
                Usage = ResourceUsage.Default, BindFlags = BindFlags.ShaderResource,
                MiscFlags = ResourceOptionFlags.Shared | ResourceOptionFlags.SharedNTHandle
            });
            _sharedFence = _device5.CreateFence(0, FenceFlags.Shared);
            using var dxgiTexture = _sharedTexture.QueryInterface<IDXGIResource1>();
            using var textureHandle = new SafeFileHandle(dxgiTexture.CreateSharedHandle(null,
                Vortice.DXGI.SharedResourceFlags.Read | Vortice.DXGI.SharedResourceFlags.Write, null), true);
            using var fenceHandle = new SafeFileHandle(_sharedFence.CreateSharedHandle(null, null), true);
            context.BindSharedResources(textureHandle.DangerousGetHandle(), fenceHandle.DangerousGetHandle());
            _boundContext = context;
            _sharedSize = size;
        }

        internal bool TryCaptureToGpu(FrameContext context, Rectangle detectionBox, int imageSize, DirectMlGpuContext gpuContext,
            bool isFp16, out Rectangle capturedBox)
        {
            capturedBox = detectionBox;
            GpuCaptureFailure = null;
            try
            {
                if (PrepareCaptureMethod(context) != "DirectX") return false;
                if (_deskDuplication == null) InitializeDxgiDuplication(context.Display);
                if (_deskDuplication == null) return false;
            }
            catch
            {
                Interlocked.Exchange(ref _displayChangesPending, 1);
                return false;
            }

            try
            {
                BindGpuCapture(gpuContext, imageSize);
                var display = context.Display.PixelBounds;
                var (visible, destination) = CaptureTargetSelector.VisibleRegion(detectionBox, display);
                if (visible.Width <= 0 || visible.Height <= 0) return false;
                var result = _deskDuplication.AcquireNextFrame(1, out var frameInfo, out var desktopResource);
                if (result == Vortice.DXGI.ResultCode.WaitTimeout) return false;
                if (result.Failure)
                {
                    Interlocked.Exchange(ref _displayChangesPending, 1);
                    return false;
                }

                long capturedAt = Stopwatch.GetTimestamp();
                ulong copyDone = checked(_sharedFenceValue + 1);
                try
                {
                    using (desktopResource)
                    {
                        if (frameInfo.LastPresentTime == 0 && frameInfo.LastMouseUpdateTime != 0) return false;
                        using var screen = desktopResource.QueryInterface<ID3D11Texture2D>();
                        var box = new Box(visible.Left - display.Left, visible.Top - display.Top, 0,
                            visible.Right - display.Left, visible.Bottom - display.Top, 1);
                        if (_sharedFenceValue != 0) _context4!.Wait(_sharedFence!, _sharedFenceValue);
                        _context4!.CopySubresourceRegion(_sharedTexture!, 0, (uint)destination.X, (uint)destination.Y, 0, screen, 0, box);
                        _context4.Signal(_sharedFence!, copyDone);
                        _context4.Flush();
                    }
                }
                finally { _deskDuplication.ReleaseFrame(); }

                gpuContext.EnqueuePreprocess(copyDone, imageSize, visible, destination, context.Settings.ThirdPersonSupport, isFp16);
                _sharedFenceValue = copyDone + 1;
                CapturedPixels = new Rectangle(destination, visible.Size);
                LastCaptureTimestamp = capturedAt;
                LastObservationTimestamp = ObservationTime(frameInfo.LastPresentTime, capturedAt);
                return true;
            }
            catch (Exception ex)
            {
                GpuCaptureFailure = ex.Message;
                ReleaseGpuCapture();
                return false;
            }
        }

        private void ReleaseGpuCapture()
        {
            try { _boundContext?.ReleaseSharedResources(); }
            // A removed D3D12 device cannot drain. The context still releases its views.
            catch (SharpGenException ex) { LogManager.Log(LogLevel.Warning, $"GPU capture teardown: {ex.Message}"); }
            finally
            {
                _boundContext = null;
                _sharedTexture?.Dispose();
                _sharedTexture = null;
                _sharedFence?.Dispose();
                _sharedFence = null;
                _context4?.Dispose();
                _context4 = null;
                _device5?.Dispose();
                _device5 = null;
                _sharedSize = 0;
                _sharedFenceValue = 0;
            }
        }

        [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(directXBitmap), nameof(_stagingTex))]
        private void EnsureReadbackBuffers(int width, int height)
        {
            if (directXBitmap != null && directXBitmap.Width == width && directXBitmap.Height == height && _stagingTex != null) return;
            var texture = _dxDevice!.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new(1, 0),
                Usage = ResourceUsage.Staging,
                CPUAccessFlags = CpuAccessFlags.Read,
                BindFlags = BindFlags.None
            });
            Bitmap bitmap;
            try { bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb); }
            catch { texture.Dispose(); throw; }

            _stagingTex?.Dispose();
            directXBitmap?.Dispose();
            _stagingTex = texture;
            directXBitmap = bitmap;
            _cachedFrameBounds = Rectangle.Empty;
        }

        private bool DirectX(FrameContext context, Rectangle detectionBox, Array? inputBuffer, bool allowStaleCache, out Rectangle capturedBox)
        {
            capturedBox = detectionBox;
            int w = detectionBox.Width;
            int h = detectionBox.Height;
            bool frameAcquired = false;
            IDXGIResource? desktopResource = null;

            try
            {
                // Check if we need to reinitialize
                if (_dxDevice == null || _dxDevice.ImmediateContext == null || _deskDuplication == null)
                {
                    InitializeDxgiDuplication(context.Display);
                    if (_dxDevice == null || _dxDevice.ImmediateContext == null || _deskDuplication == null)
                    {
                        Interlocked.Exchange(ref _displayChangesPending, 1);
                        return HasCachedFrame(detectionBox, allowStaleCache);
                    }
                }

                if (_pendingReadback.HasValue) return FinishReadback(context.Settings.ThirdPersonSupport, detectionBox, inputBuffer, out capturedBox);
                EnsureReadbackBuffers(w, h);

                long acquireStart = Stopwatch.GetTimestamp();
                int timeout = _consecutiveFailures > 0 ? 5 : 1;
                var result = _deskDuplication!.AcquireNextFrame((uint)timeout, out var frameInfo, out desktopResource);

                if (result == Vortice.DXGI.ResultCode.WaitTimeout)
                {
                    // No new frame available - this is normal
                    _consecutiveFailures = 0; // Reset failure counter
                    return HasCachedFrame(detectionBox, allowStaleCache);
                }
                else if (result == Vortice.DXGI.ResultCode.DeviceRemoved || result == Vortice.DXGI.ResultCode.AccessLost)
                { // Device lost - need to reinitialize
                    _consecutiveFailures++;

                    if (_consecutiveFailures >= MAX_CONSECUTIVE_FAILURES)
                        Interlocked.Exchange(ref _displayChangesPending, 1);

                    return HasCachedFrame(detectionBox, allowStaleCache);
                }
                else if (result != Result.Ok)
                {
                    // Other error
                    _consecutiveFailures++;
                    return HasCachedFrame(detectionBox, allowStaleCache);
                }

                long capturedAt = Stopwatch.GetTimestamp();
                frameAcquired = true;
                if (frameInfo.LastPresentTime == 0 && frameInfo.LastMouseUpdateTime != 0)
                    return HasCachedFrame(detectionBox, allowStaleCache);

                using (var screenTexture = desktopResource.QueryInterface<ID3D11Texture2D>())
                {
                    #region Display Bounds

                    var display = context.Display.PixelBounds;
                    var (visible, destination) = CaptureTargetSelector.VisibleRegion(detectionBox, display);
                    if (visible.Width > 0 && visible.Height > 0)
                    {
                        var box = new Box(visible.Left - display.Left, visible.Top - display.Top, 0,
                            visible.Right - display.Left, visible.Bottom - display.Top, 1);

                        _dxDevice.ImmediateContext.CopySubresourceRegion(
                               _stagingTex, 0,
                               (uint)destination.X,
                               (uint)destination.Y,
                               0,
                               screenTexture, 0, box);
                    }
                    else
                    {
                        LogManager.Log(LogLevel.Warning, "No visible region to copy from DirectX capture.", true, 3000);
                        return HasCachedFrame(detectionBox, allowStaleCache);
                    }

                    #endregion Display Bounds

                    _dxDevice.ImmediateContext.Flush();
                    _pendingReadback = new(detectionBox, visible, destination, acquireStart, capturedAt, ObservationTime(frameInfo.LastPresentTime, capturedAt));
                    _mapTicks = _submitTicks = _waitTicks = 0;
                }
                desktopResource.Dispose();
                desktopResource = null;
                frameAcquired = false;
                _deskDuplication.ReleaseFrame();
                return FinishReadback(context.Settings.ThirdPersonSupport, detectionBox, inputBuffer, out capturedBox);
            }
            catch (Exception e)
            {
                LogManager.Log(LogLevel.Error, $"DirectX capture error: {e.Message}");

                if (++_consecutiveFailures >= MAX_CONSECUTIVE_FAILURES)
                    Interlocked.Exchange(ref _displayChangesPending, 1);

                return HasCachedFrame(detectionBox, allowStaleCache);
            }
            finally
            {
                desktopResource?.Dispose();
                try
                {
                    if (frameAcquired && _deskDuplication != null)
                    {
                        _deskDuplication.ReleaseFrame();
                    }
                }
                catch { }
            }
        }

        private readonly record struct PendingReadback(Rectangle Crop, Rectangle Visible, System.Drawing.Point Destination,
            long AcquireStart, long CapturedAt, long ObservedAt);
        private PendingReadback? _pendingReadback;
        private bool _waitingForCopy;
        private long _mapTicks, _submitTicks, _waitTicks;
        private int _deferredReads, _movedCrops, _expiredReads;
        internal string ReadbackCounts => $"Deferred GPU map calls: {_deferredReads}, discarded for changed crop: {_movedCrops}, discarded for age: {_expiredReads}";

        private bool DeferReadback(long capturedAt)
        {
            if (Stopwatch.GetElapsedTime(capturedAt).TotalSeconds >= 1)
                Interlocked.Exchange(ref _displayChangesPending, 1);
            _deferredReads++;
            return false;
        }

        private unsafe bool FinishReadback(bool thirdPersonSupport, Rectangle requestedCrop, Array? inputBuffer, out Rectangle capturedBox)
        {
            var (detectionBox, visible, destination, acquireStart, capturedAt, observedAt) = _pendingReadback!.Value;
            capturedBox = detectionBox;
            var context = _dxDevice!.ImmediateContext;
            var texture = _stagingTex!;
            // Some drivers begin system-memory transfer on the first Map. Probe before
            // queuing the completion event so that transfer is covered by the wait.
            long attemptStart = Stopwatch.GetTimestamp();
            MappedSubresource map;
            Result result;
            while (true)
            {
                long phaseStart = Stopwatch.GetTimestamp();
                result = context.Map(texture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.DoNotWait, out map);
                _mapTicks += Stopwatch.GetTimestamp() - phaseStart;
                if (result != Vortice.DXGI.ResultCode.WasStillDrawing) break;

                // A completion event can precede CPU visibility of the staging texture.
                // Retry within the original budget instead of restarting the entire AI loop.
                if (Stopwatch.GetElapsedTime(attemptStart).TotalMilliseconds >= 4)
                    return DeferReadback(capturedAt);

                if (!_waitingForCopy)
                {
                    phaseStart = Stopwatch.GetTimestamp();
                    _copyReady.Reset();
                    _eventDevice!.EnqueueSetEvent(_copyReady.SafeWaitHandle.DangerousGetHandle());
                    context.Flush();
                    _submitTicks += Stopwatch.GetTimestamp() - phaseStart;
                    _waitingForCopy = true;
                }

                phaseStart = Stopwatch.GetTimestamp();
                int remainingMs = 4 - (int)Math.Ceiling(Stopwatch.GetElapsedTime(attemptStart, phaseStart).TotalMilliseconds);
                if (remainingMs <= 0) return DeferReadback(capturedAt);
                bool ready = _copyReady.WaitOne(remainingMs);
                _waitTicks += Stopwatch.GetTimestamp() - phaseStart;
                if (!ready) return DeferReadback(capturedAt);
                _waitingForCopy = false;
            }
            _waitingForCopy = false;
            _pendingReadback = null;
            result.CheckError();

            if (requestedCrop.Size != detectionBox.Size || Stopwatch.GetElapsedTime(capturedAt).TotalMilliseconds > 50)
            {
                context.Unmap(texture, 0);
                if (requestedCrop.Size != detectionBox.Size) _movedCrops++;
                else _expiredReads++;
                return false;
            }
            long mappedAt = Stopwatch.GetTimestamp();
            _cachedFrameBounds = Rectangle.Empty;
            try
            {
                if (inputBuffer is Float16[] halves)
                    MathUtil.BgraToHalfArrayInPlace((byte*)map.DataPointer, (int)map.RowPitch, visible,
                        destination, thirdPersonSupport, halves, detectionBox.Width);
                else if (inputBuffer is float[] floats)
                    MathUtil.BgraToFloatArrayInPlace((byte*)map.DataPointer, (int)map.RowPitch, visible,
                        destination, thirdPersonSupport, floats, detectionBox.Width);
                else
                    CopyToBitmap(thirdPersonSupport, map, detectionBox, visible, destination);
            }
            finally
            {
                context.Unmap(texture, 0);
            }
            if (inputBuffer == null) _cachedFrameBounds = detectionBox;
            _consecutiveFailures = 0;
            long end = Stopwatch.GetTimestamp();
            if (end - acquireStart > _slowestReadbackTicks)
            {
                _slowestReadbackTicks = end - acquireStart;
                SlowestReadback = $"Slowest successful DirectX readback: acquire {Stopwatch.GetElapsedTime(acquireStart, capturedAt).TotalMilliseconds:F2} ms, " +
                    $"submit to ready (including deferred time) {Stopwatch.GetElapsedTime(capturedAt, mappedAt).TotalMilliseconds:F2} ms " +
                    $"(Map {Stopwatch.GetElapsedTime(0, _mapTicks).TotalMilliseconds:F2} ms, " +
                    $"submit {Stopwatch.GetElapsedTime(0, _submitTicks).TotalMilliseconds:F2} ms, " +
                    $"event wait {Stopwatch.GetElapsedTime(0, _waitTicks).TotalMilliseconds:F2} ms), " +
                    $"pixel processing and unmap {Stopwatch.GetElapsedTime(mappedAt, end).TotalMilliseconds:F2} ms";
            }
            CapturedPixels = new Rectangle(destination, visible.Size);
            LastObservationTimestamp = observedAt;
            LastCaptureTimestamp = capturedAt;
            return true;
        }

        private void CopyToBitmap(bool thirdPersonSupport, MappedSubresource map, Rectangle detectionBox, Rectangle visible, System.Drawing.Point destination)
        {
            int w = detectionBox.Width, h = detectionBox.Height;
            var boundsRect = new Rectangle(0, 0, w, h);
            BitmapData? mapDest = null;

            try
            {
                mapDest = directXBitmap!.LockBits(boundsRect, ImageLockMode.WriteOnly, directXBitmap!.PixelFormat);
                unsafe
                {
                    byte* src = (byte*)map.DataPointer;
                    byte* dst = (byte*)mapDest.Scan0;
                    int srcStride = (int)map.RowPitch;
                    int dstStride = mapDest.Stride;

                    int left = destination.X;
                    int top = destination.Y;
                    int bytes = visible.Width * 4;
                    bool padded = left != 0 || top != 0 || bytes != w * 4 || visible.Height != h;
                    if (!padded && srcStride == bytes && dstStride == bytes)
                    {
                        long length = (long)bytes * h;
                        Buffer.MemoryCopy(src, dst, length, length);
                    }
                    else
                    {
                        for (int y = 0; y < h; y++)
                        {
                            if (padded) new Span<byte>(dst, w * 4).Clear();
                            if (y >= top && y < top + visible.Height)
                                Buffer.MemoryCopy(src + left * 4, dst + left * 4, bytes, bytes);
                            src += srcStride;
                            dst += dstStride;
                        }
                    }

                    if (thirdPersonSupport) // a mask basically
                    {
                        int width = w / 2;
                        int height = h / 2;
                        int startY = h - height;

                        byte* basePtr = (byte*)mapDest.Scan0;
                        for (int y = startY; y < h; y++)
                        {
                            byte* rowPtr = basePtr + (y * dstStride);
                            for (int x = 0; x < width; x++)
                            {
                                int pixelOffset = x * 4;
                                // Pixel layout: [B, G, R, A]
                                rowPtr[pixelOffset + 0] = 0;   // Blue -> 0
                                rowPtr[pixelOffset + 1] = 0;   // Green -> 0
                                rowPtr[pixelOffset + 2] = 0;   // Red -> 0
                                rowPtr[pixelOffset + 3] = 255; // Alpha -> 255 (opaque)
                            }
                        }
                    }
                }
            }
            finally
            {
                if (mapDest != null) directXBitmap!.UnlockBits(mapDest);
            }
        }

        #region Frame Caching

        private bool HasCachedFrame(Rectangle detectionBox, bool allowStaleCache)
        {
            // Only the performance helper may repeat a frame to measure inference throughput.
            return allowStaleCache && directXBitmap != null && detectionBox == _cachedFrameBounds;
        }

        #endregion Frame Caching

        #endregion DirectX

        #region GDI

        private Bitmap GDIScreen(FrameContext context, Rectangle detectionBox)
        {
            if (_dxDevice != null || _deskDuplication != null)
            {
                DisposeDxgiResources();
            }

            if (screenCaptureBitmap == null || screenCaptureBitmap.Width != detectionBox.Width || screenCaptureBitmap.Height != detectionBox.Height)
            {
                screenCaptureBitmap?.Dispose();
                screenCaptureBitmap = new Bitmap(detectionBox.Width, detectionBox.Height, PixelFormat.Format32bppArgb);
            }

            try
            {
                using (var g = Graphics.FromImage(screenCaptureBitmap))
                {
                    var (visible, destination) = CaptureTargetSelector.VisibleRegion(detectionBox, context.Display.PixelBounds);
                    CapturedPixels = new Rectangle(destination, visible.Size);
                    if (visible.Size != detectionBox.Size) g.Clear(System.Drawing.Color.Black);
                    if (visible.Width > 0 && visible.Height > 0)
                        g.CopyFromScreen(visible.Location, destination, visible.Size, CopyPixelOperation.SourceCopy);

                    if (context.Settings.ThirdPersonSupport)
                    {
                        int width = screenCaptureBitmap.Width / 2;
                        int height = screenCaptureBitmap.Height / 2;
                        int startY = screenCaptureBitmap.Height - height;

                        using var brush = new SolidBrush(System.Drawing.Color.Black);
                        g.FillRectangle(brush, 0, startY, width, height);
                    }
                }

                LastCaptureTimestamp = LastObservationTimestamp = Stopwatch.GetTimestamp();
                return screenCaptureBitmap;
            }
            catch (Exception ex)
            {
                LogManager.Log(LogLevel.Error, $"GDI+ screen capture failed: {ex.Message}");
                throw;
            }
        }

        #endregion GDI

        // The inference gate serializes borrowers. Export takes its own copy before queuing work.
        internal Bitmap? BorrowFrame(FrameContext context, Rectangle detectionBox, out Rectangle capturedBox, bool allowStaleCache = false)
        {
            capturedBox = detectionBox;
            if (PrepareCaptureMethod(context) == "DirectX")
                return DirectX(context, detectionBox, null, allowStaleCache, out capturedBox) ? directXBitmap : null;
            return GDIScreen(context, detectionBox);
        }

        internal bool TryCaptureToTensor(FrameContext context, Rectangle detectionBox, float[] inputBuffer, int imageSize, out Rectangle capturedBox) =>
            TryCaptureToTensorCore(context, detectionBox, inputBuffer, imageSize, out capturedBox);

        internal bool TryCaptureToTensor(FrameContext context, Rectangle detectionBox, Float16[] inputBuffer, int imageSize, out Rectangle capturedBox) =>
            TryCaptureToTensorCore(context, detectionBox, inputBuffer, imageSize, out capturedBox);

        private bool TryCaptureToTensorCore(FrameContext context, Rectangle detectionBox, Array inputBuffer, int imageSize, out Rectangle capturedBox)
        {
            capturedBox = detectionBox;
            if (detectionBox.Width != imageSize || detectionBox.Height != imageSize ||
                inputBuffer.Length != checked(3 * imageSize * imageSize))
                throw new ArgumentException("Capture bounds and input tensor dimensions must match.");
            return PrepareCaptureMethod(context) == "DirectX" && DirectX(context, detectionBox, inputBuffer, false, out capturedBox);
        }

        private string PrepareCaptureMethod(FrameContext context)
        {
            string selectedMethod = context.Settings.ScreenCaptureMethod;

            // If DirectX failed permanently, force GDI+
            if (_directXFailedPermanently && selectedMethod == "DirectX")
            {
                AimSettings.ScreenCaptureMethod = "GDI+";
                selectedMethod = "GDI+";
                _currentCaptureMethod = "GDI+";
            }

            // Handle method switch
            if (selectedMethod != _currentCaptureMethod)
            {
                // Dispose bitmap when switching methods
                screenCaptureBitmap?.Dispose();
                screenCaptureBitmap = null;

                directXBitmap?.Dispose();
                directXBitmap = null;
                _cachedFrameBounds = Rectangle.Empty;

                _currentCaptureMethod = selectedMethod;

                // Dispose DX resources when switching to GDI
                if (selectedMethod == "GDI+")
                {
                    DisposeDxgiResources();
                }
                else
                {
                    InitializeDxgiDuplication(context.Display);
                }
            }

            return _currentCaptureMethod;
        }

        #region dispose

        public void DisposeDxgiResources()
        {
            lock (_displayLock)
            {
                try
                {
                    AdapterLuid = null;
                    ReleaseGpuCapture();
                    // Try to release any pending frame
                    if (_deskDuplication != null)
                    {
                        try
                        {
                            _deskDuplication.ReleaseFrame();
                        }
                        catch { }
                    }

                    _deskDuplication?.Dispose();
                    _stagingTex?.Dispose();
                    _eventDevice?.Dispose();
                    _eventDevice = null;
                    _dxDevice?.Dispose();
                    directXBitmap?.Dispose();

                    _waitingForCopy = false;
                    _pendingReadback = null;
                    _deskDuplication = null;
                    _stagingTex = null;
                    _dxDevice = null;
                    directXBitmap = null;
                    _cachedFrameBounds = Rectangle.Empty;

                    // Small delay to ensure resources are fully released
                    //System.Threading.Thread.Sleep(50);
                }
                catch (Exception ex)
                {
                    LogManager.Log(LogLevel.Error, $"Error disposing DXGI resources: {ex.Message}");
                }
            }
        }

        public void Dispose()
        {
            DisplayManager.DisplayChanged -= OnDisplayChanged;
            DisposeDxgiResources();
            _copyReady.Dispose();
            screenCaptureBitmap?.Dispose();
        }

        #endregion dispose
    }
}

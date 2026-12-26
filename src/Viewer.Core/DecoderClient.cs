using System.ComponentModel;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Viewer.Core;

public sealed class DecoderClient : IDisposable
{
    private readonly TimeSpan _timeLimit, _rawTimeLimit;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly object _gate = new();
    private Process? _process;
    private SafeFileHandle? _job;
    private bool _disposed;
    public int? ProcessId { get { lock (_gate) return _process?.Id; } }

    public DecoderClient(TimeSpan? timeLimit = null)
    {
        _timeLimit = timeLimit ?? TimeSpan.FromSeconds(15);
        _rawTimeLimit = timeLimit ?? TimeSpan.FromSeconds(45);
        if (_timeLimit <= TimeSpan.Zero || _timeLimit > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(timeLimit));
    }

    public Task<Frame> ReadAsync(FileStamp file, int index, int edge, CancellationToken token = default, bool includeHdr = false, int archiveIndex = -1) =>
        ReadMappedAsync(file, index, edge, CopyFrame, token, includeHdr, archiveIndex);

    public Task<Frame> ReadPdfAsync(BookSource source, int page, int edge, CancellationToken token = default) =>
        ReadMappedAsync(source.File, page, edge, CopyFrame, token, archiveIndex: source.Entry, pdf: true);

    public Task<Frame> ReadEpubImageAsync(BookSource source, int image, int edge, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(image);
        return ReadMappedAsync(source.File, 0, edge, CopyFrame, token, archiveIndex: source.Entry, epubImage: image);
    }

    private static Frame CopyFrame(DecodeReply reply, MemoryMappedViewAccessor view)
    {
        int len = PixelLimits.Length(reply.Width, reply.Height);
        var pixels = GC.AllocateUninitializedArray<byte>(len);
        if (view.ReadArray(0, pixels, 0, len) != len) throw new IOException("불완전한 프레임입니다.");
        return new Frame(reply.Info!, reply.Width, reply.Height, reply.Delay, pixels, reply.CopyScRgb(view));
    }

    // The projection must take its own copy before returning. The worker is
    // acknowledged as soon as the view closes, even if navigation cancelled it.
    public Task<T> ReadMappedAsync<T>(FileStamp file, int index, int edge,
        Func<DecodeReply, MemoryMappedViewAccessor, T> project, CancellationToken token = default, bool includeHdr = false,
        int archiveIndex = -1, bool pdf = false, int epubImage = -1) where T : class =>
        Task.Run(async () =>
        {
            await _turn.WaitAsync(token).ConfigureAwait(false);
            bool outstanding = false;
            try
            {
                token.ThrowIfCancellationRequested();
                bool raw = MediaLibrary.IsRaw(file.Path);
                var process = Start(raw);
                var request = new DecodeRequest(file.Path, index, edge, Guid.NewGuid().ToString("N"), file.Size, file.WriteTime,
                    includeHdr, archiveIndex, pdf, epubImage);
                using var timeout = new CancellationTokenSource(raw ? _rawTimeLimit : _timeLimit);
                // Reuse a warm worker on short key repeats. Bound the wait for
                // a superseded decode if the codec is still busy after 150 ms.
                using var superseded = token.Register(() => timeout.CancelAfter(150));
                outstanding = true;
                // Anonymous pipe reads can block in a synchronous OS call. Race
                // the entire I/O task against the deadline, then close the job.
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request)).WaitAsync(timeout.Token);
                var json = await process.StandardOutput.ReadLineAsync().WaitAsync(timeout.Token);
                if (json == null || json.Length > 8192) throw new IOException("잘못된 디코더 응답입니다.");
                var reply = JsonSerializer.Deserialize<DecodeReply>(json) ?? throw new IOException();
                if (reply.Error != null)
                {
                    outstanding = false;
                    throw new InvalidDataException(reply.Error);
                }
                if (reply.Info == null || reply.Info.Count is <= 0 or > PixelLimits.MaxFrames || index >= reply.Info.Count)
                    throw new IOException("잘못된 프레임 정보입니다.");
                PixelLimits.Length(reply.Info.Width, reply.Info.Height);
                int len = reply.MappingLength(includeHdr);
                T? result = null;
                // Even an obsolete reply must be acknowledged to release the mapping.
                if (!token.IsCancellationRequested)
                {
                    using var map = MemoryMappedFile.OpenExisting("Local\\MoaView-" + request.Exchange, MemoryMappedFileRights.Read);
                    using var view = map.CreateViewAccessor(0, len, MemoryMappedFileAccess.Read);
                    result = project(reply, view);
                }
                await process.StandardInput.WriteLineAsync("ok").WaitAsync(timeout.Token);
                outstanding = false;
                token.ThrowIfCancellationRequested();
                return result!;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException(pdf ? "PDF 페이지를 여는 시간이 너무 깁니다." : "이미지를 여는 시간이 너무 깁니다.");
            }
            catch (Exception ex) when (ex is IOException or Win32Exception or JsonException or InvalidOperationException)
            {
                Reset();
                throw new IOException("사진 처리기를 시작하거나 계속 실행할 수 없습니다.", ex);
            }
            finally
            {
                // A child awaiting an acknowledgement cannot serve a new request.
                if (outstanding) Reset();
                _turn.Release();
            }
        }, token);

    private Process Start(bool raw)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_process is { HasExited: false } childProcess)
            {
                // A prior sensor render can leave large managed arenas committed
                // after its pixels have been released. Native LibRaw allocations
                // cannot trigger a GC. Start the next RAW with headroom inside the
                // same 1536 MiB job limit (1152 MiB codec budget plus workspace).
                if (!raw) return childProcess;
                childProcess.Refresh();
                if (childProcess.PrivateMemorySize64 < 256L * 1024 * 1024) return childProcess;
            }
            Reset();
            string exe = Path.Combine(AppContext.BaseDirectory, "decoder", "MoaView.DecodeHost.exe");
            if (!File.Exists(exe)) exe = Path.Combine(AppContext.BaseDirectory, "MoaView.DecodeHost.exe");
            var child = Process.Start(new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = new UTF8Encoding(false)
            }) ?? throw new IOException();
            try { _job = ProcessJob.Attach(child); }
            catch
            {
                if (!child.HasExited) child.Kill();
                child.Dispose();
                throw;
            }
            _process = child;
            return child;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _job?.Dispose();
            _job = null;
            _process?.Dispose();
            _process = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Reset();
        }
    }
}

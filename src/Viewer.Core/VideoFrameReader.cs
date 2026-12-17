using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Viewer.Core;

// Only manual frame steps use this boundary. The host reads a single local file,
// returns the selected frame as BGRA, then exits. Time is in microseconds.
public sealed record VideoFrame(long TimeUs, int Width, int Height, double Aspect, byte[] Pixels);

public static class VideoFrameReader
{
    public const int SampleWidth = 64, SampleHeight = 36;
    private const long MaxTimeUs = 864000000000;
    private const string Unsupported = "이 영상은 프레임 단위로 이동할 수 없습니다.";

    public static Task<VideoFrame> ReadAsync(string path, long anchorUs, int delta, byte[]? sample, TimeSpan timeLimit,
        CancellationToken token) =>
        Task.Run(async () =>
        {
            if (MediaLibrary.LocalPath(path) is not string local || delta is < -4096 or > 4096 ||
                anchorUs is < 0 or > MaxTimeUs || sample != null && sample.Length != SampleWidth * SampleHeight * 4)
                throw new InvalidDataException(Unsupported);
            string exe = PlaybackComponents.Reader;
            if (!File.Exists(exe)) throw new InvalidDataException("프레임 이동 구성 요소를 찾을 수 없습니다.");
            var start = new ProcessStartInfo(exe)
            {
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = new UTF8Encoding(false),
                ArgumentList = { local }
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(timeLimit);
            var ct = timeout.Token;
            using var child = new Process { StartInfo = start };
            try
            {
                ct.ThrowIfCancellationRequested();
                if (!child.Start()) throw new IOException();
                try
                {
                    using var job = ProcessJob.Attach(child);
                    // An anonymous pipe can be blocked in a native read. Closing
                    // the job also breaks the pipe on timeout or file switch.
                    using var killOnCancel = ct.Register(job.Dispose);
                    var request = new byte[16];
                    BinaryPrimitives.WriteInt64LittleEndian(request, anchorUs);
                    BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(8), delta);
                    BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(12), (sample == null ? 0 : 1) | (PlaybackComponents.Windows ? 2 : 0));
                    var input = child.StandardInput.BaseStream;
                    await input.WriteAsync(request, ct);
                    if (sample != null) await input.WriteAsync(sample, ct);
                    await input.FlushAsync(ct);
                    var output = child.StandardOutput.BaseStream;
                    var header = new byte[24];
                    await output.ReadExactlyAsync(header, ct);
                    long time = BinaryPrimitives.ReadInt64LittleEndian(header);
                    int width = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
                    int height = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12));
                    int num = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16));
                    int den = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20));
                    if (time is < 0 or > MaxTimeUs || width is <= 0 or > 8192 || height is <= 0 or > 8192 ||
                        width * height > 8192 * 4320 || num <= 0 || den <= 0)
                        throw new InvalidDataException(Unsupported);
                    byte[] pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
                    await output.ReadExactlyAsync(pixels, ct);
                    await child.WaitForExitAsync(ct);
                    if (child.ExitCode != 0) throw new InvalidDataException(Unsupported);
                    double aspect = (double)num / den;
                    return new VideoFrame(time, width, height, aspect is >= 0.05 and <= 20 ? aspect : 1, pixels);
                }
                finally
                {
                    if (!child.HasExited)
                    {
                        try { child.Kill(); }
                        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                    }
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException("프레임을 찾는 시간이 너무 깁니다.");
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
            {
                token.ThrowIfCancellationRequested();
                if (timeout.IsCancellationRequested) throw new TimeoutException("프레임을 찾는 시간이 너무 깁니다.", ex);
                throw new InvalidDataException(PlaybackComponents.Windows
                    ? "Windows에서 이 프레임을 읽지 못했습니다. F2에서 확장 미디어 구성 요소를 설치해 보세요." : Unsupported, ex);
            }
        }, token);
}

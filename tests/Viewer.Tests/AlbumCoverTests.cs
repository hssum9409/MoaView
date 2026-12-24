using System.Buffers.Binary;
using System.Text;
using Viewer.Core;
using Viewer.Imaging;

namespace Viewer.Tests;

public sealed class AlbumCoverTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("MoaCover-");
    public void Dispose() => _root.Delete(true);

    private static byte[] Big(int value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Size(int n) =>
        [(byte)(n >> 21 & 127), (byte)(n >> 14 & 127), (byte)(n >> 7 & 127), (byte)(n & 127)];

    private static byte[] Box(string id, byte[] body) =>
        [.. Big(body.Length + 8), .. Encoding.ASCII.GetBytes(id), .. body];

    private static byte[] FlacPicture(byte[] art) =>
        [.. Big(3), .. Big(10), .. "image/jpeg"u8, .. Big(0), .. new byte[16], .. Big(art.Length), .. art];

    private static byte[] Page(byte[] sizes, byte[] data) =>
        [.. "OggS"u8, .. new byte[22], (byte)sizes.Length, .. sizes, .. data];

    [Theory]
    [InlineData("mp3", 3)]
    [InlineData("mp3", 4)]
    [InlineData("flac", 0)]
    [InlineData("m4a", 0)]
    [InlineData("ogg", 0)]
    [InlineData("opus", 0)]
    [InlineData("wma", 0)]
    [InlineData("wma", 1)]
    public async Task DecodeHostReadsEmbeddedCoverWithoutReadingTheAudioPayload(string extension, int version)
    {
        byte[] art = File.ReadAllBytes(PictureTests.Sample("reference.jpg"));
        string path = Path.Combine(_root.FullName, "표지." + extension);
        byte[] bytes;
        if (extension == "mp3")
        {
            byte[] picture = [0, .. "image/jpeg\0"u8, 3, .. "Front\0"u8, .. art];
            byte[] apic = [.. "APIC"u8, .. version == 4 ? Size(picture.Length) : Big(picture.Length), 0, 0, .. picture];
            bytes = [.. "ID3"u8, (byte)version, 0, 0, .. Size(apic.Length), .. apic];
        }
        else if (extension == "flac")
        {
            byte[] picture = FlacPicture(art);
            bytes = [.. "fLaC"u8, 0x86, .. Big(picture.Length)[1..], .. picture];
        }
        else if (extension is "ogg" or "opus")
        {
            bool opus = extension == "opus";
            byte[] key = Encoding.ASCII.GetBytes("metadata_block_picture=" + Convert.ToBase64String(FlacPicture(art)));
            byte[] packet = [.. opus ? "OpusTags"u8 : "\u0003vorbis"u8, .. BitConverter.GetBytes(0),
                .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(key.Length), .. key];
            int left = packet.Length - 255;
            byte[] remaining = [.. Enumerable.Repeat((byte)255, left / 255), (byte)(left % 255)];
            byte[] first = opus ? "OpusHead"u8.ToArray() : "\u0001vorbis"u8.ToArray();
            bytes = [.. Page([(byte)first.Length], first), .. Page([255], packet[..255]), .. Page(remaining, packet[255..])];
        }
        else if (extension == "wma")
        {
            byte[] name = Encoding.Unicode.GetBytes("WM/Picture\0");
            byte[] value = [3, .. BitConverter.GetBytes(art.Length), .. Encoding.Unicode.GetBytes("image/jpeg\0표지\0"), .. art];
            byte[] record = version == 0
                ? [(byte)name.Length, 0, .. name, 1, 0, .. BitConverter.GetBytes((ushort)value.Length), .. value]
                : [0, 0, 0, 0, (byte)name.Length, 0, 1, 0, .. BitConverter.GetBytes(value.Length), .. name, .. value];
            bytes = [0x30, 0x26, 0xb2, 0x75, .. new byte[12], .. BitConverter.GetBytes(30L + record.Length), .. new byte[6], .. record];
        }
        else
        {
            byte[] meta = [.. new byte[4], .. Box("ilst", Box("covr", Box("data", [.. Big(13), .. Big(0), .. art])))];
            bytes = [.. Box("ftyp", "M4A \0\0\0\0"u8.ToArray()), .. Box("moov", Box("udta", Box("meta", meta)))];
        }
        using (var output = File.Create(path))
        {
            output.Write(bytes);
            output.SetLength(PixelLimits.MaxBytes + 1L);
        }
        using var reader = new DecoderClient();
        var frame = await reader.ReadAsync(FileStamp.Inspect(path), 0, 64);
        Assert.Equal("JPEG", frame.Info.Format);
        Assert.Equal(64, frame.Width);
    }

    [Fact]
    public void CorruptEmbeddedArtFallsBackToOptionalLocalCover()
    {
        string song = Path.Combine(_root.FullName, "music.mp3");
        File.WriteAllBytes(song, [.. "ID3"u8, 4, 0, 0, .. Size(0xfffffff), .. "APIC"u8, .. Big(int.MaxValue)]);
        Assert.Throws<InvalidDataException>(() => PictureDecoder.Open(song));
        File.Copy(PictureTests.Sample("corners.png"), Path.Combine(_root.FullName, "cover.png"));
        using var fallback = PictureDecoder.Open(song);
        Assert.Equal("PNG", fallback.Info.Format);
    }
}

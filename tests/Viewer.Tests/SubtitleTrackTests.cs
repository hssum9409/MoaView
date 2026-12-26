using System.Text;
using Viewer.Core;

namespace Viewer.Tests;

public class SubtitleTrackTests
{
    [Fact]
    public void ParsesUtf8SrtWithBomCrlfIndicesAndBoundaries()
    {
        const string srt =
            "1\r\n" +
            "00:00:01,000 --> 00:00:02,500\r\n" +
            "안녕하세요.\r\n" +
            "첫 번째 자막입니다.\r\n" +
            "\r\n" +
            "2\r\n" +
            "00:00:02,500 --> 00:00:04,000\r\n" +
            "두 번째 자막\r\n";

        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(srt)];
        var track = SubtitleTrack.Parse(bytes);

        Assert.Equal(2, track.Count);
        Assert.Equal("", track.TextAt(-1));
        Assert.Equal("", track.TextAt(0));
        Assert.Equal("", track.TextAt(999));
        Assert.Equal("안녕하세요.\n첫 번째 자막입니다.", track.TextAt(1000));
        Assert.Equal("안녕하세요.\n첫 번째 자막입니다.", track.TextAt(2499));
        Assert.Equal("두 번째 자막", track.TextAt(2500));
        Assert.Equal("두 번째 자막", track.TextAt(3999));
        Assert.Equal("", track.TextAt(4000));
    }

    [Fact]
    public void ParsesWebVttWithHeaderCommentsSettingsShortTimeAndDotOrComma()
    {
        const string vtt =
            "WEBVTT - 테스트 자막\n" +
            "Kind: captions\n" +
            "\n" +
            "NOTE 무시되어야 하는 주석\n" +
            "00:00.000 --> 00:01.000\n" +
            "가짜 자막\n" +
            "\n" +
            "STYLE\n" +
            "::cue { color: yellow; }\n" +
            "\n" +
            "intro\n" +
            "00:01.500 --> 00:03.250 align:start position:10%\n" +
            "반갑습니다\n" +
            "\n" +
            "00:00:04,000 --> 00:00:05.500\n" +
            "인덱스 없는 자막\n";

        var track = SubtitleTrack.Parse(Encoding.UTF8.GetBytes(vtt));

        Assert.Equal(2, track.Count);
        Assert.Equal("", track.TextAt(500));
        Assert.Equal("반갑습니다", track.TextAt(1500));
        Assert.Equal("반갑습니다", track.TextAt(3249));
        Assert.Equal("", track.TextAt(3250));
        Assert.Equal("인덱스 없는 자막", track.TextAt(4000));
        Assert.Equal("", track.TextAt(5500));
    }

    [Fact]
    public void ParsesUtf16LeAndBeWithBom()
    {
        const string srt =
            "00:00:00,000 --> 00:00:01,000\n" +
            "유니코드 자막 테스트\n";

        byte[] le = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(srt)];
        byte[] be = [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(srt)];

        var trackLe = SubtitleTrack.Parse(le);
        var trackBe = SubtitleTrack.Parse(be);

        Assert.Equal(1, trackLe.Count);
        Assert.Equal("유니코드 자막 테스트", trackLe.TextAt(0));
        Assert.Equal("", trackLe.TextAt(1000));

        Assert.Equal(1, trackBe.Count);
        Assert.Equal("유니코드 자막 테스트", trackBe.TextAt(500));
    }

    [Fact]
    public void ParsesCp949KoreanWithoutGlobalRegistration()
    {
        Encoding? cp949 = CodePagesEncodingProvider.Instance.GetEncoding(949);
        Assert.NotNull(cp949);

        const string srt =
            "1\r\n" +
            "00:00:00,500 --> 00:00:02,000\r\n" +
            "한글 인코딩 CP949 자막\r\n";

        var track = SubtitleTrack.Parse(cp949.GetBytes(srt));

        Assert.Equal(1, track.Count);
        Assert.Equal("", track.TextAt(499));
        Assert.Equal("한글 인코딩 CP949 자막", track.TextAt(500));
        Assert.Equal("한글 인코딩 CP949 자막", track.TextAt(1999));
        Assert.Equal("", track.TextAt(2000));
    }

    [Fact]
    public void SupportsBackwardSeekingAndOverlappingCues()
    {
        const string srt =
            "00:00:05,000 --> 00:00:07,000\n" +
            "나중 대사\n" +
            "\n" +
            "00:00:01,000 --> 00:00:06,000\n" +
            "긴 배경 자막\n" +
            "\n" +
            "00:00:02,000 --> 00:00:04,000\n" +
            "겹치는 대사\n";

        var track = SubtitleTrack.Parse(Encoding.UTF8.GetBytes(srt));

        Assert.Equal(3, track.Count);
        Assert.Equal("나중 대사", track.TextAt(6500));
        Assert.Equal("긴 배경 자막\n겹치는 대사", track.TextAt(2500));
        Assert.Equal("긴 배경 자막", track.TextAt(1500));
        Assert.Equal("긴 배경 자막\n나중 대사", track.TextAt(5500));
        Assert.Equal("", track.TextAt(0));
        Assert.Equal("긴 배경 자막", track.TextAt(4000));
        Assert.Equal("", track.TextAt(7000));
    }

    [Fact]
    public void StripsSimpleTagsAndScriptsWhileKeepingPlainTextAndKoreanMarkers()
    {
        const string srt =
            "1\n" +
            "00:00:01,000 --> 00:00:03,000\n" +
            "<font color=\"#ffff00\"><b>노란</b></font> <i>글씨</i><br/>" +
            "<script>alert(1)</script><style>.x{color:red}</style>" +
            "<웃음> 1 &lt; 2 &amp; 3 &gt; 2\n" +
            "\n" +
            "2\n" +
            "00:00:04,000 --> 00:00:05,000\n" +
            "<v 철수><00:00:04.200>안녕하세요</v>\n" +
            "\n" +
            "3\n" +
            "00:00:06,000 --> 00:00:07,000\n" +
            "<script src=\"https://example.invalid/a.js\"></script>\n";

        var track = SubtitleTrack.Parse(Encoding.UTF8.GetBytes(srt));

        Assert.Equal(2, track.Count);
        Assert.Equal("노란 글씨\n<웃음> 1 < 2 & 3 > 2", track.TextAt(1000));
        Assert.DoesNotContain("alert", track.TextAt(1000));
        Assert.DoesNotContain("color:red", track.TextAt(1000));
        Assert.Equal("안녕하세요", track.TextAt(4000));
        Assert.Equal("", track.TextAt(6000));
    }

    [Fact]
    public void SkipsMalformedCuesAndHandlesEmptyInput()
    {
        Assert.Equal(0, SubtitleTrack.Parse([]).Count);
        Assert.Equal("", SubtitleTrack.Parse([]).TextAt(1000));

        const string malformed =
            "00:00:05,000 --> 00:00:05,000\n" +
            "동일 시간\n" +
            "\n" +
            "00:00:06,000 --> 00:00:04,000\n" +
            "역순 시간\n" +
            "\n" +
            "00:60:00,000 --> 00:61:00,000\n" +
            "잘못된 분\n" +
            "\n" +
            "00:00:01,5 --> 00:00:02,000\n" +
            "짧은 밀리초\n" +
            "\n" +
            "00:00:01,000 --> 00:00:02,000\n" +
            "<i></i>\n" +
            "\n" +
            "00:00:03,000 --> 00:00:04,000\n" +
            "정상 자막\n";

        var track = SubtitleTrack.Parse(Encoding.UTF8.GetBytes(malformed));

        Assert.Equal(1, track.Count);
        Assert.Equal("정상 자막", track.TextAt(3000));
        Assert.Equal("", track.TextAt(1500));
        Assert.Equal("", track.TextAt(4000));
    }

    [Fact]
    public void RejectsNullOversizedAndExcessiveCueInput()
    {
        Assert.Throws<ArgumentNullException>(() => SubtitleTrack.Parse(null!));

        byte[] oversized = new byte[SubtitleTrack.MaxBytes + 1];
        Assert.Throws<InvalidDataException>(() => SubtitleTrack.Parse(oversized));

        var manyCues = new StringBuilder();
        for (int i = 0; i < 50_001; i++)
        {
            manyCues.Append("0:00:00,000 --> 0:00:01,000\na\n\n");
        }
        byte[] manyBytes = Encoding.UTF8.GetBytes(manyCues.ToString());
        Assert.True(manyBytes.Length <= SubtitleTrack.MaxBytes);
        Assert.Throws<InvalidDataException>(() => SubtitleTrack.Parse(manyBytes));
    }
}

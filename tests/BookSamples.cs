using System.IO.Compression;
using System.Text;

namespace Viewer.TestData;

internal static class BookSamples
{
    private const string EpubTitle = "여백의 기록";
    private const string EpubAuthor = "모아뷰";
    private const string CoverHref = "images/front%20cover.png";

    internal static byte[] Pdf(int pages = 6, int? landscapePage = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pages, 1);
        var offsets = new long[checked(5 + 2 * pages)];
        using var pdf = new MemoryStream();

        void WriteAscii(string text) => pdf.Write(Encoding.ASCII.GetBytes(text));
        void WriteObject(int id, string body)
        {
            offsets[id] = pdf.Position;
            WriteAscii($"{id} 0 obj\n{body}\nendobj\n");
        }

        pdf.Write("%PDF-1.4\n"u8);
        pdf.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);
        WriteObject(1, "<< /Type /Catalog /Pages 2 0 R >>");
        var kids = Enumerable.Range(0, pages).Select(i => $"{5 + 2 * i} 0 R");
        WriteObject(2, $"<< /Type /Pages /Kids [{string.Join(" ", kids)}] /Count {pages} >>");
        WriteObject(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        WriteObject(4, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>");

        for (int i = 0; i < pages; i++)
        {
            bool wide = pages > 1 && i == (landscapePage ?? pages - 1);
            var (width, height) = wide ? (842, 595) : (595, 842);
            int pageId = 5 + 2 * i;
            string art = PdfPage(i, pages, width, height, wide);
            WriteObject(pageId, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] " +
                $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {pageId + 1} 0 R >>");
            WriteObject(pageId + 1, $"<< /Length {Encoding.ASCII.GetByteCount(art)} >>\nstream\n{art}\nendstream");
        }

        long xref = pdf.Position;
        WriteAscii($"xref\n0 {offsets.Length}\n0000000000 65535 f \n");
        foreach (long offset in offsets.AsSpan(1))
            WriteAscii($"{offset:D10} 00000 n \n");
        WriteAscii($"trailer\n<< /Size {offsets.Length} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return pdf.ToArray();
    }

    private static string PdfPage(int index, int total, int width, int height, bool wide)
    {
        var (title, subtitle, accent, wash, art) = (wide ? 5 : index % 5) switch
        {
            0 => ("City Notes", "A field guide to the quiet edges of a city", ".16 .35 .39", ".79 .87 .84", """
                .16 .35 .39 rg 0 0 96 550 re f  2 w .16 .35 .39 RG 118 41 309 468 re S
                .97 .92 .76 rg 393 338 m 393 409 336 466 265 466 c 194 466 137 409 137 338 c
                137 267 194 210 265 210 c 336 210 393 267 393 338 c f
                .22 .48 .47 rg 155 75 235 108 re f  .82 .42 .26 rg 187 107 171 47 re f
                """),
            1 => ("Alley and Light", "The shape of afternoon on a narrow brick lane", ".66 .30 .20", ".92 .81 .73", """
                .98 .93 .79 rg 0 85 m 451 481 l 451 550 l 0 241 l h f
                .24 .19 .16 rg 0 0 m 99 0 l 99 441 l 0 550 l h f
                .66 .30 .20 rg 451 0 m 327 0 l 327 327 l 451 398 l h f
                .34 .26 .21 RG 1 w 108 28 m 323 28 l 135 67 m 323 67 l 162 116 m 323 116 l S
                """),
            2 => ("Window Rhythm", "A facade measured in sills, glass, and open shutters", ".24 .43 .33", ".86 .90 .84", """
                .24 .43 .33 rg 35 39 381 469 re f
                .95 .94 .84 rg 56 67 97 414 re 177 67 97 414 re 298 67 97 414 re f
                .52 .68 .57 rg 56 67 97 201 re 177 280 97 201 re 298 67 97 201 re f
                .24 .43 .33 RG 7 w 50 274 m 402 274 l 104 67 m 104 481 l 225 67 m 225 481 l 347 67 m 347 481 l S
                """),
            3 => ("Transit Lines", "Three routes and the space between them", ".60 .38 .13", ".94 .89 .76", """
                1 J 1 j .60 .38 .13 RG 10 w 44 91 m 225 275 l 407 275 l S
                .22 .38 .43 RG 8 w 108 489 m 108 156 l 343 156 l 343 463 l S
                .41 .58 .42 RG 5 w 44 394 m 225 275 l 407 91 l S
                .99 .96 .89 rg 99 147 18 18 re 334 147 18 18 re 334 266 18 18 re 216 266 18 18 re f
                """),
            4 => ("Roofline and Sky", "The last warm light above a row of roofs", ".39 .29 .42", ".89 .83 .88", """
                .97 .79 .60 rg 387 389 m 387 424 359 452 324 452 c 289 452 261 424 261 389 c
                261 354 289 326 324 326 c 359 326 387 354 387 389 c f
                .63 .51 .66 rg 0 0 m 0 282 l 119 282 l 119 329 l 198 329 l 198 245 l 451 245 l 451 0 l h f
                .39 .29 .42 rg 0 0 m 0 150 l 87 150 l 87 211 l 199 211 l 199 123 l 451 123 l 451 0 l h f
                .96 .85 .69 rg 107 170 28 12 re 148 170 28 12 re 351 144 25 11 re 389 144 25 11 re f
                """),
            _ => ("Panorama Spread", "Courtyards and railings beneath a single horizon", ".16 .38 .39", ".80 .87 .84", """
                .97 .91 .73 rg 585 234 m 585 256 567 274 545 274 c 523 274 505 256 505 234 c
                505 212 523 194 545 194 c 567 194 585 212 585 234 c f
                .34 .58 .54 rg 0 0 m 0 219 l 121 219 l 121 175 l 237 175 l 237 203 l 434 203 l 434 155 l 698 155 l 698 0 l h f
                .16 .38 .39 rg 0 0 m 0 161 l 139 109 l 350 38 l 698 138 l 698 0 l h f
                .95 .89 .72 RG 3 w 23 157 m 351 49 l 676 149 l 23 132 m 351 29 l 676 126 l S
                """)
        };

        return $"""
            .98 .97 .94 rg 0 0 {width} {height} re f
            .76 .73 .67 RG .75 w 56 43 m {width - 56} 43 l 56 {height - 74} m {width - 56} {height - 74} l S
            BT /F1 9 Tf {accent} rg 72 {height - 61} Td (MOAVIEW / CITY FIELD NOTES) Tj ET
            BT /F2 31 Tf .13 .18 .17 rg 72 {height - 116} Td ({title}) Tj ET
            BT /F1 12 Tf .33 .36 .33 rg 72 {height - 139} Td ({subtitle}) Tj ET
            q 1 0 0 1 72 94 cm
            {wash} rg 0 0 {width - 144} {height - 292} re f
            {art}
            Q
            BT /F1 9 Tf .33 .36 .33 rg {width - 137} 27 Td (Page {index + 1} of {total}) Tj ET
            """;
    }

    internal static byte[] Epub(byte[] cover, bool epub2 = false)
    {
        ArgumentNullException.ThrowIfNull(cover);
        if (cover.Length == 0)
            throw new ArgumentException("Cover PNG bytes must not be empty.", nameof(cover));

        var (figure, caption) = epub2 ? ("div", "p") : ("figure", "figcaption");
        (string Href, string Title, string CssPrefix, string Body)[] chapters =
        [
            ("text/ch1.xhtml", "1장. 골목의 그림자와 선", "../", $"""
                <p>밤새 내린 비가 그치자 골목 초입의 수선집이 셔터를 반쯤 올렸다. 가게 안에서 빗자루가 바닥을 긁는 동안 나는 배수구 앞에 서 있었다. 처마에서 떨어지는 물이 작은 웅덩이에 닿을 때마다 맞은편 담벼락의 붉은 줄눈이 잠깐씩 흐트러졌다.</p>
                <p>주인은 가게 밖으로 낮은 의자를 내왔다. 해가 비치는 쪽에 앉아 풀어진 운동화 끈을 새것으로 갈고는, 헌 끈을 주머니에 넣었다. 신발을 받아 든 아이가 담장 끝을 돌아 뛰어가는 동안 바닥에 놓인 의자의 긴 그림자만 한동안 그대로였다.</p>
                <p>오후에 같은 자리를 지나니 물은 거의 말라 있었다. 벽 아래 한 뼘쯤 남은 짙은 자국 곁으로 햇빛이 밀려왔다. 담장 위에서 일자로 보이던 그림자가 보도블록의 턱을 건너며 꺾였다. 나는 수첩에 사선을 긋고 꺾인 자리에 짧은 눈금 하나를 보탰다.</p>
                <{figure} class="figure">
                  <img src="../{CoverHref}" alt="골목의 모서리와 그림자를 그린 삽화"/>
                  <{caption} class="caption">그림 1. 오후 네 시의 빛이 골목 끝 모서리를 따라 긋는 사선.</{caption}>
                </{figure}>
                <p>골목이 큰길과 만나는 곳에서 기름 냄새가 났다. 문을 닫은 식당의 환풍구 아래 자전거가 한 대 기대어 있었다. 주인이 저녁 장사를 준비하는지 유리문 안쪽에 불이 들어오자 자전거 바퀴의 살이 하나씩 또렷해졌다. 수첩을 덮을 무렵 이층 유리에도 불빛 한 점이 번졌다.</p>
                <p>고개를 들면 골목 바닥에서 보던 선이 벽 위의 창으로 이어진다. 이튿날 나는 건너편에서 그 선이 어디서 끊기는지 다시 살폈다. 다음 장의 <a href="ch2.xhtml#detail">세부 관찰 기록</a>은 같은 자리에 오전과 오후 두 번 서서 적어 둔 것이다.</p>
                """),
            ("text/ch2.xhtml", "2장. 창틀이 만드는 리듬", "../", """
                <p>모퉁이 상가의 이층에는 같은 크기의 창이 넷 있다. 아침 여덟 시에 가면 맨 왼쪽 창에서만 흰 커튼이 움직인다. 맞은편 제과점 직원이 차양을 펼치는 동안 그 움직임이 유리에 고스란히 비친다. 창 안에서 바람이 부는 줄 알고 한참을 올려다본 적도 있다.</p>
                <p>정오 무렵에는 시멘트 차양 아래로 그늘이 짧게 드리운다. 창턱의 화분에는 두 달째 꽃이 없다. 대신 화분을 받친 흰 접시 한쪽이 햇빛에 반짝인다. 며칠 전 누군가 접시를 돌려 놓아서 깨진 귀퉁이가 이제는 거리 쪽을 향한다.</p>
                <h2 id="detail">세부 관찰 기록</h2>
                <p>정류장 의자에 앉아 수첩을 펴고 어제 본 것을 오늘의 빛과 비교했다. 오후에는 정류장을 지나는 버스가 창을 가린다. 버스가 떠나고 나서야 유리 안의 사물과 그 위를 겹쳐 흐르는 거리를 가려 볼 수 있었다.</p>
                <table>
                  <thead><tr><th>위치</th><th>관찰 요소</th><th>빛의 변화</th></tr></thead>
                  <tbody><tr><td>모퉁이 2층</td><td>방충망과 흰 커튼</td><td>오후 햇빛에 격자가 선명해짐</td></tr>
                    <tr><td>정류장 뒤</td><td>젖빛 유리와 환기창</td><td>실내등이 켜지면 유리가 노랗게 물듦</td></tr>
                    <tr><td>계단참 사이</td><td>차양과 금속 난간</td><td>정오에는 창턱 바로 아래에 그늘이 짐</td></tr></tbody>
                </table>
                <p>해가 기울자 맨 오른쪽 창 안에 사람이 나타났다. 창을 한 뼘 열고 고개를 내밀더니 누군가를 부르는 대신 거리의 소리를 가만히 들었다. 그 사람은 손등으로 창틀을 한번 쓸고 들어갔다. 열린 틈으로 보이던 어두운 실내가 저녁 내내 건물에서 가장 또렷한 사각형이었다.</p>
                <p>집으로 돌아가는 길에 다시 창을 세어 보았다. 앞서 지나온 자리에서는 네 개가 보였는데 횡단보도에 이르니 한 개가 가로수 뒤로 숨었다. 몸을 반 걸음 옮기자 창은 돌아왔고 이번에는 옆 창의 불빛이 잎사귀에 가렸다. 나는 그 자리에서 신호가 바뀔 때까지 기다렸다.</p>
                """),
            ("text/notes/ch3.xhtml", "3장. 발걸음 사이의 정적", "../../", """
                <p>신호가 바뀌기 직전, 정류장을 떠난 버스가 모퉁이 너머로 사라졌다. 멀리서 엔진 소리가 가늘어지고 은행잎 스치는 소리가 그 자리를 채웠다. 마주 선 사람들 가운데 한 명이 신발 끝으로 바닥의 흰 선을 짚었다. 다른 사람들은 저마다 다른 곳을 보고 있었지만 발끝은 같은 방향으로 향했다.</p>
                <p>내 옆에는 장바구니를 든 할머니가 서 있었다. 얇은 종이봉투 위로 대파 줄기가 삐죽 나와 바람을 따라 움직였다. 할머니는 봉투를 조금 열어 줄기를 안쪽으로 눌러 넣었다. 바람이 다시 불자 종이가 두어 번 바스락거렸고 그 뒤로는 신호등 아래 매달린 작은 표지만 떨렸다.</p>
                <p>초록불이 들어오자 건너편의 사람들부터 천천히 다가왔다. 길 가운데서 모두 몸을 조금씩 틀었다. 그 사이로 자전거를 끌고 가는 학생이 지나갔다. 바퀴는 횡단보도를 벗어나 보도에 오를 때 짧게 튀었다. 수첩에는 그 소리를 어떻게 옮길지 몰라 빈 줄을 하나 남겼다.</p>
                <p>돌아보니 건넌 쪽에서 놓치고 간 것이 하나 있었다. 횡단보도 끝의 작은 턱에 물이 고여 불 켜진 창을 비추고 있었다. 낮에 <a href="../ch1.xhtml">1장</a>의 골목에서 본 웅덩이보다 얕았지만 한 걸음 멀어지면 보이지 않는 것은 같았다. 나는 시간 옆에 서 있던 자리를 작은 점으로 표시했다.</p>
                <p>집 앞에 도착하니 이웃집에서 저녁을 짓는 냄새가 났다. 창에 불이 들어오고 길 위 사람의 그림자는 구두 밑으로 짧아졌다. 현관등을 켜기 전에 수첩을 한 번 더 펼쳤다. 아까 비워 둔 줄에 바퀴가 닿았던 턱의 높이를 손가락 한 마디만큼 그려 넣었다.</p>
                """)
        ];

        string identifier = "urn:uuid:0c4f8a2e-6d31-4b58-9e1a-2f7b5c8d9e1" + (epub2 ? "1" : "0");
        string navItem = epub2
            ? """<item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/>"""
            : """<item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>""";
        string metadata = epub2 ? """<meta name="cover" content="cover-image"/>"""
            : """<meta property="dcterms:modified">2026-01-01T00:00:00Z</meta>""";
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string text) => WriteEntry(zip, path, Encoding.UTF8.GetBytes(text));

            // The EPUB media type is stored first and without compression or a newline.
            WriteEntry(zip, "mimetype", "application/epub+zip"u8, CompressionLevel.NoCompression);
            Add("META-INF/container.xml", """
                <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                  <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
                </container>
                """);
            Add("OEBPS/content.opf", $"""
                <package xmlns="http://www.idpf.org/2007/opf" version="{(epub2 ? "2.0" : "3.0")}" unique-identifier="bookid">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                    <dc:identifier id="bookid">{identifier}</dc:identifier>
                    <dc:title>{EpubTitle}</dc:title><dc:creator>{EpubAuthor}</dc:creator>
                    <dc:language>ko</dc:language>{metadata}
                  </metadata>
                  <manifest>
                    {navItem}
                    <item id="css" href="css/book.css" media-type="text/css"/>
                    <item id="cover-image" href="{CoverHref}" media-type="image/png"{(epub2 ? "" : " properties=\"cover-image\"")}/>
                    <item id="cover" href="cover.xhtml" media-type="application/xhtml+xml"/>
                    {string.Join("\n", chapters.Select((c, i) => $"""<item id="ch{i + 1}" href="{c.Href}" media-type="application/xhtml+xml"/>"""))}
                  </manifest>
                  <spine{(epub2 ? " toc=\"ncx\"" : "")}>
                    <itemref idref="cover"/><itemref idref="ch1"/><itemref idref="ch2"/><itemref idref="ch3"/>
                  </spine>
                </package>
                """);
            Add("OEBPS/css/book.css", """
                body { font-family: "Batang", serif; margin: 1.5em; line-height: 1.65; color: #222; }
                .cover-page, .figure { text-align: center; }
                img { max-width: 100%; height: auto; }
                .caption { font-size: .9em; color: #5a554f; }
                table { width: 100%; border-collapse: collapse; }
                th, td { border: 1px solid #d5d0c8; padding: .45em .6em; }
                """);
            WriteEntry(zip, "OEBPS/images/front cover.png", cover);
            Add("OEBPS/cover.xhtml", Xhtml(epub2, EpubTitle, "",
                $"""<div class="cover-page"><img src="{CoverHref}" alt="{EpubTitle} 표지"/></div>"""));
            foreach (var (href, title, prefix, body) in chapters)
                Add("OEBPS/" + href, Xhtml(epub2, title, prefix, $"<h1>{title}</h1>\n{body}"));

            var tocEntries = chapters.Select((c, i) => epub2
                ? $"""
                  <navPoint id="navPoint-{i + 1}" playOrder="{i + 1}"><navLabel><text>{c.Title}</text></navLabel>
                    <content src="{c.Href}"/></navPoint>
                  """
                : $"""<li><a href="{c.Href}">{c.Title}</a></li>""");
            string entries = string.Join("\n", tocEntries);
            Add(epub2 ? "OEBPS/toc.ncx" : "OEBPS/nav.xhtml", epub2 ? $"""
                <!DOCTYPE ncx PUBLIC "-//NISO//DTD ncx 2005-1//EN" "http://www.daisy.org/z3986/2005/ncx-2005-1.dtd">
                <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1" xml:lang="ko">
                  <head><meta name="dtb:uid" content="{identifier}"/><meta name="dtb:depth" content="1"/>
                    <meta name="dtb:totalPageCount" content="0"/><meta name="dtb:maxPageNumber" content="0"/></head>
                  <docTitle><text>{EpubTitle}</text></docTitle><docAuthor><text>{EpubAuthor}</text></docAuthor>
                  <navMap>{entries}</navMap>
                </ncx>
                """ : Xhtml(false, "목차", "", $"""
                <nav xmlns:epub="http://www.idpf.org/2007/ops" epub:type="toc" id="toc">
                  <h2>목차</h2><ol>{entries}</ol>
                </nav>
                """));
        }
        return data.ToArray();
    }

    private static void WriteEntry(ZipArchive zip, string path, ReadOnlySpan<byte> content,
        CompressionLevel compression = CompressionLevel.Optimal)
    {
        var entry = zip.CreateEntry(path, compression);
        entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var stream = entry.Open();
        stream.Write(content);
    }

    private const string Xhtml11 = """<!DOCTYPE html PUBLIC "-//W3C//DTD XHTML 1.1//EN" "http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd">""";

    private static string Xhtml(bool epub2, string title, string cssPrefix, string body) =>
        $"""
            {(epub2 ? Xhtml11 : "<!DOCTYPE html>")}
            <html xmlns="http://www.w3.org/1999/xhtml" xml:lang="ko"{(epub2 ? "" : " lang=\"ko\"")}>
              <head><title>{title}</title>
                <link rel="stylesheet" type="text/css" href="{cssPrefix}css/book.css"/></head>
              <body>{body}</body>
            </html>
            """;
}

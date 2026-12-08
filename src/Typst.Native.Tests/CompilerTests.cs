using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Xunit;

namespace Typst.Native.Tests;

/// <summary>
/// Tests for <see cref="TypstCompiler"/> covering the core compilation workflow.
/// These tests require the native <c>typst_ffi</c> library to be present in the
/// output directory.
/// </summary>
public partial class CompilerTests : IDisposable
{
    private static readonly string MultiPageTypstSource =
        """
            #set page(margin: 2cm)
            #let make-page(number) = {
              box(
                width: 100%,
                height: 100%,
                stack(
                spacing: 2em,
                align(center, text(size: 20pt, "Page " + str(number))),
                text(size: 12pt, lorem(100)),
                text(size: 12pt, lorem(100))
                )
              )
            }

            #stack(
              ..range(1, 6).map(i => make-page(i))
            )
        """;

    [GeneratedRegex(@"\/Type\s*\/Page[^s]")]
    private static partial Regex PdfPageCountRegex();

    // PNG files start with "‰PNG␍␊␚␊"
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // PDF files start with "%PDF-"
    private static ReadOnlySpan<byte> PdfSignature => "%PDF-"u8;

    private readonly TypstCompiler _compiler;

    public CompilerTests()
    {
        _compiler = new TypstCompiler();
    }

    public void Dispose()
    {
        _compiler.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void NativeVersion_ReturnsNonEmptyString()
    {
        string version = TypstCompiler.NativeVersion;

        Assert.False(string.IsNullOrWhiteSpace(version));
    }

    [Fact]
    public void Compile_SimpleMarkup_Succeeds()
    {
        using var result = _compiler.Compile("Hello, *world*!");

        Assert.True(result.IsSuccess);
        Assert.True(result.PageCount > 0);
    }

    [Fact]
    public void Compile_SimpleMarkup_ProducesPdf()
    {
        using var result = _compiler.Compile("= Title\n\nSome body text.");

        Assert.True(result.IsSuccess);

        byte[] pdf = result.ToPdf();

        Assert.NotNull(pdf);
        Assert.True(pdf.Length > PdfSignature.Length);
        Assert.Equal(PdfSignature, pdf.AsSpan(0, PdfSignature.Length));
    }

    [Fact]
    public void Compile_SimpleMarkup_ProducesSvg()
    {
        using var result = _compiler.Compile("Hello from SVG!");

        Assert.True(result.IsSuccess);
        Assert.True(result.PageCount >= 1);

        string svg = result.GetSvgPage(0);
        Assert.Contains("<svg", svg);
    }

    [Fact]
    public void Compile_SimpleMarkup_ProduceSla()
    {
        using var result = _compiler.Compile("Hello from SLA!");

        Assert.True(result.IsSuccess);
        int pageCount = result.PageCount;
        Assert.True(pageCount >= 1);

        string sla = result.ToSla();

        AssertValidSlaDocument(sla, pageCount);
    }

    [Fact]
    public void Compile_SimpleMarkup_WriteProducedSlaToStream()
    {
        using var result = _compiler.Compile("Hello from SLA!");

        Assert.True(result.IsSuccess);
        int pageCount = result.PageCount;
        Assert.True(pageCount >= 1);

        using var ms = new MemoryStream();
        result.WriteSlaTo(ms);
        string sla = Encoding.UTF8.GetString(ms.ToArray());

        AssertValidSlaDocument(sla, pageCount);
    }

    [Fact]
    public void Compile_WriteSlaToNullStream_Throws()
    {
        using var result = _compiler.Compile("SLA null stream test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(() => result.WriteSlaTo((Stream)null!));
    }

    [Fact]
    public void Compile_SimpleMarkup_WriteProducedSlaToBufferWriter()
    {
        using var result = _compiler.Compile("Hello from SLA!");

        Assert.True(result.IsSuccess);
        int pageCount = result.PageCount;
        Assert.True(pageCount >= 1);

        var bw = new ArrayBufferWriter<byte>();
        result.WriteSlaTo(bw);
        string sla = Encoding.UTF8.GetString(bw.WrittenSpan);

        AssertValidSlaDocument(sla, pageCount);
    }

    [Fact]
    public void Compile_WriteSlaToNullBufferWriter_Throws()
    {
        using var result = _compiler.Compile("SLA null stream test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(() => result.WriteSlaTo((IBufferWriter<byte>)null!));
    }

    [Fact]
    public void Compile_SimpleMarkup_ProduceHtml()
    {
        using var result = _compiler.Compile("Hello from HTML!");

        Assert.True(result.IsSuccess);
        Assert.True(result.PageCount >= 1);

        string html = result.ToHtml();
        Assert.Contains("<html", html);
    }

    [Fact]
    public void Compile_SimpleMarkup_WriteProducedHtmlToStream()
    {
        using var result = _compiler.Compile("Hello from HTML!");

        Assert.True(result.IsSuccess);
        Assert.True(result.PageCount >= 1);

        using var ms = new MemoryStream();
        result.WriteHtmlTo(ms);

        string html = Encoding.UTF8.GetString(ms.ToArray());
        Assert.Contains("<html", html);
    }

    [Fact]
    public void Compile_WriteHtmlToNullStream_Throws()
    {
        using var result = _compiler.Compile("HTML null stream test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(() => result.WriteHtmlTo((Stream)null!));
    }

    [Fact]
    public void Compile_SimpleMarkup_WriteProducedHtmlToBufferWriter()
    {
        using var result = _compiler.Compile("Hello from HTML!");

        Assert.True(result.IsSuccess);
        Assert.True(result.PageCount >= 1);

        var bw = new ArrayBufferWriter<byte>();
        result.WriteHtmlTo(bw);

        string html = Encoding.UTF8.GetString(bw.WrittenSpan);
        Assert.Contains("<html", html);
    }

    [Fact]
    public void Compile_WriteHtmlToNullBufferWriter_Throws()
    {
        using var result = _compiler.Compile("HTML null buffer writer test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(() => result.WriteHtmlTo((IBufferWriter<byte>)null!));
    }

    [Fact]
    public void Compile_SimpleMarkup_SvgWriteToStream()
    {
        using var result = _compiler.Compile("Hello from SVG!");

        Assert.True(result.IsSuccess);
        Assert.True(result.PageCount >= 1);

        var bw = new ArrayBufferWriter<char>();
        result.WriteSvgPageTo(bw, 0);

        Assert.Contains("<svg", bw.WrittenSpan);
    }

    [Fact]
    public void Compile_WriteSvgToNullBuffer_Throws()
    {
        using var result = _compiler.Compile("Hello from SVG!");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(() => result.WriteSvgPageTo(null!, 0));
    }

    [Fact]
    public void RenderPng_SimpleMarkup_ProducesPngBytes()
    {
        using var result = _compiler.Compile("Hello from PNG!");

        Assert.True(result.IsSuccess);

        byte[] png = result.RenderPng(0);

        Assert.True(png.Length > PngSignature.Length);
        Assert.Equal(PngSignature, png.AsSpan(0, PngSignature.Length));
    }

    [Fact]
    public void RenderPng_PageOutOfRange_Throws()
    {
        using var result = _compiler.Compile("test");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => result.RenderPng(-1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => result.RenderPng(result.PageCount));
    }

    [Fact]
    public void RenderPng_InvalidScale_Throws()
    {
        using var result = _compiler.Compile("test");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => result.RenderPng(0, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => result.RenderPng(0, float.NaN));
    }

    [Fact]
    public void RenderPng_OnFailedResult_Throws()
    {
        using var result = _compiler.Compile("#image(\"missing.png\")");
        Assert.False(result.IsSuccess);

        Assert.Throws<TypstException>(() => result.RenderPng(0));
    }

    [Fact]
    public void Compile_WritePngToStream()
    {
        using var result = _compiler.Compile("PNG stream test.");
        Assert.True(result.IsSuccess);

        using var ms = new MemoryStream();
        result.WritePngTo(ms, 0);

        Assert.True(ms.Length > PngSignature.Length);

        ms.Position = 0;
        Span<byte> png = stackalloc byte[PngSignature.Length];
        ms.ReadExactly(png);

        Assert.Equal(PngSignature, png);
    }

    [Fact]
    public void Compile_WritePngToNullStream_Throws()
    {
        using var result = _compiler.Compile("PNG null stream test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(
            () => result.WritePngTo((Stream)null!, 0));
    }

    [Fact]
    public void Compile_WritePngToBufferWriter()
    {
        using var result = _compiler.Compile("PNG buffer writer test.");
        Assert.True(result.IsSuccess);

        var bw = new ArrayBufferWriter<byte>();
        result.WritePngTo(bw, 0);

        Assert.True(bw.WrittenCount > PngSignature.Length);

        Assert.Equal(PngSignature, bw.WrittenSpan[..PngSignature.Length]);
    }

    [Fact]
    public void Compile_WritePngToNullBufferWriter_Throws()
    {
        using var result = _compiler.Compile("PNG null stream test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(
            () => result.WritePngTo((IBufferWriter<byte>)null!, 0));
    }


    [Fact]
    public void Compile_WritePdfToStream()
    {
        using var result = _compiler.Compile("PDF stream test.");
        Assert.True(result.IsSuccess);

        using var ms = new MemoryStream();
        result.WritePdfTo(ms);

        Assert.True(ms.Length > PdfSignature.Length);

        Span<byte> pdf = stackalloc byte[PdfSignature.Length];
        ms.Position = 0;
        ms.ReadExactly(pdf);

        Assert.Equal(PdfSignature, pdf);
    }

    [Fact]
    public void Compile_WritePdfToNullStream_Throws()
    {
        using var result = _compiler.Compile("PDF null stream test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(
            () => result.WritePdfTo((Stream)null!));
    }

    [Fact]
    public void Compile_WritePdfToBufferWriter()
    {
        using var result = _compiler.Compile("PDF buffer writer test.");
        Assert.True(result.IsSuccess);

        var bw = new ArrayBufferWriter<byte>();
        result.WritePdfTo(bw);

        Assert.True(bw.WrittenCount > PdfSignature.Length);
        Assert.Equal(PdfSignature, bw.WrittenSpan[..PdfSignature.Length]);
    }

    [Fact]
    public void Compile_WritePdfToNullBufferWriter_Throws()
    {
        using var result = _compiler.Compile("PDF null stream test.");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentNullException>(
            () => result.WritePdfTo((IBufferWriter<byte>)null!));
    }

    [Fact]
    public void Compile_NullSource_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => _compiler.Compile(null!));
    }

    [Fact]
    public void CompileFile_MissingFile_ThrowsFileNotFound()
    {
        Assert.Throws<FileNotFoundException>(
            () => _compiler.CompileFile("nonexistent.typ"));
    }

    [Fact]
    public void Dispose_PreventsFurtherUse()
    {
        var compiler = new TypstCompiler();
        compiler.Dispose();

        Assert.Throws<ObjectDisposedException>(
            () => compiler.Compile("test"));
    }

    [Fact]
    public void Result_Dispose_PreventsFurtherUse()
    {
        using var result = _compiler.Compile("test");
        result.Dispose();

        Assert.Throws<ObjectDisposedException>(result.ToPdf);
    }

    [Fact]
    public void GetSvgPage_OutOfRange_ThrowsArgumentOutOfRange()
    {
        using var result = _compiler.Compile("test");
        Assert.True(result.IsSuccess);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => result.GetSvgPage(-1));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => result.GetSvgPage(result.PageCount));
    }

    [Fact]
    public void SetRoot_NullPath_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => _compiler.SetRoot(null!));
    }

    [Fact]
    public void AddFontPath_NullPath_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => _compiler.AddFontPath(null!));
    }

    [Fact]
    public void Compile_MultiPageSource_PdfHasCorrectPageCount()
    {
        using var result = _compiler.Compile(MultiPageTypstSource);
        Assert.True(result.IsSuccess);

        var pageCount = result.PageCount;
        Assert.True(pageCount > 1);

        var pdf = result.ToPdf();
        Assert.NotNull(pdf);
        
        var pageCountFromPdf = GetPdfPageCount(pdf);
        Assert.Equal(pageCount, pageCountFromPdf);
    }
    
    [Fact]
    public void Compile_MultiPageSource_SlaHasCorrectPageCount()
    {
        using var result = _compiler.Compile(MultiPageTypstSource);
        Assert.True(result.IsSuccess);

        var pageCount = result.PageCount;
        Assert.True(pageCount > 1);

        var sla = result.ToSla();
        Assert.NotNull(sla);
        
        AssertValidSlaDocument(sla, pageCount);
    }

    [Fact]
    public void Compile_MultiPageSource_CanGenerateAllPngPages()
    {
        using var result = _compiler.Compile(MultiPageTypstSource);
        Assert.True(result.IsSuccess);

        var pageCount = result.PageCount;
        Assert.True(pageCount > 1);

        var bw = new ArrayBufferWriter<byte>();
        for (int i = 0; i < pageCount; ++i)
        {
            bw.Clear();
            result.WritePngTo(bw, i);
            
            Assert.Equal(PngSignature, bw.WrittenSpan[..PngSignature.Length]);
        }
    }

    [Fact]
    public void Compile_MultiPageSource_CanGenerateAllSvgPages()
    {
        using var result = _compiler.Compile(MultiPageTypstSource);
        Assert.True(result.IsSuccess);

        var pageCount = result.PageCount;
        Assert.True(pageCount > 1);

        var bw = new ArrayBufferWriter<char>();
        for (int i = 0; i < pageCount; ++i)
        {
            bw.Clear();
            result.WriteSvgPageTo(bw, i);

            Assert.Contains("<svg", bw.WrittenSpan);
        }
    }

    private static void AssertValidSlaDocument(string slaSource, int pageCount)
    {
        var slaDoc = new XmlDocument();
        slaDoc.LoadXml(slaSource);
        Assert.NotNull(slaDoc.FirstChild);
        Assert.Equal(XmlNodeType.XmlDeclaration, slaDoc.FirstChild.NodeType);

        XmlElement? root = slaDoc.DocumentElement;
        Assert.NotNull(root);
        Assert.Equal("SCRIBUSUTF8NEW", root.Name);
        Assert.True(root.HasChildNodes);

        XmlNode? documentNode = root.SelectSingleNode("DOCUMENT");
        Assert.NotNull(documentNode);

        XmlAttribute? pagesAttribute = documentNode.Attributes?["ANZPAGES"];
        Assert.NotNull(pagesAttribute);
        Assert.Equal(pageCount, int.Parse(pagesAttribute.Value));
    }

    private static int GetPdfPageCount(ReadOnlySpan<byte> pdf)
    {
        char[] buffer = null!;
        try
        {
            buffer = ArrayPool<char>.Shared.Rent(Encoding.UTF8.GetCharCount(pdf));
            var written = Encoding.UTF8.GetChars(pdf, buffer.AsSpan());
            ReadOnlySpan<char> pdfText = buffer.AsSpan(0, written);

            int pageCount = 0;
            foreach (var _ in PdfPageCountRegex().EnumerateMatches(pdfText))
                ++pageCount;

            return pageCount;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }
}
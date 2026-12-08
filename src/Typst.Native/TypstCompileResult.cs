using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using Typst.Native.Interop;

namespace Typst.Native;

/// <summary>
/// Represents the result of a Typst compilation. Provides access to the
/// compiled output (PDF, SVG, PNG, SLA) or diagnostic information if
/// compilation failed.
/// </summary>
/// <remarks>
/// This object holds a reference to native memory. Dispose it when you are
/// done extracting outputs to free the underlying resources.
/// </remarks>
public sealed class TypstCompileResult : IDisposable
{
    private SafeResultHandle? _handle;
    private bool _disposed;

    internal TypstCompileResult(SafeResultHandle handle)
    {
        _handle = handle ?? throw new ArgumentNullException(nameof(handle));
    }

    /// <summary>
    /// Gets a value indicating whether the compilation succeeded.
    /// </summary>
    public bool IsSuccess
    {
        get
        {
            ThrowIfDisposed();
            return IsSuccessResult();
        }
    }

    /// <summary>
    /// Gets the number of pages in the compiled document.
    /// Returns <c>0</c> if the compilation failed.
    /// </summary>
    public int PageCount
    {
        get
        {
            ThrowIfDisposed();
            return GetPageCount();
        }
    }

    /// <summary>
    /// Gets the compiled output as a PDF byte array.
    /// </summary>
    /// <returns>A new byte array containing the PDF document.</returns>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the PDF could not be retrieved.
    /// </exception>
    public byte[] ToPdf()
    {
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData pdfData = GetPdfData();

        // Copy the data out so the caller owns it independently.
        return [.. pdfData.AsSpan()];
    }

    /// <summary>
    /// Gets the compiled output as a PDF and writes it to a stream.
    /// </summary>
    /// <param name="stream">The stream to write the PDF to.</param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the PDF could not be retrieved.
    /// </exception>
    public void WritePdfTo(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData pdfData = GetPdfData();

        stream.Write(pdfData.AsSpan());
    }

    /// <summary>
    /// Gets the compiled output as a PDF and writes it to a buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer to write the PDF to.</param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the PDF could not be retrieved.
    /// </exception>
    public void WritePdfTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData pdfData = GetPdfData();
        
        writer.Write(pdfData.AsSpan());
    }

    /// <summary>
    /// Gets the SVG output for a specific page.
    /// </summary>
    /// <param name="pageIndex">The 0-based page index.</param>
    /// <returns>The SVG markup as a string.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown if <paramref name="pageIndex"/> is out of range.
    /// </exception>
    public string GetSvgPage(int pageIndex)
    {
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData svgData = GetSvgPageData(pageIndex);

        return Encoding.UTF8.GetString(svgData.AsSpan());
    }
    
    /// <summary>
    /// Gets the SVG output for a specific page and writes it to a buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer to write the SVG data to.</param>
    /// <param name="pageIndex">The 0-based page index.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown if <paramref name="pageIndex"/> is out of range.
    /// </exception>
    public void WriteSvgPageTo(IBufferWriter<char> writer, int pageIndex)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData svgData = GetSvgPageData(pageIndex);

        ReadOnlySpan<byte> svgSpan = svgData.AsSpan();
        int count = Encoding.UTF8.GetCharCount(svgSpan);
        Span<char> buffer = writer.GetSpan(count);
        
        int written = Encoding.UTF8.GetChars(svgSpan, buffer);
        writer.Advance(written);
    }

    /// <summary>
    /// Renders a page to a PNG image.
    /// </summary>
    /// <param name="pageIndex">The 0-based page index.</param>
    /// <param name="pixelsPerPoint">
    /// The resolution as pixels per typographic point. The default of
    /// <c>2.0</c> corresponds to 144 DPI (the Typst CLI default).
    /// </param>
    /// <returns>A new byte array containing the PNG image.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown if <paramref name="pageIndex"/> is out of range or
    /// <paramref name="pixelsPerPoint"/> is not a positive finite number.
    /// </exception>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or PNG encoding failed.
    /// </exception>
    public byte[] RenderPng(int pageIndex, float pixelsPerPoint = 2.0f)
    {
        return RenderPngCore<object?, byte[]>(
            pageIndex,
            pixelsPerPoint,
            state: null,
            static (span, _) => [.. span]);
    }

    /// <summary>
    /// Renders a page to PNG and writes it to a stream.
    /// </summary>
    /// <param name="stream">The stream to write the PNG to.</param>
    /// <param name="pageIndex">The 0-based page index.</param>
    /// <param name="pixelsPerPoint">
    /// The resolution as pixels per typographic point (2.0 ≈ 144 DPI).
    /// </param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or PNG encoding failed.
    /// </exception>
    public void WritePngTo(Stream stream, int pageIndex, float pixelsPerPoint = 2.0f)
    {
        ArgumentNullException.ThrowIfNull(stream);

        RenderPngCore(
            pageIndex,
            pixelsPerPoint,
            state: stream,
            static (span, s) =>
            {
                s.Write(span);
                
                return default(ValueTuple);
            });
    }
    
    /// <summary>
    /// Renders a page to PNG and writes it to a buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer to write the PNG to.</param>
    /// <param name="pageIndex">The 0-based page index.</param>
    /// <param name="pixelsPerPoint">
    /// The resolution as pixels per typographic point (2.0 ≈ 144 DPI).
    /// </param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or PNG encoding failed.
    /// </exception>
    public void WritePngTo(IBufferWriter<byte> writer, int pageIndex, float pixelsPerPoint = 2.0f)
    {
        ArgumentNullException.ThrowIfNull(writer);

        RenderPngCore(
            pageIndex,
            pixelsPerPoint,
            state: writer,
            static (span, w) =>
            {
                w.Write(span);
                
                return default(ValueTuple);
            });
    }

    /// <summary>
    /// Gets the compiled output as a Scribus SLA (XML) string.
    /// </summary>
    /// <returns>The full SLA document as a string.</returns>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the SLA could not be retrieved.
    /// </exception>
    public string ToSla()
    {
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData slaData = GetSlaData();

        return Encoding.UTF8.GetString(slaData.AsSpan());
    }

    /// <summary>
    /// Gets the compiled output as a Scribus SLA and writes it to a stream.
    /// </summary>
    /// <param name="stream">The stream to write the SLA to.</param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the SLA could not be retrieved.
    /// </exception>
    public void WriteSlaTo(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData slaData = GetSlaData();

        stream.Write(slaData.AsSpan());
    }
    
    /// <summary>
    /// Gets the compiled output as a Scribus SLA and writes it to a buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer to write the SLA to.</param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the SLA could not be retrieved.
    /// </exception>
    public void WriteSlaTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData slaData = GetSlaData();

        writer.Write(slaData.AsSpan());
    }

    /// <summary>
    /// Gets the compiled output as an HTML string.
    /// </summary>
    /// <returns>The full HTML document as a string.</returns>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the HTML could not be retrieved.
    /// </exception>
    public string ToHtml()
    {
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData htmlData = GetHtmlData();

        return Encoding.UTF8.GetString(htmlData.AsSpan());
    }

    /// <summary>
    /// Gets the compiled output as an HTML and writes it to a stream.
    /// </summary>
    /// <param name="stream">The stream to write the HTML to.</param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the HTML could not be retrieved.
    /// </exception>
    public void WriteHtmlTo(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData htmlData = GetHtmlData();

        stream.Write(htmlData.AsSpan());
    }
    
    /// <summary>
    /// Gets the compiled output as an HTML and writes it to a buffer writer.
    /// </summary>
    /// <param name="writer">The buffer writer to write the HTML to.</param>
    /// <exception cref="TypstException">
    /// Thrown if the compilation failed or the HTML could not be retrieved.
    /// </exception>
    public void WriteHtmlTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ThrowIfDisposed();
        EnsureSuccess();

        TypstResultData htmlData = GetHtmlData();

        writer.Write(htmlData.AsSpan());
    }

    /// <summary>
    /// Gets all diagnostics (errors and warnings) from the compilation.
    /// Returns an empty list for successful compilations.
    /// </summary>
    public unsafe IReadOnlyList<TypstDiagnostic> GetDiagnostics()
    {
        ThrowIfDisposed();

        int count = NativeMethods.typst_result_diagnostic_count(
            _handle!.DangerousGetHandle());

        if (count == 0)
            return Array.Empty<TypstDiagnostic>();

        var diagnostics = new TypstDiagnostic[count];
        for (int i = 0; i < count; i++)
        {
            int rc = NativeMethods.typst_result_get_diagnostic(
                _handle!.DangerousGetHandle(),
                i,
                out int severity,
                out byte* message,
                out int messageLen,
                out long line,
                out long column);

            if (rc != NativeMethods.TYPST_OK)
            {
                diagnostics[i] = new TypstDiagnostic(
                    DiagnosticSeverity.Error,
                    $"Failed to read diagnostic {i} (error code {rc})",
                    -1, -1);

                continue;
            }

            string msg = messageLen > 0
                ? Encoding.UTF8.GetString(message, messageLen)
                : string.Empty;

            diagnostics[i] = new TypstDiagnostic(
                (DiagnosticSeverity)severity, msg, line, column);
        }

        return diagnostics;
    }

    /// <summary>
    /// Convenience property that returns <see cref="GetDiagnostics"/>.
    /// </summary>
    public IReadOnlyList<TypstDiagnostic> Diagnostics => GetDiagnostics();

    // -----------------------------------------------------------------------
    // IDisposable
    // -----------------------------------------------------------------------

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _handle?.Dispose();
            _handle = null;
            _disposed = true;
        }
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private void EnsureSuccess()
    {
        if (!IsSuccessResult())
            throw new TypstException(
                "Compilation failed. Check Diagnostics for details.",
                NativeMethods.TYPST_ERR_COMPILE_FAILED);
    }

    private static void ThrowOnError(int rc, string context)
    {
        if (rc != NativeMethods.TYPST_OK)
            throw new TypstException($"{context} (native error code {rc}).", rc);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsSuccessResult() =>
        NativeMethods.typst_result_is_success(_handle!.DangerousGetHandle()) == 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetPageCount() =>
        NativeMethods.typst_result_page_count(_handle!.DangerousGetHandle());

    private unsafe TypstResultData GetPdfData()
    {
        int rc = NativeMethods.typst_result_get_pdf(
            _handle!.DangerousGetHandle(), out byte* data, out int len);

        ThrowOnError(rc, "Failed to retrieve PDF output");

        return new TypstResultData(data, len);
    }

    private unsafe TypstResultData GetSvgPageData(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= GetPageCount())
            throw new ArgumentOutOfRangeException(nameof(pageIndex));

        int rc = NativeMethods.typst_result_get_svg_page(
            _handle!.DangerousGetHandle(), pageIndex, out byte* data, out int len);

        ThrowOnError(rc, $"Failed to retrieve SVG for page {pageIndex}");

        return new TypstResultData(data, len);
    }

    private IntPtr RenderPngToBuffer(int pageIndex, float pixelsPerPoint)
    {
        if (pageIndex < 0 || pageIndex >= GetPageCount())
            throw new ArgumentOutOfRangeException(nameof(pageIndex));

        if (!float.IsFinite(pixelsPerPoint) || pixelsPerPoint <= 0f)
            throw new ArgumentOutOfRangeException(
                nameof(pixelsPerPoint), "Scale must be a positive finite number.");

        int rc = NativeMethods.typst_result_render_png(
            _handle!.DangerousGetHandle(), pageIndex, pixelsPerPoint, out IntPtr buffer);

        ThrowOnError(rc, $"Failed to render PNG for page {pageIndex}");

        return buffer;
    }

    private unsafe TypstResultData GetPngBufferData(IntPtr buffer)
    {
        int rc = NativeMethods.typst_buffer_get_data(buffer, out byte* data, out int len);
        ThrowOnError(rc, "Failed to read PNG buffer");

        return new TypstResultData(data, len);
    }

    private unsafe TypstResultData GetSlaData()
    {
        int rc = NativeMethods.typst_result_get_sla(
            _handle!.DangerousGetHandle(), out byte* data, out int len);

        ThrowOnError(rc, "Failed to retrieve SLA output");

        return new TypstResultData(data, len);
    }

    private unsafe TypstResultData GetHtmlData()
    {
        int rc = NativeMethods.typst_result_get_html(
            _handle!.DangerousGetHandle(), out byte* data, out int len);

        ThrowOnError(rc, "Failed to retrieve HTML output");

        return new TypstResultData(data, len);
    }

    private TResult RenderPngCore<TState, TResult>(int pageIndex, float pixelsPerPoint, TState state,
        SpanFunc<TState, TResult> func)
    {
        ThrowIfDisposed();
        EnsureSuccess();

        IntPtr buffer = RenderPngToBuffer(pageIndex, pixelsPerPoint);
        try
        {
            TypstResultData pngData = GetPngBufferData(buffer);

            return func(pngData.AsSpan(), state);
        }
        finally
        {
            NativeMethods.typst_buffer_free(buffer);
        }
    }

    private delegate TResult SpanFunc<in TState, out TResult>(ReadOnlySpan<byte> span, TState state);

    private readonly unsafe struct TypstResultData(byte* data, int length)
    {
        public ReadOnlySpan<byte> AsSpan() => new(data, length);
    }
}
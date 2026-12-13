using System.IO.Compression;

namespace Receipts.Receipts;

/// <summary>
/// How many pages a PDF has, counted from its bytes without a package: the objects <c>/Type /Page</c> (not <c>/Pages</c>) over the whole file; a file whose page objects sit inside compressed object streams is inflated stream by stream, with a cap
/// on what one stream and all together may grow to. The count is checked against the cancel (60 s). PdfPig, which milestone 2 brings, reads the pages for real; this count only keeps a hostile file out of the store.
/// </summary>
public static class PdfPages
{
    private const int Chunk = 1024 * 1024, Carry = 64;
    private const long InflateEach = 16L * 1024 * 1024, InflateAll = 64L * 1024 * 1024;

    /// <summary>The number of pages, or null when the stream is no PDF this reader understands.</summary>
    public static int? Count(Stream pdf, CancellationToken ct)
    {
        var plain = CountPlain(pdf, ct);
        if (plain > 0) return plain;
        pdf.Position = 0;
        var inflated = CountInStreams(pdf, ct);
        return inflated > 0 ? inflated : null;
    }

    /// <summary>Counts <c>/Type</c>, white space, <c>/Page</c> and a byte that is not <c>s</c>, in one pass over the stream.</summary>
    internal static int CountPlain(Stream s, CancellationToken ct)
    {
        var count = 0;
        var buffer = new byte[Chunk + Carry];
        var kept = 0;
        int read;
        while ((read = s.Read(buffer, kept, Chunk)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            var span = buffer.AsSpan(0, kept + read);
            var atEnd = read < Chunk;
            count += CountIn(span, atEnd, out var consumed);
            kept = span.Length - consumed;
            if (kept > 0) span[consumed..].CopyTo(buffer);
        }
        return count;
    }

    private static int CountIn(ReadOnlySpan<byte> span, bool atEnd, out int consumed)
    {
        var count = 0;
        var from = 0;
        var limit = atEnd ? span.Length : span.Length - Carry;
        while (from < limit)
        {
            var at = span[from..].IndexOf("/Type"u8);
            if (at < 0 || from + at >= limit) { consumed = limit; return count; }
            var i = from + at + 5;
            while (i < span.Length && span[i] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t') i++;
            if (i + 5 <= span.Length && span.Slice(i, 5).SequenceEqual("/Page"u8) && (i + 5 == span.Length || span[i + 5] != (byte)'s')) count++;
            from += at + 5;
        }
        consumed = Math.Max(limit, 0);
        return count;
    }

    private static int CountInStreams(Stream pdf, CancellationToken ct)
    {
        using var all = new MemoryStream();
        pdf.CopyTo(all);
        var bytes = all.GetBuffer().AsSpan(0, (int)all.Length);
        var count = 0;
        long total = 0;
        var from = 0;
        while (from < bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            var at = bytes[from..].IndexOf("stream"u8);
            if (at < 0) break;
            var start = from + at + 6;
            if (start < bytes.Length && bytes[start] == (byte)'\r') start++;
            if (start < bytes.Length && bytes[start] == (byte)'\n') start++;
            var end = bytes[start..].IndexOf("endstream"u8);
            if (end < 0) break;
            from = start + end + 9;
            if (end < 8) continue;
            try
            {
                using var input = new MemoryStream(bytes.Slice(start, end).ToArray());
                using var z = new ZLibStream(input, CompressionMode.Decompress);
                using var inflated = new MemoryStream();
                var buf = new byte[81920];
                int n;
                while ((n = z.Read(buf)) > 0)
                {
                    inflated.Write(buf, 0, n);
                    total += n;
                    if (inflated.Length > InflateEach || total > InflateAll) return count;
                    ct.ThrowIfCancellationRequested();
                }
                inflated.Position = 0;
                count += CountPlain(inflated, ct);
            }
            catch (InvalidDataException) { /* a stream that is no zlib data: an image, a font; not ours */ }
        }
        return count;
    }
}

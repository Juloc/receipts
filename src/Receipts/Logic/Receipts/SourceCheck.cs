using Base.Web.Files;

namespace Receipts.Receipts;

/// <summary>Judges a stored original by reading its bytes from base's file store: the kind from the first bytes, the picture size from the header, the pages of a PDF, then <see cref="SourceRules"/>. Every read is bound to the cancel the caller gives (60 s).</summary>
internal static class SourceCheck
{
    /// <summary>The code of the refusal, or null when the file may stay. A file whose bytes are not there is refused as the wrong kind.</summary>
    public static string? Judge(FileDisk disk, Guid file, CancellationToken ct)
    {
        try
        {
            using var stream = disk.Open(file);
            if (stream is null) return SourceRules.BadKind;
            var buffer = new byte[ImageHeader.ReadBytes];
            var length = 0;
            int n;
            while (length < buffer.Length && (n = stream.Read(buffer, length, buffer.Length - length)) > 0) length += n;
            var head = buffer.AsSpan(0, length);
            var size = stream.Length;
            var kind = FileKinds.Sniff(head[..Math.Min(length, FileKinds.HeadBytes)]);
            (int, int)? image = kind is "image/jpeg" or "image/png" or "image/webp" ? ImageHeader.Read(head) : null;
            int? pages = null;
            if (kind == "application/pdf") { stream.Position = 0; pages = Base.Ocr.PdfPages.Count(stream, ct) is { Error: null } counted ? counted.Value : null; }
            return SourceRules.Refuse(head[..Math.Min(length, FileKinds.HeadBytes)], size, pages, image);
        }
        catch (IOException) { return SourceRules.BadKind; }
    }
}

namespace Receipts.Reading;

/// <summary>
/// One line of text as a reader gave it, with its box and how sure the reader is (1 for a text layer). The shape is that of the base's reader line (<c>Text, X0, Y0, X1, Y1, Confidence, Page</c>) so the
/// wiring is a plain map; this record is the parser's own input and nothing of the base's. The lines come in reading order, page after page.
/// </summary>
public sealed record ReadLine(string Text, float X0, float Y0, float X1, float Y1, float Confidence, int Page);

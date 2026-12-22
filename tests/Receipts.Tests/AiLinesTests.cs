using Receipts.Receipts;

namespace Receipts.Tests;

public class AiLinesTests
{
    private static StoredLine Old(string name, decimal amount, string origin, Guid? item = null) => new("item", name, 1, null, amount, origin, "raw " + name, 3, item, "l", null, null, 0.9f);

    private static CleanLine New(string name, decimal amount) => new(0, "item", name, 1, null, amount);

    [Fact]
    public void An_equal_line_keeps_its_origin_and_what_was_read_once_and_every_other_is_the_ais()
    {
        var item = Guid.NewGuid();
        var lines = AiLines.Origins([Old("Milch", 1.09m, "parser", item), Old("Brot", 3.00m, "person")], [New("Brot", 3.00m), New("Milch", 1.09m), New("Milch", 1.09m), New("Brot", 3.10m)]);

        Assert.Equal(["person", "parser", "ai", "ai"], lines.Select(l => l.Origin));
        Assert.Equal((item, "raw Milch", "l"), (lines[1].ItemId, lines[1].Raw, lines[1].Unit));
        Assert.Null(lines[2].ItemId);
        Assert.Null(lines[3].Raw);
        Assert.Empty(AiLines.Origins([Old("Milch", 1.09m, "parser")], []));
    }
}

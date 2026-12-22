namespace Receipts.Receipts;

/// <summary>Who wrote a line after the AI sent all lines, pure: a line that is as it was keeps its origin and what was read with it; every other line is the AI's, and the AI's lines teach nothing (R11).</summary>
internal static class AiLines
{
    public static List<NewLine> Origins(IReadOnlyList<StoredLine> before, IReadOnlyList<CleanLine> after)
    {
        var free = before.ToList();
        return after.Select(l =>
        {
            var at = free.FindIndex(o => o.Kind == l.Kind && o.Name == l.Name && o.Quantity == l.Quantity && o.UnitPrice == l.UnitPrice && o.Amount == l.Amount);
            if (at < 0) return new NewLine(l.Kind, l.Name, l.Quantity, l.UnitPrice, l.Amount, "ai");
            var o = free[at];
            free.RemoveAt(at);
            return new NewLine(l.Kind, l.Name, l.Quantity, l.UnitPrice, l.Amount, o.Origin) { Raw = o.Raw, SourceIndex = o.SourceIndex, ItemId = o.ItemId, Unit = o.Unit, PackQty = o.PackQty, PackUnit = o.PackUnit, Certainty = o.Certainty };
        }).ToList();
    }
}

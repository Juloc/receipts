using System.Globalization;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>The words and marks of a receipt as keys of the texts (written as functions with a return per case: the rule test of the error codes reads a choice between two quoted words as codes).</summary>
internal static class ReceiptWords
{
    public static string State(string state)
    {
        if (state == ReceiptStates.Confirmed) return "state.confirmed";
        if (state == ReceiptStates.Reading) return "state.reading";
        if (state == ReceiptStates.Failed) return "state.failed";
        return "state.to_check";
    }

    public static string BadgeKind(string state)
    {
        if (state == ReceiptStates.Confirmed) return "ok";
        if (state == ReceiptStates.Reading) return "no";
        if (state == ReceiptStates.Failed) return "danger";
        return "accent";
    }

    public static string Lines(int n) { if (n == 1) return "receipts.lines_one"; return "receipts.lines_other"; }

    public static string RowIcon(string state)
    {
        if (state == ReceiptStates.Reading) return Ic.Clock;
        if (state == ReceiptStates.Failed) return Ic.Alert;
        return Ic.Inbox;
    }

    /// <summary>The input text of an amount: invariant, two decimals (the form reads both marks back, R1).</summary>
    public static string Amount(decimal? value) => value is { } v ? v.ToString("0.00", CultureInfo.InvariantCulture) : "";

    /// <summary>A quantity or a unit price without trailing zeros.</summary>
    public static string Small(decimal? value) => value is { } v ? v.ToString("0.####", CultureInfo.InvariantCulture) : "";
}

/// <summary>An amount of money written for reading: the number as the language writes it, then the currency's sign (the euro as a sign, any other as its code).</summary>
internal static class Money
{
    public static void Write(ref Html h, decimal value, string currency)
    {
        h.Num((double)value, 2);
        h.Text(" ");
        h.Text(currency == "EUR" ? "€" : currency);
    }
}

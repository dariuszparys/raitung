namespace Raitung;

/// <summary>
/// BG-X-41 The exchange rate that the supplier used for the VAT accounting currency, in Factur-X EXTENDED. It is evidence:
/// no total is derived from it, and it is separate from the currencies of the invoice (BT-5, BT-6) and their totals.
/// </summary>
public sealed record CurrencyExchange
{
    /// <summary>BT-X-258 Currency to convert from (ISO 4217).</summary>
    public required string SourceCurrencyCode { get; init; }

    /// <summary>BT-X-259 Currency to convert to (ISO 4217).</summary>
    public required string TargetCurrencyCode { get; init; }

    /// <summary>BT-X-260 Rate as supplied, with all its digits: units of the target currency for one unit of the source currency.</summary>
    public required decimal Rate { get; init; }

    /// <summary>BT-X-261 Date of the rate.</summary>
    public DateOnly? Date { get; init; }
}

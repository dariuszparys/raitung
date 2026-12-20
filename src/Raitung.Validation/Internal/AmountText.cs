using System.Globalization;

namespace Raitung.Validation.Internal;

internal static class AmountText
{
    internal static AmountExplanation Create(InvoiceField field, bool missing, decimal? actual, decimal? expected,
        decimal? alternative, AmountRange? interval)
    {
        var (english, german) = field.Term switch
        {
            "BT-106" => ("Check the sum of line net amounts (BT-131).", "Prüfen Sie die Summe der Nettobeträge der Rechnungspositionen (BT-131)."),
            "BT-107" => ("Check the sum of document allowances (BT-92).", "Prüfen Sie die Summe der Nachlässe auf Dokumentenebene (BT-92)."),
            "BT-108" => ("Check the sum of document charges (BT-99).", "Prüfen Sie die Summe der Zuschläge auf Dokumentenebene (BT-99)."),
            "BT-109" => ("Check the line total less allowances plus charges (BT-106 − BT-107 + BT-108).",
                "Prüfen Sie die Positionssumme abzüglich Nachlässen und zuzüglich Zuschlägen (BT-106 − BT-107 + BT-108)."),
            "BT-110" => ("Check the sum of VAT amounts (BT-117).", "Prüfen Sie die Summe der Umsatzsteuerbeträge (BT-117)."),
            "BT-112" => ("Check the net total and VAT in the invoice currency (BT-109 and BT-110).",
                "Prüfen Sie den Nettobetrag und die Umsatzsteuer in Rechnungswährung (BT-109 und BT-110)."),
            "BT-115" => ("Check gross less prepayments plus rounding (BT-112 − BT-113 + BT-114).",
                "Prüfen Sie den Bruttobetrag abzüglich Vorauszahlungen und zuzüglich Rundungsbetrag (BT-112 − BT-113 + BT-114)."),
            "BT-117" => ("Check this VAT group's taxable amount and rate (BT-116 and BT-119).",
                "Prüfen Sie den steuerpflichtigen Betrag und den Steuersatz dieser Umsatzsteuergruppe (BT-116 und BT-119)."),
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        return new(field, missing, actual, expected, alternative, interval, Describe(false, english), Describe(true, german));

        string Describe(bool de, string instruction)
        {
            var stored = missing ? (de ? "Der Betrag fehlt." : "The amount is missing.")
                : actual.HasValue ? (de ? $"Angegeben sind {Format(actual.Value)}." : $"The stated amount is {Format(actual.Value)}.")
                : (de ? "Der angegebene Betrag ist unklar." : "The stated amount is unclear.");
            string comparison;
            if (interval is { } range)
            {
                var value = range.AbsoluteValue ? (de ? "Absolutwert" : "absolute value") : (de ? "Betrag" : "amount");
                var bounds = $"{Format(range.Lower)} {(range.IncludesLower ? "≤" : "<")} {value} {(range.IncludesUpper ? "≤" : "<")} {Format(range.Upper)}";
                comparison = de ? $"Zulässig ist {bounds}." : $"The permitted range is {bounds}.";
            }
            else if (expected is { } target)
            {
                var second = alternative is { } other && target != other ? (de ? " oder " : " or ") + Format(other) : "";
                comparison = de ? $"Erwartet werden {Format(target)}{second}." : $"The expected amount is {Format(target)}{second}.";
            }
            else
            {
                comparison = de ? "Der Sollbetrag ist unklar." : "The expected amount is uncertain.";
            }

            if (actual is 0m && expected is 0m && decimal.IsNegative(actual.Value) != decimal.IsNegative(expected.Value))
            {
                comparison += de ? " Saxon unterscheidet hier zwischen positiver und negativer Null."
                    : " Saxon distinguishes positive and negative zero here.";
            }

            return $"{field.Term} ({field.Path}). {instruction} {stored} {comparison}";

            string Format(decimal amount)
            {
                var text = amount.ToString("0.00##########################", CultureInfo.InvariantCulture);
                if (amount == 0m && decimal.IsNegative(amount))
                {
                    text = "-" + text;
                }

                return de ? text.Replace('.', ',') : text;
            }
        }
    }
}

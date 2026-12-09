using System.Globalization;

namespace Raitung.Pdf.Rendering;

internal sealed class DisplayBuilder(string rowProperty, string source, string label, InvoicePdfLanguage language, List<DisplayProblem> problems)
{
    private static readonly NumberFormatInfo s_germanNumbers = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };
    private readonly List<DisplayField> _fields = [];
    private readonly List<DisplayBuilder> _children = [];

    public DisplayBuilder Group(string property, string de, string en) => AddGroup(property, Path(property), de, en);

    public DisplayBuilder GroupAt(string property, int index, string de, string en) =>
        AddGroup(property, string.Create(CultureInfo.InvariantCulture, $"{Path(property)}[{index}]"), de, en);

    private DisplayBuilder AddGroup(string property, string path, string de, string en)
    {
        var child = new DisplayBuilder(property, path, Label(de, en), language, problems);
        _children.Add(child);
        return child;
    }

    public void Text(string property, string de, string en, string? value, bool required = false)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            _fields.Add(new DisplayField(property, Path(property), Label(de, en), value));
        }
        else if (required)
        {
            Missing(property);
        }
    }

    public void Identifier(string property, string de, string en, Identifier? value)
    {
        if (value is null)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(value.Value))
        {
            Missing(property + ".Value");
            return;
        }

        Text(property, de, en, string.IsNullOrWhiteSpace(value.SchemeId) ? value.Value : $"{value.Value} [{value.SchemeId}]");
    }

    public void CardNumber(string? value)
    {
        const string property = nameof(PaymentCard.PrimaryAccountNumber);
        // BR-51 counts characters after XPath normalize-space. Keep the supplied text for an accepted number.
        var length = 0;
        var pendingSpace = false;
        foreach (var character in value.AsSpan().EnumerateRunes())
        {
            if (character.Value is ' ' or '\t' or '\r' or '\n')
            {
                pendingSpace = length > 0;
                continue;
            }

            length += pendingSpace ? 2 : 1;
            if (length > 10)
            {
                problems.Add(new(DisplayProblemKind.CardNumberTooLong, Path(property)));
                return;
            }

            pendingSpace = false;
        }

        Text(property, "Kartennummer", "Card number", value, required: true);
    }

    public void Date(string property, string de, string en, DateOnly? value, bool required = false) =>
        Text(property, de, en, value?.ToString(language == InvoicePdfLanguage.German ? "dd.MM.yyyy" : "d MMMM yyyy",
            CultureInfo.InvariantCulture), required);

    public void Number(string property, string de, string en, decimal? value, bool required = false) =>
        DecimalField(property, de, en, value, 0, "", required);

    public void Percent(string property, string de, string en, decimal? value, bool required = false) =>
        DecimalField(property, de, en, value, 0, " %", required);

    public void Price(string property, string de, string en, decimal? value, string currency, bool required = false) =>
        DecimalField(property, de, en, value, 0, " " + currency, required);

    public void Money(string property, string de, string en, decimal? value, string currency, bool required = false) =>
        DecimalField(property, de, en, value, 2, " " + currency, required);

    public void Missing(string property) => problems.Add(new(DisplayProblemKind.MissingValue, Path(property)));
    public void Unsupported(string property) => problems.Add(new(DisplayProblemKind.UnsupportedFinancialTerm, Path(property)));

    public DisplayRow Build()
    {
        var children = _children.Select(child => child.Build()).Where(child => child.Fields.Count > 0 || child.Children.Count > 0);
        return new DisplayRow(rowProperty, source, label, [.. _fields], [.. children]);
    }

    private void DecimalField(string property, string de, string en, decimal? value, int minimumScale, string suffix, bool required)
    {
        string? text = null;
        if (value is { } number)
        {
            var format = "N" + Math.Max(minimumScale, number.Scale).ToString(CultureInfo.InvariantCulture);
            var numbers = language == InvoicePdfLanguage.German ? s_germanNumbers : NumberFormatInfo.InvariantInfo;
            text = number.ToString(format, numbers) + suffix;
        }
        Text(property, de, en, text, required);
    }

    private string Path(string property) => source.Length == 0 ? property : source + "." + property;
    private string Label(string de, string en) => language == InvoicePdfLanguage.German ? de : en;
}

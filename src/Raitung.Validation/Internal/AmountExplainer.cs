using System.Globalization;
using Raitung.Schematron;
using Raitung.Schematron.XPath;

namespace Raitung.Validation.Internal;

/// <summary>Reads evidence only for failed assertions in rule sets with known semantics.</summary>
internal sealed class AmountExplainer
{
    private const string Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private const string Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private readonly bool _cii;
    private readonly XdmNode _root;
    private readonly XdmNode _transaction;
    private readonly XdmNode _settlement;
    private readonly XdmNode _summary;
    private readonly Dictionary<(int, int), (int Index, XdmNode Node)> _groups = [];
    private readonly string _amountNamespace;

    private AmountExplainer(bool cii, XdmNode root, XdmNode transaction, XdmNode settlement, XdmNode summary)
    {
        _cii = cii;
        _root = root;
        _transaction = transaction;
        _settlement = settlement;
        _summary = summary;
        _amountNamespace = cii ? Query.Ram : Query.Cbc;
        var groups = cii ? Children(settlement, Query.Ram, "ApplicableTradeTax")
            : Children(root, Cac, "TaxTotal").SelectMany(total => Children(total, Cac, "TaxSubtotal"));
        foreach (var group in groups)
        {
            _groups[(group.Line, group.Column)] = (_groups.Count, group);
        }
    }

    internal static ExplainedValidationReport Explain(InvoiceValidationReport report, XdmDocument? document)
    {
        AmountExplainer? reader = null;
        var paired = new List<ExplainedFinding>(report.Findings.Count);
        foreach (var finding in report.Findings)
        {
            AmountExplanation? explanation = null;
            if (finding is { Kind: IssueKind.BusinessRule, Outcome: FindingOutcome.Failed,
                    RuleId: "BR-CO-10" or "BR-CO-11" or "BR-CO-12" or "BR-CO-13" or "BR-CO-14" or "BR-CO-15" or "BR-CO-16" or "BR-CO-17" }
                && document?.Root.FirstElementChild is { } root
                && report.RuleSets.FirstOrDefault(set => set.Name == finding.Source)?.Version is { } version
                && (version == CenRules.TestedVersion && (finding.Source == RuleSource.CenCii.Name || finding.Source == RuleSource.CenUbl.Name)
                    || version is "1.09.2" or "1.10.0" && finding.Source?.StartsWith("Factur-X ", StringComparison.Ordinal) == true))
            {
                reader ??= Create(root, report.Syntax == InvoiceSyntax.Cii);
                explanation = reader?.Read(finding, version);
            }

            paired.Add(new(finding, explanation));
        }

        return new(report, paired.ToValueList());
    }

    private static AmountExplainer? Create(XdmNode root, bool cii)
    {
        var transaction = cii ? Only(root, Query.Rsm, "SupplyChainTradeTransaction") : root;
        var settlement = cii ? Only(transaction, Query.Ram, "ApplicableHeaderTradeSettlement") : root;
        var summary = cii ? Only(settlement, Query.Ram, "SpecifiedTradeSettlementHeaderMonetarySummation")
            : Only(root, Cac, "LegalMonetaryTotal");
        return transaction is null || settlement is null || summary is null
            ? null : new(cii, root, transaction, settlement, summary);
    }

    private AmountExplanation? Read(ValidationFinding finding, string version)
    {
        var line = _cii ? "LineTotalAmount" : "LineExtensionAmount";
        var net = _cii ? "TaxBasisTotalAmount" : "TaxExclusiveAmount";
        var gross = _cii ? "GrandTotalAmount" : "TaxInclusiveAmount";
        var binarySum = _cii && version != "1.10.0";
        switch (finding.RuleId)
        {
            case "BR-CO-10":
                return Total("BT-106", "LineNetTotal", line, Lines(binarySum));
            case "BR-CO-11":
                var allowances = Adjustments(false, version, binarySum, out var allowanceNegativeZero);
                return Total("BT-107", "AllowanceTotal", "AllowanceTotalAmount", allowances, negativeZero: allowanceNegativeZero);
            case "BR-CO-12":
                var charges = Adjustments(true, version, binarySum, out var chargeNegativeZero);
                return Total("BT-108", "ChargeTotal", "ChargeTotalAmount", charges, negativeZero: chargeNegativeZero);
            case "BR-CO-13":
                var allowance = Optional("AllowanceTotalAmount");
                var charge = Optional("ChargeTotalAmount");
                var exclusive = Required(line) - allowance + charge;
                var round = _cii || Present("AllowanceTotalAmount") || Present("ChargeTotalAmount");
                return Total("BT-109", "TaxExclusiveTotal", net, round ? Cents(exclusive) : exclusive);
            case "BR-CO-14":
                return VatTotal(finding, binarySum);
            case "BR-CO-15":
                var basis = Required(net);
                return Total("BT-112", "TaxInclusiveTotal", gross, Cents(basis + InvoiceVat()), _cii ? basis : null);
            case "BR-CO-16":
                var paid = _cii ? "TotalPrepaidAmount" : "PrepaidAmount";
                var rounding = Optional(_cii ? "RoundingAmount" : "PayableRoundingAmount");
                var outstanding = Required(gross) - Optional(paid);
                if (!_cii && Present(paid))
                {
                    outstanding = Cents(outstanding);
                }

                var due = outstanding + rounding;
                if (!_cii && Present("PayableRoundingAmount"))
                {
                    // UBL rounds the difference between payable and BT-114. A sub-cent target on
                    // the other side cannot equal that rounded result. XPath half ties go upwards.
                    if (outstanding?.Scale > 2)
                    {
                        due = null;
                    }
                    else if (due is { Scale: > 2 } center)
                    {
                        var halfCent = BigDecimal.Create(5, 3);
                        var interval = Exact(center - halfCent) is { } lower && Exact(center + halfCent) is { } upper
                            ? new AmountRange(lower, upper, true, false, false) : null;
                        return AmountText.Create(new("Totals.AmountDue", "BT-115"), !Present("PayableAmount"),
                            Actual(Only(_summary, Query.Cbc, "PayableAmount")), null, null, interval);
                    }
                }

                return Total("BT-115", "AmountDue", _cii ? "DuePayableAmount" : "PayableAmount", due);
            case "BR-CO-17":
                return VatGroup(finding);
            default:
                return null;
        }

        BigDecimal? Required(string name) => Number(Only(_summary, _amountNamespace, name));
        bool Present(string name) => Children(_summary, _amountNamespace, name).Any();
        BigDecimal? Optional(string name) => Present(name) ? Required(name) : BigDecimal.Zero;

        AmountExplanation Total(string term, string property, string element, BigDecimal? expected,
            BigDecimal? alternative = null, bool negativeZero = false)
        {
            var actual = Only(_summary, _amountNamespace, element);
            return AmountText.Create(new("Totals." + property, term), !Present(element), Actual(actual),
                Exact(expected, negativeZero), Exact(alternative), null);
        }
    }

    private BigDecimal? Lines(bool binarySum)
    {
        if (!_cii)
        {
            var lines = _root.Document.Nodes.Where(n => n.IsElement && n.NamespaceUri == Cac && n.LocalName is "InvoiceLine" or "CreditNoteLine");
            return Sum(lines.Select(line => Only(line, Query.Cbc, "LineExtensionAmount")), false, out _);
        }

        var items = Children(_transaction, Query.Ram, "IncludedSupplyChainTradeLineItem");
        return Sum(items.Select(item =>
        {
            var settlement = Only(item, Query.Ram, "SpecifiedLineTradeSettlement");
            var total = Only(settlement, Query.Ram, "SpecifiedTradeSettlementLineMonetarySummation");
            return Only(total, Query.Ram, "LineTotalAmount");
        }), binarySum, out _, castBeforeRounding: true);
    }

    private BigDecimal? Adjustments(bool charge, string version, bool binarySum, out bool negativeZero)
    {
        negativeZero = false;
        var entries = _cii ? Children(_settlement, Query.Ram, "SpecifiedTradeAllowanceCharge") : Children(_root, Cac, "AllowanceCharge");
        var amounts = new List<XdmNode?>();
        foreach (var entry in entries)
        {
            var flag = Only(entry, _amountNamespace, "ChargeIndicator");
            var raw = (_cii ? Only(flag, Udt, "Indicator") : flag)?.StringValue;
            if (version == "1.09.2" && raw is not ("true" or "false"))
            {
                continue;
            }

            if (raw?.Trim() is not ("true" or "false" or "1" or "0"))
            {
                return null;
            }

            if (charge == (raw.Trim() is "true" or "1"))
            {
                amounts.Add(Only(entry, _amountNamespace, _cii ? "ActualAmount" : "Amount"));
            }
        }

        var total = Sum(amounts, binarySum, out negativeZero);
        if (charge && version == "1.09.2")
        {
            var fees = Children(_settlement, Query.Ram, "SpecifiedLogisticsServiceCharge");
            total += Sum(fees.Select(f => Only(f, Query.Ram, "AppliedAmount")), true, out var feeNegativeZero);
            negativeZero &= feeNegativeZero;
        }

        return total;
    }

    private BigDecimal? InvoiceVat()
    {
        var currency = Only(_settlement, _amountNamespace, _cii ? "InvoiceCurrencyCode" : "DocumentCurrencyCode")?.StringValue;
        var amounts = _cii ? Children(_summary, Query.Ram, "TaxTotalAmount")
            : Children(_root, Cac, "TaxTotal").SelectMany(t => Children(t, Query.Cbc, "TaxAmount"));
        var matching = amounts.Where(n => n.Attributes.Any(a => a.NamespaceUri.Length == 0 && a.LocalName == "currencyID"
            && a.StringValue == currency)).Take(2).ToArray();
        return matching is [var amount] ? Number(amount) : null;
    }

    private AmountExplanation? VatTotal(ValidationFinding finding, bool binarySum)
    {
        var totals = _cii ? Children(_summary, Query.Ram, "TaxTotalAmount") : Children(_root, Cac, "TaxTotal");
        var context = totals.FirstOrDefault(n => n.Line == finding.LineNumber && n.Column == finding.LinePosition);
        if (context is null)
        {
            return null;
        }

        var amount = _cii ? context : Only(context, Query.Cbc, "TaxAmount");
        if (!_cii && amount is not null && amount.Attributes.FirstOrDefault(a => a.LocalName == "currencyID" && a.NamespaceUri.Length == 0)?.StringValue
            != Only(_root, Query.Cbc, "DocumentCurrencyCode")?.StringValue)
        {
            // A second tax total can be denominated in the accounting currency. Do not label it BT-110.
            return null;
        }

        var amounts = _cii ? Children(_settlement, Query.Ram, "ApplicableTradeTax").Select(t => Only(t, Query.Ram, "CalculatedAmount"))
            : Children(context, Cac, "TaxSubtotal").Select(t => Only(t, Query.Cbc, "TaxAmount"));
        var total = Sum(amounts, binarySum, out var negativeZero);
        return AmountText.Create(new("Totals.VatTotal", "BT-110"), amount is null, Actual(amount),
            Exact(total, negativeZero), null, null);
    }

    private AmountExplanation? VatGroup(ValidationFinding finding)
    {
        if (!_groups.TryGetValue((finding.LineNumber ?? 0, finding.LinePosition ?? 0), out var group))
        {
            return null;
        }

        var field = new InvoiceField(FormattableString.Invariant($"VatBreakdown[{group.Index}].TaxAmount"), "BT-117");
        var name = _cii ? "CalculatedAmount" : "TaxAmount";
        var amount = Only(group.Node, _amountNamespace, name);
        var category = _cii ? group.Node : Only(group.Node, Cac, "TaxCategory");
        var scheme = _cii ? Only(category, Query.Ram, "TypeCode") : Only(Only(category, Cac, "TaxScheme"), Query.Cbc, "ID");
        AmountRange? interval = null;
        if (string.Equals(scheme?.StringValue.Trim(), "VAT", StringComparison.OrdinalIgnoreCase))
        {
            var rates = Children(category, _amountNamespace, _cii ? "RateApplicablePercent" : "Percent").Take(2).ToArray();
            var rate = rates is [var node] ? Number(node) : null;
            if (rates.Length == 0 || rate is { } percent && Round(percent).IsZero)
            {
                interval = new(-0.5m, 0.5m, true, false, false);
            }
            else if (rate is { Sign: > 0 } positive
                && Number(Only(group.Node, _amountNamespace, _cii ? "BasisAmount" : "TaxableAmount")) is { } basis)
            {
                var magnitude = basis.Sign < 0 ? -basis : basis;
                var center = Round(magnitude * positive) * BigDecimal.Create(1, 2);
                if (Exact(center - BigDecimal.One) is { } lower && Exact(center + BigDecimal.One) is { } upper)
                {
                    interval = new(lower, upper, _cii, _cii, true);
                }
            }
        }

        return AmountText.Create(field, !Children(group.Node, _amountNamespace, name).Any(),
            Actual(amount), null, null, interval);
    }

    private static IEnumerable<XdmNode> Children(XdmNode? parent, string ns, string name) =>
        (parent?.Children ?? []).Where(n => n.IsElement && n.NamespaceUri == ns && n.LocalName == name);

    private static XdmNode? Only(XdmNode? parent, string ns, string name) =>
        Children(parent, ns, name).Take(2).ToArray() is [var one] ? one : null;

    // Bound the extra work and never present a rounded decimal as an exact source value.
    private static BigDecimal? Number(XdmNode? node) =>
        node is { StringValue.Length: <= 64 } && BigDecimal.TryParse(node.StringValue, out var value) ? value : null;

    private static decimal? Actual(XdmNode? node) =>
        Exact(Number(node), node is not null && node.StringValue.AsSpan().Trim().StartsWith("-".AsSpan(), StringComparison.Ordinal));

    private static decimal? Exact(BigDecimal? value, bool negativeZero = false)
    {
        if (value is not { Scale: <= 28 } number || !decimal.TryParse(number.ToString(), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var result) || result.Scale < number.Scale)
        {
            return null;
        }

        return negativeZero && result == 0m ? decimal.Negate(0m) : result;
    }

    private static BigDecimal Round(BigDecimal value) => ((DecimalValue)Functions.Round(new DecimalValue(value))).Value;

    private static BigDecimal? Cents(BigDecimal? value) => value is { } amount
        ? Round(amount * BigDecimal.FromInteger(100)) * BigDecimal.Create(1, 2) : null;

    // Some CII releases sum untyped XML amounts as doubles. BR-CO-10 casts that sum before scaling.
    private static BigDecimal? Sum(IEnumerable<XdmNode?> nodes, bool binarySum, out bool negativeZero, bool castBeforeRounding = false)
    {
        negativeZero = false;
        var total = BigDecimal.Zero;
        double? accumulated = null;
        foreach (var node in nodes)
        {
            if (Number(node) is not { } number)
            {
                return null;
            }

            if (binarySum)
            {
                // The engine starts with the first value. Adding an artificial +0 loses a leading -0.
                var next = Values.ToDouble(StringValue.Untyped(node!.StringValue));
                accumulated = accumulated.HasValue ? accumulated.Value + next : next;
            }
            else
            {
                total += number;
            }
        }

        var binary = accumulated ?? 0d;
        if (!binarySum || castBeforeRounding)
        {
            return Cents(binarySum ? BigDecimal.FromDouble(binary) : total);
        }

        var rounded = ((DoubleValue)Functions.Round(new DoubleValue(binary * 10d * 10d))).Value;
        negativeZero = rounded == 0d && double.IsNegative(rounded);
        return BigDecimal.FromDouble(rounded) * BigDecimal.Create(1, 2);
    }
}

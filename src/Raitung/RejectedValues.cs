using System.Runtime.CompilerServices;
using Raitung.CodeLists;

namespace Raitung;

/// <summary>What a target can hold beyond EN 16931.</summary>
/// <param name="Extended">The terms of Factur-X EXTENDED.</param>
/// <param name="Extended110">The terms that Factur-X 1.10 added to EXTENDED.</param>
/// <param name="LineExemption">A VAT exemption reason on a line (BT-X-96, BT-X-97).</param>
/// <param name="SubLines">The sub invoice lines of the XRechnung extension (BG-DEX-01).</param>
/// <param name="LoneDiscount">A price discount (BT-147) without its gross price (BT-148).</param>
internal readonly record struct TargetTerms(bool Extended, bool Extended110, bool LineExemption, bool SubLines, bool LoneDiscount);

/// <summary>
/// Removes what the writers refuse because the target has no place for it. A value that decides what the buyer owes stays, so
/// that the writer still refuses the invoice. The UBL package links this file.
/// </summary>
internal static class RejectedValues
{
    public static Invoice Remove(Invoice invoice, TargetTerms target)
    {
        var result = invoice with
        {
            Allowances = [.. invoice.Allowances.Select(item => Adjustment(item, target))],
            Charges = [.. invoice.Charges.Select(item => Adjustment(item, target))],
            LogisticsServiceCharges = target.Extended110 ? invoice.LogisticsServiceCharges
                : [.. invoice.LogisticsServiceCharges.Select(WithoutInclusiveTax)],
            VatBreakdown = target.Extended110 ? invoice.VatBreakdown
                : [.. invoice.VatBreakdown.Select(item => item with { TaxableAmountIncludingVat = null })],
            Lines = [.. invoice.Lines.Where(line => target.Extended || line.SubtypeCode is not (LineSubtypeCodes.Group or LineSubtypeCodes.Information)).Select(line => Line(line, target))],
        };
        return target.Extended ? result : result with
        {
            Payer = null,
            Invoicee = null,
            InvoiceIssuerReference = null,
            Quotation = null,
            CurrencyExchange = null,
            Payee = result.Payee is { } payee ? payee with { Details = null } : null,
            Delivery = result.Delivery is { } delivery ? delivery with { Details = null } : null,
            // What BT-113 doesn't cover would leave no trace of money that the buyer has already paid.
            AdvancePayments = Covers(result.Totals.PrepaidAmount, result.AdvancePayments) ? [] : result.AdvancePayments,
        };
    }

    // Payments with another sign than BT-113 count as not covered. Subtracting towards zero can't overflow.
    private static bool Covers(decimal? prepaid, ValueList<AdvancePayment> payments)
    {
        var rest = prepaid ?? 0m;
        var sign = Math.Sign(rest);
        foreach (var payment in payments)
        {
            if (payment.Amount == 0m)
            {
                continue;
            }

            if (Math.Sign(payment.Amount) != sign || Math.Abs(payment.Amount) > Math.Abs(rest))
            {
                return false;
            }

            rest -= payment.Amount;
        }

        return prepaid is not null || payments.Count == 0;
    }

    private static LogisticsServiceCharge WithoutInclusiveTax(LogisticsServiceCharge fee) =>
        fee with { Taxes = [.. fee.Taxes.Select(tax => tax with { AmountIncludingVat = null })] };

    private static DocumentAllowanceCharge Adjustment(DocumentAllowanceCharge item, TargetTerms target) => item with
    {
        AmountIncludingVat = target.Extended110 ? item.AmountIncludingVat : null,
        NonVatTaxCode = target.Extended ? item.NonVatTaxCode : null,
        VatExemptionReason = target.Extended ? item.VatExemptionReason : null,
        VatExemptionReasonCode = target.Extended ? item.VatExemptionReasonCode : null,
    };

    private static LineAllowanceCharge Adjustment(LineAllowanceCharge item, TargetTerms target) => item with
    {
        AmountIncludingVat = target.Extended110 ? item.AmountIncludingVat : null,
        NonVatTaxCode = target.Extended ? item.NonVatTaxCode : null,
    };

    private static InvoiceLine Line(InvoiceLine line, TargetTerms target)
    {
        var result = (InvoiceLine)Common(line, target) with { Price = Price(line.Price, target) };
        if (!target.LineExemption)
        {
            result = result with { VatExemptionReason = null, VatExemptionReasonCode = null };
        }

        return target.Extended ? result : result with
        {
            Quotation = null,
            ParentLineId = null,
            // The writer refuses an unknown subtype, because it could mean that the line isn't billed.
            SubtypeCode = result.SubtypeCode == LineSubtypeCodes.Detail ? null : result.SubtypeCode,
            AmountIncludingVat = null,
        };
    }

    private static SubInvoiceLine SubLine(SubInvoiceLine line, TargetTerms target) =>
        (SubInvoiceLine)Common(line, target) with { Price = line.Price is { } price ? Price(price, target) : null };

    private static InvoiceLineBase Common(InvoiceLineBase line, TargetTerms target)
    {
        if (line.SubLines.Count != 0 && target.SubLines && !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw new InvalidOperationException("The invoice line hierarchy (BG-DEX-01) is too deeply nested to copy.");
        }

        return line with
        {
            Item = Item(line.Item, target),
            Allowances = [.. line.Allowances.Select(item => Adjustment(item, target))],
            Charges = [.. line.Charges.Select(item => Adjustment(item, target))],
            SubLines = target.SubLines ? [.. line.SubLines.Select(child => SubLine(child, target))] : [],
        };
    }

    private static Item Item(Item item, TargetTerms target) => item with
    {
        Properties = [.. item.Properties.Select(property => Property(property, target)).OfType<ItemProperty>()],
        Instances = target.Extended ? item.Instances : [],
        Components = target.Extended ? item.Components : [],
    };

    private static ItemProperty? Property(ItemProperty property, TargetTerms target)
    {
        // Without its code list, a code can mean something else. Both go.
        var foreignList = !target.Extended110 && !string.IsNullOrWhiteSpace(property.TypeCodeListId);
        var result = target.Extended && !foreignList ? property : property with
        {
            TypeCode = null,
            TypeCodeListId = null,
            Measure = target.Extended ? property.Measure : null,
            MeasureUnitCode = target.Extended ? property.MeasureUnitCode : null,
        };

        // An attribute that had only a code or a measure would be left with half of its content.
        var incomplete = string.IsNullOrWhiteSpace(result.Name) || (string.IsNullOrWhiteSpace(result.Value) && result.Measure is null);
        return result != property && incomplete ? null : result;
    }

    private static PriceDetails Price(PriceDetails price, TargetTerms target)
    {
        // CII puts these values inside the gross price.
        var source = target.LoneDiscount || price.GrossPrice is not null ? price
            : price with { PriceDiscount = null, Adjustments = [], GrossPriceIncludingVat = null };
        var result = target.Extended110 ? source : source with
        {
            GrossPriceIncludingVat = null,
            GrossPriceVariations = [],
            NetPriceVariations = [],
            EffectiveNetPrice = null,
            Adjustments = [.. source.Adjustments.Select(item => item with { AmountIncludingVat = null })],
            NetPriceVat = price.NetPriceVat is { TaxAmount: not null, Rate: not null } vat && !string.IsNullOrWhiteSpace(vat.CategoryCode)
                ? vat with { PriceIncludingVat = null }
                : null,
        };
        if (target.Extended)
        {
            return result;
        }

        result = result with { NetPriceVat = null };

        // Without its adjustments, the gross price would contradict the net price. Beside a discount they are invalid input,
        // which the writer has to refuse.
        return result.Adjustments.Count == 0 || result.PriceDiscount is not null ? result
            : result with { Adjustments = [], GrossPrice = null };
    }
}

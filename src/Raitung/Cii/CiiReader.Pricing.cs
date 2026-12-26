namespace Raitung.Cii;

public static partial class CiiReader
{
    internal sealed partial class Reader
    {
        private void CheckSingle(bool alreadyPresent)
        {
            if (alreadyPresent)
            {
                throw Error($"{r.LocalName} occurs more than once in the same group.");
            }
        }

        private (string? OrderLine, LineQuotationReference? Quotation, Prices Prices) LineAgreement()
        {
            string? orderLine = null;
            LineQuotationReference? quotation = null;
            var prices = new Prices(Position());
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "BuyerOrderReferencedDocument":
                        orderLine = ReferencedDocumentValue().LineId;
                        break;
                    case "QuotationReferencedDocument" when _extended:
                        var (quotationId, line, date) = QuotationValue();
                        quotation = quotationId is null && line is null && date is null
                            ? null
                            : new LineQuotationReference { Id = quotationId, LineId = line, IssueDate = date };
                        break;
                    case "GrossPriceProductTradePrice":
                        prices.Gross.Add(PriceValue(PriceKind.Gross), "BT-148");
                        break;
                    case "NetPriceProductTradePrice":
                        prices.Net.Add(PriceValue(PriceKind.Net), "BT-146");
                        break;
                    case "EffectiveNetProductTradePrice" when _extended:
                        CheckSingle(prices.Effective is not null);
                        var price = PriceValue(PriceKind.Effective);
                        prices.Effective = new EffectiveNetPrice
                        {
                            Amount = price.Amount,
                            BaseQuantity = price.Basis,
                            BaseQuantityUnitCode = price.Unit,
                        };
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return (orderLine, quotation, prices);
        }

        private enum PriceKind { Gross, Net, Effective }

        private PriceData PriceValue(PriceKind kind)
        {
            var position = Position();
            var element = r.LocalName;
            string? type = null;
            decimal? amount = null;
            decimal? basis = null;
            string? unit = null;
            List<PriceAdjustment>? adjustments = null;
            TradeTaxData? vat = null;
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "TypeCode":
                        CheckSingle(type is not null);
                        type = Token();
                        if (kind == PriceKind.Effective || (_extended && type.Length == 0))
                        {
                            throw Error($"Invalid TypeCode on {element}.", position);
                        }

                        break;
                    case "ChargeAmount":
                        // D16B permits repeated amounts. Keep its established last-value mapping.
                        CheckSingle(_extended && amount is not null);
                        amount = DecimalValue();
                        break;
                    case "BasisQuantity":
                        CheckSingle(basis is not null);
                        unit = r.GetAttribute("unitCode")?.Trim();
                        basis = DecimalValue();
                        break;
                    case "AppliedTradeAllowanceCharge" when _extended || kind == PriceKind.Gross:
                        if (kind != PriceKind.Gross)
                        {
                            throw Error($"Only a gross price can carry price adjustments (BT-147 / BT-X-302), found {element}.");
                        }

                        var data = AllowanceChargeData(TaxUse.InclusiveAmount);
                        (adjustments ??= []).Add(new PriceAdjustment
                        {
                            IsCharge = data.IsCharge,
                            Amount = data.Amount,
                            BaseAmount = data.BaseAmount,
                            Percentage = data.Percentage,
                            ReasonCode = data.ReasonCode,
                            NonVatTaxCode = data.NonVatTaxCode,
                            Reason = data.Reason,
                            AmountIncludingVat = data.Tax?.IncludingVat,
                        });
                        break;
                    case "IncludedTradeTax" when _extended:
                        CheckSingle(vat is not null);
                        if (kind == PriceKind.Effective)
                        {
                            throw Error("The effective price (BT-X-623) cannot carry tax information.");
                        }

                        vat = TradeTaxValue(kind == PriceKind.Net ? TaxUse.NetPrice : TaxUse.InclusiveAmount);
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            var term = kind switch { PriceKind.Gross => "BT-148", PriceKind.Net => "BT-146", _ => "BT-X-623" };
            return new PriceData(position, type, amount ?? throw Error($"{element}/ChargeAmount ({term}) is missing.", position),
                basis, unit, adjustments?.ToValueList() ?? [], vat);
        }

        private sealed record PriceData(Position Position, string? Type, decimal Amount, decimal? Basis, string? Unit,
            ValueList<PriceAdjustment> Adjustments, TradeTaxData? Tax)
        {
            public PriceVat? NetVat() => Tax is null ? null : new PriceVat
            {
                TaxAmount = Tax.CalculatedAmount,
                CategoryCode = Tax.CategoryCode,
                Rate = Tax.Rate,
                ExemptionReason = Tax.ExemptionReason,
                ExemptionReasonCode = Tax.ExemptionReasonCode,
                PriceIncludingVat = Tax.IncludingVat,
            };
        }

        private sealed class PriceGroups
        {
            private PriceData? _applied;
            private List<PriceData>? _typed;

            public void Add(PriceData price, string term)
            {
                if ((_applied is null ? 0 : 1) + (_typed?.Count ?? 0) >= 3)
                {
                    throw Error($"More than three price groups for {term}.", price.Position);
                }

                if (price.Type is not null)
                {
                    (_typed ??= []).Add(price);
                }
                else if (_applied is not null)
                {
                    throw Error($"More than one applied price for {term}.", price.Position);
                }
                else
                {
                    _applied = price;
                }
            }

            // D16B also permits a TypeCode on its one price. Only EXTENDED interprets a lone typed
            // price as a variation. In particular it cannot stand in for the required applied net.
            public PriceData? Applied(bool extended) => !extended && _applied is null && _typed is [var single] ? single : _applied;

            public ValueList<T> Variations<T>(bool extended, Func<PriceData, T> convert) =>
                _typed is null || (!extended && _applied is null && _typed.Count == 1) ? [] : _typed.Select(convert).ToValueList();
        }

        private sealed class Prices(Position position)
        {
            public PriceGroups Gross { get; } = new();
            public PriceGroups Net { get; } = new();
            public EffectiveNetPrice? Effective { get; set; }

            public bool HasNet(bool extended) => Net.Applied(extended) is not null;

            public PriceDetails Build(bool extended)
            {
                var gross = Gross.Applied(extended);
                var net = Net.Applied(extended);
                if (extended && gross is not null && net is not null && (gross.Basis != net.Basis || gross.Unit != net.Unit))
                {
                    throw Error("Applied gross and net price bases must agree (BT-149 / BT-150, BR-FX-01 / BR-FX-02).", position);
                }

                // Preserve the established BT-147 representation for one simple applied discount.
                var adjustments = gross?.Adjustments ?? [];
                decimal? discount = null;
                if (!extended)
                {
                    discount = adjustments.LastOrDefault(item => !item.IsCharge)?.Amount;
                    adjustments = [];
                }
                else if (adjustments is [{ IsCharge: false, Percentage: null, BaseAmount: null, ReasonCode: null,
                    NonVatTaxCode: null, Reason: null, AmountIncludingVat: null } single])
                {
                    discount = single.Amount;
                    adjustments = [];
                }

                return new PriceDetails
                {
                    NetPrice = net?.Amount ?? 0m,
                    GrossPrice = gross?.Amount,
                    PriceDiscount = discount,
                    Adjustments = adjustments,
                    BaseQuantity = net?.Basis ?? gross?.Basis,
                    BaseQuantityUnitCode = net?.Basis is not null ? net.Unit : gross?.Unit,
                    GrossPriceIncludingVat = gross?.Tax?.IncludingVat,
                    NetPriceVat = net?.NetVat(),
                    GrossPriceVariations = Gross.Variations(extended, static p => new GrossPriceVariation
                    {
                        TypeCode = p.Type!,
                        Amount = p.Amount,
                        BaseQuantity = p.Basis,
                        BaseQuantityUnitCode = p.Unit,
                        Adjustments = p.Adjustments,
                        PriceIncludingVat = p.Tax?.IncludingVat,
                    }),
                    NetPriceVariations = Net.Variations(extended, static p => new NetPriceVariation
                    {
                        TypeCode = p.Type!,
                        Amount = p.Amount,
                        BaseQuantity = p.Basis,
                        BaseQuantityUnitCode = p.Unit,
                        Vat = p.NetVat(),
                    }),
                    EffectiveNetPrice = Effective,
                };
            }
        }

        private LogisticsServiceCharge LogisticsCharge()
        {
            var position = Position();
            string? description = null;
            decimal? amount = null;
            var taxes = new List<LogisticsChargeVat>();
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "Description":
                        CheckSingle(description is not null);
                        description = TextValue();
                        break;
                    case "AppliedAmount":
                        CheckSingle(amount is not null);
                        amount = DecimalValue();
                        break;
                    case "AppliedTradeTax":
                        var tax = TradeTaxValue(TaxUse.Logistics);
                        taxes.Add(new LogisticsChargeVat
                        {
                            CategoryCode = tax.RequiredCategory,
                            Rate = tax.Rate,
                            ExemptionReason = tax.ExemptionReason,
                            ExemptionReasonCode = tax.ExemptionReasonCode,
                            AmountIncludingVat = tax.IncludingVat,
                        });
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });

            return new LogisticsServiceCharge
            {
                Description = description ?? throw Error("Description (BT-X-271) is missing.", position),
                Amount = amount ?? throw Error("AppliedAmount (BT-X-272) is missing.", position),
                Taxes = taxes.Count != 0 ? taxes.ToValueList() : throw Error("AppliedTradeTax (BT-X-273-00) is missing.", position),
            };
        }
    }
}

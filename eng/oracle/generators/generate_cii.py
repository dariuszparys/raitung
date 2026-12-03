#!/usr/bin/env python3
"""Writes the 14 fixed synthetic CII test invoices of the oracle corpus cii-testdata.

Ported from the Schematron spike (spike/schematron/testdata/generate.py); the output is byte-identical.
All data is made up. Every file stays valid against the CII schema (D16B), so that the validators get as
far as the Schematron rules; the errors are only in the values.

Usage: python3 -I eng/oracle/generators/generate_cii.py <target-directory>
"""

import sys
from pathlib import Path
from xml.sax.saxutils import escape

HEADER = """<?xml version="1.0" encoding="UTF-8"?>
<!-- {comment} -->
<rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
                          xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"
                          xmlns:udt="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"
                          xmlns:qdt="urn:un:unece:uncefact:data:standard:QualifiedDataType:100">
  <rsm:ExchangedDocumentContext>
    <ram:GuidelineSpecifiedDocumentContextParameter>
      <ram:ID>urn:cen.eu:en16931:2017</ram:ID>
    </ram:GuidelineSpecifiedDocumentContextParameter>
  </rsm:ExchangedDocumentContext>
  <rsm:ExchangedDocument>
    <ram:ID>{number}</ram:ID>
    <ram:TypeCode>{type_code}</ram:TypeCode>
    <ram:IssueDateTime>
      <udt:DateTimeString format="102">20261203</udt:DateTimeString>
    </ram:IssueDateTime>
  </rsm:ExchangedDocument>
  <rsm:SupplyChainTradeTransaction>
"""

LINE = """    <ram:IncludedSupplyChainTradeLineItem>
      <ram:AssociatedDocumentLineDocument>
        <ram:LineID>{line_id}</ram:LineID>
      </ram:AssociatedDocumentLineDocument>
      <ram:SpecifiedTradeProduct>
        <ram:Name>{name}</ram:Name>
      </ram:SpecifiedTradeProduct>
      <ram:SpecifiedLineTradeAgreement>
        <ram:NetPriceProductTradePrice>
          <ram:ChargeAmount>{price}</ram:ChargeAmount>
        </ram:NetPriceProductTradePrice>
      </ram:SpecifiedLineTradeAgreement>
      <ram:SpecifiedLineTradeDelivery>
        <ram:BilledQuantity unitCode="{unit}">{quantity}</ram:BilledQuantity>
      </ram:SpecifiedLineTradeDelivery>
      <ram:SpecifiedLineTradeSettlement>
        <ram:ApplicableTradeTax>
          <ram:TypeCode>VAT</ram:TypeCode>
          <ram:CategoryCode>{category}</ram:CategoryCode>
          <ram:RateApplicablePercent>{rate}</ram:RateApplicablePercent>
        </ram:ApplicableTradeTax>
        <ram:SpecifiedTradeSettlementLineMonetarySummation>
          <ram:LineTotalAmount>{net}</ram:LineTotalAmount>
        </ram:SpecifiedTradeSettlementLineMonetarySummation>
      </ram:SpecifiedLineTradeSettlement>
    </ram:IncludedSupplyChainTradeLineItem>
"""

PARTIES = """    <ram:ApplicableHeaderTradeAgreement>
      <ram:SellerTradeParty>
        <ram:Name>Muster Lieferant GmbH</ram:Name>
        <ram:PostalTradeAddress>
          <ram:PostcodeCode>10115</ram:PostcodeCode>
          <ram:LineOne>Beispielweg 1</ram:LineOne>
          <ram:CityName>Berlin</ram:CityName>
          <ram:CountryID>{country}</ram:CountryID>
        </ram:PostalTradeAddress>
        <ram:SpecifiedTaxRegistration>
          <ram:ID schemeID="VA">DE123456789</ram:ID>
        </ram:SpecifiedTaxRegistration>
      </ram:SellerTradeParty>
      <ram:BuyerTradeParty>
        <ram:Name>Beispiel Kunde AG</ram:Name>
        <ram:PostalTradeAddress>
          <ram:PostcodeCode>50667</ram:PostcodeCode>
          <ram:LineOne>Probestraße 2</ram:LineOne>
          <ram:CityName>Köln</ram:CityName>
          <ram:CountryID>DE</ram:CountryID>
        </ram:PostalTradeAddress>
      </ram:BuyerTradeParty>
    </ram:ApplicableHeaderTradeAgreement>
    <ram:ApplicableHeaderTradeDelivery/>
    <ram:ApplicableHeaderTradeSettlement>
      <ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode>
"""

TAX = """      <ram:ApplicableTradeTax>
        <ram:CalculatedAmount>{amount}</ram:CalculatedAmount>
        <ram:TypeCode>VAT</ram:TypeCode>
        <ram:BasisAmount>{basis}</ram:BasisAmount>
        <ram:CategoryCode>{category}</ram:CategoryCode>
        <ram:RateApplicablePercent>{rate}</ram:RateApplicablePercent>
      </ram:ApplicableTradeTax>
"""

ALLOWANCE = """      <ram:SpecifiedTradeAllowanceCharge>
        <ram:ChargeIndicator>
          <udt:Indicator>{charge}</udt:Indicator>
        </ram:ChargeIndicator>
        <ram:ActualAmount>{amount}</ram:ActualAmount>
        <ram:Reason>{reason}</ram:Reason>
        <ram:CategoryTradeTax>
          <ram:TypeCode>VAT</ram:TypeCode>
          <ram:CategoryCode>{category}</ram:CategoryCode>
          <ram:RateApplicablePercent>{rate}</ram:RateApplicablePercent>
        </ram:CategoryTradeTax>
      </ram:SpecifiedTradeAllowanceCharge>
"""

PAYMENT = """      <ram:SpecifiedTradePaymentTerms>
        <ram:DueDateDateTime>
          <udt:DateTimeString format="102">20270102</udt:DateTimeString>
        </ram:DueDateDateTime>
      </ram:SpecifiedTradePaymentTerms>
      <ram:SpecifiedTradeSettlementHeaderMonetarySummation>
"""

FOOTER = """      </ram:SpecifiedTradeSettlementHeaderMonetarySummation>
    </ram:ApplicableHeaderTradeSettlement>
  </rsm:SupplyChainTradeTransaction>
</rsm:CrossIndustryInvoice>
"""

# Order of the total elements per the schema. A value can be a list: then the element is written several times.
TOTALS = ["LineTotalAmount", "ChargeTotalAmount", "AllowanceTotalAmount", "TaxBasisTotalAmount",
          "TaxTotalAmount", "GrandTotalAmount", "DuePayableAmount"]


def invoice(target, file, comment, lines, taxes, totals, allowances=(), type_code="380", country="DE"):
    """lines: (name, quantity, unit, price, net, category, rate); taxes: (amount, basis, category, rate);
    allowances: (is_charge, amount, reason, category, rate); totals: dict element name -> value or list."""
    parts = [HEADER.format(comment=escape(comment), number="R-" + file[:2], type_code=type_code)]
    for line_id, (name, quantity, unit, price, net, category, rate) in enumerate(lines, start=1):
        parts.append(LINE.format(line_id=line_id, name=escape(name), quantity=quantity, unit=unit, price=price,
                                 net=net, category=category, rate=rate))
    parts.append(PARTIES.format(country=country))
    for amount, basis, category, rate in taxes:
        parts.append(TAX.format(amount=amount, basis=basis, category=category, rate=rate))
    for charge, amount, reason, category, rate in allowances:
        parts.append(ALLOWANCE.format(charge="true" if charge else "false", amount=amount, reason=escape(reason),
                                      category=category, rate=rate))
    parts.append(PAYMENT)
    for element in TOTALS:
        if element in totals:
            values = totals[element] if isinstance(totals[element], list) else [totals[element]]
            attribute = ' currencyID="EUR"' if element == "TaxTotalAmount" else ""
            for value in values:
                parts.append(f"        <ram:{element}{attribute}>{value}</ram:{element}>\n")
    parts.append(FOOTER)
    (Path(target) / file).write_text("".join(parts), encoding="utf-8")


def totals(net, tax, gross, basis=None, due=None, **more):
    result = {"LineTotalAmount": net, "TaxBasisTotalAmount": basis or net, "TaxTotalAmount": tax,
              "GrandTotalAmount": gross, "DuePayableAmount": due or gross}
    result.update(more)
    return result


def write_all(target):
    """Writes the 14 fixed cases to the target directory; returns the number of files there."""
    target = Path(target)
    target.mkdir(parents=True, exist_ok=True)
    TWO_LINES = [("Beratung", "2", "HUR", "100.00", "200.00", "S", "19"),
                 ("Fachbuch", "1", "C62", "49.90", "49.90", "S", "7")]
    TWO_TAXES = [("38.00", "200.00", "S", "19"), ("3.49", "49.90", "S", "7")]

    invoice(target, "01-valid.xml", "Valid: two lines, two tax rates.",
            TWO_LINES, TWO_TAXES, totals("249.90", "41.49", "291.39"))

    invoice(target, "02-valid-allowance-charge.xml", "Valid: allowance and charge at document level.",
            [("Beratung", "2", "HUR", "100.00", "200.00", "S", "19")],
            [("37.05", "195.00", "S", "19")],
            totals("200.00", "37.05", "232.05", basis="195.00", ChargeTotalAmount="5.00", AllowanceTotalAmount="10.00"),
            allowances=[(False, "10.00", "Treuerabatt", "S", "19"), (True, "5.00", "Versand", "S", "19")])

    invoice(target, "03-valid-negative-amounts.xml", "Valid: correction with negative quantity and negative totals.",
            [("Beratung, Rücknahme", "-2", "HUR", "100.00", "-200.00", "S", "19"),
             ("Fachbuch, Rücknahme", "-1", "C62", "49.90", "-49.90", "S", "7")],
            [("-38.00", "-200.00", "S", "19"), ("-3.49", "-49.90", "S", "7")],
            totals("-249.90", "-41.49", "-291.39"), type_code="381")

    invoice(target, "04-wrong-totals.xml",
            "Invalid: sum of the lines, tax basis, grand total and amount due do not fit together "
            "(BR-CO-10, BR-CO-13, BR-CO-15, BR-CO-16).",
            TWO_LINES, TWO_TAXES,
            totals("250.00", "41.49", "291.00", basis="249.90", due="290.00"))

    invoice(target, "05-wrong-tax.xml",
            "Invalid: tax amount per rate and tax total wrong, the basis of the 7 % rate does not match the lines "
            "(BR-CO-14, BR-CO-17, BR-S-08, BR-S-09).",
            TWO_LINES,
            [("38.00", "200.00", "S", "19"), ("13.49", "59.90", "S", "7")],
            totals("249.90", "41.49", "291.39"))

    invoice(target, "06-rounding-1005.xml",
            "Edge case: line 1.005. As xs:double that is 1.00499999…; sum() computes in binary, so BR-CO-10 expects "
            "1.00 (computed in decimal it would be 1.01). BR-S-08 casts to xs:decimal and expects 1.01.",
            [("Kleinteil", "1", "C62", "1.005", "1.005", "S", "19")],
            [("0.19", "1.00", "S", "19")],
            totals("1.00", "0.19", "1.19"))

    invoice(target, "07-rounding-1005-decimal.xml",
            "Counter-check to 06: header total 1.01, as a purely decimal engine expects it. The oracle reports BR-CO-10.",
            [("Kleinteil", "1", "C62", "1.005", "1.005", "S", "19")],
            [("0.19", "1.01", "S", "19")],
            totals("1.01", "0.19", "1.20"))

    invoice(target, "08-rounding-0005.xml",
            "Edge case: line 0.005. As xs:double the value is slightly above 0.005, round() goes up: 0.01.",
            [("Kleinstteil", "1", "C62", "0.005", "0.005", "S", "19")],
            [("0.00", "0.01", "S", "19")],
            totals("0.01", "0.00", "0.01"))

    invoice(target, "09-rounding-negative-half.xml",
            "Edge case: -0.125 is exact as xs:double. round(-12.5) = -12 (halves towards +infinity), so -0.12. "
            "Commercial rounding would give -0.13.",
            [("Gutschrift Kleinteil", "-1", "C62", "0.125", "-0.125", "S", "19")],
            [("-0.02", "-0.12", "S", "19")],
            totals("-0.12", "-0.02", "-0.14"), type_code="381")

    invoice(target, "10-rounding-negative-half-commercial.xml",
            "Counter-check to 09: header total -0.13, as commercial rounding would give it. The oracle reports BR-CO-10.",
            [("Gutschrift Kleinteil", "-1", "C62", "0.125", "-0.125", "S", "19")],
            [("-0.02", "-0.13", "S", "19")],
            totals("-0.13", "-0.02", "-0.15"), type_code="381")

    invoice(target, "11-allowance-1005-double.xml",
            "Edge case without an xs:decimal cast: BR-CO-11 computes round(sum(allowances) * 10 * 10) purely in binary. "
            "1.005 * 10 * 10 = 100.49999999999999, so 1.00, not 1.01.",
            [("Beratung", "1", "HUR", "100.00", "100.00", "S", "19")],
            [("18.81", "99.00", "S", "19")],
            totals("100.00", "18.81", "117.81", basis="99.00", AllowanceTotalAmount="1.00"),
            allowances=[(False, "1.005", "Skonto vorab", "S", "19")])

    invoice(target, "12-too-many-decimals.xml",
            "Invalid: amounts arithmetically correct, but written with three decimal places "
            "(BR-DEC-12, BR-DEC-19, BR-DEC-23 and further BR-DEC).",
            [("Beratung", "2", "HUR", "100.00", "200.000", "S", "19"),
             ("Fachbuch", "1", "C62", "49.90", "49.90", "S", "7")],
            [("38.00", "200.000", "S", "19"), ("3.490", "49.90", "S", "7")],
            totals("249.90", "41.49", "291.390", basis="249.900"))

    invoice(target, "13-code-lists.xml",
            "Invalid: unknown document type, unknown unit of measure, unknown country "
            "(BR-CL-01, BR-CL-23, BR-CL-14).",
            [("Beratung", "2", "STUNDE", "100.00", "200.00", "S", "19"),
             ("Fachbuch", "1", "C62", "49.90", "49.90", "S", "7")],
            TWO_TAXES, totals("249.90", "41.49", "291.39"), type_code="999", country="XX")

    invoice(target, "14-duplicate-header-total.xml",
            "Special case: LineTotalAmount occurs twice in the header total (allowed by the schema). xs:decimal() over two "
            "values is a type error (XPTY0004): the rule runs into a runtime error instead of passing or failing.",
            TWO_LINES, TWO_TAXES,
            totals(["249.90", "249.90"], "41.49", "291.39"))
    return len(list(target.glob("*.xml")))


def main(argv):
    if len(argv) != 2:
        sys.exit("usage: generate_cii.py <target-directory>")
    count = write_all(argv[1])
    print(f"{count} CII test invoices in {argv[1]}")


if __name__ == "__main__":
    main(sys.argv)

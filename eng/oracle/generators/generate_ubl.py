#!/usr/bin/env python3
"""Writes the fixed synthetic UBL 2.1 test invoices and credit notes of the oracle corpus ubl-testdata.

A UBL port of the 14 fixed CII cases (generate_cii.py) with the same numeric pitfalls, plus a few documents for
the XRechnung extension and CVD branches. All data is made up. The structure follows the public XRechnung test
suite (Apache-2.0); nothing is taken from the CEN examples. The comment at the top of each file states the intent;
the expected oracle results are in tests/oracle/expected/ubl-testdata.tsv.

The module also holds the small UBL writer that random_ubl.py uses.

Usage: python3 -I eng/oracle/generators/generate_ubl.py <target-directory>
"""

import sys
from dataclasses import dataclass, field
from pathlib import Path
from xml.sax.saxutils import escape, quoteattr

NS_INVOICE = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
NS_CREDIT_NOTE = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"
NS_CAC = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
NS_CBC = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"

CEN = "urn:cen.eu:en16931:2017"
XR = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0"
XR_EXTENSION = XR + "#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0"
XR_CVD = XR + "#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9"
PEPPOL_BILLING = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"
SEPA_CREDITOR_ID = "DE98ZZZ09999999999"


# --- A tiny XML writer: E(name, *children, text=..., **attributes); None children are skipped. ---

def _flatten(children, into):
    for child in children:
        if isinstance(child, list):
            _flatten(child, into)
        elif child is not None:
            into.append(child)
    return into


def E(name, *children, text=None, **attributes):
    return (name, attributes, text, _flatten(children, []))


def render(element, depth=0):
    name, attributes, text, children = element
    pad = "  " * depth
    attrs = "".join(f" {key}={quoteattr(str(value))}" for key, value in attributes.items())
    if children:
        inner = "".join(render(child, depth + 1) for child in children)
        return f"{pad}<{name}{attrs}>\n{inner}{pad}</{name}>\n"
    if text is None:
        return f"{pad}<{name}{attrs}/>\n"
    return f"{pad}<{name}{attrs}>{escape(str(text))}</{name}>\n"


def amount(name, value, currency="EUR"):
    return E(name, text=value, currencyID=currency)


def iban(bank_code, account):
    """A German IBAN with correct check digits (ISO 13616, mod 97)."""
    bban = f"{bank_code:0>8}{account:0>10}"
    number = int(bban + "131400")  # D=13, E=14, check digits 00
    return f"DE{98 - number % 97:02d}{bban}"


def wrong_check_digits(value):
    digits = int(value[2:4])
    return f"{value[:2]}{(digits + 1) % 100:02d}{value[4:]}"


# --- The document model ---

@dataclass
class AllowanceCharge:
    charge: bool
    amount: str
    reason: str
    reason_code: str = None
    category: str = None  # only at document level
    rate: str = None
    base: str = None
    percent: str = None


@dataclass
class Line:
    name: str
    quantity: str
    unit: str
    price: str
    net: str
    category: str
    rate: str
    base_quantity: str = None
    gross: str = None  # price allowance: gross price, discount and net price (BT-148, BT-147, BT-146)
    discount: str = None
    allowances: list = field(default_factory=list)  # line level, AllowanceCharge without category
    period: tuple = None
    cvd: tuple = None  # (vehicle category, cva value)


@dataclass
class Payment:
    code: str  # 30, 58 or 59
    account: str
    mandate: str = None


@dataclass
class Document:
    file: str
    comment: str
    lines: list
    subtotals: list  # (taxable, tax, category, rate)
    tax_total: str
    totals: dict  # LegalMonetaryTotal element name -> value or list of values
    kind: str = "Invoice"  # or CreditNote
    type_code: str = None
    customization: str = XR
    profile: str = PEPPOL_BILLING
    number: str = None
    issue_date: str = "2026-12-03"
    due_date: str = "2027-01-02"
    allowances: list = field(default_factory=list)
    payment: Payment = None
    period: tuple = ("2026-11-01", "2026-11-30")  # BG-14; without it BR-DE-TMP-32 (information) fires
    delivery: tuple = None  # (date, city, postcode, country)
    seller_country: str = "DE"
    buyer_country: str = "DE"
    buyer_vat: str = None
    contract: str = None
    tender: str = None
    third_party_payments: list = field(default_factory=list)  # (type, amount, description)


TOTAL_ORDER = ["LineExtensionAmount", "TaxExclusiveAmount", "TaxInclusiveAmount", "AllowanceTotalAmount",
               "ChargeTotalAmount", "PrepaidAmount", "PayableRoundingAmount", "PayableAmount"]

EXEMPTION = {
    "E": ("VATEX-EU-132-1I", "Steuerbefreit nach § 4 Nr. 21 UStG"),
    "AE": ("VATEX-EU-AE", "Steuerschuldnerschaft des Leistungsempfängers"),
}


def tax_category(element, category, rate, with_exemption=False):
    exemption = EXEMPTION.get(category) if with_exemption else None
    return E(element,
             E("cbc:ID", text=category),
             E("cbc:Percent", text=rate) if rate is not None else None,
             E("cbc:TaxExemptionReasonCode", text=exemption[0]) if exemption else None,
             E("cbc:TaxExemptionReason", text=exemption[1]) if exemption else None,
             E("cac:TaxScheme", E("cbc:ID", text="VAT")))


def allowance_charge(item, with_category=True):
    return E("cac:AllowanceCharge",
             E("cbc:ChargeIndicator", text="true" if item.charge else "false"),
             E("cbc:AllowanceChargeReasonCode", text=item.reason_code) if item.reason_code else None,
             E("cbc:AllowanceChargeReason", text=item.reason),
             E("cbc:MultiplierFactorNumeric", text=item.percent) if item.percent else None,
             amount("cbc:Amount", item.amount),
             amount("cbc:BaseAmount", item.base) if item.base else None,
             tax_category("cac:TaxCategory", item.category, item.rate) if with_category and item.category else None)


def address(street, city, postcode, country):
    return E("cac:PostalAddress",
             E("cbc:StreetName", text=street) if street else None,
             E("cbc:CityName", text=city),
             E("cbc:PostalZone", text=postcode),
             E("cac:Country", E("cbc:IdentificationCode", text=country)))


def seller(doc):
    sepa = doc.payment is not None and doc.payment.code == "59"
    return E("cac:AccountingSupplierParty", E("cac:Party",
             E("cbc:EndpointID", text="rechnung@lieferant.example", schemeID="EM"),
             E("cac:PartyIdentification", E("cbc:ID", text=SEPA_CREDITOR_ID, schemeID="SEPA")) if sepa else None,
             E("cac:PartyName", E("cbc:Name", text="Muster Lieferant")),
             address("Beispielweg 1", "Berlin", "10115", doc.seller_country),
             E("cac:PartyTaxScheme", E("cbc:CompanyID", text="DE123456789"), E("cac:TaxScheme", E("cbc:ID", text="VAT"))),
             E("cac:PartyLegalEntity", E("cbc:RegistrationName", text="Muster Lieferant GmbH")),
             E("cac:Contact",
               E("cbc:Name", text="Erika Beispiel"),
               E("cbc:Telephone", text="+49 30 1234567"),
               E("cbc:ElectronicMail", text="erika.beispiel@lieferant.example"))))


def buyer(doc):
    return E("cac:AccountingCustomerParty", E("cac:Party",
             E("cbc:EndpointID", text="eingang@kunde.example", schemeID="EM"),
             address("Probestraße 2", "Köln", "50667", doc.buyer_country),
             E("cac:PartyTaxScheme", E("cbc:CompanyID", text=doc.buyer_vat),
               E("cac:TaxScheme", E("cbc:ID", text="VAT"))) if doc.buyer_vat else None,
             E("cac:PartyLegalEntity", E("cbc:RegistrationName", text="Beispiel Kunde AG"))))


def delivery(doc):
    if doc.delivery is None:
        return None
    date, city, postcode, country = doc.delivery
    return E("cac:Delivery",
             E("cbc:ActualDeliveryDate", text=date),
             E("cac:DeliveryLocation", E("cac:Address",
               E("cbc:StreetName", text="Lagerstraße 5"),
               E("cbc:CityName", text=city),
               E("cbc:PostalZone", text=postcode),
               E("cac:Country", E("cbc:IdentificationCode", text=country)))),
             E("cac:DeliveryParty", E("cac:PartyName", E("cbc:Name", text="Beispiel Kunde AG, Lager"))))


def payment_means(doc):
    payment = doc.payment
    if payment is None:
        return None
    if payment.code == "59":
        return E("cac:PaymentMeans",
                 E("cbc:PaymentMeansCode", text="59"),
                 E("cac:PaymentMandate",
                   E("cbc:ID", text=payment.mandate or "MANDAT-0815"),
                   E("cac:PayerFinancialAccount", E("cbc:ID", text=payment.account))))
    return E("cac:PaymentMeans",
             E("cbc:PaymentMeansCode", text=payment.code),
             E("cbc:PaymentID", text=doc.number),
             E("cac:PayeeFinancialAccount",
               E("cbc:ID", text=payment.account),
               E("cbc:Name", text="Muster Lieferant GmbH")))


def line_element(doc, index, line):
    credit = doc.kind == "CreditNote"
    price_allowance = None
    if line.discount is not None:
        price_allowance = E("cac:AllowanceCharge",
                            E("cbc:ChargeIndicator", text="false"),
                            amount("cbc:Amount", line.discount),
                            amount("cbc:BaseAmount", line.gross) if line.gross else None)
    classification = None
    properties = None
    if line.cvd:
        classification = E("cac:CommodityClassification",
                           E("cbc:ItemClassificationCode", text=line.cvd[0], listID="CVD"))
        properties = E("cac:AdditionalItemProperty", E("cbc:Name", text="cva"), E("cbc:Value", text=line.cvd[1]))
    item = E("cac:Item",
             E("cbc:Name", text=line.name),
             classification,
             tax_category("cac:ClassifiedTaxCategory", line.category, line.rate),
             properties)
    price = E("cac:Price",
              amount("cbc:PriceAmount", line.price),
              E("cbc:BaseQuantity", text=line.base_quantity, unitCode=line.unit) if line.base_quantity else None,
              price_allowance)
    period = E("cac:InvoicePeriod", E("cbc:StartDate", text=line.period[0]),
               E("cbc:EndDate", text=line.period[1])) if line.period else None
    return E("cac:CreditNoteLine" if credit else "cac:InvoiceLine",
             E("cbc:ID", text=str(index)),
             E("cbc:CreditedQuantity" if credit else "cbc:InvoicedQuantity", text=line.quantity, unitCode=line.unit),
             amount("cbc:LineExtensionAmount", line.net),
             period,
             [allowance_charge(a, with_category=False) for a in line.allowances],
             item,
             price)


def document(doc):
    credit = doc.kind == "CreditNote"
    type_code = doc.type_code or ("381" if credit else "380")
    number = doc.number or "R-" + doc.file[:2]
    doc.number = number
    totals = []
    for name in TOTAL_ORDER:
        if name in doc.totals:
            values = doc.totals[name] if isinstance(doc.totals[name], list) else [doc.totals[name]]
            totals.extend(amount("cbc:" + name, value) for value in values)
    subtotals = [E("cac:TaxSubtotal",
                   amount("cbc:TaxableAmount", taxable),
                   amount("cbc:TaxAmount", tax),
                   tax_category("cac:TaxCategory", category, rate, with_exemption=True))
                 for taxable, tax, category, rate in doc.subtotals]
    period = E("cac:InvoicePeriod", E("cbc:StartDate", text=doc.period[0]),
               E("cbc:EndDate", text=doc.period[1])) if doc.period else None
    references = [
        E("cac:OriginatorDocumentReference", E("cbc:ID", text=doc.tender)) if doc.tender else None,
        E("cac:ContractDocumentReference", E("cbc:ID", text=doc.contract)) if doc.contract else None,
    ]
    if credit:
        references.reverse()  # CreditNote: ContractDocumentReference comes before OriginatorDocumentReference
    third_party = [E("cac:PrepaidPayment",
                     E("cbc:ID", text=kind),
                     amount("cbc:PaidAmount", paid),
                     E("cbc:InstructionID", text=description))
                   for kind, paid, description in doc.third_party_payments]
    head = [
        E("cbc:CustomizationID", text=doc.customization),
        E("cbc:ProfileID", text=doc.profile),
        E("cbc:ID", text=number),
        E("cbc:IssueDate", text=doc.issue_date),
        None if credit else E("cbc:DueDate", text=doc.due_date),
        E("cbc:CreditNoteTypeCode" if credit else "cbc:InvoiceTypeCode", text=type_code),
        E("cbc:DocumentCurrencyCode", text="EUR"),
        E("cbc:BuyerReference", text="04011000-12345-03"),
        period,
        references,
        seller(doc),
        buyer(doc),
        delivery(doc),
        payment_means(doc),
        E("cac:PaymentTerms", E("cbc:Note", text="Zahlbar innerhalb von 30 Tagen ohne Abzug.")),
        third_party,
        [allowance_charge(a) for a in doc.allowances],
        E("cac:TaxTotal", amount("cbc:TaxAmount", doc.tax_total), subtotals),
        E("cac:LegalMonetaryTotal", totals),
        [line_element(doc, index, line) for index, line in enumerate(doc.lines, start=1)],
    ]
    root_name = "CreditNote" if credit else "Invoice"
    namespace = NS_CREDIT_NOTE if credit else NS_INVOICE
    body = "".join(render(child, 1) for child in E(root_name, head)[3])
    return (f'<?xml version="1.0" encoding="UTF-8"?>\n'
            f"<!-- {escape(doc.comment)} -->\n"
            f'<{root_name} xmlns="{namespace}"\n'
            f'  xmlns:cac="{NS_CAC}"\n'
            f'  xmlns:cbc="{NS_CBC}">\n'
            f"{body}</{root_name}>\n")


def write(target, doc):
    (Path(target) / doc.file).write_text(document(doc), encoding="utf-8")


def totals(net, tax_exclusive, tax_inclusive, payable=None, **more):
    result = {"LineExtensionAmount": net, "TaxExclusiveAmount": tax_exclusive, "TaxInclusiveAmount": tax_inclusive,
              "PayableAmount": payable or tax_inclusive}
    result.update(more)
    return result


# --- The fixed cases ---

IBAN_OK = iban("37040044", "0532013000")
TRANSFER = Payment("58", IBAN_OK)


def two_lines(net_first="200.00"):
    return [Line("Beratung", "2", "HUR", "100.00", net_first, "S", "19"),
            Line("Fachbuch", "1", "C62", "49.90", "49.90", "S", "7")]


TWO_SUBTOTALS = [("200.00", "38.00", "S", "19"), ("49.90", "3.49", "S", "7")]


def cases():
    yield Document(
        "01-valid.xml", "Valid XRechnung invoice: two lines, two tax rates, SEPA credit transfer.",
        two_lines(), TWO_SUBTOTALS, "41.49", totals("249.90", "249.90", "291.39"), payment=TRANSFER)

    yield Document(
        "02-valid-allowance-charge.xml",
        "Valid EN 16931 invoice: allowance (5 % of 200.00) and charge at document level, credit transfer (30).",
        [Line("Beratung", "2", "HUR", "100.00", "200.00", "S", "19")],
        [("195.00", "37.05", "S", "19")], "37.05",
        totals("200.00", "195.00", "232.05", AllowanceTotalAmount="10.00", ChargeTotalAmount="5.00"),
        customization=CEN, payment=Payment("30", IBAN_OK),
        allowances=[AllowanceCharge(False, "10.00", "Treuerabatt", "95", "S", "19", base="200.00", percent="5"),
                    AllowanceCharge(True, "5.00", "Versand", "FC", "S", "19")])

    yield Document(
        "03-valid-negative-amounts.xml",
        "Valid XRechnung credit note: correction with negative quantities and negative totals.",
        [Line("Beratung, Rücknahme", "-2", "HUR", "100.00", "-200.00", "S", "19"),
         Line("Fachbuch, Rücknahme", "-1", "C62", "49.90", "-49.90", "S", "7")],
        [("-200.00", "-38.00", "S", "19"), ("-49.90", "-3.49", "S", "7")], "-41.49",
        totals("-249.90", "-249.90", "-291.39"), kind="CreditNote", payment=TRANSFER)

    yield Document(
        "04-wrong-totals.xml",
        "Invalid: sum of the lines, tax basis, grand total and amount due do not fit together.",
        two_lines(), TWO_SUBTOTALS, "41.49", totals("250.00", "249.90", "291.00", payable="290.00"),
        payment=TRANSFER)

    yield Document(
        "05-wrong-tax.xml",
        "Invalid: tax amount per rate and tax total wrong, the basis of the 7 % rate does not match the lines.",
        two_lines(), [("200.00", "38.00", "S", "19"), ("59.90", "13.49", "S", "7")], "41.49",
        totals("249.90", "249.90", "291.39"), customization=CEN, payment=TRANSFER)

    yield Document(
        "06-rounding-1005.xml",
        "Edge case: line 1.005, header total 1.00. Unlike CII, the CEN UBL rule BR-CO-10 sums xs:decimal values: "
        "round(100.5) = 101, so it expects 1.01 and fires. The line amount also violates BR-DEC-23 and UBL-DT-01.",
        [Line("Kleinteil", "1", "C62", "1.005", "1.005", "S", "19")],
        [("1.00", "0.19", "S", "19")], "0.19", totals("1.00", "1.00", "1.19"), payment=TRANSFER)

    yield Document(
        "07-rounding-1005-decimal.xml",
        "Counter-check to 06: header total 1.01, as decimal arithmetic gives it; BR-CO-10 holds.",
        [Line("Kleinteil", "1", "C62", "1.005", "1.005", "S", "19")],
        [("1.01", "0.19", "S", "19")], "0.19", totals("1.01", "1.01", "1.20"), customization=CEN, payment=TRANSFER)

    yield Document(
        "08-rounding-0005.xml",
        "Edge case: line 0.005, header total 0.01 (decimal: round(0.5) = 1); BR-CO-10 holds.",
        [Line("Kleinstteil", "1", "C62", "0.005", "0.005", "S", "19")],
        [("0.01", "0.00", "S", "19")], "0.00", totals("0.01", "0.01", "0.01"), payment=TRANSFER)

    yield Document(
        "09-rounding-negative-half.xml",
        "Edge case, credit note: line -0.125, header total -0.12. round(-12.5) = -12 (halves towards +infinity), "
        "so BR-CO-10 holds; commercial rounding would give -0.13.",
        [Line("Gutschrift Kleinteil", "-1", "C62", "0.125", "-0.125", "S", "19")],
        [("-0.12", "-0.02", "S", "19")], "-0.02", totals("-0.12", "-0.12", "-0.14"),
        kind="CreditNote", customization=CEN, payment=TRANSFER)

    yield Document(
        "10-rounding-negative-half-commercial.xml",
        "Counter-check to 09, credit note: header total -0.13, as commercial rounding gives it; BR-CO-10 fires.",
        [Line("Gutschrift Kleinteil", "-1", "C62", "0.125", "-0.125", "S", "19")],
        [("-0.13", "-0.02", "S", "19")], "-0.02", totals("-0.13", "-0.13", "-0.15"),
        kind="CreditNote", payment=TRANSFER)

    yield Document(
        "11-allowance-1005-double.xml",
        "Edge case: document level allowance 1.005, allowance total 1.00. Unlike CII, BR-CO-11 in UBL casts to "
        "xs:decimal: round(100.5) = 101, so it expects 1.01 and fires.",
        [Line("Beratung", "1", "HUR", "100.00", "100.00", "S", "19")],
        [("99.00", "18.81", "S", "19")], "18.81",
        totals("100.00", "99.00", "117.81", AllowanceTotalAmount="1.00"), customization=CEN, payment=TRANSFER,
        allowances=[AllowanceCharge(False, "1.005", "Skonto vorab", "95", "S", "19")])

    yield Document(
        "12-too-many-decimals.xml",
        "Invalid: amounts arithmetically correct, but written with three decimal places.",
        two_lines("200.000"), [("200.000", "38.00", "S", "19"), ("49.90", "3.490", "S", "7")], "41.49",
        totals("249.90", "249.900", "291.390"), payment=TRANSFER)

    yield Document(
        "13-code-lists.xml",
        "Invalid: unknown document type, unknown unit of measure, unknown country.",
        [Line("Beratung", "2", "STUNDE", "100.00", "200.00", "S", "19"),
         Line("Fachbuch", "1", "C62", "49.90", "49.90", "S", "7")],
        TWO_SUBTOTALS, "41.49", totals("249.90", "249.90", "291.39"), type_code="999", seller_country="XX",
        customization=CEN, payment=TRANSFER)

    yield Document(
        "14-duplicate-header-total.xml",
        "Special case: LineExtensionAmount occurs twice in LegalMonetaryTotal (the UBL schema forbids that). "
        "xs:decimal() over two values is a type error (XPTY0004) in the rule on cac:LegalMonetaryTotal (BR-CO-10).",
        two_lines(), TWO_SUBTOTALS, "41.49", totals(["249.90", "249.90"], "249.90", "291.39"), payment=TRANSFER)

    yield Document(
        "15-valid-categories-delivery-debit.xml",
        "Valid XRechnung invoice: categories S, Z and E, delivery, line period, price allowance, line charge, "
        "SEPA direct debit (59).",
        [Line("Wartung", "3", "HUR", "80.00", "240.00", "S", "19", period=("2026-11-01", "2026-11-30")),
         Line("Brot", "10", "C62", "2.70", "27.50", "Z", "0", gross="3.00", discount="0.30",
              allowances=[AllowanceCharge(True, "0.50", "Verpackung", "ABL")]),
         Line("Heilbehandlung", "1", "C62", "120.00", "120.00", "E", "0")],
        [("240.00", "45.60", "S", "19"), ("27.50", "0.00", "Z", "0"), ("120.00", "0.00", "E", "0")], "45.60",
        totals("387.50", "387.50", "433.10"), payment=Payment("59", iban("50010517", "5407324924"), "MANDAT-4711"),
        period=("2026-11-01", "2026-11-30"), delivery=("2026-11-28", "Bonn", "53111", "DE"))

    yield Document(
        "16-valid-reverse-charge.xml",
        "Valid EN 16931 invoice: reverse charge (AE) next to a standard rated line, buyer with VAT identifier.",
        [Line("Montage", "1", "C62", "500.00", "500.00", "AE", "0"),
         Line("Material", "4", "C62", "25.00", "100.00", "S", "19")],
        [("500.00", "0.00", "AE", "0"), ("100.00", "19.00", "S", "19")], "19.00",
        totals("600.00", "600.00", "619.00"), customization=CEN, buyer_vat="DE987654321", payment=TRANSFER)

    yield Document(
        "17-iban-check-digit.xml",
        "Invalid IBAN check digit with payment means 58 (BR-DE-19).",
        two_lines(), TWO_SUBTOTALS, "41.49", totals("249.90", "249.90", "291.39"),
        payment=Payment("58", wrong_check_digits(IBAN_OK)))

    yield Document(
        "18-xr-extension.xml",
        "Valid XRechnung extension invoice (#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0).",
        two_lines(), TWO_SUBTOTALS, "41.49", totals("249.90", "249.90", "291.39"),
        customization=XR_EXTENSION, payment=TRANSFER)

    yield Document(
        "19-xr-extension-third-party-payment.xml",
        "XRechnung extension invoice with a third party payment (BG-DEX-09) of 50.00 added to the amount due: "
        "BR-DEX-09 holds, the CEN rule BR-CO-16 fires and UBL-CR-470 warns about PrepaidPayment; the KoSIT extension "
        "scenario re-grades both to information, so the validator accepts.",
        two_lines(), TWO_SUBTOTALS, "41.49", totals("249.90", "249.90", "291.39", payable="341.39"),
        customization=XR_EXTENSION, payment=TRANSFER,
        third_party_payments=[("Gutschein", "50.00", "Gutschein Nr. 12")])

    yield Document(
        "20-xr-cvd.xml",
        "XRechnung CVD invoice: tender and contract reference, a line with vehicle category and cva. The CEN rule "
        "BR-CL-13 rejects the scheme CVD; the KoSIT configuration re-grades it, so the validator accepts.",
        [Line("Elektrobus", "1", "C62", "400000.00", "400000.00", "S", "19", cvd=("M3", "zero-emission"))],
        [("400000.00", "76000.00", "S", "19")], "76000.00", totals("400000.00", "400000.00", "476000.00"),
        customization=XR_CVD, payment=TRANSFER, contract="V-2026-17", tender="LOS-3")

    yield Document(
        "21-xr-cvd-incomplete.xml",
        "Invalid XRechnung CVD invoice: no contract reference, unknown vehicle category, unknown cva value.",
        [Line("Elektrobus", "1", "C62", "400000.00", "400000.00", "S", "19", cvd=("X9", "green"))],
        [("400000.00", "76000.00", "S", "19")], "76000.00", totals("400000.00", "400000.00", "476000.00"),
        customization=XR_CVD, payment=TRANSFER, tender="LOS-3")


def write_all(target):
    target = Path(target)
    target.mkdir(parents=True, exist_ok=True)
    count = 0
    for doc in cases():
        write(target, doc)
        count += 1
    return count


def main(argv):
    if len(argv) != 2:
        sys.exit("usage: generate_ubl.py <target-directory>")
    count = write_all(argv[1])
    print(f"{count} UBL test documents in {argv[1]}")


if __name__ == "__main__":
    main(sys.argv)

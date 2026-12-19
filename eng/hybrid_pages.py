"""Business text of the synthetic supplied carriers, independent of the Raitung libraries."""
from pathlib import Path
import subprocess
import tempfile
import xml.etree.ElementTree as ET

from check_rendered_pages import EXPECTED, compare, page_files


PRICING = ("price-decrease", "price-adjustments", "price-rounding")
RENDERED = {
    "rendered-invoice-de": ("Rechnung RE-2026-1209", "Rechnungsdatum 09.12.2026 Lieferdatum 07.12.2026",
                            "A1 Büromöbel 10 Stück 120,00 EUR 19 % 1.200,00 EUR", "Umsatzsteuer 228,00 EUR",
                            "Bruttobetrag 1.428,00 EUR", "Bereits gezahlt 100,00 EUR", "Zahlbetrag 1.328,00 EUR"),
    "rendered-credit-note-en-short": ("Credit note CN-2026-1209", "Invoice number RE-2026-1209",
                                      "L01 Assembly 01 -2 pcs 11.125 GBP 19 % -22.25 GBP",
                                      "VAT total -4.23 GBP", "Gross total -26.48 GBP", "Amount due -26.48 GBP"),
}


def adjustment_lines(parent, tag, level):
    # AAE in the non-VAT tax list is an energy fee. In the ordinary charge list it means outlays.
    labels = {(None, "95"): "Discount", (None, "PC"): "Packing", ("5153", "AAE"): "Energy fee"}
    for adjustment in parent.findall(tag):
        code = adjustment.find("ReasonCode")
        reason = adjustment.findtext("Reason")
        label = "Discount"
        if code is not None:
            label = labels[code.get("listID"), code.text]
            if reason and reason != label:
                label = f"{reason} - {label}"
            label += f" ({code.text})"
        percent = adjustment.findtext("CalculationPercent")
        if percent:
            label += f" {percent}% of {adjustment.findtext('BasisAmount')}"
        sign = {"true": "+", "false": "-"}[adjustment.findtext("ChargeIndicator/Indicator")]
        net = adjustment.findtext("ActualAmount")
        gross = adjustment.findtext("CategoryTradeTax/GrandTotalAmount")
        yield f"{level} {label}   {sign}{net} / {sign}{gross}"


def item_lines(item):
    if item is None:
        # MINIMUM and BASIC WL carry no lines. The supplied page still shows the service.
        yield "1   Beratung Softwarearchitektur   10 hours at 100.00 EUR per hour   1000.00 EUR"
        return
    quantity = item.find("SpecifiedLineTradeDelivery/BilledQuantity")
    units = {"HUR": "hour" if quantity.text == "1" else "hours"}
    yield (f"{item.findtext('AssociatedDocumentLineDocument/LineID')}   {item.findtext('SpecifiedTradeProduct/Name')}"
           f"   {quantity.text} {units[quantity.get('unitCode')]}")
    labels = {"GrossPriceProductTradePrice": "Gross", "NetPriceProductTradePrice": "Net",
              "EffectiveNetProductTradePrice": "Effective net"}
    for price in item.find("SpecifiedLineTradeAgreement"):
        basis = price.find("BasisQuantity")
        per = "hour" if basis is None else f"{basis.text} {units[basis.get('unitCode')]}"
        qualifier = {None: "Applied", "AAL": "Old (AAL)", "AAK": "New (AAK)"}[price.findtext("TypeCode")]
        if price.tag == "EffectiveNetProductTradePrice":
            qualifier = ""
        text = f"{labels[price.tag]} price per {per}   {qualifier}   {price.findtext('ChargeAmount')}"
        tax = price.find("IncludedTradeTax")
        if tax is not None:
            text += " / " + tax.findtext("GrandTotalAmount")
            if tax.find("CalculatedAmount") is not None:
                text += "   VAT " + tax.findtext("CalculatedAmount")
        yield text
        yield from adjustment_lines(price, "AppliedTradeAllowanceCharge", "Price")

    settlement = item.find("SpecifiedLineTradeSettlement")
    yield from adjustment_lines(settlement, "SpecifiedTradeAllowanceCharge", "Line")
    totals = settlement.find("SpecifiedTradeSettlementLineMonetarySummation")
    line = "Line total   " + totals.findtext("LineTotalAmount")
    if totals.find("GrandTotalAmount") is not None:
        line += " / " + totals.findtext("GrandTotalAmount")
    yield line


def supplied_text(name, xml):
    """Describe only these one-line fixtures, first from the source, then from Poppler's detached XML."""
    root = ET.parse(xml)
    for element in root.iter():
        element.tag = element.tag.rsplit("}", 1)[-1]
    document = root.find("ExchangedDocument")
    trade = root.find("SupplyChainTradeTransaction")
    agreement = trade.find("ApplicableHeaderTradeAgreement")
    settlement = trade.find("ApplicableHeaderTradeSettlement")
    totals = settlement.find("SpecifiedTradeSettlementHeaderMonetarySummation")
    currency = settlement.findtext("InvoiceCurrencyCode")
    seller = agreement.find("SellerTradeParty")
    buyer = agreement.find("BuyerTradeParty")

    def date(value):
        return f"{value[6:8]}.{value[4:6]}.{value[:4]}"

    def party(node, fallback):
        address = node.find("PostalTradeAddress")
        if address is None or address.find("LineOne") is None:
            return f"{node.findtext('Name')}   {fallback}"
        return (f"{node.findtext('Name')}   {address.findtext('LineOne')}   {address.findtext('PostcodeCode')} "
                f"{address.findtext('CityName')} {address.findtext('CountryID')}")

    dates = "Issued " + date(document.findtext("IssueDateTime/DateTimeString"))
    delivered = trade.findtext("ApplicableHeaderTradeDelivery/ActualDeliverySupplyChainEvent/OccurrenceDateTime/DateTimeString")
    if delivered:
        dates += "   Delivered " + date(delivered)
    lines = ["Invoice " + document.findtext("ID"), dates, "",
             party(seller, "Musterstraße 1   10115 Berlin DE") + "   VAT ID " + seller.findtext("SpecifiedTaxRegistration/ID"),
             "Bill to   " + party(buyer, "Beispielweg 2   80331 München DE")]
    contact = seller.find("DefinedTradeContact")
    if contact is not None:
        lines += [f"Seller contact   {contact.findtext('PersonName')}   {contact.findtext('.//CompleteNumber')}"
                  f"   {contact.findtext('.//URIID')}",
                  f"Seller   {seller.findtext('URIUniversalCommunication/URIID')}"
                  f"     Buyer   {buyer.findtext('URIUniversalCommunication/URIID')}"]
    else:
        lines.append("Buyer reference   " + agreement.findtext("BuyerReference"))
    legend = "   Excluding VAT / including VAT" if name in ("price-adjustments", "price-rounding") else ""
    lines += ["", "Amounts in " + currency + legend, *item_lines(trade.find("IncludedSupplyChainTradeLineItem"))]
    lines.extend(adjustment_lines(settlement, "SpecifiedTradeAllowanceCharge", "Invoice"))
    for charge in settlement.findall("SpecifiedLogisticsServiceCharge"):
        lines.append(f"{charge.findtext('Description')}   +{charge.findtext('AppliedAmount')}"
                     f" / +{charge.findtext('AppliedTradeTax/GrandTotalAmount')}")
    if totals.find("ChargeTotalAmount") is not None:
        lines.append(f"Total invoice charges   {totals.findtext('ChargeTotalAmount')}"
                     f"   Total invoice discounts   {totals.findtext('AllowanceTotalAmount')}")

    net, tax, gross, due = (totals.findtext(field + "Amount")
                            for field in ("TaxBasisTotal", "TaxTotal", "GrandTotal", "DuePayable"))
    rate = settlement.findtext("ApplicableTradeTax/RateApplicablePercent", "19")
    category = settlement.findtext("ApplicableTradeTax/CategoryCode", "S")
    terms = date(settlement.findtext("SpecifiedTradePaymentTerms/DueDateDateTime/DateTimeString", "20270203"))
    iban = settlement.findtext(".//IBANID", "DE02120300000000202051")
    lines += ["", f"Net   {net} {currency}   Standard VAT ({category}) {rate}%   {tax} {currency}   Total   {gross} {currency}",
              f"Amount due   {due} {currency}   Due date   {terms}", f"SEPA credit transfer   IBAN {iban}"]
    return "\n".join(lines)


def words(text):
    return " ".join(text.split())


def check_page(pdf: Path, detached: Path, reports: Path):
    """Require the actual page text and compare ink independently of text extraction."""
    text = subprocess.check_output(["pdftotext", "-layout", "-nopgbrk", pdf, "-"], encoding="utf-8")
    (reports / (pdf.stem + ".txt")).write_text(text, encoding="utf-8")
    if pdf.stem in RENDERED:
        for phrase in RENDERED[pdf.stem]:
            if phrase not in words(text):
                raise ValueError(f"{pdf}: missing {phrase}")
        with tempfile.TemporaryDirectory(dir=reports) as directory:
            target = Path(directory) / pdf.stem
            subprocess.run(["pdftoppm", "-mono", "-r", "72", pdf, target], check=True)
            page = pdf.stem + "-1.pbm"
            if page_files(target.parent, pdf.stem, "pbm") != [target.parent / page]:
                raise ValueError(f"{pdf}: expected exactly one rendered page")
            (target.parent / page).replace(reports / page)
            compare(reports / page, EXPECTED / page)
        return
    name = pdf.stem
    expected = supplied_text(name, detached)
    if words(text) != words(expected):
        raise ValueError(f"{pdf}: expected {expected!r}, got {text!r}")
    carrier = pdf.parent / (name + ".carrier.pdf")
    before, after = (subprocess.check_output(["pdftoppm", "-r", "100", path]) for path in (carrier, pdf))
    if not before or before != after:
        raise ValueError(f"{pdf}: embedding changed the rendered page")

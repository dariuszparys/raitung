"""Business text of the synthetic supplied carriers, independent of the Raitung libraries."""
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

from check_rendered_pages import EXPECTED, compare


# Extra invoice detail is visible even on MINIMUM and BASIC WL, which carry no XML lines.
PARTIES = """Muster Software GmbH   Musterstraße 1   10115 Berlin DE   VAT ID DE123456789
Bill to   Beispiel AG   Beispielweg 2   80331 München DE"""
CONTACTS = """Seller contact   Erika Mustermann   +49 30 1234567   erika@muster.example
Seller   rechnung@muster.example     Buyer   einkauf@beispiel.example"""
PAYMENT = "SEPA credit transfer   IBAN DE02120300000000202051"
SERVICE = "1   Beratung Softwarearchitektur"
STANDARD = f"""{SERVICE}   10 hours at 100.00 EUR per hour   1000.00 EUR"""
PRICING = {
    "price-decrease": f"""{SERVICE}   10 hours
Gross and net prices per 2 hours in EUR
Old (AAL) 120.56780   New (AAK) 20.56780   Applied -100.00
Effective net price per 2 hours   -100.00
Line net   -500.00""",
    "price-adjustments": f"""{SERVICE}   10 hours
All amounts in EUR   Excluding VAT / including VAT at 19%
Gross price per 2 hours   113.00 / 134.47
Discount (95) 10% of 100.00   -10.00 / -11.90
Charge (PC)   +1.00 / +1.19
Discount   -5.00 / -5.95
Duty (AAE)   +1.00 / +1.19
Net price per 2 hours   100.00 / 119.00   VAT 19.00
Line discount (95)   -10.00 / -11.90
Line duty (AAE)   +2.00 / +2.38
Effective net price per 2 hours   98.40
Line total   492.00 / 585.48

Invoice discount (95)   -2.00 / -2.38
Invoice duty (AAE)   +1.00 / +1.19
Dispatch   +3.00 / +3.57
Total invoice charges   4.00   Total invoice discounts   2.00""",
    "price-rounding": f"""{SERVICE}   1 hour
Net price per hour   8.39495798 EUR   Including VAT   9.99 EUR
Line net   8.39 EUR   Including VAT   9.99 EUR""",
}
RENDERED = {
    "rendered-invoice-de": ("Rechnung RE-2026-1209", "Rechnungsdatum 09.12.2026 Lieferdatum 07.12.2026",
                            "A1 Büromöbel 10 Stück 120,00 EUR 19 % 1.200,00 EUR", "Umsatzsteuer 228,00 EUR",
                            "Bruttobetrag 1.428,00 EUR", "Bereits gezahlt 100,00 EUR", "Zahlbetrag 1.328,00 EUR"),
    "rendered-credit-note-en-short": ("Credit note CN-2026-1209", "Invoice number RE-2026-1209",
                                      "L01 Assembly 01 -2 pcs 11.125 GBP 19 % -22.25 GBP",
                                      "VAT total -4.23 GBP", "Gross total -26.48 GBP", "Amount due -26.48 GBP"),
}


def supplied_text(name, xml):
    root = ET.parse(xml)
    number = root.findtext("{*}ExchangedDocument/{*}ID")
    totals = root.find(".//{*}SpecifiedTradeSettlementHeaderMonetarySummation")
    net, tax, gross, due = (totals.findtext("{*}" + field + "Amount")
                            for field in ("TaxBasisTotal", "TaxTotal", "GrandTotal", "DuePayable"))
    if name in PRICING:
        dates = "Issued 03.12.2026   Delivered 30.11.2026"
        terms = "02.01.2027"
        contact = CONTACTS
    else:
        delivered = root.find(".//{*}ActualDeliverySupplyChainEvent") is not None
        dates = "Issued 04.01.2027" + ("   Delivered 30.12.2026" if delivered else "")
        terms = "03.02.2027"
        contact = "Buyer reference   EINKAUF-4711"
    return f"""Invoice {number}
{dates}

{PARTIES}
{contact}

{PRICING.get(name, STANDARD)}

Net   {net} EUR   Standard VAT (S) 19%   {tax} EUR   Total   {gross} EUR
Amount due   {due} EUR   Due date   {terms}
{PAYMENT}"""


def words(text):
    return " ".join(text.split())


def check_page(pdf: Path, inputs: Path, reports: Path):
    """Require the actual page text and compare ink independently of text extraction."""
    text = subprocess.check_output(["pdftotext", "-layout", "-nopgbrk", pdf, "-"], encoding="utf-8")
    (reports / (pdf.stem + ".txt")).write_text(text, encoding="utf-8")
    if pdf.stem in RENDERED:
        for phrase in RENDERED[pdf.stem]:
            if phrase not in words(text):
                raise ValueError(f"{pdf}: missing {phrase}")
        target = reports / pdf.stem
        subprocess.run(["pdftoppm", "-mono", "-r", "72", pdf, target], check=True)
        page = pdf.stem + "-1.pbm"
        compare(reports / page, EXPECTED / page)
        return
    name = pdf.stem
    expected = supplied_text(name, inputs / (name + ".xml"))
    if words(text) != words(expected):
        raise ValueError(f"{pdf}: expected {expected!r}, got {text!r}")
    carrier = pdf.parent / (name + ".carrier.pdf")
    before, after = (subprocess.check_output(["pdftoppm", "-r", "100", path]) for path in (carrier, pdf))
    if not before or before != after:
        raise ValueError(f"{pdf}: embedding changed the rendered page")

namespace Raitung.Validation;

/// <summary>
/// The source and rule identifiers of the checks that Raitung adds to the published rule sets. Their findings follow
/// those of the rule sets in <see cref="InvoiceValidationReport.Findings"/>, are never errors and never change
/// <see cref="InvoiceValidationReport.Status"/>.
/// </summary>
/// <remarks>
/// The checks run when the document passed the format check and a scenario matched.
/// <see cref="InvoiceValidationReport.RuleSets"/> doesn't list them. To get only the published results, leave out the
/// findings whose <see cref="ValidationFinding.Source"/> is <see cref="Source"/>.
/// </remarks>
public static class AdditionalChecks
{
    /// <summary>The <see cref="ValidationFinding.Source"/> of every finding from these checks.</summary>
    public const string Source = "Raitung";

    /// <summary>
    /// A warning: the amount due for payment (BT-115) is positive, but the invoice has neither a payment due date (BT-9)
    /// nor payment terms (BT-20). EN 16931 requires one of them (BR-CO-25), but several published rule sets don't check
    /// it. The finding is left out when a rule set reported BR-CO-25 itself, and for the Factur-X profile MINIMUM, which
    /// has neither term. An empty or blank value counts as missing.
    /// </summary>
    public const string PaymentTermsMissing = "RAITUNG-PAYMENT-TERMS-MISSING";

    /// <summary>
    /// A warning for XRechnung: the file name of an attachment (BT-125) differs from an earlier one only in upper and
    /// lower case. BR-DE-22 requires names that are unique regardless of case, but the published rule only reports
    /// names that are exactly the same. Raitung doesn't report those again.
    /// </summary>
    public const string AttachmentNameCase = "RAITUNG-ATTACHMENT-NAME-CASE";

    /// <summary>
    /// A warning for the XRechnung extension: an attachment (BT-125) declared as <c>application/xml</c> is not
    /// well-formed XML or uses an undeclared namespace prefix. The published BR-DEX-01 only checks the declared MIME code.
    /// </summary>
    public const string AttachmentXmlMalformed = "RAITUNG-ATTACHMENT-XML-MALFORMED";

    /// <summary>
    /// A warning for the XRechnung extension: an <c>application/xml</c> attachment has an element whose text is a
    /// well-formed XML document of its own, in a CDATA section or escaped. The specification rules that out in its note
    /// on BR-DEX-01.
    /// </summary>
    public const string AttachmentXmlNested = "RAITUNG-ATTACHMENT-XML-NESTED";

    /// <summary>
    /// Information for the XRechnung extension: an <c>application/xml</c> attachment is well-formed and no element text is
    /// an XML document. This doesn't show that the recipient can process it, nor that no document hides in encoded data.
    /// </summary>
    public const string AttachmentXmlWellFormed = "RAITUNG-ATTACHMENT-XML-WELL-FORMED";

    /// <summary>
    /// Information for the XRechnung extension: an <c>application/xml</c> attachment was not fully checked, because it
    /// has more than 16 MiB, a document type declaration, or an encoding or XML version that .NET doesn't support, or
    /// because a nested document can't be read for such a reason. It also applies once 1,000 XML attachments and texts of
    /// the invoice that look like XML failed to parse.
    /// </summary>
    public const string AttachmentXmlNotChecked = "RAITUNG-ATTACHMENT-XML-NOT-CHECKED";

    /// <summary>
    /// A warning for XRechnung: a cash discount line in the payment terms (BT-20) has white space before or after it.
    /// BR-DE-18 rules that out, but the published rule removes the white space before it compares. The finding is left
    /// out when the published rule reported BR-DE-18 itself.
    /// </summary>
    public const string DiscountWhiteSpace = "RAITUNG-DISCOUNT-WHITE-SPACE";

    /// <summary>
    /// A warning for XRechnung: the deliver to post code (BT-78) can't be a post code (BR-DE-12). With the country DE
    /// (BT-80) it must have five digits. With any other country, only a value without a letter or digit is reported,
    /// because Raitung doesn't know the formats of other countries.
    /// </summary>
    public const string DeliveryPostcode = "RAITUNG-DELIVERY-POSTCODE";

    /// <summary>
    /// A warning for the XRechnung extension: an earlier third party payment has the same description (BT-DEX-003).
    /// Missing descriptions are left to the published BR-DEX-12.
    /// </summary>
    public const string ThirdPartyDescriptionRepeated = "RAITUNG-THIRD-PARTY-DESCRIPTION-REPEATED";

    /// <summary>
    /// A warning for XRechnung: the document as received is not encoded in UTF-8 or declares another encoding (section
    /// 6.1). The finding has no location.
    /// </summary>
    public const string EncodingNotUtf8 = "RAITUNG-ENCODING-NOT-UTF-8";
}

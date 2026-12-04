namespace Rechnungswerk.Ubl;

/// <summary>
/// Which UBL document an invoice type code (BT-3) belongs in: <c>CreditNote</c> for the credit note codes of UNTDID
/// 1001 that the CEN rule BR-CL-01 allows in <c>cbc:CreditNoteTypeCode</c>, <c>Invoice</c> for every other code.
/// </summary>
public static class UblDocumentTypes
{
    /// <summary>
    /// The codes BR-CL-01 (CEN EN 16931 UBL rules 1.3.16) allows in <c>cbc:CreditNoteTypeCode</c>. Code 81 is allowed
    /// in both documents; as a credit note related to goods or services it is written as a credit note.
    /// </summary>
    public static ValueList<string> CreditNoteTypeCodes { get; } =
        ["81", "83", "261", "262", "296", "308", "381", "396", "420", "458", "502", "503", "532"];

    /// <summary>Tells whether an invoice with this type code is written as a UBL <c>CreditNote</c>.</summary>
    /// <param name="typeCode">The invoice type code (BT-3).</param>
    /// <returns><see langword="true"/> for a credit note code, otherwise <see langword="false"/>.</returns>
    public static bool IsCreditNote(string? typeCode)
    {
        if (typeCode is null)
        {
            return false;
        }

        var code = typeCode.Trim();
        foreach (var creditNoteCode in CreditNoteTypeCodes)
        {
            if (code == creditNoteCode)
            {
                return true;
            }
        }

        return false;
    }
}

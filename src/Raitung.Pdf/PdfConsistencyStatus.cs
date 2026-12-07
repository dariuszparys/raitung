namespace Raitung.Pdf;

/// <summary>The verdict of <see cref="HybridPdf.CheckConsistency(byte[])"/>.</summary>
public enum PdfConsistencyStatus
{
    /// <summary>
    /// Every warning-tier value of the invoice was found in the visible text. This is not proof that the PDF and the
    /// XML are equal: values are searched anywhere in the text, and only some fields are compared.
    /// </summary>
    Consistent,

    /// <summary>At least one warning-tier value of the invoice was not found, or the PDF shows a different one.</summary>
    Inconsistent,

    /// <summary>The PDF could not be compared; <see cref="PdfConsistencyReport.NotCheckableReason"/> says why.</summary>
    NotCheckable,
}

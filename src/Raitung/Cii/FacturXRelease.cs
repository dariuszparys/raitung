namespace Raitung.Cii;

/// <summary>
/// A release of Factur-X / ZUGFeRD whose profile schemas, rules and code lists are bundled. Both releases use the
/// same specification identifiers (BT-24), so a document does not tell which one it follows: the caller selects it.
/// </summary>
public enum FacturXRelease
{
    /// <summary>Factur-X 1.09.2 / ZUGFeRD 2.5 (CII D22B). The writers use it without a release argument.</summary>
    V1092,

    /// <summary>
    /// Factur-X 1.10 / ZUGFeRD 2.6 (CII D25A-1), which applies from 4 January 2027. The checks use it without a
    /// release argument.
    /// </summary>
    V110,
}

namespace Raitung;

/// <summary>
/// Brings the payee and the delivery party into the form of an <see cref="ExtendedParty"/> and back, so that every EXTENDED party
/// shares one implementation. Raitung.Documents compiles this file too.
/// </summary>
internal static class PartyDetailsMapping
{
    /// <summary>The whole payee as one party.</summary>
    public static ExtendedParty ToExtendedParty(this Payee payee) => payee.Details.ToExtendedParty() with
    {
        Name = payee.Name,
        Identifiers = All(payee.Identifier, payee.Details?.AdditionalIdentifiers),
        LegalRegistrationIdentifier = payee.LegalRegistrationIdentifier,
    };

    /// <summary>The whole delivery party as one party.</summary>
    public static ExtendedParty ToExtendedParty(this Delivery delivery) => delivery.Details.ToExtendedParty() with
    {
        Name = delivery.Name,
        Identifiers = All(delivery.LocationIdentifier, delivery.Details?.AdditionalIdentifiers),
        Address = delivery.Address,
    };

    /// <summary>The details alone. The identifiers are the additional ones.</summary>
    public static ExtendedParty ToExtendedParty(this PayeeDetails? details) => details is null ? new() : new()
    {
        Identifiers = details.AdditionalIdentifiers,
        TradingName = details.TradingName,
        RoleCode = details.RoleCode,
        LegalAddress = details.LegalAddress,
        Address = details.Address,
        ElectronicAddress = details.ElectronicAddress,
        TaxRegistrations = details.TaxRegistrations,
        Contacts = details.Contacts,
    };

    /// <inheritdoc cref="ToExtendedParty(PayeeDetails)"/>
    public static ExtendedParty ToExtendedParty(this DeliveryPartyDetails? details) => details is null ? new() : new()
    {
        Identifiers = details.AdditionalIdentifiers,
        TradingName = details.TradingName,
        RoleCode = details.RoleCode,
        LegalRegistrationIdentifier = details.LegalRegistrationIdentifier,
        LegalAddress = details.LegalAddress,
        ElectronicAddress = details.ElectronicAddress,
        TaxRegistrations = details.TaxRegistrations,
        Contacts = details.Contacts,
    };

    /// <summary>What a payee that was read holds beyond BG-10, or null.</summary>
    public static PayeeDetails? PayeeDetails(this ExtendedParty? party)
    {
        var details = party is null ? new() : new PayeeDetails
        {
            AdditionalIdentifiers = Additional(party),
            TradingName = party.TradingName,
            RoleCode = party.RoleCode,
            LegalAddress = party.LegalAddress,
            Address = party.Address,
            ElectronicAddress = party.ElectronicAddress,
            TaxRegistrations = party.TaxRegistrations,
            Contacts = party.Contacts,
        };
        return details == new PayeeDetails() ? null : details;
    }

    /// <summary>What a delivery party that was read holds beyond BG-13, or null.</summary>
    public static DeliveryPartyDetails? DeliveryDetails(this ExtendedParty? party)
    {
        var details = party is null ? new() : new DeliveryPartyDetails
        {
            AdditionalIdentifiers = Additional(party),
            TradingName = party.TradingName,
            RoleCode = party.RoleCode,
            LegalRegistrationIdentifier = party.LegalRegistrationIdentifier,
            LegalAddress = party.LegalAddress,
            ElectronicAddress = party.ElectronicAddress,
            TaxRegistrations = party.TaxRegistrations,
            Contacts = party.Contacts,
        };
        return details == new DeliveryPartyDetails() ? null : details;
    }

    // Empty elements beside the first identifier are no details.
    private static ValueList<Identifier> Additional(ExtendedParty party) =>
        party.Identifiers.Skip(1).All(id => string.IsNullOrWhiteSpace(id.Value)) ? [] : party.Identifiers.Skip(1).ToValueList();

    private static ValueList<Identifier> All(Identifier? first, ValueList<Identifier>? others) =>
        (first is null ? [] : new[] { first }).Concat(others ?? []).ToValueList();
}

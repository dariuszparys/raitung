using System.Globalization;
using System.Xml.Linq;

namespace Raitung.Documents;

internal sealed partial class ImportInspector
{
    private static readonly string[] s_instanceFields = ["BatchID", "SupplierAssignedSerialID"];

    private static readonly string[] s_componentFields =
        ["ID", "GlobalID", "SellerAssignedID", "BuyerAssignedID", "IndustryAssignedID", "Name", "Description", "UnitQuantity"];

    private void CiiItemParts(XElement? element, Item item, string path)
    {
        if (!Extended)
        {
            return;
        }

        Repeated(Filled("IndividualTradeProductInstance", s_instanceFields), item.Instances, path + ".Instances", "BG-X-84", (source, instance, prefix) =>
        {
            Id(source, "BatchID", instance.BatchId, prefix + ".BatchId", "BT-X-306");
            Id(source, "SupplierAssignedSerialID", instance.SerialNumber, prefix + ".SerialNumber", "BT-X-307");
        });
        Repeated(Filled("IncludedReferencedProduct", s_componentFields), item.Components, path + ".Components", "BG-X-1", (source, component, prefix) =>
        {
            Id(source, "ID", component.Id, prefix + ".Id", "BT-X-308");
            Repeated(source.Elements(s_ram + "GlobalID").Where(HasText), component.StandardIdentifiers, prefix + ".StandardIdentifiers", "BT-X-15",
                (global, id, place) => IdentifierElement(global, id, place, "BT-X-15"));
            Id(source, "SellerAssignedID", component.SellerIdentifier, prefix + ".SellerIdentifier", "BT-X-16");
            Id(source, "BuyerAssignedID", component.BuyerIdentifier, prefix + ".BuyerIdentifier", "BT-X-17");
            Id(source, "IndustryAssignedID", component.IndustryIdentifier, prefix + ".IndustryIdentifier", "BT-X-309");
            Value(source, s_ram + "Name", component.Name, prefix + ".Name", "BT-X-18");
            Value(source, s_ram + "Description", component.Description, prefix + ".Description", "BT-X-19");
            var quantity = Value(source, s_ram + "UnitQuantity", component.Quantity, prefix + ".Quantity", "BT-X-20");
            Attribute(quantity, "unitCode", component.UnitCode, new(prefix + ".UnitCode", "BT-X-20-1"));
        });

        // The reader drops an instance or component without a readable value. LostParts covers what such a group still holds.
        IEnumerable<XElement> Filled(string name, string[] fields) => element?.Elements(s_ram + name)
            .Where(group => fields.Any(field => group.Elements(s_ram + field).LastOrDefault() is { } last
                && (field == "GlobalID" ? group.Elements(s_ram + field).Any(HasText) : HasText(last))
                && (field != "UnitQuantity" || decimal.TryParse(last.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)))) ?? [];

        static bool HasText(XElement source) => !source.HasElements && !string.IsNullOrWhiteSpace(source.Value);

        void Id(XElement source, string name, string? value, string place, string term) =>
            Attribute(Value(source, s_ram + name, value, place, term), "schemeID", null, new(place, term));
    }
}

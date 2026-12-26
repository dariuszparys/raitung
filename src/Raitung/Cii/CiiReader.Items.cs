namespace Raitung.Cii;

public static partial class CiiReader
{
    internal sealed partial class Reader
    {
        private ItemProperty CodedProperty(ItemProperty property, string element)
        {
            if (element == "TypeCode")
            {
                var list = r.GetAttribute("listID")?.Trim();
                var code = OptionalText()?.Trim();
                return property with { TypeCode = code, TypeCodeListId = code is null || string.IsNullOrEmpty(list) ? null : list };
            }

            var unit = r.GetAttribute("unitCode")?.Trim();
            var measure = OptionalDecimal();
            return property with { Measure = measure, MeasureUnitCode = measure is null || string.IsNullOrEmpty(unit) ? null : unit };
        }

        private ItemInstance InstanceValue()
        {
            var instance = new ItemInstance();
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "BatchID":
                        instance = instance with { BatchId = OptionalText()?.Trim() };
                        break;
                    case "SupplierAssignedSerialID":
                        instance = instance with { SerialNumber = OptionalText()?.Trim() };
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return instance;
        }

        // A component never stops the read, and a missing name or an unreadable quantity stays absent.
        private ItemComponent ComponentValue()
        {
            var component = new ItemComponent();
            var ids = new List<Identifier>();
            Children(Ram, name =>
            {
                switch (name)
                {
                    case "ID":
                        component = component with { Id = OptionalText()?.Trim() };
                        break;
                    case "GlobalID":
                        if (OptionalId() is { Value.Length: > 0 } id)
                        {
                            ids.Add(id);
                        }

                        break;
                    case "SellerAssignedID":
                        component = component with { SellerIdentifier = OptionalText()?.Trim() };
                        break;
                    case "BuyerAssignedID":
                        component = component with { BuyerIdentifier = OptionalText()?.Trim() };
                        break;
                    case "IndustryAssignedID":
                        component = component with { IndustryIdentifier = OptionalText()?.Trim() };
                        break;
                    case "Name":
                        component = component with { Name = OptionalText() };
                        break;
                    case "Description":
                        component = component with { Description = OptionalText() };
                        break;
                    case "UnitQuantity":
                        var unit = r.GetAttribute("unitCode")?.Trim();
                        var quantity = OptionalDecimal();
                        component = component with { Quantity = quantity, UnitCode = quantity is null || string.IsNullOrEmpty(unit) ? null : unit };
                        break;
                    default:
                        r.Skip();
                        break;
                }
            });
            return component with { StandardIdentifiers = ids.ToValueList() };
        }
    }
}

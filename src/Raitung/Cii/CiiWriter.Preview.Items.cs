namespace Raitung.Cii;

public static partial class CiiWriter
{
    private sealed partial class Previewer
    {
        private void Properties(Item item, string path)
        {
            for (var i = 0; i < item.Properties.Count; i++)
            {
                var property = item.Properties[i];
                var place = At(path + ".Properties", i);
                if ((!Populated(property.Name) && !Populated(property.TypeCode)) || (!Populated(property.Value) && property.Measure is null))
                {
                    Omit(place, "BG-32", "An attribute without a name or a value is incomplete in the output, and reading it fails.");
                }

                Trimmed(property.TypeCode, place, place, ".TypeCode", "BT-X-11");
                if (Populated(property.TypeCode))
                {
                    Extended(property.TypeCode, place + ".TypeCode", "BT-X-11");
                    Trimmed(property.TypeCodeListId, place, place, ".TypeCodeListId", "BT-X-11-1");
                    Extended(Populated(property.TypeCodeListId) ? property.TypeCodeListId : null, place + ".TypeCodeListId", "BT-X-11-1", requires110: true);
                }
                else if (property.TypeCodeListId is not null)
                {
                    Omit(place + ".TypeCodeListId", "BT-X-11-1", "A code list without a code is omitted.");
                }

                Extended(property.Measure, place + ".Measure", "BT-X-12");
                if (property.Measure is not null)
                {
                    Trimmed(property.MeasureUnitCode, place, place, ".MeasureUnitCode", "BT-X-12-0");
                }
                else if (property.MeasureUnitCode is not null)
                {
                    Omit(place + ".MeasureUnitCode", "BT-X-12-0", "A unit without a measure is omitted.");
                }
            }
        }

        private void ItemParts(Item item, string path)
        {
            Properties(item, path);
            var written = 0;
            for (var i = 0; i < item.Instances.Count; i++)
            {
                var instance = item.Instances[i];
                var place = At(path + ".Instances", i);
                Extended(instance, place, "BG-X-84");
                if (!Populated(instance.BatchId) && !Populated(instance.SerialNumber))
                {
                    Omit(place, "BG-X-84", "An empty batch or serial number is omitted. Those after it move up.");
                    continue;
                }

                var target = At(path + ".Instances", written++);
                Trimmed(instance.BatchId, place, target, ".BatchId", "BT-X-306");
                Trimmed(instance.SerialNumber, place, target, ".SerialNumber", "BT-X-307");
            }

            written = 0;
            for (var i = 0; i < item.Components.Count; i++)
            {
                var component = item.Components[i];
                var place = At(path + ".Components", i);
                Extended(component, place, "BG-X-1");
                if (component.Quantity is null && !Populated(component.Id) && !component.StandardIdentifiers.Any(id => Populated(id))
                    && !Populated(component.SellerIdentifier) && !Populated(component.BuyerIdentifier) && !Populated(component.IndustryIdentifier)
                    && !Populated(component.Name) && !Populated(component.Description))
                {
                    Omit(place, "BG-X-1", "An empty component is omitted. Those after it move up.");
                    continue;
                }

                var target = At(path + ".Components", written++);
                Trimmed(component.Id, place, target, ".Id", "BT-X-308");
                var next = 0;
                for (var j = 0; j < component.StandardIdentifiers.Count; j++)
                {
                    var id = component.StandardIdentifiers[j];
                    Trimmed(id, At(place + ".StandardIdentifiers", j), At(target + ".StandardIdentifiers", next), "BT-X-15");
                    next += Populated(id) ? 1 : 0;
                }

                Trimmed(component.SellerIdentifier, place, target, ".SellerIdentifier", "BT-X-16");
                Trimmed(component.BuyerIdentifier, place, target, ".BuyerIdentifier", "BT-X-17");
                Trimmed(component.IndustryIdentifier, place, target, ".IndustryIdentifier", "BT-X-309");
                Blank(component.Name, place + ".Name", "BT-X-18");
                Blank(component.Description, place + ".Description", "BT-X-19");
                if (component.Quantity is not null)
                {
                    Trimmed(component.UnitCode, place, target, ".UnitCode", "BT-X-20-1");
                }
                else if (component.UnitCode is not null)
                {
                    Omit(place + ".UnitCode", "BT-X-20-1", "A unit without a quantity is omitted.");
                }
            }
        }
    }
}

namespace Rechnungswerk.Tests;

public sealed class ValueListTests
{
    [Fact]
    public void Lists_with_equal_items_are_equal()
    {
        ValueList<string> first = ["a", "b"];
        ValueList<string> second = new List<string> { "a", "b" }.ToValueList();

        Assert.Equal(first, second);
        Assert.True(first == second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void Order_matters()
    {
        ValueList<int> first = [1, 2];
        ValueList<int> second = [2, 1];

        Assert.NotEqual(first, second);
        Assert.True(first != second);
    }

    [Fact]
    public void Records_holding_lists_compare_by_content()
    {
        var first = new Note { Text = "x" };
        var a = new Invoice { Number = "1", IssueDate = default, CurrencyCode = "EUR", Seller = new Party(), Buyer = new Party(), Notes = [first] };
        var b = a with { Notes = [new Note { Text = "x" }] };

        Assert.Equal(a, b);
    }

    [Fact]
    public void The_list_is_a_copy_of_its_source()
    {
        var source = new List<int> { 1 };
        var list = source.ToValueList();
        source.Add(2);

        Assert.Single(list);
    }

    [Fact]
    public void Empty_lists_are_shared_and_equal()
    {
        Assert.Same(ValueList.Empty<int>(), new List<int>().ToValueList());
        Assert.Equal(ValueList.Empty<int>(), (ValueList<int>)[]);
    }
}

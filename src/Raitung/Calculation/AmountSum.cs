using System.Globalization;
using System.Numerics;

namespace Raitung.Calculation;

/// <summary>Exact signed cents, retaining finer input precision until the caller's rounding boundary.</summary>
internal readonly struct AmountSum
{
    private readonly BigInteger _units;
    private readonly int _extraDigits;

    // The default value represents zero cents. Only sub-cent inputs require a wider scale.
    public int Scale => 2 + _extraDigits;

    private AmountSum(BigInteger units, int scale)
    {
        _units = units;
        _extraDigits = scale - 2;
    }

    public AmountSum(decimal value)
    {
        _extraDigits = Math.Max(0, value.Scale - 2);
        _units = PriceMath.Scaled(value, 2 + _extraDigits);
    }

    public static AmountSum FromCents(BigInteger cents) => new(cents, 2);

    public static AmountSum Sum<T>(ValueList<T> items, Func<T, decimal> amount)
    {
        var sum = new AmountSum();
        foreach (var item in items)
        {
            sum += amount(item);
        }

        return sum;
    }

    public static AmountSum operator +(AmountSum left, AmountSum right)
    {
        var scale = Math.Max(left.Scale, right.Scale);
        return new AmountSum(left.AtScale(scale) + right.AtScale(scale), scale);
    }

    public static AmountSum operator -(AmountSum left, AmountSum right) => left + new AmountSum(-right._units, right.Scale);

    public static AmountSum operator +(AmountSum sum, decimal amount) => sum + new AmountSum(amount);

    public static AmountSum operator -(AmountSum sum, decimal amount) => sum + (-amount);

    public BigInteger AtScale(int scale) => scale == Scale || _units.IsZero ? _units : _units * PriceMath.PowerOfTen(scale - Scale);

    public decimal ToDecimal() => PriceMath.ToDecimal(_units, Scale);

    public bool FitsDecimal => PriceMath.TryToDecimal(_units, Scale, out _);

    public AmountSum Round() => Rounded(tiesToPositive: false);

    public AmountSum RoundAsSchematron() => Rounded(tiesToPositive: true);

    // A verifier can compare and report an expected result even if the model cannot store it.
    public bool Matches(AmountSum other) => (this - other)._units.IsZero;

    public bool Matches(decimal? supplied, int toleranceCents = 0)
    {
        if (supplied is not { } amount)
        {
            return false;
        }

        var difference = this - amount;
        if (difference._units.IsZero)
        {
            return true;
        }

        // A tolerance must not hide a cent that the model cannot store at all.
        return toleranceCents > 0 && BigInteger.Abs(difference._units) <= toleranceCents * PriceMath.PowerOfTen(difference._extraDigits)
            && FitsDecimal;
    }

    public override string ToString()
    {
        var digits = BigInteger.Abs(_units).ToString(CultureInfo.InvariantCulture).PadLeft(Scale + 1, '0');
        return (_units.Sign < 0 ? "-" : "") + digits.Insert(digits.Length - Scale, ".");
    }

    private AmountSum Rounded(bool tiesToPositive)
    {
        if (_extraDigits == 0)
        {
            return this;
        }

        return FromCents(PriceMath.Round(_units, PriceMath.PowerOfTen(_extraDigits), tiesToPositive));
    }
}

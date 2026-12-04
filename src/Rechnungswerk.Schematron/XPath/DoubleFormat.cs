using System.Globalization;

namespace Rechnungswerk.Schematron.XPath;

/// <summary>Lexical forms of <c>xs:double</c>.</summary>
internal static class DoubleFormat
{
    /// <summary>
    /// The canonical representation per XPath 2.0 F&amp;O 17.1.2: plain notation from 1e-6 up to (not including) 1e6,
    /// scientific notation otherwise, with the shortest digits that round-trip.
    /// </summary>
    public static string ToXPathString(double d)
    {
        if (double.IsNaN(d))
        {
            return "NaN";
        }

        if (double.IsPositiveInfinity(d))
        {
            return "INF";
        }

        if (double.IsNegativeInfinity(d))
        {
            return "-INF";
        }

        if (d == 0)
        {
            return double.IsNegative(d) ? "-0" : "0";
        }

        // Take the shortest round-tripping digits and lay them out here, because .NET switches notations differently.
        var roundTrip = Math.Abs(d).ToString("R", CultureInfo.InvariantCulture);
        var e = roundTrip.IndexOf('E', StringComparison.Ordinal);
        var mantissa = e < 0 ? roundTrip : roundTrip[..e];
        var exponent = e < 0 ? 0 : int.Parse(roundTrip[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        string digits;
        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        if (point >= 0)
        {
            exponent += point - 1;
            digits = mantissa.Remove(point, 1);
        }
        else
        {
            exponent += mantissa.Length - 1;
            digits = mantissa;
        }

        var leading = digits.Length - digits.TrimStart('0').Length;
        digits = digits.TrimStart('0');
        exponent -= leading;
        digits = digits.TrimEnd('0');
        if (digits.Length == 0)
        {
            digits = "0";
        }

        var abs = Math.Abs(d);
        var sign = d < 0 ? "-" : string.Empty;
        if (abs is >= 1e-6 and < 1e6)
        {
            string text;
            if (exponent < 0)
            {
                text = "0." + new string('0', -exponent - 1) + digits;
            }
            else if (digits.Length <= exponent + 1)
            {
                text = digits + new string('0', exponent + 1 - digits.Length);
            }
            else
            {
                text = digits.Insert(exponent + 1, ".");
            }

            return sign + text;
        }

        var fraction = digits.Length > 1 ? digits[1..] : "0";
        return $"{sign}{digits[0]}.{fraction}E{exponent.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Parses the lexical form of <c>xs:double</c> after trimming XML white space.</summary>
    public static bool TryParse(string text, out double value)
    {
        var s = text.AsSpan().Trim(" \t\r\n");
        switch (s)
        {
            case "INF" or "+INF":
                value = double.PositiveInfinity;
                return true;
            case "-INF":
                value = double.NegativeInfinity;
                return true;
            case "NaN":
                value = double.NaN;
                return true;
        }

        value = 0;
        if (s.Length == 0)
        {
            return false;
        }

        var i = 0;
        if (s[i] is '+' or '-')
        {
            i++;
        }

        var mantissaDigits = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i]))
        {
            i++;
            mantissaDigits++;
        }

        if (i < s.Length && s[i] == '.')
        {
            i++;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
            {
                i++;
                mantissaDigits++;
            }
        }

        if (mantissaDigits == 0)
        {
            return false;
        }

        if (i < s.Length && s[i] is 'e' or 'E')
        {
            i++;
            if (i < s.Length && s[i] is '+' or '-')
            {
                i++;
            }

            var exponentDigits = 0;
            while (i < s.Length && char.IsAsciiDigit(s[i]))
            {
                i++;
                exponentDigits++;
            }

            if (exponentDigits == 0)
            {
                return false;
            }
        }

        if (i != s.Length)
        {
            return false;
        }

        value = double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        return true;
    }
}

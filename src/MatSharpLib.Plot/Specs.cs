using MatSharpLib.Runtime;
using NDSharp.Plot;
using SkiaSharp;

namespace MatSharpLib.Plot;

/// <summary>Parsed MATLAB LineSpec such as <c>'r--o'</c>: colour, line style and marker, each optional.</summary>
public readonly record struct LineSpec(SKColor? Color, string? Line, string? Marker)
{
    const string ColorLetters = "rgbcmykw";

    /// <summary>Parses a LineSpec; returns null when the text is not one (so it can be a property name such as 'LineWidth').</summary>
    public static LineSpec? Parse(string s)
    {
        SKColor? color = null; string? line = null, marker = null;
        int i = 0;
        while (i < s.Length)
        {
            if (i + 1 < s.Length && s.Substring(i, 2) is "--" or "-.") { if (line != null) return null; line = s.Substring(i, 2); i += 2; continue; }
            char c = s[i];
            if (c is '-' or ':') { if (line != null) return null; line = c.ToString(); i++; continue; }
            if (ColorLetters.Contains(c)) { if (color != null) return null; color = Specs.NamedColor(c.ToString()); i++; continue; }
            string? m = c switch
            {
                '+' => "+", 'o' => "o", '*' => "*", '.' => ".", 'x' => "x", 's' => "s", 'd' => "D",
                '^' => "^", 'v' => "v", '>' => ">", '<' => "<", 'p' => "p", 'h' => "h", _ => null,
            };
            if (m == null || marker != null) return null;
            marker = m; i++;
        }
        return s.Length == 0 ? null : new LineSpec(color, line, marker);
    }
}

static class Specs
{
    public static SKColor NamedColor(string name) => name switch
    {
        "r" or "red" => new SKColor(255, 0, 0),
        "g" or "green" => new SKColor(0, 255, 0),
        "b" or "blue" => new SKColor(0, 0, 255),
        "c" or "cyan" => new SKColor(0, 255, 255),
        "m" or "magenta" => new SKColor(255, 0, 255),
        "y" or "yellow" => new SKColor(255, 255, 0),
        "k" or "black" => new SKColor(0, 0, 0),
        "w" or "white" => new SKColor(255, 255, 255),
        _ => throw new MatException("MATLAB:graphics:invalidColor", $"Invalid color specification '{name}'."),
    };

    /// <summary>A colour from a letter/name, or an RGB triple in [0,1].</summary>
    public static SKColor Color(MValue v)
    {
        if (v is Mat { IsChar: true } s)
            // "#rrggbb", as MATLAB takes it
            return s.AsString() is { Length: 7 } hex && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit) ? SKColor.Parse(hex) : NamedColor(s.AsString());
        if (v is Mat { Numel: 3 or 4 } m && m.Re.All(x => x >= 0 && x <= 1)) return NDSharp.Plot.Colors.FromRgb(m.Re[0], m.Re[1], m.Re[2], m.Numel == 4 ? m.Re[3] : 1);
        throw new MatException("MATLAB:graphics:invalidColor", "Color must be a color name or an RGB triplet in the range [0,1].");
    }

    /// <summary>Row-major copy (rows x cols) of a 2-D Mat, as NDSharp.Plot expects for images and contour data.</summary>
    public static double[] RowMajor(Mat m)
    {
        int r = m.Dims[0], c = m.Dims.Length > 1 ? m.Dims[1] : 1;
        var d = new double[r * c];
        for (int i = 0; i < r; i++) for (int j = 0; j < c; j++) d[i * c + j] = m.Re[j * r + i];
        return d;
    }

    public static bool IsText(MValue v) => v is Mat { IsChar: true };
    public static string Text(MValue v) => ((Mat)v).AsString();

    public static Colormap Cmap(string name)
    {
        string n = name.ToLowerInvariant() switch { "parula" => "viridis", var x => x };
        try { return Colormap.Get(n); }
        catch (Exception) { throw new MatException("MATLAB:colormap:unknown", $"Unknown colormap '{name}'."); }
    }

    /// <summary>MATLAB legend/colorbar location names → matplotlib-style names understood by NDSharp.Plot.</summary>
    public static string Location(string loc) => loc.ToLowerInvariant() switch
    {
        "northeast" => "upper right", "northwest" => "upper left", "southeast" => "lower right", "southwest" => "lower left",
        "north" => "upper center", "south" => "lower center", "east" => "center right", "west" => "center left",
        "best" or "bestoutside" => "best",
        _ => loc,
    };
}

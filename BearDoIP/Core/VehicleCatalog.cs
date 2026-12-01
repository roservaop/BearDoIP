namespace BearDoIP.Core;

internal static class VehicleCatalog
{
    private static readonly Lazy<Dictionary<string, string>> Names = new(Load177);

    public static string? Series(string? vin)
    {
        if (vin == null || vin.Length != 17) return null;
        vin = vin.ToUpperInvariant();
        if (vin.Any(c => !char.IsAsciiLetterOrDigit(c) || c is 'I' or 'O' or 'Q')) return null;
        if (vin[..3] is not ("WDB" or "WDD" or "W1K")) return null;
        var series = vin.Substring(3, 3);
        return series is "177" or "203" or "209" or "211" or "219" ? series : null;
    }

    private static Dictionary<string, string> Load177()
    {
        using var stream = typeof(VehicleCatalog).Assembly.GetManifestResourceStream("BearDoIP.PKW177")
            ?? throw new InvalidDataException("Lipsește baza PKW_177.");
        using var reader = new StreamReader(stream);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        reader.ReadLine();
        while (reader.ReadLine() is string line)
        {
            var fields = line.Split('\t');
            names.Add(fields[0], fields[1].Length > 0 ? $"{fields[1]} ({fields[0]})" : fields[0]);
        }
        return names;
    }

    public static string? Name177(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return null;
        var value = identifier.Trim();
        foreach (var suffix in new[] { ".smr-d", ".pdx", ".odx-d" })
            if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                value = value[..^suffix.Length];
        // Source PDX filenames carry ODX version and dataset revision after the variant.
        var revision = System.Text.RegularExpressions.Regex.Match(value,
            @"^(?<variant>[A-Za-z0-9_]+)_\d+\.\d+\.\d+_\d+\.\d+\.\d+_RELEASED$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (revision.Success) value = revision.Groups["variant"].Value;
        if (value.EndsWith("_ODX", StringComparison.OrdinalIgnoreCase)) value = value[..^4];
        return Names.Value.GetValueOrDefault(value);
    }
}

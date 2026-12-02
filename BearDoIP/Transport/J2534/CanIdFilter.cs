namespace BearDoIP.Transport.J2534;
public sealed class CanIdFilter
{
    private readonly HashSet<uint> ids;
    private CanIdFilter(HashSet<uint> ids) => this.ids = ids;
    public bool Matches(uint id) => ids.Count == 0 || ids.Contains(id);
    public static CanIdFilter Parse(string text)
    {
        var ids = new HashSet<uint>();
        foreach (var token in text.Split(new[] { ' ', ',', ';', '/', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token;
            if (!uint.TryParse(t, System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture, out uint id) || id > 0x1FFFFFFF)
                throw new FormatException("ID CAN invalid: " + token);
            ids.Add(id);
        }
        return new CanIdFilter(ids);
    }
}
public readonly record struct CanCaptureStats(long Frames, long Total, long Overflows, double Fps, double LastFrameSeconds);

namespace ChristSays.Core.Common;

public static class Text
{
    public static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}

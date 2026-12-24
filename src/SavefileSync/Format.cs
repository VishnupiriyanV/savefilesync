namespace SavefileSync;

public static class Format
{
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024 * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.0} GB",
    };

    public static string Count(int count, string one) => count == 1 ? $"1 {one}" : $"{count} {one}s";

    public static string When(DateTime utc)
    {
        var local = utc.ToLocalTime();
        var ago = DateTime.UtcNow - utc;
        if (ago < TimeSpan.FromMinutes(1))
            return "just now";
        if (ago < TimeSpan.FromHours(1))
            return $"{(int)ago.TotalMinutes} min ago";
        return $"{Day(local)}, {local:t}";
    }

    /// <summary>Same, for the start of a line.</summary>
    public static string WhenCapital(DateTime utc)
    {
        var text = When(utc);
        return char.ToUpper(text[0]) + text[1..];
    }

    public static string Day(DateTime local)
    {
        var days = (DateTime.Today - local.Date).Days;
        return days switch
        {
            0 => "Today",
            1 => "Yesterday",
            _ => local.Year == DateTime.Today.Year ? $"{local:d MMM}" : $"{local:d MMM yyyy}",
        };
    }
}

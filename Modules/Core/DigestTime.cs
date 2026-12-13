namespace DigestTool.Core;

public static class DigestTime
{
    public static DateTimeOffset Moscow(DateTimeOffset timestamp)
    {
        return timestamp.ToOffset(TimeSpan.FromHours(3));
    }

    public static DateOnly Day(DateTimeOffset timestamp)
    {
        return DateOnly.FromDateTime(Moscow(timestamp).DateTime);
    }
}

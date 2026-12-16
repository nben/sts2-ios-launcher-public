namespace Neighbour;

public static class Greeting
{
    private static int _asked;

    public static string Text()
    {
        _asked++;
        return $"{Name()} {typeof(Greeting).Assembly.GetName().Version}";
    }

    private static string Name() => typeof(Greeting).Assembly.GetName().Name!;
}

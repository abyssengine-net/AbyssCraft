namespace AbyssCraft;

/// <summary>Where the game starts: <c>dotnet run</c> plays it from its folders, the first scene of its build first.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args) => AbyssGame.Run(args);
}

namespace LinkEngine.Editor;

/// <summary>Process entry point. Everything lives behind App.Run(args) — see CliOptions.HelpText.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args) => App.Run(args);
}

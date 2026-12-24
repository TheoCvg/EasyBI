using EasyBI.Sample.Backend;

namespace EasyBI.Sample;

/// <summary>
/// <list type="bullet">
/// <item><c>EasyBI.Sample</c>: the application, everything in this process.</item>
/// <item><c>EasyBI.Sample server [address]</c>: its server alone (http://localhost:5180 by default).</item>
/// <item><c>EasyBI.Sample client address</c>: the application of a server already running, on this computer or another one.</item>
/// </list>
/// </summary>
public static class Program
{
    /// <summary>The server to connect to at start; null to start in this process.</summary>
    public static Uri? Server { get; private set; }

    [STAThread]
    public static void Main(string[] arguments)
    {
        if (arguments is [ServerProcess.Argument, .. var rest])
        {
            ServerProcess.RunAsync(rest).GetAwaiter().GetResult();
            return;
        }
        if (arguments is ["client", var address] && Uri.TryCreate(address, UriKind.Absolute, out var server)) Server = server;
        var application = new App();
        application.InitializeComponent();
        application.Run();
    }
}

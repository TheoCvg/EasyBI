using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace EasyBI.Sample.Backend;

/// <summary>
/// The server of the demo in a process of its own, started from this same program: the application and its data are really apart, and only HTTP
/// goes between them. It stops with the application, even one that crashes.
/// </summary>
public sealed class ServerProcess : IAsyncDisposable
{
    /// <summary>The argument that makes the program a server: <c>EasyBI.Sample.exe server [address]</c>.</summary>
    public const string Argument = "server";

    private const string Attached = "--attached";

    private readonly Process _process;

    private ServerProcess(Process process, Uri address) => (_process, Address) = (process, address);

    public Uri Address { get; }

    public int Id => _process.Id;

    public static async Task<ServerProcess> StartAsync(CancellationToken cancellationToken = default)
    {
        var process = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "EasyBI.Sample.exe"))
        {
            ArgumentList = { Argument, Attached },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        })!;
        try
        {
            // It takes a free port, and says which one
            var address = await process.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            return new ServerProcess(process, new Uri(address ?? throw new InvalidOperationException("The server stopped before it started to listen.")));
        }
        catch
        {
            if (!process.HasExited) process.Kill();
            process.Dispose();
            throw;
        }
    }

    private const int ParentProcess = -1;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int process);

    /// <summary>The program run as a server, until it is stopped.</summary>
    public static async Task RunAsync(string[] arguments)
    {
        var isAttached = arguments.Contains(Attached);
        // A program with windows has no console: this one writes in the one it was started from, whose Ctrl+C stops it
        if (!isAttached) AttachConsole(ParentProcess);
        await using var server = await BackendServer.StartAsync(
            isAttached ? "http://127.0.0.1:0" : arguments.FirstOrDefault() ?? "http://localhost:5180",
            // The application reads the address in the output: nothing else goes there
            isSilent: isAttached);
        if (!isAttached)
        {
            await Microsoft.Extensions.Hosting.HostingAbstractionsHostExtensions.WaitForShutdownAsync(server);
            return;
        }
        Console.WriteLine(server.Urls.First());
        // The input closes with the application that started it
        await Console.In.ReadToEndAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _process.StandardInput.Close();
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await _process.WaitForExitAsync(patience.Token);
        }
        catch (OperationCanceledException)
        {
            _process.Kill();
        }
        _process.Dispose();
    }
}

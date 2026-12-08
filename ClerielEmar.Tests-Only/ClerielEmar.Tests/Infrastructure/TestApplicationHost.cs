using System.Diagnostics;
using System.Net.Sockets;
using System.Net;

namespace ClerielEmar.Tests.Infrastructure;

public sealed class TestApplicationHost(TestDatabaseFixture database) : IAsyncDisposable
{
    Process? process;
    public string BaseUrl { get; private set; } = "";
    public string Root { get; } = FindRoot();
    public string Storage { get; } = Path.Combine(FindRoot(), "ClerielEmar.Tests", "TestResults", "host-" + Guid.NewGuid().ToString("N"));

    static string FindRoot()
    {
        var current = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Moises_Apostles_Cleriel_Emar.csproj")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Application project root not found.");
    }

    public async Task StartAsync()
    {
        Directory.CreateDirectory(Storage);
        var web = Path.Combine(Storage, "wwwroot");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "wwwroot"), "*", SearchOption.AllDirectories).Where(x => !x.Contains(Path.DirectorySeparatorChar + "uploads" + Path.DirectorySeparatorChar)))
        {
            var dest = Path.Combine(web, Path.GetRelativePath(Path.Combine(Root, "wwwroot"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, true);
        }

        if (BaseUrl == "")
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            BaseUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
        }

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // Use the project-reference output, which is built with this test project in Debug or Release.
        start.ArgumentList.Add(Path.Combine(TestContext.CurrentContext.TestDirectory, "Moises_Apostles_Cleriel_Emar.dll"));
        start.ArgumentList.Add("--environment=Testing");
        start.ArgumentList.Add("--urls=" + BaseUrl);
        start.ArgumentList.Add("--webroot=" + web);
        start.ArgumentList.Add("--DataProtection:KeyDirectory=" + Path.Combine(Storage, "keys"));
        start.ArgumentList.Add("--Logging:LogLevel:Default=Critical");
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        start.Environment["ConnectionStrings__TestDb"] = database.ConnectionString;
        start.Environment.Remove("ConnectionStrings__ApplicationDb");
        var temp = Path.Combine(Storage, "temp");
        Directory.CreateDirectory(temp);
        start.Environment["ASPNETCORE_TEMP"] = temp;
        process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) =>
        {
        };
        process.ErrorDataReceived += (_, _) =>
        {
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var http = new HttpClient();
        var deadline = DateTime.UtcNow.AddSeconds(40);
        while (DateTime.UtcNow < deadline)
        {
            if (process.HasExited)
            {
                throw new InvalidOperationException("Test application exited before readiness. Check test configuration.");
            }

            try
            {
                if ((await http.GetAsync(BaseUrl + "/Guests")).IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }

            await Task.Delay(150);
        }

        throw new TimeoutException("Test application did not become ready.");
    }

    private void Stop()
    {
        if (process is { HasExited: false })
        {
            process.Kill(true);
            process.WaitForExit();
        }

        process?.Dispose();
        process = null;
    }

    public async ValueTask DisposeAsync()
    {
        Stop();
        var storagePath = Path.GetFullPath(Storage);
        var resultsPath = Path.GetFullPath(Path.Combine(Root, "ClerielEmar.Tests", "TestResults")) + Path.DirectorySeparatorChar;
        if (!storagePath.StartsWith(resultsPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refused cleanup outside the test-results directory.");
        }
        if (Directory.Exists(storagePath))
        {
            Directory.Delete(storagePath, true);
        }

        await Task.CompletedTask;
    }
}

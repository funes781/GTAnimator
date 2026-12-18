using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GTAnimator.Automation;

/// <summary>Where the running app publishes how to reach it: %APPDATA%\GTAnimator\control.json.</summary>
public sealed record ControlInfo(int Port, string Token, int Pid)
{
    private const string TokenHeader = "X-GTAnimator-Token";

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GTAnimator", "control.json");

    public static string HeaderName => TokenHeader;

    public static ControlInfo? Read()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var info = JsonSerializer.Deserialize<ControlInfo>(File.ReadAllText(FilePath));
            if (info is null || info.Port is < 1 or > 65535 || string.IsNullOrEmpty(info.Token)) return null;
            // A crashed app leaves the file behind; its process id tells whether it is still there.
            return IsRunning(info.Pid) ? info : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            return !System.Diagnostics.Process.GetProcessById(pid).HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>
/// Lets other programs on this computer (the MCP server) drive the running app. It listens on 127.0.0.1 only and
/// every request needs a secret token that only this user can read, so web pages and other users cannot use it.
/// </summary>
public sealed class ControlServer : IDisposable
{
    private readonly Func<string, JsonObject?, Task<JsonNode>> _call;
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private HttpListener? _listener;
    private int _port;

    public ControlServer(Func<string, JsonObject?, Task<JsonNode>> call) => _call = call;

    public bool Start()
    {
        var random = new Random();
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var port = random.Next(49152, 65535);
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
            }
            catch (HttpListenerException)
            {
                listener.Close();
                continue;
            }
            _listener = listener;
            _port = port;
            Directory.CreateDirectory(Path.GetDirectoryName(ControlInfo.FilePath)!);
            File.WriteAllText(ControlInfo.FilePath, JsonSerializer.Serialize(new ControlInfo(port, _token, Environment.ProcessId)));
            _ = Task.Run(Loop);
            return true;
        }
        return false;
    }

    private async Task Loop()
    {
        var listener = _listener!;
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            _ = Task.Run(() => Handle(context));
        }
    }

    private async Task Handle(HttpListenerContext context)
    {
        var (status, body) = (200, new JsonObject());
        try
        {
            var request = context.Request;
            var token = request.Headers[ControlInfo.HeaderName] ?? "";
            // The token proves the caller read our file; the host and origin checks stop DNS rebinding and browsers.
            if (request.Headers["Origin"] is not null || request.Url?.Host != "127.0.0.1" || !SameToken(token))
            {
                (status, body) = (403, new JsonObject { ["ok"] = false, ["error"] = "forbidden" });
            }
            else if (request.HttpMethod == "GET" && request.Url!.AbsolutePath == "/ping")
            {
                body = new JsonObject { ["ok"] = true, ["app"] = "GTAnimator" };
            }
            else if (request.HttpMethod == "POST" && request.Url!.AbsolutePath == "/call")
            {
                using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
                var message = JsonNode.Parse(await reader.ReadToEndAsync())?.AsObject()
                    ?? throw new ArgumentException("Empty request.");
                var name = message["name"]?.GetValue<string>() ?? throw new ArgumentException("Missing tool name.");
                var result = await _call(name, message["arguments"] as JsonObject);
                body = new JsonObject { ["ok"] = true, ["result"] = result };
            }
            else
            {
                (status, body) = (404, new JsonObject { ["ok"] = false, ["error"] = "not found" });
            }
        }
        catch (Exception e)
        {
            body = new JsonObject { ["ok"] = false, ["error"] = e.Message };
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or IOException)
        {
            // The caller went away.
        }
    }

    private bool SameToken(string given) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(_token));

    public void Dispose()
    {
        try
        {
            _listener?.Close();
            if (ControlInfo.Read() is { } info && info.Pid == Environment.ProcessId) File.Delete(ControlInfo.FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // Nothing useful to do while closing.
        }
    }
}

/// <summary>Talks to the running app. Used by the MCP server to forward tool calls.</summary>
public sealed class ControlClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>Returns a client when the app is running and answers, otherwise null.</summary>
    public static async Task<ControlClient?> Connect()
    {
        if (ControlInfo.Read() is not { } info) return null;
        var client = new ControlClient(info);
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var request = client.Request(HttpMethod.Get, "/ping");
            using var response = await Http.SendAsync(request, cancel.Token);
            return response.IsSuccessStatusCode ? client : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    private readonly ControlInfo _info;

    private ControlClient(ControlInfo info) => _info = info;

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, $"http://127.0.0.1:{_info.Port}{path}");
        request.Headers.Add(ControlInfo.HeaderName, _info.Token);
        return request;
    }

    public async Task<JsonNode> Call(string name, JsonObject? arguments)
    {
        using var request = Request(HttpMethod.Post, "/call");
        request.Content = new StringContent(new JsonObject { ["name"] = name, ["arguments"] = arguments?.DeepClone() }.ToJsonString(),
            Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        using var response = await Http.SendAsync(request);
        var reply = JsonNode.Parse(await response.Content.ReadAsStringAsync())?.AsObject();
        if (reply?["ok"]?.GetValue<bool>() != true)
            throw new InvalidOperationException(reply?["error"]?.GetValue<string>() ?? $"The app answered {(int)response.StatusCode}.");
        return reply["result"]!;
    }
}

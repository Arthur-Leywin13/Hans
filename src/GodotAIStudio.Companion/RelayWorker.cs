using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

public sealed class RelayWorker : BackgroundService
{
    private readonly Uri relayUri;
    private readonly string relayToken;
    private readonly string localToken;
    private readonly HttpClient http = new();

    public RelayWorker(IConfiguration configuration)
    {
        var url = Environment.GetEnvironmentVariable("GODOT_AI_RELAY_URL");
        relayToken = Environment.GetEnvironmentVariable("GODOT_AI_RELAY_TOKEN") ?? "";
        localToken = Environment.GetEnvironmentVariable("GODOT_AI_TOKEN") ?? "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != "wss")
            throw new InvalidOperationException("GODOT_AI_RELAY_URL must be a secure wss:// URL.");
        if (relayToken.Length < 32 || localToken.Length < 32)
            throw new InvalidOperationException("Relay and local API tokens must each contain at least 32 characters.");
        relayUri = new Uri(parsed, "/agent");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", "Bearer " + relayToken);
            try
            {
                await socket.ConnectAsync(relayUri, stoppingToken);
                while (socket.State == WebSocketState.Open && !stoppingToken.IsCancellationRequested)
                    await ReceiveAndDispatch(socket, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { Console.Error.WriteLine("Relay connection: " + ex.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ReceiveAndDispatch(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        using var stream = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close) return;
            if (result.MessageType != WebSocketMessageType.Text || stream.Length + result.Count > 1_100_000)
                throw new InvalidDataException("Invalid or oversized relay message.");
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        using var document = JsonDocument.Parse(stream.ToArray());
        var root = document.RootElement;
        if (!root.TryGetProperty("type", out var type) || type.GetString() != "request" ||
            !root.TryGetProperty("id", out var idElement)) return;
        var id = idElement.GetString();
        var method = root.GetProperty("method").GetString() ?? "";
        var path = root.GetProperty("path").GetString() ?? "";
        if (id is null || !path.StartsWith("/", StringComparison.Ordinal) ||
            path.Contains('\r') || path.Contains('\n'))
            return;

        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri("http://127.0.0.1:8765" + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", localToken);
        if (root.TryGetProperty("body", out var body) && body.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
            request.Content = new StringContent(body.GetRawText(), Encoding.UTF8, "application/json");

        int status;
        JsonElement responseBody;
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            status = (int)response.StatusCode;
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            try
            {
                using var responseDoc = JsonDocument.Parse(responseText);
                responseBody = responseDoc.RootElement.Clone();
            }
            catch { responseBody = JsonSerializer.SerializeToElement(new { text = responseText }); }
        }
        catch (Exception ex)
        {
            status = (int)HttpStatusCode.BadGateway;
            responseBody = JsonSerializer.SerializeToElement(new { error = ex.Message });
        }

        var message = JsonSerializer.SerializeToUtf8Bytes(new { type = "response", id, status, body = responseBody });
        await socket.SendAsync(message, WebSocketMessageType.Text, true, cancellationToken);
    }
}

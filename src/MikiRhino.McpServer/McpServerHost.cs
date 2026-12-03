using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;
using MikiRhino.McpServer.Localization;

namespace MikiRhino.McpServer;

/// <summary>Opt-in, authenticated MCP 2025-03-26 Streamable HTTP with JSON responses.
/// CAD dispatch retains the registry's UI-thread/document/transaction ownership.</summary>
public sealed class McpServerHost : IAsyncDisposable
{
    public const string ProtocolVersion = "2025-03-26";
    private readonly IToolRegistry _tools;
    private readonly ISafetyGate _safety;
    private readonly uint _documentSerial;
    private readonly McpServerOptions _options;
    private readonly string _locale;
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly byte[] _tokenHash;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _toolLock = new(1, 1);
    private readonly ConcurrentDictionary<TcpClient, Task> _connections = new();
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private Task? _disposeTask;
    private string? _discoveryPath;

    public McpServerHost(IToolRegistry tools, ISafetyGate safetyGate, uint documentSerial,
        McpServerOptions? options = null, string locale = "en")
    {
        ArgumentNullException.ThrowIfNull(tools); ArgumentNullException.ThrowIfNull(safetyGate);
        if (documentSerial == 0) throw McpI18n.Error("mcp.document", locale);
        _options = options ?? new(); _options.Validate();
        _tools = tools; _safety = safetyGate; _documentSerial = documentSerial; _locale = locale;
        _tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(_token));
    }

    public Uri? Endpoint { get; private set; }

    /// <summary>Publish directly to the native credential file; the bearer never leaves this boundary.</summary>
    public void PublishDiscovery(string version, string rhinoVersion, string documentName,
        IReadOnlyList<string> capabilities, string? path = null)
    {
        lock (_sync)
        {
            if (Endpoint is null || _disposeTask is not null) throw McpI18n.Error("mcp.state", _locale);
            var target = path ?? McpBridgeDiscovery.DefaultPath;
            McpBridgeDiscovery.Write(new McpBridgeDescriptor
            {
                Version = version, RhinoVersion = rhinoVersion, EndpointUrl = Endpoint.AbsoluteUri, Token = _token,
                ActiveDocumentName = documentName, ActiveDocumentSerial = _documentSerial, Capabilities = capabilities
            }, target);
            _discoveryPath = target;
        }
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_listener is not null || _disposeTask is not null) throw McpI18n.Error("mcp.state", _locale);
            var listener = new TcpListener(IPAddress.Loopback, _options.Port);
            listener.Start(_options.MaxConnections);
            _listener = listener;
            Endpoint = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/mcp");
            _acceptLoop = AcceptAsync(listener);
        }
    }

    /// <summary>Only an explicit native copy action should request the credential-bearing form.</summary>
    public string GetClientSnippet(bool includeToken = false)
    {
        lock (_sync)
        {
            if (Endpoint is null || _disposeTask is not null) throw McpI18n.Error("mcp.state", _locale);
            return McpClientSnippetBuilder.Build(Endpoint, _token, includeToken);
        }
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                if (_connections.Count >= _options.MaxConnections) { client.Dispose(); continue; }
                var stream = client.GetStream();
                // A synchronously executing host must not occupy the accept loop; cancellation
                // notifications and Stop must remain serviceable while a CAD call is running.
                var work = Task.Run(() => ServeAsync(client, stream));
                _connections.TryAdd(client, work);
                _ = work.ContinueWith(_ => _connections.TryRemove(client, out var ignored),
                    CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (SocketException) when (_stop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (_stop.IsCancellationRequested) { }
    }

    private async Task ServeAsync(TcpClient client, NetworkStream stream)
    {
        using (client)
        using (stream)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            timeout.CancelAfter(_options.RequestTimeout);
            var http = new LoopbackHttpConnection(stream, _options.MaxRequestBytes);
            try
            {
                using (var headersTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
                {
                    headersTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                    await http.ReadHeadersAsync(headersTimeout.Token).ConfigureAwait(false);
                }
                if (http.Target != "/mcp") throw new HttpFailure(404);
                var authorization = http.Header("Authorization");
                var candidate = authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true ? authorization[7..] : "";
                // Hash to a fixed width so even wrong-length tokens take the fixed-time comparison path.
                if (!CryptographicOperations.FixedTimeEquals(_tokenHash, SHA256.HashData(Encoding.UTF8.GetBytes(candidate)))) throw new HttpFailure(401);
                if (http.Header("Host") != Endpoint!.Authority ||
                    http.Header("Origin") is { } origin && origin != Endpoint.GetLeftPart(UriPartial.Authority)) throw new HttpFailure(403);
                // March 2025 clients may omit this later-standardized header; a supplied version must match.
                if (http.Header("MCP-Protocol-Version") is { } version && version != ProtocolVersion) throw new HttpFailure(400);
                if (http.Method == "DELETE")
                {
                    var (id, session) = RequireSession(http);
                    lock (_sync) _sessions.Remove(id);
                    await session.Stop.CancelAsync().WaitAsync(timeout.Token).ConfigureAwait(false);
                    await http.ReplyAsync(204).ConfigureAwait(false);
                }
                else if (http.Method == "GET") { RequireSession(http); throw new HttpFailure(405); }
                else if (http.Method != "POST") throw new HttpFailure(405);
                else
                {
                    if (!http.Accepts("application/json") || !http.Accepts("text/event-stream")) throw new HttpFailure(406);
                    var body = await http.ReadJsonBodyAsync(timeout.Token).ConfigureAwait(false);
                    await PostAsync(http, body, timeout.Token).ConfigureAwait(false);
                }
            }
            catch (HttpFailure failure) { await TryReplyAsync(http, failure.Status).ConfigureAwait(false); }
            catch (JsonException) { await TryReplyAsync(http, 400, Error(null, -32700, "mcp.parse")).ConfigureAwait(false); }
            catch (OperationCanceledException) { await TryReplyAsync(http, 408).ConfigureAwait(false); }
            catch (EndOfStreamException) { await TryReplyAsync(http, 400).ConfigureAwait(false); }
            catch (IOException) { /* Peer disconnected; disconnection is not MCP cancellation. */ }
            catch (SocketException) { }
            catch (ObjectDisposedException) when (_stop.IsCancellationRequested) { }
            catch (Exception) { await TryReplyAsync(http, 500).ConfigureAwait(false); }
        }
    }

    private static async Task TryReplyAsync(LoopbackHttpConnection http, int status, object? body = null)
    {
        try { await http.ReplyAsync(status, body).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    private (string Id, Session Session) RequireSession(LoopbackHttpConnection http)
    {
        var id = http.Header("Mcp-Session-Id") ?? throw new HttpFailure(400);
        lock (_sync) return _sessions.TryGetValue(id, out var session) ? (id, session) : throw new HttpFailure(404);
    }

    private async Task PostAsync(LoopbackHttpConnection http, byte[] body, CancellationToken cancellationToken)
    {
        using var json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
        var root = json.RootElement;
        var batch = root.ValueKind == JsonValueKind.Array;
        if (!UniqueProperties(root) || batch && (root.GetArrayLength() is 0 or > 32))
        { await http.ReplyAsync(400, Error(null, -32600, "mcp.request")).ConfigureAwait(false); return; }
        var messages = batch ? root.EnumerateArray().ToArray() : [root];
        if (messages.Any(message => StringProperty(message, "method") == "initialize"))
        {
            if (batch || http.Header("Mcp-Session-Id") is not null || !ValidRequest(root, out var id))
            { await http.ReplyAsync(400, Error(null, -32600, "mcp.request")).ConfigureAwait(false); return; }
            if (id is null || !root.TryGetProperty("params", out var parameters) ||
                string.IsNullOrWhiteSpace(StringProperty(parameters, "protocolVersion")) ||
                !ObjectProperty(parameters, "capabilities", out _) || !ObjectProperty(parameters, "clientInfo", out var info) ||
                string.IsNullOrWhiteSpace(StringProperty(info, "name")) || StringProperty(info, "version") is null)
            { await http.ReplyAsync(200, Error(id, -32602, "mcp.params")).ConfigureAwait(false); return; }
            var sessionId = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            lock (_sync)
            {
                if (_sessions.Count >= _options.MaxSessions) throw new HttpFailure(503);
                cancellationToken.ThrowIfCancellationRequested();
                _sessions.Add(sessionId, new Session());
            }
            await http.ReplyAsync(200, Result(id, new
            {
                protocolVersion = ProtocolVersion, serverInfo = new { name = "miki-rhino", version = "0.2.0" }, capabilities = new { tools = new { } }
            }), sessionId).ConfigureAwait(false);
            return;
        }
        var (_, session) = RequireSession(http);
        var cancellations = new CancellationTokenSource?[messages.Length];
        try
        {
            // Reserve the entire received batch before an earlier request can block.
            // Cancellation and duplicate-ID checks must also see queued requests.
            lock (session.Pending)
            {
                for (var index = 0; index < messages.Length; index++)
                {
                    if (!ValidRequest(messages[index], out var id) || id is null || StringProperty(messages[index], "method") is null) continue;
                    var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.Stop.Token);
                    if (session.Pending.TryAdd(IdKey(id.Value), cancellation)) cancellations[index] = cancellation;
                    else cancellation.Dispose();
                }
                // Cancellation notifications in this same batch must not wait behind
                // the work they cancel. Initialization never reaches batch admission.
                foreach (var message in messages)
                    if (ValidRequest(message, out var id) && id is null && StringProperty(message, "method") == "notifications/cancelled" &&
                        ObjectProperty(message, "params", out var parameters) && parameters.TryGetProperty("requestId", out var target) && ValidId(target) &&
                        session.Pending.TryGetValue(IdKey(target), out var pending)) pending.Cancel();
            }
            var replies = new List<object>();
            for (var index = 0; index < messages.Length; index++)
            {
                var reply = await MessageAsync(messages[index], session, cancellations[index]).ConfigureAwait(false);
                Release(index);
                if (reply is not null) replies.Add(reply);
            }
            await http.ReplyAsync(replies.Count == 0 ? 202 : 200, replies.Count == 0 ? null : batch ? replies : replies[0]).ConfigureAwait(false);
        }
        finally
        {
            for (var index = 0; index < messages.Length; index++) Release(index);
        }

        void Release(int index)
        {
            if (cancellations[index] is not { } cancellation) return;
            var key = IdKey(messages[index].GetProperty("id"));
            lock (session.Pending)
            {
                if (session.Pending.TryGetValue(key, out var owner) && ReferenceEquals(owner, cancellation)) session.Pending.Remove(key);
                cancellations[index] = null;
                cancellation.Dispose();
            }
        }
    }

    private async Task<object?> MessageAsync(JsonElement message, Session session, CancellationTokenSource? cancellation)
    {
        if (!ValidRequest(message, out var id)) return Error(null, -32600, "mcp.request");
        var method = StringProperty(message, "method");
        if (method is null) return null; // Valid client response; no server-initiated requests are outstanding.
        if (id is null)
        {
            if (method == "notifications/initialized") session.Ready = true;
            // Cancellation notifications were handled once, at admission.
            return null; // Notifications never invoke tools and never receive JSON-RPC responses.
        }
        if (cancellation is null) return Error(id, -32600, "mcp.request"); // A valid request whose ID was already reserved.
        try
        {
            cancellation.Token.ThrowIfCancellationRequested();
            if (method == "ping") return Result(id, new { });
            if (!session.Ready) return Error(id, -32002, "mcp.initialization");
            if (method == "tools/list") return Result(id, new { tools = _tools.ListTools().Select(tool => new
            {
                name = tool.Name, description = tool.Description, inputSchema = tool.Parameters,
                annotations = new { readOnlyHint = tool.ReadOnly && !tool.Destructive, destructiveHint = tool.Destructive }
            }) });
            if (method != "tools/call") return Error(id, -32601, "mcp.method");
            if (!ObjectProperty(message, "params", out var parameters) || StringProperty(parameters, "name") is not { } name)
                return Error(id, -32602, "mcp.params");
            var arguments = parameters.TryGetProperty("arguments", out var value) ? value : JsonSerializer.SerializeToElement(new { });
            var descriptor = _tools.ListTools().SingleOrDefault(tool => tool.Name == name);
            if (descriptor is null || arguments.ValueKind != JsonValueKind.Object || !ToolArgumentValidator.IsValid(arguments, descriptor.Parameters))
                return Error(id, -32602, "mcp.params");
            await _toolLock.WaitAsync(cancellation.Token).ConfigureAwait(false);
            try
            {
                descriptor = descriptor.ForArguments(arguments);
                if (!descriptor.ReadOnly || descriptor.Destructive)
                {
                    // Native bridge opts into the shared workspace safety policy. Standalone
                    // hosts can still demand explicit approval, including non-Undo file side effects.
                    var kind = descriptor.Destructive || _options.RequireApprovalForWrites ? ApprovalKind.DestructiveChange : ApprovalKind.ToolWrite;
                    var request = new ApprovalRequest(Guid.NewGuid().ToString("N"), kind,
                        McpI18n.Text("mcp.approval", _locale), name + "\n" + arguments.GetRawText())
                    { RequiresExplicitApproval = _options.RequireApprovalForWrites || (descriptor.ReadOnly && descriptor.Destructive) };
                    if (!await _safety.RequestApprovalAsync(request, cancellation.Token).WaitAsync(cancellation.Token).ConfigureAwait(false))
                        return ToolResult(id, new(false, McpI18n.Text("mcp.denied", _locale)));
                }
                cancellation.Token.ThrowIfCancellationRequested();
                var result = await _tools.InvokeAsync(name, arguments, new(_documentSerial, cancellation.Token)).ConfigureAwait(false);
                return ToolResult(id, result);
            }
            finally { _toolLock.Release(); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return null; }
        catch (Exception) { return ToolResult(id, new(false, McpI18n.Text("mcp.failed", _locale))); }
    }

    private static object ToolResult(JsonElement? id, ToolCallResult result)
    {
        var content = new List<object> { new { type = "text", text = result.ContentText } };
        if (result.ViewportImageBase64 is { } image) content.Add(new { type = "image", data = image, mimeType = "image/png" });
        return Result(id, new { content, isError = !result.Success });
    }
    private static object Result(JsonElement? id, object result) => new { jsonrpc = "2.0", id, result };
    private object Error(JsonElement? id, int code, string key) => new { jsonrpc = "2.0", id, error = new { code, message = McpI18n.Text(key, _locale) } };
    private static bool ValidId(JsonElement id) => id.ValueKind == JsonValueKind.String || id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out _);
    private static string IdKey(JsonElement id) => id.ValueKind == JsonValueKind.String ? "s:" + id.GetString() : "n:" + id.GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static string? StringProperty(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool ObjectProperty(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }
    private static bool ValidRequest(JsonElement message, out JsonElement? id)
    {
        id = null;
        if (StringProperty(message, "jsonrpc") != "2.0") return false;
        if (message.TryGetProperty("id", out var found)) { if (!ValidId(found)) return false; id = found; }
        if (message.TryGetProperty("method", out var method))
            return method.ValueKind == JsonValueKind.String && !message.TryGetProperty("result", out _) && !message.TryGetProperty("error", out _) &&
                (!message.TryGetProperty("params", out var parameters) || parameters.ValueKind == JsonValueKind.Object);
        return id is not null && (message.TryGetProperty("result", out _) ^ message.TryGetProperty("error", out var error)) &&
            (!message.TryGetProperty("error", out _) || error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out _) && StringProperty(error, "message") is not null);
    }
    private static bool UniqueProperties(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() == element.EnumerateObject().Count() &&
            element.EnumerateObject().All(property => UniqueProperties(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().All(UniqueProperties),
        _ => true
    };

    public ValueTask DisposeAsync()
    {
        lock (_sync) return new(_disposeTask ??= StopAsync());
    }

    private async Task StopAsync()
    {
        var cancelled = _stop.CancelAsync();
        _listener?.Stop();
        if (_discoveryPath is not null) McpBridgeDiscovery.ClearMatching(Environment.ProcessId, _token, _discoveryPath);
        try
        {
            if (_acceptLoop is not null) await _acceptLoop.ConfigureAwait(false);
            await Task.WhenAll(_connections.Values.Append(cancelled)).WaitAsync(_options.ShutdownTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException) { /* A non-cooperative registry cannot keep the listener or sockets alive. */ }
        finally
        {
            foreach (var client in _connections.Keys) client.Dispose();
            lock (_sync) _sessions.Clear();
        }
    }

    private sealed class Session
    {
        internal volatile bool Ready;
        internal CancellationTokenSource Stop { get; } = new();
        internal Dictionary<string, CancellationTokenSource> Pending { get; } = new(StringComparer.Ordinal);
    }
}

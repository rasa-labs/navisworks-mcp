using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace NavisworksMcp.Server;

public sealed record InstanceInfo(
    int Pid,
    string Pipe,
    string? NavisworksVersion,
    string? Product,
    string? PluginVersion,
    string? Document,
    string? StartedAt);

/// <summary>
/// Talks to the NavisworksMcp plugin inside Navisworks over its named pipe.
/// One request at a time per connection; reconnects automatically if Navisworks restarts.
/// </summary>
public sealed class NavisworksConnection : IDisposable
{
    public const string NotRunningMessage =
        "Navisworks is not running, or the Navisworks MCP plugin is not loaded. Start Navisworks Manage 2026/2027 (with the NavisworksMcp bundle installed)";

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(150);

    private readonly ServerOptions _options;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private string? _connectedPipe;
    private int? _selectedPid;
    private long _nextId;

    public NavisworksConnection(ServerOptions options) => _options = options;

    public int? SelectedPid => _selectedPid;

    // ---------- discovery ----------

    public IReadOnlyList<InstanceInfo> DiscoverInstances()
    {
        var result = new List<InstanceInfo>();
        if (!Directory.Exists(_options.InstancesDirectory)) return result;

        foreach (var file in Directory.EnumerateFiles(_options.InstancesDirectory, "*.json"))
        {
            try
            {
                var info = JsonSerializer.Deserialize<InstanceInfo>(File.ReadAllText(file), JsonOptions);
                if (info is null || string.IsNullOrEmpty(info.Pipe)) continue;
                if (!IsProcessAlive(info.Pid))
                {
                    TryDelete(file); // stale file from a crashed Navisworks
                    continue;
                }
                result.Add(info);
            }
            catch (Exception) { /* half-written or locked file: skip */ }
        }
        return result.OrderByDescending(i => i.StartedAt).ToList();
    }

    public InstanceInfo SelectInstance(int pid)
    {
        var instance = DiscoverInstances().FirstOrDefault(i => i.Pid == pid)
                       ?? throw new McpException($"No running Navisworks instance with process id {pid}. Use list_instances.");
        _selectedPid = pid;
        return instance;
    }

    private string ResolvePipeName()
    {
        if (!string.IsNullOrEmpty(_options.Pipe)) return _options.Pipe;

        var instances = DiscoverInstances();
        if (_selectedPid is int pid)
        {
            var selected = instances.FirstOrDefault(i => i.Pid == pid);
            if (selected != null) return selected.Pipe;
            _selectedPid = null; // that Navisworks has exited; fall back to discovery
        }
        if (instances.Count == 0) throw new McpException(NotRunningMessage + ".");
        return instances[0].Pipe; // most recently started
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch { return false; }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch { }
    }

    // ---------- calls ----------

    /// <summary>Send a command and return the "result" JSON. Throws McpException with the plugin's message on failure.</summary>
    public async Task<JsonElement> CallAsync(string command, object? args = null, CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout ?? DefaultTimeout);
        var ct = timeoutCts.Token;

        await _lock.WaitAsync(ct);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    await EnsureConnectedAsync(ct);
                    return await SendAsync(command, args, ct);
                }
                catch (IOException) when (attempt == 0)
                {
                    Disconnect(); // Navisworks restarted or pipe broke: reconnect once
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    Disconnect(); // response may still arrive later; never reuse this stream
                    throw new McpException($"Navisworks did not answer '{command}' within {(timeout ?? DefaultTimeout).TotalSeconds:0} s. It may be busy or showing a dialog.");
                }
                catch (TimeoutException)
                {
                    Disconnect();
                    throw new McpException(NotRunningMessage + " (could not connect to the plugin pipe).");
                }
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<string> CallJsonAsync(string command, object? args = null, CancellationToken cancellationToken = default) =>
        (await CallAsync(command, args, cancellationToken)).GetRawText();

    private async Task EnsureConnectedAsync(CancellationToken ct)
    {
        var pipeName = ResolvePipeName();
        if (_pipe is { IsConnected: true } && _connectedPipe == pipeName) return;

        Disconnect();
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(3000, ct);
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }

        var utf8 = new UTF8Encoding(false);
        _pipe = pipe;
        _reader = new StreamReader(pipe, utf8);
        _writer = new StreamWriter(pipe, utf8) { AutoFlush = true, NewLine = "\n" };
        _connectedPipe = pipeName;
    }

    private async Task<JsonElement> SendAsync(string command, object? args, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var request = JsonSerializer.Serialize(new { id, command, client = _options.ClientType, args }, JsonOptions);
        await _writer!.WriteLineAsync(request.AsMemory(), ct);

        while (true)
        {
            var line = await _reader!.ReadLineAsync(ct) ?? throw new IOException("Navisworks closed the connection.");
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.GetInt64() != id)
                continue; // stale response from an earlier timed-out request

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
                return root.TryGetProperty("result", out var result) ? result.Clone() : default;

            var error = root.TryGetProperty("error", out var err) ? err.GetString() : "Unknown error from Navisworks.";
            throw new McpException(error ?? "Unknown error from Navisworks.");
        }
    }

    private void Disconnect()
    {
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _pipe?.Dispose(); } catch { }
        _writer = null;
        _reader = null;
        _pipe = null;
        _connectedPipe = null;
    }

    public void Dispose()
    {
        Disconnect();
        _lock.Dispose();
    }
}

using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NavisworksMcp.Tests;

/// <summary>
/// Stands in for the Navisworks plugin: listens on a named pipe and answers with the same wire protocol.
/// Echoes the command, client type and args so tests can check what the server forwarded.
/// </summary>
public sealed class FakePlugin : IAsyncDisposable
{
    // 1x1 transparent PNG
    public const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _tasks = new();

    public FakePlugin()
    {
        PipeName = "navisworks-mcp-test-" + Guid.NewGuid().ToString("N")[..8];
        _tasks.Add(Task.Run(AcceptLoop));
    }

    public string PipeName { get; }
    public List<JsonObject> Requests { get; } = new();

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            try { await pipe.WaitForConnectionAsync(_cts.Token); }
            catch (OperationCanceledException) { await pipe.DisposeAsync(); return; }
            lock (_tasks) _tasks.Add(Task.Run(() => Serve(pipe)));
        }
    }

    private async Task Serve(NamedPipeServerStream pipe)
    {
        var utf8 = new UTF8Encoding(false);
        await using (pipe)
        using (var reader = new StreamReader(pipe, utf8))
        await using (var writer = new StreamWriter(pipe, utf8) { AutoFlush = true, NewLine = "\n" })
        {
            try
            {
                while (await reader.ReadLineAsync(_cts.Token) is { } line)
                {
                    var req = JsonNode.Parse(line)!.AsObject();
                    lock (Requests) Requests.Add(req);
                    var command = req["command"]?.GetValue<string>();
                    JsonObject response = command switch
                    {
                        _ when command == "fail" || req["args"]?["name"]?.GetValue<string>() == "missing" => new JsonObject { ["id"] = req["id"]?.DeepClone(), ["ok"] = false, ["error"] = command == "fail" ? "Simulated failure" : "Viewpoint 'missing' not found." },
                        "get_view_image" => Ok(req, new JsonObject { ["file"] = "C:\\temp\\view.png", ["width"] = 1, ["height"] = 1, ["mimeType"] = "image/png", ["base64"] = TinyPng }),
                        _ => Ok(req, new JsonObject { ["echo"] = command, ["client"] = req["client"]?.DeepClone(), ["args"] = req["args"]?.DeepClone() }),
                    };
                    await writer.WriteLineAsync(response.ToJsonString());
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
    }

    private static JsonObject Ok(JsonObject req, JsonObject result) =>
        new() { ["id"] = req["id"]?.DeepClone(), ["ok"] = true, ["result"] = result };

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        Task[] tasks;
        lock (_tasks) tasks = _tasks.ToArray();
        try { await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
    }
}

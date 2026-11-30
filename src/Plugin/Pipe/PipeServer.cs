using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using NavisworksMcp.Shared;

namespace NavisworksMcp.Plugin.Pipe
{
    /// <summary>
    /// Named pipe "navisworks-mcp-{pid}" restricted to the current Windows user.
    /// Protocol: one JSON object per line. Request {id, command, client, args} → response {id, ok, result|error}.
    /// Several MCP server processes (e.g. a local stdio client + a remote HTTP client) may be connected at once.
    /// </summary>
    internal sealed class PipeServer : IDisposable
    {
        private readonly CommandRouter _router;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private int _activeConnections;

        public PipeServer(CommandRouter router)
        {
            _router = router;
            PipeName = Protocol.PipePrefix + Process.GetCurrentProcess().Id;
        }

        public string PipeName { get; }
        public int ActiveConnections => _activeConnections;
        public bool IsRunning { get; private set; }

        public void Start()
        {
            if (IsRunning) return;
            IsRunning = true;
            new Thread(AcceptLoop) { IsBackground = true, Name = "Navisworks MCP pipe listener" }.Start();
        }

        private static PipeSecurity CreateSecurity()
        {
            var security = new PipeSecurity();
            var user = WindowsIdentity.GetCurrent().User;
            security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
            return security;
        }

        private void AcceptLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64 * 1024, 64 * 1024, CreateSecurity());

                    var connected = pipe.BeginWaitForConnection(null, null);
                    WaitHandle.WaitAny(new[] { connected.AsyncWaitHandle, _cts.Token.WaitHandle });
                    if (_cts.IsCancellationRequested) { pipe.Dispose(); break; }
                    pipe.EndWaitForConnection(connected);

                    var client = pipe;
                    pipe = null;
                    new Thread(() => Serve(client)) { IsBackground = true, Name = "Navisworks MCP pipe client" }.Start();
                }
                catch (Exception)
                {
                    pipe?.Dispose();
                    if (_cts.IsCancellationRequested) break;
                    Thread.Sleep(500); // avoid a hot loop if pipe creation keeps failing
                }
            }
            IsRunning = false;
        }

        private void Serve(NamedPipeServerStream pipe)
        {
            Interlocked.Increment(ref _activeConnections);
            var utf8 = new UTF8Encoding(false);
            try
            {
                using (pipe)
                using (var reader = new StreamReader(pipe, utf8))
                using (var writer = new StreamWriter(pipe, utf8) { AutoFlush = true, NewLine = "\n" })
                {
                    string line;
                    while (!_cts.IsCancellationRequested && (line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        Dictionary<string, object> response;
                        try
                        {
                            var req = new Args(Json.ParseObject(line));
                            var rawArgs = req.Raw("args") as Dictionary<string, object>;
                            response = _router.Handle(req.Raw("id"), req.Str("command"), rawArgs, req.Str("client", Protocol.ClientLocal));
                        }
                        catch (Exception ex)
                        {
                            response = new Dictionary<string, object> { ["ok"] = false, ["error"] = "Bad request: " + ex.Message };
                        }

                        string json;
                        try { json = Json.Serialize(response); }
                        catch (Exception ex)
                        {
                            json = Json.Serialize(new Dictionary<string, object>
                            {
                                ["id"] = response.TryGetValue("id", out var id) ? id : null,
                                ["ok"] = false,
                                ["error"] = "Could not serialize result: " + ex.Message,
                            });
                        }
                        writer.WriteLine(json);
                    }
                }
            }
            catch (IOException) { /* client disconnected */ }
            catch (ObjectDisposedException) { }
            finally
            {
                Interlocked.Decrement(ref _activeConnections);
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
        }
    }
}

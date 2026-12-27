using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BimTd.Core;

class CoreTests
{
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static string Send(Endpoint ep, string token, string session, string operation, long deadline, bool? dryRun = null)
    {
        using (var client = new TcpClient("127.0.0.1", ep.port))
        {
            client.ReceiveTimeout = 3000;
            using (var stream = client.GetStream())
            {
                string text = "{\"id\":\"test-1\",\"token\":\"" + token + "\",\"session\":\"" + session +
                    "\",\"operation\":\"" + operation + "\",\"limit\":10,\"deadlineUnixMs\":" + deadline + (dryRun.HasValue ? ",\"dryRun\":" + dryRun.Value.ToString().ToLowerInvariant() : "") + "}\n";
                byte[] bytes = Encoding.UTF8.GetBytes(text); stream.Write(bytes, 0, bytes.Length);
                return new StreamReader(stream, Encoding.UTF8).ReadLine();
            }
        }
    }
    static TcpClient OpenDesktop(Endpoint ep, string name)
    {
        var socket = new TcpClient("127.0.0.1", ep.port);
        socket.ReceiveTimeout = 3000;
        var req = new BridgeRequest { id = "presence", token = ep.token, session = ep.session,
            operation = "desktop_session", desktopClient = name, deadlineUnixMs = Clock.UnixMilliseconds + 3000 };
        var bytes = Encoding.UTF8.GetBytes(JsonCodec.Write(req) + "\n");
        socket.GetStream().Write(bytes, 0, bytes.Length);
        var ack = new StreamReader(socket.GetStream()).ReadLine();
        Assert(JsonCodec.Read<BridgeResponse>(ack).ok, "Desktop handshake accepted");
        return socket;
    }
    static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "bimtd-core-" + Guid.NewGuid().ToString("N"));
        int dispatches = 0;
        try
        {
            using (var host = new BridgeHost(root, "2023", request => {
                Interlocked.Increment(ref dispatches);
                return Task.FromResult(BridgeResponse.Success(request.id, new BridgeData { message = "Actual core response" }));
            }))
            {
                Assert(!host.IsRunning, "Starts OFF");
                host.Start(); Assert(host.IsRunning, "Start listener");
                Endpoint ep = JsonCodec.Read<Endpoint>(File.ReadAllText(host.EndpointPath));
                Assert(ep.token.Length == 64, "256-bit hex token");
                Assert(ep.year == "2023" && ep.pid == System.Diagnostics.Process.GetCurrentProcess().Id, "Correct target");
                var ok = JsonCodec.Read<BridgeResponse>(Send(ep, ep.token, ep.session, "document", Clock.UnixMilliseconds + 2000));
                Assert(ok.ok && ok.result.message == "Actual core response", "Dispatch through real TCP");
                Assert(ok.result.connection.session == ep.session, "Authenticated identity in response");
                Assert(!host.HasDesktopClient, "Starting the listener and reading the model do not connect a desktop");
                using (var first = OpenDesktop(ep, "claude-desktop"))
                {
                    var second = OpenDesktop(ep, "codex-desktop");
                    using (var third = OpenDesktop(ep, "antigravity-desktop"))
                    {
                        Assert(SpinWait.SpinUntil(() => host.IsConnected("antigravity-desktop") &&
                            host.IsConnected("claude-desktop") && host.IsConnected("codex-desktop"), 2000),
                            "All three desktop clients can be connected at once");
                    }
                    Assert(SpinWait.SpinUntil(() => !host.IsConnected("antigravity-desktop") &&
                        host.IsConnected("codex-desktop") && host.IsConnected("claude-desktop"), 2000),
                        "Closing one desktop clears only its own status");
                    using (var cli = OpenDesktop(ep, "codex-cli"))
                    using (var ide = OpenDesktop(ep, "codex-vscode"))
                    {
                        Assert(SpinWait.SpinUntil(() => host.IsConnected("codex-cli") && host.IsConnected("codex-vscode") &&
                            host.IsConnected("codex-desktop"), 2000), "Codex desktop, CLI, and editor sessions coexist");
                    }
                    Assert(SpinWait.SpinUntil(() => !host.IsConnected("codex-cli") && !host.IsConnected("codex-vscode") &&
                        host.IsConnected("codex-desktop"), 2000), "CLI and editor disconnects do not clear desktop sessions");
                    first.Close();
                    Assert(host.HasDesktopClient, "One remaining desktop keeps the status connected");
                    second.Close();
                    Assert(SpinWait.SpinUntil(() => !host.HasDesktopClient, 2000), "Closing the final desktop clears connection status");
                }
                var denied = JsonCodec.Read<BridgeResponse>(Send(ep, "wrong", ep.session, "document", Clock.UnixMilliseconds + 2000));
                Assert(!denied.ok && denied.error.code == "AUTH", "Bad token rejected");
                var expired = JsonCodec.Read<BridgeResponse>(Send(ep, ep.token, ep.session, "document", Clock.UnixMilliseconds - 1));
                Assert(!expired.ok && expired.error.code == "EXPIRED", "Expired request rejected");
                var unknown = JsonCodec.Read<BridgeResponse>(Send(ep, ep.token, ep.session, "delete", Clock.UnixMilliseconds + 2000));
                Assert(!unknown.ok && unknown.error.code == "OPERATION", "Unknown operation rejected");
                Assert(dispatches == 1, "Invalid requests never dispatch");
                host.Stop(); Assert(!host.IsRunning && !File.Exists(host.EndpointPath), "Disconnect removes endpoint");
                host.Start();
                var ep2 = JsonCodec.Read<Endpoint>(File.ReadAllText(host.EndpointPath));
                Assert(ep2.session != ep.session && ep2.token != ep.token, "Reconnect rotates session and token");
                var stale = JsonCodec.Read<BridgeResponse>(Send(ep2, ep.token, ep.session, "status", Clock.UnixMilliseconds + 2000));
                Assert(!stale.ok && stale.error.code == "AUTH", "Old session is invalid");
            }
            using (var host = new BridgeHost(root, "2023", request => new TaskCompletionSource<BridgeResponse>().Task))
            {
                host.Start(); var ep = JsonCodec.Read<Endpoint>(File.ReadAllText(host.EndpointPath));
                var timed = JsonCodec.Read<BridgeResponse>(Send(ep, ep.token, ep.session, "document", Clock.UnixMilliseconds + 100));
                Assert(!timed.ok && timed.error.code == "TIMEOUT", "Deadline bounds dispatch wait");
                var unknown = JsonCodec.Read<BridgeResponse>(Send(ep,ep.token,ep.session,"rename_floor_plans",Clock.UnixMilliseconds+100,false));
                Assert(!unknown.ok && unknown.error.code == "UNKNOWN_OUTCOME", "Write timeout must require re-read, never blind retry");
            }
            using(var host=new BridgeHost(root,"2023",r=>{Thread.Sleep(150);return Task.FromResult(BridgeResponse.Success(r.id,new BridgeData{committed=true}));})) {
                host.Start();var ep=JsonCodec.Read<Endpoint>(File.ReadAllText(host.EndpointPath));
                var committed=JsonCodec.Read<BridgeResponse>(Send(ep,ep.token,ep.session,"rename_floor_plans",Clock.UnixMilliseconds+100,false));
                Assert(committed.ok && committed.result.committed,"Known commit is not falsely reported expired");
            }
            BridgeRequest captured = null;
            using (var ready = new ManualResetEventSlim(false))
            using (var host = new BridgeHost(root, "2023", request => { captured = request; ready.Set(); return new TaskCompletionSource<BridgeResponse>().Task; }))
            {
                host.Start(); var ep = JsonCodec.Read<Endpoint>(File.ReadAllText(host.EndpointPath));
                using (var client = new TcpClient("127.0.0.1", ep.port)) {
                    string json = "{\"id\":\"cancel\",\"token\":\"" + ep.token + "\",\"session\":\"" + ep.session + "\",\"operation\":\"document\",\"deadlineUnixMs\":" + (Clock.UnixMilliseconds+5000) + "}\n";
                    byte[] bytes=Encoding.UTF8.GetBytes(json); client.GetStream().Write(bytes,0,bytes.Length);
                    Assert(ready.Wait(2000), "Request queued before cancel");
                }
                Assert(SpinWait.SpinUntil(() => !captured.IsValidNow, 1500), "Peer close invalidates queued request");
            }
            using (var host = new BridgeHost(root, "2023", request => Task.FromResult(BridgeResponse.Success(request.id,new BridgeData()))))
            {
                host.Start(); var ep=JsonCodec.Read<Endpoint>(File.ReadAllText(host.EndpointPath));
                var idle=new System.Collections.Generic.List<TcpClient>();
                try {
                    for(int i=0;i<32;i++) idle.Add(new TcpClient("127.0.0.1",ep.port));
                    Thread.Sleep(31000);
                    var next=JsonCodec.Read<BridgeResponse>(Send(ep,ep.token,ep.session,"status",Clock.UnixMilliseconds+2000));
                    Assert(next.ok,"Idle clients expire and release admission slots on net48");
                } finally { foreach(var client in idle)client.Close(); }
                File.WriteAllText(host.EndpointPath,"{");
                host.Stop(); Assert(!host.IsRunning,"Corrupt endpoint cannot break Disconnect");
            }
            Console.WriteLine("PASS Core: authenticated TCP, dispatch, expiry, operation validation, stop, reconnect, timeout");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BimTd.Core
{
    public sealed class BridgeHost : IDisposable
    {
        const int MaxBytes = 1024 * 1024;
        readonly object gate = new object();
        readonly string runtimeDir, year, processStartedUtc;
        readonly int pid;
        readonly Func<BridgeRequest, Task<BridgeResponse>> dispatch;
        readonly ConcurrentDictionary<TcpClient, byte> clients = new ConcurrentDictionary<TcpClient, byte>();
        readonly System.Collections.Generic.Dictionary<TcpClient,string> desktopClients = new System.Collections.Generic.Dictionary<TcpClient,string>();
        public bool IsConnected(string client) { lock (gate) return desktopClients.ContainsValue(client); }
        public bool HasDesktopClient { get { lock (gate) return desktopClients.Count > 0; } }
        TcpListener listener;
        CancellationTokenSource lifetime;
        Endpoint endpoint;
        public string EndpointPath { get; private set; }
        public bool IsRunning { get { lock (gate) return listener != null; } }

        public BridgeHost(string runtimeDir, string year, Func<BridgeRequest, Task<BridgeResponse>> dispatch)
        {
            this.runtimeDir = runtimeDir; this.year = year; this.dispatch = dispatch;
            using (var process = Process.GetCurrentProcess()) { pid = process.Id; processStartedUtc = process.StartTime.ToUniversalTime().ToString("o"); }
            EndpointPath = Path.Combine(runtimeDir, "revit-" + pid + ".json");
        }
        public void Start()
        {
            lock (gate)
            {
                if (listener != null) return;
                Directory.CreateDirectory(runtimeDir);
                var acl = new DirectorySecurity(); acl.SetAccessRuleProtection(true, false);
                SecurityIdentifier owner;
                using (var identity = WindowsIdentity.GetCurrent()) { owner = identity.User; }
                foreach (var sid in new[] { owner, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                    acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(runtimeDir).SetAccessControl(acl);
                byte[] secret = new byte[32]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(secret);
                var next = new TcpListener(IPAddress.Loopback, 0);
                try
                {
                    next.Start(32);
                    endpoint = new Endpoint { pid = pid, year = year, processStartedUtc = processStartedUtc,
                        session = Guid.NewGuid().ToString("N"), token = BitConverter.ToString(secret).Replace("-", "").ToLowerInvariant(),
                        port = ((IPEndPoint)next.LocalEndpoint).Port };
                    string temp = EndpointPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllText(temp, JsonCodec.Write(endpoint), new UTF8Encoding(false));
                    if (File.Exists(EndpointPath)) File.Delete(EndpointPath);
                    File.Move(temp, EndpointPath);
                    lifetime = new CancellationTokenSource(); listener = next;
                    var ct = lifetime.Token; var ep = endpoint;
                    Task.Run(() => AcceptLoop(next, ep, ct));
                }
                catch { next.Stop(); endpoint = null; throw; }
            }
        }
        public void Stop()
        {
            lock (gate)
            {
                if (listener == null) return;
                var previous = endpoint; endpoint = null;
                desktopClients.Clear();
                lifetime.Cancel(); listener.Stop(); listener = null;
                foreach (var pair in clients) { pair.Key.Close(); }
                try
                {
                    if (File.Exists(EndpointPath) && JsonCodec.Read<Endpoint>(File.ReadAllText(EndpointPath)).session == previous.session)
                        File.Delete(EndpointPath);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Runtime.Serialization.SerializationException) { }
                lifetime.Dispose(); lifetime = null;
            }
        }
        bool Current(Endpoint ep, CancellationToken ct)
        { lock (gate) return !ct.IsCancellationRequested && endpoint != null && endpoint.session == ep.session; }
        async Task AcceptLoop(TcpListener source, Endpoint ep, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await source.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { break; }
                if (ct.IsCancellationRequested || clients.Count >= 32) { client.Close(); continue; }
                clients.TryAdd(client, 0);
                var active = client;
                Forget(Task.Run(async () => { try { await Serve(active, ep, ct).ConfigureAwait(false); } finally { byte value; clients.TryRemove(active, out value); active.Close(); } }));
            }
        }
        static bool SecretEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0; for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i]; return diff == 0;
        }
        async Task Serve(TcpClient client, Endpoint ep, CancellationToken parent)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(parent))
            using (var stream = client.GetStream())
            {
                timeout.CancelAfter(30000); var ct = timeout.Token;
                using (ct.Register(() => client.Close()))
                {
                string id = null; BridgeResponse invalid = null;
                try
                {
                    string line = await ReadLine(stream, ct).ConfigureAwait(false);

                    var request = JsonCodec.Read<BridgeRequest>(line); id = request.id;
                    BridgeResponse response;
                    if (id == null || id.Length > 128) response = BridgeResponse.Failure(id, "REQUEST", "ID yêu cầu không hợp lệ.");
                    else if (!SecretEquals(request.token, ep.token) || request.session != ep.session || !Current(ep, parent))
                        response = BridgeResponse.Failure(id, "AUTH", "Không được phép hoặc phiên kết nối đã thay đổi.");
                    else if (request.deadlineUnixMs <= Clock.UnixMilliseconds)
                        response = BridgeResponse.Failure(id, "EXPIRED", "Yêu cầu đã hết hạn.");
                    else if (request.operation == "desktop_session" &&
                        (request.desktopClient == "claude-desktop" || request.desktopClient == "codex-desktop" || request.desktopClient == "antigravity-desktop" ||
                         request.desktopClient == "codex-cli" || request.desktopClient == "claude-cli" || request.desktopClient == "antigravity-cli" ||
                         request.desktopClient == "codex-vscode" || request.desktopClient == "claude-vscode" || request.desktopClient == "antigravity-vscode"))
                    {
                        timeout.CancelAfter(Timeout.Infinite);
                        await WriteLine(stream, BridgeResponse.Success(id, new BridgeData {
                            connection = new ConnectionInfo { pid = ep.pid, year = ep.year,
                                processStartedUtc = ep.processStartedUtc, session = ep.session, observedUtc = DateTime.UtcNow.ToString("o") }
                        }), ct).ConfigureAwait(false);
                        lock (gate)
                        {
                            if (endpoint != ep || ct.IsCancellationRequested) return;
                            desktopClients.Add(client,request.desktopClient);
                        }
                        try { await stream.ReadAsync(new byte[1], 0, 1, ct).ConfigureAwait(false); }
                        finally { lock (gate) desktopClients.Remove(client); }
                        return;
                    }
                    else if (request.operation != "status" && request.operation != "document" && request.operation != "levels" && request.operation != "selection" && request.operation != "floor_plans" && request.operation != "rename_floor_plans" && request.operation != "capabilities" && request.operation != "commands" && request.operation != "ribbon" && request.operation != "post_command" && request.operation != "execute_csharp")
                        response = BridgeResponse.Failure(id, "OPERATION", "Thao tác không được hỗ trợ.");
                    else if (request.operation == "selection" && (request.limit < 1 || request.limit > 500))
                        response = BridgeResponse.Failure(id, "ARGUMENT", "Giới hạn selection phải từ 1 đến 500.");
                    else
                    {
                        request.deadlineUnixMs = Math.Min(request.deadlineUnixMs, Clock.UnixMilliseconds + 25000);
                        request.IsCurrent = () => Current(ep, parent) && !ct.IsCancellationRequested;
                        Forget(MonitorPeer(client, timeout));
                        var work = dispatch(request);
                        var remaining = (int)Math.Max(1, request.deadlineUnixMs - Clock.UnixMilliseconds);
                        await Task.WhenAny(work, Task.Delay(remaining, ct)).ConfigureAwait(false);
                        if (!work.IsCompleted)
                            response = BridgeResponse.Failure(id, RequestPolicy.MayMutate(request) ? "UNKNOWN_OUTCOME" : "TIMEOUT", RequestPolicy.MayMutate(request) ? "Chưa xác định đầy đủ tác động. Đọc lại trạng thái trước khi thao tác tiếp; không tự gửi lại lệnh." : "Hết thời hạn chờ Revit. Đóng hộp thoại đang chặn rồi thử lại.");
                        else response = await work.ConfigureAwait(false);
                        if (!request.IsValidNow && response.ok && !response.result.committed && !response.result.effectOccurred) response = BridgeResponse.Failure(id, "EXPIRED", "Phiên đã tắt hoặc yêu cầu hết hạn.");
                    }
                    if (response.ok)
                    {
                        response.result.connection = new ConnectionInfo { pid = ep.pid, year = ep.year, processStartedUtc = ep.processStartedUtc,
                            session = ep.session, observedUtc = DateTime.UtcNow.ToString("o") };
                    }
                    await WriteLine(stream, response, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (Exception)
                {
                    invalid = BridgeResponse.Failure(id, "REQUEST", "Yêu cầu hoặc trạng thái Revit không hợp lệ.");
                }
                if (invalid != null) {
                    try { await WriteLine(stream, invalid, ct).ConfigureAwait(false); }
                    catch { /* Client disconnected; never log request/token. */ }
                }
                timeout.Cancel();
                }
            }
        }
        static async Task<string> ReadLine(NetworkStream stream, CancellationToken ct)
        {
            byte[] chunk = new byte[4096];
            using (var data = new MemoryStream())
            {
                while (true)
                {
                    int n = await stream.ReadAsync(chunk, 0, chunk.Length, ct).ConfigureAwait(false);
                    if (n == 0) throw new IOException("Disconnected");
                    int end = Array.IndexOf(chunk, (byte)10, 0, n); int count = end >= 0 ? end : n;
                    if (data.Length + count > MaxBytes) throw new InvalidDataException("Message limit");
                    data.Write(chunk, 0, count);
                    if (end >= 0) return new UTF8Encoding(false, true).GetString(data.ToArray());
                }
            }
        }
        static async Task MonitorPeer(TcpClient client, CancellationTokenSource cancellation)
        {
            try
            {
                var ct = cancellation.Token;
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(100, ct).ConfigureAwait(false);
                    if (client.Client.Poll(0, SelectMode.SelectRead)) { cancellation.Cancel(); return; }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (SocketException) { try { cancellation.Cancel(); } catch (ObjectDisposedException) { } }
        }
        static async Task WriteLine(NetworkStream stream, BridgeResponse response, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonCodec.Write(WireBudget.Fit(response)) + "\n");
            await stream.WriteAsync(bytes, 0, bytes.Length, ct).ConfigureAwait(false);
        }
        public void Dispose() { Stop(); }
        static void Forget(Task task) { task.ContinueWith(t => { var observed = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using EventHorizon.Hosting;
using EventHorizon.Models;
using EventHorizon.Persistence;

namespace EventHorizon;

internal sealed class PlannerSync : IDisposable
{
    public const int DiscoveryPort = 47820;

    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private static readonly JsonSerializerOptions Line = new(JsonIo.Options) { WriteIndented = false };

    private readonly HorizonStore store;
    private readonly string origin = Guid.NewGuid().ToString("N");
    private readonly object gate = new();
    private readonly ConcurrentQueue<string> inbox = new();
    private readonly List<Peer> peers = [];

    private CancellationTokenSource? life;
    private TcpListener? listener;
    private long revision;
    private bool applying;
    private bool pending;
    private DateTime nextSendUtc;
    private string? sharedEventId;

    public PlannerSync(HorizonStore store)
    {
        this.store = store;
        this.store.Changed += this.OnChanged;
    }

    public string JoinCode { get; set; } = "";

    public bool IsHost { get; private set; }

    public bool Sharing { get; private set; }

    public string? Code { get; private set; }

    public string? Direct { get; private set; }

    public string Status { get; private set; } = "Not sharing.";

    public string? Error { get; private set; }

    public int Others { get; private set; }

    public void StartHost()
    {
        var ev = this.store.SelectedEvent();
        if (ev is null)
        {
            this.Error = "Select an event before you create a sync code.";
            return;
        }

        this.Stop();
        var code = NewCode();
        if (!TryListen(out var listen, out var port, out var problem))
        {
            this.Error = problem;
            return;
        }

        var tokenSource = new CancellationTokenSource();
        this.life = tokenSource;
        this.listener = listen;
        this.IsHost = true;
        this.Sharing = true;
        this.Code = code;
        this.sharedEventId = ev.EventId;
        this.revision = 0;
        this.Error = null;
        var address = LocalAddress();
        this.Direct = address is null ? null : code + "@" + address + ":" + port;
        this.Status = "Code " + Pretty(code) + ". Waiting for another planner.";
        var token = tokenSource.Token;
        _ = Task.Run(() => this.AcceptLoop(listen, token));
        _ = Task.Run(() => this.BeaconLoop(code, port, token));
        _ = Task.Run(() => this.RelayLoop(code, true, token));
        this.pending = true;
        this.nextSendUtc = DateTime.UtcNow;
    }

    public void Join(string raw)
    {
        if (!TryReadCode(raw, out var code, out var host, out var port, out var problem))
        {
            this.Error = problem;
            return;
        }

        if (this.IsHost && this.Sharing && host is null && string.Equals(this.Code, code, StringComparison.OrdinalIgnoreCase))
        {
            this.Error = null;
            this.Status = "This computer already created " + Pretty(code) + ". The other planner enters it. Join is not used here.";
            return;
        }

        this.Stop();
        var tokenSource = new CancellationTokenSource();
        this.life = tokenSource;
        this.IsHost = false;
        this.Sharing = true;
        this.Code = code;
        this.Error = null;
        this.Status = host is null
            ? "Looking for " + Pretty(code) + "."
            : "Connecting to " + host + ".";
        var token = tokenSource.Token;
        _ = Task.Run(() => host is null ? this.FindAny(code, token) : this.SeekLoop(code, host, port, token));
    }

    public void Stop()
    {
        if (this.IsHost && this.relayOn && this.Code is { } closing)
        {
            var url = RelayBase + closing + "/close?me=" + this.origin;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var reply = await Http.PostAsync(url, null).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The room closes by itself later.
                }
            });
        }

        this.outbox.Clear();
        this.relayOthers = 0;
        this.Sharing = false;
        this.IsHost = false;
        this.Code = null;
        this.Direct = null;
        this.Others = 0;
        this.sharedEventId = null;
        this.pending = false;
        this.Status = "Not sharing.";
        try
        {
            this.life?.Cancel();
        }
        catch (Exception)
        {
            // Already stopped.
        }

        try
        {
            this.listener?.Stop();
        }
        catch (Exception)
        {
            // The listener was already closed.
        }

        this.listener = null;
        List<Peer> copy;
        lock (this.gate)
        {
            copy = this.peers.ToList();
            this.peers.Clear();
        }

        foreach (var peer in copy)
            peer.Close();
        this.life?.Dispose();
        this.life = null;
    }

    public void Pump()
    {
        while (this.inbox.TryDequeue(out var line))
        {
            if (line.StartsWith('\u0001'))
                this.ApplyLine(line[1..], true);
            else
                this.ApplyLine(line, false);
        }

        if (!this.pending || !this.Sharing || DateTime.UtcNow < this.nextSendUtc)
            return;

        this.pending = false;
        this.nextSendUtc = DateTime.UtcNow.AddMilliseconds(200);
        this.revision++;
        this.Broadcast(this.revision);
    }

    public void Dispose()
    {
        this.store.Changed -= this.OnChanged;
        this.Stop();
    }

    public static bool TryReadCode(string? raw, out string code, out string? host, out int port, out string error)
    {
        code = "";
        host = null;
        port = 0;
        error = "";
        var text = (raw ?? "").Trim().Replace(" ", "").Replace("-", "");
        if (text.Length == 0)
        {
            error = "Enter the sync code.";
            return false;
        }

        var at = text.IndexOf('@');
        var body = at < 0 ? text : text[..at];
        code = body.ToUpperInvariant();
        if (code.Length != 6 || code.Any(character => !Alphabet.Contains(character)))
        {
            error = "That sync code does not look right. It is six letters and numbers, like AB3-K7M.";
            return false;
        }

        if (at < 0)
            return true;

        var tail = text[(at + 1)..];
        var colon = tail.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(tail[(colon + 1)..], out port) || port is < 1 or > 65535)
        {
            error = "That address needs a host and a port, like AB3K7M@192.168.1.20:47821.";
            return false;
        }

        host = tail[..colon];
        return host.Length > 0;
    }

    private void OnChanged(string eventId)
    {
        if (this.applying || !this.Sharing || eventId != this.sharedEventId)
            return;

        this.pending = true;
    }

    private void ApplyLine(string line, bool fromRelay)
    {
        SyncMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<SyncMessage>(line, Line);
        }
        catch (JsonException)
        {
            return;
        }

        if (message is null || message.Kind != "snapshot" || message.Origin == this.origin)
            return;
        if (!string.Equals(message.Code, this.Code, StringComparison.OrdinalIgnoreCase))
            return;
        if (string.IsNullOrWhiteSpace(message.EventJson) || string.IsNullOrWhiteSpace(message.StateJson))
            return;

        EventDocument? ev;
        LiveEventState? state;
        try
        {
            ev = JsonIo.ReadText<EventDocument>(message.EventJson);
            state = JsonIo.ReadText<LiveEventState>(message.StateJson);
        }
        catch (JsonException)
        {
            this.Error = "A sync update could not be read.";
            return;
        }

        if (ev is null || state is null)
            return;

        var remoteNewer = message.Revision >= this.revision;
        var chosenEvent = ev;
        var chosenState = state;
        var sendBack = false;
        if (this.store.Events.ContainsKey(ev.EventId))
        {
            var localEvent = this.store.Events[ev.EventId];
            var localState = this.store.StateFor(ev.EventId);
            chosenEvent = remoteNewer ? ev : localEvent;
            chosenState = LiveMerge.Apply(localState, state, remoteNewer);
            sendBack = LiveMerge.Differs(chosenState, state);
        }

        this.applying = true;
        try
        {
            this.store.ApplySync(chosenEvent, chosenState);
            this.sharedEventId = chosenEvent.EventId;
            if (message.Revision > this.revision)
                this.revision = message.Revision;
            if (sendBack)
                this.pending = true;
            this.Error = null;
            this.Status = "Live with the other planners. " + chosenEvent.EventName + " is updating as they edit.";
        }
        catch (Exception)
        {
            this.Error = "A sync update could not be saved.";
        }
        finally
        {
            this.applying = false;
        }

        if (this.IsHost)
            this.SendRaw(line, message.Origin, toRelay: !fromRelay);
    }

    private void Broadcast(long revision)
    {
        var line = this.BuildSnapshot(revision);
        if (line is null)
            return;

        this.SendRaw(line, exceptOrigin: null);
        this.RefreshHostStatus();
    }

    private string? BuildSnapshot(long revision)
    {
        if (this.sharedEventId is null || !this.store.Events.TryGetValue(this.sharedEventId, out var ev))
            return null;

        var state = this.store.StateFor(ev.EventId);
        var message = new SyncMessage
        {
            Kind = "snapshot",
            Code = this.Code ?? "",
            Origin = this.origin,
            Revision = revision,
            EventJson = JsonSerializer.Serialize(ev, Line),
            StateJson = JsonSerializer.Serialize(state, Line),
        };
        return JsonSerializer.Serialize(message, Line);
    }

    private void SendRaw(string line, string? exceptOrigin, bool toRelay = true)
    {
        if (this.relayOn && toRelay && (!this.IsHost || this.relayOthers > 0))
            this.outbox.Enqueue(line);

        List<Peer> copy;
        lock (this.gate)
            copy = this.peers.ToList();

        foreach (var peer in copy)
        {
            if (exceptOrigin is not null && peer.Origin == exceptOrigin)
                continue;
            peer.Send(line);
        }
    }

    private async Task AcceptLoop(TcpListener listen, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await listen.AcceptTcpClientAsync(token);
                _ = Task.Run(() => this.Welcome(client), token);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
        catch (ObjectDisposedException)
        {
            // Stopping.
        }
        catch (Exception)
        {
            this.Error = "Sharing stopped because the connection closed.";
        }
    }

    private void Welcome(TcpClient client)
    {
        try
        {
            client.NoDelay = true;
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
            var helloLine = reader.ReadLine();
            var hello = helloLine is null ? null : JsonSerializer.Deserialize<SyncMessage>(helloLine, Line);
            if (hello is null || hello.Kind != "hello" || !string.Equals(hello.Code, this.Code, StringComparison.OrdinalIgnoreCase))
            {
                client.Close();
                return;
            }

            var peer = new Peer(stream, hello.Origin);
            lock (this.gate)
            {
                this.peers.Add(peer);
                this.Others = this.peers.Count + this.relayOthers;
            }

            this.pending = true;
            this.nextSendUtc = DateTime.UtcNow;
            this.RefreshHostStatus();
            string? line;
            while ((line = reader.ReadLine()) is not null)
                this.inbox.Enqueue(line);

            lock (this.gate)
            {
                this.peers.Remove(peer);
                this.Others = this.peers.Count + this.relayOthers;
            }

            this.RefreshHostStatus();
        }
        catch (Exception)
        {
            // The other planner disconnected.
        }
        finally
        {
            client.Close();
        }
    }

    private async Task SeekLoop(string code, string? host, int port, CancellationToken token)
    {
        try
        {
            if (host is null)
            {
                this.Status = "Looking for " + Pretty(code) + " on your network.";
                var found = await ListenForBeacon(code, token);
                if (found is null || token.IsCancellationRequested)
                {
                    if (this.Sharing)
                        this.Error = "No planner is sharing that code right now. Check the code with the host.";
                    return;
                }

                host = found.Address.ToString();
                port = found.Port;
            }

            if (token.IsCancellationRequested)
                return;

            this.Status = "Connecting.";
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, token);
            client.NoDelay = true;
            await using var stream = client.GetStream();
            var peer = new Peer(stream, "");
            var hello = JsonSerializer.Serialize(new SyncMessage { Kind = "hello", Code = code, Origin = this.origin }, Line);
            peer.Send(hello);
            lock (this.gate)
            {
                this.peers.Add(peer);
                this.Others = 1;
            }

            this.Status = "Connected. Waiting for the event.";
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
            string? line;
            while (!token.IsCancellationRequested && (line = reader.ReadLine()) is not null)
                this.inbox.Enqueue(line);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception)
        {
            if (this.Sharing)
                this.Error = "Could not connect. Check the code, and allow Event Horizon on private networks if Windows asks.";
        }
        finally
        {
            lock (this.gate)
            {
                this.peers.Clear();
                this.Others = 0;
            }

            if (this.Sharing && !this.IsHost)
                this.Status = "Disconnected.";
        }
    }

    private static async Task<IPEndPoint?> ListenForBeacon(string code, CancellationToken token)
    {
        var sockets = OpenSockets();
        if (sockets.Count == 0)
            return null;

        try
        {
            using var search = CancellationTokenSource.CreateLinkedTokenSource(token);
            search.CancelAfter(TimeSpan.FromSeconds(8));
            var found = new TaskCompletionSource<IPEndPoint?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = sockets.Select(item => SeekOn(item, code, found, search.Token)).ToArray();
            var completed = Task.WhenAll(tasks).ContinueWith(
                _ => found.TrySetResult(null),
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
            var result = await found.Task.ConfigureAwait(false);
            search.Cancel();
            try
            {
                await completed.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // One adapter stopped listening.
            }

            return result;
        }
        finally
        {
            foreach (var item in sockets)
                item.Dispose();
        }
    }

    private async Task BeaconLoop(string code, int port, CancellationToken token)
    {
        var sockets = OpenSockets();
        if (sockets.Count == 0)
        {
            this.Error = "This computer could not announce the sync code on the network.";
            return;
        }

        var payload = Encoding.ASCII.GetBytes("EH1 " + code + " " + port);
        var tasks = sockets.Select(item => this.AnnounceOn(item, payload, code, port, token)).ToArray();
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                this.Error = "This computer could not announce the sync code on the network.";
        }
        finally
        {
            foreach (var item in sockets)
                item.Dispose();
        }
    }

    private async Task AnnounceOn(LanSocket socket, byte[] payload, string code, int port, CancellationToken token)
    {
        var reply = Encoding.ASCII.GetBytes("EH1 " + code + " " + port);
        try
        {
            while (!token.IsCancellationRequested)
            {
                SendBeacon(socket, payload);
                using var slice = CancellationTokenSource.CreateLinkedTokenSource(token);
                slice.CancelAfter(TimeSpan.FromMilliseconds(400));
                try
                {
                    var result = await socket.Client.ReceiveAsync(slice.Token).ConfigureAwait(false);
                    var text = Encoding.ASCII.GetString(result.Buffer);
                    if (!IsQuery(text, code))
                        continue;

                    socket.Client.Send(reply, reply.Length, result.RemoteEndPoint);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    // Send the next announcement.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
        catch (Exception)
        {
            // This adapter stopped. The others keep announcing.
        }
    }

    private static async Task SeekOn(LanSocket socket, string code, TaskCompletionSource<IPEndPoint?> found, CancellationToken token)
    {
        var query = Encoding.ASCII.GetBytes("EH1? " + code);
        try
        {
            while (!token.IsCancellationRequested && !found.Task.IsCompleted)
            {
                SendBeacon(socket, query);
                using var slice = CancellationTokenSource.CreateLinkedTokenSource(token);
                slice.CancelAfter(TimeSpan.FromMilliseconds(400));
                try
                {
                    var result = await socket.Client.ReceiveAsync(slice.Token).ConfigureAwait(false);
                    var text = Encoding.ASCII.GetString(result.Buffer);
                    if (!TryReadBeacon(text, code, out var port))
                        continue;

                    found.TrySetResult(new IPEndPoint(result.RemoteEndPoint.Address, port));
                    return;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    // Ask again.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The search ended.
        }
        catch (Exception)
        {
            // This adapter could not hear the other planner.
        }
    }

    private void RefreshHostStatus()
    {
        if (!this.IsHost || this.Code is null)
            return;

        var count = this.Others;
        this.Status = count == 0
            ? "Code " + Pretty(this.Code) + ". Waiting for another planner."
            : "Code " + Pretty(this.Code) + ". Live with " + count + (count == 1 ? " planner." : " planners.");
    }

    private static bool TryListen(out TcpListener listener, out int port, out string error)
    {
        listener = null!;
        port = 0;
        error = "";
        for (var candidate = 47821; candidate < 47841; candidate++)
        {
            try
            {
                var listen = new TcpListener(IPAddress.Any, candidate);
                listen.Start();
                listener = listen;
                port = candidate;
                return true;
            }
            catch (SocketException)
            {
                // Try the next port.
            }
        }

        error = "Could not open a port for sharing. Another program may be using it.";
        return false;
    }

    private static string NewCode()
    {
        var bytes = new byte[6];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        var characters = new char[6];
        for (var index = 0; index < characters.Length; index++)
            characters[index] = Alphabet[bytes[index] % Alphabet.Length];
        return new string(characters);
    }

    private static string Pretty(string code) => code.Length == 6 ? code[..3] + "-" + code[3..] : code;

    private static string? LocalAddress()
    {
        var adapters = LanAdapters().ToList();
        var best = adapters.FirstOrDefault(item => item.Routed && !item.Virtual);
        if (best.Address is null)
            best = adapters.FirstOrDefault(item => !item.Virtual);
        if (best.Address is null)
            best = adapters.FirstOrDefault();
        return best.Address?.ToString();
    }

    internal static bool TryReadBeacon(string text, string code, out int port)
    {
        port = 0;
        var parts = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3
            && parts[0] == "EH1"
            && string.Equals(parts[1], code, StringComparison.OrdinalIgnoreCase)
            && int.TryParse(parts[2], out port)
            && port is > 0 and < 65536;
    }

    internal static IPAddress? SubnetBroadcast(IPAddress address, IPAddress? mask)
    {
        if (mask is null)
            return null;

        var ip = address.GetAddressBytes();
        var bits = mask.GetAddressBytes();
        if (ip.Length != 4 || bits.Length != 4)
            return null;

        var hostBits = false;
        var broadcast = new byte[4];
        for (var index = 0; index < 4; index++)
        {
            if (bits[index] != 255)
                hostBits = true;
            broadcast[index] = (byte)(ip[index] | ~bits[index]);
        }

        return hostBits ? new IPAddress(broadcast) : null;
    }

    private static bool IsQuery(string text, string code)
    {
        var parts = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2
            && parts[0] == "EH1?"
            && string.Equals(parts[1], code, StringComparison.OrdinalIgnoreCase);
    }

    private static void SendBeacon(LanSocket socket, byte[] payload)
    {
        TrySend(socket.Client, payload, IPAddress.Broadcast);
        if (socket.Broadcast is not null)
            TrySend(socket.Client, payload, socket.Broadcast);
    }

    private static void TrySend(UdpClient client, byte[] payload, IPAddress destination)
    {
        try
        {
            client.Send(payload, payload.Length, new IPEndPoint(destination, DiscoveryPort));
        }
        catch (SocketException)
        {
            // This adapter cannot broadcast. The others still can.
        }
    }

    private static List<LanSocket> OpenSockets()
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var sockets = BindAll();
            if (sockets.Count > 0)
                return sockets;

            Thread.Sleep(200);
        }

        return [];
    }

    private static List<LanSocket> BindAll()
    {
        var sockets = new List<LanSocket>();
        foreach (var adapter in LanAdapters())
        {
            try
            {
                var client = new UdpClient(new IPEndPoint(adapter.Address, DiscoveryPort));
                client.EnableBroadcast = true;
                sockets.Add(new LanSocket(client, adapter.Broadcast));
            }
            catch (SocketException)
            {
                // Another adapter can still carry the code.
            }
        }

        if (sockets.Count > 0)
            return sockets;

        try
        {
            var client = new UdpClient(DiscoveryPort);
            client.EnableBroadcast = true;
            sockets.Add(new LanSocket(client, null));
        }
        catch (SocketException)
        {
            // The discovery port is busy.
        }

        return sockets;
    }

    private static IEnumerable<LanAdapter> LanAdapters()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            var routed = adapter.GetIPProperties().GatewayAddresses.Any(item =>
                item.Address.AddressFamily == AddressFamily.InterNetwork && !item.Address.Equals(IPAddress.Any));
            var virtualAdapter = IsVirtual(adapter);
            foreach (var address in adapter.GetIPProperties().UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address.Address) || IsAutomatic(address.Address))
                    continue;

                yield return new LanAdapter(address.Address, SubnetBroadcast(address.Address, address.IPv4Mask), routed, virtualAdapter);
            }
        }
    }

    private static bool IsAutomatic(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254;
    }

    private static bool IsVirtual(NetworkInterface adapter)
    {
        if (adapter.NetworkInterfaceType is NetworkInterfaceType.Tunnel)
            return true;

        var text = adapter.Name + " " + adapter.Description;
        return text.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
            || text.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WSL", StringComparison.OrdinalIgnoreCase)
            || text.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase)
            || text.Contains("VMware", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Teredo", StringComparison.OrdinalIgnoreCase)
            || text.Contains("isatap", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class LanSocket(UdpClient client, IPAddress? broadcast) : IDisposable
    {
        public UdpClient Client { get; } = client;

        public IPAddress? Broadcast { get; } = broadcast;

        public void Dispose() => this.Client.Dispose();
    }

    private readonly record struct LanAdapter(IPAddress Address, IPAddress? Broadcast, bool Routed, bool Virtual);

    private sealed class Peer(Stream stream, string origin)
    {
        private readonly object gate = new();

        public string Origin { get; } = origin;

        public void Send(string line)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            lock (this.gate)
            {
                try
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }
                catch (Exception)
                {
                    // The other planner is gone.
                }
            }
        }

        public void Close()
        {
            try
            {
                stream.Close();
            }
            catch (Exception)
            {
                // Already closed.
            }
        }
    }

    // Planners on different networks meet through the Community Desk site. Only a six-letter code and the shared event pass through it.
    internal static string RelayBase { get; set; } = "https://community-desk.mikh-aliapoh.workers.dev/eh/r/";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly ConcurrentQueue<string> outbox = new();
    private volatile bool relayOn;
    private int relayOthers;

    private async Task FindAny(string code, CancellationToken token)
    {
        this.Status = "Looking for " + Pretty(code) + ".";
        long? seq = null;
        try
        {
            using var reply = await Http.GetAsync(RelayBase + code + "?me=" + this.origin + "&after=-1", token).ConfigureAwait(false);
            if (reply.IsSuccessStatusCode)
            {
                var poll = JsonSerializer.Deserialize<RelayPoll>(await reply.Content.ReadAsStringAsync(token).ConfigureAwait(false));
                if (poll is { Open: true })
                    seq = poll.Seq;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // No internet. Try the home network instead.
        }

        if (token.IsCancellationRequested)
            return;
        if (seq is not null)
            await this.RelayLoop(code, false, token, seq.Value).ConfigureAwait(false);
        else
            await this.SeekLoop(code, null, 0, token).ConfigureAwait(false);
    }

    private async Task RelayLoop(string code, bool host, CancellationToken token, long after = 0)
    {
        var url = RelayBase + code;
        const string offline = "Sync lost its internet connection. Trying again.";
        try
        {
            while (host)
            {
                try
                {
                    using var open = await Http.PostAsync(url + "/open?me=" + this.origin, null, token).ConfigureAwait(false);
                    if (open.IsSuccessStatusCode)
                    {
                        after = JsonSerializer.Deserialize<RelayPoll>(await open.Content.ReadAsStringAsync(token).ConfigureAwait(false))?.Seq ?? 0;
                        break;
                    }

                    if ((int)open.StatusCode == 409)
                        return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception)
                {
                    // No internet yet. The home network still works.
                }

                await Task.Delay(15000, token).ConfigureAwait(false);
            }

            this.relayOn = true;
            if (!host)
            {
                this.Status = "Connected. Waiting for the event.";
                this.Others = 1;
            }

            var beat = 0;
            while (!token.IsCancellationRequested)
            {
                var quick = false;
                try
                {
                    while (this.outbox.TryDequeue(out var line))
                    {
                        using var body = new StringContent(line, Encoding.UTF8, "application/json");
                        using var sent = await Http.PostAsync(url + "?me=" + this.origin, body, token).ConfigureAwait(false);
                        if (!sent.IsSuccessStatusCode)
                            this.pending = true;
                    }

                    using var reply = await Http.GetAsync(url + "?me=" + this.origin + "&after=" + after + (beat++ % 4 == 0 ? "&hb=1" : ""), token).ConfigureAwait(false);
                    reply.EnsureSuccessStatusCode();
                    var poll = JsonSerializer.Deserialize<RelayPoll>(await reply.Content.ReadAsStringAsync(token).ConfigureAwait(false));
                    if (poll is null)
                        continue;
                    if (this.Error == offline)
                        this.Error = null;
                    if (!poll.Open)
                    {
                        if (host)
                        {
                            using var again = await Http.PostAsync(url + "/open?me=" + this.origin, null, token).ConfigureAwait(false);
                            continue;
                        }

                        this.Status = "The host stopped sharing.";
                        this.Others = 0;
                        return;
                    }

                    foreach (var line in poll.Lines)
                        this.inbox.Enqueue("\u0001" + line);
                    quick = poll.Lines.Count > 0;
                    after = poll.Seq;
                    var before = this.relayOthers;
                    this.relayOthers = poll.Others;
                    if (host)
                    {
                        lock (this.gate)
                            this.Others = this.peers.Count + poll.Others;
                        if (poll.Others > before)
                        {
                            this.pending = true;
                            this.nextSendUtc = DateTime.UtcNow;
                        }

                        this.RefreshHostStatus();
                    }
                    else
                    {
                        this.Others = Math.Max(1, poll.Others);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception)
                {
                    this.Error = offline;
                    this.pending = true;
                    await Task.Delay(3000, token).ConfigureAwait(false);
                    continue;
                }

                await Task.Delay(quick ? 300 : 1500, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        finally
        {
            this.relayOn = false;
            this.relayOthers = 0;
        }
    }

    private sealed class RelayPoll
    {
        [System.Text.Json.Serialization.JsonPropertyName("open")]
        public bool Open { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("seq")]
        public long Seq { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("others")]
        public int Others { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("lines")]
        public List<string> Lines { get; set; } = [];
    }

    private sealed class SyncMessage
    {
        public string Kind { get; set; } = "";

        public string Code { get; set; } = "";

        public string Origin { get; set; } = "";

        public long Revision { get; set; }

        public string? EventJson { get; set; }

        public string? StateJson { get; set; }
    }
}

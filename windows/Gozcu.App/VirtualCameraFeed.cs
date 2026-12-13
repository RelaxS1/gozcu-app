using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Gozcu.Core;

namespace Gozcu.App;

sealed class VirtualCameraFeed(string token) : IDisposable
{
    const int Port = 48173;
    readonly CancellationTokenSource lifetime = new();
    readonly TcpListener listener = new(IPAddress.Loopback, Port);
    readonly SemaphoreSlim connections = new(12);
    readonly object gate = new();
    string? video;
    string revision = Guid.NewGuid().ToString("N");
    long lastPoll;
    bool started;

    public string Url => $"http://127.0.0.1:{Port}/{token}/";
    public bool Connected => Environment.TickCount64 - Interlocked.Read(ref lastPoll) < 4000 && Interlocked.Read(ref lastPoll) > 0;

    public void Start()
    {
        if (started) return;
        listener.Start();
        started = true;
        _ = ListenAsync(lifetime.Token);
    }

    public void Select(string? file)
    {
        lock (gate) { video = file; revision = Guid.NewGuid().ToString("N"); }
    }

    async Task ListenAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                if (!connections.Wait(0)) { client.Dispose(); continue; }
                _ = ServeAsync(client, ct);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            if (!ct.IsCancellationRequested) Log.Write("Sanal Kamera bağlantısı: " + error.Message);
        }
    }

    async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            using (client)
            using (var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                var socket = client.GetStream();
                var request = new byte[8192];
                int used = 0;
                string raw;
                do
                {
                    int count = await socket.ReadAsync(request.AsMemory(used), requestTimeout.Token).ConfigureAwait(false);
                    if (count == 0) return;
                    used += count;
                    raw = Encoding.ASCII.GetString(request, 0, used);
                }
                while (!raw.Contains("\r\n\r\n") && used < request.Length);

                var lines = raw.Split("\r\n");
                var parts = lines[0].Split(' ');
                if (parts.Length < 2 || parts[0] is not ("GET" or "HEAD")) return;
                bool head = parts[0] == "HEAD";
                string root = $"/{token}/";
                string? file;
                string version;
                lock (gate) { file = video; version = revision; }

                if (parts[1] == root)
                    await SendText(socket, ToolboxCatalog.Shared.VirtualCamera.Player, "text/html; charset=utf-8", head, ct).ConfigureAwait(false);
                else if (parts[1] == root + "state")
                {
                    Interlocked.Exchange(ref lastPoll, Environment.TickCount64);
                    await SendText(socket, file is null ? "" : version, "text/plain", head, ct).ConfigureAwait(false);
                }
                else if (file is not null && parts[1] == root + "video?v=" + version)
                    await SendVideo(socket, file, lines.FirstOrDefault(l => l.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)), head, ct).ConfigureAwait(false);
                else
                    await Headers(socket, "404 Not Found", "text/plain", 0, "", ct).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or SocketException or UnauthorizedAccessException) { }
        finally { connections.Release(); }
    }

    static async Task SendText(NetworkStream socket, string message, string type, bool head, CancellationToken ct)
    {
        var data = Encoding.UTF8.GetBytes(message);
        await Headers(socket, "200 OK", type, data.Length, "", ct).ConfigureAwait(false);
        if (!head) await socket.WriteAsync(data, ct).ConfigureAwait(false);
    }

    static ValueTask Headers(NetworkStream socket, string status, string type, long count, string extra, CancellationToken ct) =>
        socket.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {count}\r\nCache-Control: no-store\r\nConnection: close\r\n{extra}\r\n"), ct);

    static async Task SendVideo(NetworkStream socket, string path, string? range, bool head, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
        long length = file.Length, start = 0, stop = length - 1;
        if (range?["Range: bytes=".Length..].Split('-') is { Length: 2 } part)
        {
            if (long.TryParse(part[0], NumberStyles.None, CultureInfo.InvariantCulture, out long offset))
            {
                start = offset;
                if (long.TryParse(part[1], NumberStyles.None, CultureInfo.InvariantCulture, out long end)) stop = Math.Min(end, stop);
            }
            else if (long.TryParse(part[1], NumberStyles.None, CultureInfo.InvariantCulture, out long suffix) && suffix > 0)
                start = length - Math.Min(suffix, length);
        }
        if (start > stop)
        {
            await Headers(socket, "416 Range Not Satisfiable", "video/mp4", 0, $"Content-Range: bytes */{length}\r\n", ct).ConfigureAwait(false);
            return;
        }

        long remaining = stop - start + 1;
        string extra = "Accept-Ranges: bytes\r\n" + (range is null ? "" : $"Content-Range: bytes {start}-{stop}/{length}\r\n");
        await Headers(socket, range is null ? "200 OK" : "206 Partial Content", "video/mp4", remaining, extra, ct).ConfigureAwait(false);
        if (head) return;
        file.Position = start;
        var buffer = new byte[65536];
        while (remaining > 0)
        {
            int count = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)), ct).ConfigureAwait(false);
            if (count == 0) return;
            await socket.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            remaining -= count;
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        listener.Stop();
        lifetime.Dispose();
    }
}

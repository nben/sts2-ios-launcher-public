using System.Net;
using System.Net.Sockets;

namespace STS2Mobile.Platform;

/// <summary>
/// The default proxy while the game runs. Every <see cref="HttpClient"/> and ClientWebSocket left at its default settings asks
/// it where to connect; the app's own clients use no proxy, so in practice that is a mod's. An address
/// <see cref="GameNetworkPolicy"/> allows goes direct. Any other goes to a loopback port this proxy listens on and answers 403
/// Forbidden, so the request fails on the phone at once, before the address is even looked up. Code that turns proxies
/// off, sets its own, or opens its own sockets does not ask it.
/// </summary>
public sealed class GameNetworkProxy : IWebProxy, IDisposable
{
    private readonly Socket _refuser = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    private readonly Uri _refusing;
    private readonly Action<Uri> _refused;

    /// <param name="refused">Told each refused address. What it throws is ignored.</param>
    public GameNetworkProxy(Action<Uri> refused)
    {
        _refused = refused;
        _refuser.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        _refuser.Listen();
        _refusing = new Uri($"http://127.0.0.1:{((IPEndPoint)_refuser.LocalEndPoint!).Port}/");
        _ = RefuseConnectionsAsync();
    }

    public ICredentials? Credentials { get; set; }

    public bool IsBypassed(Uri host) => GameNetworkPolicy.IsAllowed(host);

    public Uri? GetProxy(Uri destination)
    {
        if (GameNetworkPolicy.IsAllowed(destination)) return null;
        // SocketsHttpHandler treats an exception from GetProxy as "no proxy" and connects directly, so none may leave here.
        try { _refused(destination); }
        catch (Exception) { }
        return _refusing;
    }

    public void Dispose() => _refuser.Dispose();

    private static readonly byte[] Forbidden = "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();

    // Darwin drops a connection attempt to a port that is bound but not listening, so the caller would wait for its timeout, and
    // a connection reset as soon as it is accepted reaches the caller as a bare SocketException. A 403 fails the request the
    // usual way: an HttpRequestException for a tunnel (HTTPS, WSS), a 403 response for plain HTTP.
    private async Task RefuseConnectionsAsync()
    {
        while (true)
        {
            Socket connection;
            try { connection = await _refuser.AcceptAsync().ConfigureAwait(false); }
            catch (SocketException error) when (error.SocketErrorCode is SocketError.ConnectionAborted or SocketError.ConnectionReset) { continue; }
            catch (Exception error) when (error is ObjectDisposedException or SocketException) { return; }
            _ = RefuseAsync(connection);
        }
    }

    // Answered once the request starts arriving, then drained until the caller closes: closing with its request unread would
    // reset the connection, which the caller would see instead of the answer.
    private static async Task RefuseAsync(Socket connection)
    {
        using var closing = connection;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[1024];
        try
        {
            if (await connection.ReceiveAsync(buffer, SocketFlags.None, timeout.Token).ConfigureAwait(false) == 0) return;
            await connection.SendAsync(Forbidden, SocketFlags.None, timeout.Token).ConfigureAwait(false);
            connection.Shutdown(SocketShutdown.Send);
            while (await connection.ReceiveAsync(buffer, SocketFlags.None, timeout.Token).ConfigureAwait(false) > 0) { }
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException) { }
    }
}

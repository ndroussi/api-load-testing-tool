using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Accellware.ApiLoadTest.Engine;

public static class HttpClientFactory
{
    private static readonly Lazy<HttpClient> _client = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = int.MaxValue,
            EnableMultipleHttp2Connections = true,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All
        };

        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            long dnsStart = System.Diagnostics.Stopwatch.GetTimestamp();
            var entry = await Dns.GetHostEntryAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
            long dnsEnd = System.Diagnostics.Stopwatch.GetTimestamp();

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };

            long connectStart = System.Diagnostics.Stopwatch.GetTimestamp();
            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
            long connectEnd = System.Diagnostics.Stopwatch.GetTimestamp();

            var milestones = PhaseTimingHttpHandler.CurrentMilestones;
            if (milestones is not null)
            {
                milestones.DnsMs = System.Diagnostics.Stopwatch.GetElapsedTime(dnsStart, dnsEnd).TotalMilliseconds;
                milestones.ConnectMs = System.Diagnostics.Stopwatch.GetElapsedTime(connectStart, connectEnd).TotalMilliseconds;
            }

            var stream = new NetworkStream(socket, ownsSocket: true);

            if (context.InitialRequestMessage.RequestUri?.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) == true)
            {
                long tlsStart = System.Diagnostics.Stopwatch.GetTimestamp();
                var sslStream = new SslStream(stream, false, (sender, cert, chain, errors) => true);
                await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = context.DnsEndPoint.Host
                }, cancellationToken).ConfigureAwait(false);
                long tlsEnd = System.Diagnostics.Stopwatch.GetTimestamp();

                if (milestones is not null)
                {
                    milestones.TlsMs = System.Diagnostics.Stopwatch.GetElapsedTime(tlsStart, tlsEnd).TotalMilliseconds;
                }
                return sslStream;
            }

            return stream;
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.ExpectContinue = false;
        return client;
    });

    public static HttpClient GetClient() => _client.Value;
}

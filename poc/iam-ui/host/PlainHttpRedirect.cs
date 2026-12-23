using System.Buffers;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace NEvo.IamPoc.Host;

/// <summary>
/// "localhost:7443" typed into a browser is a plain HTTP request to the TLS port, which Kestrel drops. This answers it with a redirect
/// to the same address, when that is one of ours.
/// PoC only: a real installation has a proxy with ports 80 and 443.
/// </summary>
internal static class PlainHttpRedirect
{
    private const byte TlsHandshake = 0x16;
    private const int MaxHeaders = 16 * 1024;

    // Kestrel adds TLS after these defaults, so this sees the bytes of the client first.
    public static void RedirectPlainHttp(this ListenOptions endpoint, string[] hosts) => endpoint.Use(next => async connection =>
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(connection.ConnectionClosed);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var input = connection.Transport.Input;
        try
        {
            while (true)
            {
                var read = await input.ReadAsync(timeout.Token);
                var bytes = read.Buffer;
                if (!bytes.IsEmpty && bytes.FirstSpan[0] == TlsHandshake)
                {
                    input.AdvanceTo(bytes.Start);
                    break;
                }

                var request = Encoding.ASCII.GetString(bytes);
                if (request.Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    input.AdvanceTo(bytes.End);
                    var lines = request.Split("\r\n");
                    var target = lines[0].Split(' ') is [_, ['/', ..] path, ..] ? path : "/";
                    var asked = lines.FirstOrDefault(line => line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))?["Host:".Length..].Trim();
                    // Only a host of the configuration: the request decides which one.
                    var host = hosts.FirstOrDefault(name => asked == $"{name}:{Port(connection)}") ?? hosts[0];
                    var response = $"HTTP/1.1 307 Temporary Redirect\r\nLocation: https://{host}:{Port(connection)}{target}\r\n"
                        + "Content-Length: 0\r\nConnection: close\r\n\r\n";
                    await connection.Transport.Output.WriteAsync(Encoding.ASCII.GetBytes(response), timeout.Token);
                    return;
                }

                input.AdvanceTo(bytes.Start, bytes.End);
                if (read.IsCompleted || bytes.Length > MaxHeaders)
                    return;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await next(connection);
    });

    private static int Port(ConnectionContext connection) => ((IPEndPoint)connection.LocalEndPoint!).Port;
}

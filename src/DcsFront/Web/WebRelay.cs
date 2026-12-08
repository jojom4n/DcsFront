using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DcsFront;

static partial class Web
{
    internal static readonly string Code = Random.Shared.Next(100000, 1000000).ToString();
    internal static readonly Dictionary<string, DateTime> Online = [];
    internal static string[] Ips = [];

    /// Inviting players: forward from the network to the local server (HttpListener on the network would need admin rights)
    static void Invite()
    {
        if (Lan > 0) return;
        var l = new TcpListener(Program.Dev != null ? IPAddress.Loopback : IPAddress.Any, Port + 2);   // dev test: no firewall prompt
        try { l.Start(); } catch (SocketException) { throw new ArgumentException($"Port {Port + 2} is in use – cannot invite players"); }
        Lan = Port + 2;
        Ips = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()       // without Hyper-V/WSL switches and addresses without DHCP (169.254)
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && !n.Name.StartsWith("vEthernet"))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => u.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254.")).Select(a => a.ToString()).ToArray();
        new Thread(() => { while (true) { var c = l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(_ => Relay(c)); } }) { IsBackground = true }.Start();
    }

    /// One request per connection: host header on localhost, the "player" tag (one sent by the client is discarded), response back
    static void Relay(TcpClient c)
    {
        try
        {
            using (c) using (var up = new TcpClient("127.0.0.1", Port))
            {
                NetworkStream a = c.GetStream(), b = up.GetStream();
                if (ReadHead(a) is not { } rq) return;
                b.Write(Rewrite(rq.Head, $"Host: localhost:{Port}", "X-Dcsfront-Remote: 1", "Connection: close")); b.Write(rq.Body);
                _ = a.CopyToAsync(b);                                   // rest of the body
                if (ReadHead(b) is not { } rs) return;
                a.Write(Rewrite(rs.Head, "Connection: close")); a.Write(rs.Body);
                b.CopyTo(a);
            }
        }
        catch { }
    }
    static (string Head, byte[] Body)? ReadHead(NetworkStream s)
    {
        var buf = new byte[32768]; int n = 0;
        while (n < buf.Length && s.Read(buf, n, buf.Length - n) is var r && r > 0)
        {
            n += r;
            int i = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
            if (i >= 0) return (Encoding.Latin1.GetString(buf, 0, i), buf[(i + 4)..n]);
        }
        return null;
    }
    static byte[] Rewrite(string head, params string[] set) => Encoding.Latin1.GetBytes(string.Join("\r\n",
        head.Split("\r\n").Where((l, i) => i == 0 || !Regex.IsMatch(l, @"^(host|connection|keep-alive|x-dcsfront-[\w-]*)\s*:", RegexOptions.IgnoreCase)).Concat(set)) + "\r\n\r\n");
}

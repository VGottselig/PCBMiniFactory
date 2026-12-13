using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>Ein im Netz gefundener OctoPrint-Dienst.</summary>
    /// <param name="Name">Anzeigename, z. B. „OctoPrint instance on octopi“.</param>
    /// <param name="Host">Rechnername aus dem SRV-Eintrag, z. B. „octopi.local“.</param>
    /// <param name="Address">IPv4-Adresse, falls mitgeschickt; sonst die Adresse des Absenders.</param>
    /// <param name="Txt">TXT-Felder, z. B. path, version, model.</param>
    public sealed record OctoPrintService(string Name, string Host, IPAddress Address, int Port, IReadOnlyDictionary<string, string> Txt)
    {
        /// <summary>sm2uploader kündigt sich mit model=sm2uploader an; er braucht keinen API-Schlüssel.</summary>
        public bool IsSm2uploader => Txt.TryGetValue("model", out var model) && model.Contains("sm2uploader", StringComparison.OrdinalIgnoreCase);

        /// <summary>Adresse für das Maschinenprofil, mit IP statt .local-Name, weil Windows .local nicht immer auflöst.</summary>
        public string Url
        {
            get
            {
                string host = Address?.ToString() ?? Host.TrimEnd('.');
                string path = Txt.TryGetValue("path", out var p) && p.Length > 0 && p != "/" ? "/" + p.Trim('/') : "";
                return "http://" + host + (Port == 80 ? "" : ":" + Port) + path;
            }
        }
    }

    /// <summary>
    /// Sucht OctoPrint per Zeroconf/mDNS (Dienst _octoprint._tcp.local), wie es das Discovery-Plugin von OctoPrint
    /// ankündigt. Ohne fremde Bibliothek: eine DNS-Anfrage an 224.0.0.251:5353 von einem freien Port, die Antworten
    /// kommen dann direkt zurück (RFC 6762, Abschnitt 6.7).
    /// </summary>
    public static class OctoPrintDiscovery
    {
        public const string ServiceType = "_octoprint._tcp.local";
        private static readonly IPEndPoint MulticastEndPoint = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);

        /// <summary>Fragt auf allen IPv4-Schnittstellen und sammelt Antworten bis zum Ablauf der Wartezeit.</summary>
        public static async Task<IReadOnlyList<OctoPrintService>> FindAsync(TimeSpan wait, CancellationToken cancel = default) =>
            Collect(await QueryAsync(ServiceType, wait, cancel));

        /// <summary>Schickt die PTR-Anfrage für einen Diensttyp und liefert alle Antwortpakete mit Absender.</summary>
        public static async Task<IReadOnlyList<(byte[] Data, IPAddress From)>> QueryAsync(string serviceType, TimeSpan wait, CancellationToken cancel = default)
        {
            byte[] query = BuildQuery(serviceType);
            var packets = new List<(byte[] Data, IPAddress From)>();
            var sockets = new List<UdpClient>();
            var senders = new List<UdpClient>();
            var locals = LocalAddresses().ToList();
            try
            {
                foreach (var local in locals)
                {
                    try
                    {
                        var udp = new UdpClient(new IPEndPoint(local, 0));
                        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
                        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                        sockets.Add(udp);
                        senders.Add(udp);
                    }
                    catch (SocketException) { }
                }
                // Manche Responder (z. B. Go-Bibliotheken) antworten nur an die Gruppe auf Port 5353, nicht an den
                // fragenden Port. Deshalb dort mithören; Windows und andere Programme teilen sich den Port.
                try
                {
                    var group = new UdpClient(AddressFamily.InterNetwork);
                    group.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    group.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
                    foreach (var local in locals)
                    {
                        try { group.JoinMulticastGroup(MulticastEndPoint.Address, local); } catch (SocketException) { }
                    }
                    sockets.Add(group);
                }
                catch (SocketException) { }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(wait);
                var receivers = sockets.Select(async udp =>
                {
                    if (senders.Contains(udp))
                    {
                        // Zweimal fragen: Ein einzelnes Multicast-Paket geht im WLAN gern verloren.
                        try { await udp.SendAsync(query, query.Length, MulticastEndPoint); } catch (SocketException) { }
                        _ = Task.Delay(400, timeout.Token).ContinueWith(t =>
                        {
                            if (t.IsCanceled) return;
                            try { udp.Send(query, query.Length, MulticastEndPoint); }
                            catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException) { }
                        }, TaskScheduler.Default);
                    }
                    while (!timeout.IsCancellationRequested)
                    {
                        try
                        {
                            var result = await udp.ReceiveAsync(timeout.Token);
                            lock (packets) packets.Add((result.Buffer, result.RemoteEndPoint.Address));
                        }
                        catch (OperationCanceledException) { break; }
                        catch (SocketException) { }
                        catch (ObjectDisposedException) { break; }
                    }
                }).ToList();
                await Task.WhenAll(receivers);
            }
            finally
            {
                foreach (var udp in sockets) udp.Dispose();
            }
            cancel.ThrowIfCancellationRequested();
            return packets;
        }

        private static IEnumerable<IPAddress> LocalAddresses() =>
            NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.SupportsMulticast && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Distinct();

        /// <summary>Eine DNS-Anfrage nach PTR-Einträgen für den Diensttyp.</summary>
        public static byte[] BuildQuery(string serviceType)
        {
            var bytes = new List<byte> { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 }; // ID 0, Flags 0, eine Frage
            foreach (var label in serviceType.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                var text = Encoding.UTF8.GetBytes(label);
                bytes.Add((byte)text.Length);
                bytes.AddRange(text);
            }
            bytes.Add(0);
            bytes.AddRange(new byte[] { 0, 12, 0x80, 1 }); // Typ PTR, Klasse IN mit QU-Bit: Antwort bitte direkt an den Absender
            return bytes.ToArray();
        }

        /// <summary>Wertet die gesammelten Antworten aus; Einträge können über mehrere Pakete verteilt sein.</summary>
        public static IReadOnlyList<OctoPrintService> Collect(IEnumerable<(byte[] Data, IPAddress From)> packets)
        {
            var instances = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);
            var srv = new Dictionary<string, (string Target, int Port)>(StringComparer.OrdinalIgnoreCase);
            var txt = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var a = new Dictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);

            foreach (var (data, from) in packets)
            {
                List<DnsRecord> records;
                try { records = Parse(data); }
                catch (Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException || ex is FormatException) { continue; }
                foreach (var r in records)
                {
                    switch (r.Type)
                    {
                        case 12 when string.Equals(r.Name, ServiceType, StringComparison.OrdinalIgnoreCase):
                            instances.TryAdd(r.Text, from);
                            break;
                        case 33:
                            srv[r.Name] = (r.Text, r.Port);
                            break;
                        case 16:
                            txt[r.Name] = r.Pairs;
                            break;
                        case 1:
                            a[r.Name] = r.Address;
                            break;
                    }
                }
            }

            var found = new List<OctoPrintService>();
            foreach (var (instance, from) in instances)
            {
                if (!srv.TryGetValue(instance, out var target)) continue;
                a.TryGetValue(target.Target, out var address);
                string label = instance.EndsWith("." + ServiceType, StringComparison.OrdinalIgnoreCase)
                    ? instance.Substring(0, instance.Length - ServiceType.Length - 1) : instance;
                found.Add(new OctoPrintService(label, target.Target, address ?? from, target.Port,
                    txt.TryGetValue(instance, out var pairs) ? pairs : new Dictionary<string, string>()));
            }
            return found.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Ein Eintrag aus einer DNS-Antwort, nur die Felder, die die Suche braucht.</summary>
        public sealed record DnsRecord(string Name, int Type, string Text, int Port, IPAddress Address, Dictionary<string, string> Pairs);

        /// <summary>Liest Antwort-, Autoritäts- und Zusatzeinträge eines DNS-Pakets, mit Namenskompression.</summary>
        public static List<DnsRecord> Parse(byte[] data)
        {
            int questions = (data[4] << 8) | data[5];
            int answers = ((data[6] << 8) | data[7]) + ((data[8] << 8) | data[9]) + ((data[10] << 8) | data[11]);
            int pos = 12;
            for (int i = 0; i < questions; i++)
            {
                ReadName(data, ref pos);
                pos += 4;
            }
            var records = new List<DnsRecord>();
            for (int i = 0; i < answers; i++)
            {
                string name = ReadName(data, ref pos);
                int type = (data[pos] << 8) | data[pos + 1];
                int length = (data[pos + 8] << 8) | data[pos + 9];
                pos += 10;
                int start = pos;
                if (start + length > data.Length) throw new ArgumentException("Eintrag länger als das Paket.");
                switch (type)
                {
                    case 12:
                    {
                        int p = start;
                        records.Add(new DnsRecord(name, type, ReadName(data, ref p), 0, null, null));
                        break;
                    }
                    case 33:
                    {
                        int port = (data[start + 4] << 8) | data[start + 5];
                        int p = start + 6;
                        records.Add(new DnsRecord(name, type, ReadName(data, ref p), port, null, null));
                        break;
                    }
                    case 16:
                    {
                        var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        int p = start;
                        while (p < start + length)
                        {
                            int n = data[p++];
                            string entry = Encoding.UTF8.GetString(data, p, Math.Min(n, start + length - p));
                            p += n;
                            if (entry.Length == 0) continue;
                            int eq = entry.IndexOf('=');
                            pairs[eq < 0 ? entry : entry.Substring(0, eq)] = eq < 0 ? "" : entry.Substring(eq + 1);
                        }
                        records.Add(new DnsRecord(name, type, null, 0, null, pairs));
                        break;
                    }
                    case 1 when length == 4:
                        records.Add(new DnsRecord(name, type, null, 0, new IPAddress(new ReadOnlySpan<byte>(data, start, 4)), null));
                        break;
                }
                pos = start + length;
            }
            return records;
        }

        private static string ReadName(byte[] data, ref int pos)
        {
            var labels = new List<string>();
            int p = pos;
            bool jumped = false;
            for (int guard = 0; guard < 128; guard++)
            {
                int len = data[p];
                if (len == 0)
                {
                    p++;
                    break;
                }
                if ((len & 0xC0) == 0xC0)
                {
                    int target = ((len & 0x3F) << 8) | data[p + 1];
                    if (!jumped) pos = p + 2;
                    jumped = true;
                    p = target;
                    continue;
                }
                labels.Add(Encoding.UTF8.GetString(data, p + 1, len));
                p += len + 1;
            }
            if (!jumped) pos = p;
            return string.Join(".", labels);
        }
    }
}

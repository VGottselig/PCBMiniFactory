using PCBMiniFactory.Machine;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Checks the Zeroconf search with recreated mDNS answers, without a network.</summary>
    public class OctoPrintDiscoveryTests
    {
        /// <summary>Builds a DNS answer; names are written out in full except where a pointer is wanted.</summary>
        private sealed class Packet
        {
            private readonly List<byte> _bytes = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            private int _count;

            public int Offset => _bytes.Count;

            public void Name(string name)
            {
                foreach (var label in name.Split('.'))
                {
                    var b = Encoding.UTF8.GetBytes(label);
                    _bytes.Add((byte)b.Length);
                    _bytes.AddRange(b);
                }
                _bytes.Add(0);
            }

            public void Pointer(int offset)
            {
                _bytes.Add((byte)(0xC0 | (offset >> 8)));
                _bytes.Add((byte)offset);
            }

            private void Header(int type, int length)
            {
                _bytes.AddRange(new byte[] { 0, (byte)type, 0x80, 1, 0, 0, 0x11, 0x94, (byte)(length >> 8), (byte)length });
                _count++;
            }

            public void Ptr(string name, string target)
            {
                Name(name);
                var inner = new Packet();
                inner.Name(target);
                var data = inner._bytes.Skip(12).ToArray();
                Header(12, data.Length);
                _bytes.AddRange(data);
            }

            public void Srv(string name, string target, int port)
            {
                Name(name);
                var inner = new Packet();
                inner.Name(target);
                var data = new byte[] { 0, 0, 0, 0, (byte)(port >> 8), (byte)port }.Concat(inner._bytes.Skip(12)).ToArray();
                Header(33, data.Length);
                _bytes.AddRange(data);
            }

            public void Txt(string name, params string[] entries)
            {
                Name(name);
                var data = entries.SelectMany(e => new[] { (byte)Encoding.UTF8.GetByteCount(e) }.Concat(Encoding.UTF8.GetBytes(e))).ToArray();
                Header(16, data.Length);
                _bytes.AddRange(data);
            }

            public void A(string name, string ip)
            {
                Name(name);
                Header(1, 4);
                _bytes.AddRange(IPAddress.Parse(ip).GetAddressBytes());
            }

            public void APointer(int nameOffset, string ip)
            {
                Pointer(nameOffset);
                Header(1, 4);
                _bytes.AddRange(IPAddress.Parse(ip).GetAddressBytes());
            }

            public byte[] ToArray()
            {
                var b = _bytes.ToArray();
                b[6] = (byte)(_count >> 8);
                b[7] = (byte)_count;
                return b;
            }
        }

        private const string Sm2 = "sm2uploader (Snapmaker A350)._octoprint._tcp.local";

        [Fact]
        public void Query_AsksForOctoPrintPtr()
        {
            byte[] q = OctoPrintDiscovery.BuildQuery(OctoPrintDiscovery.ServiceType);
            Assert.Equal(1, q[5]);
            Assert.Equal(new byte[] { 0, 12, 0x80, 1 }, q.Skip(q.Length - 4).ToArray());
            Assert.Contains("_octoprint", Encoding.ASCII.GetString(q));
        }

        [Fact]
        public void Sm2uploader_IsFound_WithIpPortAndNoKeyHint()
        {
            var p = new Packet();
            p.Ptr("_octoprint._tcp.local", Sm2);
            p.Srv(Sm2, "server.local", 8844);
            p.Txt(Sm2, "path=/", "model=sm2uploader", "version=1f6bb65");
            p.A("server.local", "192.168.1.60");

            var found = Assert.Single(OctoPrintDiscovery.Collect(new[] { (p.ToArray(), IPAddress.Parse("192.168.1.60")) }));

            Assert.Equal("sm2uploader (Snapmaker A350)", found.Name);
            Assert.True(found.IsSm2uploader);
            Assert.Equal("http://192.168.1.60:8844", found.Url);
        }

        [Fact]
        public void OctoPrint_OnPort80_WithSubPath_AndCompressedNames()
        {
            const string instance = "OctoPrint instance on octopi._octoprint._tcp.local";
            var p = new Packet();
            p.Ptr("_octoprint._tcp.local", instance);
            p.Srv(instance, "octopi.local", 80);
            p.Txt(instance, "path=/octoprint/", "version=1.10.2");
            int hostOffset = p.Offset;
            p.A("octopi.local", "192.168.1.50");
            p.APointer(hostOffset, "192.168.1.50");

            var found = Assert.Single(OctoPrintDiscovery.Collect(new[] { (p.ToArray(), IPAddress.Parse("192.168.1.50")) }));

            Assert.False(found.IsSm2uploader);
            Assert.Equal("http://192.168.1.50/octoprint", found.Url);
        }

        [Fact]
        public void RecordsSpreadOverPackets_AndOtherServices_AreHandled()
        {
            var first = new Packet();
            first.Ptr("_octoprint._tcp.local", Sm2);
            first.Ptr("_http._tcp.local", "Something else._http._tcp.local");
            var second = new Packet();
            second.Srv(Sm2, "server.local", 8844);
            second.Txt(Sm2, "model=sm2uploader");

            var from = IPAddress.Parse("192.168.1.60");
            var found = Assert.Single(OctoPrintDiscovery.Collect(new[] { (first.ToArray(), from), (second.ToArray(), from) }));

            // Without an A record the sender address applies.
            Assert.Equal("http://192.168.1.60:8844", found.Url);
        }

        [Fact]
        public void BrokenPacket_IsIgnored()
        {
            var found = OctoPrintDiscovery.Collect(new[] { (new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 5, 0, 0, 0, 0, 3, 1 }, IPAddress.Loopback) });
            Assert.Empty(found);
        }
    }
}

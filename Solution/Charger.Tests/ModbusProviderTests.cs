using Charger.Hardware.Connection;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;

namespace Charger.Tests
{
    public class ModbusProviderTests
    {
        /// <summary>Echoes "write single coil" requests, like a real controller does.</summary>
        private sealed class Controller : IDisposable
        {
            private readonly TcpListener _listener;
            private TcpClient _client;
            private bool _stopped;
            public volatile int Writes;

            public Controller(int port)
            {
                _listener = new TcpListener(IPAddress.Loopback, port);
                _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _listener.Start();
                _ = Task.Run(Accept);
            }

            private async Task Accept()
            {
                while (!_stopped)
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    _client = client;
                    _ = Task.Run(() => Serve(client));
                }
            }

            private void Serve(TcpClient client)
            {
                try
                {
                    var buffer = new byte[256];
                    int count;
                    while ((count = client.GetStream().Read(buffer, 0, buffer.Length)) > 0)
                    {
                        Writes++;
                        client.GetStream().Write(buffer, 0, count);
                    }
                }
                catch (Exception)
                {
                    // Connection closed by the test.
                }
            }

            public void Dispose()
            {
                _stopped = true;
                _listener.Stop();
                _client?.Close();
            }
        }

        [Fact]
        public async Task Reconnects_after_controller_restart()
        {
            var port = Eventually.FreePort();
            var provider = new ModbusProvider(NullLogger<ModbusProvider>.Instance);
            using (var controller = new Controller(port))
            {
                provider.InitConnection("127.0.0.1", (ushort)port, 0);
                provider.WriteDigitalOutput(3, true);
                Assert.Equal(1, controller.Writes);
            }
            await Task.Delay(200);

            using (var controller = new Controller(port))
            {
                provider.WriteDigitalOutput(3, false);
                Assert.Equal(1, controller.Writes);
            }
        }

        [Fact]
        public void Unreachable_controller_is_reported_quickly()
        {
            var provider = new ModbusProvider(NullLogger<ModbusProvider>.Instance);
            // Address for documentation, never used by a real device.
            provider.InitConnection("192.0.2.1", 502, 0);

            var duration = Stopwatch.StartNew();
            Assert.ThrowsAny<Exception>(() => provider.WriteDigitalOutput(3, false));
            Assert.True(duration.Elapsed < TimeSpan.FromSeconds(5));
        }

        [Fact]
        public async Task Failed_switching_is_reported()
        {
            var port = Eventually.FreePort();
            var provider = new ModbusProvider(NullLogger<ModbusProvider>.Instance);
            using (new Controller(port))
            {
                provider.InitConnection("127.0.0.1", (ushort)port, 0);
            }
            await Task.Delay(200);

            Assert.ThrowsAny<Exception>(() => provider.WriteDigitalOutput(3, false));
        }
    }
}

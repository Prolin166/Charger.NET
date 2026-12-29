using Charger.Hardware.Connection;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Charger.Tests
{
    public class WatchdogTests
    {
        /// <summary>Behaves like the WAGO 750-352 as described in chapter "Watchdog-Register" of its manual.</summary>
        private sealed class Wago : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly bool _hasWatchdog;
            private readonly object _lock = new object();
            private readonly Stopwatch _sinceRequest = Stopwatch.StartNew();
            private readonly Timer _timer;
            private int _status;
            private int _timeout = 100;
            private int _lastTrigger;

            public ConcurrentDictionary<int, bool> Outputs { get; } = new ConcurrentDictionary<int, bool>();
            public ushort Port => (ushort)((IPEndPoint)_listener.LocalEndpoint).Port;
            public int Status { get { lock (_lock) return _status; } }
            public int Timeout { get { lock (_lock) return _timeout; } }

            public Wago(bool hasWatchdog)
            {
                _hasWatchdog = hasWatchdog;
                _listener.Start();
                _ = Task.Run(async () =>
                {
                    while (true)
                    {
                        var client = await _listener.AcceptTcpClientAsync();
                        _ = Task.Run(() => Serve(client));
                    }
                });
                _timer = new Timer(_ => CheckWatchdog(), null, 20, 20);
            }

            private void CheckWatchdog()
            {
                lock (_lock)
                {
                    if (_status != 1 || _sinceRequest.ElapsedMilliseconds < _timeout * 100)
                        return;
                    _status = 2;
                    foreach (var output in Outputs.Keys)
                        Outputs[output] = false;
                }
            }

            private void Serve(TcpClient client)
            {
                try
                {
                    var request = new byte[256];
                    while (client.GetStream().Read(request, 0, request.Length) > 0)
                    {
                        var answer = Answer(request);
                        var response = request.Take(4).Concat(new byte[] { 0, (byte)(answer.Length + 1), request[6] }).Concat(answer).ToArray();
                        client.GetStream().Write(response, 0, response.Length);
                    }
                }
                catch (Exception)
                {
                    // Connection closed.
                }
            }

            private byte[] Answer(byte[] request)
            {
                lock (_lock)
                {
                    var function = request[7];
                    var address = request[8] << 8 | request[9];
                    var value = request[10] << 8 | request[11];
                    byte[] Error(byte code) => new[] { (byte)(function | 0x80), code };
                    var isRegister = address >= 0x1000;

                    if (isRegister && !_hasWatchdog)
                        return Error(2);
                    if (!isRegister && _status == 2)
                        return Error(4);

                    _sinceRequest.Restart();
                    switch (function)
                    {
                        case 3:
                            return new byte[] { 3, 2, 0, (byte)(address == 0x1006 ? _status : 0) };
                        case 5:
                            Outputs[address] = value != 0;
                            break;
                        case 6 when address == 0x1008 && value == 0xAA55:
                            _status = 0;
                            break;
                        case 6 when address == 0x1000:
                            if (_status == 1)
                                return Error(4);
                            _timeout = value;
                            break;
                        case 6 when address == 0x1003:
                            if (value != 0 && value != _lastTrigger)
                                _status = 1;
                            _lastTrigger = value;
                            break;
                    }
                    return request.Skip(7).Take(5).ToArray();
                }
            }

            public void Dispose()
            {
                _timer.Dispose();
                _listener.Stop();
            }
        }

        [Fact]
        public async Task Controller_switches_off_by_itself_and_can_be_used_again()
        {
            using var wago = new Wago(true);
            var provider = new ModbusProvider(NullLogger<ModbusProvider>.Instance);
            provider.InitConnection("127.0.0.1", wago.Port, 1);

            provider.WriteDigitalOutput(3, true);
            Assert.True(wago.Outputs[3]);
            Assert.Equal(1, wago.Status);
            Assert.Equal(10, wago.Timeout);
            Assert.False(provider.WatchdogFault);

            // Regular requests keep the relay on.
            for (var i = 0; i < 8; i++)
            {
                await Task.Delay(200);
                provider.WriteDigitalOutput(7, false);
            }
            Assert.True(wago.Outputs[3]);

            // The charger does not send anything any more, for example because the Raspberry Pi has crashed.
            await Eventually.True(() => wago.Status == 2 && !wago.Outputs[3], "relay stayed on");

            provider.WriteDigitalOutput(3, true);
            Assert.True(wago.Outputs[3]);
            Assert.Equal(1, wago.Status);
        }

        [Fact]
        public void Restarted_charger_starts_the_watchdog_again()
        {
            using var wago = new Wago(true);
            for (var i = 0; i < 3; i++)
            {
                var provider = new ModbusProvider(NullLogger<ModbusProvider>.Instance);
                provider.InitConnection("127.0.0.1", wago.Port, 5);
                provider.WriteDigitalOutput(3, true);
                Assert.False(provider.WatchdogFault);
            }
        }

        [Fact]
        public void Controller_without_watchdog_is_reported_but_works()
        {
            using var wago = new Wago(false);
            var provider = new ModbusProvider(NullLogger<ModbusProvider>.Instance);
            provider.InitConnection("127.0.0.1", wago.Port, 10);

            provider.WriteDigitalOutput(3, true);

            Assert.True(wago.Outputs[3]);
            Assert.True(provider.WatchdogFault);
        }
    }
}

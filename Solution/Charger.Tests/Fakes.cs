using Charger.Configuration;
using Charger.Enums;
using Charger.Interfaces;
using Charger.Models;
using MQTTnet;
using MQTTnet.Server;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Charger.Tests
{
    internal static class Eventually
    {
        public static async Task True(Func<bool> condition, string message, int seconds = 15)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.True(watch.Elapsed.TotalSeconds < seconds, message);
                await Task.Delay(20);
            }
        }

        public static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }

    internal class FakeBatteryService : IBatteryService
    {
        public IDictionary<BatteryType, BatteryData> Batteries { get; set; } = new Dictionary<BatteryType, BatteryData>
        {
            { BatteryType.BatteryOne, new BatteryData() },
            { BatteryType.BatteryTwo, new BatteryData() }
        };
        public IChargingConfig ChargingConfig { get; set; } = new ChargingConfig { RestSeconds = 0 };
        public ConcurrentDictionary<BatteryType, bool> Relays { get; } = new ConcurrentDictionary<BatteryType, bool>();
        public int Measurements;
        public volatile bool FailMeasurement;
        public volatile BatteryFault Fault;
        public double Voltage = 12.5;

        public bool WatchdogFault { get; set; }
        public bool AnyRelayOn => Relays.Values.Contains(true);
        public double GetBatteryVoltage(BatteryType batteryType)
        {
            if (FailMeasurement)
                throw new InvalidOperationException("Modbus down");
            Interlocked.Increment(ref Measurements);
            return Volatile.Read(ref Voltage);
        }
        public BatteryFault GetFault(BatteryType batteryType) => Fault;
        public volatile bool Overvoltage;
        public bool HasOvervoltage(BatteryType batteryType)
        {
            if (Overvoltage)
                Fault = BatteryFault.VoltageTooHigh;
            return Overvoltage;
        }
        public void SwitchBatteryRelay(BatteryType batteryType, bool state) => Relays[batteryType] = state;
        public bool BatteryIsAvailable(BatteryType batteryType) => Fault == BatteryFault.None;
        public void SwitchAllBatteriesOff()
        {
            foreach (var battery in Batteries.Keys)
                SwitchBatteryRelay(battery, false);
        }
    }

    internal class FakeManagementService : IManagementService
    {
        public volatile bool DoorClosed = true;
        public IDictionary<ControlType, ControlData> Controls { get; set; }
        public void SetLedStatus(ControlType led, bool isOn) { }
        public volatile bool FailDisplay;
        public int DisplayClears;
        public ConcurrentQueue<string> DisplayTexts { get; } = new ConcurrentQueue<string>();
        public void SetDisplayText(int line, int column, string text)
        {
            if (FailDisplay)
                throw new InvalidOperationException("Display broken");
            DisplayTexts.Enqueue(text);
        }
        public void ClearDisplay() => Interlocked.Increment(ref DisplayClears);
        public void CreateDisplayCharacter(int number, byte[] rows) { }
        public bool GetDoorSensorStatus() => DoorClosed;
    }

    internal class FakeHardwareManager : IHardwareManager
    {
        private int _index;
        private double[] _voltages = { 12.5 };
        public ConcurrentDictionary<ushort, bool> Relays { get; } = new ConcurrentDictionary<ushort, bool>();
        public volatile bool DoorClosed = true;

        /// <summary>The values are measured one after the other, again and again.</summary>
        public void SetVoltages(params double[] voltages)
        {
            _voltages = voltages;
            _index = 0;
        }

        public double MeasureBatteryVoltage(WagoPort address, double measureResisitance) => _voltages[_index++ % _voltages.Length];
        public void SwitchRelay(WagoPort address, bool state) => Relays[address.StartAddress] = state;
        public ConcurrentDictionary<int, bool> Leds { get; } = new ConcurrentDictionary<int, bool>();
        public void SwitchLed(bool state, int ledAddress) => Leds[ledAddress] = state;
        public void SetDisplayText(int line, int column, string text) { }
        public bool ReadSensorStatus(int sensorAddress) => DoorClosed;
        public void ClearDisplay() { }
        public void CreateDisplayCharacter(int number, byte[] rows) { }
        public void InitHardwareConnection(string ipaddress, ushort tcpPort, double watchdogSeconds, bool initGpio) { }
        public bool WatchdogFault => false;
    }

    /// <summary>Real MQTT broker in memory. A new instance knows nothing about the old one.</summary>
    internal sealed class Broker : IDisposable
    {
        private readonly MqttServer _server;
        public ConcurrentQueue<MqttApplicationMessage> Messages { get; } = new ConcurrentQueue<MqttApplicationMessage>();

        private Broker(int port)
        {
            var factory = new MqttServerFactory();
            _server = factory.CreateMqttServer(factory.CreateServerOptionsBuilder()
                .WithDefaultEndpoint()
                .WithDefaultEndpointPort(port)
                .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback)
                .WithDefaultEndpointBoundIPV6Address(IPAddress.None)
                .Build());
            _server.InterceptingPublishAsync += e =>
            {
                Messages.Enqueue(e.ApplicationMessage);
                return Task.CompletedTask;
            };
        }

        public static async Task<Broker> Start(int port, params (string Topic, string Payload)[] retained)
        {
            var broker = new Broker(port);
            await broker._server.StartAsync();
            foreach (var message in retained)
                await broker.Send(message.Topic, message.Payload, true);
            return broker;
        }

        public Task Send(string topic, string payload, bool retain) => _server.InjectApplicationMessage(
            new InjectedMqttApplicationMessage(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithRetainFlag(retain).Build()) { SenderClientId = "homeassistant" });

        public async Task<string> Retained(string topic) => (await _server.GetRetainedMessagesAsync()).FirstOrDefault(m => m.Topic == topic)?.ConvertPayloadToString();

        public void Dispose() => _server.Dispose();
    }
}

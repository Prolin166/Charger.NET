using Charger.Configuration;
using Charger.Enums;
using Charger.FrontEnd.Connection;
using Charger.Logic;
using Charger.FrontEnd;
using Microsoft.Extensions.Logging.Abstractions;
using MQTTnet;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Charger.Tests
{
    public class ReconnectTests : IDisposable
    {
        private const int DISCOVERIES = 35;

        private readonly int _port = Eventually.FreePort();
        private readonly FakeBatteryService _batteries = new FakeBatteryService();
        private readonly FakeManagementService _management = new FakeManagementService();
        private readonly ChargerLogic _logic;
        private Broker _broker;

        public ReconnectTests()
        {
            _logic = new ChargerLogic(_batteries, _management, NullLogger<ChargerLogic>.Instance);
        }

        public void Dispose()
        {
            _logic.StopProcess();
            _broker?.Dispose();
        }

        private void StartCharger()
        {
            var config = new MqttConfig
            {
                TopicChargingLimit = "number/charginglimit",
                TopicChargingTime = "number/chargingtime",
                TopicChargingState = "select/chargingstate",
                TopicDoorSensorState = "binary_sensor/doorsensorstate",
                TopicProcessState = "binary_sensor/processtate",
                TopicBatteryOne = "sensor/batteryone",
                TopicBatteryTwo = "sensor/batterytwo",
                TopicBatteryThree = "sensor/batterythree",
                TopicBatteryFour = "sensor/batteryfour"
            };
            var mqtt = new MqttConnection(NullLogger<MqttConnection>.Instance);
            var battery = new BatteryConnection(_logic, mqtt, config);
            var management = new ManagementConnection(_logic, mqtt, config);
            battery.Init();
            var status = new StatusConnection(_logic, mqtt, config);
            management.Init();
            status.Init();
            mqtt.RepublishRequired += battery.PublishAll;
            mqtt.RepublishRequired += management.PublishAll;
            mqtt.RepublishRequired += status.PublishAll;
            mqtt.InitMqttConnection("user", "password", "127.0.0.1", management.CommandTopics, _port, TimeSpan.FromMilliseconds(200));
            _logic.StartProcess();
        }

        private Task Online() => Eventually.True(() => _broker.Retained("charger/availability").Result == "online", "charger did not come online");

        [Fact]
        public async Task Broker_restart_reconnects_and_publishes_everything_again()
        {
            _broker = await Broker.Start(_port);
            StartCharger();
            await Online();
            _logic.ChargingStatus = StatusType.Conservation;

            _broker.Dispose();
            await Task.Delay(500);
            var before = _batteries.Measurements;
            _logic.ChargingStatus = StatusType.Observation;
            await Eventually.True(() => _batteries.Measurements > before + 3, "charging process stopped without broker");

            _broker = await Broker.Start(_port);
            await Online();

            Assert.Equal(DISCOVERIES, _broker.Messages.Count(m => m.Topic.EndsWith("/config") && m.Retain));
            // Home Assistant rejects discovery messages with an empty URL.
            Assert.DoesNotContain(_broker.Messages, m => m.Topic.EndsWith("/config") && m.ConvertPayloadToString().Contains("configuration_url"));
            Assert.Equal("Observation", await _broker.Retained("select/chargingstate/state"));
            Assert.Contains("12.5", await _broker.Retained("sensor/batteryone/state"));

            await _broker.Send("select/chargingstate/set", "Conservation", true);
            await Eventually.True(() => _logic.ChargingStatus == StatusType.Conservation, "command after reconnect was not received");
        }

        [Fact]
        public async Task Home_Assistant_restart_publishes_everything_again()
        {
            _broker = await Broker.Start(_port);
            StartCharger();
            await Online();
            _broker.Messages.Clear();

            await _broker.Send("homeassistant/status", "online", false);

            await Eventually.True(() => _broker.Messages.Count(m => m.Topic.EndsWith("/config")) == DISCOVERIES, "discovery was not repeated");
        }

        [Fact]
        public async Task Charger_starts_without_broker_and_connects_later()
        {
            StartCharger();
            await Eventually.True(() => _batteries.Measurements > 3, "no measurement without broker");

            _broker = await Broker.Start(_port);
            await Online();
        }

        [Fact]
        public async Task Old_charging_command_does_not_resume_charging_after_restart()
        {
            _broker = await Broker.Start(_port, ("select/chargingstate/set", "Charging"), ("number/charginglimit/set", "13.6"));
            StartCharger();

            await Eventually.True(() => _logic.ChargingLimit == 13.6 && _logic.ChargingStatus == StatusType.Conservation, "settings were not restored");
        }

        [Fact]
        public async Task Repeated_old_command_is_ignored_after_reconnect()
        {
            _broker = await Broker.Start(_port);
            StartCharger();
            await Online();
            await _broker.Send("select/chargingstate/set", "Charging", true);
            await Eventually.True(() => _logic.ChargingStatus == StatusType.Charging, "command was not executed");
            _logic.ChargingStatus = StatusType.Observation;

            _broker.Dispose();
            _broker = await Broker.Start(_port, ("select/chargingstate/set", "Charging"));
            await Online();
            await Task.Delay(500);

            Assert.Equal(StatusType.Observation, _logic.ChargingStatus);
        }

        [Fact]
        public async Task Status_and_faults_are_published()
        {
            _logic.ErrorDelay = TimeSpan.FromMilliseconds(200);
            _broker = await Broker.Start(_port);
            StartCharger();
            await Online();
            await Published("sensor/batteryone_status/state", "Bereit");
            await Published("binary_sensor/chargerfault/state", "OFF");
            Assert.Null(await _broker.Retained("sensor/batteryone_lastcharged/state"));

            _logic.ChargingLimit = 13.6;
            _logic.TimeToCharge = TimeSpan.FromSeconds(1);
            _logic.ChargingStatus = StatusType.Conservation;
            await Published("sensor/batteryone_status/state", "Lädt");
            await Eventually.True(() => DateTimeOffset.TryParse(_broker.Retained("sensor/batteryone_lastcharged/state").Result, out _), "time of last charging is missing");

            _batteries.FailMeasurement = true;
            await Published("binary_sensor/chargerfault/state", "ON");
            await Published("sensor/chargerfaulttext/state", "Laden unterbrochen: Modbus down");

            _batteries.FailMeasurement = false;
            await Published("binary_sensor/chargerfault/state", "OFF");
            await Published("sensor/chargerfaulttext/state", "Keine");
        }

        private Task Published(string topic, string value) => Eventually.True(() => _broker.Retained(topic).Result == value, $"{topic} is not {value}");

        [Fact]
        public async Task Invalid_commands_are_ignored()
        {
            _broker = await Broker.Start(_port);
            StartCharger();
            await Online();

            await _broker.Send("select/chargingstate/set", "Unsinn", false);
            await _broker.Send("number/charginglimit/set", "99", false);
            await _broker.Send("number/chargingtime/set", "90", false);

            await Eventually.True(() => _logic.TimeToCharge == TimeSpan.FromSeconds(90), "valid command was not executed");
            Assert.Equal(StatusType.Observation, _logic.ChargingStatus);
            Assert.Equal(8.8, _logic.ChargingLimit);
        }
    }
}

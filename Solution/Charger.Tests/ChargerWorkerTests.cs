using Charger.Configuration;
using Charger.Enums;
using Charger.FrontEnd;
using Charger.FrontEnd.Connection;
using Charger.Logic;
using Charger.Models;
using Charger.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Charger.Tests
{
    public class ChargerWorkerTests
    {
        private const int BLUE = 32;
        private const int GREEN = 35;

        [Fact]
        public async Task Service_shows_initial_mode_and_switches_relays_off_when_stopped()
        {
            var hardware = new FakeHardwareManager();
            var batteryService = new BatteryService(hardware, NullLogger<BatteryService>.Instance);
            var managementService = new ManagementService(hardware);
            var logic = new ChargerLogic(batteryService, managementService, NullLogger<ChargerLogic>.Instance);

            BatteryData Battery(ushort address) => new BatteryData { MeasureAddress = new WagoPort(), Switch = new WagoPort { StartAddress = address } };
            var worker = new ChargerWorker(
                Options.Create(new WagoConfig { BatteryOne = Battery(1), BatteryTwo = Battery(2), BatteryThree = Battery(3), BatteryFour = Battery(4) }),
                Options.Create(new GpioConfig { DoorSensor = new ControlData(), LedBlue = new ControlData { ControlAddress = BLUE }, LedGreen = new ControlData { ControlAddress = GREEN }, LedYellow = new ControlData() }),
                Options.Create(new ChargingConfig { ActiveLimitVoltage = 8 }),
                Options.Create(new MqttConfig
                {
                    MqttBrokerAddress = "127.0.0.1",
                    MqttBrokerUsername = "user",
                    MqttBrokerPassword = "password",
                    TopicChargingLimit = "number/a",
                    TopicChargingTime = "number/b",
                    TopicChargingState = "select/c",
                    TopicDoorSensorState = "binary_sensor/d",
                    TopicProcessState = "binary_sensor/e",
                    TopicBatteryOne = "sensor/one",
                    TopicBatteryTwo = "sensor/two",
                    TopicBatteryThree = "sensor/three",
                    TopicBatteryFour = "sensor/four"
                }),
                hardware, batteryService, managementService, logic, new MqttConnection(NullLogger<MqttConnection>.Instance),
                new SettingsService(logic, NullLogger<SettingsService>.Instance) { FilePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json") },
                NullLogger<ChargerPresenter>.Instance);

            await worker.StartAsync(CancellationToken.None);
            Assert.True(hardware.Leds[BLUE]);
            Assert.False(hardware.Leds[GREEN]);
            logic.ChargingStatus = StatusType.Charging;
            await Eventually.True(() => hardware.Relays.Count == 4 && hardware.Relays.Values.Count(isOn => isOn) == 1, "no battery is charged");

            await worker.StopAsync(CancellationToken.None);
            Assert.DoesNotContain(true, hardware.Relays.Values);
        }
    }
}

using Charger.Enums;
using Charger.FrontEnd;
using Charger.Logic;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Charger.Tests
{
    public class ChargerLogicTests : IDisposable
    {
        private readonly FakeBatteryService _batteries = new FakeBatteryService();
        private readonly FakeManagementService _management = new FakeManagementService();
        private readonly ChargerLogic _logic;

        public ChargerLogicTests()
        {
            _logic = new ChargerLogic(_batteries, _management, NullLogger<ChargerLogic>.Instance)
            {
                ErrorDelay = TimeSpan.FromMilliseconds(300),
                DoorCloseDelay = TimeSpan.FromMilliseconds(500),
                ChargingLimit = 13.6,
                TimeToCharge = TimeSpan.FromSeconds(1)
            };
        }

        public void Dispose() => _logic.StopProcess();

        private async Task StartCharging(StatusType status)
        {
            _logic.ChargingStatus = status;
            _logic.StartProcess();
            await Eventually.True(() => _batteries.AnyRelayOn, "charging did not start");
        }

        [Fact]
        public async Task Error_switches_relays_off_and_process_continues()
        {
            await StartCharging(StatusType.Conservation);

            _batteries.FailMeasurement = true;
            await Eventually.True(() => !_batteries.AnyRelayOn, "relays stayed on after error");
            await Task.Delay(500);
            Assert.False(_batteries.AnyRelayOn);

            _batteries.FailMeasurement = false;
            await Eventually.True(() => _batteries.AnyRelayOn, "process did not continue");
        }

        [Fact]
        public async Task Stop_switches_relays_off()
        {
            await StartCharging(StatusType.Charging);
            _logic.StopProcess();
            Assert.False(_batteries.AnyRelayOn);
        }

        [Fact]
        public async Task Open_door_switches_relays_off()
        {
            await StartCharging(StatusType.Conservation);
            _management.DoorClosed = false;
            await Eventually.True(() => !_batteries.AnyRelayOn && _logic.ChargingStatus == StatusType.Observation, "door was ignored");
        }

        [Theory]
        [InlineData(StatusType.Conservation)]
        [InlineData(StatusType.Charging)]
        public async Task Overvoltage_stops_charging(StatusType status)
        {
            _logic.TimeToCharge = TimeSpan.FromMinutes(10);
            await StartCharging(status);

            _batteries.Overvoltage = true;
            await Eventually.True(() => !_batteries.AnyRelayOn, "relays stayed on");
            await Task.Delay(1500);

            Assert.False(_batteries.AnyRelayOn);
            Assert.Equal(BatteryState.Fault, _logic.BatteryStatus[BatteryType.BatteryOne].State);
            Assert.Equal(BatteryFault.VoltageTooHigh, _logic.BatteryStatus[BatteryType.BatteryOne].Fault);
        }

        [Fact]
        public async Task Battery_rests_before_it_is_measured_again()
        {
            _batteries.ChargingConfig.RestSeconds = 3;
            await StartCharging(StatusType.Conservation);
            await Eventually.True(() => _logic.BatteryStatus.Count == 2 && _logic.BatteryStatus.Values.All(s => s.State == BatteryState.Resting), "batteries do not rest");

            var measurements = _batteries.Measurements;
            await Task.Delay(1000);
            Assert.Equal(measurements, _batteries.Measurements);
            Assert.False(_batteries.AnyRelayOn);

            await Eventually.True(() => _batteries.AnyRelayOn, "charging did not continue after the rest");
        }

        [Fact]
        public async Task Battery_that_never_reaches_the_limit_is_not_charged_endlessly()
        {
            _batteries.ChargingConfig.MaxHoursWithoutLimit = 1.5 / 3600;
            await StartCharging(StatusType.Conservation);
            await Eventually.True(() => _logic.BatteryStatus.Values.All(s => s.Fault == BatteryFault.LimitNotReached && s.State == BatteryState.Fault), "charging was not given up");
            await Task.Delay(1000);
            Assert.False(_batteries.AnyRelayOn);

            Volatile.Write(ref _batteries.Voltage, 13.8);
            await Eventually.True(() => _logic.BatteryStatus.Values.All(s => s.State == BatteryState.Ready), "fault was not reset");
        }

        [Fact]
        public async Task Broken_display_does_not_stop_charging()
        {
            new ChargerPresenter(_logic, _management, NullLogger<ChargerPresenter>.Instance).Init();
            _management.FailDisplay = true;
            _logic.TimeToCharge = TimeSpan.FromMinutes(1);
            await StartCharging(StatusType.Conservation);
            await Task.Delay(1000);
            Assert.True(_batteries.AnyRelayOn);
            Assert.Null(_logic.ProcessError);
        }

        [Theory]
        [InlineData(0, "Batterie 1: fehlt")]
        [InlineData(13.6, "Batterie 1: 13")]
        [InlineData(13.64, "Batterie 1: 13")]
        public async Task Display_text_fills_exactly_one_line(double voltage, string expected)
        {
            _batteries.Voltage = voltage;
            new ChargerPresenter(_logic, _management, NullLogger<ChargerPresenter>.Instance).Init();
            _logic.ChargingStatus = StatusType.Observation;
            _logic.StartProcess();
            await Eventually.True(() => !_management.DisplayTexts.IsEmpty, "nothing was displayed");
            Assert.All(_management.DisplayTexts, text => Assert.Equal(20, text.Length));
            Assert.StartsWith(expected, _management.DisplayTexts.First());
        }

        [Fact]
        public async Task Display_is_cleared_only_once_while_charging()
        {
            new ChargerPresenter(_logic, _management, NullLogger<ChargerPresenter>.Instance).Init();
            await StartCharging(StatusType.Charging);
            await Task.Delay(1500);
            Assert.Equal(1, _management.DisplayClears);
        }

        [Theory]
        [InlineData(StatusType.Conservation)]
        [InlineData(StatusType.Charging)]
        public async Task Batteries_are_charged_in_turn_and_never_together(StatusType status)
        {
            _logic.TimeToCharge = TimeSpan.FromMilliseconds(700);
            await StartCharging(status);

            var charged = new HashSet<BatteryType>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(6))
            {
                var on = _batteries.Relays.Where(relay => relay.Value).Select(relay => relay.Key).ToList();
                Assert.True(on.Count <= 1, "two batteries were connected to each other");
                charged.UnionWith(on);
                await Task.Delay(5);
            }
            Assert.Equal(2, charged.Count);
        }

        [Fact]
        public async Task Full_battery_is_only_charged_again_below_the_recharge_voltage()
        {
            _batteries.ChargingConfig.TopUpHours = 1.0 / 3600;
            Volatile.Write(ref _batteries.Voltage, 13.8);
            _logic.ChargingStatus = StatusType.Conservation;
            _logic.StartProcess();
            await Eventually.True(() => _logic.BatteryStatus.Count == 2 && _logic.BatteryStatus.Values.All(s => s.State == BatteryState.Full), "batteries do not become full");

            Volatile.Write(ref _batteries.Voltage, 13.0);
            await Task.Delay(2000);
            Assert.False(_batteries.AnyRelayOn);

            Volatile.Write(ref _batteries.Voltage, 12.7);
            await Eventually.True(() => _batteries.AnyRelayOn, "battery is not charged again");
        }

        [Fact]
        public async Task Battery_is_topped_up_before_it_counts_as_full()
        {
            Volatile.Write(ref _batteries.Voltage, 13.8);
            _logic.ChargingStatus = StatusType.Conservation;
            _logic.StartProcess();
            await Eventually.True(() => _batteries.Measurements > 4, "nothing was measured");

            Volatile.Write(ref _batteries.Voltage, 13.0);
            await Eventually.True(() => _batteries.AnyRelayOn, "battery is not topped up");
        }

        [Fact]
        public async Task Deep_discharge_is_reported_until_the_battery_is_charged()
        {
            Volatile.Write(ref _batteries.Voltage, 9.88);
            await StartCharging(StatusType.Conservation);
            Assert.True(_logic.BatteryStatus[BatteryType.BatteryOne].WasDeeplyDischarged);

            Volatile.Write(ref _batteries.Voltage, 13.8);
            await Eventually.True(() => _logic.BatteryStatus.Values.All(s => !s.WasDeeplyDischarged), "report was not withdrawn");
        }

        [Fact]
        public async Task Charges_and_resting_voltage_are_reported()
        {
            _logic.TimeToCharge = TimeSpan.FromMilliseconds(300);
            _batteries.ChargingConfig.RestingVoltageMinutes = 1.0 / 60;
            await StartCharging(StatusType.Conservation);
            await Eventually.True(() => _logic.BatteryStatus[BatteryType.BatteryOne].ChargesToday >= 2, "charges are not counted");
            Assert.NotNull(_logic.BatteryStatus[BatteryType.BatteryOne].LastCharged);

            Volatile.Write(ref _batteries.Voltage, 13.8);
            await Eventually.True(() => _logic.BatteryStatus.Values.All(s => s.RestingVoltage == 13.8), "resting voltage is missing");
        }

        [Fact]
        public async Task Full_battery_is_not_charged()
        {
            _batteries.Voltage = 13.8;
            _logic.ChargingStatus = StatusType.Conservation;
            _logic.StartProcess();
            await Eventually.True(() => _batteries.Measurements > 4, "nothing was measured");
            Assert.False(_batteries.AnyRelayOn);
        }

        [Theory]
        [InlineData(StatusType.Conservation)]
        [InlineData(StatusType.Charging)]
        public async Task Conservation_continues_after_door_was_closed(StatusType status)
        {
            await StartCharging(status);
            _management.DoorClosed = false;
            await Eventually.True(() => !_batteries.AnyRelayOn && _logic.ChargingStatus == StatusType.Observation, "door was ignored");
            Assert.Equal(StatusType.Conservation, _logic.ModeAfterRestart);
            await Task.Delay(1000);
            Assert.Equal(StatusType.Observation, _logic.ChargingStatus);

            _management.DoorClosed = true;
            await Eventually.True(() => _logic.ChargingStatus == StatusType.Conservation && _batteries.AnyRelayOn, "conservation did not continue");
        }

        [Fact]
        public async Task Observation_chosen_by_the_user_stays_after_door_was_closed()
        {
            await StartCharging(StatusType.Conservation);
            _management.DoorClosed = false;
            await Eventually.True(() => _logic.ChargingStatus == StatusType.Observation, "door was ignored");

            _logic.ChargingStatus = StatusType.Observation;
            _management.DoorClosed = true;
            await Task.Delay(1500);

            Assert.Equal(StatusType.Observation, _logic.ChargingStatus);
            Assert.False(_batteries.AnyRelayOn);
        }

        [Fact]
        public async Task Charging_ends_after_maximum_time()
        {
            _batteries.ChargingConfig.MaxChargingMinutes = 1.5 / 60;
            await StartCharging(StatusType.Charging);
            await Eventually.True(() => _logic.ChargingStatus == StatusType.Conservation, "time limit was ignored");
        }
    }
}

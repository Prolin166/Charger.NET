using Charger.Configuration;
using Charger.Enums;
using Charger.Models;
using Charger.Services;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Threading;
using Xunit;

namespace Charger.Tests
{
    public class BatteryServiceTests
    {
        private const BatteryType BATTERY = BatteryType.BatteryOne;

        private readonly FakeHardwareManager _hardware = new FakeHardwareManager();
        private readonly BatteryService _service;

        public BatteryServiceTests()
        {
            _service = new BatteryService(_hardware, NullLogger<BatteryService>.Instance)
            {
                ChargingConfig = new ChargingConfig { ActiveLimitVoltage = 8 },
                Batteries = new Dictionary<BatteryType, BatteryData>
                {
                    { BATTERY, new BatteryData { MeasureAddress = new WagoPort(), Switch = new WagoPort() } }
                }
            };
        }

        [Theory]
        [InlineData(new[] { 12.5, 12.6, 12.5 }, 12.5, true, BatteryFault.None)]
        [InlineData(new[] { 0.0, 0.1, 0.0 }, 0, false, BatteryFault.None)]
        [InlineData(new[] { -0.2, 3.0, 5.0 }, 0, false, BatteryFault.None)]
        [InlineData(new[] { 18.3, 18.3, 18.3 }, 18.3, false, BatteryFault.VoltageTooHigh)]
        [InlineData(new[] { 12.5, 9.1, 12.4 }, 12.4, false, BatteryFault.VoltageUnstable)]
        [InlineData(new[] { 12.5, 0.0, 0.0 }, 0, false, BatteryFault.VoltageUnstable)]
        public void Voltage_is_checked(double[] voltages, double expected, bool available, BatteryFault fault)
        {
            _hardware.SetVoltages(voltages);

            Assert.Equal(expected, _service.GetBatteryVoltage(BATTERY));
            Assert.Equal(available, _service.BatteryIsAvailable(BATTERY));
            Assert.Equal(fault, _service.GetFault(BATTERY));
        }

        [Fact]
        public void Fault_ends_only_after_minimum_duration()
        {
            _service.MinFaultDuration = TimeSpan.FromMilliseconds(500);
            _hardware.SetVoltages(18.3);
            _service.GetBatteryVoltage(BATTERY);

            _hardware.SetVoltages(12.5);
            _service.GetBatteryVoltage(BATTERY);
            Assert.False(_service.BatteryIsAvailable(BATTERY));

            Thread.Sleep(600);
            _service.GetBatteryVoltage(BATTERY);
            Assert.True(_service.BatteryIsAvailable(BATTERY));
        }

        [Fact]
        public void Single_peak_while_charging_is_no_overvoltage()
        {
            _hardware.SetVoltages(14.1, 18.0, 14.1);
            Assert.False(_service.HasOvervoltage(BATTERY));

            // The measurement may be disconnected while the relay is on.
            _hardware.SetVoltages(0.0);
            Assert.False(_service.HasOvervoltage(BATTERY));

            _hardware.SetVoltages(18.0);
            Assert.True(_service.HasOvervoltage(BATTERY));
            Assert.Equal(BatteryFault.VoltageTooHigh, _service.GetFault(BATTERY));
        }
    }
}

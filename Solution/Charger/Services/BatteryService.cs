using Charger.Models;
using Charger.Enums;
using Charger.Interfaces;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Charger.Services
{
    public class BatteryService : IBatteryService
    {
        private const int SAMPLES = 3;
        private const int SAMPLE_PAUSE_MS = 20;

        private readonly IHardwareManager _hardwareManager;
        private readonly ILogger<BatteryService> _logger;
        private readonly Dictionary<BatteryType, (BatteryFault Fault, Stopwatch Age)> _faults = new Dictionary<BatteryType, (BatteryFault, Stopwatch)>();

        public IDictionary<BatteryType, BatteryData> Batteries { get; set; }
        public IChargingConfig ChargingConfig { get; set; }
        public bool WatchdogFault => _hardwareManager.WatchdogFault;

        /// <summary>A loose contact must not switch the relay all the time, so a fault lasts at least this long.</summary>
        public TimeSpan MinFaultDuration { get; set; } = TimeSpan.FromSeconds(60);

        public BatteryService(IHardwareManager hardwareManager, ILogger<BatteryService> logger)
        {
            _hardwareManager = hardwareManager;
            _logger = logger;
        }

        public double GetBatteryVoltage(BatteryType batteryType)
        {
            var battery = Batteries[batteryType];
            var samples = Measure(battery);
            var value = samples[SAMPLES / 2];
            var highest = samples[SAMPLES - 1];

            battery.IsAvailable = value > ChargingConfig.ActiveLimitVoltage;

            if (highest > ChargingConfig.MaxPlausibleVoltage)
                SetFault(batteryType, BatteryFault.VoltageTooHigh, samples);
            else if (highest > ChargingConfig.ActiveLimitVoltage && highest - samples[0] > ChargingConfig.MaxVoltageDeviation)
                SetFault(batteryType, BatteryFault.VoltageUnstable, samples);
            else
                ClearFault(batteryType);

            return battery.IsAvailable ? value : ChargingConfig.InactiveLimitVoltage;
        }

        public bool HasOvervoltage(BatteryType batteryType)
        {
            var samples = Measure(Batteries[batteryType]);
            if (samples[0] <= ChargingConfig.MaxPlausibleVoltage)
                return false;

            SetFault(batteryType, BatteryFault.VoltageTooHigh, samples);
            return true;
        }

        public void SwitchBatteryRelay(BatteryType batteryType, bool state)
        {
            _hardwareManager.SwitchRelay(Batteries[batteryType].Switch, state);
        }

        public bool BatteryIsAvailable(BatteryType batteryType)
        {
            return Batteries[batteryType].IsAvailable && GetFault(batteryType) == BatteryFault.None;
        }

        public BatteryFault GetFault(BatteryType batteryType)
        {
            return _faults.TryGetValue(batteryType, out var fault) ? fault.Fault : BatteryFault.None;
        }

        public void SwitchAllBatteriesOff()
        {
            var errors = new List<Exception>();
            foreach (var battery in Batteries.Keys)
            {
                try
                {
                    SwitchBatteryRelay(battery, false);
                }
                catch (Exception ex)
                {
                    // One failing relay must not keep the others switched on.
                    errors.Add(ex);
                }
            }

            if (errors.Count > 0)
                throw new AggregateException("Not all battery relays could be switched off.", errors);
        }

        /// <summary>Returns the samples sorted from low to high.</summary>
        private double[] Measure(BatteryData battery)
        {
            var samples = new double[SAMPLES];
            for (var i = 0; i < SAMPLES; i++)
            {
                if (i > 0)
                    Thread.Sleep(SAMPLE_PAUSE_MS);
                samples[i] = _hardwareManager.MeasureBatteryVoltage(battery.MeasureAddress, battery.MeasureResistance);
            }
            Array.Sort(samples);
            return samples;
        }

        private void SetFault(BatteryType batteryType, BatteryFault fault, double[] samples)
        {
            if (GetFault(batteryType) != fault)
                _logger.LogWarning("{Battery} is not charged, implausible voltage ({Fault}): {Samples}", batteryType, fault, string.Join(" / ", samples.Select(s => s + " V")));
            _faults[batteryType] = (fault, Stopwatch.StartNew());
        }

        private void ClearFault(BatteryType batteryType)
        {
            if (!_faults.TryGetValue(batteryType, out var fault) || fault.Age.Elapsed < MinFaultDuration)
                return;

            _faults.Remove(batteryType);
            _logger.LogWarning("{Battery}: voltage is plausible again.", batteryType);
        }
    }
}

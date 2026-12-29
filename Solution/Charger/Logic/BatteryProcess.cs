using Charger.Interfaces;
using System;
using System.Diagnostics;

namespace Charger.Logic
{
    /// <summary>Remembers how far one battery is charged and how it behaves while it is not charged.</summary>
    internal class BatteryProcess
    {
        // Measurements vary by 0.01 V.
        private const double NOTICEABLE_CHANGE = 0.015;

        private readonly Stopwatch _charging = new Stopwatch();
        private readonly Stopwatch _rest = new Stopwatch();
        private readonly Stopwatch _topUp = new Stopwatch();
        private readonly Stopwatch _withoutCharging = Stopwatch.StartNew();
        private readonly Stopwatch _sinceFirstRestingVoltage = new Stopwatch();
        private double _firstRestingVoltage;
        private int _hoursEvaluated;
        private DateTime _today = DateTime.Today;
        private TimeSpan _chargingTimeToday;
        private bool _countsAsEffort;

        public bool RelayOn { get; private set; }
        public TimeSpan ChargingTime => _charging.Elapsed;
        public DateTimeOffset? LastCharged { get; private set; }
        public int ChargesToday { get; private set; }
        public double ChargingMinutesToday => Math.Round(_chargingTimeToday.TotalMinutes, 1);

        /// <summary>Total charging time since the battery last reached the limit.</summary>
        public TimeSpan ChargingEffort { get; private set; }

        /// <summary>The battery did not reach the limit in spite of long charging.</summary>
        public bool HasGivenUp { get; private set; }

        /// <summary>The battery is not charged again until its voltage falls below the recharge voltage.</summary>
        public bool IsFull { get; private set; }

        /// <summary>Stays set until the battery reaches the limit again.</summary>
        public bool WasDeeplyDischarged { get; private set; }

        /// <summary>Voltage after a long time without charging, null if it is not known yet.</summary>
        public double? RestingVoltage { get; private set; }

        /// <summary>Average loss of the resting voltage in mV per hour, null if it is not known yet.</summary>
        public double? VoltageLoss { get; private set; }

        public void RelaySwitchedOn(bool countsAsEffort)
        {
            RelayOn = true;
            _countsAsEffort = countsAsEffort;
            _charging.Restart();
        }

        public void RelaySwitchedOff()
        {
            RelayOn = false;
            _charging.Stop();
            _rest.Restart();
            _withoutCharging.Restart();
            _sinceFirstRestingVoltage.Reset();
            if (_countsAsEffort)
                ChargingEffort += _charging.Elapsed;

            LastCharged = DateTimeOffset.Now;
            StartNewDay();
            ChargesToday++;
            _chargingTimeToday += _charging.Elapsed;
        }

        public bool IsResting(TimeSpan duration)
        {
            return _rest.IsRunning && _rest.Elapsed < duration;
        }

        public void StartNewDay()
        {
            if (_today == DateTime.Today)
                return;
            _today = DateTime.Today;
            ChargesToday = 0;
            _chargingTimeToday = TimeSpan.Zero;
        }

        /// <summary>Evaluates the voltage of a connected battery that is not being charged.</summary>
        public void Measured(double voltage, IChargingConfig config)
        {
            if (voltage < config.DeepDischargeVoltage)
                WasDeeplyDischarged = true;

            if (_withoutCharging.Elapsed < TimeSpan.FromMinutes(config.RestingVoltageMinutes))
                return;

            if (RestingVoltage == null || Math.Abs(RestingVoltage.Value - voltage) > NOTICEABLE_CHANGE)
                RestingVoltage = voltage;

            if (!_sinceFirstRestingVoltage.IsRunning)
            {
                _firstRestingVoltage = voltage;
                _hoursEvaluated = 0;
                _sinceFirstRestingVoltage.Start();
            }

            var hours = _sinceFirstRestingVoltage.Elapsed.TotalHours;
            if ((int)hours > _hoursEvaluated)
            {
                _hoursEvaluated = (int)hours;
                VoltageLoss = Math.Round((_firstRestingVoltage - voltage) * 1000 / hours, 1);
            }
        }

        /// <summary>
        /// The limit alone does not prove that a battery is full, because the voltage rises quickly while charging.
        /// So it is topped up for some hours whenever it falls below the limit, and then left alone.
        /// </summary>
        public void UpdateChargeLevel(double voltage, double limit, IChargingConfig config)
        {
            if (voltage < Math.Min(config.RechargeVoltage, limit))
            {
                IsFull = false;
                _topUp.Reset();
            }
            else if (voltage >= limit)
            {
                ChargingEffort = TimeSpan.Zero;
                HasGivenUp = false;
                WasDeeplyDischarged = false;
                _topUp.Start();
            }

            if (_topUp.Elapsed >= TimeSpan.FromHours(config.TopUpHours))
                IsFull = true;
        }

        /// <summary>Only the time in Conservation counts, otherwise a battery would become full without being charged.</summary>
        public void PauseTopUp()
        {
            _topUp.Stop();
        }

        public void GiveUp()
        {
            HasGivenUp = true;
        }

        /// <summary>The next battery at this connector may be a different one.</summary>
        public void BatteryRemoved()
        {
            ChargingEffort = TimeSpan.Zero;
            HasGivenUp = false;
            IsFull = false;
            WasDeeplyDischarged = false;
            RestingVoltage = null;
            VoltageLoss = null;
            _topUp.Reset();
            _withoutCharging.Restart();
            _sinceFirstRestingVoltage.Reset();
        }
    }
}

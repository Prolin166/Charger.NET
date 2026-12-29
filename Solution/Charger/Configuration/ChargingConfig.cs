using Charger.Interfaces;

namespace Charger.Configuration
{
    public class ChargingConfig : IChargingConfig
    {
        public double InactiveLimitVoltage { get; set; }
        public double ActiveLimitVoltage { get; set; }

        /// <summary>Mode "Charging" falls back to "Conservation" after this time.</summary>
        public double MaxChargingMinutes { get; set; } = 75;

        /// <summary>No 12 V battery reaches this voltage, so the measurement or the charging unit is broken.</summary>
        public double MaxPlausibleVoltage { get; set; } = 16;

        /// <summary>Largest allowed difference between measurements that follow each other directly.</summary>
        public double MaxVoltageDeviation { get; set; } = 0.5;

        /// <summary>Waiting time between charging and measuring, because the voltage is too high directly after charging.</summary>
        public double RestSeconds { get; set; } = 45;

        /// <summary>Conservation stops charging a battery that does not reach the limit within this charging time.</summary>
        public double MaxHoursWithoutLimit { get; set; } = 12;

        /// <summary>A full battery is charged again below this voltage. A lead-acid battery rests at 12.7 to 12.9 V when it is full.</summary>
        public double RechargeVoltage { get; set; } = 12.8;

        /// <summary>A battery counts as full when it has been kept at the limit for this time.</summary>
        public double TopUpHours { get; set; } = 12;

        /// <summary>A lead-acid battery is damaged below this voltage, so it is reported as a fault.</summary>
        public double DeepDischargeVoltage { get; set; } = 10.5;

        /// <summary>The resting voltage is measured after this time without charging.</summary>
        public double RestingVoltageMinutes { get; set; } = 60;
    }
}

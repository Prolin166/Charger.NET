using Charger.Enums;
using System;

namespace Charger.Models
{
    /// <summary>Immutable, because it is written by the charging process and read by the MQTT connection.</summary>
    public record BatteryStatus
    {
        public BatteryState State { get; init; }
        public BatteryFault Fault { get; init; }
        public bool WasDeeplyDischarged { get; init; }
        public DateTimeOffset? LastCharged { get; init; }
        public int ChargesToday { get; init; }
        public double ChargingMinutesToday { get; init; }
        public double? RestingVoltage { get; init; }
        public double? VoltageLoss { get; init; }
    }
}

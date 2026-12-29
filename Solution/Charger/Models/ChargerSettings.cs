using Charger.Enums;

namespace Charger.Models
{
    /// <summary>Settings that the charger remembers, so that it does not need Home Assistant after a restart.</summary>
    public class ChargerSettings
    {
        public StatusType Mode { get; set; }
        public double ChargingLimit { get; set; }
        public double ChargingSeconds { get; set; }
    }
}

using Charger.Models;

namespace Charger.Configuration
{
    public class WagoConfig
    {
        public string IpAddress { get; set; }
        public ushort Port { get; set; }

        /// <summary>The controller switches off all outputs after this time without a request. 0 = off.</summary>
        public double WatchdogSeconds { get; set; } = 10;
        public BatteryData BatteryOne { get; set; }
        public BatteryData BatteryTwo { get; set; }
        public BatteryData BatteryThree { get; set; }
        public BatteryData BatteryFour { get; set; }
    }
}

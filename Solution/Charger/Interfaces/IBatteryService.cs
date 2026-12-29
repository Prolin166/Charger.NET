using Charger.Models;
using Charger.Enums;
using System.Collections.Generic;

namespace Charger.Interfaces
{
    public interface IBatteryService
    {
        IDictionary<BatteryType, BatteryData> Batteries { get; set; }
        IChargingConfig ChargingConfig { get; set; }
        double GetBatteryVoltage(BatteryType batteryType);
        void SwitchBatteryRelay(BatteryType batteryType, bool state);

        /// <summary>True if a battery is connected and its measured voltage is plausible.</summary>
        bool BatteryIsAvailable(BatteryType batteryType);
        BatteryFault GetFault(BatteryType batteryType);

        /// <summary>Checks a battery while it is charged. Does not change whether the battery counts as connected.</summary>
        bool HasOvervoltage(BatteryType batteryType);
        void SwitchAllBatteriesOff();

        /// <summary>True if the relays would stay on after a lost connection to the controller.</summary>
        bool WatchdogFault { get; }
    }
}

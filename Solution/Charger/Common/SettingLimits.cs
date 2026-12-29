namespace Charger.Common
{
    /// <summary>Allowed values for the settings that can be changed in Home Assistant.</summary>
    public static class SettingLimits
    {
        public const float MIN_CHARGING_LIMIT = 8;
        public const float MAX_CHARGING_LIMIT = 16;
        public const float MIN_CHARGING_TIME = 1;
        public const float MAX_CHARGING_TIME = 600;

        public static bool IsValidChargingLimit(double volts) => volts >= MIN_CHARGING_LIMIT && volts <= MAX_CHARGING_LIMIT;
        public static bool IsValidChargingTime(double seconds) => seconds >= MIN_CHARGING_TIME && seconds <= MAX_CHARGING_TIME;
    }
}

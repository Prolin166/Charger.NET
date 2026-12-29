namespace Charger.Interfaces
{
    public interface IChargingConfig
    {
        double InactiveLimitVoltage { get; set; }
        double ActiveLimitVoltage { get; set; }
        double MaxChargingMinutes { get; set; }
        double MaxPlausibleVoltage { get; set; }
        double MaxVoltageDeviation { get; set; }
        double RestSeconds { get; set; }
        double MaxHoursWithoutLimit { get; set; }
        double RechargeVoltage { get; set; }
        double TopUpHours { get; set; }
        double DeepDischargeVoltage { get; set; }
        double RestingVoltageMinutes { get; set; }
    }
}

namespace Charger.Interfaces
{
    public interface IConversionHelper
    {
        double ConvertBytesToVoltage(byte[] data);
        double CalculateOriginalVoltage(double voltage, double measureResistance);
    }
}
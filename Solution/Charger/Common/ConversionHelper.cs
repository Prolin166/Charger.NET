using Charger.Interfaces;
using System;

namespace Charger.Common
{
    public class ConversionHelper : IConversionHelper
    {
        // Input resistance of the measuring clamp, in the same unit as MeasureResistance. Both form a voltage divider.
        private const int CLAMP_RESISTANCE = 120;

        public double ConvertBytesToVoltage(byte[] data)
        {
            short value = BitConverter.ToInt16(data, 0);
            return (double)value / 1000;
        }

        public double CalculateOriginalVoltage(double voltage, double measureResistance)
        {
            return Math.Round(voltage / CLAMP_RESISTANCE * (CLAMP_RESISTANCE + measureResistance), 2);
        }
    }
}

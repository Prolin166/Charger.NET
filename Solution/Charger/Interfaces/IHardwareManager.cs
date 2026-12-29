using Charger.Models;

namespace Charger.Interfaces
{
    public interface IHardwareManager
    {
        double MeasureBatteryVoltage(WagoPort address, double measureResisitance);
        void SwitchRelay(WagoPort address, bool state);
        void SwitchLed(bool state, int ledAddress);
        void SetDisplayText(int line, int column, string text);
        bool ReadSensorStatus(int sensorAddress);
        void ClearDisplay();

        /// <summary>Defines one of the 8 custom characters (0 to 7) of the display.</summary>
        void CreateDisplayCharacter(int number, byte[] rows);
        bool WatchdogFault { get; }
        void InitHardwareConnection(string ipaddress, ushort tcpPort, double watchdogSeconds, bool initGpio);
    }
}

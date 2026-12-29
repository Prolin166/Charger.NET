using Charger.Interfaces;
using Charger.Models;
using System;

namespace Charger.Hardware
{
    public class HardwareManager : IHardwareManager
    {
        private readonly IModbusProvider _modbusProvider;
        private readonly IGpioProvider _gpioProvider;
        private readonly IConversionHelper _conversionHelper;

        public bool WatchdogFault => _modbusProvider.WatchdogFault;

        public HardwareManager(IModbusProvider modbusProvider, IGpioProvider gpioProvider, IConversionHelper conversionHelper)
        {
            _modbusProvider = modbusProvider;
            _gpioProvider = gpioProvider;
            _conversionHelper = conversionHelper;
        }

        public void InitHardwareConnection(string ipaddress, ushort tcpPort, double watchdogSeconds, bool initGpio)
        {
            _modbusProvider.InitConnection(ipaddress, tcpPort, watchdogSeconds);
            _gpioProvider.InitGpio(initGpio);
        }

        public double MeasureBatteryVoltage(WagoPort address, double measureResistance)
        {
            var data = _modbusProvider.ReadAnalogInput(address.StartAddress, address.AddressLength);
            Array.Reverse(data);
            var voltage = _conversionHelper.ConvertBytesToVoltage(data);
            return _conversionHelper.CalculateOriginalVoltage(voltage, measureResistance);
        }

        public void SwitchRelay(WagoPort address, bool state) => _modbusProvider.WriteDigitalOutput(address.StartAddress, state);

        public void SwitchLed(bool state, int ledAddress) => _gpioProvider.SwitchGpioPin(ledAddress, state);

        public void SetDisplayText(int line, int column, string text) => _gpioProvider.ShowTextOnDisplay(line, column, text);

        public void ClearDisplay() => _gpioProvider.ClearDisplay();

        public void CreateDisplayCharacter(int number, byte[] rows) => _gpioProvider.CreateDisplayCharacter(number, rows);

        public bool ReadSensorStatus(int sensorAddress) => _gpioProvider.ReadGpioStatus(sensorAddress);
    }
}

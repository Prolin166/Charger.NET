using Charger.Interfaces;
using Iot.Device.CharacterLcd;
using Iot.Device.Pcx857x;
using System;
using System.Collections.Generic;
using System.Device.Gpio;
using System.Device.I2c;

namespace Charger.Hardware.Connection
{
    public class GpioProvider : IGpioProvider
    {
        private const int BUS_ID = 1;
        private const int DEVICE_ADDRESS = 0x27;

        private I2cDevice _i2cDevice;
        private Pcf8574 _gpioDriver;
        private Lcd2004 _lcdDisplay;
        private bool _initGpio;

        // Used by the charging process and by commands from Home Assistant at the same time.
        private readonly object _lock = new object();

        private GpioController _lcdController;
        private GpioController _gpioController;

        // Position on the 40-pin header of the Raspberry Pi, as used in ChargerConfig.xml, to GPIO number.
        private static readonly Dictionary<int, int> GPIO_NUMBERS = new Dictionary<int, int>
        {
            { 3, 2 }, { 5, 3 }, { 7, 4 }, { 8, 14 }, { 10, 15 }, { 11, 17 }, { 12, 18 }, { 13, 27 }, { 15, 22 },
            { 16, 23 }, { 18, 24 }, { 19, 10 }, { 21, 9 }, { 22, 25 }, { 23, 11 }, { 24, 8 }, { 26, 7 }, { 27, 0 },
            { 28, 1 }, { 29, 5 }, { 31, 6 }, { 32, 12 }, { 33, 13 }, { 35, 19 }, { 36, 16 }, { 37, 26 }, { 38, 20 }, { 40, 21 }
        };

        public void InitGpio(bool initGpio)
        {
            _initGpio = initGpio;
            if (_initGpio)
            {
                _i2cDevice = I2cDevice.Create(new I2cConnectionSettings(BUS_ID, DEVICE_ADDRESS));
                _gpioDriver = new Pcf8574(_i2cDevice);
                _lcdController = new GpioController(_gpioDriver);
                _lcdDisplay = CreateLcdPanel();
                _lcdDisplay.BlinkingCursorVisible = false;
                _lcdDisplay.UnderlineCursorVisible = false;
                _gpioController = new GpioController();
            }
        }

        public void ShowTextOnDisplay(int line, int column, string text)
        {
            lock (_lock)
            {
                if (_initGpio)
                {
                    _lcdDisplay.SetCursorPosition(column, line);
                    _lcdDisplay.Write(text);
                }
            }
        }

        public void ClearDisplay()
        {
            lock (_lock)
            {
                if (_initGpio)
                    _lcdDisplay.Clear();
            }
        }

        public void CreateDisplayCharacter(int number, byte[] rows)
        {
            lock (_lock)
            {
                if (_initGpio)
                    _lcdDisplay.CreateCustomCharacter(number, rows);
            }
        }

        public void SwitchGpioPin(int pinNumber, bool status)
        {
            lock (_lock)
            {
                if (_initGpio)
                {
                    var pinStatus = (status) ? PinValue.High : PinValue.Low;
                    _gpioController.Write(OpenPin(pinNumber, PinMode.Output), pinStatus);
                }
            }
        }

        public bool ReadGpioStatus(int pinNumber)
        {
            lock (_lock)
            {
                bool gpioHigh = false;
                if (_initGpio)
                {
                    var pinStatus = _gpioController.Read(OpenPin(pinNumber, PinMode.InputPullDown));
                    gpioHigh = pinStatus == PinValue.High;
                }

                return gpioHigh;
            }
        }

        // Pins stay open, because closing a pin may switch off its output.
        private int OpenPin(int headerPosition, PinMode mode)
        {
            var gpioNumber = GetGpioNumber(headerPosition);
            if (!_gpioController.IsPinOpen(gpioNumber))
                _gpioController.OpenPin(gpioNumber, mode);
            return gpioNumber;
        }

        public static int GetGpioNumber(int headerPosition)
        {
            if (GPIO_NUMBERS.TryGetValue(headerPosition, out var gpioNumber))
                return gpioNumber;
            throw new ArgumentOutOfRangeException(nameof(headerPosition), headerPosition, "This pin of the Raspberry Pi is not a GPIO pin.");
        }

        private Lcd2004 CreateLcdPanel()
        {
            return new Lcd2004(registerSelectPin: 0,
            enablePin: 2,
            dataPins: new int[] { 4, 5, 6, 7 },
            backlightPin: 3,
            backlightBrightness: 0.1f,
            readWritePin: 1,
            controller: _lcdController);
        }
    }
}

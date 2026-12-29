using Charger.Enums;
using Charger.Extensions;
using Charger.Interfaces;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;

namespace Charger.FrontEnd
{
    /// <summary>Shows voltages on the display and the mode with the LEDs.</summary>
    public class ChargerPresenter
    {
        // A longer text would overwrite the beginning of another line.
        private const int DISPLAY_WIDTH = 20;

        private readonly IChargerLogic _chargerLogic;
        private readonly IManagementService _managementService;
        private readonly ILogger<ChargerPresenter> _logger;
        private readonly object _displayLock = new object();
        private readonly Dictionary<BatteryType, MeasurementResultAvailableEventArgs> _hiddenMeasurements = new Dictionary<BatteryType, MeasurementResultAvailableEventArgs>();
        private StartScreen _startScreen;
        private bool _showsCharging;
        private bool _hasFailed;

        public ChargerPresenter(IChargerLogic chargerLogic, IManagementService managementService, ILogger<ChargerPresenter> logger)
        {
            _chargerLogic = chargerLogic;
            _managementService = managementService;
            _logger = logger;
        }

        /// <param name="startScreen">Shown before the first voltages, null for none.</param>
        public void Init(StartScreen startScreen = null)
        {
            _startScreen = startScreen;
            _chargerLogic.ChargingProcessParameterChanged += ShowMode;
            _chargerLogic.MeasurementResultAvailable += ShowMeasurement;

            // In the background, because charging must not wait for the start screen.
            if (startScreen != null)
                _ = Task.Run(ShowStartScreen);
        }

        private async Task ShowStartScreen()
        {
            try
            {
                await _startScreen.Run();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Start screen could not be shown.");
            }

            lock (_displayLock)
            {
                _startScreen = null;
                Show(_managementService.ClearDisplay);
                // A battery is not measured while it is charged, so its line would stay empty.
                foreach (var measurement in _hiddenMeasurements.Values)
                    WriteToDisplay(measurement);
            }
        }

        private void ShowMeasurement(object sender, MeasurementResultAvailableEventArgs e)
        {
            lock (_displayLock)
            {
                if (_startScreen == null)
                {
                    WriteToDisplay(e);
                    return;
                }
                _startScreen.ControllerReady = true;
                _hiddenMeasurements[e.BatteryName] = e;
            }
        }

        private void WriteToDisplay(MeasurementResultAvailableEventArgs e)
        {
            Show(() =>
            {
                if (e.ChargingStatus == StatusType.Charging)
                {
                    // Reported again and again while charging, but clearing the display every time makes it flicker.
                    if (_showsCharging)
                        return;
                    _managementService.ClearDisplay();
                    _managementService.SetDisplayText(1, 0, "       Ladung       ");
                    _showsCharging = true;
                    return;
                }

                // The display has one line for each battery.
                _showsCharging = false;
                var number = (int)e.BatteryName;
                _managementService.SetDisplayText(number - 1, 0, $"Batterie {number}: {GetVoltageText(e.Voltage.voltage)}".PadRight(DISPLAY_WIDTH));
            });
        }

        // Without a battery the voltage is 0.
        private static string GetVoltageText(double voltage) => voltage == 0 ? "fehlt" : voltage + "V";

        private void ShowMode(object sender, PropertyChangedEventArgs e)
        {
            var status = _chargerLogic.ChargingStatus;
            if (e.PropertyName != nameof(IChargerLogic.ChargingStatus) || status == StatusType.None)
                return;

            Show(() =>
            {
                _managementService.SetLedStatus(ControlType.LedBlue, status == StatusType.Observation);
                _managementService.SetLedStatus(ControlType.LedYellow, status == StatusType.Charging);
                _managementService.SetLedStatus(ControlType.LedGreen, status == StatusType.Conservation);
            });
        }

        // A broken display or LED must not stop the charging process.
        private void Show(Action action)
        {
            try
            {
                action();
                _hasFailed = false;
            }
            catch (Exception ex)
            {
                if (!_hasFailed)
                    _logger.LogError(ex, "Display or LEDs do not work.");
                _hasFailed = true;
            }
        }
    }
}

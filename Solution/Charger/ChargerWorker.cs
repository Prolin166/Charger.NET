using Charger.Configuration;
using Charger.Enums;
using Charger.FrontEnd;
using Charger.Interfaces;
using Charger.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Charger
{
    /// <summary>Connects all parts of the charger and starts and stops the charging process.</summary>
    public class ChargerWorker : IHostedService
    {
        private readonly WagoConfig _wagoConfig;
        private readonly GpioConfig _gpioConfig;
        private readonly ChargingConfig _chargingConfig;
        private readonly MqttConfig _mqttConfig;
        private readonly IHardwareManager _hardwareManager;
        private readonly IBatteryService _batteryService;
        private readonly IManagementService _managementService;
        private readonly IChargerLogic _chargerLogic;
        private readonly IMqttConnection _mqttConnection;
        private readonly ISettingsService _settingsService;
        private readonly ILogger<ChargerPresenter> _presenterLogger;

        public ChargerWorker(IOptions<WagoConfig> wagoConfig,
                             IOptions<GpioConfig> gpioConfig,
                             IOptions<ChargingConfig> chargingConfig,
                             IOptions<MqttConfig> mqttConfig,
                             IHardwareManager hardwareManager,
                             IBatteryService batteryService,
                             IManagementService managementService,
                             IChargerLogic chargerLogic,
                             IMqttConnection mqttConnection,
                             ISettingsService settingsService,
                             ILogger<ChargerPresenter> presenterLogger)
        {
            _wagoConfig = wagoConfig.Value;
            _gpioConfig = gpioConfig.Value;
            _chargingConfig = chargingConfig.Value;
            _mqttConfig = mqttConfig.Value;
            _hardwareManager = hardwareManager;
            _batteryService = batteryService;
            _managementService = managementService;
            _chargerLogic = chargerLogic;
            _mqttConnection = mqttConnection;
            _settingsService = settingsService;
            _presenterLogger = presenterLogger;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _hardwareManager.InitHardwareConnection(_wagoConfig.IpAddress, _wagoConfig.Port, _wagoConfig.WatchdogSeconds, _gpioConfig.InitGpio);

            _batteryService.ChargingConfig = _chargingConfig;
            _batteryService.Batteries = new Dictionary<BatteryType, BatteryData>
            {
                { BatteryType.BatteryOne, _wagoConfig.BatteryOne },
                { BatteryType.BatteryTwo, _wagoConfig.BatteryTwo },
                { BatteryType.BatteryThree, _wagoConfig.BatteryThree },
                { BatteryType.BatteryFour, _wagoConfig.BatteryFour }
            };
            _managementService.Controls = new Dictionary<ControlType, ControlData>
            {
                { ControlType.DoorSensor, _gpioConfig.DoorSensor },
                { ControlType.LedBlue, _gpioConfig.LedBlue },
                { ControlType.LedGreen, _gpioConfig.LedGreen },
                { ControlType.LedYellow, _gpioConfig.LedYellow }
            };

            var startScreen = new StartScreen(_managementService);
            _mqttConnection.RepublishRequired += () =>
            {
                startScreen.HomeAssistantReady = true;
                return Task.CompletedTask;
            };

            // First, because the LEDs have to show the mode that the settings restore.
            new ChargerPresenter(_chargerLogic, _managementService, _presenterLogger).Init(startScreen);
            _settingsService.Init();

            var managementConnection = new ManagementConnection(_chargerLogic, _mqttConnection, _mqttConfig);
            var connections = new IConnection[]
            {
                new BatteryConnection(_chargerLogic, _mqttConnection, _mqttConfig),
                new StatusConnection(_chargerLogic, _mqttConnection, _mqttConfig),
                managementConnection
            };
            foreach (var connection in connections)
            {
                connection.Init();
                _mqttConnection.RepublishRequired += connection.PublishAll;
            }

            // Charging does not depend on MQTT: the connection is established in the background.
            _mqttConnection.InitMqttConnection(_mqttConfig.MqttBrokerUsername, _mqttConfig.MqttBrokerPassword, _mqttConfig.MqttBrokerAddress, managementConnection.CommandTopics);
            _chargerLogic.StartProcess();
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _chargerLogic.StopProcess();
            return Task.CompletedTask;
        }
    }
}

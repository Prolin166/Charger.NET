using Charger.Common;
using Charger.Enums;
using Charger.Interfaces;
using Charger.Models.Discoveries;
using MQTTnet;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Charger.FrontEnd
{
    /// <summary>Shows mode and settings in Home Assistant and executes its commands.</summary>
    public class ManagementConnection : HomeAssistantConnection
    {
        private readonly IChargerLogic _chargingLogic;
        private readonly IMqttConnection _mqttConnectionService;
        private readonly SelectDiscovery _chargingStateDiscovery;
        private readonly NumberDiscovery _chargingLimitDiscovery;
        private readonly NumberDiscovery _chargingTimeDiscovery;
        private readonly BinarySensorDiscovery _doorSensorStatusDiscovery;
        private readonly BinarySensorDiscovery _processStatusDiscovery;
        private readonly ConcurrentDictionary<string, string> _lastCommands = new ConcurrentDictionary<string, string>();

        /// <summary>Topics on which Home Assistant sends commands.</summary>
        public IEnumerable<string> CommandTopics => new[] { _chargingStateDiscovery.command_topic, _chargingLimitDiscovery.command_topic, _chargingTimeDiscovery.command_topic };

        public ManagementConnection(IChargerLogic chargingLogic, IMqttConnection mqttConnectionService, IMqttConfig mqttConfig) : base(mqttConnectionService)
        {
            _chargingLogic = chargingLogic;
            _mqttConnectionService = mqttConnectionService;

            _chargingStateDiscovery = SelectDiscovery.GetHomeassistantDiscovery("Ladestatus", mqttConfig.TopicChargingState, mqttConfig.TopicChargingState + "01", new List<string> { "Conservation", "Observation", "Charging" });
            _chargingLimitDiscovery = NumberDiscovery.GetHomeassistantDiscovery("Ladelimit", mqttConfig.TopicChargingLimit, UnitType.V, mqttConfig.TopicChargingLimit + "01", SettingLimits.MIN_CHARGING_LIMIT, SettingLimits.MAX_CHARGING_LIMIT, (float)0.1, DisplayType.Box);
            _chargingTimeDiscovery = NumberDiscovery.GetHomeassistantDiscovery("Ladezeit", mqttConfig.TopicChargingTime, UnitType.s, mqttConfig.TopicChargingTime + "01", SettingLimits.MIN_CHARGING_TIME, SettingLimits.MAX_CHARGING_TIME, 1, DisplayType.Box);
            _doorSensorStatusDiscovery = BinarySensorDiscovery.GetHomeassistantDiscovery("Türstatus", mqttConfig.TopicDoorSensorState, DeviceClassType.Door);
            _processStatusDiscovery = BinarySensorDiscovery.GetHomeassistantDiscovery("Ladeprozess", mqttConfig.TopicProcessState, DeviceClassType.Battery_Charging);

            AddEntity(mqttConfig.TopicChargingState, _chargingStateDiscovery);
            AddEntity(mqttConfig.TopicChargingLimit, _chargingLimitDiscovery);
            AddEntity(mqttConfig.TopicChargingTime, _chargingTimeDiscovery);
            AddEntity(mqttConfig.TopicDoorSensorState, _doorSensorStatusDiscovery);
            AddEntity(mqttConfig.TopicProcessState, _processStatusDiscovery);
        }

        public override void Init()
        {
            _chargingLogic.ChargingProcessParameterChanged += (sender, e) => PublishChangedStates();
            _mqttConnectionService.ApplicationMessageReceivedEventHandler += ExecuteCommand;
        }

        private void ExecuteCommand(object sender, MqttApplicationMessageReceivedEventArgs e)
        {
            var topic = e.ApplicationMessage.Topic;
            var payload = e.ApplicationMessage.ConvertPayloadToString() ?? "";
            var retained = e.ApplicationMessage.Retain;

            // The broker repeats the last command after every reconnect. It has been executed already,
            // and the charger may have changed its state since then (door opened, time limit reached).
            var isFirstCommand = !_lastCommands.TryGetValue(topic, out var lastCommand);
            if (retained && !isFirstCommand && lastCommand == payload)
                return;
            _lastCommands[topic] = payload;

            if (topic == _chargingStateDiscovery.command_topic)
            {
                if (!Enum.TryParse(payload, out StatusType status) || !Enum.IsDefined(typeof(StatusType), status) || status == StatusType.None)
                    return;

                // Never resume unlimited charging from an old command after a restart.
                if (retained && isFirstCommand && status == StatusType.Charging)
                    status = StatusType.Conservation;

                _chargingLogic.ChargingStatus = status;
            }
            else if (topic == _chargingLimitDiscovery.command_topic)
            {
                if (TryParseNumber(payload, out var limit) && SettingLimits.IsValidChargingLimit(limit))
                    _chargingLogic.ChargingLimit = limit;
            }
            else if (topic == _chargingTimeDiscovery.command_topic)
            {
                if (TryParseNumber(payload, out var seconds) && SettingLimits.IsValidChargingTime(seconds))
                    _chargingLogic.TimeToCharge = TimeSpan.FromSeconds(seconds);
            }
        }

        private static bool TryParseNumber(string payload, out double value)
        {
            return double.TryParse(payload, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        protected override IReadOnlyDictionary<string, string> GetCurrentStates()
        {
            return new Dictionary<string, string>
            {
                { _chargingStateDiscovery.state_topic, _chargingLogic.ChargingStatus.ToString() },
                { _chargingTimeDiscovery.state_topic, _chargingLogic.TimeToCharge.TotalSeconds.ToString(CultureInfo.InvariantCulture) },
                { _chargingLimitDiscovery.state_topic, _chargingLogic.ChargingLimit.ToString(CultureInfo.InvariantCulture) },
                { _doorSensorStatusDiscovery.state_topic, _chargingLogic.DoorStatus ? "OFF" : "ON" },
                { _processStatusDiscovery.state_topic, _chargingLogic.ProcessInRunMode ? "ON" : "OFF" }
            };
        }
    }
}

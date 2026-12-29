using Charger.Enums;
using Charger.Extensions;
using Charger.Interfaces;
using Charger.Models.Discoveries;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Charger.FrontEnd
{
    /// <summary>Shows the measured voltages in Home Assistant.</summary>
    public class BatteryConnection : HomeAssistantConnection
    {
        // Measurements vary by 0.01 V, which would only fill the database of Home Assistant.
        private const double NOTICEABLE_CHANGE = 0.015;

        private readonly IChargerLogic _chargingLogic;
        private readonly Dictionary<BatteryType, string> _stateTopics = new Dictionary<BatteryType, string>();
        private readonly ConcurrentDictionary<string, string> _voltages = new ConcurrentDictionary<string, string>();
        private readonly Dictionary<BatteryType, double> _lastVoltages = new Dictionary<BatteryType, double>();

        public BatteryConnection(IChargerLogic chargingLogic, IMqttConnection mqttConnection, IMqttConfig mqttConfig) : base(mqttConnection)
        {
            _chargingLogic = chargingLogic;

            foreach (var (battery, topic) in mqttConfig.GetBatteryTopics())
            {
                var discovery = SensorDiscovery.GetHomeassistantDiscovery($"Batterie {(int)battery} Spannung", topic, DeviceClassType.Voltage, battery, UnitType.V, "{{ value_json.voltage }}");
                AddEntity(topic, discovery);
                _stateTopics.Add(battery, discovery.state_topic);
            }
        }

        public override void Init()
        {
            _chargingLogic.MeasurementResultAvailable += PublishVoltage;
        }

        protected override IReadOnlyDictionary<string, string> GetCurrentStates() => _voltages;

        private void PublishVoltage(object sender, MeasurementResultAvailableEventArgs e)
        {
            // Nothing is measured in charging mode.
            if (e.Voltage == null)
                return;

            if (_lastVoltages.TryGetValue(e.BatteryName, out var last) && Math.Abs(last - e.Voltage.voltage) < NOTICEABLE_CHANGE)
                return;

            _lastVoltages[e.BatteryName] = e.Voltage.voltage;
            _voltages[_stateTopics[e.BatteryName]] = JsonConvert.SerializeObject(e.Voltage);
            PublishChangedStates();
        }
    }
}

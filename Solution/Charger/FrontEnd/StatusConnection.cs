using Charger.Enums;
using Charger.Interfaces;
using Charger.Models.Discoveries;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace Charger.FrontEnd
{
    /// <summary>Shows in Home Assistant what the charger is doing with each battery and whether there is a fault.</summary>
    public class StatusConnection : HomeAssistantConnection
    {
        // Longest state that Home Assistant accepts.
        private const int MAX_STATE_LENGTH = 255;
        private const string FAULT_TOPIC = "binary_sensor/chargerfault";
        private const string FAULT_TEXT_TOPIC = "sensor/chargerfaulttext";

        private readonly IChargerLogic _chargingLogic;
        private readonly IReadOnlyDictionary<BatteryType, string> _batteryTopics;

        public StatusConnection(IChargerLogic chargingLogic, IMqttConnection mqttConnection, IMqttConfig mqttConfig) : base(mqttConnection)
        {
            _chargingLogic = chargingLogic;
            _batteryTopics = mqttConfig.GetBatteryTopics();

            foreach (var battery in _batteryTopics)
            {
                var number = (int)battery.Key;
                AddEntity(StatusTopic(battery.Value), SensorDiscovery.GetTextDiscovery($"Batterie {number} Status", StatusTopic(battery.Value), $"charger_battery{number}_status"));
                AddEntity(LastChargedTopic(battery.Value), SensorDiscovery.GetTextDiscovery($"Batterie {number} Zuletzt geladen", LastChargedTopic(battery.Value), $"charger_battery{number}_last_charged", DeviceClassType.Timestamp));
                AddEntity(RestingVoltageTopic(battery.Value), SensorDiscovery.GetNumberDiscovery($"Batterie {number} Ruhespannung", RestingVoltageTopic(battery.Value), $"charger_battery{number}_resting_voltage", "V", "measurement", DeviceClassType.Voltage));
                AddEntity(VoltageLossTopic(battery.Value), SensorDiscovery.GetNumberDiscovery($"Batterie {number} Spannungsabfall", VoltageLossTopic(battery.Value), $"charger_battery{number}_voltage_loss", "mV/h", "measurement"));
                AddEntity(ChargesTodayTopic(battery.Value), SensorDiscovery.GetNumberDiscovery($"Batterie {number} Ladungen heute", ChargesTodayTopic(battery.Value), $"charger_battery{number}_charges_today", null, "total_increasing"));
                AddEntity(ChargingTimeTodayTopic(battery.Value), SensorDiscovery.GetNumberDiscovery($"Batterie {number} Ladezeit heute", ChargingTimeTodayTopic(battery.Value), $"charger_battery{number}_charging_time_today", "min", "total_increasing", DeviceClassType.Duration));
            }

            var fault = BinarySensorDiscovery.GetHomeassistantDiscovery("Störung", FAULT_TOPIC, DeviceClassType.Problem);
            fault.unique_id = "charger_fault";
            fault.value_template = null;
            AddEntity(FAULT_TOPIC, fault);
            AddEntity(FAULT_TEXT_TOPIC, SensorDiscovery.GetTextDiscovery("Störung Beschreibung", FAULT_TEXT_TOPIC, "charger_fault_text"));
        }

        public override void Init()
        {
            _chargingLogic.ChargingProcessParameterChanged += PublishStatus;
        }

        private void PublishStatus(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(IChargerLogic.BatteryStatus) or nameof(IChargerLogic.ProcessError) or nameof(IChargerLogic.WatchdogFault))
                PublishChangedStates();
        }

        protected override IReadOnlyDictionary<string, string> GetCurrentStates()
        {
            var states = new Dictionary<string, string>();
            var faults = new List<string>();

            var processError = _chargingLogic.ProcessError;
            if (processError != null)
                faults.Add("Laden unterbrochen: " + processError);
            if (_chargingLogic.WatchdogFault)
                faults.Add("Notabschaltung der Wago ist nicht aktiv");

            foreach (var battery in _chargingLogic.BatteryStatus.OrderBy(b => b.Key))
            {
                var topic = _batteryTopics[battery.Key];
                states[StatusTopic(topic) + "/state"] = GetText(battery.Value.State);
                // Without a value the last one, which the broker has retained, stays valid.
                if (battery.Value.LastCharged is DateTimeOffset lastCharged)
                    states[LastChargedTopic(topic) + "/state"] = lastCharged.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
                states[RestingVoltageTopic(topic) + "/state"] = GetText(battery.Value.RestingVoltage);
                states[VoltageLossTopic(topic) + "/state"] = GetText(battery.Value.VoltageLoss);
                states[ChargesTodayTopic(topic) + "/state"] = GetText(battery.Value.ChargesToday);
                states[ChargingTimeTodayTopic(topic) + "/state"] = GetText(battery.Value.ChargingMinutesToday);
                if (battery.Value.WasDeeplyDischarged)
                    faults.Add($"Batterie {(int)battery.Key}: war tiefentladen");
                if (battery.Value.Fault != BatteryFault.None)
                    faults.Add($"Batterie {(int)battery.Key}: {GetText(battery.Value.Fault)}");
            }

            var text = faults.Count == 0 ? "Keine" : string.Join("; ", faults);
            states[FAULT_TOPIC + "/state"] = faults.Count == 0 ? "OFF" : "ON";
            states[FAULT_TEXT_TOPIC + "/state"] = text.Length > MAX_STATE_LENGTH ? text.Substring(0, MAX_STATE_LENGTH) : text;
            return states;
        }

        private static string StatusTopic(string batteryTopic) => batteryTopic.ToLower() + "_status";
        private static string LastChargedTopic(string batteryTopic) => batteryTopic.ToLower() + "_lastcharged";

        private static string RestingVoltageTopic(string batteryTopic) => batteryTopic.ToLower() + "_restingvoltage";
        private static string VoltageLossTopic(string batteryTopic) => batteryTopic.ToLower() + "_voltageloss";
        private static string ChargesTodayTopic(string batteryTopic) => batteryTopic.ToLower() + "_chargestoday";
        private static string ChargingTimeTodayTopic(string batteryTopic) => batteryTopic.ToLower() + "_chargingtimetoday";

        // Home Assistant shows "None" as unknown.
        private static string GetText(double? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "None";

        private static string GetText(BatteryState state) => state switch
        {
            BatteryState.NotConnected => "Nicht angeschlossen",
            BatteryState.Ready => "Bereit",
            BatteryState.Charging => "Lädt",
            BatteryState.Resting => "Ruhepause",
            BatteryState.Full => "Voll",
            BatteryState.Fault => "Störung",
            _ => "Unbekannt"
        };

        private static string GetText(BatteryFault fault) => fault switch
        {
            BatteryFault.VoltageTooHigh => "Spannung zu hoch",
            BatteryFault.VoltageUnstable => "Spannung schwankt stark",
            BatteryFault.LimitNotReached => "Ladelimit wird nicht erreicht",
            _ => "Keine"
        };
    }
}

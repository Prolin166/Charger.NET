using Newtonsoft.Json;
using Charger.Enums;

namespace Charger.Models.Discoveries
{
    public class SensorDiscovery : Discovery
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string device_class { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string unit_of_measurement { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string value_template { get; set; }

        /// <summary>Home Assistant only keeps long-term statistics if this is set.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string state_class { get; set; }

        public static SensorDiscovery GetHomeassistantDiscovery(string name, string basetopic, DeviceClassType deviceClassType, BatteryType battery, UnitType unitType, string valuetemplate)
        {
            basetopic = basetopic.ToLower();
            return new SensorDiscovery
            {
                name = name,
                device_class = deviceClassType.ToString().ToLower(),
                state_topic = $"{basetopic}/state",
                unit_of_measurement = unitType.ToString(),
                value_template = valuetemplate.ToLower(),
                state_class = "measurement",
                unique_id = deviceClassType.ToString().ToLower() + (int)battery,
                availability = new Availability(),
                retain = true,
                device = new Device()
            };
        }

        public static SensorDiscovery GetNumberDiscovery(string name, string basetopic, string uniqueId, string unit, string stateClass, DeviceClassType deviceClassType = DeviceClassType.None)
        {
            var discovery = GetTextDiscovery(name, basetopic, uniqueId, deviceClassType);
            discovery.unit_of_measurement = unit;
            discovery.state_class = stateClass;
            return discovery;
        }

        public static SensorDiscovery GetTextDiscovery(string name, string basetopic, string uniqueId, DeviceClassType deviceClassType = DeviceClassType.None)
        {
            basetopic = basetopic.ToLower();
            return new SensorDiscovery
            {
                name = name,
                device_class = deviceClassType == DeviceClassType.None ? null : deviceClassType.ToString().ToLower(),
                state_topic = $"{basetopic}/state",
                unique_id = uniqueId,
                availability = new Availability(),
                retain = true,
                device = new Device()
            };
        }
    }
}

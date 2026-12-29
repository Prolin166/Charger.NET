namespace Charger.Models
{
    public class Availability
    {
        // One topic for all entities, because MQTT allows only one last will per connection.
        public const string CHARGER_TOPIC = "charger/availability";
        public const string ONLINE = "online";
        public const string OFFLINE = "offline";

        public string topic { get; set; } = CHARGER_TOPIC;
    }
}

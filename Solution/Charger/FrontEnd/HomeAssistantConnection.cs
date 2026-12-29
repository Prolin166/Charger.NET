using Charger.Interfaces;
using Charger.Models.Discoveries;
using Newtonsoft.Json;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Charger.FrontEnd
{
    /// <summary>Publishes a group of entities and their states to Home Assistant.</summary>
    public abstract class HomeAssistantConnection : IConnection
    {
        private readonly IMqttConnection _mqttConnection;
        private readonly Dictionary<string, Discovery> _discoveries = new Dictionary<string, Discovery>();
        private readonly ConcurrentDictionary<string, string> _publishedStates = new ConcurrentDictionary<string, string>();

        protected HomeAssistantConnection(IMqttConnection mqttConnection)
        {
            _mqttConnection = mqttConnection;
        }

        public abstract void Init();

        /// <summary>Current state of every entity by topic. Entities without a known state are left out.</summary>
        protected abstract IReadOnlyDictionary<string, string> GetCurrentStates();

        protected void AddEntity(string topic, Discovery discovery)
        {
            _discoveries.Add(topic, discovery);
        }

        protected void PublishChangedStates()
        {
            foreach (var state in GetCurrentStates())
            {
                if (_publishedStates.TryGetValue(state.Key, out var last) && last == state.Value)
                    continue;

                _publishedStates[state.Key] = state.Value;
                // Not awaited: a slow connection must not stop the charging process.
                _mqttConnection.PublishMessage(state.Key, state.Value);
            }
        }

        public async Task PublishAll()
        {
            foreach (var discovery in _discoveries)
                await _mqttConnection.PublishMessage($"homeassistant/{discovery.Key}/config", JsonConvert.SerializeObject(discovery.Value));

            foreach (var state in GetCurrentStates())
            {
                _publishedStates[state.Key] = state.Value;
                await _mqttConnection.PublishMessage(state.Key, state.Value);
            }
        }
    }
}

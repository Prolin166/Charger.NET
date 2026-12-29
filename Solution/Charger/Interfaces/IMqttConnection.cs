using MQTTnet;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Charger.Interfaces
{
    public interface IMqttConnection
    {
        event EventHandler<MqttApplicationMessageReceivedEventArgs> ApplicationMessageReceivedEventHandler;

        /// <summary>
        /// Called after every (re)connect and after every start of Home Assistant.
        /// Everything Home Assistant needs has to be published again here.
        /// </summary>
        event Func<Task> RepublishRequired;

        /// <summary>Starts connecting in the background and keeps the connection alive.</summary>
        void InitMqttConnection(string username, string password, string brokerIpAddress, IEnumerable<string> topics, int port = 1883, TimeSpan? reconnectDelay = null);

        /// <summary>Never throws: without a connection the message is dropped, because everything is republished after a reconnect.</summary>
        Task PublishMessage(string topic, string value);
    }
}

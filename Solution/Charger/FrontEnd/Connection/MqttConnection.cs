using Charger.Interfaces;
using Charger.Models;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Formatter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Charger.FrontEnd.Connection
{
    public class MqttConnection : IMqttConnection
    {
        private const string HOMEASSISTANT_STATUS_TOPIC = "homeassistant/status";
        private static readonly TimeSpan OPERATION_TIMEOUT = TimeSpan.FromSeconds(10);

        private readonly ILogger<MqttConnection> _logger;
        private readonly SemaphoreSlim _republishLock = new SemaphoreSlim(1, 1);
        private MqttClientOptions _mqttClientOptions;
        private MqttClientFactory _mqttFactory;
        private IMqttClient _mqttClient;
        private List<string> _topics;
        private TimeSpan _reconnectDelay;

        public event EventHandler<MqttApplicationMessageReceivedEventArgs> ApplicationMessageReceivedEventHandler;
        public event Func<Task> RepublishRequired;

        public MqttConnection(ILogger<MqttConnection> logger)
        {
            _logger = logger;
        }

        public void InitMqttConnection(string username, string password, string brokerIpAddress, IEnumerable<string> topics, int port = 1883, TimeSpan? reconnectDelay = null)
        {
            _topics = topics.Append(HOMEASSISTANT_STATUS_TOPIC).ToList();
            _reconnectDelay = reconnectDelay ?? TimeSpan.FromSeconds(5);

            // The broker itself publishes "offline" as soon as the charger is gone.
            _mqttClientOptions = new MqttClientOptionsBuilder()
                .WithCredentials(username, password)
                .WithTcpServer(brokerIpAddress, port)
                .WithProtocolVersion(MqttProtocolVersion.V311)
                .WithTimeout(OPERATION_TIMEOUT)
                .WithWillTopic(Availability.CHARGER_TOPIC)
                .WithWillPayload(Availability.OFFLINE)
                .WithWillRetain(true)
                .Build();

            _mqttFactory = new MqttClientFactory();
            _mqttClient = _mqttFactory.CreateMqttClient();
            _mqttClient.ApplicationMessageReceivedAsync += HandleMessage;

            _ = Task.Run(KeepConnected);
        }

        public async Task PublishMessage(string topic, string value)
        {
            if (_mqttClient == null || !_mqttClient.IsConnected)
                return;

            var applicationMessage = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(value)
                .WithRetainFlag(true)
                .Build();

            try
            {
                using var timeout = new CancellationTokenSource(OPERATION_TIMEOUT);
                await _mqttClient.PublishAsync(applicationMessage, timeout.Token);
            }
            catch (Exception ex)
            {
                // A lost connection must never stop the charging process.
                _logger.LogWarning(ex, "MQTT message for {Topic} could not be published.", topic);
            }
        }

        private async Task KeepConnected()
        {
            var failureLogged = false;
            while (true)
            {
                if (!_mqttClient.IsConnected)
                {
                    try
                    {
                        using var timeout = new CancellationTokenSource(OPERATION_TIMEOUT);
                        await _mqttClient.ConnectAsync(_mqttClientOptions, timeout.Token);
                        await Subscribe(timeout.Token);
                        _logger.LogWarning("MQTT connected.");
                        failureLogged = false;
                        await Republish();
                    }
                    catch (Exception ex)
                    {
                        if (!failureLogged)
                            _logger.LogWarning(ex, "MQTT connection failed, retrying every {Seconds} s.", _reconnectDelay.TotalSeconds);
                        failureLogged = true;
                        await DisconnectAfterFailure();
                    }
                }

                await Task.Delay(_reconnectDelay);
            }
        }

        private async Task Subscribe(CancellationToken cancellationToken)
        {
            var subscribeOptions = _mqttFactory.CreateSubscribeOptionsBuilder();
            foreach (var topic in _topics)
            {
                subscribeOptions.WithTopicFilter(new MqttTopicFilterBuilder().WithTopic(topic));
            }
            await _mqttClient.SubscribeAsync(subscribeOptions.Build(), cancellationToken);
        }

        // Connected but not subscribed would look healthy and never receive a command, so start over.
        private async Task DisconnectAfterFailure()
        {
            try
            {
                if (_mqttClient.IsConnected)
                    await _mqttClient.DisconnectAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "MQTT disconnect failed.");
            }
        }

        private async Task Republish()
        {
            await _republishLock.WaitAsync();
            try
            {
                var handlers = RepublishRequired;
                if (handlers != null)
                {
                    foreach (var handler in handlers.GetInvocationList().Cast<Func<Task>>())
                        await handler();
                }
                await PublishMessage(Availability.CHARGER_TOPIC, Availability.ONLINE);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Republishing to Home Assistant failed.");
            }
            finally
            {
                _republishLock.Release();
            }
        }

        private Task HandleMessage(MqttApplicationMessageReceivedEventArgs arg)
        {
            if (arg.ApplicationMessage.Topic == HOMEASSISTANT_STATUS_TOPIC)
            {
                // Retained means an old status; everything has just been published on connect anyway.
                if (!arg.ApplicationMessage.Retain && arg.ApplicationMessage.ConvertPayloadToString() == "online")
                    _ = Task.Run(Republish);
                return Task.CompletedTask;
            }

            try
            {
                ApplicationMessageReceivedEventHandler?.Invoke(this, arg);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Command {Topic} could not be executed.", arg.ApplicationMessage.Topic);
            }
            return Task.CompletedTask;
        }
    }
}

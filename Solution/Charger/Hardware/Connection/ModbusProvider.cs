using Charger.Interfaces;
using Microsoft.Extensions.Logging;
using ModbusTCP;
using System;
using System.IO;
using System.Net.Sockets;

namespace Charger.Hardware.Connection
{
    public class ModbusProvider : IModbusProvider
    {
        private const byte UNIT_IDENTIFIER = 0x01;
        private static readonly TimeSpan CONNECT_TIMEOUT = TimeSpan.FromSeconds(2);

        // Registers and values from the manual of the WAGO 750-352, chapter "Watchdog-Register".
        private const ushort WATCHDOG_TIMEOUT = 0x1000;
        private const ushort WATCHDOG_FUNCTION_MASK = 0x1001;
        private const ushort WATCHDOG_TRIGGER = 0x1003;
        private const ushort WATCHDOG_STATUS = 0x1006;
        private const ushort WATCHDOG_STOP = 0x1008;
        private const ushort STOP_VALUE = 0xAA55;
        private const ushort ALL_FUNCTIONS = 0xFFFF;
        private const ushort STATUS_RUNNING = 0x0001;

        private readonly ILogger<ModbusProvider> _logger;
        private Master _modbusMaster;
        private ushort _requestId;
        private ushort _watchdogTimeout;
        private ushort _watchdogTrigger;
        private bool _errorReported;

        public string IpAddress { get; set; }
        public ushort TcpPort { get; set; }
        public bool WatchdogFault { get; private set; }

        public ModbusProvider(ILogger<ModbusProvider> logger)
        {
            _logger = logger;
        }

        public void InitConnection(string ipAddress, ushort tcpPort, double watchdogSeconds)
        {
            IpAddress = ipAddress;
            TcpPort = tcpPort;
            // The controller counts in steps of 100 ms.
            _watchdogTimeout = (ushort)Math.Clamp(watchdogSeconds * 10, 0, ushort.MaxValue);
            // Connected by the first request, so the charger also starts while the controller is not reachable yet.
        }

        private void Connect()
        {
            // The library waits for minutes if the controller is not reachable.
            using (var probe = new TcpClient())
            {
                if (!probe.ConnectAsync(IpAddress, TcpPort).Wait(CONNECT_TIMEOUT))
                    throw new TimeoutException($"Controller {IpAddress}:{TcpPort} is not reachable.");
            }

            var master = new Master(IpAddress, TcpPort);
            master.timeout = 2000;
            master.OnException += ReportError;
            _modbusMaster = master;
            StartWatchdog();
        }

        /// <summary>
        /// The controller switches off all outputs by itself if it receives no request for this time.
        /// After that it rejects all requests until the watchdog is started again, which happens by reconnecting.
        /// </summary>
        private void StartWatchdog()
        {
            if (_watchdogTimeout == 0)
                return;

            // The controller only accepts a value that differs from the previous one.
            _watchdogTrigger = (ushort)(_watchdogTrigger == 1 ? 2 : 1);
            var isRunning = WriteRegister(WATCHDOG_STOP, STOP_VALUE)
                && WriteRegister(WATCHDOG_TIMEOUT, _watchdogTimeout)
                && WriteRegister(WATCHDOG_FUNCTION_MASK, ALL_FUNCTIONS)
                && WriteRegister(WATCHDOG_TRIGGER, (ushort)(_watchdogTrigger + 2))
                && WriteRegister(WATCHDOG_TRIGGER, _watchdogTrigger)
                && ReadRegister(WATCHDOG_STATUS) == STATUS_RUNNING;

            if (isRunning && WatchdogFault)
                _logger.LogWarning("Watchdog of the controller is running again.");
            else if (!isRunning && !WatchdogFault)
                _logger.LogWarning("Watchdog of the controller could not be started. The relays stay on if the connection is lost while charging.");
            WatchdogFault = !isRunning;
        }

        private bool WriteRegister(ushort address, ushort value)
        {
            return TryExecute(master =>
            {
                var result = new byte[2];
                master.WriteSingleRegister(++_requestId, UNIT_IDENTIFIER, address, new[] { (byte)(value >> 8), (byte)value }, ref result);
                return result;
            }, out _);
        }

        private int? ReadRegister(ushort address)
        {
            var success = TryExecute(master =>
            {
                var data = new byte[2];
                master.ReadHoldingRegister(++_requestId, UNIT_IDENTIFIER, address, 1, ref data);
                return data;
            }, out var result);
            return success && result.Length >= 2 ? result[0] << 8 | result[1] : null;
        }

        // The library neither throws nor reconnects, it only reports errors by event.
        private byte[] Execute(Func<Master, byte[]> operation)
        {
            if (TryExecute(operation, out var result))
                return result;

            try
            {
                _modbusMaster?.disconnect();
            }
            catch (Exception)
            {
                // The old connection is broken anyway.
            }
            Connect();

            if (TryExecute(operation, out result))
                return result;

            throw new IOException($"Modbus request to {IpAddress}:{TcpPort} failed.");
        }

        private bool TryExecute(Func<Master, byte[]> operation, out byte[] result)
        {
            _errorReported = false;
            result = null;
            if (_modbusMaster == null)
                return false;

            try
            {
                result = operation(_modbusMaster);
            }
            catch (Exception)
            {
                result = null;
            }
            return result != null && !_errorReported;
        }

        private void ReportError(ushort id, byte unit, byte function, byte exception)
        {
            _errorReported = true;
        }

        public byte[] ReadAnalogInput(ushort startAddress, ushort numInputs)
        {
            return Execute(master =>
            {
                var data = new byte[2];
                master.ReadInputRegister(++_requestId, UNIT_IDENTIFIER, startAddress, numInputs, ref data);
                return data;
            });
        }

        public void WriteDigitalOutput(ushort startAddress, bool value)
        {
            Execute(master =>
            {
                var result = new byte[2];
                master.WriteSingleCoils(++_requestId, UNIT_IDENTIFIER, startAddress, value, ref result);
                return result;
            });
        }
    }
}

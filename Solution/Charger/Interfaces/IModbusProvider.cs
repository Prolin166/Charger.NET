namespace Charger.Interfaces
{
    public interface IModbusProvider
    {
        string IpAddress { get; }
        ushort TcpPort { get; }

        /// <summary>True if the controller would not switch off the relays by itself after a lost connection.</summary>
        bool WatchdogFault { get; }

        void InitConnection(string ipAddress, ushort tcpPort, double watchdogSeconds);
        byte[] ReadAnalogInput(ushort startAddress, ushort numInputs);
        void WriteDigitalOutput(ushort startAddress, bool value);
    }
}
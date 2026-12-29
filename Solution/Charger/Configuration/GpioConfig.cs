using Charger.Models;

namespace Charger.Configuration
{
    public class GpioConfig
    {
        public bool InitGpio { get; set; }
        public ControlData DoorSensor { get; set; }
        public ControlData LedGreen { get; set; }
        public ControlData LedYellow { get; set; }
        public ControlData LedBlue { get; set; }
    }
}

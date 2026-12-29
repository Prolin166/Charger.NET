namespace Charger.Interfaces
{
    public interface IGpioProvider
    {
        void InitGpio(bool initGpio);
        void ShowTextOnDisplay(int line, int column, string text);
        void ClearDisplay();

        /// <summary>Defines one of the 8 custom characters (0 to 7) of the display.</summary>
        void CreateDisplayCharacter(int number, byte[] rows);
        void SwitchGpioPin(int pinNumber, bool status);
        bool ReadGpioStatus(int pinNumber);
    }
}

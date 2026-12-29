using Charger.Hardware.Connection;
using System;
using System.Linq;
using Xunit;

namespace Charger.Tests
{
    public class GpioProviderTests
    {
        // Read from System.Device.Gpio 2.2.0, which converted the numbers itself.
        private const string OLD_LIBRARY = "3>2 5>3 7>4 8>14 10>15 11>17 12>18 13>27 15>22 16>23 18>24 19>10 21>9 22>25 23>11 24>8 26>7 27>0 28>1 29>5 31>6 32>12 33>13 35>19 36>16 37>26 38>20 40>21";

        [Fact]
        public void Pins_are_the_same_as_in_the_old_library()
        {
            foreach (var pin in OLD_LIBRARY.Split(' ').Select(p => p.Split('>').Select(int.Parse).ToArray()))
                Assert.Equal(pin[1], GpioProvider.GetGpioNumber(pin[0]));
        }

        [Fact]
        public void Power_pin_is_rejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => GpioProvider.GetGpioNumber(1));
        }
    }
}

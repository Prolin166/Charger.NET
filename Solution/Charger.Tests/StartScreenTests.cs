using Charger.Enums;
using Charger.FrontEnd;
using Charger.Logic;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Charger.Tests
{
    public class StartScreenTests : IDisposable
    {
        private readonly FakeBatteryService _batteries = new FakeBatteryService();
        private readonly FakeManagementService _management = new FakeManagementService();
        private readonly ChargerLogic _logic;
        private readonly StartScreen _startScreen;

        public StartScreenTests()
        {
            _logic = new ChargerLogic(_batteries, _management, NullLogger<ChargerLogic>.Instance)
            {
                ChargingLimit = 13.6,
                TimeToCharge = TimeSpan.FromMinutes(1)
            };
            _startScreen = new StartScreen(_management)
            {
                Duration = TimeSpan.FromMilliseconds(500),
                Timeout = TimeSpan.FromSeconds(2),
                ResultTime = TimeSpan.FromMilliseconds(100)
            };
        }

        public void Dispose() => _logic.StopProcess();

        private void Start()
        {
            new ChargerPresenter(_logic, _management, NullLogger<ChargerPresenter>.Instance).Init(_startScreen);
            _logic.ChargingStatus = StatusType.Conservation;
            _logic.StartProcess();
        }

        private bool Shows(string text) => _management.DisplayTexts.Any(t => t.Contains(text));

        [Fact]
        public async Task Charging_does_not_wait_and_voltages_follow_the_start_screen()
        {
            _startScreen.HomeAssistantReady = true;
            Start();

            await Eventually.True(() => _batteries.AnyRelayOn, "charging waits for the start screen");
            Assert.False(Shows("Batterie"));

            // Both batteries are being charged and not measured again, their lines must be shown nevertheless.
            await Eventually.True(() => Shows("Batterie 1") && Shows("Batterie 2"), "voltages are missing");
            Assert.True(Shows("BEREIT"));
            Assert.All(_management.DisplayTexts, text => Assert.Equal(20, text.Length));
        }

        [Fact]
        public async Task Start_screen_ends_without_home_assistant()
        {
            Start();
            await Eventually.True(() => Shows("Batterie 1"), "start screen did not end");
            Assert.True(Shows("Home Assistant fehlt"));
            Assert.False(Shows("BEREIT"));
        }

        [Fact]
        public async Task Broken_display_does_not_stop_charging()
        {
            _management.FailDisplay = true;
            Start();
            await Eventually.True(() => _batteries.AnyRelayOn, "charging did not start");
            await Task.Delay(500);
            Assert.Null(_logic.ProcessError);

            _management.FailDisplay = false;
            _logic.ChargingStatus = StatusType.Observation;
            await Eventually.True(() => Shows("Batterie 1"), "display did not recover");
        }
    }
}

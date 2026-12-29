using Charger.Enums;
using Charger.Logic;
using Charger.Services;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.IO;
using Xunit;

namespace Charger.Tests
{
    public class SettingsServiceTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "charger-" + Guid.NewGuid());
        private string FilePath => Path.Combine(_directory, "data", "ChargerSettings.json");

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        /// <summary>A new instance, as after a restart of the charger.</summary>
        private ChargerLogic Start()
        {
            var logic = new ChargerLogic(new FakeBatteryService(), new FakeManagementService(), NullLogger<ChargerLogic>.Instance);
            new SettingsService(logic, NullLogger<SettingsService>.Instance) { FilePath = FilePath }.Init();
            return logic;
        }

        [Theory]
        [InlineData(StatusType.Conservation, StatusType.Conservation)]
        [InlineData(StatusType.Observation, StatusType.Observation)]
        [InlineData(StatusType.Charging, StatusType.Conservation)]
        public void Settings_are_restored_after_restart(StatusType mode, StatusType expected)
        {
            var logic = Start();
            logic.ChargingLimit = 13.6;
            logic.TimeToCharge = TimeSpan.FromSeconds(90);
            logic.ChargingStatus = mode;

            var restarted = Start();

            Assert.Equal(expected, restarted.ChargingStatus);
            Assert.Equal(13.6, restarted.ChargingLimit);
            Assert.Equal(TimeSpan.FromSeconds(90), restarted.TimeToCharge);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("{ broken")]
        [InlineData("{ \"Mode\": \"Charging\", \"ChargingLimit\": 13.6, \"ChargingSeconds\": 90 }")]
        [InlineData("{ \"Mode\": \"Conservation\", \"ChargingLimit\": 99, \"ChargingSeconds\": 90 }")]
        [InlineData("{ \"Mode\": \"Conservation\", \"ChargingLimit\": 13.6, \"ChargingSeconds\": 0 }")]
        public void Missing_or_invalid_settings_are_ignored(string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            if (content != null)
                File.WriteAllText(FilePath, content);

            var logic = Start();

            Assert.Equal(StatusType.Observation, logic.ChargingStatus);
            Assert.Equal(8.8, logic.ChargingLimit);
            Assert.Equal(TimeSpan.FromSeconds(30), logic.TimeToCharge);
        }
    }
}

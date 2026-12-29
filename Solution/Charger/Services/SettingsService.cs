using Charger.Common;
using Charger.Enums;
using Charger.Interfaces;
using Charger.Models;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.IO;

namespace Charger.Services
{
    public class SettingsService : ISettingsService
    {
        private static readonly JsonConverter ENUM_AS_TEXT = new StringEnumConverter();

        private readonly IChargerLogic _chargerLogic;
        private readonly ILogger<SettingsService> _logger;
        private readonly object _lock = new object();
        private string _saved;
        private bool _hasFailed;

        public string FilePath { get; set; } = Path.Combine(AppContext.BaseDirectory, "data", "ChargerSettings.json");

        public SettingsService(IChargerLogic chargerLogic, ILogger<SettingsService> logger)
        {
            _chargerLogic = chargerLogic;
            _logger = logger;
        }

        public void Init()
        {
            var settings = Load();
            if (settings != null)
            {
                _chargerLogic.ChargingLimit = settings.ChargingLimit;
                _chargerLogic.TimeToCharge = TimeSpan.FromSeconds(settings.ChargingSeconds);
            }
            // Also without saved settings, because the LEDs show the mode only when it is set.
            _chargerLogic.ChargingStatus = settings?.Mode ?? _chargerLogic.ChargingStatus;

            _chargerLogic.ChargingProcessParameterChanged += (sender, e) => Save();
        }

        private ChargerSettings Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return null;

                var settings = JsonConvert.DeserializeObject<ChargerSettings>(File.ReadAllText(FilePath), ENUM_AS_TEXT);
                if (settings != null
                    && settings.Mode is (StatusType.Conservation or StatusType.Observation)
                    && SettingLimits.IsValidChargingLimit(settings.ChargingLimit)
                    && SettingLimits.IsValidChargingTime(settings.ChargingSeconds))
                    return settings;

                _logger.LogWarning("Saved settings are not valid and are ignored.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Saved settings could not be read and are ignored.");
            }
            return null;
        }

        private void Save()
        {
            lock (_lock)
            {
                var json = JsonConvert.SerializeObject(new ChargerSettings
                {
                    Mode = _chargerLogic.ModeAfterRestart,
                    ChargingLimit = _chargerLogic.ChargingLimit,
                    ChargingSeconds = _chargerLogic.TimeToCharge.TotalSeconds
                }, Formatting.Indented, ENUM_AS_TEXT);
                if (json == _saved)
                    return;

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    // Replaced in one step, so that a power failure cannot leave half a file.
                    File.WriteAllText(FilePath + ".tmp", json);
                    File.Move(FilePath + ".tmp", FilePath, true);
                    _saved = json;
                    _hasFailed = false;
                }
                catch (Exception ex)
                {
                    // Charging is more important than remembering the settings.
                    if (!_hasFailed)
                        _logger.LogError(ex, "Settings could not be saved.");
                    _hasFailed = true;
                }
            }
        }
    }
}

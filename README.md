# Charger

Software for a battery charger, built as a rack for three 12 V motorcycle batteries inside and one connector outside for a bigger battery, e.g. a car battery.
It keeps all batteries on a healthy voltage level, for example during the winter.

## Modes

| Mode | Function |
|---|---|
| Observation | Measures the voltage of the connected batteries |
| Conservation | Keeps the batteries full, see below |
| Charging | Charges all batteries in turn with 14.1 V, ends after `MaxChargingMinutes` and continues with Conservation |

Conservation works in two phases, made for lead-acid batteries:

1. A battery below the limit is charged for the charging time, rests and is measured again. After it has reached the limit, it is topped up this way for `TopUpHours`.
2. Then it is full and left alone until its voltage falls below `RechargeVoltage`.

All batteries share one power supply, so only one of them is charged at a time. Otherwise a full battery would discharge into an empty one.

The voltages are shown on the display and in Home Assistant.
An open door stops charging. 5 seconds after closing it the charger continues with Conservation.

## Technologies

- .NET 10
- Raspberry Pi: runs the program and controls display, LEDs and door sensor
- WAGO 750-352: measures the voltages and switches the relays (Modbus TCP)
- MQTT: connection to Home Assistant, all entities are created by MQTT discovery

The charger reconnects to the MQTT broker automatically and publishes all entities again after a restart of the broker or Home Assistant. Charging does not depend on this connection.

## Configuration

`Config/ChargerConfig.xml` contains all settings of the charger. Only addresses, user name and password are replaced by placeholders (`xX...Xx`), because this repository is public.
On the Raspberry Pi the file belongs to `/home/pi/Charger/config/`. `InitGpio` must be `true` there, `false` is for a computer without display and LEDs.

These values are optional:

| Value | Default | Function |
|---|---|---|
| `MaxChargingMinutes` | 75 | Longest time in the mode Charging |
| `MaxPlausibleVoltage` | 16 V | A battery with a higher voltage is not charged |
| `MaxVoltageDeviation` | 0.5 V | A battery is not charged if directly following measurements differ more |
| `RestSeconds` | 45 | Waiting time between charging and measuring in Conservation |
| `MaxHoursWithoutLimit` | 12 | Conservation stops charging a battery that does not reach the limit within this charging time |
| `RechargeVoltage` | 12.8 V | A full battery is charged again below this voltage |
| `TopUpHours` | 12 | A battery is full after it has been kept at the limit for this time |
| `DeepDischargeVoltage` | 10.5 V | A battery below this voltage is reported as a fault, but charged |
| `RestingVoltageMinutes` | 60 | The resting voltage is measured after this time without charging |
| `WatchdogSeconds` | 10 | The WAGO controller switches off all outputs after this time without a request, 0 = off |

Mode, limit and charging time are changed in Home Assistant. They are saved in `data/ChargerSettings.json` and restored after a restart, Charging as Conservation.
The charge level and the values of the current day are not saved, so after a restart all batteries are topped up once.

## Deployment

Requirements on the computer: Windows with the .NET 10 SDK and SSH access to the Raspberry Pi with a key.
Requirements on the Raspberry Pi: 64-bit Raspberry Pi OS, user `pi`, I2C enabled with `sudo raspi-config`. .NET is included in the package.

```
Deploy\deploy.cmd -Target pi@<address>
```

The target is remembered, after that `Deploy\deploy.cmd` is sufficient. The script

1. copies the configuration of the Raspberry Pi to `Deploy/local` (contains passwords, is never committed),
2. runs all tests and builds the program,
3. saves the installed version in `/home/pi/Charger-backups` (the newest 5 are kept),
4. installs and starts the new version, configuration and settings are kept,
5. restores the previous version if the new one does not connect to Home Assistant within 30 seconds.

For a new Raspberry Pi, fill in the placeholders in a copy of the configuration and save it as `Deploy/local/ChargerConfig.xml` first.

## Tests

The tests need no hardware:

```
dotnet test Solution/Charger.sln
```

## License

MIT, see [LICENSE](LICENSE). The library `Lib/ModbusTCP.dll` is from another author and not covered by it.

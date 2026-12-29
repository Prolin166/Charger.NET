using Charger.Enums;
using Charger.Extensions;
using Charger.Interfaces;
using Charger.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Charger.Logic
{
    /// <summary>
    /// Runs the charging process in its own thread and controls the relays depending on the mode.
    /// All relays are switched off when the mode changes, the door is opened, an error occurs or the program ends.
    /// </summary>
    public class ChargerLogic : IChargerLogic
    {
        private const int PAUSE_MS = 200;
        private static readonly TimeSpan STOP_TIMEOUT = TimeSpan.FromSeconds(15);

        private readonly IBatteryService _batteryService;
        private readonly IManagementService _managementService;
        private readonly ILogger<ChargerLogic> _logger;

        private Task _process;
        private CancellationTokenSource _cancellationTokenSource;
        private CancellationToken _cancellationToken;

        private readonly Dictionary<BatteryType, BatteryProcess> _batteryProcesses = new Dictionary<BatteryType, BatteryProcess>();
        private readonly ConcurrentDictionary<BatteryType, BatteryStatus> _batteryStatus = new ConcurrentDictionary<BatteryType, BatteryStatus>();
        private readonly Stopwatch _chargingDuration = new Stopwatch();
        private readonly Stopwatch _doorClosed = new Stopwatch();

        // The mode is changed by the charging process and by commands from Home Assistant.
        private readonly object _statusLock = new object();
        private StatusType _chargingStatus = StatusType.Observation;
        private bool _resumeAfterDoorClosed;

        private double _chargingLimit = 8.8;
        private TimeSpan _timeToCharge = TimeSpan.FromSeconds(30);
        private bool _doorStatus;
        private bool _processInRunMode;
        private string _processError;
        private bool _watchdogFault;

        public event EventHandler<MeasurementResultAvailableEventArgs> MeasurementResultAvailable;
        public event PropertyChangedEventHandler ChargingProcessParameterChanged;

        public StatusType ChargingStatus
        {
            get => _chargingStatus;
            set => SetStatus(value, resumeAfterDoorClosed: false);
        }

        public StatusType ModeAfterRestart
        {
            get
            {
                lock (_statusLock)
                    return _resumeAfterDoorClosed || _chargingStatus == StatusType.Charging ? StatusType.Conservation : _chargingStatus;
            }
        }

        public double ChargingLimit
        {
            get => _chargingLimit;
            set
            {
                _chargingLimit = value;
                OnPropertyChanged();
            }
        }

        public TimeSpan TimeToCharge
        {
            get => _timeToCharge;
            set
            {
                _timeToCharge = value;
                OnPropertyChanged();
            }
        }

        public bool DoorStatus
        {
            get => _doorStatus;
            private set
            {
                _doorStatus = value;
                OnPropertyChanged();
            }
        }

        public bool ProcessInRunMode
        {
            get => _processInRunMode;
            private set
            {
                _processInRunMode = value;
                OnPropertyChanged();
            }
        }

        public string ProcessError
        {
            get => _processError;
            private set
            {
                if (_processError == value)
                    return;
                _processError = value;
                OnPropertyChanged();
            }
        }

        public bool WatchdogFault
        {
            get => _watchdogFault;
            private set
            {
                if (_watchdogFault == value)
                    return;
                _watchdogFault = value;
                OnPropertyChanged();
            }
        }

        public IReadOnlyDictionary<BatteryType, BatteryStatus> BatteryStatus => _batteryStatus;

        /// <summary>Waiting time before the process continues after an error.</summary>
        public TimeSpan ErrorDelay { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>Waiting time between closing the door and continuing with the conservation.</summary>
        public TimeSpan DoorCloseDelay { get; set; } = TimeSpan.FromSeconds(5);

        public ChargerLogic(IBatteryService batteryService, IManagementService managementService, ILogger<ChargerLogic> logger)
        {
            _batteryService = batteryService;
            _managementService = managementService;
            _logger = logger;
        }

        public void StartProcess()
        {
            _cancellationTokenSource = new CancellationTokenSource();
            _cancellationToken = _cancellationTokenSource.Token;
            ProcessInRunMode = true;
            _process = Task.Factory.StartNew(ChargingProcess, TaskCreationOptions.LongRunning);
        }

        public void StopProcess()
        {
            if (_process == null)
                return;

            _cancellationTokenSource.Cancel();
            // The process switches all relays off when it ends.
            if (!_process.Wait(STOP_TIMEOUT))
            {
                _logger.LogError("Charging process did not stop in time, switching relays off directly.");
                TrySwitchAllOff();
            }
            _process = null;
            ProcessInRunMode = false;
        }

        private void ChargingProcess()
        {
            while (!_cancellationToken.IsCancellationRequested)
            {
                try
                {
                    SwitchAllOff();
                    CheckDoor();

                    if (ChargingStatus != StatusType.Charging)
                        _chargingDuration.Reset();
                    if (ChargingStatus != StatusType.Conservation)
                        PauseTopUp();

                    switch (ChargingStatus)
                    {
                        case StatusType.Conservation:
                            RunConservation();
                            break;
                        case StatusType.Charging:
                            RunCharging();
                            break;
                        case StatusType.Observation:
                            RunObservation();
                            break;
                        default:
                            Wait(PAUSE_MS);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in charging process, all batteries are switched off. Continuing in {Seconds} s.", ErrorDelay.TotalSeconds);
                    TrySwitchAllOff();
                    ProcessError = ex.GetBaseException().Message;
                    _cancellationToken.WaitHandle.WaitOne(ErrorDelay);
                }
            }

            TrySwitchAllOff();
        }

        private void RunObservation()
        {
            while (IsActive(StatusType.Observation))
            {
                foreach (var battery in _batteryService.Batteries.Keys)
                {
                    PublishMeasurement(battery);
                    CheckDoor();
                    if (!IsActive(StatusType.Observation))
                        return;
                }
                RoundCompleted();
                Wait(PAUSE_MS);
            }
        }

        private void RunConservation()
        {
            while (IsActive(StatusType.Conservation))
            {
                foreach (var battery in _batteryService.Batteries.Keys)
                {
                    Wait(PAUSE_MS);

                    var process = GetProcess(battery);
                    if (process.RelayOn)
                    {
                        // Not measured before the next round, so that the other batteries get their turn first.
                        if (_batteryService.HasOvervoltage(battery) || process.ChargingTime >= _timeToCharge)
                            SwitchOff(battery);
                    }
                    else if (!IsResting(process))
                    {
                        var value = PublishMeasurement(battery);

                        Wait(PAUSE_MS);
                        if (!IsActive(StatusType.Conservation))
                            return;

                        CheckChargingSuccess(battery, value);
                        if (value < _chargingLimit && NeedsCharging(battery) && !IsAnyRelayOn())
                            SwitchOn(battery);
                    }

                    CheckDoor();
                    if (!IsActive(StatusType.Conservation))
                        return;
                }
                RoundCompleted();
            }
        }

        /// <summary>A defective battery or a wrong measurement must not lead to endless charging.</summary>
        private void CheckChargingSuccess(BatteryType battery, double voltage)
        {
            var process = GetProcess(battery);
            // Implausible measurements say nothing about the battery.
            if (_batteryService.GetFault(battery) != BatteryFault.None)
                return;

            if (_batteryService.BatteryIsAvailable(battery))
                process.UpdateChargeLevel(voltage, _chargingLimit, _batteryService.ChargingConfig);

            var maxDuration = TimeSpan.FromHours(_batteryService.ChargingConfig.MaxHoursWithoutLimit);
            if (process.ChargingEffort >= maxDuration && !process.HasGivenUp)
            {
                process.GiveUp();
                _logger.LogWarning("{Battery} did not reach {Limit} V within {Hours} h of charging and is not charged any more.", battery, _chargingLimit, maxDuration.TotalHours);
            }
            UpdateStatus(battery);
        }

        private bool NeedsCharging(BatteryType battery)
        {
            var process = GetProcess(battery);
            return _batteryService.BatteryIsAvailable(battery) && !process.IsFull && !process.HasGivenUp;
        }

        /// <summary>
        /// All batteries share one power supply, so only one of them is connected to it at a time.
        /// Otherwise a full battery would discharge into an empty one.
        /// </summary>
        private bool IsAnyRelayOn()
        {
            return _batteryProcesses.Values.Any(process => process.RelayOn);
        }

        private void RunCharging()
        {
            // Not restarted after an error, so that errors cannot extend the charging time.
            _chargingDuration.Start();
            var maxDuration = TimeSpan.FromMinutes(_batteryService.ChargingConfig.MaxChargingMinutes);

            // The last measurement may be old. The value itself is not published, because it is too high directly after charging.
            foreach (var battery in _batteryService.Batteries.Keys)
            {
                _batteryService.GetBatteryVoltage(battery);
                UpdateStatus(battery);
            }

            while (IsActive(StatusType.Charging))
            {
                if (_chargingDuration.Elapsed >= maxDuration)
                {
                    _logger.LogWarning("Maximum charging time of {Minutes} min reached, switching to conservation.", maxDuration.TotalMinutes);
                    ChargingStatus = StatusType.Conservation;
                    return;
                }

                // Without a voltage, only reports that the batteries are being charged.
                MeasurementResultAvailable?.Invoke(this, new MeasurementResultAvailableEventArgs { ChargingStatus = ChargingStatus });

                foreach (var battery in _batteryService.Batteries.Keys)
                {
                    Wait(PAUSE_MS);
                    if (!IsActive(StatusType.Charging))
                        return;

                    var process = GetProcess(battery);
                    if (process.RelayOn && (_batteryService.HasOvervoltage(battery) || (process.ChargingTime >= _timeToCharge && IsAnotherBatteryWaiting(battery))))
                        SwitchOff(battery);
                    else if (_batteryService.BatteryIsAvailable(battery) && !IsAnyRelayOn())
                        SwitchOn(battery);

                    CheckDoor();
                }
                RoundCompleted();
            }
        }

        private bool IsAnotherBatteryWaiting(BatteryType battery)
        {
            return _batteryService.Batteries.Keys.Any(other => other != battery && _batteryService.BatteryIsAvailable(other));
        }

        private bool IsActive(StatusType status)
        {
            return ChargingStatus == status && !_cancellationToken.IsCancellationRequested;
        }

        private void RoundCompleted()
        {
            ProcessError = null;
            WatchdogFault = _batteryService.WatchdogFault;
        }

        private void PauseTopUp()
        {
            foreach (var process in _batteryProcesses.Values)
                process.PauseTopUp();
        }

        private void Wait(int milliseconds)
        {
            _cancellationToken.WaitHandle.WaitOne(milliseconds);
        }

        private void CheckDoor()
        {
            DoorStatus = _managementService.GetDoorSensorStatus();
            if (!DoorStatus)
            {
                _doorClosed.Reset();
                if (ChargingStatus != StatusType.Observation)
                    SetStatus(StatusType.Observation, resumeAfterDoorClosed: true);
            }
            else if (_resumeAfterDoorClosed)
            {
                _doorClosed.Start();
                if (_doorClosed.Elapsed >= DoorCloseDelay)
                    ResumeAfterDoorClosed();
            }
        }

        // Always with the conservation: an interrupted charging would otherwise start again with its full duration.
        private void ResumeAfterDoorClosed()
        {
            lock (_statusLock)
            {
                // A command may have changed the mode in the meantime.
                if (!_resumeAfterDoorClosed)
                    return;
                _chargingStatus = StatusType.Conservation;
                _resumeAfterDoorClosed = false;
            }
            OnPropertyChanged(nameof(ChargingStatus));
        }

        private void SetStatus(StatusType status, bool resumeAfterDoorClosed)
        {
            lock (_statusLock)
            {
                _chargingStatus = status;
                _resumeAfterDoorClosed = resumeAfterDoorClosed;
            }
            OnPropertyChanged(nameof(ChargingStatus));
        }

        private void SwitchOn(BatteryType battery)
        {
            var process = GetProcess(battery);
            if (!process.RelayOn)
            {
                // Set first: if switching fails, the relay has to be treated as switched on.
                process.RelaySwitchedOn(countsAsEffort: ChargingStatus == StatusType.Conservation);
            }
            _batteryService.SwitchBatteryRelay(battery, true);
            UpdateStatus(battery);
        }

        private void SwitchOff(BatteryType battery)
        {
            _batteryService.SwitchBatteryRelay(battery, false);
            RelayIsOff(battery);
        }

        private void SwitchAllOff()
        {
            _batteryService.SwitchAllBatteriesOff();
            foreach (var battery in _batteryService.Batteries.Keys)
                RelayIsOff(battery);
        }

        private void TrySwitchAllOff()
        {
            try
            {
                SwitchAllOff();
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex, "Not all battery relays could be switched off!");
            }
        }

        private void RelayIsOff(BatteryType battery)
        {
            var process = GetProcess(battery);
            if (!process.RelayOn)
                return;

            process.RelaySwitchedOff();
            UpdateStatus(battery);
        }

        private double PublishMeasurement(BatteryType battery)
        {
            var value = _batteryService.GetBatteryVoltage(battery);
            if (_batteryService.BatteryIsAvailable(battery))
                GetProcess(battery).Measured(value, _batteryService.ChargingConfig);
            else if (_batteryService.GetFault(battery) == BatteryFault.None)
                GetProcess(battery).BatteryRemoved();
            UpdateStatus(battery);
            MeasurementResultAvailable?.Invoke(this, new MeasurementResultAvailableEventArgs()
            {
                ChargingStatus = ChargingStatus,
                BatteryName = battery,
                Voltage = new VoltageSensor
                {
                    voltage = value
                }
            });
            return value;
        }

        private void UpdateStatus(BatteryType battery)
        {
            var process = GetProcess(battery);
            var fault = _batteryService.GetFault(battery);
            if (fault == BatteryFault.None && process.HasGivenUp)
                fault = BatteryFault.LimitNotReached;

            BatteryState state;
            if (process.RelayOn)
                state = BatteryState.Charging;
            else if (fault != BatteryFault.None)
                state = BatteryState.Fault;
            else if (!_batteryService.BatteryIsAvailable(battery))
                state = BatteryState.NotConnected;
            else if (IsResting(process) && ChargingStatus == StatusType.Conservation)
                state = BatteryState.Resting;
            else if (process.IsFull)
                state = BatteryState.Full;
            else
                state = BatteryState.Ready;

            process.StartNewDay();
            var status = new BatteryStatus
            {
                State = state,
                Fault = fault,
                WasDeeplyDischarged = process.WasDeeplyDischarged,
                LastCharged = process.LastCharged,
                ChargesToday = process.ChargesToday,
                ChargingMinutesToday = process.ChargingMinutesToday,
                RestingVoltage = process.RestingVoltage,
                VoltageLoss = process.VoltageLoss
            };
            if (_batteryStatus.TryGetValue(battery, out var last) && last == status)
                return;

            _batteryStatus[battery] = status;
            OnPropertyChanged(nameof(BatteryStatus));
        }

        private BatteryProcess GetProcess(BatteryType battery)
        {
            if (!_batteryProcesses.TryGetValue(battery, out var process))
                _batteryProcesses.Add(battery, process = new BatteryProcess());
            return process;
        }

        private bool IsResting(BatteryProcess process)
        {
            return process.IsResting(TimeSpan.FromSeconds(_batteryService.ChargingConfig.RestSeconds));
        }

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            ChargingProcessParameterChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

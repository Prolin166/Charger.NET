using Charger.Enums;
using Charger.Extensions;
using Charger.Models;
using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Charger.Interfaces
{
    public interface IChargerLogic
    {
        StatusType ChargingStatus { get; set; }

        /// <summary>Mode to continue with after a restart: never "Charging", and not the pause caused by an open door.</summary>
        StatusType ModeAfterRestart { get; }
        double ChargingLimit { get; set; }
        TimeSpan TimeToCharge { get; set; }
        bool DoorStatus { get; }
        bool ProcessInRunMode { get; }
        IReadOnlyDictionary<BatteryType, BatteryStatus> BatteryStatus { get; }

        /// <summary>Error that currently interrupts the charging process, otherwise null.</summary>
        string ProcessError { get; }
        bool WatchdogFault { get; }

        event EventHandler<MeasurementResultAvailableEventArgs> MeasurementResultAvailable;
        event PropertyChangedEventHandler ChargingProcessParameterChanged;
        void StartProcess();
        void StopProcess();
    }
}

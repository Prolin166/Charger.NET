using Charger.Common;
using Charger.Configuration;
using Charger.FrontEnd.Connection;
using Charger.Hardware;
using Charger.Hardware.Connection;
using Charger.Interfaces;
using Charger.Logic;
using Charger.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NLog.Extensions.Logging;
using System;
using System.IO;

namespace Charger
{
    public class Program
    {
        public static void Main(string[] args)
        {
            try
            {
                CreateHostBuilder(args).Build().Run();
            }
            catch (Exception ex)
            {
                NLog.LogManager.GetCurrentClassLogger().Error(ex, "The charger could not be started.");
                throw;
            }
            finally
            {
                NLog.LogManager.Shutdown();
            }
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddConsole();
                    logging.AddNLog(Path.Combine(AppContext.BaseDirectory, "nlog.config"));
                })
                .ConfigureServices(ConfigureServices);

        private static void ConfigureServices(IServiceCollection services)
        {
            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddXmlFile("config/ChargerConfig.xml", optional: false)
                .Build();

            services.Configure<GpioConfig>(configuration.GetSection("GpioConfig"));
            services.Configure<WagoConfig>(configuration.GetSection("WagoConfig"));
            services.Configure<ChargingConfig>(configuration.GetSection("LoadingConfig"));
            services.Configure<MqttConfig>(configuration.GetSection("MqttConfig"));

            // Longer than the charging process needs to switch off all relays.
            services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(20));

            services.AddSingleton<IConversionHelper, ConversionHelper>();
            services.AddSingleton<IHardwareManager, HardwareManager>();
            services.AddSingleton<IModbusProvider, ModbusProvider>();
            services.AddSingleton<IGpioProvider, GpioProvider>();
            services.AddSingleton<IChargerLogic, ChargerLogic>();
            services.AddSingleton<IBatteryService, BatteryService>();
            services.AddSingleton<IManagementService, ManagementService>();
            services.AddSingleton<ISettingsService, SettingsService>();
            services.AddSingleton<IMqttConnection, MqttConnection>();
            services.AddHostedService<ChargerWorker>();
        }
    }
}

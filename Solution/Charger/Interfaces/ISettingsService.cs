namespace Charger.Interfaces
{
    public interface ISettingsService
    {
        /// <summary>Restores the last settings and saves every change from now on.</summary>
        void Init();
    }
}

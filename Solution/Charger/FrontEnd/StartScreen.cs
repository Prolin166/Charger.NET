using Charger.Interfaces;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Charger.FrontEnd
{
    /// <summary>Shows a battery that fills up on the display until the controller and Home Assistant are connected.</summary>
    public class StartScreen
    {
        private const int DISPLAY_LINES = 4;
        private const int DISPLAY_WIDTH = 20;
        private const int STATE_WIDTH = 5;

        // Every cell of the battery is filled in 5 columns, so the bar grows smoothly.
        private const int CELLS = 14;
        private const int COLUMNS_PER_CELL = 5;
        private const int STEPS = CELLS * COLUMNS_PER_CELL;

        // Numbers of the custom characters. 1 to 5 are cells with that many filled columns.
        // The display repeats them, so 8 shows the empty cell that is stored as 0.
        private const char EMPTY_CELL = (char)8;
        private const char FULL_CELL = (char)COLUMNS_PER_CELL;
        private const char BATTERY_LEFT = (char)6;
        private const char BATTERY_RIGHT = (char)7;

        private readonly IManagementService _managementService;
        private readonly string[] _lines = new string[DISPLAY_LINES];

        /// <summary>Shortest time, even if everything is connected immediately.</summary>
        public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(4);

        /// <summary>After this time the voltages are shown, even if something is not connected.</summary>
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(20);

        /// <summary>How long the result stays visible.</summary>
        public TimeSpan ResultTime { get; set; } = TimeSpan.FromSeconds(1.5);

        public volatile bool ControllerReady;
        public volatile bool HomeAssistantReady;

        public StartScreen(IManagementService managementService)
        {
            _managementService = managementService;
        }

        public async Task Run()
        {
            CreateCharacters();
            _managementService.ClearDisplay();
            var version = typeof(StartScreen).Assembly.GetName().Version.ToString(3);
            ShowLine(0, Center($"CHARGER {version}"));

            var time = Stopwatch.StartNew();
            var step = 0;
            while (time.Elapsed < Timeout)
            {
                var stepByTime = (int)(STEPS * (time.Elapsed / Duration));
                step = Math.Max(step, Math.Min(stepByTime, GetHighestStep()));
                ShowState(step, GetDots(time.Elapsed));
                if (step == STEPS)
                    break;
                await Task.Delay(50);
            }

            ShowState(step, "fehlt");
            if (step == STEPS)
                ShowLine(0, Center("BEREIT"));
            await Task.Delay(ResultTime);
        }

        // The battery is only full when everything is connected.
        private int GetHighestStep()
        {
            if (!ControllerReady)
                return STEPS / 2;
            if (!HomeAssistantReady)
                return STEPS * 9 / 10;
            return STEPS;
        }

        // One to three dots in turn.
        private static string GetDots(TimeSpan time)
        {
            var count = 1 + (int)(time.TotalMilliseconds / 400) % 3;
            return new string('.', count).PadRight(3);
        }

        private void ShowState(int step, string waiting)
        {
            ShowLine(1, "  " + BATTERY_LEFT + GetBar(step) + BATTERY_RIGHT + "  ");
            ShowLine(2, GetConnectionText("Wago", ControllerReady, waiting));
            ShowLine(3, GetConnectionText("Home Assistant", HomeAssistantReady, waiting));
        }

        private static string GetConnectionText(string name, bool isReady, string waiting)
        {
            return name.PadRight(DISPLAY_WIDTH - STATE_WIDTH) + (isReady ? "ok" : waiting).PadLeft(STATE_WIDTH);
        }

        private static string GetBar(int step)
        {
            var bar = new string(FULL_CELL, step / COLUMNS_PER_CELL);
            if (step % COLUMNS_PER_CELL > 0)
                bar += (char)(step % COLUMNS_PER_CELL);
            return bar.PadRight(CELLS, EMPTY_CELL);
        }

        private static string Center(string text) => text.PadLeft((DISPLAY_WIDTH + text.Length) / 2).PadRight(DISPLAY_WIDTH);

        private void ShowLine(int line, string text)
        {
            if (_lines[line] == text)
                return;
            _managementService.SetDisplayText(line, 0, text);
            _lines[line] = text;
        }

        // The display has room for 8 custom characters with 5 x 8 dots, one byte for each row.
        private void CreateCharacters()
        {
            for (var columns = 0; columns <= COLUMNS_PER_CELL; columns++)
            {
                var row = (byte)(0b11111 << (COLUMNS_PER_CELL - columns) & 0b11111);
                _managementService.CreateDisplayCharacter(columns, new byte[] { 0b11111, 0, row, row, row, row, 0, 0b11111 });
            }
            _managementService.CreateDisplayCharacter(BATTERY_LEFT, new byte[] { 0b00011, 0b00010, 0b00010, 0b00010, 0b00010, 0b00010, 0b00010, 0b00011 });
            _managementService.CreateDisplayCharacter(BATTERY_RIGHT, new byte[] { 0b10000, 0b10000, 0b11100, 0b11100, 0b11100, 0b11100, 0b10000, 0b10000 });
        }
    }
}

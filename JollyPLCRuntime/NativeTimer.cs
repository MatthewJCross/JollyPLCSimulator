using System.Globalization;
using System.Text.RegularExpressions;

namespace JollyPLCRuntime
{
    public sealed class NativeTimer
    {
        private long elapsed;
        private bool previous;
        private bool pulse;
        public bool Q { get; private set; }
        public long ET => elapsed;

        public void Scan(string type, bool input, long preset, int milliseconds)
        {
            if (preset < 0 || milliseconds <= 0)
            {
                throw new ArgumentOutOfRangeException();
            }
            switch (type)
            {
                case "TON":
                case "TON_10ms":
                    elapsed = input ? Math.Min(preset, elapsed + milliseconds) : 0;
                    Q = input && elapsed >= preset;
                    break;
                case "TOF":
                    elapsed = input ? 0 : Math.Min(preset, elapsed + milliseconds);
                    Q = input || (Q && elapsed < preset);
                    break;
                case "TP":
                    if (input && !previous && !pulse)
                    {
                        elapsed = 0;
                        pulse = true;
                    }
                    Q = pulse && elapsed < preset;
                    if (pulse)
                    {
                        elapsed = Math.Min(preset, elapsed + milliseconds);
                        pulse = elapsed < preset;
                    }
                    else if (!input)
                    {
                        elapsed = 0;
                    }
                    break;
                default:
                    throw new NotSupportedException(type);
            }
            previous = input;
        }

        public static bool TryPreset(string type, string text, out long milliseconds)
        {
            milliseconds = 0;
            if (type == "TON_10ms" && int.TryParse(text, out int ticks) && ticks >= 0)
            {
                milliseconds = ticks * 10L;
                return true;
            }
            var match = Regex.Match(text, @"^T#(\d+)(ms|s|m)$", RegexOptions.IgnoreCase);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
            {
                return false;
            }
            milliseconds = value * (match.Groups[2].Value.ToLowerInvariant() switch { "s" => 1000L, "m" => 60000L, _ => 1L });
            return true;
        }
    }
}

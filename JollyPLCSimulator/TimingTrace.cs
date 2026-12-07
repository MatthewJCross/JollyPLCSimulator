using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private void ShowTimingTrace()
        {
            var panel = new DockPanel
            {
                Margin = new Thickness(8)
            };

            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            header.Children.Add(new TextBlock
            {
                Text = "Variables (comma separated, up to 12). Time is simulated PLC time."
            });

            var names = new TextBox
            {
                Text = string.Join(", ", TrafficExample.Lamps.All(n => project.Variables.Any(v => v.Name == n)) ? TrafficExample.Lamps : project.Variables.Select(v => v.Name).Take(6).ToArray())
            };

            header.Children.Add(names);
            var buttons = new WrapPanel();
            header.Children.Add(buttons);
            bool frozen = false;
            AddButton(buttons, "Freeze / resume", () => frozen = !frozen);
            AddButton(buttons, "Clear", () =>
            {
                lock (gate) runtime.ClearTrace();
            });

            var canvas = new Canvas
            {
                Width = 820,
                Height = 600,
                Background = new SolidColorBrush(Color.FromRgb(19, 28, 37))
            };

            panel.Children.Add(new ScrollViewer
            {
                Content = canvas,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });

            var window = Dialog("PLC timing trace", panel);
            window.Width = 900;
            window.Height = 740;
            void Render()
            {
                Runtime.TraceSample[] samples;
                lock (gate) samples = runtime.GetTrace();
                canvas.Children.Clear();
                void Label(string text, double x, double y)
                {
                    var label = new TextBlock
                    {
                        Text = text,
                        Foreground = Brushes.LightGray
                    };

                    Canvas.SetLeft(label, x);
                    Canvas.SetTop(label, y);
                    canvas.Children.Add(label);
                }

                if (samples.Length == 0)
                {
                    Label("No samples — run or step the PLC.", 12, 12);
                    return;
                }

                long end = samples[^1].TimeMs;
                long start = Math.Max(samples[0].TimeMs, end - 20000);
                samples = samples.Where(s => s.TimeMs >= start).ToArray();
                double span = Math.Max(1, end - start);
                Label($"{start / 1000.0:F2} s", 160, 4);
                Label($"{end / 1000.0:F2} s", 740, 4);
                int row = 0;
                foreach (string name in names.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(12))
                {
                    double top = 28 + row++ * 46;
                    Label(name, 4, top);
                    var values = samples.Where(s => s.Values.ContainsKey(name)).ToArray();
                    if (values.Length == 0)
                    {
                        Label("No data", 160, top);
                        continue;
                    }

                    double min = Math.Min(0, values.Min(s => s.Values[name]));
                    double max = Math.Max(1, values.Max(s => s.Values[name]));
                    Label($"{min:G4}–{max:G4}", 4, top + 16);
                    var line = new Polyline
                    {
                        Stroke = Brushes.MediumSpringGreen,
                        StrokeThickness = 1.5
                    };

                    double? previousY = null;
                    foreach (var sample in values)
                    {
                        double x = 160 + 630 * (sample.TimeMs - start) / span;
                        double y = top + 32 - 28 * (sample.Values[name] - min) / (max - min);
                        if (previousY.HasValue)
                            line.Points.Add(new Point(x, previousY.Value));

                        line.Points.Add(new Point(x, y));
                        previousY = y;
                    }

                    canvas.Children.Add(line);
                }
            }

            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };

            timer.Tick += (_, _) =>
            {
                if (!frozen)
                    Render();
            };

            window.Closed += (_, _) => timer.Stop();
            Render();
            timer.Start();
            window.Show();
        }
    }
}

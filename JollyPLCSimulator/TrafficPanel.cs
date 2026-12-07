using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private readonly Dictionary<string, Ellipse> trafficLamps = new();
        private readonly StackPanel trafficPanel = new();
        private readonly TextBlock trafficStatus = new()
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4)
        };

        private FrameworkElement BuildSimulationPanel(ScrollViewer monitorScroll)
        {
            var panel = new DockPanel();
            trafficPanel.Children.Add(new TextBlock
            {
                Text = "Traffic light simulation",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(4)
            });
            var heads = new UniformGridCompat();
            foreach (string direction in new[]
            {
                "North",
                "East"
            })
            {
                var head = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(4)
                };

                head.Children.Add(new TextBlock
                {
                    Text = direction,
                    HorizontalAlignment = HorizontalAlignment.Center
                });

                var lamps = new StackPanel
                {
                    Background = Brushes.Black,
                    Margin = new Thickness(2),
                    Width = 48
                };

                foreach (string color in new[]
                {
                    "Red",
                    "Amber",
                    "Green"
                })
                {
                    var lamp = new Ellipse
                    {
                        Width = 30,
                        Height = 30,
                        Margin = new Thickness(3),
                        Fill = Brushes.DimGray,
                        Stroke = Brushes.Gray,
                        StrokeThickness = 1
                    };

                    trafficLamps.Add(direction + color, lamp);
                    lamps.Children.Add(lamp);
                }

                head.Children.Add(lamps);
                heads.Children.Add(head);
            }

            trafficPanel.Children.Add(heads);
            trafficPanel.Children.Add(trafficStatus);
            var border = new Border
            {
                Child = trafficPanel,
                BorderBrush = Brushes.DarkSlateGray,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Margin = new Thickness(2)
            };

            DockPanel.SetDock(border, Dock.Top);
            panel.Children.Add(border);
            panel.Children.Add(monitorScroll);
            return panel;
        }

        private sealed class UniformGridCompat : System.Windows.Controls.Primitives.UniformGrid
        {
            public UniformGridCompat()
            {
                Columns = 2;
            }
        }

        private void UpdateTrafficPanel()
        {
            bool available = TrafficExample.Lamps.All(name => UserBindings("VAR_OUTPUT").Contains(name, StringComparer.OrdinalIgnoreCase) || project.Rungs.Any(r => r.Output.Equals(name, StringComparison.OrdinalIgnoreCase)));
            trafficPanel.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            if (!available)
                return;

            foreach (var pair in trafficLamps)
            {
                bool on = runtime.Read(pair.Key);
                pair.Value.Fill = !on ? Brushes.DimGray : pair.Key.EndsWith("Red") ? Brushes.Red : pair.Key.EndsWith("Amber") ? Brushes.Orange : Brushes.LimeGreen;
            }

            trafficStatus.Text = runtime.Scans == 0 ? "Ready — press Run" : (running ? "Running" : "Paused") + " · " + (runtime.SimulatedMs / 1000.0).ToString("F1") + " s";
            if (runtime.Read("NorthGreen") && runtime.Read("EastGreen"))
                trafficStatus.Text += " — conflicting greens!";
        }
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private void ShowOnlineWatch()
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(12)
            };

            var name = new TextBox
            {
                Margin = new Thickness(4)
            };

            var value = new TextBox
            {
                Text = "1",
                Margin = new Thickness(4)
            };

            var list = new TextBox
            {
                IsReadOnly = true,
                Height = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            panel.Children.Add(new TextBlock
            {
                Text = "Variable name"
            });
            panel.Children.Add(name);
            panel.Children.Add(new TextBlock
            {
                Text = "Force value (0/1 for BOOL)"
            });
            panel.Children.Add(value);
            AddButton(panel, "Force", () =>
            {
                try
                {
                    lock (gate)
                    {
                        string key = name.Text.Trim();
                        var declaration = project.Variables.FirstOrDefault(v => v.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
                        if (declaration == null && !runtime.Values.ContainsKey(key) && !project.Inputs.Contains(key, StringComparer.OrdinalIgnoreCase))
                            throw new FormatException("Select a declared variable or known BOOL input/output.");

                        runtime.Force(key, double.Parse(value.Text, CultureInfo.InvariantCulture), declaration?.Type.ToString() ?? "BOOL");
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message);
                }
            });

            AddButton(panel, "Release force", () =>
            {
                lock (gate) runtime.Forces.Remove(name.Text.Trim());
            });

            AddButton(panel, "Release all", () =>
            {
                lock (gate) runtime.Forces.Clear();
            });

            AddButton(panel, "Pause", () =>
            {
                lock (gate) running = false;
            });

            AddButton(panel, "Step scan", () =>
            {
                lock (gate)
                {
                    running = false;
                    if (!Validate())
                        return;

                    try
                    {
                        runtime.Scan(project);
                    }
                    catch (Exception ex)
                    {
                        fault = ex.Message;
                    }
                }

                Refresh();
            });

            panel.Children.Add(list);
            var window = Dialog("Online watch / force", panel);
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };

            timer.Tick += (_, _) =>
            {
                lock (gate)
                {
                    var keys = project.Variables.Select(v => v.Name).Concat(project.Inputs).Concat(runtime.Values.Keys).Concat(runtime.Numbers.Keys).Concat(runtime.Forces.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k);
                    list.Text = string.Join("\n", keys.Select(k => k + " = " + runtime.ReadNumber(k).ToString(CultureInfo.InvariantCulture) + (runtime.Forces.ContainsKey(k) ? " [FORCED]" : "")).Concat(runtime.BlockValues.Select(p => p.Key + " = " + p.Value.ToString(CultureInfo.InvariantCulture))));
                }
            };

            window.Closed += (_, _) => timer.Stop();
            timer.Start();
            window.Show();
        }
    }
}

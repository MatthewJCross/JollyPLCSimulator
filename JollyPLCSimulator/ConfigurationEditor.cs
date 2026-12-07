using System.Windows;
using System.Windows.Controls;
using System.Text.Json;
using System.IO;
using Microsoft.Win32;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private void EditConfiguration()
        {
            if (running || inlineEditor != null)
                return;

            var options = new JsonSerializerOptions
            {
                WriteIndented = true
            };

            var panel = new DockPanel();
            var buttons = new WrapPanel();
            DockPanel.SetDock(buttons, Dock.Top);
            panel.Children.Add(buttons);
            var tabs = new TabControl();
            var tasks = CodeBox(JsonSerializer.Serialize(project.Tasks, options));
            var modules = CodeBox(JsonSerializer.Serialize(project.Modules, options));
            tabs.Items.Add(new TabItem
            {
                Header = "Cyclic tasks (JSON)",
                Content = tasks
            });

            tabs.Items.Add(new TabItem
            {
                Header = "Virtual X20 mappings (JSON)",
                Content = modules
            });
            panel.Children.Add(tabs);
            var window = Dialog("Runtime configuration", panel);
            AddButton(buttons, "Task example", () => tasks.Text = JsonSerializer.Serialize(new[]
            {
                new CyclicTask
                {
                    Name = "Slow",
                    IntervalMs = 100,
                    Rungs = new()
                    {
                        new Rung
                        {
                            Output = "SlowOutput",
                            Branches = new()
                            {
                                new()
                                {
                                    new Instruction
                                    {
                                        Name = "Start"
                                    }
                                }
                            }
                        }
                    }
                }
            }, options));

            AddButton(buttons, "Module example", () => modules.Text = JsonSerializer.Serialize(new[]
            {
                new VirtualModule
                {
                    Name = "Virtual DI",
                    Channels = new()
                    {
                        new VirtualChannel
                        {
                            Name = "DI1",
                            Variable = "Start"
                        }
                    }
                }
            }, options));

            AddButton(buttons, "Apply", () =>
            {
                try
                {
                    var t = JsonSerializer.Deserialize<List<CyclicTask>>(tasks.Text) ?? throw new FormatException("Missing tasks");
                    var m = JsonSerializer.Deserialize<List<VirtualModule>>(modules.Text) ?? throw new FormatException("Missing modules");
                    if (t.Any(x => x.IntervalMs < project.CycleMs || x.IntervalMs % project.CycleMs != 0))
                        throw new FormatException("Intervals must be multiples of the base cycle.");

                    Edit(() =>
                    {
                        project.Tasks = t;
                        project.Modules = m;
                    });

                    window.DialogResult = true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message);
                }
            });
            window.ShowDialog();
        }

        private void ExchangeSource()
        {
            if (running || inlineEditor != null)
                return;

            var panel = new StackPanel
            {
                Margin = new Thickness(12)
            };

            var list = new ComboBox
            {
                ItemsSource = project.Definitions.Select(d => d.Name).ToArray(),
                SelectedIndex = 0
            };

            panel.Children.Add(list);
            AddButton(panel, "Export ST and VAR", () =>
            {
                var d = project.Definitions.FirstOrDefault(x => x.Name == list.SelectedItem as string);
                if (d == null)
                    return;

                var save = new SaveFileDialog
                {
                    Filter = "Structured Text|*.st",
                    FileName = d.Name + ".st"
                };

                if (save.ShowDialog() != true)
                    return;

                try
                {
                    File.WriteAllText(save.FileName, d.Source);
                    File.WriteAllText(Path.ChangeExtension(save.FileName, ".var"), d.Declarations);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message);
                }
            });

            AddButton(panel, "Import ST and VAR", () =>
            {
                var open = new OpenFileDialog
                {
                    Filter = "Structured Text|*.st"
                };

                if (open.ShowDialog() != true)
                    return;

                try
                {
                    var d = new PouDefinition
                    {
                        Name = Path.GetFileNameWithoutExtension(open.FileName),
                        Source = File.ReadAllText(open.FileName),
                        Declarations = File.ReadAllText(Path.ChangeExtension(open.FileName, ".var"))
                    };

                    if (!System.Text.RegularExpressions.Regex.IsMatch(d.Name, @"^[A-Za-z_]\w*$") || project.Definitions.Any(x => x.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new FormatException("Invalid or duplicate definition name.");

                    _ = new StructuredText(d);
                    Edit(() => project.Definitions.Add(d));
                    MessageBox.Show("Imported supported ST subset as a function block.");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Import diagnostics");
                }
            });

            Dialog("ST / VAR source interchange", panel).ShowDialog();
        }
    }
}

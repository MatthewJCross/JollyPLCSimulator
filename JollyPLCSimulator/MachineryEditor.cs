using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private Window? machineryWindow;

        private void ShowMachinery()
        {
            if (machineryWindow != null)
            {
                machineryWindow.Activate();
                return;
            }

            var window = new Window
            {
                Owner = this,
                Title = "Virtual machinery designer",
                Width = 850,
                Height = 650,
                Background = Brushes.DarkSlateGray,
                Foreground = Brushes.White
            };

            machineryWindow = window;
            var root = new DockPanel();
            var tools = new WrapPanel();
            DockPanel.SetDock(tools, Dock.Top);
            root.Children.Add(tools);
            var canvas = new Canvas
            {
                Width = 1000,
                Height = 700,
                Background = new SolidColorBrush(Color.FromRgb(19, 28, 37))
            };

            root.Children.Add(new ScrollViewer
            {
                Content = canvas,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });

            window.Content = root;
            var visuals = new List<(MachineDevice Device, Border Box, TextBlock State)>();
            void Rebuild()
            {
                canvas.Children.Clear();
                visuals.Clear();
                foreach (var device in project.Devices)
                {
                    var state = new TextBlock
                    {
                        HorizontalAlignment = HorizontalAlignment.Center
                    };

                    var content = new StackPanel();
                    content.Children.Add(new TextBlock
                    {
                        Text = device.Label,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });

                    content.Children.Add(new TextBlock
                    {
                        Text = device.Variable,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });

                    content.Children.Add(state);
                    var box = new Border
                    {
                        Width = 140,
                        Height = 78,
                        Background = Brushes.Black,
                        BorderBrush = Brushes.LightSlateGray,
                        BorderThickness = new Thickness(2),
                        Child = content,
                        Padding = new Thickness(5)
                    };

                    Canvas.SetLeft(box, device.X);
                    Canvas.SetTop(box, device.Y);
                    canvas.Children.Add(box);
                    visuals.Add((device, box, state));
                    Point start = default;
                    box.MouseLeftButtonDown += (_, e) =>
                    {
                        start = e.GetPosition(canvas);
                        box.CaptureMouse();
                        e.Handled = true;
                    };

                    box.MouseLeftButtonUp += (_, e) =>
                    {
                        if (!box.IsMouseCaptured)
                            return;

                        box.ReleaseMouseCapture();
                        Point end = e.GetPosition(canvas);
                        if ((end - start).Length > 5 && !running)
                        {
                            Edit(() =>
                            {
                                device.X = Math.Clamp(device.X + end.X - start.X, 0, 860);
                                device.Y = Math.Clamp(device.Y + end.Y - start.Y, 0, 622);
                            });

                            Rebuild();
                        }
                        else if ((end - start).Length <= 5 && device.Kind is DeviceKind.Switch or DeviceKind.Sensor)
                        {
                            lock (gate) runtime.Values[device.Variable] = !runtime.Read(device.Variable);
                        }
                    };

                    var menu = new ContextMenu();
                    var configure = new MenuItem
                    {
                        Header = "Configure"
                    };

                    configure.Click += (_, _) =>
                    {
                        if (running)
                            return;

                        var dialog = new Window
                        {
                            Owner = window,
                            Title = "Device properties",
                            Width = 320,
                            Height = 200,
                            WindowStartupLocation = WindowStartupLocation.CenterOwner
                        };

                        var fields = new StackPanel
                        {
                            Margin = new Thickness(12)
                        };

                        var label = new TextBox
                        {
                            Text = device.Label
                        };

                        var variable = new TextBox
                        {
                            Text = device.Variable
                        };

                        fields.Children.Add(new TextBlock
                        {
                            Text = "Label"
                        });

                        fields.Children.Add(label);
                        fields.Children.Add(new TextBlock
                        {
                            Text = "PLC variable"
                        });

                        fields.Children.Add(variable);
                        AddButton(fields, "Apply", () =>
                        {
                            if (!string.IsNullOrWhiteSpace(variable.Text))
                                dialog.DialogResult = true;
                        });

                        dialog.Content = fields;
                        if (dialog.ShowDialog() == true && !running)
                        {
                            Edit(() =>
                            {
                                device.Label = label.Text;
                                device.Variable = variable.Text.Trim();
                            });

                            Rebuild();
                        }
                    };

                    menu.Items.Add(configure);
                    var remove = new MenuItem
                    {
                        Header = "Delete"
                    };

                    remove.Click += (_, _) =>
                    {
                        if (!running)
                        {
                            Edit(() => project.Devices.Remove(device));
                            Rebuild();
                        }
                    };

                    menu.Items.Add(remove);
                    box.ContextMenu = menu;
                }
            }

            foreach (DeviceKind type in Enum.GetValues<DeviceKind>())
            {
                AddButton(tools, "Add " + type, () =>
                {
                    if (running)
                        return;

                    Edit(() => project.Devices.Add(new MachineDevice
                    {
                        Kind = type,
                        Label = type.ToString(),
                        Variable = type + project.Devices.Count.ToString(),
                        X = 20 + project.Devices.Count % 5 * 160,
                        Y = 20 + project.Devices.Count / 5 % 7 * 90
                    }));
                    Rebuild();
                });
            }

            AddButton(tools, "Refresh layout", Rebuild);
            PlcProject displayed = project;
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };

            timer.Tick += (_, _) =>
            {
                lock (gate)
                {
                    if (!ReferenceEquals(displayed, project))
                    {
                        displayed = project;
                        Rebuild();
                    }

                    foreach (var item in visuals)
                    {
                        bool on = runtime.Read(item.Device.Variable);
                        item.State.Text = on ? "ON" : "OFF";
                        item.Box.BorderBrush = on ? Brushes.LimeGreen : Brushes.LightSlateGray;
                        item.State.Foreground = on ? Brushes.LimeGreen : Brushes.White;
                    }
                }
            };

            window.Closed += (_, _) =>
            {
                timer.Stop();
                machineryWindow = null;
            };

            Rebuild();
            timer.Start();
            window.Show();
        }
    }
}

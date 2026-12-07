using System.Windows.Input;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Text.Json;
using System.IO;
using JollyPLCRuntime;
using Microsoft.Win32;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private PlcProject project = new();
        private readonly Runtime runtime = new();
        private readonly object gate = new();
        private readonly Stack<string> undo = new();
        private readonly Stack<string> redo = new();
        private readonly Canvas diagram = new();
        private ScrollViewer? ladderScroll;
        private readonly StackPanel monitor = new();
        private readonly TextBox operand = new()
        {
            Text = "Start",
            Width = 110
        };

        private readonly TextBox preset = new()
        {
            Text = "1000",
            Width = 65
        };

        private readonly TextBox cycle = new()
        {
            Text = "10",
            Width = 45
        };

        private readonly ComboBox kind = new()
        {
            ItemsSource = Enum.GetValues<Op>().Where(o => o != Op.Parallel && o != Op.UserBlock),
            SelectedIndex = 0,
            Width = 75
        };

        private readonly ComboBox coil = new()
        {
            ItemsSource = Enum.GetValues<Coil>(),
            SelectedIndex = 0,
            Width = 80
        };
        private readonly ScaleTransform scale = new(1, 1);
        private int selectedRung, selectedBranch, selectedInstruction = -1;
        private bool running;
        private TextBox? inlineEditor;
        private bool closing;
        private Thread? worker;
        private string? fault;
        private static readonly Brush Ink = Brushes.LightSlateGray;
        private static readonly Brush Live = Brushes.MediumSpringGreen;

        private void Setup()
        {
            var root = new DockPanel();
            MainContent.Children.Add(root);
            var tools = new DockPanel
            {
                Margin = new Thickness(4, 10, 4, 10),
                LastChildFill = true
            };

            DockPanel.SetDock(tools, Dock.Top);
            root.Children.Add(tools);
            var execution = new StackPanel { Orientation = Orientation.Horizontal };
            AddToolbarButton(execution, "Run", "▷", "#60E6A0", () =>
            {
                lock (gate)
                {
                    if (inlineEditor == null && Validate())
                        running = true;
                }
            });

            AddMenuAction("ToolsMenu", "Online watch / force", ShowOnlineWatch);
            AddMenuAction("ToolsMenu", "Timing trace", ShowTimingTrace);
            AddMenuAction("ToolsMenu", "Machinery designer", ShowMachinery);
            AddMenuAction("ToolsMenu", "Local PLC link", ToggleExternalLink);
            foreach (string example in DemoExamples.Names)
                AddMenuAction("ProjectMenu", "Example: " + example, () => LoadDemo(example));

            AddToolbarButton(execution, "Pause", "Ⅱ", "#FFD166", () =>
            {
                lock (gate) running = false;
                Refresh();
            });

            AddToolbarButton(execution, "Stop", "□", "#FF7777", () =>
            {
                lock (gate)
                    running = false;
                Refresh();
            });

            Action reset = () =>
            {
                lock (gate)
                {
                    running = false;
                    runtime.Reset();
                    fault = null;
                }

                Refresh();
            };

            AddMenuAction("PlcMenu", "Cold reset", reset);
            AddMenuAction("PlcMenu", "Warm reset (retain values)", () =>
            {
                lock (gate)
                {
                    running = false;
                    runtime.WarmReset(project);
                    fault = null;
                }

                Refresh();
            });

            AddToolbarButton(execution, "Step", "▷|", "#73A7FF", () =>
            {
                lock (gate)
                {
                    running = false;
                    if (inlineEditor == null && Validate())
                    {
                        try
                        {
                            runtime.Scan(project);
                        }
                        catch (Exception ex)
                        {
                            fault = ex.Message;
                        }
                    }
                }

                Refresh();
            });

            AddToolbarButton(execution, "Reset", "↶", "#A8B9CB", reset);
            execution.Children.Add(new TextBlock { Text = "Cycle:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            cycle.Width = 30;
            cycle.Background = Brushes.Transparent;
            cycle.BorderThickness = new Thickness(0);
            cycle.VerticalAlignment = VerticalAlignment.Center;
            execution.Children.Add(cycle);
            execution.Children.Add(new TextBlock { Text = "ms", VerticalAlignment = VerticalAlignment.Center });
            var zoom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            AddToolbarButton(zoom, "", "⊖", "#E5EDF5", () => Zoom(1 / 1.15), "Zoom out");
            zoomLabel = new TextBlock { Text = "100%", VerticalAlignment = VerticalAlignment.Center };
            zoom.Children.Add(zoomLabel);
            AddToolbarButton(zoom, "", "⊕", "#E5EDF5", () => Zoom(1.15), "Zoom in");
            DockPanel.SetDock(zoom, Dock.Right);
            tools.Children.Add(zoom);
            tools.Children.Add(execution);
            AddMenuAction("ViewMenu", "Zoom in", () => Zoom(1.15));
            AddMenuAction("ViewMenu", "Zoom out", () => Zoom(1 / 1.15));
            AddMenuAction("ViewMenu", "Actual size", () => Zoom(1 / scale.ScaleX));
            AddToolbarDivider(root);
            var editor = new WrapPanel
            {
                Margin = new Thickness(4)
            };

            DockPanel.SetDock(editor, Dock.Top);
            root.Children.Add(editor);
            AddToolbarButton(editor, "Rung", "+", "#E5EDF5", () => Edit(() =>
            {
                project.Rungs.Add(new Rung());
                selectedRung = project.Rungs.Count - 1;
                selectedBranch = 0;
            }), vertical: true);

            AddToolbarButton(editor, "Branch", "⑂", "#E5EDF5", () => Edit(() =>
            {
                Current().Branches.Add(new());
                selectedBranch = Current().Branches.Count - 1;
            }), vertical: true);

            var legacy = new WrapPanel();
            legacy.Children.Add(new TextBlock { Text = "Instruction: ", VerticalAlignment = VerticalAlignment.Center });
            legacy.Children.Add(kind);
            legacy.Children.Add(new TextBlock { Text = " Operand: ", VerticalAlignment = VerticalAlignment.Center });
            legacy.Children.Add(operand);
            legacy.Children.Add(new TextBlock { Text = " Preset: ", VerticalAlignment = VerticalAlignment.Center });
            legacy.Children.Add(preset);
            AddButton(legacy, "Insert", () => Edit(() => Current().Branches[selectedBranch].Insert(Math.Clamp(selectedInstruction + 1, 0, Current().Branches[selectedBranch].Count), new Instruction
            {
                Kind = (Op)kind.SelectedItem,
                Name = operand.Text.Trim(),
                Preset = int.TryParse(preset.Text, out int p) ? Math.Max(1, p) : 1000
            })));

            legacy.Children.Add(coil);
            AddButton(legacy, "Set coil", () => Edit(() =>
            {
                Current().Output = operand.Text.Trim();
                Current().Coil = (Coil)coil.SelectedItem;
            }));

            AddMenuAction("EditMenu", "Delete instruction", () => Edit(() =>
            {
                var b = Current().Branches[selectedBranch];
                if (selectedInstruction >= 0 && selectedInstruction < b.Count)
                    b.RemoveAt(selectedInstruction);
            }));

            AddMenuAction("EditMenu", "Delete branch", () => Edit(() =>
            {
                if (Current().Branches.Count > 1)
                    BranchEditing.RemoveBranch(Current(), selectedBranch);

                selectedBranch = 0;
            }));

            AddMenuAction("EditMenu", "Delete rung", () => Edit(() =>
            {
                project.Rungs.RemoveAt(selectedRung);
                if (project.Rungs.Count == 0)
                    project.Rungs.Add(new());
            }));

            AddMenuAction("ProjectMenu", "Variables", ShowVariables);
            AddMenuAction("ProjectMenu", "New function block", CreateDefinition);
            AddMenuAction("EditMenu", "Advanced insertion", () =>
            {
                var dialog = new Window { Title = "Advanced insertion", Owner = this, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = legacy, Background = Background, Foreground = Foreground };
                dialog.ShowDialog();
                dialog.Content = null;
            });
            var toolbox = editor;
            var timers = new List<(string, Action)>();
            var counters = new List<(string, Action)>();
            foreach (Op op in Enum.GetValues<Op>().Where(o => o != Op.Parallel && o != Op.UserBlock))
            {
                var tool = new Button
                {
                    Content = new Viewbox { Width = 38, Height = 35, Child = InstructionIcon(op.ToString()) },
                    Margin = new Thickness(2),
                    Padding = new Thickness(3),
                    ToolTip = InstructionHint(op)
                };

                Point? origin = null;
                tool.PreviewMouseLeftButtonDown += (_, e) => origin = e.GetPosition(tool);
                tool.PreviewMouseLeftButtonUp += (_, _) => origin = null;
                tool.PreviewMouseMove += (_, e) =>
                {
                    if (running || inlineEditor != null || origin == null || e.LeftButton != MouseButtonState.Pressed)
                        return;

                    Point pos = e.GetPosition(tool);
                    if (Math.Abs(pos.X - origin.Value.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(pos.Y - origin.Value.Y) < SystemParameters.MinimumVerticalDragDistance)
                        return;

                    origin = null;
                    DragDrop.DoDragDrop(tool, new DataObject("PLC.Op", op.ToString()), DragDropEffects.Copy);
                };

                Action insert = () => Edit(() =>
                {
                    var branch = Current().Branches[selectedBranch];
                    int index = Math.Clamp(selectedInstruction + 1, 0, branch.Count);
                    branch.Insert(index, new Instruction
                    {
                        Kind = op,
                        Name = op is Op.NO or Op.NC ? "NewInput" : op + "1",
                        Preset = 1000
                    });
                    selectedInstruction = index;
                });
                tool.Click += (_, _) => insert();
                if (op is Op.NO or Op.NC)
                {
                    tool.Style = (Style)FindResource("CompactToolbarButton");
                    tool.Height = 64;
                    toolbox.Children.Add(tool);
                }
                else if (op.ToString().StartsWith("T"))
                    timers.Add((op.ToString(), insert));
                else
                    counters.Add((op.ToString(), insert));
            }

            AddToolbarMenu(editor, "Coil", "( )", Enum.GetValues<Coil>().Select(mode => (mode.ToString(), (Action)(() => Edit(() => Current().Coil = mode)))));
            AddToolbarMenu(editor, "Timers", "◴", timers);
            AddToolbarMenu(editor, "Counters", "#", counters);
            AddToolbarMenu(editor, "Functions", "◇", new (string, Action)[] { ("Insert function block", InsertUserBlock), ("New function block", CreateDefinition) });
            AddToolbarMenu(editor, "Delete", "▤", new (string, Action)[] { ("Instruction", () => InvokeEditMenu("Delete instruction")), ("Branch", () => InvokeEditMenu("Delete branch")), ("Rung", () => InvokeEditMenu("Delete rung")) });

            var workspace = new Grid
            {
                Margin = new Thickness(4, 2, 4, 4)
            };

            workspace.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });

            workspace.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(6)
            });

            workspace.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(220),
                MinWidth = 150
            });

            root.Children.Add(workspace);
            var panelBackground = new SolidColorBrush(Color.FromRgb(19, 28, 37));
            var panelBorder = new SolidColorBrush(Color.FromRgb(48, 64, 78));
            var side = new ScrollViewer
            {
                Content = monitor,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var ioPanel = new Border
            {
                Background = panelBackground,
                BorderBrush = panelBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                Child = BuildSimulationPanel(side)
            };

            Grid.SetColumn(ioPanel, 2);
            workspace.Children.Add(ioPanel);
            var splitter = new GridSplitter
            {
                Width = 6,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext
            };

            Grid.SetColumn(splitter, 1);
            workspace.Children.Add(splitter);
            PreviewKeyDown += EditorKeys;
            diagram.Background = panelBackground;
            diagram.LayoutTransform = scale;
            diagram.HorizontalAlignment = HorizontalAlignment.Left;
            diagram.VerticalAlignment = VerticalAlignment.Top;
            diagram.Focusable = true;
            ladderScroll = new ScrollViewer
            {
                Content = diagram,
                Background = panelBackground,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Top,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            ladderScroll.ScrollChanged += (_, e) =>
            {
                if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0)
                {
                    lock (gate)
                    {
                        Draw();
                    }
                }
            };

            var ladderPanel = new Border
            {
                Background = panelBackground,
                BorderBrush = panelBorder,
                BorderThickness = new Thickness(1),
                Child = ladderScroll
            };

            BuildProjectWorkspace(workspace, ladderPanel);
            LoadExample();
            worker = new Thread(Loop)
            {
                IsBackground = true,
                Name = "PLC cyclic task"
            };

            worker.Start();
            var refresh = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };

            refresh.Tick += (_, _) =>
            {
                lock (gate)
                {
                    if (running || fault != null)
                        Refresh();
                }
            };

            refresh.Start();
            Closed += (_, _) =>
            {
                refresh.Stop();
                StopExternalLink();
                lock (gate) closing = true;
                worker.Join(500);
            };
        }

        private static string InstructionHint(Op op)
        {
            return op switch 
            { 
                Op.NO => "Normally open contact",
                Op.NC => "Normally closed contact",
                Op.TON => "On-delay timer", 
                Op.TOF => "Off-delay timer",
                Op.TP => "Pulse timer",
                Op.CTU => "Count up",
                Op.CTD => "Count down", 
                _ => op.ToString() 
            } + " — click to insert or drag onto ladder";
        }

        private static FrameworkElement InstructionIcon(string name)
        {
            var panel = new StackPanel
            {
                Width = 48
            };

            var image = new Canvas
            {
                Width = 48,
                Height = 34
            };

            Brush ink = Brushes.AliceBlue;
            string geometry;
            if (name is "NO" or "NC")
            {
                geometry = "M 2,17 H 17 M 31,17 H 46 M 17,6 V 28 M 31,6 V 28";
                if (name == "NC")
                    geometry += " M 14,30 L 34,4";
            }
            else if (name is "Normal" or "Set" or "Reset")
            {
                geometry = "M 2,17 H 13 M 35,17 H 46 M 18,6 Q 5,17 18,28 M 30,6 Q 43,17 30,28";
            }
            else
            {
                geometry = "M 9,2 H 39 V 32 H 9 Z M 2,10 H 9 M 2,24 H 9 M 39,10 H 46";
            }

            image.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(geometry),
                Stroke = ink,
                StrokeThickness = 1.6
            });

            string inner = name switch { "Set" => "S", "Reset" => "R", "Normal" or "NO" or "NC" => "", _ => name };
            if (inner.Length > 0)
            {
                var text = new TextBlock
                {
                    Text = inner,
                    Width = 48,
                    TextAlignment = TextAlignment.Center,
                    Foreground = ink,
                    FontSize = 10
                };

                Canvas.SetTop(text, 10);
                image.Children.Add(text);
            }

            panel.Children.Add(image);
            panel.Children.Add(new TextBlock
            {
                Text = name == "Normal" ? "Coil" : name,
                HorizontalAlignment = HorizontalAlignment.Center,
                FontSize = 11,
                Foreground = ink
            });
            return panel;
        }

        private void Loop()
        {
            while (true)
            {
                int delay = 10;
                lock (gate)
                {
                    if (closing)
                        return;

                    if (running)
                    {
                        delay = project.CycleMs;
                        try
                        {
                            runtime.Scan(project);
                        }
                        catch (Exception ex)
                        {
                            fault = ex.Message;
                            running = false;
                        }
                    }
                }

                Thread.Sleep(delay);
            }
        }

        private bool Validate()
        {
            if (!int.TryParse(cycle.Text, out int ms) || ms < 1 || ms > 10000 || project.Rungs.Any(r => string.IsNullOrWhiteSpace(r.Output) || r.Branches.Count == 0 || r.Branches.Any(b => b.Count == 0 || b.SelectMany(i => i.Descendants()).Any(i => i.Kind == Op.Parallel ? i.Paths.Count < 2 || i.Paths.Any(p => p.Count == 0) : string.IsNullOrWhiteSpace(i.Name) || i.Preset < 1))))
            {
                MessageBox.Show("Set a valid cycle (1–10000 ms), coil name and at least one instruction in every branch.");
                return false;
            }

            try
            {
                runtime.ValidateBlocks(project);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return false;
            }

            project.CycleMs = ms;
            fault = null;
            return true;
        }

        private void AddMenuAction(string menuName, string label, Action action)
        {
            if (FindName(menuName) is MenuItem menu)
            {
                var item = new MenuItem
                {
                    Header = label
                };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
        }

        private void AddButton(Panel panel, string label, Action action)
        {
            var b = new Button
            {
                Content = label,
                Margin = new Thickness(2),
                Padding = new Thickness(7, 4, 7, 4)
            };

            b.Click += (_, _) => action();
            panel.Children.Add(b);
        }

        private TextBlock? zoomLabel;

        private void AddToolbarDivider(DockPanel root)
        {
            var line = new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(53, 65, 80)), Margin = new Thickness(4, 0, 4, 0) };
            DockPanel.SetDock(line, Dock.Top);
            root.Children.Add(line);
        }

        private Button AddToolbarButton(Panel panel, string label, string glyph, string color, Action action, string? tooltip = null, bool vertical = false)
        {
            var content = new StackPanel { Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new TextBlock { Text = glyph, FontSize = vertical ? 19 : 15, Foreground = (Brush)new BrushConverter().ConvertFromString(color)!, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, vertical ? 0 : 5, vertical ? 4 : 0) });
            if (label.Length > 0)
                content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button { Style = (Style)FindResource("CompactToolbarButton"), Content = content, Height = vertical ? 64 : 38, ToolTip = tooltip ?? label };
            button.Click += (_, _) => action();
            panel.Children.Add(button);
            return button;
        }

        private void AddToolbarMenu(Panel panel, string label, string glyph, IEnumerable<(string Label, Action Action)> entries)
        {
            var menu = new ContextMenu();
            foreach (var entry in entries)
            {
                var item = new MenuItem { Header = entry.Label };
                item.Click += (_, _) => entry.Action();
                menu.Items.Add(item);
            }
            var button = AddToolbarButton(panel, label + " ⌄", glyph, "#E5EDF5", () => menu.IsOpen = true, label, true);
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.ContextMenu = menu;
        }

        private void InvokeEditMenu(string label)
        {
            var item = EditMenu.Items.OfType<MenuItem>().FirstOrDefault(i => Equals(i.Header, label));
            item?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        private void Zoom(double factor)
        {
            scale.ScaleX = Math.Clamp(scale.ScaleX * factor, .5, 2.5);
            scale.ScaleY = scale.ScaleX;
            if (zoomLabel != null)
                zoomLabel.Text = $"{scale.ScaleX:P0}";
            lock (gate)
            {
                Draw();
            }
        }

        private Rung Current() => project.Rungs[selectedRung];

        private string Serialize() => JsonSerializer.Serialize(project, new JsonSerializerOptions
        {
            WriteIndented = true
        });

        private void Edit(Action action)
        {
            lock (gate)
            {
                if (running || inlineEditor != null)
                {
                    MessageBox.Show("Pause the PLC and finish the inline edit before editing.");
                    return;
                }

                undo.Push(Serialize());
                redo.Clear();
                action();
                DeclareVariables();
                runtime.Reset();
                selectedRung = Math.Clamp(selectedRung, 0, project.Rungs.Count - 1);
                selectedBranch = Math.Clamp(selectedBranch, 0, Current().Branches.Count - 1);
                selectedInstruction = Math.Clamp(selectedInstruction, -1, Current().Branches[selectedBranch].Count - 1);
                Refresh();
                RefreshProjectExplorer();
            }
        }

        private void LoadDemo(string name)
        {
            lock (gate)
            {
                if (running || inlineEditor != null)
                    return;
                if (MessageBox.Show("Replace the current project with " + name + "? Save any changes first.", "Load example", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;
                project = DemoExamples.Create(name);
                undo.Clear();
                redo.Clear();
                ResetEditor();
            }
        }

        private void LoadExample()
        {
            project = TrafficExample.Create();
            undo.Clear();
            redo.Clear();
            ResetEditor();
        }

        private void ResetEditor()
        {
            running = false;
            CloseDefinitionTabs();
            inlineEditor = null;
            runtime.Reset();
            DeclareVariables();
            fault = null;
            selectedRung = selectedBranch = 0;
            selectedInstruction = -1;
            cycle.Text = project.CycleMs.ToString();
            RefreshProjectExplorer();
            Refresh();
        }

        private void Refresh()
        {
            lock (gate)
            {
                Draw();
                UpdateMonitor();
                UpdateTrafficPanel();
                SetStatus(fault ?? $"{(running ? "RUN" : "STOP / PAUSE")} | Cyclic task: {project.CycleMs} ms | Scans: {runtime.Scans}");
            }
        }

        private void Line(double x, double y, double x2, double y2, Brush brush)
        {
            diagram.Children.Add(new System.Windows.Shapes.Line
            {
                X1 = x,
                Y1 = y,
                X2 = x2,
                Y2 = y2,
                Stroke = brush,
                StrokeThickness = 2,
                IsHitTestVisible = false
            });
        }

        private void Label(string text, double x, double y, Brush brush, Action? select = null)
        {
            var t = new TextBlock
            {
                Text = text,
                Foreground = brush,
                Background = Brushes.Transparent,
                Padding = new Thickness(3)
            };

            Canvas.SetLeft(t, x);
            Canvas.SetTop(t, y);
            if (select != null)
                t.MouseLeftButtonDown += (_, _) => select();

            diagram.Children.Add(t);
        }

        private void EditableLabel(string text, double x, double y, Brush brush, Action select, Action<string> commit, Func<string, bool> valid)
        {
            var label = new TextBlock
            {
                Text = text,
                Foreground = brush,
                Background = Brushes.Transparent,
                Padding = new Thickness(3),
                ToolTip = "Double-click to edit"
            };

            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, y);
            label.MouseLeftButtonDown += (_, e) =>
            {
                select();
                if (e.ClickCount != 2 || running || inlineEditor != null)
                    return;

                e.Handled = true;
                var box = new TextBox
                {
                    Text = text,
                    Width = Math.Max(90, label.ActualWidth + 20),
                    Padding = new Thickness(2)
                };

                inlineEditor = box;
                Canvas.SetLeft(box, x);
                Canvas.SetTop(box, y);
                Panel.SetZIndex(box, 100);
                void Finish(bool save)
                {
                    if (inlineEditor != box)
                        return;

                    string value = box.Text.Trim();
                    if (save && !valid(value))
                    {
                        box.BorderBrush = Brushes.OrangeRed;
                        box.ToolTip = "Enter a valid non-empty name or positive integer.";
                        return;
                    }

                    inlineEditor = null;
                    diagram.Children.Remove(box);
                    if (save && value != text && !running)
                        Edit(() => commit(value));
                    else
                        Draw();
                }

                box.PreviewKeyDown += (_, key) =>
                {
                    if (key.Key == Key.Enter || key.Key == Key.Escape)
                    {
                        key.Handled = true;
                        Finish(key.Key == Key.Enter);
                    }
                };

                box.LostKeyboardFocus += (_, _) => Finish(true);
                diagram.Children.Add(box);
                box.Focus();
                box.SelectAll();
            };
            diagram.Children.Add(label);
        }

        private void InstructionMenu(double x, double y, int r, int b, int i, double width = 125)
        {
            var branch = project.Rungs[r].Branches[b];
            var hit = new Border
            {
                Width = width,
                Height = 30,
                Background = Brushes.Transparent,
                ToolTip = "Right-click to edit instruction"
            };

            Canvas.SetLeft(hit, x);
            Canvas.SetTop(hit, y - 15);
            // Place behind labels so inline editing remains available.
            Panel.SetZIndex(hit, -1);
            hit.AllowDrop = true;
            Point? origin = null;
            hit.MouseLeftButtonDown += (_, e) =>
            {
                selectedRung = r;
                selectedBranch = b;
                selectedInstruction = i < branch.Count ? i : -1;
                origin = e.GetPosition(hit);
                hit.BorderBrush = Brushes.Gold;
                hit.BorderThickness = new Thickness(1);
                diagram.Focus();
            };

            hit.MouseLeftButtonUp += (_, _) =>
            {
                origin = null;
                Draw();
            };

            hit.MouseMove += (_, e) =>
            {
                if (running || inlineEditor != null || origin == null || e.LeftButton != MouseButtonState.Pressed || i >= branch.Count)
                    return;

                Point pos = e.GetPosition(hit);
                if (Math.Abs(pos.X - origin.Value.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(pos.Y - origin.Value.Y) < SystemParameters.MinimumVerticalDragDistance)
                    return;

                origin = null;
                DragDrop.DoDragDrop(hit, new DataObject("PLC.Move", $"{r},{b},{i}"), DragDropEffects.Move);
                Draw();
            };

            hit.DragOver += (_, e) =>
            {
                e.Effects = running || inlineEditor != null ? DragDropEffects.None : e.Data.GetDataPresent("PLC.Op") ? DragDropEffects.Copy : e.Data.GetDataPresent("PLC.Move") ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };

            hit.Drop += (_, e) =>
            {
                if (running || inlineEditor != null)
                    return;

                int index = Math.Min(branch.Count, i + (e.GetPosition(hit).X > hit.Width / 2 ? 1 : 0));
                if (e.Data.GetData("PLC.Op") is string name && Enum.TryParse<Op>(name, out var op))
                    Edit(() =>
                    {
                        branch.Insert(index, new Instruction
                        {
                            Kind = op,
                            Name = op is Op.NO or Op.NC ? "NewInput" : op + "1"
                        });
                        selectedRung = r;
                        selectedBranch = b;
                        selectedInstruction = index;
                    });
                else if (e.Data.GetData("PLC.Move") is string source)
                {
                    var parts = source.Split(',');
                    if (parts.Length != 3 || !int.TryParse(parts[0], out int sr) || !int.TryParse(parts[1], out int sb) || !int.TryParse(parts[2], out int si))
                        return;

                    if (sr < 0 || sr >= project.Rungs.Count || sb < 0 || sb >= project.Rungs[sr].Branches.Count)
                        return;

                    var from = project.Rungs[sr].Branches[sb];
                    if (si < 0 || si >= from.Count)
                        return;

                    Edit(() =>
                    {
                        var instruction = from[si];
                        from.RemoveAt(si);
                        if (from == branch && si < index)
                            index--;

                        branch.Insert(index, instruction);
                        selectedRung = r;
                        selectedBranch = b;
                        selectedInstruction = index;
                    });
                }

                e.Handled = true;
            };

            var menu = new ContextMenu();
            void Add(ItemsControl parent, string title, Action action, bool enabled = true)
            {
                var item = new MenuItem
                {
                    Header = title,
                    IsEnabled = enabled
                };

                item.Click += (_, _) => Edit(action);
                parent.Items.Add(item);
            }

            void InsertMenu(string title, int index)
            {
                var parent = new MenuItem
                {
                    Header = title
                };

                foreach (Op op in Enum.GetValues<Op>().Where(o => o != Op.Parallel && o != Op.UserBlock))
                    Add(parent, op.ToString(), () => branch.Insert(index, new Instruction
                    {
                        Kind = op,
                        Name = op == Op.NO || op == Op.NC ? "NewInput" : op + "1"
                    }));

                menu.Items.Add(parent);
            }

            InsertMenu("Insert before", i);
            if (i < branch.Count)
            {
                InsertMenu("Insert after", i + 1);
                var change = new MenuItem
                {
                    Header = "Change instruction type"
                };

                foreach (Op op in Enum.GetValues<Op>().Where(o => o != Op.Parallel && o != Op.UserBlock))
                    Add(change, op.ToString(), () => branch[i].Kind = op);

                menu.Items.Add(change);
                if (branch[i].Kind == Op.Parallel)
                {
                    var paths = new MenuItem
                    {
                        Header = "Edit nested paths"
                    };

                    paths.Click += (_, _) => ShowPaths(branch[i]);
                    menu.Items.Add(paths);
                }
                else
                {
                    Add(menu, "Wrap in parallel group", () =>
                    {
                        var original = branch[i];
                        branch[i] = new Instruction
                        {
                            Kind = Op.Parallel,
                            Name = "Parallel",
                            Paths = new()
                            {
                                new()
                                {
                                    original
                                },
                                new()
                                {
                                    new Instruction
                                    {
                                        Name = "NewInput"
                                    }
                                }
                            }
                        };
                    });

                    if (branch[i].Kind is not (Op.NO or Op.NC))
                    {
                        var pins = new MenuItem
                        {
                            Header = "Edit pin bindings"
                        };

                        pins.Click += (_, _) => ShowPins(branch[i]);
                        menu.Items.Add(pins);
                    }
                }

                Add(menu, "Move left", () => (branch[i - 1], branch[i]) = (branch[i], branch[i - 1]), i > 0);
                Add(menu, "Move right", () => (branch[i + 1], branch[i]) = (branch[i], branch[i + 1]), i + 1 < branch.Count);
                Add(menu, "Delete instruction", () => branch.RemoveAt(i));
            }

            Add(menu, "Add parallel branch", () => project.Rungs[r].Branches.Add(new()));
            Add(menu, "Delete branch", () => BranchEditing.RemoveBranch(project.Rungs[r], b), project.Rungs[r].Branches.Count > 1);
            Add(menu, "Insert network above", () => project.Rungs.Insert(r, new Rung()));
            Add(menu, "Insert network below", () => project.Rungs.Insert(r + 1, new Rung()));
            Add(menu, "Delete network", () =>
            {
                project.Rungs.RemoveAt(r);
                if (project.Rungs.Count == 0)
                    project.Rungs.Add(new());
            });

            hit.ContextMenu = menu;
            hit.ContextMenuOpening += (_, e) =>
            {
                if (running || inlineEditor != null)
                {
                    e.Handled = true;
                    return;
                }

                selectedRung = r;
                selectedBranch = b;
                selectedInstruction = i < branch.Count ? i : -1;
            };
            diagram.Children.Add(hit);
        }

        private void EditorKeys(object sender, KeyEventArgs e)
        {
            if (inlineEditor != null || Keyboard.FocusedElement is TextBox or ComboBox)
                return;

            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
            {
                Restore(undo, redo);
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y)
            {
                Restore(redo, undo);
                e.Handled = true;
            }
            else if (!running && e.Key == Key.Delete && selectedInstruction >= 0 && selectedInstruction < Current().Branches[selectedBranch].Count)
            {
                Edit(() => Current().Branches[selectedBranch].RemoveAt(selectedInstruction));
                e.Handled = true;
            }
        }

        private static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value);

        private void Draw()
        {
            if (inlineEditor != null || diagram.IsMouseCaptureWithin)
                return;

            diagram.Children.Clear();
            double viewportWidth = ladderScroll?.ViewportWidth ?? 0;
            double viewportHeight = ladderScroll?.ViewportHeight ?? 0;
            double availableWidth = double.IsFinite(viewportWidth) ? viewportWidth / scale.ScaleX : 0;
            double availableHeight = double.IsFinite(viewportHeight) ? viewportHeight / scale.ScaleY : 0;
            double right = Math.Max(Math.Max(650, availableWidth - 20), 365 + 125 * project.Rungs.Select(r => r.Branches.Sum(PathWidth)).DefaultIfEmpty(0).Max());
            double y = 80;
            for (int r = 0; r < project.Rungs.Count; r++)
            {
                int ri = r;
                var rung = project.Rungs[r];
                EditableLabel(string.IsNullOrWhiteSpace(rung.Title) ? $"Network {r + 1}" : rung.Title, 12, y - 65, r == selectedRung ? Brushes.Gold : Ink, () =>
                {
                    selectedRung = ri;
                    selectedBranch = 0;
                    selectedInstruction = -1;
                }, value => rung.Title = value, ValidName);

                EditableLabel(string.IsNullOrWhiteSpace(rung.Comment) ? "Add comment…" : rung.Comment, 12, y - 45, Ink, () =>
                {
                    selectedRung = ri;
                    selectedBranch = 0;
                    selectedInstruction = -1;
                }, value => rung.Comment = value, _ => true);

                double bottom = y + (rung.Branches.Sum(PathRows) - 1) * 75;
                double nextRow = y;
                var branchRows = new List<double>();
                Line(45, y, 45, bottom, Ink);
                var boundaries = new List<double>
                {
                    45
                };

                for (int column = 0; column < rung.Branches[0].Count; column++)
                {
                    double end = boundaries[^1] + 125 * InstructionWidth(rung.Branches[0][column]);
                    for (int branch = 1; branch < rung.Branches.Count; branch++)
                    {
                        var connection = BranchEditing.GetSpan(rung, branch);
                        if (connection.End == column + 1)
                            end = Math.Max(end, JunctionX(rung, connection, true, boundaries) + 125 * PathWidth(rung.Branches[branch]));
                    }
                    boundaries.Add(end);
                }

                if (boundaries.Count > 1)
                    boundaries[^1] = right - 115;

                for (int b = 0; b < rung.Branches.Count; b++)
                {
                    int bi = b;
                    double row = nextRow;
                    branchRows.Add(row);
                    nextRow += PathRows(rung.Branches[b]) * 75;
                    Label("▶", 15, row - 12, r == selectedRung && b == selectedBranch ? Brushes.Gold : Ink, () =>
                    {
                        selectedRung = ri;
                        selectedBranch = bi;
                        selectedInstruction = -1;
                        Draw();
                    });

                    var span = b == 0 ? null : BranchEditing.GetSpan(rung, b);
                    double x = span == null ? 45 : JunctionX(rung, span, true, boundaries);
                    double join = span == null || boundaries.Count == 1 ? right - 115 : JunctionX(rung, span, false, boundaries);
                    if (span != null)
                    {
                        Line(x, y, x, row, Ink);
                        Line(join, y, join, row, Ink);
                    }

                    bool power = runtime.Scans > 0;
                    for (int i = 0; i < rung.Branches[b].Count; i++)
                    {
                        int ii = i;
                        var ins = rung.Branches[b][i];
                        if (ins.Kind == Op.Parallel)
                        {
                            DrawParallel(rung.Branches[b], ins, x, row);
                            if (b == 0)
                                Line(x + 125 * InstructionWidth(ins), row, boundaries[i + 1], row, Ink);
                            x = b == 0 ? boundaries[i + 1] : x + 125 * InstructionWidth(ins);
                            power = runtime.Power.GetValueOrDefault(ins);
                            continue;
                        }

                        double slot = x;
                        x += Math.Max(0, ins.LayoutOffset);
                        Line(slot, row, x + (ins.Kind is Op.NO or Op.NC ? 35 : 22), row, power ? Live : Ink);
                        power = runtime.Power.GetValueOrDefault(ins);
                        Brush brush = power ? Live : Ink;
                        EditableLabel(ins.Name, x + 20, row - 37, ri == selectedRung && bi == selectedBranch && ii == selectedInstruction ? Brushes.Gold : Brushes.White, () =>
                        {
                            selectedRung = ri;
                            selectedBranch = bi;
                            selectedInstruction = ii;
                            operand.Text = ins.Name;
                            kind.SelectedItem = ins.Kind;
                            preset.Text = ins.Preset.ToString();
                        }, value =>
                        {
                            ins.Name = value;
                            operand.Text = value;
                        }, ValidName);

                        if (ins.Kind == Op.UserBlock)
                        {
                            var block = new Rectangle
                            {
                                Width = 88,
                                Height = 42,
                                Stroke = brush,
                                IsHitTestVisible = false
                            };

                            Canvas.SetLeft(block, x + 22);
                            Canvas.SetTop(block, row - 20);
                            diagram.Children.Add(block);
                            Label(ins.Definition, x + 23, row - 19, brush, () => ShowUserPins(ins));
                            Label("EN       ENO", x + 23, row + 1, brush);
                        }
                        else if (ins.Kind == Op.NO || ins.Kind == Op.NC)
                        {
                            Line(x + 35, row - 12, x + 35, row + 12, brush);
                            Line(x + 55, row - 12, x + 55, row + 12, brush);
                            if (ins.Kind == Op.NC)
                                Line(x + 32, row + 15, x + 58, row - 15, brush);
                        }
                        else
                        {
                            var block = new Rectangle
                            {
                                Width = 88,
                                Height = 34,
                                Stroke = brush,
                                StrokeThickness = 1.5,
                                IsHitTestVisible = false
                            };

                            Canvas.SetLeft(block, x + 22);
                            Canvas.SetTop(block, row - 17);
                            diagram.Children.Add(block);
                            Label(ins.Kind.ToString(), x + 25, row - 17, brush);
                            Label("IN", x + 24, row + 1, brush);
                            Label("Q", x + 92, row + 1, brush);
                            EditableLabel(ins.Preset.ToString(), x + 65, row - 13, brush, () =>
                            {
                                selectedRung = ri;
                                selectedBranch = bi;
                                selectedInstruction = ii;
                            }, value =>
                            {
                                ins.Preset = int.Parse(value);
                                preset.Text = value;
                            }, value => int.TryParse(value, out int number) && number > 0);
                        }

                        Line(x + (ins.Kind is Op.NO or Op.NC ? 55 : 110), row, b == 0 ? boundaries[i + 1] : slot + 125 * InstructionWidth(ins), row, brush);
                        InstructionMenu(slot, row, ri, bi, ii);
                        if (!running)
                            InstructionPositionHandle(ins, x + 65, row, double.PositiveInfinity, false, $"{ri},{bi},{ii}");

                        x = b == 0 ? boundaries[i + 1] : slot + 125 * InstructionWidth(ins);
                    }

                    Line(x, row, join, row, power ? Live : Ink);
                    InstructionMenu(x, row, ri, bi, rung.Branches[b].Count, Math.Max(0, join - x));
                }

                if (!running)
                    for (int b = 1; b < rung.Branches.Count; b++)
                        RungBranchHandles(rung, b, boundaries, y, branchRows[b]);

                Brush output = runtime.RungPower.GetValueOrDefault(rung) ? Live : Ink;
                Line(right - 115, y, right - 65, y, output);
                EditableLabel(rung.Output, right - 90, y - 38, Brushes.White, () =>
                {
                    selectedRung = ri;
                    selectedBranch = 0;
                    operand.Text = rung.Output;
                    coil.SelectedItem = rung.Coil;
                    selectedInstruction = -1;
                }, value =>
                {
                    rung.Output = value;
                    operand.Text = value;
                }, ValidName);
                Label(rung.Coil == Coil.Normal ? "( )" : rung.Coil == Coil.Set ? "(S)" : "(R)", right - 65, y - 13, output);
                Line(right - 35, y, right, y, output);
                y = bottom + 130;
            }

            Line(45, 20, 45, y - 70, Ink);
            Line(right, 20, right, y - 70, Ink);
            diagram.Width = right + 20;
            diagram.Height = Math.Max(y + 30, availableHeight);
        }

        private readonly Dictionary<string, CheckBox> inputControls = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> outputControls = new(StringComparer.OrdinalIgnoreCase);

        private void UpdateMonitor()
        {
            var outputs = project.Modules.SelectMany(m => m.Channels).Where(c => c.Output).Select(c => c.Variable)
                .Concat(project.Rungs.Select(r => r.Output))
                .Concat(project.Tasks.SelectMany(t => t.Rungs).Select(r => r.Output))
                .Concat(UserBindings("VAR_OUTPUT"))
                .Concat(AllInstructions().Select(i => i.QOutput))
                .Concat(runtime.Values.Keys.Where(k => k.EndsWith(".Q", StringComparison.OrdinalIgnoreCase)))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

            var names = project.Inputs
                .Concat(project.Modules.SelectMany(m => m.Channels).Where(c => !c.Output && c.Type == PlcType.BOOL).Select(c => c.Variable))
                .Concat(UserBindings("VAR_INPUT"))
                .Concat(AllInstructions().Where(i => i.Kind is Op.CTU or Op.CTD).Select(i => string.IsNullOrWhiteSpace(i.Control) ? i.Name + (i.Kind == Op.CTU ? ".RESET" : ".LOAD") : i.Control))
                .Concat(AllInstructions().Where(i => i.Kind is Op.NO or Op.NC).Select(i => i.Name))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Except(outputs, StringComparer.OrdinalIgnoreCase).ToArray();

            if (!inputControls.Keys.SequenceEqual(names) || !outputControls.Keys.SequenceEqual(outputs))
            {
                monitor.Children.Clear();
                inputControls.Clear();
                outputControls.Clear();
                monitor.Children.Add(new TextBlock
                {
                    Text = "Virtual inputs",
                    Margin = new Thickness(8),
                    FontWeight = FontWeights.Bold
                });

                foreach (string name in names)
                {
                    var c = new CheckBox
                    {
                        Content = name,
                        Margin = new Thickness(8),
                        IsChecked = runtime.Read(name)
                    };

                    c.Click += (_, _) =>
                    {
                        lock (gate) runtime.Values[name] = c.IsChecked == true;
                    };
                    inputControls.Add(name, c);
                    monitor.Children.Add(c);
                }

                monitor.Children.Add(new TextBlock
                {
                    Text = "Output monitor",
                    Margin = new Thickness(8),
                    FontWeight = FontWeights.Bold
                });

                foreach (string name in outputs)
                {
                    var t = new TextBlock
                    {
                        Margin = new Thickness(8)
                    };

                    outputControls.Add(name, t);
                    monitor.Children.Add(t);
                }
            }

            if (blockMonitor.Parent == null)
                monitor.Children.Add(blockMonitor);

            blockMonitor.Text = string.Join("\n", runtime.BlockValues.Concat(runtime.Numbers).Select(p => p.Key + " = " + p.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            foreach (var pair in inputControls)
                pair.Value.IsChecked = runtime.Read(pair.Key);

            foreach (var pair in outputControls)
            {
                pair.Value.Text = pair.Key + " = " + (runtime.Numbers.ContainsKey(pair.Key) || (runtime.Forces.ContainsKey(pair.Key) && project.Variables.Any(v => v.Name.Equals(pair.Key, StringComparison.OrdinalIgnoreCase) && v.Type != PlcType.BOOL)) ? runtime.ReadNumber(pair.Key).ToString(System.Globalization.CultureInfo.InvariantCulture) : runtime.Read(pair.Key).ToString());
                pair.Value.Foreground = runtime.Read(pair.Key) ? Live : Ink;
            }
        }

        private void NewClick(object sender, RoutedEventArgs e)
        {
            lock (gate)
            {
                project = new PlcProject
                {
                    Rungs = new()
                    {
                        new()
                    }
                };

                undo.Clear();
                redo.Clear();
                ResetEditor();
            }
        }

        private void OpenClick(object sender, RoutedEventArgs e)
        {
            var d = new OpenFileDialog
            {
                Filter = "PLC project|*.jplc"
            };

            if (d.ShowDialog() != true)
                return;

            try
            {
                var loaded = JsonSerializer.Deserialize<PlcProject>(File.ReadAllText(d.FileName)) ?? throw new InvalidDataException();
                if (loaded.Rungs.Count == 0 || loaded.Rungs.Any(r => r.Branches.Count == 0))
                    throw new InvalidDataException("Missing rungs or branches.");

                lock (gate)
                {
                    project = loaded;
                    undo.Clear();
                    redo.Clear();
                    ResetEditor();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        private void SaveClick(object sender, RoutedEventArgs e)
        {
            var d = new SaveFileDialog
            {
                Filter = "PLC project|*.jplc",
                DefaultExt = ".jplc"
            };

            if (d.ShowDialog() != true)
                return;

            try
            {
                lock (gate)
                {
                    if (int.TryParse(cycle.Text, out int ms) && ms >= 1 && ms <= 10000)
                        project.CycleMs = ms;

                    File.WriteAllText(d.FileName, Serialize());
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        private void UndoClick(object sender, RoutedEventArgs e) => Restore(undo, redo);

        private void RedoClick(object sender, RoutedEventArgs e) => Restore(redo, undo);

        private void Restore(Stack<string> source, Stack<string> target)
        {
            lock (gate)
            {
                if (running || inlineEditor != null || source.Count == 0)
                    return;

                target.Push(Serialize());
                project = JsonSerializer.Deserialize<PlcProject>(source.Pop())!;
                ResetEditor();
            }
        }

        private void AboutClick(object sender, RoutedEventArgs e) => MessageBox.Show($"JollyPLCSimulator {AppVersion}\nIndependent IEC ladder simulator.", "About");
    }
}

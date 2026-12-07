using System.Windows;
using System.Windows.Controls;
using System.Text.Json;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private IEnumerable<Instruction> AllInstructions() => project.Rungs.SelectMany(r => r.Branches).SelectMany(b => b).SelectMany(i => i.Descendants());

        private void DeclareVariables()
        {
            var names = project.Inputs.Concat(UserBindings("VAR_INPUT")).Concat(UserBindings("VAR_OUTPUT")).Concat(project.Rungs.Select(r => r.Output)).Concat(AllInstructions().Where(i => i.Kind is Op.NO or Op.NC).Select(i => i.Name)).Concat(AllInstructions().SelectMany(i => new[]
            {
                i.Control,
                i.QOutput
            }));

            foreach (string name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
                if (!project.Variables.Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)))
                    project.Variables.Add(new Variable
                    {
                        Name = name
                    });
        }

        private Window Dialog(string title, FrameworkElement content) => new Window
        {
            Owner = this,
            Title = title,
            Width = 720,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = content,
            Background = Background,
            Foreground = Foreground
        };

        private void ShowVariables()
        {
            if (running || inlineEditor != null)
                return;

            var copy = JsonSerializer.Deserialize<List<Variable>>(JsonSerializer.Serialize(project.Variables))!;
            var panel = new DockPanel();
            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            header.Children.Add(new TextBlock
            {
                Text = "Project / Cyclic task / Main / Variable declarations",
                Margin = new Thickness(8)
            });

            header.Children.Add(new TextBlock
            {
                Text = "Numeric values supported; local scope is currently metadata.",
                Margin = new Thickness(8)
            });

            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                ItemsSource = copy,
                CanUserAddRows = true
            };

            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Name",
                Binding = new System.Windows.Data.Binding("Name")
            });

            grid.Columns.Add(new DataGridComboBoxColumn
            {
                Header = "Type",
                ItemsSource = Enum.GetValues<PlcType>(),
                SelectedItemBinding = new System.Windows.Data.Binding("Type")
            });

            grid.Columns.Add(new DataGridComboBoxColumn
            {
                Header = "Scope",
                ItemsSource = new[]
                {
                    "Global",
                    "Local"
                },
                SelectedItemBinding = new System.Windows.Data.Binding("Scope")
            });

            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Initial",
                Binding = new System.Windows.Data.Binding("Initial")
            });

            grid.Columns.Add(new DataGridCheckBoxColumn
            {
                Header = "Retain",
                Binding = new System.Windows.Data.Binding("Retain")
            });

            var window = Dialog("Variable declarations", panel);
            AddButton(header, "Apply", () =>
            {
                grid.CommitEdit();
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                if (copy.Any(v => string.IsNullOrWhiteSpace(v.Name)) || copy.Select(v => v.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != copy.Count)
                {
                    MessageBox.Show("Names must be nonempty and unique.");
                    return;
                }

                window.DialogResult = true;
            });

            panel.Children.Add(grid);
            if (window.ShowDialog() == true)
                Edit(() => project.Variables = copy);
        }

        private void ShowPins(Instruction instruction)
        {
            if (instruction.Kind == Op.UserBlock)
            {
                ShowUserPins(instruction);
                return;
            }

            if (running || inlineEditor != null)
                return;

            var panel = new StackPanel
            {
                Margin = new Thickness(12)
            };

            var control = new TextBox
            {
                Text = instruction.Control
            };

            var output = new TextBox
            {
                Text = instruction.QOutput
            };

            panel.Children.Add(new TextBlock
            {
                Text = "IN: connected to preceding ladder logic"
            });

            if (instruction.Kind is Op.CTU or Op.CTD)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = instruction.Kind == Op.CTU ? "RESET variable" : "LOAD variable"
                });

                panel.Children.Add(control);
            }

            panel.Children.Add(new TextBlock
            {
                Text = "Q output variable (optional)"
            });

            panel.Children.Add(output);
            var window = Dialog("Function block pins", panel);
            AddButton(panel, "Apply", () => window.DialogResult = true);
            if (window.ShowDialog() == true)
                Edit(() =>
                {
                    instruction.Control = control.Text.Trim();
                    instruction.QOutput = output.Text.Trim();
                });
        }

        private void ShowPaths(Instruction instruction)
        {
            if (running || inlineEditor != null)
                return;

            var copy = JsonSerializer.Deserialize<List<List<Instruction>>>(JsonSerializer.Serialize(instruction.Paths))!;
            var root = new DockPanel();
            var toolbar = new StackPanel
            {
                Orientation = Orientation.Horizontal
            };

            DockPanel.SetDock(toolbar, Dock.Top);
            root.Children.Add(toolbar);
            var body = new StackPanel();
            root.Children.Add(new ScrollViewer
            {
                Content = body
            });

            var window = Dialog("Parallel paths", root);
            void Render()
            {
                body.Children.Clear();
                foreach (var path in copy.ToArray())
                {
                    var row = new StackPanel
                    {
                        Margin = new Thickness(8)
                    };

                    body.Children.Add(row);
                    AddButton(row, "Remove path", () =>
                    {
                        if (copy.Count > 2)
                        {
                            copy.Remove(path);
                            Render();
                        }
                    });

                    foreach (var item in path.ToArray())
                    {
                        var line = new WrapPanel();
                        row.Children.Add(line);
                        var type = new ComboBox
                        {
                            ItemsSource = Enum.GetValues<Op>(),
                            SelectedItem = item.Kind,
                            Width = 100
                        };

                        type.SelectionChanged += (_, _) =>
                        {
                            item.Kind = (Op)type.SelectedItem;
                            if (item.Kind == Op.Parallel && item.Paths.Count == 0)
                                item.Paths = new()
                                {
                                    new()
                                    {
                                        new Instruction()
                                    },
                                    new()
                                    {
                                        new Instruction()
                                    }
                                };

                            Render();
                        };

                        line.Children.Add(type);
                        var name = new TextBox
                        {
                            Text = item.Name,
                            Width = 130
                        };

                        name.TextChanged += (_, _) => item.Name = name.Text.Trim();
                        line.Children.Add(name);
                        var pt = new TextBox
                        {
                            Text = item.Preset.ToString(),
                            Width = 65
                        };

                        pt.TextChanged += (_, _) => item.Preset = int.TryParse(pt.Text, out int n) ? n : 0;
                        line.Children.Add(pt);
                        if (item.Kind == Op.Parallel)
                            AddButton(line, "Nested paths", () => EditNested(item));

                        AddButton(line, "Delete", () =>
                        {
                            path.Remove(item);
                            Render();
                        });
                    }

                    AddButton(row, "Add instruction", () =>
                    {
                        path.Add(new Instruction());
                        Render();
                    });
                }
            }

            void EditNested(Instruction item)
            {
                // Nested edits operate on the detached working copy; no project undo until Apply.
                EditPathCopy(item, window);
                Render();
            }

            AddButton(toolbar, "Add path", () =>
            {
                copy.Add(new()
                {
                    new Instruction()
                });

                Render();
            });

            AddButton(toolbar, "Apply", () => window.DialogResult = true);
            Render();
            if (window.ShowDialog() == true)
                Edit(() => instruction.Paths = copy);
        }

        private void EditPathCopy(Instruction item, Window owner)
        {
            var panel = new DockPanel();
            var tools = new StackPanel();
            DockPanel.SetDock(tools, Dock.Top);
            panel.Children.Add(tools);
            var text = new TextBox
            {
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Text = JsonSerializer.Serialize(item.Paths, new JsonSerializerOptions
                {
                    WriteIndented = true
                })
            };

            panel.Children.Add(text);
            var dialog = Dialog("Nested path structure", panel);
            dialog.Owner = owner;
            AddButton(tools, "Apply", () =>
            {
                try
                {
                    var paths = JsonSerializer.Deserialize<List<List<Instruction>>>(text.Text);
                    if (paths == null || paths.Count < 2 || paths.Any(p => p.Count == 0))
                        throw new InvalidOperationException("At least two nonempty paths required.");

                    item.Paths = paths;
                    dialog.DialogResult = true;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message);
                }
            });

            dialog.ShowDialog();
        }
    }
}

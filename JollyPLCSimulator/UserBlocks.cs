using System.Windows;
using System.Windows.Controls;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private readonly TextBlock blockMonitor = new()
        {
            Margin = new Thickness(8),
            TextWrapping = TextWrapping.Wrap
        };

        private IEnumerable<string> UserBindings(string direction)
        {
            foreach (var instruction in AllInstructions().Where(i => i.Kind == Op.UserBlock))
            {
                StructuredText code;
                try
                {
                    code = GetBlockCode(instruction);
                }
                catch
                {
                    continue;
                }

                foreach (var pin in code.Variables.Where(v => v.Direction == direction))
                    if (instruction.Bindings.TryGetValue(pin.Name, out string? value) && !string.IsNullOrWhiteSpace(value) && !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) && !value.Equals("TRUE", StringComparison.OrdinalIgnoreCase) && !value.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
                        yield return value;
            }
        }

        private StructuredText GetBlockCode(Instruction instruction) => new(project.Definitions.First(d => d.Kind == PouKind.FunctionBlock && d.Name.Equals(instruction.Definition, StringComparison.OrdinalIgnoreCase)));

        private void InsertUserBlock()
        {
            if (running || inlineEditor != null)
                return;

            var panel = new StackPanel
            {
                Margin = new Thickness(12)
            };

            var definitions = new ComboBox
            {
                ItemsSource = project.Definitions.Where(d => d.Kind == PouKind.FunctionBlock).Select(d => d.Name).ToArray(),
                SelectedIndex = 0
            };

            panel.Children.Add(new TextBlock
            {
                Text = "Function block type"
            });

            panel.Children.Add(definitions);
            var window = Dialog("Insert function block", panel);
            AddButton(panel, "Insert", () =>
            {
                if (definitions.SelectedItem != null)
                    window.DialogResult = true;
            });

            if (window.ShowDialog() != true)
                return;

            string type = (string)definitions.SelectedItem;
            int number = 1;
            while (AllInstructions().Any(i => i.Name.Equals(type + number, StringComparison.OrdinalIgnoreCase)))
                number++;

            var instruction = new Instruction
            {
                Kind = Op.UserBlock,
                Name = type + number,
                Definition = type
            };

            Edit(() =>
            {
                var branch = Current().Branches[selectedBranch];
                selectedInstruction = Math.Clamp(selectedInstruction + 1, 0, branch.Count);
                branch.Insert(selectedInstruction, instruction);
            });

            ShowUserPins(instruction);
        }

        private void ShowUserPins(Instruction instruction)
        {
            if (running || inlineEditor != null)
                return;

            StructuredText code;
            try
            {
                code = GetBlockCode(instruction);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
                return;
            }

            var panel = new StackPanel
            {
                Margin = new Thickness(12)
            };

            panel.Children.Add(new TextBlock
            {
                Text = "EN / ENO: ladder continuity. Unpowered blocks retain state."
            });

            var fields = new Dictionary<string, TextBox>();
            foreach (var pin in code.Variables.Where(v => v.Direction != "VAR"))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = $"{pin.Direction}: {pin.Name} ({pin.Type})"
                });

                var field = new TextBox
                {
                    Text = instruction.Bindings.GetValueOrDefault(pin.Name, ""),
                    IsEnabled = true
                };

                fields.Add(pin.Name, field);
                panel.Children.Add(field);
            }

            var window = Dialog(instruction.Name + " – pin bindings", new ScrollViewer
            {
                Content = panel
            });

            AddButton(panel, "Apply", () => window.DialogResult = true);
            if (window.ShowDialog() == true)
                Edit(() => instruction.Bindings = fields.Where(p => p.Value.IsEnabled && !string.IsNullOrWhiteSpace(p.Value.Text)).ToDictionary(p => p.Key, p => p.Value.Text.Trim()));
        }
    }
}

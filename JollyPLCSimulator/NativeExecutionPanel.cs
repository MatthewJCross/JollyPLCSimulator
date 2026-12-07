using System.IO;
using System.Windows;
using System.Windows.Controls;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private UIElement NativeExecutionPanel(AutomationImport imported)
        {
            var panel = new StackPanel { Margin = new Thickness(8) };
            var files = new ComboBox { ItemsSource = imported.Files.Where(f => Path.GetExtension(f.Path).Equals(".ld", StringComparison.OrdinalIgnoreCase)).ToList(), DisplayMemberPath = "Path" };
            var scope = new TextBox();
            var symbol = new TextBox();
            var value = new TextBox { Text = "False" };
            var validate = new Button { Content = "Validate / reset offline session" };
            var scan = new Button { Content = "Single scan", IsEnabled = false };
            var write = new Button { Content = "Write simulated variable", IsEnabled = false };
            var read = new Button { Content = "Read simulated variable", IsEnabled = false };
            var result = CodeBox("");
            result.IsReadOnly = true;
            result.Height = 300;
            NativeMemory? memory = null;
            NativeExecution? execution = null;
            panel.Children.Add(new TextBlock { Text = "Offline single-row BOOL execution only. No hardware connection. Initial values default to false." });
            panel.Children.Add(files);
            panel.Children.Add(new TextBlock { Text = "Variable scope" });
            panel.Children.Add(scope);
            panel.Children.Add(validate);
            panel.Children.Add(new TextBlock { Text = "Symbolic variable path" });
            panel.Children.Add(symbol);
            panel.Children.Add(value);
            panel.Children.Add(write);
            panel.Children.Add(read);
            panel.Children.Add(scan);
            panel.Children.Add(result);
            void Invalidate()
            {
                execution = null;
                scan.IsEnabled = false;
                write.IsEnabled = false;
                read.IsEnabled = false;
            }
            files.SelectionChanged += (_, _) =>
            {
                Invalidate();
                scope.Text = Path.GetDirectoryName((files.SelectedItem as ImportedSource)?.Path ?? "") ?? "";
            };
            scope.TextChanged += (_, _) => Invalidate();
            validate.Click += (_, _) =>
            {
                Invalidate();
                try
                {
                    if (files.SelectedItem is not ImportedSource file)
                    {
                        return;
                    }
                    memory = NativeMemory.Read(imported.Files);
                    execution = new NativeExecution(memory, scope.Text, file.Text);
                    scan.IsEnabled = execution.Diagnostics.Count == 0;
                    write.IsEnabled = scan.IsEnabled;
                    read.IsEnabled = scan.IsEnabled;
                    result.Text = scan.IsEnabled ? "Validated restricted program." : string.Join(Environment.NewLine, execution.Diagnostics);
                }
                catch (Exception ex)
                {
                    result.Text = ex.Message;
                }
            };
            scan.Click += (_, _) =>
            {
                try
                {
                    result.Text = $"Executed {execution!.Scan()} networks.";
                }
                catch (Exception ex)
                {
                    Invalidate();
                    result.Text = ex.Message;
                }
            };
            write.Click += (_, _) => result.Text = memory!.TryWrite(scope.Text, symbol.Text.Trim(), value.Text.Trim()) ? "Written." : "Invalid variable or value.";
            read.Click += (_, _) => result.Text = memory!.ReadValue(scope.Text, symbol.Text.Trim()) ?? "No stored value.";
            files.SelectedIndex = 0;
            return new ScrollViewer { Content = panel };
        }
    }
}

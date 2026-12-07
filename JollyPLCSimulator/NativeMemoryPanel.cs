using System.Windows;
using System.Windows.Controls;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private UIElement NativeMemoryPanel(AutomationImport imported)
        {
            var memory = NativeMemory.Read(imported.Files);
            var panel = new DockPanel();
            var controls = new StackPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(controls, Dock.Top);
            panel.Children.Add(controls);
            controls.Children.Add(new TextBlock { Text = $"{memory.Variables.Count} variables, {memory.Types.Count} types. Offline memory inspection only." });
            var scope = new ComboBox { ItemsSource = memory.Variables.Select(v => v.Scope).Distinct().OrderBy(x => x).ToList() };
            var path = new TextBox { Text = "" };
            var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
            controls.Children.Add(new TextBlock { Text = "Scope" });
            controls.Children.Add(scope);
            controls.Children.Add(new TextBlock { Text = "Symbolic path (e.g. Silence[0])" });
            controls.Children.Add(path);
            var resolve = new Button { Content = "Resolve type" };
            controls.Children.Add(resolve);
            controls.Children.Add(result);
            resolve.Click += (_, _) => result.Text = memory.ResolveType(scope.SelectedItem as string ?? "", path.Text.Trim()) ?? "Unresolved or ambiguous symbol";
            scope.SelectedIndex = 0;
            var tabs = new TabControl();
            panel.Children.Add(tabs);
            var variables = new DataGrid { ItemsSource = memory.Variables, IsReadOnly = true, AutoGenerateColumns = true };
            var types = new DataGrid { ItemsSource = memory.Types, IsReadOnly = true, AutoGenerateColumns = true };
            variables.SelectionChanged += (_, _) =>
            {
                if (variables.SelectedItem is NativeDeclaration entry)
                {
                    scope.SelectedItem = entry.Scope;
                    path.Text = entry.Name;
                }
            };
            tabs.Items.Add(new TabItem { Header = "Variables", Content = variables });
            tabs.Items.Add(new TabItem { Header = "Types", Content = types });
            var diagnostics = CodeBox(string.Join(Environment.NewLine, memory.Diagnostics));
            diagnostics.IsReadOnly = true;
            tabs.Items.Add(new TabItem { Header = "Diagnostics", Content = diagnostics });
            return panel;
        }
    }
}

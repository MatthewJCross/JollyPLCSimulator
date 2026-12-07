using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private void ImportAutomation()
        {
            if (running || inlineEditor != null)
                return;

            var picker = new OpenFileDialog
            {
                Filter = "Automation Studio project|*.apj"
            };

            if (picker.ShowDialog() != true)
                return;

            try
            {
                var imported = AutomationImport.Read(picker.FileName);
                if (MessageBox.Show($"Found {imported.Files.Count} source files and {imported.Definitions.Count} supported block candidates. Attach to current simulator project? Existing ladder remains unchanged.", "Automation Studio import", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;

                Edit(() =>
                {
                    project.ImportedAutomation = imported;
                    foreach (var definition in imported.Definitions)
                    {
                        if (project.Definitions.Any(d => d.Name.Equals(definition.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            imported.Diagnostics.Add("Existing definition retained: " + definition.Name);
                            continue;
                        }

                        project.Definitions.Add(definition);
                    }
                });

                BrowseAutomation();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Automation Studio import");
            }
        }

        private void BrowseAutomation()
        {
            var imported = project.ImportedAutomation;
            if (imported == null)
                return;

            var panel = new DockPanel();
            var tabs = new TabControl();
            var diagnostics = CodeBox(string.Join(Environment.NewLine, imported.Diagnostics));
            diagnostics.IsReadOnly = true;
            tabs.Items.Add(new TabItem
            {
                Header = "Diagnostics",
                Content = diagnostics
            });
            var sources = new DockPanel();
            var files = new ComboBox
            {
                ItemsSource = imported.Files,
                DisplayMemberPath = "Path"
            };

            DockPanel.SetDock(files, Dock.Top);
            sources.Children.Add(files);
            var preview = CodeBox("");
            preview.IsReadOnly = true;
            sources.Children.Add(preview);
            files.SelectionChanged += (_, _) => preview.Text = (files.SelectedItem as ImportedSource)?.Text ?? "";
            files.SelectedIndex = 0;
            tabs.Items.Add(new TabItem
            {
                Header = "Original source files",
                Content = sources
            });

            tabs.Items.Add(new TabItem
            {
                Header = "Project tree / ladder",
                Content = NativeBrowser(imported)
            });

            tabs.Items.Add(new TabItem
            {
                Header = "Typed memory",
                Content = NativeMemoryPanel(imported)
            });

            tabs.Items.Add(new TabItem
            {
                Header = "Offline execution",
                Content = NativeExecutionPanel(imported)
            });

            panel.Children.Add(tabs);
            Dialog("Automation Studio source archive", panel).ShowDialog();
        }
    }
}

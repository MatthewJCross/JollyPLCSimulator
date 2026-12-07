using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private TreeView? projectTree;
        private TabControl? documents;

        private void BuildProjectWorkspace(Grid workspace, Border ladderPanel)
        {
            var host = new Grid();
            host.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(245),
                MinWidth = 100
            });

            host.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(5)
            });

            host.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });

            projectTree = new TreeView
            {
                Background = Background,
                Foreground = Foreground
            };

            host.Children.Add(new Border
            {
                BorderBrush = Brushes.DarkSlateGray,
                BorderThickness = new Thickness(1),
                Child = BuildExplorerPanel()
            });

            var divider = new GridSplitter
            {
                Width = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext
            };

            Grid.SetColumn(divider, 1);
            host.Children.Add(divider);
            documents = new TabControl();
            documents.Items.Add(new TabItem
            {
                Header = "Cyclic.ld",
                Content = ladderPanel
            });

            Grid.SetColumn(documents, 2);
            host.Children.Add(documents);
            workspace.Children.Add(host);
        }

        private TextBox? explorerSearch;

        private FrameworkElement BuildExplorerPanel()
        {
            var panel = new DockPanel();
            var header = new StackPanel { Margin = new Thickness(6) };
            header.Children.Add(new TextBlock { Text = "Project Explorer", FontWeight = FontWeights.Bold, Margin = new Thickness(2, 2, 2, 8) });
            explorerSearch = new TextBox { ToolTip = "Filter project items", Margin = new Thickness(0, 0, 0, 4) };
            explorerSearch.TextChanged += (_, _) => RefreshProjectExplorer();
            header.Children.Add(explorerSearch);
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            panel.Children.Add(projectTree!);
            return panel;
        }

        private static TreeViewItem ExplorerNode(string title, string glyph, Brush color)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(new TextBlock { Text = glyph, Foreground = color, Width = 23 });
            header.Children.Add(new TextBlock { Text = title });
            return new TreeViewItem { Header = header, Tag = title, IsExpanded = true };
        }

        private void RefreshProjectExplorer()
        {
            if (projectTree == null || documents == null)
                return;

            projectTree.Items.Clear();
            var root = ExplorerNode(project.Name, "▣", Brushes.LightGreen);
            projectTree.Items.Add(root);
            TreeViewItem Group(string title)
            {
                var node = ExplorerNode(title, "▰", Brushes.Goldenrod);
                root.Items.Add(node);
                return node;
            }

            var variables = Group("Variables");
            AddTreeItem(variables, "Global / Local.var", ShowVariables);
            var programs = Group("Programs");
            AddTreeItem(programs, "Main / Cyclic.ld", () => documents.SelectedIndex = 0);
            foreach (PouKind kind in Enum.GetValues<PouKind>())
            {
                var group = Group(kind == PouKind.FunctionBlock ? "Function Blocks" : "Functions");
                var menu = new ContextMenu();
                var create = new MenuItem { Header = "New..." };
                create.Click += (_, _) => CreateDefinitionOfKind(kind);
                menu.Items.Add(create);
                group.ContextMenu = menu;
                AddTreeItem(group, "+ New", () => CreateDefinitionOfKind(kind));
                foreach (var definition in project.Definitions.Where(d => d.Kind == kind))
                {
                    string name = definition.Name;
                    AddTreeItem(group, name + ".st", () => OpenDefinition(name));
                }
            }

            var config = Group("Configuration");
            AddTreeItem(config, "Tasks / Virtual hardware", EditConfiguration);
            var sources = Group("Source exchange");
            AddTreeItem(sources, "ST / VAR import and export", ExchangeSource);
            AddTreeItem(sources, "Import Automation Studio project", ImportAutomation);
            if (project.ImportedAutomation != null)
                AddTreeItem(sources, "Imported sources", BrowseAutomation);

            AddTreeItem(root, "Simulation / Machinery", ShowMachinery);
            var examples = ExplorerNode("Example Projects", "▣", Brushes.SkyBlue);
            projectTree.Items.Add(examples);
            foreach (string name in DemoExamples.Names)
                AddTreeItem(examples, name, () => LoadDemo(name));

            string filter = explorerSearch?.Text.Trim() ?? "";
            if (filter.Length > 0)
            {
                FilterExplorer(root, filter);
                FilterExplorer(examples, filter);
            }
        }

        private static bool FilterExplorer(TreeViewItem item, string filter)
        {
            bool match = (item.Tag as string ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase);
            bool childMatch = false;
            foreach (TreeViewItem child in item.Items)
                childMatch |= FilterExplorer(child, filter);

            item.Visibility = match || childMatch ? Visibility.Visible : Visibility.Collapsed;
            return match || childMatch;
        }

        private static void AddTreeItem(TreeViewItem parent, string title, Action action)
        {
            var item = ExplorerNode(title, "▤", Brushes.SkyBlue);
            item.MouseDoubleClick += (_, e) =>
            {
                e.Handled = true;
                action();
            };
            parent.Items.Add(item);
        }

        private void CreateDefinition() => CreateDefinitionOfKind(PouKind.FunctionBlock);

        private void CreateDefinitionOfKind(PouKind kind)
        {
            if (running || inlineEditor != null)
                return;

            string prefix = kind == PouKind.FunctionBlock ? "Block" : "Function";
            int number = 1;
            while (project.Definitions.Any(d => d.Name.Equals(prefix + number, StringComparison.OrdinalIgnoreCase)))
                number++;

            var definition = new PouDefinition
            {
                Name = prefix + number,
                Kind = kind
            };

            Edit(() => project.Definitions.Add(definition));
            OpenDefinition(definition.Name);
        }

        private void OpenDefinition(string name)
        {
            if (documents == null || running)
                return;

            var definition = project.Definitions.FirstOrDefault(d => d.Name == name);
            if (definition == null)
                return;

            foreach (TabItem existing in documents.Items)
            {
                if (Equals(existing.Tag, name))
                {
                    documents.SelectedItem = existing;
                    return;
                }
            }

            var panel = new DockPanel
            {
                Margin = new Thickness(8)
            };

            var toolbar = new WrapPanel();
            DockPanel.SetDock(toolbar, Dock.Top);
            panel.Children.Add(toolbar);
            var title = new TextBox
            {
                Text = name,
                Width = 150
            };

            toolbar.Children.Add(title);
            var editors = new Grid();
            editors.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(1, GridUnitType.Star)
            });

            editors.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(1, GridUnitType.Star)
            });

            var declarations = CodeBox(definition.Declarations);
            var source = CodeBox(definition.Source);
            editors.Children.Add(new GroupBox
            {
                Header = "Variable declarations",
                Content = declarations
            });

            var body = new GroupBox
            {
                Header = "Structured Text body",
                Content = source
            };

            Grid.SetRow(body, 1);
            editors.Children.Add(body);
            panel.Children.Add(editors);
            var tab = new TabItem
            {
                Header = name + ".st",
                Tag = name,
                Content = panel
            };

            AddButton(toolbar, "Apply", () =>
            {
                if (running || inlineEditor != null)
                    return;

                var current = project.Definitions.FirstOrDefault(d => d.Name == (string)tab.Tag);
                string next = title.Text.Trim();
                if (current == null || !System.Text.RegularExpressions.Regex.IsMatch(next, @"^[A-Za-z_][A-Za-z0-9_]*$") || project.Definitions.Any(d => d != current && d.Name.Equals(next, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show("Use a unique IEC identifier. Reopen the editor if the definition was removed.");
                    return;
                }

                try
                {
                    _ = new StructuredText(new PouDefinition
                    {
                        Name = next,
                        Kind = current.Kind,
                        Declarations = declarations.Text,
                        Source = source.Text
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Structured Text diagnostics");
                    return;
                }

                Edit(() =>
                {
                    foreach (var instruction in AllInstructions().Where(i => i.Kind == Op.UserBlock && i.Definition.Equals(current.Name, StringComparison.OrdinalIgnoreCase)))
                        instruction.Definition = next;

                    current.Name = next;
                    current.Declarations = declarations.Text;
                    current.Source = source.Text;
                });

                tab.Tag = next;
                tab.Header = next + ".st";
            });
            AddButton(toolbar, "Close", () => documents.Items.Remove(tab));
            documents.Items.Add(tab);
            documents.SelectedItem = tab;
        }

        private static TextBox CodeBox(string value)
        {
            return new TextBox
            {
                Text = value,
                AcceptsReturn = true,
                AcceptsTab = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };
        }

        private void CloseDefinitionTabs()
        {
            if (documents == null)
                return;

            while (documents.Items.Count > 1)
                documents.Items.RemoveAt(1);
        }
    }
}

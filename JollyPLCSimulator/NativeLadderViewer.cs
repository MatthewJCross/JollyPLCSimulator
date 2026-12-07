using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Xml.Linq;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private FrameworkElement NativeBrowser(AutomationImport imported)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(300)
            });

            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });

            var tree = new TreeView();
            var folders = new Dictionary<string, TreeViewItem>(StringComparer.OrdinalIgnoreCase);
            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            Grid.SetColumn(scroll, 1);
            grid.Children.Add(tree);
            grid.Children.Add(scroll);
            foreach (var file in imported.Files.OrderBy(f => f.Path))
            {
                var parts = file.Path.Split(new[]
                {
                    '/',
                    '\\'
                }, StringSplitOptions.RemoveEmptyEntries);
                ItemsControl parent = tree;
                string path = "";
                foreach (string part in parts.SkipLast(1))
                {
                    path += "/" + part;
                    if (!folders.TryGetValue(path, out var folder))
                    {
                        folder = new TreeViewItem
                        {
                            Header = part
                        };
                        folders.Add(path, folder);
                        parent.Items.Add(folder);
                    }

                    parent = folder;
                }

                parent.Items.Add(new TreeViewItem
                {
                    Header = parts.Last(),
                    Tag = file
                });
            }

            tree.SelectedItemChanged += (_, _) =>
            {
                if (tree.SelectedItem is not TreeViewItem item || item.Tag is not ImportedSource file)
                    return;

                try
                {
                    if (System.IO.Path.GetExtension(file.Path).Equals(".ld", StringComparison.OrdinalIgnoreCase))
                    {
                        scroll.Content = DrawNative(NativeLadder.Parse(file.Text));
                    }
                    else
                    {
                        var source = CodeBox(file.Text);
                        source.IsReadOnly = true;
                        scroll.Content = source;
                    }
                }
                catch (Exception ex)
                {
                    scroll.Content = new TextBlock
                    {
                        Text = ex.Message,
                        Margin = new Thickness(12)
                    };
                }
            };
            return grid;
        }

        private static FrameworkElement DrawNative(XElement root)
        {
            var stack = new StackPanel
            {
                Margin = new Thickness(12)
            };

            stack.Children.Add(new TextBlock
            {
                Text = "Imported ladder — read-only, not executable",
                Foreground = Brushes.Gold
            });

            int number = 0;
            foreach (var network in root.Elements("network"))
            {
                var rows = network.Elements("row").ToArray();
                stack.Children.Add(new TextBlock
                {
                    Text = $"Network {++number}  {(string?)network.Attribute("label")}  {(string?)network.Attribute("comment")}",
                    Margin = new Thickness(0, 12, 0, 4)
                });
                const double w = 200;
                const double h = 68;
                var canvas = new Canvas
                {
                    Width = Math.Max(1, rows.Select(r => r.Elements().Count()).DefaultIfEmpty().Max()) * w + 40,
                    Height = Math.Max(1, rows.Length) * h + 20,
                    Background = new SolidColorBrush(Color.FromRgb(20, 28, 38))
                };

                void Wire(double x, double y, double x2, double y2)
                {
                    canvas.Children.Add(new Line
                    {
                        X1 = x,
                        Y1 = y,
                        X2 = x2,
                        Y2 = y2,
                        Stroke = Brushes.LightSlateGray,
                        StrokeThickness = 1.5
                    });
                }

                void Label(string text, double x, double y, double width)
                {
                    var label = new TextBlock
                    {
                        Text = text,
                        Foreground = Brushes.WhiteSmoke,
                        Width = width,
                        TextAlignment = TextAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        ToolTip = text,
                        FontSize = 11
                    };

                    Canvas.SetLeft(label, x);
                    Canvas.SetTop(label, y);
                    canvas.Children.Add(label);
                }

                Wire(12, 5, 12, canvas.Height - 5);
                for (int r = 0; r < rows.Length; r++)
                {
                    int c = 0;
                    foreach (var cell in rows[r].Elements())
                    {
                        double x = 20 + c++ * w;
                        double y = 36 + r * h;
                        string kind = cell.Name.LocalName;
                        string name = (string?)cell.Attribute("name") ?? "";
                        string type = (string?)cell.Attribute("type") ?? "";
                        if ((string?)cell.Attribute("or") == "true" && r > 0)
                            Wire(x, y - h, x, y);

                        if (kind == "empty")
                            continue;

                        if (kind == "line")
                        {
                            Wire(x, y, x + w, y);
                            continue;
                        }

                        if (kind == "contact" || kind == "coil")
                        {
                            Wire(x, y, x + 85, y);
                            Wire(x + 115, y, x + w, y);
                            Label(name, x, y - 27, w);
                            Label(kind == "contact" ? (type == "closed" ? "|/|" : "| |") : "( )", x + 70, y - 9, 60);
                            Label(type, x, y + 12, w);
                        }
                        else
                        {
                            var rect = new Rectangle
                            {
                                Width = w - 12,
                                Height = h - 6,
                                Stroke = Brushes.SlateGray,
                                Fill = new SolidColorBrush(Color.FromRgb(35, 48, 64))
                            };

                            Canvas.SetLeft(rect, x + 6);
                            Canvas.SetTop(rect, y - 30);
                            canvas.Children.Add(rect);
                            Label(kind + " " + type + " " + name, x + 8, y - 27, w - 16);
                            Label(string.Join("  ", cell.Elements().Select(p => p.Name.LocalName + ":" + (string?)p.Attribute("name"))), x + 8, y - 7, w - 16);
                            Label((string?)cell.Attribute("position") ?? "", x + 8, y + 12, w - 16);
                        }
                    }
                }

                stack.Children.Add(canvas);
            }

            return stack;
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private void BranchHandle(List<Instruction> parent, Instruction group, bool opening, double x, double y)
        {
            DragJunction(opening, x, y, delta => BranchEditing.CanMove(parent, group, opening, delta), delta => BranchEditing.Move(parent, group, opening, delta));
        }

        private static double JunctionX(Rung rung, BranchSpan span, bool opening, List<double> boundaries)
        {
            int index = opening ? span.Start : span.End;
            double gap = index < rung.Branches[0].Count ? Math.Max(0, rung.Branches[0][index].LayoutOffset) : 0;
            double offset = opening ? span.StartOffset : span.EndOffset;
            return boundaries[index] + Math.Clamp(offset, 0, gap);
        }

        private void RungBranchHandles(Rung rung, int branch, List<double> boundaries, double y, double row)
        {
            var span = BranchEditing.GetSpan(rung, branch);
            if (boundaries.Count < 2)
                return;

            foreach (bool opening in new[] { true, false })
            {
                double x = JunctionX(rung, span, opening, boundaries);
                foreach (double handleY in new[] { y, row })
                {
                    var handle = new Ellipse
                    {
                        Width = 16,
                        Height = 16,
                        Fill = Brushes.DodgerBlue,
                        Stroke = Brushes.White,
                        Cursor = Cursors.SizeWE,
                        ToolTip = "Drag along wire to move junction"
                    };
                    Canvas.SetLeft(handle, x - 8);
                    Canvas.SetTop(handle, handleY - 8);
                    Panel.SetZIndex(handle, 20);
                    diagram.Children.Add(handle);
                    double origin = 0;
                    int target = opening ? span.Start : span.End;
                    double offset = opening ? span.StartOffset : span.EndOffset;
                    handle.MouseLeftButtonDown += (_, e) =>
                    {
                        if (running || inlineEditor != null)
                            return;
                        origin = e.GetPosition(diagram).X;
                        handle.CaptureMouse();
                        e.Handled = true;
                    };
                    handle.MouseMove += (_, e) =>
                    {
                        if (!handle.IsMouseCaptured)
                            return;
                        double desired = x + e.GetPosition(diagram).X - origin;
                        var candidates = new List<(int Index, double Offset, double X)>();
                        for (int i = 0; i < boundaries.Count; i++)
                        {
                            if (opening ? i >= span.End : i <= span.Start)
                                continue;
                            double gap = i < rung.Branches[0].Count ? Math.Max(0, rung.Branches[0][i].LayoutOffset) : 0;
                            double position = Math.Clamp(Math.Round((desired - boundaries[i]) / 25) * 25, 0, gap);
                            candidates.Add((i, position, boundaries[i] + position));
                        }
                        var best = candidates.MinBy(c => Math.Abs(c.X - desired));
                        target = best.Index;
                        offset = best.Offset;
                        Canvas.SetLeft(handle, best.X - 8);
                    };
                    handle.MouseLeftButtonUp += (_, e) =>
                    {
                        if (!handle.IsMouseCaptured)
                            return;
                        handle.ReleaseMouseCapture();
                        Edit(() =>
                        {
                            if (opening)
                            {
                                span.Start = target;
                                span.StartOffset = offset;
                            }
                            else
                            {
                                span.End = target;
                                span.EndOffset = offset;
                            }
                            rung.BranchSpans[branch] = span;
                        });
                        e.Handled = true;
                    };
                }
            }
        }

        private void InstructionPositionHandle(Instruction instruction, double x, double y, double maximum = double.PositiveInfinity, bool nested = false, string? moveData = null)
        {
            var handle = new Rectangle
            {
                Width = 110,
                Height = 42,
                Fill = Brushes.Transparent,
                Cursor = Cursors.SizeWE,
                ToolTip = "Drag horizontally to position instruction; right-click for editing"
            };

            Canvas.SetLeft(handle, x - 55);
            Canvas.SetTop(handle, y - 21);
            Panel.SetZIndex(handle, 5);
            var menu = diagram.Children.OfType<Border>().LastOrDefault(b => b.ContextMenu != null);
            if (!nested && menu != null)
                {
                handle.ContextMenu = menu.ContextMenu;
            }
            diagram.Children.Add(handle);
            double start = 0;
            double original = Math.Max(0, instruction.LayoutOffset);
            double target = original;
            handle.MouseLeftButtonDown += (_, e) =>
            {
                if (running || inlineEditor != null)
                    return;

                start = e.GetPosition(diagram).X;
                target = original;
                handle.CaptureMouse();
                e.Handled = true;
            };

            handle.MouseMove += (_, e) =>
            {
                if (!handle.IsMouseCaptured)
                    return;

                if (moveData != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && Math.Abs(e.GetPosition(diagram).X - start) > 5)
                {
                    handle.ReleaseMouseCapture();
                    DragDrop.DoDragDrop(handle, new DataObject("PLC.Move", moveData), DragDropEffects.Move);
                    Draw();
                    return;
                }

                target = Math.Min(Math.Max(original, Math.Floor(maximum / 25) * 25), Math.Max(0, Math.Round((original + e.GetPosition(diagram).X - start) / 25) * 25));
                Canvas.SetLeft(handle, x - 55 + target - original);
                handle.Stroke = Brushes.DodgerBlue;
            };

            handle.LostMouseCapture += (_, _) =>
            {
                Canvas.SetLeft(handle, x - 55);
                handle.Stroke = null;
            };
            handle.MouseLeftButtonUp += (_, e) =>
            {
                if (!handle.IsMouseCaptured)
                    return;

                handle.ReleaseMouseCapture();
                if (!running && Math.Abs(target - original) > 0.5)
                    Edit(() => instruction.LayoutOffset = target);

                e.Handled = true;
            };
        }

        private void DragJunction(bool opening, double x, double y, Func<int, bool> canMove, Action<int> move, List<double>? boundaries = null, int index = 0)
        {
            var handle = new Ellipse
            {
                Width = 16,
                Height = 16,
                Fill = Brushes.DodgerBlue,
                Stroke = Brushes.White,
                Cursor = Cursors.SizeWE,
                ToolTip = opening ? "Drag opening junction" : "Drag closing junction"
            };

            Canvas.SetLeft(handle, x - 8);
            Canvas.SetTop(handle, y - 8);
            Panel.SetZIndex(handle, 20);
            diagram.Children.Add(handle);
            double start = 0;
            int delta = 0;
            handle.MouseLeftButtonDown += (_, e) =>
            {
                if (running || inlineEditor != null)
                    return;

                start = e.GetPosition(diagram).X;
                delta = 0;
                handle.CaptureMouse();
                e.Handled = true;
            };

            handle.MouseMove += (_, e) =>
            {
                if (!handle.IsMouseCaptured)
                    return;

                delta = (int)Math.Round((e.GetPosition(diagram).X - start) / 125.0, MidpointRounding.AwayFromZero);
                if (boundaries != null)
                    delta = Enumerable.Range(0, boundaries.Count).MinBy(i => Math.Abs(boundaries[i] - (x + e.GetPosition(diagram).X - start))) - index;

                bool valid = canMove(delta);
                handle.Fill = valid ? Brushes.MediumSpringGreen : Brushes.OrangeRed;
                Canvas.SetLeft(handle, (boundaries == null ? x + delta * 125 : boundaries[index + delta]) - 8);
            };

            handle.LostMouseCapture += (_, _) =>
            {
                Canvas.SetLeft(handle, x - 8);
                handle.Fill = Brushes.DodgerBlue;
            };

            handle.MouseLeftButtonUp += (_, e) =>
            {
                if (!handle.IsMouseCaptured)
                    return;

                handle.ReleaseMouseCapture();
                if (!running && inlineEditor == null && canMove(delta))
                    Edit(() => move(delta));

                e.Handled = true;
            };
        }
    }
}

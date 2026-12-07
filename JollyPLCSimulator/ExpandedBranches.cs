using System.Windows.Controls;
using System.Windows.Media;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private static int InstructionWidth(Instruction i) => i.Kind == Op.Parallel ? Math.Max(1, i.Paths.Select(PathWidth).DefaultIfEmpty(1).Max()) + 1 : 1 + (int)Math.Ceiling(Math.Max(0, i.LayoutOffset) / 125);

        private static int PathWidth(List<Instruction> path) => path.Sum(InstructionWidth);

        private static int PathRows(List<Instruction> path) => Math.Max(1, path.Select(i => i.Kind == Op.Parallel ? i.Paths.Sum(PathRows) : 1).DefaultIfEmpty(1).Max());

        private void DrawParallel(List<Instruction> parent, Instruction group, double x, double y)
        {
            double left = x + 12;
            double right = x + 125 * InstructionWidth(group) - 12;
            double row = y;
            double last = y;
            Line(x, y, left, y, Ink);
            foreach (var path in group.Paths)
            {
                double px = left + 25;
                Line(left, row, px, row, Ink);
                foreach (var child in path)
                {
                    if (child.Kind == Op.Parallel)
                        DrawParallel(path, child, px, row);
                    else
                    {
                        double offset = Math.Max(0, child.LayoutOffset);
                        Line(px, row, px + offset, row, Ink);
                        DrawNestedInstruction(path, child, px + offset, row);
                        Line(px + offset + 125, row, px + 125 * InstructionWidth(child), row, Ink);
                        if (!running)
                            InstructionPositionHandle(child, px + offset + 65, row, double.PositiveInfinity, true);
                    }

                    px += 125 * InstructionWidth(child);
                }

                Line(px, row, right, row, Ink);
                last = row;
                row += 75 * PathRows(path);
            }

            Line(left, y, left, last, Ink);
            Line(right, y, right, last, Ink);
            Line(right, y, x + 125 * InstructionWidth(group), y, runtime.Power.GetValueOrDefault(group) ? Live : Ink);
            if (!running)
            {
                BranchHandle(parent, group, true, left, y);
                BranchHandle(parent, group, false, right, y);
                Label("Edit paths", left, last + 15, Ink, () => ShowPaths(group));
            }
        }

        private void DrawNestedInstruction(List<Instruction> path, Instruction child, double x, double y)
        {
            Brush brush = runtime.Power.GetValueOrDefault(child) ? Live : Ink;
            Label(child.Name, x + 20, y - 37, Brushes.White);
            if (child.Kind is Op.NO or Op.NC)
            {
                Line(x, y, x + 35, y, Ink);
                Line(x + 35, y - 12, x + 35, y + 12, brush);
                Line(x + 55, y - 12, x + 55, y + 12, brush);
                if (child.Kind == Op.NC)
                    Line(x + 32, y + 15, x + 58, y - 15, brush);

                Line(x + 55, y, x + 125, y, brush);
            }
            else
            {
                Line(x, y, x + 22, y, Ink);
                var block = new System.Windows.Shapes.Rectangle
                {
                    Width = 88,
                    Height = 34,
                    Stroke = brush,
                    IsHitTestVisible = false
                };

                Canvas.SetLeft(block, x + 22);
                Canvas.SetTop(block, y - 17);
                diagram.Children.Add(block);
                Label(child.Kind == Op.UserBlock ? child.Definition : $"{child.Kind}  {child.Preset}", x + 23, y - 15, brush, () => ShowPins(child));
                Line(x + 110, y, x + 125, y, brush);
            }
        }
    }
}

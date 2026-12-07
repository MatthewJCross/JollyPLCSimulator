namespace JollyPLCRuntime
{
    public static class BranchEditing
    {
        public static BranchSpan GetSpan(Rung rung, int branch)
        {
            int count = rung.Branches[0].Count;
            var span = rung.BranchSpans.GetValueOrDefault(branch) ?? new BranchSpan();
            int start = Math.Clamp(span.Start, 0, Math.Max(0, count - 1));
            int end = span.End < 0 ? count : Math.Clamp(span.End, Math.Min(count, start + 1), count);
            return new BranchSpan
            {
                Start = start,
                End = end,
                StartOffset = span.StartOffset,
                EndOffset = span.EndOffset
            };
        }

        public static void RemoveBranch(Rung rung, int branch)
        {
            if (branch == 0)
                return;

            rung.Branches.RemoveAt(branch);
            rung.BranchSpans = rung.BranchSpans.Where(p => p.Key != branch).ToDictionary(p => p.Key > branch ? p.Key - 1 : p.Key, p => p.Value);
        }

        public static void WrapRung(Rung rung)
        {
            if (rung.Branches.Count < 2)
                return;

            var group = new Instruction
            {
                Kind = Op.Parallel,
                Name = "Parallel",
                Paths = rung.Branches
            };

            rung.Branches = new()
            {
                new()
            {
                group
            }
            };
        }

        // The first path is the main line; other paths remain unchanged.
        public static bool CanMove(List<Instruction> parent, Instruction group, bool opening, int delta)
        {
            int index = parent.IndexOf(group);
            if (index < 0 || group.Kind != Op.Parallel || group.Paths.Count < 2 || delta == 0)
                return false;

            int count = group.Paths[0].Count;
            return opening ? (delta < 0 ? -delta <= index : delta < count) : (delta > 0 ? delta <= parent.Count - index - 1 : -delta < count);
        }

        public static bool Move(List<Instruction> parent, Instruction group, bool opening, int delta)
        {
            if (!CanMove(parent, group, opening, delta))
                return false;

            int index = parent.IndexOf(group);
            var main = group.Paths[0];
            if (opening && delta < 0)
            {
                var moved = parent.GetRange(index + delta, -delta);
                parent.RemoveRange(index + delta, -delta);
                main.InsertRange(0, moved);
            }
            else if (opening)
            {
                var moved = main.GetRange(0, delta);
                main.RemoveRange(0, delta);
                parent.InsertRange(index, moved);
            }
            else if (delta > 0)
            {
                var moved = parent.GetRange(index + 1, delta);
                parent.RemoveRange(index + 1, delta);
                main.AddRange(moved);
            }
            else
            {
                var moved = main.GetRange(main.Count + delta, -delta);
                main.RemoveRange(main.Count + delta, -delta);
                parent.InsertRange(index + 1, moved);
            }

            return true;
        }
    }
}

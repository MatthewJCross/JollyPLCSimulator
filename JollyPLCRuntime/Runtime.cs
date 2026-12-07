namespace JollyPLCRuntime
{
    public enum Op { NO, NC, TON, TOF, TP, CTU, CTD, Parallel, UserBlock }

    public enum Coil { Normal, Set, Reset }

    public class Instruction
    {
        public Op Kind { get; set; }
        public string Name { get; set; } = "Start";
        public string Definition { get; set; } = "";
        public Dictionary<string, string> Bindings { get; set; } = new();
        public int Preset { get; set; } = 1000;
        public double LayoutOffset { get; set; }
        public List<List<Instruction>> Paths { get; set; } = new();
        public string Control { get; set; } = "";
        public string QOutput { get; set; } = "";

        public IEnumerable<Instruction> Descendants()
        {
            yield return this;
            if (Kind == Op.Parallel)
                foreach (var child in Paths.SelectMany(p => p).SelectMany(i => i.Descendants()))
                    yield return child;
        }
    }

    public class Rung
    {
        public string Title { get; set; } = "";
        public string Comment { get; set; } = "";
        public List<List<Instruction>> Branches { get; set; } = new()
        {
            new()
        };

        public Dictionary<int, BranchSpan> BranchSpans { get; set; } = new();
        public string Output { get; set; } = "Motor";
        public Coil Coil { get; set; }
    }

    public class BranchSpan
    {
        public int Start { get; set; }
        public int End { get; set; } = -1;
        public double StartOffset { get; set; }
        public double EndOffset { get; set; }
    }

    public enum PlcType { BOOL, BYTE, WORD, DWORD, INT, DINT, REAL, TIME, STRING }

    public class Variable
    {
        public string Name { get; set; } = "";
        public PlcType Type { get; set; }
        public string Scope { get; set; } = "Global";
        public double Initial { get; set; }
        public bool Retain { get; set; }
    }

    public class PlcProject
    {
        public string Name { get; set; } = "PLC Project";
        public AutomationImport? ImportedAutomation { get; set; }
        public List<MachineDevice> Devices { get; set; } = new();
        public List<CyclicTask> Tasks { get; set; } = new();
        public List<VirtualModule> Modules { get; set; } = new();
        public List<Variable> Variables { get; set; } = new();
        public List<PouDefinition> Definitions { get; set; } = new();
        public int CycleMs { get; set; } = 10;
        public List<Rung> Rungs { get; set; } = new();
        public List<string> Inputs { get; set; } = new()
        {
            "Start",
            "Stop",
            "Sensor",
            "Reset"
        };
    }

    public class Runtime
    {
        private class State
        {
            public bool Previous, Q;
            public long Elapsed, Count;
        }

        private readonly Dictionary<Instruction, (StructuredText Code, Dictionary<string, double> Memory)> blocks = new();
        public Dictionary<string, double> BlockValues { get; } = new(StringComparer.OrdinalIgnoreCase);
        private PlcProject? activeProject;

        public void ValidateBlocks(PlcProject project)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in project.Rungs.Concat(project.Tasks.SelectMany(t => t.Rungs)).SelectMany(r => r.Branches).SelectMany(b => b).SelectMany(i => i.Descendants()).Where(i => i.Kind == Op.UserBlock))
            {
                if (!names.Add(i.Name))
                    throw new FormatException("Duplicate block instance: " + i.Name);

                var code = CompileBlock(project, i);
                foreach (var pin in code.Variables.Where(v => v.Direction != "VAR"))
                {
                    if (!i.Bindings.TryGetValue(pin.Name, out string? binding) || string.IsNullOrWhiteSpace(binding))
                        continue;

                    if (pin.Direction == "VAR_OUTPUT" && !System.Text.RegularExpressions.Regex.IsMatch(binding, @"^[A-Za-z_]\w*$"))
                        throw new FormatException("Output requires a variable: " + binding);
                }
            }
        }

        private static StructuredText CompileBlock(PlcProject project, Instruction i)
        {
            var definition = project.Definitions.FirstOrDefault(d => d.Kind == PouKind.FunctionBlock && d.Name.Equals(i.Definition, StringComparison.OrdinalIgnoreCase)) ?? throw new FormatException("Unknown function block: " + i.Definition);
            return new StructuredText(definition);
        }

        private bool ExecuteBlock(Instruction i, bool input)
        {
            if (!blocks.TryGetValue(i, out var instance))
            {
                var code = CompileBlock(activeProject!, i);
                instance = (code, code.CreateMemory());
                blocks.Add(i, instance);
            }

            if (input)
            {
                foreach (var pin in instance.Code.Variables.Where(v => v.Direction == "VAR_INPUT"))
                    if (i.Bindings.TryGetValue(pin.Name, out string? binding) && !string.IsNullOrWhiteSpace(binding))
                        instance.Memory[pin.Name] = StructuredText.ConvertValue(pin.Type, ReadNumber(binding));

                instance.Code.Execute(instance.Memory);
                foreach (var pin in instance.Code.Variables.Where(v => v.Direction == "VAR_OUTPUT"))
                    if (i.Bindings.TryGetValue(pin.Name, out string? binding) && !string.IsNullOrWhiteSpace(binding))
                        WriteNumber(binding, instance.Memory[pin.Name], pin.Type);
            }

            foreach (var pair in instance.Memory)
                BlockValues[i.Name + "." + pair.Key] = pair.Value;

            return input;
        }

        private readonly Dictionary<Instruction, State> states = new();
        public Dictionary<string, bool> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<Instruction, bool> Power { get; } = new();
        public Dictionary<Rung, bool> RungPower { get; } = new();
        public long Scans { get; private set; }

        public record TraceSample(long TimeMs, Dictionary<string, double> Values);

        private readonly Queue<TraceSample> history = new();

        public TraceSample[] GetTrace() => history.ToArray();

        public void ClearTrace() => history.Clear();

        public Dictionary<string, double> Numbers { get; } = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<CyclicTask, long> due = new();
        public long SimulatedMs { get; private set; }

        public double ReadNumber(string name)
        {
            if (name.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
                return 1;

            if (name.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
                return 0;

            if (double.TryParse(name, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double literal))
                return literal;

            if (Forces.TryGetValue(name, out double forced))
                return forced;

            return Numbers.TryGetValue(name, out double value) ? value : Read(name) ? 1 : 0;
        }

        public void WriteNumber(string name, double value, string type)
        {
            value = StructuredText.ConvertValue(type, value);
            if (type == "BOOL")
            {
                Numbers.Remove(name);
                Values[name] = value != 0;
            }
            else
            {
                Values.Remove(name);
                Numbers[name] = value;
            }
        }

        public Dictionary<string, double> Forces { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Force(string name, double value, string type)
        {
            Forces[name] = StructuredText.ConvertValue(type, value);
        }

        public bool Read(string name) => Forces.TryGetValue(name, out double forced) ? forced != 0 : Values.GetValueOrDefault(name);

        public void WarmReset(PlcProject project)
        {
            var retained = project.Variables.Where(v => v.Retain).ToDictionary(v => v.Name, v => ReadNumber(v.Name));
            Reset();
            foreach (var v in project.Variables.Where(v => v.Retain))
                WriteNumber(v.Name, retained[v.Name], v.Type.ToString());
        }

        public void Reset()
        {
            history.Clear();
            Forces.Clear();
            states.Clear();
            Numbers.Clear();
            due.Clear();
            SimulatedMs = 0;
            blocks.Clear();
            BlockValues.Clear();
            Values.Clear();
            Power.Clear();
            RungPower.Clear();
            Scans = 0;
        }

        public void Scan(PlcProject project)
        {
            activeProject = project;
            if (Scans == 0)
                foreach (var v in project.Variables.Where(v => v.Type != PlcType.STRING && !Values.ContainsKey(v.Name) && !Numbers.ContainsKey(v.Name)))
                    WriteNumber(v.Name, v.Initial, v.Type.ToString());

            ExecuteRungs(project.Rungs, project.CycleMs);
            SimulatedMs += project.CycleMs;
            foreach (var task in project.Tasks.OrderBy(t => t.Priority))
            {
                if (task.IntervalMs < project.CycleMs || task.IntervalMs % project.CycleMs != 0)
                    throw new FormatException("Task interval must be a positive multiple of the base cycle.");

                if (SimulatedMs >= due.GetValueOrDefault(task, task.IntervalMs))
                {
                    ExecuteRungs(task.Rungs, task.IntervalMs);
                    due[task] = SimulatedMs + task.IntervalMs;
                }
            }

            Scans++;
            var sample = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in Values.Keys.Concat(Numbers.Keys).Concat(Forces.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
                sample[name] = ReadNumber(name);

            foreach (var pair in BlockValues)
                sample.TryAdd(pair.Key, pair.Value);

            history.Enqueue(new TraceSample(SimulatedMs, sample));
            while (history.Count > 4000)
                history.Dequeue();
        }

        private void ExecuteRungs(IEnumerable<Rung> rungs, int interval)
        {
            foreach (Rung rung in rungs)
            {
                var main = rung.Branches[0];
                var joins = new bool[main.Count + 1];
                bool result = true;
                for (int boundary = 0; boundary <= main.Count; boundary++)
                {
                    result |= joins[boundary];
                    for (int branch = 1; branch < rung.Branches.Count; branch++)
                    {
                        var span = BranchEditing.GetSpan(rung, branch);
                        if (span.Start != boundary)
                            continue;

                        bool power = result;
                        foreach (var instruction in rung.Branches[branch])
                        {
                            power = Evaluate(instruction, power, interval);
                            Power[instruction] = power;
                        }

                        if (span.End == boundary)
                            result |= power;
                        else
                            joins[span.End] |= power;
                    }

                    if (boundary == main.Count)
                        break;

                    result = Evaluate(main[boundary], result, interval);
                    Power[main[boundary]] = result;
                }

                RungPower[rung] = result;
                if (rung.Coil == Coil.Normal || result)
                    Values[rung.Output] = rung.Coil == Coil.Normal ? result : rung.Coil == Coil.Set;
            }
        }

        private bool Evaluate(Instruction i, bool input, int ms)
        {
            if (i.Kind == Op.UserBlock)
                return ExecuteBlock(i, input);

            if (i.Kind == Op.Parallel)
            {
                bool result = false;
                foreach (var path in i.Paths)
                {
                    bool power = input;
                    foreach (var child in path)
                    {
                        power = Evaluate(child, power, ms);
                        Power[child] = power;
                    }

                    result |= power;
                }

                return result;
            }

            if (i.Kind == Op.NO)
                return input && Read(i.Name);

            if (i.Kind == Op.NC)
                return input && !Read(i.Name);

            if (!states.TryGetValue(i, out var s))
            {
                s = new State
                {
                    Count = i.Kind == Op.CTD ? i.Preset : 0
                };
                states.Add(i, s);
            }

            bool rising = input && !s.Previous;
            switch (i.Kind)
            {
                case Op.TON:
                    s.Elapsed = input ? Math.Min(i.Preset, s.Elapsed + ms) : 0;
                    s.Q = input && s.Elapsed >= i.Preset;
                    break;

                case Op.TOF:
                    s.Elapsed = input ? 0 : Math.Min(i.Preset, s.Elapsed + ms);
                    s.Q = input || (s.Q && s.Elapsed < i.Preset);
                    break;

                case Op.TP:
                    if (rising && !s.Q)
                    {
                        s.Elapsed = 0;
                        s.Q = true;
                    }
                    if (s.Q)
                    {
                        s.Elapsed += ms;
                        s.Q = s.Elapsed < i.Preset;
                    }
                    break;

                case Op.CTU:
                    if (Read(string.IsNullOrWhiteSpace(i.Control) ? i.Name + ".RESET" : i.Control))
                        s.Count = 0;
                    else if (rising)
                        s.Count++;
                    s.Q = s.Count >= i.Preset;
                    break;

                case Op.CTD:
                    if (Read(string.IsNullOrWhiteSpace(i.Control) ? i.Name + ".LOAD" : i.Control))
                        s.Count = i.Preset;
                    else if (rising && s.Count > 0)
                        s.Count--;
                    s.Q = s.Count == 0;
                    break;
            }

            s.Previous = input;
            Values[i.Name + ".Q"] = s.Q;
            if (!string.IsNullOrWhiteSpace(i.QOutput))
                Values[i.QOutput] = s.Q;

            return s.Q;
        }
    }
}

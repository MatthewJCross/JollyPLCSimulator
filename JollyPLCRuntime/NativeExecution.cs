using System.Xml.Linq;

namespace JollyPLCRuntime
{
    // Offline, deliberately restricted execution of native Boolean networks.
    public sealed class NativeExecution
    {
        private readonly NativeMemory memory;
        private readonly string scope;
        private readonly XElement[] networks;
        private readonly Dictionary<XElement, (NativeTimer Timer, string Type, string Input, long Preset)> timers = new();
        private readonly Dictionary<XElement, bool> edges = new();
        public List<string> Diagnostics { get; } = new();

        public NativeExecution(NativeMemory memory, string scope, string source)
        {
            this.memory = memory;
            this.scope = scope;
            networks = NativeLadder.Parse(source).Elements("network").ToArray();
            for (int i = 0; i < networks.Length; i++)
            {
                var rows = networks[i].Elements("row").ToArray();
                if (TryTimer(networks[i], rows))
                {
                    continue;
                }
                if (rows.Length == 0)
                {
                    Diagnostics.Add($"Network {i + 1}: no rows.");
                    continue;
                }
                var grid = rows.Select(r => r.Elements().ToArray()).ToArray();
                if (!grid.SelectMany(r => r).Any(c => c.Name.LocalName == "coil"))
                {
                    Diagnostics.Add($"Network {i + 1}: no coil.");
                }
                for (int r = 0; r < grid.Length; r++)
                {
                    var cells = grid[r];
                    for (int c = 0; c < cells.Length; c++)
                    {
                        var cell = cells[c];
                        string kind = cell.Name.LocalName;
                        string type = (string?)cell.Attribute("type") ?? "";
                        string name = (string?)cell.Attribute("name") ?? "";
                        bool contact = kind == "contact" && type is "open" or "closed" or "positive transition" or "negative transition";
                        bool coil = kind == "coil" && type is "open" or "negated" or "set" or "reset" or "return" or "jump";
                        if ((!contact && !coil && kind is not ("line" or "empty")) || (coil && cells.Skip(c + 1).Any(x => x.Name.LocalName != "empty")) || (cell.Attribute("or") != null && ((string?)cell.Attribute("or") != "true" || r == 0 || c >= grid[r - 1].Length || coil)))
                        {
                            Diagnostics.Add($"Network {i + 1}: unsupported cell {kind}/{type}.");
                            continue;
                        }
                        if ((contact || (coil && type is not ("return" or "jump"))) && memory.ResolveType(scope, name)?.ToUpperInvariant() != "BOOL")
                        {
                            Diagnostics.Add($"Network {i + 1}: unresolved BOOL {name}.");
                        }
                        if (coil && type == "jump" && networks.Count(n => (string?)n.Attribute("label") == name) != 1)
                        {
                            Diagnostics.Add($"Network {i + 1}: unresolved jump {name}.");
                        }
                    }
                }
            }
        }

        private bool TryTimer(XElement network, XElement[] rows)
        {
            if (rows.Length != 3)
            {
                return false;
            }
            var grid = rows.Select(r => r.Elements().ToArray()).ToArray();
            if (grid.Any(r => r.Length != 3))
            {
                return false;
            }
            var header = grid[0][1];
            var top = grid[1][1];
            var bottom = grid[2][1];
            string type = (string?)header.Attribute("type") ?? "";
            string input = (string?)grid[1][0].Attribute("name") ?? "";
            string output = (string?)grid[1][2].Attribute("name") ?? "";
            if (type is not ("TON" or "TON_10ms" or "TOF" or "TP") ||
                new[] { header, top, bottom }.Any(c => c.Name.LocalName != "functionblock" || (string?)c.Attribute("type") != type) ||
                (string?)header.Attribute("position") != "header" || (string?)top.Attribute("position") != "top" || (string?)bottom.Attribute("position") != "bottom" ||
                (string?)top.Element("input")?.Attribute("name") != "IN" || (string?)top.Element("output")?.Attribute("name") != "Q" ||
                (string?)bottom.Element("input")?.Attribute("name") != "PT" || (string?)bottom.Element("output")?.Attribute("name") != "ET" ||
                grid[0][0].Name.LocalName != "empty" || grid[0][2].Name.LocalName != "empty" || grid[2][2].Name.LocalName != "empty" ||
                grid[1][0].Name.LocalName != "contact" || (string?)grid[1][0].Attribute("type") != "open" ||
                grid[1][2].Name.LocalName != "coil" || (string?)grid[1][2].Attribute("type") != "open" ||
                grid[2][0].Name.LocalName != "analog" || (string?)grid[2][0].Attribute("type") != "input" ||
                grid.SelectMany(r => r).Any(c => c.Attribute("or") != null) ||
                memory.ResolveType(scope, input)?.ToUpperInvariant() != "BOOL" || memory.ResolveType(scope, output)?.ToUpperInvariant() != "BOOL" ||
                !NativeTimer.TryPreset(type, (string?)grid[2][0].Attribute("name") ?? "", out long preset))
            {
                return false;
            }
            string? instance = (string?)header.Attribute("name");
            if (string.IsNullOrWhiteSpace(instance) || networks.SelectMany(n => n.Descendants("functionblock")).Count(c => (string?)c.Attribute("position") == "header" && string.Equals((string?)c.Attribute("name"), instance, StringComparison.OrdinalIgnoreCase)) != 1)
            {
                return false;
            }
            timers.Add(network, (new NativeTimer(), type, input, preset));
            return true;
        }

        public int Scan(int milliseconds = 10)
        {
            if (Diagnostics.Count != 0)
            {
                throw new InvalidOperationException("Execution blocked by validation diagnostics.");
            }
            int executed = 0;
            for (int pc = 0; pc < networks.Length; pc++)
            {
                if (++executed > 10000)
                {
                    throw new InvalidOperationException("Network execution budget exceeded; discard this simulation session.");
                }
                if (timers.TryGetValue(networks[pc], out var timer))
                {
                    bool input = bool.TryParse(memory.ReadValue(scope, timer.Input), out bool state) && state;
                    timer.Timer.Scan(timer.Type, input, timer.Preset, milliseconds);
                    string output = (string)networks[pc].Elements("row").ElementAt(1).Elements().ElementAt(2).Attribute("name")!;
                    if (!memory.TryWrite(scope, output, timer.Timer.Q.ToString()))
                    {
                        throw new InvalidOperationException("Cannot write " + output);
                    }
                    continue;
                }
                var grid = networks[pc].Elements("row").Select(r => r.Elements().ToArray()).ToArray();
                bool[] incoming = Enumerable.Repeat(true, grid.Length).ToArray();
                int nextPc = pc;
                for (int column = 0; column < grid.Max(r => r.Length); column++)
                {
                    bool[] outgoing = new bool[grid.Length];
                    for (int row = 0; row < grid.Length; row++)
                    {
                        if (column >= grid[row].Length)
                        {
                            continue;
                        }
                        var cell = grid[row][column];
                        bool power = incoming[row];
                        string type = (string?)cell.Attribute("type") ?? "";
                        string name = (string?)cell.Attribute("name") ?? "";
                        if (cell.Name.LocalName == "contact")
                        {
                            bool value = bool.TryParse(memory.ReadValue(scope, name), out bool state) && state;
                            bool previous = edges.GetValueOrDefault(cell);
                            edges[cell] = value;
                            power &= type switch
                            {
                                "closed" => !value,
                                "positive transition" => value && !previous,
                                "negative transition" => !value && previous,
                                _ => value
                            };
                            outgoing[row] = power;
                        }
                        else if (cell.Name.LocalName == "line")
                        {
                            outgoing[row] = power;
                        }
                        else if (cell.Name.LocalName == "coil")
                        {
                            if (type == "return" && power)
                            {
                                return executed;
                            }
                            if (type == "jump" && power)
                            {
                                nextPc = Array.FindIndex(networks, n => (string?)n.Attribute("label") == name) - 1;
                            }
                            if (type is "open" or "negated" || (power && type is "set" or "reset"))
                            {
                                bool value = type == "negated" ? !power : type == "reset" ? false : power;
                                if (!memory.TryWrite(scope, name, value.ToString()))
                                {
                                    throw new InvalidOperationException("Cannot write " + name);
                                }
                            }
                        }
                    }
                    // An or marker joins the right boundary to the row above.
                    for (int first = 0; first < grid.Length;)
                    {
                        int last = first;
                        while (last + 1 < grid.Length && column < grid[last + 1].Length && (string?)grid[last + 1][column].Attribute("or") == "true")
                        {
                            last++;
                        }
                        bool joined = false;
                        for (int row = first; row <= last; row++)
                        {
                            joined |= outgoing[row];
                        }
                        for (int row = first; row <= last; row++)
                        {
                            outgoing[row] = joined;
                        }
                        first = last + 1;
                    }
                    incoming = outgoing;
                    if (nextPc != pc)
                    {
                        break;
                    }
                }
                pc = nextPc;
            }
            return executed;
        }
    }
}

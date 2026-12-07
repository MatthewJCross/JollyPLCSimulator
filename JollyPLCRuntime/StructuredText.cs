using System.Globalization;
using System.Text.RegularExpressions;

namespace JollyPLCRuntime
{
    public record StVariable(string Name, string Direction, string Type, double Initial);

    public sealed class StructuredText
    {
        public List<StVariable> Variables { get; } = new();
        private readonly List<Action<Dictionary<string, double>>> statements = new();
        private readonly List<string> tokens = new();
        private int position;
        private static readonly Regex Lexer = new(@"\G\s*(?:(\d+(?:\.\d+)?)|([A-Za-z_][A-Za-z0-9_]*)|(:=|<=|>=|<>|[;()+*/=<>-]))");

        public StructuredText(PouDefinition definition)
        {
            string declarations = Clean(definition.Declarations).Trim();
            var sections = new Regex(@"\G\s*(VAR_INPUT|VAR_OUTPUT|VAR)\b(.*?)\bEND_VAR\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            int offset = 0;
            while (offset < declarations.Length)
            {
                var section = sections.Match(declarations, offset);
                if (!section.Success)
                    throw new FormatException("Invalid variable declaration section.");

                foreach (string line in section.Groups[2].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var m = Regex.Match(line, @"^([A-Za-z_]\w*)\s*:\s*(BOOL|BYTE|WORD|DWORD|INT|DINT|REAL|TIME)\s*(?::=\s*(TRUE|FALSE|-?\d+(?:\.\d+)?))?$", RegexOptions.IgnoreCase);
                    if (!m.Success)
                        throw new FormatException("Unsupported declaration: " + line);

                    string name = m.Groups[1].Value;
                    if (Variables.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                        throw new FormatException("Duplicate variable: " + name);

                    string initial = m.Groups[3].Value.ToUpperInvariant();
                    double value = initial == "TRUE" ? 1 : initial is "FALSE" or "" ? 0 : double.Parse(initial, CultureInfo.InvariantCulture);
                    string type = m.Groups[2].Value.ToUpperInvariant();
                    Variables.Add(new(name, section.Groups[1].Value.ToUpperInvariant(), type, ConvertValue(type, value)));
                }

                offset = section.Index + section.Length;
            }

            string source = Clean(definition.Source).Trim();
            offset = 0;
            while (offset < source.Length)
            {
                var m = Lexer.Match(source, offset);
                if (!m.Success)
                    throw new FormatException("Unexpected source near character " + offset);

                tokens.Add(m.Value.Trim().ToUpperInvariant());
                offset += m.Length;
            }

            statements = ParseStatements();
            if (position != tokens.Count)
                throw new FormatException("Unexpected token: " + Peek);
        }

        private static string Clean(string text) => Regex.Replace(text, @"\(\*.*?\*\)|//[^\r\n]*", " ", RegexOptions.Singleline);

        private string Peek => position < tokens.Count ? tokens[position] : "";

        private bool Take(string token)
        {
            if (Peek != token)
                return false;

            position++;
            return true;
        }

        private void Expect(string token)
        {
            if (!Take(token))
                throw new FormatException("Expected " + token + ", found " + Peek);
        }

        private StVariable Find(string name) => Variables.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new FormatException("Unknown variable: " + name);

        private List<Action<Dictionary<string, double>>> ParseStatements()
        {
            var result = new List<Action<Dictionary<string, double>>>();
            while (Peek != "" && !new[]
            {
                "ELSE",
                "ELSIF",
                "END_IF",
                "END_FOR",
                "END_WHILE",
                "UNTIL"
            }.Contains(Peek))
            {
                if (Take("IF"))
                {
                    result.Add(ParseIf());
                }
                else if (Take("WHILE"))
                {
                    var condition = Expression();
                    Expect("DO");
                    var body = ParseStatements();
                    Expect("END_WHILE");
                    Expect(";");
                    result.Add(memory =>
                    {
                        while (condition(memory) != 0)
                        {
                            Tick();
                            Run(body, memory);
                        }
                    });
                }
                else if (Take("REPEAT"))
                {
                    var body = ParseStatements();
                    Expect("UNTIL");
                    var condition = Expression();
                    Expect("END_REPEAT");
                    Expect(";");
                    result.Add(memory =>
                    {
                        do
                        {
                            Tick();
                            Run(body, memory);
                        } while (condition(memory) == 0);
                    });
                }
                else if (Take("FOR"))
                {
                    var variable = Find(Peek);
                    position++;
                    if (variable.Direction == "VAR_INPUT" || variable.Type is not ("INT" or "DINT"))
                        throw new FormatException("FOR requires writable INT or DINT");

                    Expect(":=");
                    var start = Expression();
                    Expect("TO");
                    var end = Expression();
                    Func<Dictionary<string, double>, double> step = Take("BY") ? Expression() : _ => 1;
                    Expect("DO");
                    var body = ParseStatements();
                    Expect("END_FOR");
                    Expect(";");
                    result.Add(memory =>
                    {
                        double limit = end(memory);
                        double increment = step(memory);
                        if (increment == 0 || increment != Math.Truncate(increment))
                            throw new FormatException("Invalid FOR step");

                        memory[variable.Name] = ConvertValue(variable.Type, start(memory));
                        while (increment > 0 ? memory[variable.Name] <= limit : memory[variable.Name] >= limit)
                        {
                            Tick();
                            Run(body, memory);
                            memory[variable.Name] = ConvertValue(variable.Type, memory[variable.Name] + increment);
                        }
                    });
                }
                else
                {
                    var variable = Find(Peek);
                    position++;
                    if (variable.Direction == "VAR_INPUT")
                        throw new FormatException("Cannot assign input " + variable.Name);

                    Expect(":=");
                    var expression = Expression();
                    Expect(";");
                    result.Add(memory => memory[variable.Name] = ConvertValue(variable.Type, expression(memory)));
                }
            }

            return result;
        }

        private int budget;

        private void Tick()
        {
            if (--budget < 0)
                throw new InvalidOperationException("Structured Text execution budget exceeded");
        }

        private void Run(IEnumerable<Action<Dictionary<string, double>>> body, Dictionary<string, double> memory)
        {
            foreach (var action in body)
            {
                Tick();
                action(memory);
            }
        }

        private Action<Dictionary<string, double>> ParseIf()
        {
            var condition = Expression();
            Expect("THEN");
            var yes = ParseStatements();
            if (Take("ELSIF"))
            {
                var next = ParseIf();
                return memory =>
                {
                    if (condition(memory) != 0)
                        Run(yes, memory);
                    else
                        next(memory);
                };
            }

            var no = Take("ELSE") ? ParseStatements() : new();
            Expect("END_IF");
            Expect(";");
            return memory => Run(condition(memory) != 0 ? yes : no, memory);
        }

        private static int Priority(string op) => op switch
        { 
            "OR" => 1,
            "XOR" => 2,
            "AND" => 3,
            "=" or "<>" or "<" or ">" or "<=" or ">=" => 4,
            "+" or "-" => 5,
            "*" or "/" or "MOD" => 6,
            _ => 0 
        };

        private Func<Dictionary<string, double>, double> Expression(int minimum = 1)
        {
            Func<Dictionary<string, double>, double> left;
            if (Take("NOT"))
            {
                var inner = Expression(7);
                left = m => inner(m) == 0 ? 1 : 0;
            }
            else if (Take("-"))
            {
                var inner = Expression(7);
                left = m => -inner(m);
            }
            else if (Take("("))
            {
                left = Expression();
                Expect(")");
            }
            else if (Take("TRUE"))
                left = _ => 1;
            else if (Take("FALSE"))
                left = _ => 0;
            else if (double.TryParse(Peek, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number))
            {
                position++;
                left = _ => number;
            }
            else
            {
                var variable = Find(Peek);
                position++;
                left = m => m[variable.Name];
            }

            while (Priority(Peek) >= minimum)
            {
                string op = tokens[position++];
                var right = Expression(Priority(op) + 1);
                var previous = left;
                left = m => Calculate(op, previous(m), right(m));
            }

            return left;
        }

        private static double Calculate(string op, double a, double b) => op switch
        {
            "+" => a + b,
            "-" => a - b,
            "*" => a * b,
            "/" => b == 0 ? throw new DivideByZeroException() : a / b,
            "MOD" => b == 0 ? throw new DivideByZeroException() : a % b,
            "AND" => a != 0 && b != 0 ? 1 : 0,
            "OR" => a != 0 || b != 0 ? 1 : 0,
            "XOR" => (a != 0) != (b != 0) ? 1 : 0,
            "=" => a == b ? 1 : 0,
            "<>" => a != b ? 1 : 0,
            "<" => a < b ? 1 : 0,
            ">" => a > b ? 1 : 0,
            "<=" => a <= b ? 1 : 0,
            ">=" => a >= b ? 1 : 0,
            _ => throw new FormatException(op)
        };

        public static double ConvertValue(string type, double value)
        {
            if (!double.IsFinite(value))
                throw new OverflowException("Non-finite PLC value");

            return type switch { "BOOL" => value == 0 ? 0 : 1, "INT" => checked((short)value), "DINT" => checked((int)value), "BYTE" => checked((byte)value), "WORD" => checked((ushort)value), "DWORD" => checked((uint)value), "TIME" => checked((int)value), "REAL" => value, _ => throw new FormatException(type) };
        }

        public Dictionary<string, double> CreateMemory() => Variables.ToDictionary(v => v.Name, v => v.Initial, StringComparer.OrdinalIgnoreCase);

        public void Execute(Dictionary<string, double> memory)
        {
            budget = 100000;
            Run(statements, memory);
        }
    }
}

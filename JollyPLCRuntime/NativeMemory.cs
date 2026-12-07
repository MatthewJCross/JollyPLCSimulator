using System.Text.RegularExpressions;

namespace JollyPLCRuntime
{
    public record NativeDeclaration(string Name, string Type, string Initial, string Scope, string Source);

    public class NativeMemory
    {
        public List<NativeDeclaration> Variables { get; } = new();
        public List<NativeDeclaration> Types { get; } = new();
        public List<string> Diagnostics { get; } = new();
        private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        private const string Declaration = @"^\s*([\w]+(?:\s*,\s*\w+)*)\s*:\s*(.*?)(?:\s*:=\s*(.*))?$";

        public static NativeMemory Read(IEnumerable<ImportedSource> files)
        {
            var memory = new NativeMemory();
            foreach (var file in files)
            {
                string extension = Path.GetExtension(file.Path).ToLowerInvariant();
                if (extension != ".var" && extension != ".typ")
                    continue;

                string source = Regex.Replace(file.Text, @"\(\*.*?\*\)|//[^\r\n]*", "", RegexOptions.Singleline);
                string scope = Path.GetDirectoryName(file.Path) ?? "";
                string pattern = extension == ".typ" ? @"\bTYPE\b(.*?)\bEND_TYPE\b" : @"\b(VAR(?:_GLOBAL|_INPUT|_OUTPUT|_IN_OUT|_TEMP|_EXTERNAL)?)(?:\s+(?:CONSTANT|RETAIN|PERSISTENT))*\b(.*?)\bEND_VAR\b";
                foreach (Match block in Regex.Matches(source, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline))
                {
                    bool type = extension == ".typ";
                    string body = block.Groups[type ? 1 : 2].Value;
                    string actualScope = !type && block.Groups[1].Value.Equals("VAR_GLOBAL", StringComparison.OrdinalIgnoreCase) ? "Global" : scope;
                    foreach (string statement in Statements(body))
                    {
                        var match = Regex.Match(statement.Trim(), Declaration, RegexOptions.Singleline);
                        if (!match.Success)
                        {
                            memory.Diagnostics.Add(file.Path + ": unsupported declaration: " + statement.Trim());
                            continue;
                        }

                        foreach (string name in match.Groups[1].Value.Split(','))
                        {
                            var entry = new NativeDeclaration(name.Trim(), match.Groups[2].Value.Trim(), match.Groups[3].Value.Trim(), actualScope, file.Path);
                            (type ? memory.Types : memory.Variables).Add(entry);
                        }
                    }
                }
            }

            return memory;
        }

        private static IEnumerable<string> Statements(string body)
        {
            int start = 0;
            int depth = 0;
            bool structure = false;
            foreach (Match token in Regex.Matches(body, @"'[^']*'|\""[^\""]*\""|\bEND_STRUCT\b|\bSTRUCT\b|[();\[\]]", RegexOptions.IgnoreCase))
            {
                string text = token.Value.ToUpperInvariant();
                if (text == "STRUCT")
                    structure = true;
                else if (text == "END_STRUCT")
                    structure = false;
                else if (text == "(" || text == "[")
                    depth++;
                else if (text == ")" || text == "]")
                    depth--;
                else if (text == ";" && depth == 0 && !structure)
                {
                    yield return body[start..token.Index];
                    start = token.Index + 1;
                }
            }

            if (!string.IsNullOrWhiteSpace(body[start..]))
                yield return body[start..];
        }

        private NativeDeclaration? Find(IEnumerable<NativeDeclaration> entries, string scope, string name)
        {
            var matches = entries.Where(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            var local = matches.Where(x => x.Scope.Equals(scope, StringComparison.OrdinalIgnoreCase)).ToList();
            if (local.Count == 1)
                return local[0];
            if (local.Count > 1)
                return null;
            var global = matches.Where(x => x.Scope == "Global").ToList();
            if (global.Count == 1)
                return global[0];
            return ReferenceEquals(entries, Types) && matches.Count == 1 ? matches[0] : null;
        }

        public string? ResolveType(string scope, string path)
        {
            var root = Regex.Match(path, @"^\w+");
            var declaration = Find(Variables, scope, root.Value);
            if (declaration == null)
                return null;

            string type = declaration.Type;
            string remaining = path[root.Length..];
            int limit = 64;
            while (limit-- > 0)
            {
                var alias = Find(Types, scope, type);
                if (alias != null)
                {
                    type = alias.Type;
                    continue;
                }

                if (remaining.Length == 0)
                    return type;

                var array = Regex.Match(type, @"^ARRAY\s*\[(.*?)\]\s*OF\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                var index = Regex.Match(remaining, @"^\[([^\]]+)\]");
                if (array.Success && index.Success)
                {
                    var bounds = array.Groups[1].Value.Split(',');
                    var indices = index.Groups[1].Value.Split(',');
                    if (bounds.Length != indices.Length)
                        return null;
                    for (int i = 0; i < bounds.Length; i++)
                    {
                        var range = bounds[i].Split("..");
                        if (range.Length != 2 || !long.TryParse(range[0], out long low) || !long.TryParse(range[1], out long high) || !long.TryParse(indices[i], out long value) || value < low || value > high)
                            return null;
                    }
                    type = array.Groups[2].Value.Trim();
                    remaining = remaining[index.Length..];
                    continue;
                }

                var member = Regex.Match(remaining, @"^\.(\w+)");
                var structure = Regex.Match(type, @"^STRUCT\b(.*?)\bEND_STRUCT$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (!member.Success || !structure.Success)
                    return null;
                var field = Statements(structure.Groups[1].Value).Select(s => Regex.Match(s.Trim(), Declaration, RegexOptions.Singleline)).FirstOrDefault(m => m.Success && m.Groups[1].Value.Split(',').Any(n => n.Trim().Equals(member.Groups[1].Value, StringComparison.OrdinalIgnoreCase)));
                if (field == null)
                    return null;
                type = field.Groups[2].Value.Trim();
                remaining = remaining[member.Length..];
            }

            return null;
        }

        public bool TryWrite(string scope, string path, string value)
        {
            string? type = ResolveType(scope, path)?.ToUpperInvariant();
            bool valid = type switch
            {
                "BOOL" => bool.TryParse(value, out _),
                "SINT" => sbyte.TryParse(value, out _),
                "USINT" or "BYTE" => byte.TryParse(value, out _),
                "INT" => short.TryParse(value, out _),
                "UINT" or "WORD" => ushort.TryParse(value, out _),
                "DINT" => int.TryParse(value, out _),
                "UDINT" or "DWORD" => uint.TryParse(value, out _),
                "REAL" or "LREAL" => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) && double.IsFinite(number),
                _ => false
            };
            if (!valid)
                return false;
            values[Key(scope, path)] = value;
            return true;
        }

        private string Key(string scope, string path)
        {
            var root = Find(Variables, scope, Regex.Match(path, @"^\w+").Value);
            return (root?.Scope ?? scope) + ":" + path;
        }

        public string? ReadValue(string scope, string path)
        {
            return values.TryGetValue(Key(scope, path), out string? value) ? value : null;
        }
    }
}

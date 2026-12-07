using System.Text.RegularExpressions;

namespace JollyPLCRuntime
{
    public class ImportedSource
    {
        public string Path { get; set; } = "";
        public string Text { get; set; } = "";
    }

    public class AutomationImport
    {
        public List<ImportedSource> Files { get; set; } = new();
        public List<string> Diagnostics { get; set; } = new();
        public List<PouDefinition> Definitions { get; set; } = new();

        public static AutomationImport Read(string projectFile)
        {
            var result = new AutomationImport();
            string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(projectFile))!;
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".apj",
                ".pkg",
                ".st",
                ".var",
                ".typ",
                ".fun",
                ".ld",
                ".fbd",
                ".sfc",
                ".xml",
                ".hw",
                ".iom",
                ".cpu",
                ".task",
                ".prg",
                ".lby",
                ".c",
                ".h"
            };

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false
            };

            foreach (string file in Directory.EnumerateFiles(root, "*", options).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                string relative = System.IO.Path.GetRelativePath(root, file);
                if (relative.Split(System.IO.Path.DirectorySeparatorChar).Any(p => p.Equals(".svn", StringComparison.OrdinalIgnoreCase) || p.Equals("Temp", StringComparison.OrdinalIgnoreCase) || p.Equals("Binaries", StringComparison.OrdinalIgnoreCase)))
                    continue;

                if (!extensions.Contains(System.IO.Path.GetExtension(file)))
                    continue;

                if (new FileInfo(file).Length > 4_000_000)
                {
                    result.Diagnostics.Add(relative + ": skipped (file exceeds 4 MB).");
                    continue;
                }

                string source = File.ReadAllText(file);
                if (source.Contains('\0'))
                {
                    result.Diagnostics.Add(relative + ": binary or unsupported encoding.");
                    continue;
                }

                result.Files.Add(new ImportedSource
                {
                    Path = relative,
                    Text = source
                });
            }

            foreach (var file in result.Files.Where(f => System.IO.Path.GetExtension(f.Path).Equals(".st", StringComparison.OrdinalIgnoreCase)))
            {
                // Only explicitly wrapped function blocks are candidates; cyclic programs are never guessed.
                var match = Regex.Match(file.Text, @"^\s*FUNCTION_BLOCK\s+([A-Za-z_]\w*)\s+(.*?)\bEND_FUNCTION_BLOCK\s*;?\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (!match.Success)
                {
                    result.Diagnostics.Add(file.Path + ": preserved; program or unsupported function block layout, not executable.");
                    continue;
                }

                string body = match.Groups[2].Value.Trim();
                var declarations = Regex.Match(body, @"^(?:(?:VAR_INPUT|VAR_OUTPUT|VAR)\b.*?\bEND_VAR\s*)+", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                var definition = new PouDefinition
                {
                    Name = match.Groups[1].Value,
                    Declarations = declarations.Value.Trim(),
                    Source = body[declarations.Length..].Trim()
                };

                try
                {
                    if (result.Definitions.Any(d => d.Name.Equals(definition.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new FormatException("Duplicate function block name");

                    _ = new StructuredText(definition);
                    result.Definitions.Add(definition);
                    result.Diagnostics.Add(file.Path + ": supported function block candidate; requires manual instance wiring.");
                }
                catch (FormatException ex)
                {
                    result.Diagnostics.Add(file.Path + ": " + ex.Message);
                }
            }

            result.Diagnostics.Add("Ladder, task scheduling, hardware, external declarations and library dependencies are preserved as source only; no automatic execution mapping.");
            return result;
        }
    }
}

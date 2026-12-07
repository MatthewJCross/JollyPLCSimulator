namespace JollyPLCRuntime
{
    public static class TrafficExample
    {
        public static readonly string[] Lamps =
        {
            "NorthRed",
            "NorthAmber",
            "NorthGreen",
            "EastRed",
            "EastAmber",
            "EastGreen"
        };
        public static readonly int[] Durations =
        {
            1000,
            1000,
            5000,
            2000,
            1000,
            1000,
            5000,
            2000
        };

        public static PlcProject Create()
        {
            var project = new PlcProject
            {
                Name = "Traffic Lights",
                Inputs = new()
            {
                "ResetSequence"
            }
            };

            var definition = new PouDefinition
            {
                Name = "TrafficSequence"
            };

            var declarations = new List<string>
            {
                "VAR_INPUT",
                "ResetSequence : BOOL;"
            };

            var block = new Instruction
            {
                Kind = Op.UserBlock,
                Name = "Traffic1",
                Definition = definition.Name
            };

            block.Bindings["ResetSequence"] = "ResetSequence";
            for (int i = 0; i < Durations.Length; i++)
            {
                string phase = "Phase" + i;
                string done = "Done" + i;
                declarations.Add(done + " : BOOL;");
                block.Bindings[done] = done;
                project.Rungs.Add(new Rung
                {
                    Title = "Phase " + i + " timer",
                    Output = done,
                    Branches = new()
                    {
                        new()
                        {
                            new Instruction
                            {
                                Name = phase
                            },
                            new Instruction
                            {
                                Kind = Op.TON,
                                Name = "PhaseTimer" + i,
                                Preset = Durations[i]
                            }
                        }
                    }
                });
            }

            declarations.Add("END_VAR");
            declarations.Add("VAR_OUTPUT");
            foreach (string name in Lamps.Concat(Enumerable.Range(0, 8).Select(i => "Phase" + i)))
            {
                declarations.Add(name + " : BOOL;");
                block.Bindings[name] = name;
            }

            declarations.AddRange(new[]
            {
                "END_VAR",
                "VAR",
                "Phase : DINT := 0;",
                "END_VAR"
            });

            definition.Declarations = string.Join("\n", declarations);
            var source = new List<string>
            {
                "IF ResetSequence THEN",
                "    Phase := 0;"
            };

            for (int i = 0; i < 8; i++)
            {
                source.Add($"ELSIF (Phase = {i}) AND Done{i} THEN");
                source.Add($"    Phase := {(i + 1) % 8};");
            }

            source.Add("END_IF;");
            for (int i = 0; i < 8; i++)
            {
                source.Add($"Phase{i} := Phase = {i};");
            }

            source.AddRange(new[]
            {
                "NorthRed := (Phase <> 2) AND (Phase <> 3);",
                "NorthAmber := (Phase = 1) OR (Phase = 3);",
                "NorthGreen := Phase = 2;",
                "EastRed := (Phase <> 6) AND (Phase <> 7);",
                "EastAmber := (Phase = 5) OR (Phase = 7);",
                "EastGreen := Phase = 6;"
            });

            definition.Source = string.Join("\n", source);
            project.Definitions.Add(definition);
            for (int i = 0; i < Lamps.Length; i++)
            {
                project.Devices.Add(new MachineDevice
                {
                    Kind = DeviceKind.Lamp,
                    Label = Lamps[i],
                    Variable = Lamps[i],
                    X = 30 + (i / 3) * 180,
                    Y = 30 + (i % 3) * 90
                });
            }

            project.Devices.Add(new MachineDevice
            {
                Kind = DeviceKind.Switch,
                Label = "Reset sequence",
                Variable = "ResetSequence",
                X = 400,
                Y = 30
            });

            project.Rungs.Add(new Rung
            {
                Title = "Traffic sequence and interlocks",
                Output = "SequenceActive",
                Branches = new()
                {
                    new()
                    {
                        block
                    }
                }
            });

            return project;
        }
    }
}

namespace JollyPLCRuntime
{
    public static class DemoExamples
    {
        public static readonly string[] Names = { "Traffic Lights", "Motor Start / Stop", "Conveyor Belt", "Water Tank", "Automatic Barrier", "Car Park", "Bottle Filling", "Automatic Doors" };

        public static PlcProject Create(string name)
        {
            if (name == Names[0])
                return TrafficExample.Create();
            var p = new PlcProject { Name = name, Inputs = new() };
            Instruction Contact(string variable, bool closed = false)
            {
                return new Instruction { Name = variable, Kind = closed ? Op.NC : Op.NO };
            }
            void Input(string variable)
            {
                p.Inputs.Add(variable);
                p.Devices.Add(new MachineDevice { Kind = DeviceKind.Switch, Label = variable, Variable = variable, X = 20, Y = 20 + p.Inputs.Count * 85 });
            }
            void Rung(string output, params Instruction[] instructions)
            {
                p.Rungs.Add(new Rung { Title = output, Output = output, Branches = new() { instructions.ToList() } });
                p.Devices.Add(new MachineDevice { Kind = DeviceKind.Lamp, Label = output, Variable = output, X = 240, Y = 20 + p.Rungs.Count * 85 });
            }
            Instruction Timer(string id, Op kind, int ms)
            {
                return new Instruction { Name = id, Kind = kind, Preset = ms };
            }
            switch (name)
            {
                case "Motor Start / Stop":
                    Input("Start"); Input("Stop"); Input("Overload");
                    Rung("Motor", new Instruction { Kind = Op.Parallel, Name = "Latch", Paths = new() { new() { Contact("Start") }, new() { Contact("Motor") } } }, Contact("Stop", true), Contact("Overload", true));
                    break;
                case "Conveyor Belt":
                    Input("Enable"); Input("JamSensor");
                    Rung("JamAlarm", Contact("JamSensor"), Timer("JamDelay", Op.TON, 2000));
                    Rung("ConveyorMotor", Contact("Enable"), Contact("JamAlarm", true));
                    break;
                case "Water Tank":
                    Input("LowLevel"); Input("HighLevel");
                    Rung("FillPump", new Instruction { Kind = Op.Parallel, Name = "FillLatch", Paths = new() { new() { Contact("LowLevel") }, new() { Contact("FillPump") } } }, Contact("HighLevel", true));
                    break;
                case "Automatic Barrier":
                    Input("VehiclePresent");
                    Rung("BarrierOpen", Contact("VehiclePresent"), Timer("HoldOpen", Op.TOF, 3000));
                    break;
                case "Car Park":
                    Input("EntryPulse"); Input("ResetCount");
                    Rung("Full", Contact("EntryPulse"), new Instruction { Name = "Entries", Kind = Op.CTU, Preset = 5, Control = "ResetCount" });
                    break;
                case "Bottle Filling":
                    Input("BottlePresent"); Input("Enable");
                    Rung("FillComplete", Contact("BottlePresent"), Contact("Enable"), Timer("FillTime", Op.TON, 2000));
                    Rung("FillValve", Contact("BottlePresent"), Contact("Enable"), Contact("FillComplete", true));
                    break;
                case "Automatic Doors":
                    Input("Presence");
                    Rung("DoorOpen", Contact("Presence"), Timer("DoorHold", Op.TOF, 3000));
                    break;
                default:
                    throw new ArgumentException("Unknown example", nameof(name));
            }
            return p;
        }
    }
}

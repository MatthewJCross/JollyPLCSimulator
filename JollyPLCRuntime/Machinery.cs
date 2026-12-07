namespace JollyPLCRuntime
{
    public enum DeviceKind { Switch, Lamp, Motor, Sensor }

    public class MachineDevice
    {
        public DeviceKind Kind { get; set; }
        public string Label { get; set; } = "Device";
        public string Variable { get; set; } = "Input";
        public double X { get; set; }
        public double Y { get; set; }
    }
}

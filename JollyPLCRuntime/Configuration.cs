namespace JollyPLCRuntime
{
    public class CyclicTask
    {
        public string Name { get; set; } = "Task";
        public int IntervalMs { get; set; } = 20;
        public int Priority { get; set; } = 1;
        public List<Rung> Rungs { get; set; } = new();
    }

    public class VirtualModule
    {
        public string Name { get; set; } = "X20 virtual module";
        public List<VirtualChannel> Channels { get; set; } = new();
    }

    public class VirtualChannel
    {
        public string Name { get; set; } = "Channel";
        public string Variable { get; set; } = "";
        public bool Output { get; set; }
        public PlcType Type { get; set; }
    }
}

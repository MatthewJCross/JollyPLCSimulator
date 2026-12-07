namespace JollyPLCRuntime
{
    public enum PouKind
    {
        FunctionBlock,
        Function
    }

    public class PouDefinition
    {
        public string Name { get; set; } = "NewBlock";
        public PouKind Kind { get; set; }
        public string Declarations { get; set; } = "VAR_INPUT\n    Enable : BOOL;\nEND_VAR\nVAR_OUTPUT\n    Active : BOOL;\nEND_VAR";
        public string Source { get; set; } = "Active := Enable;";
    }
}

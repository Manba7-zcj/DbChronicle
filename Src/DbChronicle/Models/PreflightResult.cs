namespace DbChronicle.Models
{
    public sealed class PreflightResult
    {
        public bool Success { get; set; }
        public int SeedUnits { get; set; }
        public int PendingUnits { get; set; }
        public int ExecutedStatements { get; set; }
        public string Sql { get; set; } = "";
    }
}

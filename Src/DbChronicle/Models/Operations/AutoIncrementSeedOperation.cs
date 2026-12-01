namespace DbChronicle.Models.Operations
{
    public sealed class AutoIncrementSeedOperation : SchemaOperation
    {
        public string Column { get; set; }

        public long? Seed { get; set; }
    }
}

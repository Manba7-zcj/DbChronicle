namespace DbChronicle.Models
{
    public sealed class TriggerDefinition
    {
        public string Name { get; set; } = "";

        public string Table { get; set; } = "";

        public string Sql { get; set; } = "";

        public TriggerDefinition Clone()
        {
            return new TriggerDefinition { Name = Name, Table = Table, Sql = Sql };
        }
    }
}

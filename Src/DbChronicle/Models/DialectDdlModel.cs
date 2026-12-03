using System;
using System.Collections.Generic;

namespace DbChronicle.Models
{
    public sealed class DialectDdlModel
    {
        public DialectDdlModel(string dialect, string version = null)
        {
            Dialect = dialect ?? "";
            Version = version;
        }

        public string Dialect { get; }

        public string Version { get; }
        public System.Collections.Generic.HashSet<string> Routines { get; } = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public System.Collections.Generic.List<TriggerDefinition> Triggers { get; } = new System.Collections.Generic.List<TriggerDefinition>();
        public bool HasRoutine(string name)
        {
            return !string.IsNullOrEmpty(name) && Routines.Contains(name);
        }

        public Dictionary<string, TableDdlState> Tables { get; } =
            new Dictionary<string, TableDdlState>(StringComparer.OrdinalIgnoreCase);

        public TableDdlState GetOrCreate(string table)
        {
            TableDdlState state;
            if (!Tables.TryGetValue(table ?? "", out state))
            {
                state = new TableDdlState(table);
                Tables[state.Table] = state;
            }
            return state;
        }

        public bool TryGet(string table, out TableDdlState state)
        {
            return Tables.TryGetValue(table ?? "", out state);
        }

        public void Remove(string table)
        {
            Tables.Remove(table ?? "");
        }
    }
}

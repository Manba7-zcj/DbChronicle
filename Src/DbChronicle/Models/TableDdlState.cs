using System.Collections.Generic;
using System;

using DbChronicle.Models.Operations;

namespace DbChronicle.Models
{
    public sealed class TableDdlState
    {
        public TableDdlState(string table)
        {
            Table = table ?? "";
        }

        public string Table { get; }

        public string Engine { get; set; }

        public string Charset { get; set; }

        public string Collation { get; set; }

        public string RowFormat { get; set; }
        public string Tablespace { get; set; }

        public string Comment { get; set; }

        public HashSet<string> Columns { get; } = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, ColumnDefinition> ColumnDefinitions { get; } =
            new Dictionary<string, ColumnDefinition>(System.StringComparer.OrdinalIgnoreCase);

        public List<string> PrimaryKeyColumns { get; } = new List<string>();

        public List<IndexOperation> Indexes { get; } = new List<IndexOperation>();

        public List<ForeignKeyOperation> ForeignKeys { get; } = new List<ForeignKeyOperation>();

        public List<CheckConstraintOperation> CheckConstraints { get; } = new List<CheckConstraintOperation>();

        public void SetIndex(IndexOperation index)
        {
            if (index == null || string.IsNullOrEmpty(index.Name))
            {
                return;
            }

            Indexes.RemoveAll(x => string.Equals(x.Name, index.Name, StringComparison.OrdinalIgnoreCase));
            Indexes.Add(index);
        }

        public void SetForeignKey(ForeignKeyOperation foreignKey)
        {
            if (foreignKey == null || string.IsNullOrEmpty(foreignKey.Name))
            {
                return;
            }

            ForeignKeys.RemoveAll(x => string.Equals(x.Name, foreignKey.Name, StringComparison.OrdinalIgnoreCase));
            ForeignKeys.Add(foreignKey);
        }

        public void SetCheckConstraint(CheckConstraintOperation check)
        {
            if (check == null || string.IsNullOrEmpty(check.Name))
            {
                return;
            }

            CheckConstraints.RemoveAll(x => string.Equals(x.Name, check.Name, StringComparison.OrdinalIgnoreCase));
            CheckConstraints.Add(check);
        }

        public void SetColumn(ColumnDefinition column)
        {
            if (column == null || string.IsNullOrEmpty(column.Name))
            {
                return;
            }

            Columns.Add(column.Name);
            ColumnDefinitions[column.Name] = column;
        }

        public void RemoveColumn(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            Columns.Remove(name);
            ColumnDefinitions.Remove(name);
            PrimaryKeyColumns.RemoveAll(x => string.Equals(x, name, System.StringComparison.OrdinalIgnoreCase));
        }
    }
}

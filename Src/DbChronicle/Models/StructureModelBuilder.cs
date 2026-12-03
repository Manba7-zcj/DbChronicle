using System.Collections.Generic;
using System;

using DbChronicle.Common.Enums;
using DbChronicle.Common;
using DbChronicle.Compilation.Checks;
using DbChronicle.Diagnostics;
using DbChronicle.Models.Operations;

namespace DbChronicle.Models
{
    public sealed class StructureModelBuilder
    {
        private readonly string _dialect;

        private readonly string _databaseVersion;

        public StructureModelBuilder(string dialect = null, string databaseVersion = null)
        {
            _dialect = string.IsNullOrEmpty(dialect) ? null : dialect.Trim().ToLowerInvariant();
            _databaseVersion = databaseVersion;
        }

        public StructureModel Build(IEnumerable<ChangeUnit> orderedUnits, string beforeChangeId)
        {
            var model = new StructureModel();
            foreach (var unit in orderedUnits)
            {
                if (!string.IsNullOrEmpty(beforeChangeId)
                    && string.Equals(unit.Id, beforeChangeId, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                Apply(model, unit);
            }
            return model;
        }

        public void Apply(StructureModel model, ChangeUnit unit)
        {
            foreach (var operation in unit.Operations)
            {
                Apply(model, operation);
            }
        }

        private void Apply(StructureModel model, SchemaOperation operation)
        {
            var rawSql = operation as RawSqlOperation;
            if (rawSql != null)
            {
                ApplyRawSql(model, rawSql);
                return;
            }

            var create = operation as CreateTableOperation;
            if (create != null)
            {
                var table = new TableModel(create.Table) { Comment = create.Comment };
                foreach (var columnDefinition in create.Columns)
                {
                    table.SetColumn(columnDefinition.Clone());
                }
                foreach (var key in create.PrimaryKeyColumns)
                {
                    table.PrimaryKeyColumns.Add(key);
                }
                model.Tables[create.Table] = table;
                return;
            }

            var column = operation as ColumnOperation;
            if (column != null)
            {
                ApplyColumn(model, column);
                return;
            }

            var dropTable = operation as DropTableOperation;
            if (dropTable != null)
            {
                model.Tables.Remove(dropTable.Table);
                return;
            }

            var renameTable = operation as RenameTableOperation;
            if (renameTable != null)
            {
                TableModel table;
                if (model.Tables.TryGetValue(renameTable.Table, out table))
                {
                    model.Tables.Remove(renameTable.Table);
                    table.Name = renameTable.NewName;
                    model.Tables[renameTable.NewName] = table;
                }
                return;
            }

            var primaryKey = operation as PrimaryKeyOperation;
            if (primaryKey != null)
            {
                TableModel table;
                if (model.Tables.TryGetValue(primaryKey.Table, out table))
                {
                    table.PrimaryKeyColumns.Clear();
                    if (primaryKey.Action != ObjectAction.Drop)
                    {
                        table.PrimaryKeyColumns.AddRange(primaryKey.Columns);
                    }
                }
            }

            var foreignKey = operation as ForeignKeyOperation;
            if (foreignKey != null)
            {
                TableModel table;
                if (!model.Tables.TryGetValue(foreignKey.Table, out table))
                {
                    if (foreignKey.Action == ObjectAction.Drop)
                    {
                        return;
                    }
                    table = new TableModel(foreignKey.Table);
                    model.Tables[foreignKey.Table] = table;
                }
                if (foreignKey.Action == ObjectAction.Drop)
                {
                    table.RemoveForeignKey(foreignKey.Name);
                }
                else
                {
                    table.SetForeignKey(foreignKey);
                }
            }

            var check = operation as CheckConstraintOperation;
            if (check != null)
            {
                TableModel table;
                if (!model.Tables.TryGetValue(check.Table, out table))
                {
                    if (check.Action == ObjectAction.Drop)
                    {
                        return;
                    }
                    table = new TableModel(check.Table);
                    model.Tables[check.Table] = table;
                }
                if (check.Action == ObjectAction.Drop)
                {
                    table.RemoveCheckConstraint(check.Name);
                }
                else
                {
                    table.SetCheckConstraint(check);
                }
            }

            var commentTable = operation as CommentTableOperation;
            if (commentTable != null)
            {
                TableModel table;
                if (model.Tables.TryGetValue(commentTable.Table, out table))
                {
                    table.Comment = commentTable.Comment;
                }
            }

            var defaultConstraint = operation as DefaultConstraintOperation;
            if (defaultConstraint != null && !string.IsNullOrEmpty(defaultConstraint.Column))
            {
                TableModel table;
                if (model.Tables.TryGetValue(defaultConstraint.Table, out table))
                {
                    ColumnDefinition targetColumn;
                    if (table.Columns.TryGetValue(defaultConstraint.Column, out targetColumn))
                    {
                        var updated = targetColumn.Clone();
                        updated.DefaultValue = (defaultConstraint.Action == ObjectAction.Drop)
                            ? DefaultValueSpec.None()
                            : DefaultValueSpec.Value(defaultConstraint.Value);
                        table.SetColumn(updated);
                    }
                }
            }
        }

        private void ApplyRawSql(StructureModel model, RawSqlOperation operation)
        {
            if (_dialect == null)
            {
                return;
            }

            var ddl = new DialectDdlModel(_dialect, _databaseVersion);
            var sink = new List<CompileDiagnostic>();
            DialectDdlTracker.ApplyRawSql(ddl, operation, "", sink);

            foreach (var pair in ddl.Tables)
            {
                TableModel table;
                if (!model.Tables.TryGetValue(pair.Key, out table))
                {
                    table = new TableModel(pair.Key);
                    model.Tables[pair.Key] = table;
                }

                if (!string.IsNullOrEmpty(pair.Value.Engine))
                {
                    table.Engine = pair.Value.Engine;
                }
                if (!string.IsNullOrEmpty(pair.Value.Charset))
                {
                    table.Charset = pair.Value.Charset;
                }
                if (!string.IsNullOrEmpty(pair.Value.Collation))
                {
                    table.Collation = pair.Value.Collation;
                }
                if (!string.IsNullOrEmpty(pair.Value.RowFormat))
                {
                    table.RowFormat = pair.Value.RowFormat;
                }
                if (!string.IsNullOrEmpty(pair.Value.Tablespace))
                {
                    table.Tablespace = pair.Value.Tablespace;
                }
                if (!string.IsNullOrEmpty(pair.Value.Comment))
                {
                    table.Comment = pair.Value.Comment;
                }

                foreach (var column in pair.Value.ColumnDefinitions.Values)
                {
                    table.SetColumn(column.Clone());
                }

                foreach (var columnName in pair.Value.Columns)
                {
                    if (string.IsNullOrEmpty(columnName) || table.Columns.ContainsKey(columnName))
                    {
                        continue;
                    }
                    table.SetColumn(new ColumnDefinition { Name = columnName, Nullable = true });
                }

                if (pair.Value.PrimaryKeyColumns.Count > 0)
                {
                    table.PrimaryKeyColumns.Clear();
                    table.PrimaryKeyColumns.AddRange(pair.Value.PrimaryKeyColumns);
                }

                foreach (var index in pair.Value.Indexes)
                {
                    table.SetIndex(index);
                }

                foreach (var foreignKey in pair.Value.ForeignKeys)
                {
                    table.ForeignKeys.RemoveAll(x => string.Equals(x.Name, foreignKey.Name, StringComparison.OrdinalIgnoreCase));
                    table.ForeignKeys.Add(foreignKey);
                }

                foreach (var check in pair.Value.CheckConstraints)
                {
                    table.SetCheckConstraint(check);
                }
            }

            foreach (var trigger in ddl.Triggers)
            {
                if (string.IsNullOrEmpty(trigger.Table))
                {
                    continue;
                }
                TableModel triggerTable;
                if (!model.Tables.TryGetValue(trigger.Table, out triggerTable))
                {
                    triggerTable = new TableModel(trigger.Table);
                    model.Tables[trigger.Table] = triggerTable;
                }
                triggerTable.SetTrigger(trigger);
            }
        }

        private void ApplyColumn(StructureModel model, ColumnOperation operation)
        {
            TableModel table;
            if (!model.Tables.TryGetValue(operation.Table, out table))
            {
                if (operation.Action != ColumnAction.Add)
                {
                    return;
                }
                table = new TableModel(operation.Table);
                model.Tables[operation.Table] = table;
            }

            switch (operation.Action)
            {
                case ColumnAction.Add:
                    table.SetColumn(operation.Definition.Clone());
                    break;

                case ColumnAction.Modify:
                    ColumnDefinition existing;
                    if (table.Columns.TryGetValue(operation.Name, out existing))
                    {
                        table.SetColumn(ColumnMerger.Merge(existing, operation.Definition));
                    }
                    else
                    {
                        table.SetColumn(operation.Definition.Clone());
                    }
                    break;

                case ColumnAction.Drop:
                    table.RemoveColumn(operation.Name);
                    break;

                case ColumnAction.Rename:
                    if (!string.IsNullOrEmpty(operation.RenamedFrom))
                    {
                        table.RenameColumn(operation.RenamedFrom, operation.Name);
                    }
                    break;

                case ColumnAction.Comment:
                    ColumnDefinition target;
                    if (table.Columns.TryGetValue(operation.Name, out target))
                    {
                        var updated = target.Clone();
                        if (operation.Comment != null)
                        {
                            updated.Comment = operation.Comment;
                        }
                        table.SetColumn(updated);
                    }
                    break;
            }
        }
    }
}
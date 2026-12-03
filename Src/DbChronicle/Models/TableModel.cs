using System.Collections.Generic;
using System;

using DbChronicle.Models.Operations;

namespace DbChronicle.Models
{
    public sealed class TableModel
    {
        public TableModel(string name)
        {
            Name = name;
        }

        public string Name { get; set; }

        /// <summary>表注释（来自建表语句或 COMMENT 操作），供代码生成与文档导出使用。</summary>
        public string Comment { get; set; }

        /// <summary>存储引擎（MySQL/MariaDB），来自建表语句的 ENGINE 选项。</summary>
        public string Engine { get; set; }

        /// <summary>字符集，来自建表语句的 CHARSET 选项。</summary>
        public string Charset { get; set; }

        /// <summary>排序规则，来自建表语句的 COLLATE 选项。</summary>
        public string Collation { get; set; }

        /// <summary>行格式（MySQL），来自建表语句的 ROW_FORMAT 选项。</summary>
        public string RowFormat { get; set; }

        /// <summary>表空间（PostgreSQL / MySQL），来自建表语句或 SET TABLESPACE。</summary>
        public string Tablespace { get; set; }

        public Dictionary<string, ColumnDefinition> Columns { get; } =
            new Dictionary<string, ColumnDefinition>(StringComparer.OrdinalIgnoreCase);

        public List<string> ColumnOrder { get; } = new List<string>();

        public List<string> PrimaryKeyColumns { get; } = new List<string>();

        /// <summary>表级索引（按名称去重），来自 rawSql 的 CREATE INDEX / 建表内联索引。</summary>
        public List<IndexOperation> Indexes { get; } = new List<IndexOperation>();

        public void SetIndex(IndexOperation index)
        {
            if (index == null || string.IsNullOrEmpty(index.Name))
            {
                return;
            }

            Indexes.RemoveAll(x => string.Equals(x.Name, index.Name, StringComparison.OrdinalIgnoreCase));
            Indexes.Add(index);
        }

        /// <summary>表级外键（按名称去重），供 SQLite rebuild 重放与结构比对使用。</summary>
        public List<ForeignKeyOperation> ForeignKeys { get; } = new List<ForeignKeyOperation>();

        /// <summary>表级检查约束（按名称去重），供 SQLite rebuild 重放使用。</summary>
        public List<CheckConstraintOperation> CheckConstraints { get; } = new List<CheckConstraintOperation>();

        /// <summary>表上的触发器（按名称去重），来自 rawSql 的 CREATE TRIGGER。</summary>
        public List<TriggerDefinition> Triggers { get; } = new List<TriggerDefinition>();

        public void SetTrigger(TriggerDefinition trigger)
        {
            if (trigger == null || string.IsNullOrEmpty(trigger.Name))
            {
                return;
            }

            Triggers.RemoveAll(x => string.Equals(x.Name, trigger.Name, StringComparison.OrdinalIgnoreCase));
            Triggers.Add(trigger.Clone());
        }

        public void SetCheckConstraint(CheckConstraintOperation constraint)
        {
            if (constraint == null || string.IsNullOrEmpty(constraint.Name))
            {
                return;
            }

            CheckConstraints.RemoveAll(x => string.Equals(x.Name, constraint.Name, StringComparison.OrdinalIgnoreCase));
            CheckConstraints.Add(new CheckConstraintOperation
            {
                Table = constraint.Table,
                Action = constraint.Action,
                Name = constraint.Name,
                Expression = constraint.Expression
            });
        }

        public void RemoveCheckConstraint(string name)
        {
            CheckConstraints.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public void SetForeignKey(ForeignKeyOperation foreignKey)
        {
            if (foreignKey == null || string.IsNullOrEmpty(foreignKey.Name))
            {
                return;
            }

            ForeignKeys.RemoveAll(x => string.Equals(x.Name, foreignKey.Name, StringComparison.OrdinalIgnoreCase));
            ForeignKeys.Add(CloneForeignKey(foreignKey));
        }

        public void RemoveForeignKey(string name)
        {
            ForeignKeys.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private static ForeignKeyOperation CloneForeignKey(ForeignKeyOperation source)
        {
            var clone = new ForeignKeyOperation
            {
                Table = source.Table,
                Action = source.Action,
                Name = source.Name,
                RefTable = source.RefTable,
                OnDelete = source.OnDelete,
                OnUpdate = source.OnUpdate,
                PartOfCreateTable = source.PartOfCreateTable
            };
            clone.Columns.AddRange(source.Columns);
            clone.RefColumns.AddRange(source.RefColumns);
            return clone;
        }

        public void SetColumn(ColumnDefinition definition)
        {
            if (!Columns.ContainsKey(definition.Name))
            {
                ColumnOrder.Add(definition.Name);
            }
            Columns[definition.Name] = definition;
        }

        public void RemoveColumn(string name)
        {
            Columns.Remove(name);
            ColumnOrder.RemoveAll(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
            PrimaryKeyColumns.RemoveAll(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
        }

        public TableModel Clone()
        {
            var clone = new TableModel(Name)
            {
                Comment = Comment,
                Engine = Engine,
                Charset = Charset,
                Collation = Collation,
                RowFormat = RowFormat,
                Tablespace = Tablespace
            };
            foreach (var name in ColumnOrder)
            {
                ColumnDefinition definition;
                if (Columns.TryGetValue(name, out definition))
                {
                    clone.SetColumn(definition.Clone());
                }
            }
            foreach (var key in PrimaryKeyColumns)
            {
                clone.PrimaryKeyColumns.Add(key);
            }
            foreach (var index in Indexes)
            {
                clone.SetIndex(index);
            }
            foreach (var foreignKey in ForeignKeys)
            {
                clone.SetForeignKey(foreignKey);
            }
            foreach (var check in CheckConstraints)
            {
                clone.SetCheckConstraint(check);
            }
            foreach (var trigger in Triggers)
            {
                clone.SetTrigger(trigger);
            }
            return clone;
        }

        public void RenameColumn(string from, string to)
        {
            ColumnDefinition definition;
            if (!Columns.TryGetValue(from, out definition))
            {
                return;
            }

            Columns.Remove(from);
            definition.Name = to;
            Columns[to] = definition;

            for (var i = 0; i < ColumnOrder.Count; i++)
            {
                if (string.Equals(ColumnOrder[i], from, StringComparison.OrdinalIgnoreCase))
                {
                    ColumnOrder[i] = to;
                }
            }

            for (var i = 0; i < PrimaryKeyColumns.Count; i++)
            {
                if (string.Equals(PrimaryKeyColumns[i], from, StringComparison.OrdinalIgnoreCase))
                {
                    PrimaryKeyColumns[i] = to;
                }
            }
        }
    }
}
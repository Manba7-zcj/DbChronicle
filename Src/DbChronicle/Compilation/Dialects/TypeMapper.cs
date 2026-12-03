using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Linq;
using System;

using DbChronicle.Common.Enums;

namespace DbChronicle.Compilation.Dialects
{
    public sealed class TypeMapper
    {
        private readonly Dictionary<LogicalType, string> _map;

        public string DialectName { get; private set; }

        private TypeMapper(string dialectName, Dictionary<LogicalType, string> map)
        {
            DialectName = dialectName;
            _map = map;
        }

        public static TypeMapper Load(string dialectName)
        {
            string text = (dialectName ?? "").ToLowerInvariant();
            string name = "DbChronicle.dialects." + text + ".types.xml";
            Assembly assembly = typeof(TypeMapper).GetTypeInfo().Assembly;
using Stream stream = assembly.GetManifestResourceStream(name);
            if (stream == null)
            {
                throw new InvalidOperationException("未内置方言类型映射：" + dialectName);
            }
            XDocument xDocument = XDocument.Load(stream);
            Dictionary<LogicalType, string> dictionary = new Dictionary<LogicalType, string>();
            foreach (XElement item in xDocument.Root.Elements("type"))
            {
                string value = (string)item.Attribute("logical");
                string text2 = (string)item.Attribute("sql");
                if (!string.IsNullOrEmpty(value) && text2 != null && Enum.TryParse<LogicalType>(value, ignoreCase: true, out var result))
                {
                    dictionary[result] = text2;
                }
            }
            return new TypeMapper(text, dictionary);
        }

        public bool Supports(LogicalType type)
        {
            return _map.ContainsKey(type);
        }

        /// <summary>
        /// 从同一份 types.xml 反向解析 SQL 类型名到逻辑类型。
        /// 生成端与解析端共用一套映射，避免两处硬编码漂移。
        /// 有损映射（多种逻辑类型落同一 SQL 类型）按方言取业务默认：
        /// PG 的 SMALLINT → Int16（与扫描器 int2 一致）；MySQL 的 TINYINT(1) → Boolean；
        /// MySQL 的 TIMESTAMP → DateTimeOffset；CHAR(36) → Uuid。
        /// </summary>
        public bool TryResolveLogical(string sqlType, int? length, out LogicalType logical)
        {
            logical = default(LogicalType);
            if (string.IsNullOrEmpty(sqlType))
            {
                return false;
            }

            var text = sqlType.Trim().ToLowerInvariant();
            var open = text.IndexOf('(');
            var baseName = open >= 0 ? text.Substring(0, open).TrimEnd() : text;

            // 方言别名：types.xml 里的写法与数据库实际返回的 DDL 名不完全一致
            switch (baseName)
            {
                case "int":
                case "int4":
                case "integer":
                    baseName = "integer";
                    break;
                case "int8":
                case "bigserial":
                    baseName = "bigint";
                    break;
                case "int2":
                case "smallserial":
                    baseName = "smallint";
                    break;
                case "serial":
                    baseName = "integer";
                    break;
                case "float4":
                    baseName = "real";
                    break;
                case "float8":
                    baseName = "double precision";
                    break;
                case "nvarchar":
                case "character varying":
                    baseName = "varchar";
                    break;
                case "nchar":
                case "character":
                    baseName = "char";
                    break;
                case "mediumtext":
                case "tinytext":
                    baseName = "longtext";
                    break;
                case "money":
                    baseName = "numeric";
                    break;
                case "timestamp with time zone":
                    baseName = "timestamptz";
                    break;
                case "tinyblob":
                case "mediumblob":
                    baseName = "longblob";
                    break;
            }

            // PostgreSQL SMALLINT/INT2：types.xml 中 Int8/Int16 同落 SMALLINT，
            // 业务模型的 tinyint 源统一按 Int8 表达，反向解析必须钉死为 Int8，
            // 否则无变化的 MODIFY 会被误判成 Int16→Int8 收窄。
            if (baseName == "smallint" && DialectName == "postgresql")
            {
                logical = LogicalType.Int8;
                return true;
            }

            // MySQL 特例：TINYINT(1) 是 Boolean 的落点
            if (baseName == "tinyint" && length == 1 && (DialectName == "mysql" || DialectName == "mariadb"))
            {
                logical = LogicalType.Boolean;
                return true;
            }

            // MySQL 特例：CHAR(36) 是 Uuid 的落点
            if (baseName == "char" && length == 36 && (DialectName == "mysql" || DialectName == "mariadb"))
            {
                logical = LogicalType.Uuid;
                return true;
            }

            // MySQL 特例：TIMESTAMP 落 DateTimeOffset（PG 的 TIMESTAMP 落 DateTime）
            if (baseName == "timestamp" && (DialectName == "mysql" || DialectName == "mariadb"))
            {
                logical = LogicalType.DateTimeOffset;
                return true;
            }

            foreach (var pair in _map)
            {
                var mapped = pair.Value;
                var mappedOpen = mapped.IndexOf('(');
                var mappedBase = mappedOpen >= 0 ? mapped.Substring(0, mappedOpen).TrimEnd() : mapped;
                if (string.Equals(mappedBase.ToLowerInvariant(), baseName, StringComparison.Ordinal))
                {
                    logical = pair.Key;
                    return true;
                }
            }

            return false;
        }

        public string Resolve(LogicalType type, int? length, int? precision, int? scale, bool unsigned)
        {
            if (!_map.TryGetValue(type, out var value))
            {
                throw new NotSupportedException("方言 " + DialectName + " 不支持类型：" + type);
            }
            string text = value.Replace("{length}", length.GetValueOrDefault().ToString(CultureInfo.InvariantCulture)).Replace("{precision}", precision.GetValueOrDefault(18).ToString(CultureInfo.InvariantCulture)).Replace("{scale}", scale.GetValueOrDefault(2).ToString(CultureInfo.InvariantCulture));
            if (unsigned && (DialectName == "mysql" || DialectName == "mariadb"))
            {
                text += " UNSIGNED";
            }
            return text;
        }
    }
}
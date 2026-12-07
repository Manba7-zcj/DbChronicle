using System.Collections.Generic;
using System;

namespace DbChronicle.Compilation.Dialects
{
    public static class DialectFactory
    {
        public static IReadOnlyList<string> SupportedDialects => new string[5] { "mysql", "mariadb", "postgresql", "sqlserver", "sqlite" };

        public static ISqlDialect Create(string dialectName, string version, DialectContext context)
        {
            var normalized = Normalize(dialectName);
            return normalized switch
            {
                "mysql" => new MySqlDialect(DefaultIfEmpty(version, DefaultVersionOf(normalized)), context),
                "mariadb" => new MariaDbDialect(DefaultIfEmpty(version, DefaultVersionOf(normalized)), context),
                "postgresql" => new PostgreSqlDialect(DefaultIfEmpty(version, DefaultVersionOf(normalized)), context),
                "sqlserver" => new SqlServerDialect(DefaultIfEmpty(version, DefaultVersionOf(normalized)), context),
                "sqlite" => new SqliteDialect(DefaultIfEmpty(version, DefaultVersionOf(normalized)), context),
                _ => throw new NotSupportedException("暂不支持该方言：" + dialectName),
            };
        }

        public static string DefaultVersionOf(string dialectName)
        {
            return Normalize(dialectName) switch
            {
                "mysql" => "5.7",
                "mariadb" => "10.5",
                "postgresql" => "14",
                "sqlserver" => "2019",
                "sqlite" => "3.35",
                _ => "",
            };
        }

        public static bool IsSupported(string dialectName)
        {
            string text = Normalize(dialectName);
            return text == "mysql"
                || text == "mariadb"
                || text == "postgresql"
                || text == "sqlserver"
                || text == "sqlite";
        }

        public static string Normalize(string dialectName)
        {
            var text = (dialectName ?? "").Trim().ToLowerInvariant();
            switch (text)
            {
                case "postgres":
                case "pg":
                case "pgsql":
                    return "postgresql";
                case "mssql":
                    return "sqlserver";
                default:
                    return text;
            }
        }

        private static string DefaultIfEmpty(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }
    }

}
